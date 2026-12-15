"""Adversarial fixtures for the comparator. Run tools/v5_audit.py separately for real worlds."""
import sys
import unittest
from copy import deepcopy
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools"))

from v5_audit import Difference, verify  # noqa: E402


def sample(letter):
    batch = "batch/1/" + "a" * 24
    flow = "flow/2/" + batch.replace("/", "%252F")
    return {
        "baseline": "daily-employment-v3",
        "options": {"Seed": 0, "Parameters": {}},
        "opening_sha256": "f" * 64,
        "save_prefix_sha256": "e" * 64,
        "state": {
            "Batches": {"1": {"Id": batch, "PostedFlows": [flow, "flow/other"]}},
            "FlowPools": {flow: {"BatchId": batch, "Silver": 12, "Authorization": "office"},
                          "flow/other": {"BatchId": batch, "Silver": 13}},
            "SignalPools": {
                "s1": {"Recipient": "village:A", "BatchId": batch, "Refs": [flow]},
                "s2": {"Recipient": "village:B", "BatchId": batch, "Refs": ["flow/other"]},
            },
        },
        "behaviourKey": "a" * 63 + "0",
        "native": {"configuration": letter * 63 + "0", "token": letter * 63 + "1",
                   "state_sha256": letter * 63 + "2", "save_sha256": letter * 63 + "3"},
    }


class AuditComparisonTests(unittest.TestCase):
    def setUp(self):
        self.native = sample("a")
        self.candidate = sample("b")
        self.state = self.candidate["state"]

    def rejected(self, path):
        with self.assertRaisesRegex(Difference, path):
            verify(self.native, self.candidate, changed=True)

    def test_build_specific_hashes_only(self):
        verify(self.native, self.candidate, changed=True)
        verify(self.native, deepcopy(self.native), changed=False)

    def test_two_recipients_swapped_with_same_totals(self):
        first, second = self.state["SignalPools"].values()
        first["Recipient"], second["Recipient"] = second["Recipient"], first["Recipient"]
        self.rejected("SignalPools/s1/Recipient")

    def test_one_unit_shift_with_same_total_silver(self):
        first, second = self.state["FlowPools"].values()
        first["Silver"] -= 1
        second["Silver"] += 1
        self.rejected("Silver")

    def test_posting_order(self):
        self.state["Batches"]["1"]["PostedFlows"].reverse()
        self.rejected("PostedFlows/0")

    def test_map_iteration_order_is_not_sorted_away(self):
        signals = self.state["SignalPools"]
        signals["s1"] = signals.pop("s1")
        self.rejected(r"SignalPools/key\[0\]")

    def test_permission_change(self):
        next(iter(self.state["FlowPools"].values()))["Authorization"] = "delegate"
        self.rejected("Authorization")

    def test_wrong_reference_in_nested_key(self):
        self.state["SignalPools"]["s1"]["Refs"][0] += "/other"
        self.rejected("Refs/0")

    def test_batch_reference_cannot_be_relabeled(self):
        self.state["SignalPools"]["s1"]["BatchId"] = "batch/1/" + "b" * 24
        self.rejected("BatchId")

    def test_changed_effective_options(self):
        self.candidate["options"]["Seed"] = False
        self.rejected("options/Seed")

    def test_stale_native_metadata(self):
        for field in self.native["native"]:
            with self.subTest(field=field):
                self.candidate = sample("b")
                self.candidate["native"][field] = self.native["native"][field]
                self.rejected("native/" + field)

    def test_same_source_requires_identical_native_save(self):
        actual = deepcopy(self.native)
        actual["native"]["save_sha256"] = "0" * 64
        with self.assertRaisesRegex(Difference, "save_sha256"):
            verify(self.native, actual, changed=False)

    def test_source_specific_hash_exemption_is_bounded(self):
        self.candidate["native"]["extra"] = "unaudited"
        self.rejected("native/length")

    def test_changed_behaviour_key(self):
        self.candidate["behaviourKey"] = self.candidate["native"]["configuration"]
        self.rejected("behaviourKey")

    def test_other_bytes_in_native_save(self):
        self.candidate["save_prefix_sha256"] = "0" * 64
        self.rejected("save_prefix_sha256")

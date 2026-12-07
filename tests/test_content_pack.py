"""Content provenance, typed unknowns and addressed variation contracts."""
from copy import deepcopy
import json
import os
from pathlib import Path
import random
import subprocess
import sys
import unittest

from mingmo_core.content_pack import (MAX_SEED, content_pack_hash, freeze_content_pack,
                                     stable_variation, validate_content_pack)
from mingmo_core.livelihood import settlement
from mingmo_core.regional_data import REGIONS, ROUTES


def rehash(pack):
    pack["sha256"] = content_pack_hash(pack)
    return pack


class ContentPackTests(unittest.TestCase):
    def test_seed_versions_and_scope_are_saved_with_all_inputs(self):
        pack = freeze_content_pack(0)
        self.assertEqual(pack["sha256"], content_pack_hash(pack))
        self.assertEqual(pack, json.loads(json.dumps(pack)))
        self.assertEqual(pack["seed"], 0)
        self.assertEqual(set(pack["regions"]), set(REGIONS))
        self.assertEqual(pack["routes"], [list(route) for route in ROUTES])
        self.assertEqual(pack["treasury_silver"], 24)
        self.assertEqual(pack["regions"]["later_jin"]["grain"], 66)
        self.assertEqual(pack["regions"]["later_jin"]["sale_reserve_periods"], 3)
        self.assertEqual(pack["regions"]["xian"]["sale_reserve_periods"], 2)
        self.assertFalse(pack["scope"]["complete_national_coverage"])
        self.assertEqual(set(pack["rules_versions"]), {"regional", "livelihood", "variation"})
        self.assertTrue(all(record["status"] == "synthetic" for record in pack["sources"].values()))

    def test_frozen_and_validated_packs_do_not_alias_inputs(self):
        first = freeze_content_pack(7)
        copied = validate_content_pack(first)
        copied["regions"]["xian"]["grain"] = 999
        copied["routes"][0][2] = 999
        first["sources"]["people"]["note"] = "edited copy"
        again = freeze_content_pack(7)
        self.assertEqual(again["regions"]["xian"]["grain"], REGIONS["xian"]["grain"])
        self.assertEqual(again["routes"][0][2], ROUTES[0][2])
        self.assertNotEqual(again["sources"]["people"]["note"], "edited copy")

    def test_hash_ignores_object_insertion_order_but_binds_route_priority(self):
        pack = freeze_content_pack(8)
        self.assertEqual(content_pack_hash(dict(reversed(list(pack.items())))), pack["sha256"])
        changed = deepcopy(pack)
        changed["routes"][0], changed["routes"][1] = changed["routes"][1], changed["routes"][0]
        self.assertNotEqual(content_pack_hash(changed), pack["sha256"])
        with self.assertRaises(ValueError):
            validate_content_pack(changed)
        self.assertEqual(validate_content_pack(rehash(changed)), changed)

    def test_missing_required_pack_fields_are_rejected(self):
        original = freeze_content_pack(3)
        for key in original:
            with self.subTest(key=key):
                pack = deepcopy(original)
                del pack[key]
                if key != "sha256":
                    rehash(pack)
                with self.assertRaises(ValueError):
                    validate_content_pack(pack)

    def test_missing_or_unknown_simulation_values_cannot_become_zero(self):
        for name in ("people", "grain", "silver", "yield_per_ten_days", "need_per_ten_days"):
            for missing in (True, False):
                with self.subTest(name=name, missing=missing):
                    pack = freeze_content_pack(4)
                    if missing:
                        del pack["regions"]["xian"][name]
                    else:
                        pack["regions"]["xian"][name] = None
                    with self.assertRaises(ValueError):
                        validate_content_pack(rehash(pack))

    def test_typed_unverified_history_survives_without_inventing_values(self):
        pack = freeze_content_pack(0)
        record = pack["historical_attributes"]["xian.historical_tax_rate"]
        self.assertEqual(record["data_type"], "decimal")
        self.assertIsNone(record["value"])
        pack["historical_attributes"]["suzhou.historical_households"] = {
            "status": "unverified", "data_type": "integer", "value": None, "reason": "not established",
        }
        self.assertEqual(validate_content_pack(rehash(pack)), pack)
        for field, value in (("value", 0), ("status", "verified"), ("data_type", "opaque")):
            changed = deepcopy(pack)
            changed["historical_attributes"]["xian.historical_tax_rate"][field] = value
            with self.subTest(field=field), self.assertRaises(ValueError):
                validate_content_pack(rehash(changed))

    def test_semantic_validation_rejects_rehashed_bad_content(self):
        edits = (
            lambda p: p["regions"]["xian"].__setitem__("people", True),
            lambda p: p["regions"]["xian"].__setitem__("grain", 56.0),
            lambda p: p["regions"]["later_jin"].__setitem__("polity", "ming"),
            lambda p: p["routes"].append(list(p["routes"][0])),
            lambda p: p["routes"].pop(),
            lambda p: p["routes"][0].__setitem__(2, 0),
            lambda p: p["season_percent"].pop(),
            lambda p: p["season_percent"].__setitem__(0, False),
            lambda p: p["sources"].pop("fiscal"),
            lambda p: p["rules_versions"].__setitem__("livelihood", "future-rule"),
            lambda p: p.__setitem__("package_version", "unknown-package"),
            lambda p: p["scope"].__setitem__("complete_national_coverage", True),
            lambda p: p["scope"].__setitem__("complete_national_coverage", 0),
        )
        for number, edit in enumerate(edits):
            with self.subTest(edit=number):
                pack = freeze_content_pack(0)
                edit(pack)
                with self.assertRaises(ValueError):
                    validate_content_pack(rehash(pack))

    def test_invalid_seed_bounds_and_address_types_are_rejected(self):
        for seed in (-1, True, 1.0, "1", MAX_SEED + 1):
            with self.subTest(seed=seed), self.assertRaises(ValueError):
                freeze_content_pack(seed)
        self.assertEqual(freeze_content_pack(MAX_SEED)["seed"], MAX_SEED)
        invalid = ((True, "xian", 1, "crop_weather", 95, 105),
                   (0, "xian", -1, "crop_weather", 95, 105),
                   (0, "", 1, "crop_weather", 95, 105),
                   (0, "xian", 1, "", 95, 105),
                   (0, "xian", 1, "crop_weather", 105, 95),
                   (0, "xian", 1, "crop_weather", False, 105))
        for address in invalid:
            with self.subTest(address=address), self.assertRaises(ValueError):
                stable_variation(*address)

    def test_addressed_variation_has_no_shared_rng_cursor(self):
        state = random.getstate()
        original = stable_variation(2, "xian", 4, "crop_weather", 95, 105)
        for purpose in ("migration", "trade", "crop_weather/other"):
            stable_variation(2, "liaodong", 9, purpose, -100, 100)
        self.assertEqual(stable_variation(2, "xian", 4, "crop_weather", 95, 105), original)
        self.assertEqual(random.getstate(), state)
        self.assertEqual(stable_variation(0, "xian", 0, "constant", 9, 9), 9)
        self.assertNotEqual(
            [stable_variation(0, "xian", p, "crop_weather", 0, 1000) for p in range(10)],
            [stable_variation(0, "xian", p, "trade", 0, 1000) for p in range(10)])

    def test_three_seeds_change_actual_livelihood_outputs(self):
        vectors = []
        for seed in (0, 1, 2):
            pack = freeze_content_pack(seed)
            outputs = []
            for key, base in sorted(pack["regions"].items()):
                for period in range(1, 10):
                    weather = stable_variation(seed, key, period, "crop_weather", 95, 105)
                    result = settlement(
                        people=base["people"], base_people=base["people"],
                        base_yield=base["yield_per_ten_days"], base_need=base["need_per_ten_days"],
                        available=base["grain"], season_percent=weather,
                        shock_percent=100, previous_shortfall=0,
                    )
                    outputs.append(result["produced"])
            vectors.append(tuple(outputs))
        self.assertEqual(len(set(vectors)), 3)

    def test_cross_process_hash_and_variation_ignore_python_hash_seed(self):
        script = (
            "import json; from mingmo_core.content_pack import freeze_content_pack,stable_variation; "
            "print(json.dumps({'hash':freeze_content_pack(23)['sha256'],"
            "'values':[stable_variation(23,'xian',p,'crop_weather',95,105) for p in range(12)]},sort_keys=True))"
        )
        root = Path(__file__).resolve().parents[1]
        outputs = []
        for hash_seed in ("1", "917"):
            env = dict(os.environ, PYTHONHASHSEED=hash_seed)
            result = subprocess.run([sys.executable, "-B", "-c", script], cwd=root, env=env,
                                    text=True, capture_output=True, check=True, timeout=10)
            outputs.append(json.loads(result.stdout))
        self.assertEqual(outputs[0], outputs[1])
        self.assertEqual(outputs[0]["hash"], freeze_content_pack(23)["sha256"])


if __name__ == "__main__":
    unittest.main()

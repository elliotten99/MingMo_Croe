"""Historical pressure/response/comparison tests without another clock or ledger."""
from copy import deepcopy
import json
import os
from pathlib import Path
import subprocess
import sys
import unittest

from mingmo_core.macro_history import DEFAULT_TEMPLATES, initial_state, plan_month


def content(year=1640, start_month=1):
    return {"start_year": year, "start_month": start_month,
            "regions": {"jianghuai": {"growing_months": [3, 4, 5, 6, 7, 8, 9]}, "shuntian": {}},
            "history_templates": deepcopy(DEFAULT_TEMPLATES)}


def observations(water_used=30, hunger=4, **updates):
    region = dict(last_month=1, water_need=40, water_used=water_used,
                  production=6, hunger_shortfall=hunger)
    region.update(updates)
    return {"regions": {"jianghuai": region}}


def evaluate(pack=None, state=None, month=1, **updates):
    pack = content() if pack is None else pack
    absolute = (pack["start_year"] * 12 + pack["start_month"] - 1) + month - 1
    year, zero_month = divmod(absolute, 12)
    args = dict(month=month, day=month * 30, year=year, month_of_year=zero_month + 1,
                seed=0, content=pack, state=initial_state(pack) if state is None else state,
                accounts={"jianghuai": {"people": 100, "grain": 10, "need": 20}},
                polities={"jurisdictions": {"shuntian": {"controller": "ming", "legal_polity": "ming"}}},
                options={"shock": True}, environment=observations())
    args.update(updates)
    return plan_month(**args)


class MacroHistoryTests(unittest.TestCase):
    def test_sources_and_synthetic_magnitude_are_content_not_a_historical_estimate(self):
        physical, social, comparison = DEFAULT_TEMPLATES
        self.assertEqual([x["mode"] for x in DEFAULT_TEMPLATES],
                         ["external_pressure", "conditional_social", "comparison"])
        self.assertEqual(physical["effect"]["classification"], "synthetic")
        self.assertEqual(physical["window"]["start"], [1640, 1])
        self.assertIn("does_not_support", physical["sources"][0])
        self.assertEqual(comparison["reference_date"]["calendar"], "ming_lunisolar")
        self.assertNotIn("effect", social)

    def test_finite_crop_loss_is_only_a_future_proposal(self):
        pack = content()
        before = deepcopy(pack)
        result = evaluate(pack)
        self.assertEqual(result["modifiers"], [{
            "key": "jianghuai.drought.v1/jianghuai/1640/3-9", "target": "jianghuai",
            "channel": "water_loss_bp", "value": 2500, "start_month": 3,
            "end_month": 9, "source": "jianghuai.drought.v1/jianghuai/1640/3-9"}])
        self.assertEqual(pack, before)
        self.assertNotIn("accounts", result["state"])
        self.assertNotIn("control", result["state"])

    def test_pressure_applies_once_per_real_crop_window_not_every_month(self):
        first = evaluate()
        second = evaluate(state=first["state"], month=2)
        duplicate = evaluate(state=second["state"], month=2)
        self.assertFalse(second["modifiers"])
        self.assertFalse(duplicate["modifiers"] or duplicate["reports"] or duplicate["facts"])
        self.assertEqual(duplicate["state"], second["state"])
        next_year = evaluate(state=second["state"], month=13)
        self.assertEqual(next_year["modifiers"][0]["start_month"], 15)
        self.assertEqual(next_year["modifiers"][0]["end_month"], 21)

    def test_midyear_opening_does_not_backfill_already_settled_water(self):
        result = evaluate(content(1640, 6))
        self.assertEqual((result["modifiers"][0]["start_month"], result["modifiers"][0]["end_month"]), (2, 4))
        old = content(1627)
        self.assertFalse(evaluate(old)["modifiers"])
        entered = evaluate(old, month=157)
        self.assertEqual(entered["modifiers"][0]["start_month"], 159)
        self.assertFalse(evaluate(content(1642))["modifiers"])

    def test_disjoint_local_growing_windows_do_not_invent_in_between_loss(self):
        pack = content()
        pack["regions"]["jianghuai"]["growing_months"] = [3, 4, 8, 9]
        self.assertEqual([(m["start_month"], m["end_month"]) for m in evaluate(pack)["modifiers"]], [(3, 4), (8, 9)])

    def test_shock_and_history_off_remove_new_exposure_not_the_accounts(self):
        for options in ({"shock": False}, {"shock": True, "history_enabled": False}):
            result = evaluate(options=options)
            self.assertFalse(result["modifiers"])
            if options.get("history_enabled") is False:
                self.assertFalse(result["reports"])
        # A real shortage from another source remains observable with shock off.
        self.assertEqual(evaluate(options={"shock": False})["reports"][0]["payload"]["evidence"]["hunger_shortfall"], 4)

    def test_same_exposure_can_have_buffered_or_actual_civil_need(self):
        buffered = evaluate(environment=observations(hunger=0))
        hungry = evaluate()
        self.assertEqual(buffered["modifiers"], hungry["modifiers"])
        self.assertEqual(buffered["reports"][0]["payload"]["proposal"], "monitor_water_supply")
        self.assertEqual(hungry["reports"][0]["payload"]["proposal"], "civil_supply_review")
        self.assertFalse(hungry["reports"][0]["payload"]["historical_causation_claimed"])
        self.assertEqual(evaluate(environment=observations(water_used=40, hunger=0))["reports"], [])

    def test_unknown_is_not_zero_and_future_observations_reject(self):
        result = evaluate(environment={"regions": {"jianghuai": {"last_month": 0}}})
        self.assertFalse(result["reports"])
        item = result["state"]["evaluations"]["jianghuai.distress.v1/1"]
        self.assertEqual(item["status"], "deferred")
        self.assertIsNone(item["evidence"]["water_used"])
        with self.assertRaisesRegex(ValueError, "future"):
            evaluate(environment=observations(last_month=2))

    def test_message_is_a_delayed_proposal_and_keeps_source_and_actual_observation(self):
        result = evaluate()
        report = result["reports"][0]
        self.assertEqual((report["sender"], report["recipient"], report["topic"]),
                         ("jianghuai", "ming", "historical_condition_report"))
        self.assertGreater(report["delay"], 0)
        self.assertEqual(report["payload"]["evidence"]["production"], 6)
        self.assertEqual(report["payload"]["evidence"]["grain"], 10)
        self.assertIn("source_ids", report["payload"])
        self.assertNotIn("inbox", result["state"])
        worse = evaluate(state=result["state"], month=2, environment=observations(hunger=9, last_month=1))
        self.assertEqual(worse["reports"][0]["payload"]["evidence"]["hunger_shortfall"], 9)

    def test_running_1644_keeps_actual_control_and_can_defer_then_diverge(self):
        pack = content(1640)
        polities = {"jurisdictions": {"shuntian": {"controller": "ming", "legal_polity": "ming"}}}
        before = deepcopy(polities)
        result = evaluate(pack, month=49, polities=polities)
        evaluation = result["state"]["evaluations"]["beijing.1644.v1"]
        self.assertEqual(evaluation["status"], "deferred")
        final = evaluate(pack, state=result["state"], month=60, polities=polities)
        self.assertEqual(final["state"]["evaluations"]["beijing.1644.v1"]["status"], "diverged")
        self.assertEqual(polities, before)
        self.assertFalse(result["reports"] or final["reports"])

    def test_comparison_observes_an_independent_change_without_registering_one(self):
        pack = content(1640)
        actual = {"jurisdictions": {"shuntian": {"controller": "northwest", "recognized": "ming"}}}
        result = evaluate(pack, month=50, polities=actual)
        notice = result["reports"][0]["payload"]
        self.assertEqual(notice["status"], "observed")
        self.assertEqual(notice["actual_controller"], "northwest")
        audit = result["state"]["evaluations"]["beijing.1644.v1"]
        self.assertEqual(audit["comparison_result"], "same_successor_observed")
        self.assertEqual(audit["actual_change_date"], {"status": "unverified", "value": None})
        self.assertEqual(actual["jurisdictions"]["shuntian"]["recognized"], "ming")
        self.assertFalse(result["modifiers"])
        self.assertFalse(evaluate(pack, state=result["state"], month=51, polities=actual)["reports"])

    def test_different_actual_successor_is_explicitly_a_deviation_not_a_match(self):
        result = evaluate(content(1640), month=49,
                          polities={"jurisdictions": {"shuntian": {"controller": "later_jin"}}})
        self.assertEqual(result["state"]["evaluations"]["beijing.1644.v1"]["comparison_result"], "different_successor_observed")
        self.assertFalse(result["reports"][0]["payload"]["control_change_proposed"])

    def test_actor_report_never_contains_a_historical_future_or_audit_prerequisites(self):
        result = evaluate(content(1640), month=49,
                          polities={"jurisdictions": {"shuntian": {"controller": "later_jin"}}})
        payload = result["reports"][0]["payload"]
        for audit_only in ("historical_successor", "reference_date", "comparison_result", "missing", "actual_change_date"):
            self.assertNotIn(audit_only, payload)
        self.assertEqual(payload["actual_controller"], "later_jin")

    def test_late_1644_new_save_is_baseline_not_a_runtime_transfer(self):
        pack = content(1644, 12)
        state = initial_state(pack)
        self.assertEqual(state["evaluations"]["beijing.1644.v1"]["disposition"], "baseline")
        result = evaluate(pack, state=state,
                          polities={"jurisdictions": {"shuntian": {"controller": "later_jin"}}})
        self.assertFalse(result["reports"] or result["modifiers"])

    def test_required_fields_and_calendar_mismatch_fail_explicitly(self):
        bad = content()
        del bad["regions"]["jianghuai"]["growing_months"]
        with self.assertRaisesRegex(ValueError, "growing_months"):
            evaluate(bad)
        bad = content()
        del bad["history_templates"][0]["source_ids"]
        with self.assertRaisesRegex(ValueError, "source_ids"):
            initial_state(bad)
        for changes in ({"seed": True}, {"month_of_year": 13}, {"year": 1641}, {"options": {"shock": 1}}):
            with self.assertRaises(ValueError):
                evaluate(**changes)
        with self.assertRaisesRegex(ValueError, "backwards"):
            evaluate(state=evaluate(month=2)["state"], month=1)

    def test_whole_repeated_calls_json_resume_and_other_process_are_identical(self):
        def run(resume):
            pack, state, outputs = content(), initial_state(content()), []
            for month in range(1, 25):
                if resume and month == 11:
                    state = json.loads(json.dumps(state))
                result = evaluate(pack, state, month, seed=29)
                state = result["state"]
                outputs.append(result)
            return outputs
        self.assertEqual(run(False), run(True))
        # Different hash seeds and Python processes cannot change message timing.
        script = "from mingmo_core.macro_history import *; import json; " + \
            "p=" + repr(content()) + "; s=initial_state(p); " + \
            "r=plan_month(month=1,day=30,year=1640,month_of_year=1,seed=29,content=p,state=s," + \
            "accounts={},polities={},options={},environment=" + repr(observations()) + "); " + \
            "print(json.dumps(r,sort_keys=True))"
        cwd = Path(__file__).resolve().parents[1]
        outputs = [subprocess.check_output([sys.executable, "-B", "-c", script], cwd=cwd,
                                          env={**os.environ, "PYTHONHASHSEED": value}, text=True)
                   for value in ("1", "987654")]
        self.assertEqual(outputs[0], outputs[1])


if __name__ == "__main__":
    unittest.main()

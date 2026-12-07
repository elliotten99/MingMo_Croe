"""Independent continuation gates for Issue #8, using public World interfaces.

The physical identities are calculated from custody records, not copied from
the engine's aggregate conservation function. Counts remain synthetic inputs.
"""
import copy
import json
import os
import unittest
from unittest.mock import patch

from mingmo_core.world import World


def physical_totals(world):
    state = world.regional_state
    residents = list(state["accounts"].values())
    transit = [row for row in state["transfers"].values() if row["arrived"] is None]
    return {
        "grain": sum(row["grain"] - row["produced"] + row["consumed"] for row in residents)
                 + sum(row["grain"] for row in transit),
        "silver": state["treasury"]["silver"] + sum(row["silver"] for row in residents)
                  + sum(row["silver"] for row in state.get("institutions", {}).values())
                  + sum(row["silver"] for row in transit),
        "people": sum(row["people"] for row in residents) + sum(row["people"] for row in transit),
    }


def roundtrip(world):
    return World.from_snapshot(json.loads(json.dumps(world.snapshot())))


class AutonomyContinuationTests(unittest.TestCase):
    def test_unattended_services_continue_across_year_without_model_credentials_or_network(self):
        with patch.dict(os.environ, {"OPENAI_API_KEY": "", "ANTHROPIC_API_KEY": ""}), \
                patch("socket.create_connection", side_effect=AssertionError("world attempted network access")), \
                patch("urllib.request.urlopen", side_effect=AssertionError("world attempted a remote request")):
            world = World.open_world(seed=2)
            opening = physical_totals(world)
            for day in (1, 90, 180, 365, 450):
                world.advance_to(day)
                self.assertEqual(physical_totals(world), opening)
            society = world.domain_state["society"]
            self.assertTrue(any(plan["created"] > 365 for plan in society["custom_plans"].values()))
            completed = [row for row in world.domain_state["governance"]["mutual_aid_decisions"].values()
                         if row["status"] == "completed"]
            self.assertEqual({row["region"] for row in completed}, {"xian", "songjiang"})
            self.assertTrue(all(row["completed"] > row["decided"] for row in completed))

    def test_observing_same_opening_is_not_a_player_intervention_or_an_extra_settlement(self):
        observed = World.open_world(seed=1)
        untouched = World.open_world(seed=1)
        self.assertEqual(observed.snapshot(), untouched.snapshot())
        actors = ("xian", "ming_treasury", "customs:xian:organizer", "unrelated_observer")
        for day in (1, 33, 47, 90, 180):
            observed.advance_to(day)
            before = observed.snapshot()
            for actor in actors:
                view = observed.view(actor)
                self.assertEqual(view["day"], day)
                view["inbox"].clear()
            self.assertEqual(observed.snapshot(), before)
            untouched.advance_to(day)
            self.assertEqual(observed.snapshot(), untouched.snapshot())

    def test_completed_local_fact_stays_unknown_during_real_notice_and_cargo_transit(self):
        world = World.open_world(seed=0)
        world.advance_to(45)
        physical = [row for row in world.regional_state["transfers"].values()
                    if row["arrived"] is None and (row["people"] or row["grain"] or row["silver"])]
        self.assertTrue(physical)
        notices = [row for row in world.kernel_state["intents"].values()
                   if row["kind"] == "observe" and row["status"] == "pending"
                   and row["action"] == "custom_outcome" and row["payload"].get("status") == "completed"]
        self.assertTrue(notices)
        notice = min(notices, key=lambda row: (row["due"], row["id"]))
        plan_id = notice["payload"]["plan_id"]
        fact = world.domain_state["governance"]["mutual_aid_decisions"][plan_id]
        self.assertEqual(fact["status"], "completed")
        self.assertLessEqual(fact["completed"], world.day)
        self.assertGreater(notice["due"], world.day)
        self.assertNotIn(notice["id"], {row["id"] for row in world.view(notice["target"])["inbox"]})
        saved = world.snapshot()
        resumed = roundtrip(world)
        self.assertEqual(resumed.snapshot(), saved)
        resumed.advance_to(notice["due"] - 1)
        self.assertNotIn(notice["id"], {row["id"] for row in resumed.view(notice["target"])["inbox"]})
        resumed.advance_to(notice["due"])
        received = [row for row in resumed.view(notice["target"])["inbox"] if row["id"] == notice["id"]]
        self.assertEqual(len(received), 1)
        self.assertEqual(received[0]["payload"]["plan_id"], plan_id)
        before = resumed.snapshot()
        resumed.advance_to(notice["due"])
        self.assertEqual(resumed.snapshot(), before)

    def test_cross_year_json_reloads_preserve_full_world_and_pending_physical_custody(self):
        whole = World.open_world(seed=2)
        whole.advance_to(450)
        resumed = World.open_world(seed=2)
        saw_migration = False
        for day in (11, 45, 79, 121, 179, 361, 450):
            resumed.advance_to(day)
            saw_migration |= any(row["kind"] == "migration" and row["arrived"] is None
                                 for row in resumed.regional_state["transfers"].values())
            before = copy.deepcopy(resumed.snapshot())
            resumed = roundtrip(resumed)
            self.assertEqual(resumed.snapshot(), before)
        self.assertTrue(saw_migration)
        self.assertEqual(resumed.snapshot(), whole.snapshot())


class EditionTwoIntentTests(unittest.TestCase):
    def test_submitted_preference_is_only_an_intent_and_repeated_key_is_durable(self):
        actor = "person:xian:lin"
        world = World.open_world(edition=2, seed=0, player_actor=actor)
        before_accounts = copy.deepcopy(world.regional_state)
        before_domains = world.domain_state
        payload = {"region": "xian", "purpose": "care_service"}
        intent_id = world.submit_intent(actor, "petition_budget", payload, key="local-care-preference")
        self.assertIs(type(intent_id), str)
        self.assertTrue(intent_id)
        self.assertEqual(world.day, 0)
        self.assertEqual(world.regional_state, before_accounts)
        self.assertEqual(world.domain_state, before_domains)
        recorded = world.snapshot()
        self.assertEqual(world.submit_intent(actor, "petition_budget", payload, key="local-care-preference"), intent_id)
        self.assertEqual(world.snapshot(), recorded)
        restored = roundtrip(world)
        self.assertEqual(restored.submit_intent(actor, "petition_budget", payload, key="local-care-preference"), intent_id)
        self.assertEqual(restored.snapshot(), recorded)
        for instance in (world, restored):
            before = instance.snapshot()
            with self.assertRaises(ValueError):
                instance.submit_intent(actor, "petition_budget", {"region": "xian", "purpose": "food_relief"},
                                       key="local-care-preference")
            self.assertEqual(instance.snapshot(), before)
            instance.advance_to(90)
        self.assertEqual(world.snapshot(), restored.snapshot())
        before = restored.snapshot()
        self.assertEqual(restored.submit_intent(actor, "petition_budget", payload, key="local-care-preference"), intent_id)
        self.assertEqual(restored.snapshot(), before)

    def test_unbound_or_impersonated_actor_cannot_submit_for_the_bound_player(self):
        for bound, claimed in ((None, "person:xian:lin"),
                               ("person:xian:lin", "household:xian:weaver")):
            with self.subTest(bound=bound, claimed=claimed):
                world = World.open_world(edition=2, player_actor=bound)
                before = world.snapshot()
                with self.assertRaises(ValueError):
                    world.submit_intent(claimed, "petition_budget", {"region": "xian", "purpose": "food_relief"},
                                        key="forged-player")
                self.assertEqual(world.snapshot(), before)

    def test_nonmember_or_out_of_scope_request_cannot_write_any_holder(self):
        for actor in ("xian_northfield_households", "household:xian:weaver"):
            with self.subTest(actor=actor):
                world = World.open_world(edition=2, player_actor=actor)
                before = world.snapshot()
                with self.assertRaises(ValueError):
                    world.submit_intent(actor, "petition_budget", {"region": "xian", "purpose": "care_service"},
                                        key="nonmember-petition")
                self.assertEqual(world.snapshot(), before)
        actor = "person:xian:lin"
        world = World.open_world(edition=2, player_actor=actor)
        invalid = (("petition_budget", {"region": "later_jin", "purpose": "food_relief"}),
                   ("execute_service", {"transfer": "made-up-funding"}),
                   ("petition_budget", {"region": "xian", "purpose": "care_service", "amount": 100}))
        for index, (action, payload) in enumerate(invalid):
            with self.subTest(action=action, payload=payload):
                before = world.snapshot()
                with self.assertRaises(ValueError):
                    world.submit_intent(actor, action, payload, key=f"outside-rights-{index}")
                self.assertEqual(world.snapshot(), before)

    def test_member_preference_changes_real_split_only_after_actual_report_and_holder_decision(self):
        actor = "person:xian:lin"
        control = World.open_world(edition=2, seed=0, player_actor=actor)
        chosen = World.open_world(edition=2, seed=0, player_actor=actor)
        autonomous = World.open_world(edition=2, seed=0)
        self.assertEqual(control.snapshot(), chosen.snapshot())
        self.assertEqual(control.regional_state, autonomous.regional_state)
        intent = chosen.submit_intent(actor, "petition_budget", {"region": "xian", "purpose": "care_service"},
                                      key="prefer-local-care")
        for day in (1, 50, 53):
            for world in (control, chosen, autonomous):
                world.advance_to(day)
            self.assertEqual(chosen.regional_state, control.regional_state)
            self.assertEqual(autonomous.regional_state, control.regional_state)
            self.assertFalse(chosen.regional_state["appropriations"])
        report = "report/50/xian"
        self.assertEqual(chosen.regional_state["reports"][report]["received"], 53)
        self.assertIsNone(chosen.domain_state["fiscal_policy"]["public_petitions"][intent]["used_for"])
        for world in (control, chosen):
            world.advance_to(54)
        self.assertEqual(chosen.domain_state["fiscal_policy"]["public_petitions"][intent]["used_for"], report)
        self.assertEqual(control.domain_state["fiscal_policy"]["petitions"][report]["requests"],
                         {"food_relief": 6, "care_service": 2})
        self.assertEqual(chosen.domain_state["fiscal_policy"]["petitions"][report]["requests"],
                         {"food_relief": 4, "care_service": 4})
        self.assertEqual(chosen.regional_state, control.regional_state, "a policy request is not a treasury debit")
        treasury = chosen.regional_state["treasury"]["silver"]
        self.assertNotIn("budget_petition_reviewed", {row["topic"] for row in chosen.view(actor)["inbox"]})
        for world, amounts in ((control, (6, 2)), (chosen, (4, 4))):
            world.advance_to(55)
            self.assertEqual(tuple(world.regional_state["appropriations"][report + "/" + purpose]["paid"]
                                   for purpose in ("food_relief", "care_service")), amounts)
            self.assertEqual(world.regional_state["treasury"]["silver"], treasury - 8)
        chosen.advance_to(56)
        reviewed = [row for row in chosen.view(actor)["inbox"] if row["topic"] == "budget_petition_reviewed"]
        self.assertEqual(len(reviewed), 1)
        self.assertEqual(reviewed[0]["payload"]["requested"], {"food_relief": 4, "care_service": 4})
        for world, paid in ((control, 2), (chosen, 4)):
            ticket = world.regional_state["appropriations"][report + "/care_service"]["transfer"]
            world.advance_to(58)
            self.assertEqual(world.regional_state["institutions"]["care_office:xian"]["silver"], 0)
            world.advance_to(59)
            self.assertEqual(world.regional_state["institutions"]["care_office:xian"]["silver"], paid)
            self.assertNotIn(ticket, world.regional_state["public_services"])
            self.assertFalse(world.domain_state["fiscal_policy"]["petitions"][report]["arrivals"])
            world.advance_to(61)
            self.assertTrue(world.domain_state["governance"]["funded_care"][ticket]["decision"]["accepted"])
            self.assertNotIn(ticket, world.regional_state["public_services"])
            world.advance_to(62)
            self.assertEqual(world.regional_state["public_services"][ticket],
                             {"transfer": ticket, "region": "xian", "paid": paid, "delivered": True, "day": 62})
            self.assertIsNone(world.domain_state["fiscal_policy"]["petitions"][report]["service"])
            self.assertEqual(world.regional_state["institutions"]["care_office:xian"]["silver"], 0)
            world.advance_to(63)
            self.assertTrue(world.domain_state["fiscal_policy"]["petitions"][report]["service"]["delivered"])

    def test_cut_execution_receipt_keeps_real_service_but_changes_next_received_budget_review(self):
        normal = World.open_world(edition=2, seed=0)
        disconnected = World.open_world(edition=2, seed=0,
                                        domain_options={"regional_economy": {"service_feedback_enabled": False}})
        report = "report/50/xian"
        for world in (normal, disconnected):
            world.advance_to(62)
        tickets = [world.regional_state["appropriations"][report + "/care_service"]["transfer"]
                   for world in (normal, disconnected)]
        self.assertEqual(tickets[0], tickets[1])
        ticket = tickets[0]
        self.assertEqual(normal.regional_state["public_services"][ticket],
                         disconnected.regional_state["public_services"][ticket])
        self.assertTrue(disconnected.regional_state["public_services"][ticket]["delivered"])
        for world in (normal, disconnected):
            world.advance_to(64)
        self.assertTrue(normal.domain_state["fiscal_policy"]["petitions"][report]["service"]["delivered"])
        self.assertIsNone(disconnected.domain_state["fiscal_policy"]["petitions"][report]["service"])
        self.assertFalse(any(row["sender"] == "regional_economy" and row["target"] == "fiscal_policy"
                             and row["action"] == "service_receipt"
                             for row in disconnected.kernel_state["intents"].values()))
        next_report = "report/60/xian"
        self.assertEqual(normal.domain_state["fiscal_policy"]["petitions"][next_report]["requests"],
                         {"food_relief": 5, "care_service": 3})
        self.assertEqual(disconnected.domain_state["fiscal_policy"]["petitions"][next_report]["requests"],
                         {"food_relief": 8, "care_service": 0})

    def test_no_execution_capacity_preserves_institution_cash_and_records_real_failure(self):
        world = World.open_world(edition=2, seed=0,
                                 domain_options={"regional_economy": {"service_capacity": 0}})
        opening = physical_totals(world)
        world.advance_to(62)
        report = "report/50/xian"
        ticket = world.regional_state["appropriations"][report + "/care_service"]["transfer"]
        self.assertEqual(world.regional_state["public_services"][ticket],
                         {"transfer": ticket, "region": "xian", "paid": 0, "delivered": False, "day": 62})
        self.assertEqual(world.regional_state["institutions"]["care_office:xian"]["silver"], 2)
        self.assertEqual(physical_totals(world), opening)
        world = roundtrip(world)
        world.advance_to(64)
        self.assertFalse(world.domain_state["fiscal_policy"]["petitions"][report]["service"]["delivered"])

    def test_local_office_can_decline_upper_funding_when_no_real_unserved_case_exists(self):
        world = World.open_world(edition=2, seed=0, domain_options={"governance": {"care_slots": 2}})
        world.advance_to(95)
        report = "report/50/xian"
        ticket = world.regional_state["appropriations"][report + "/care_service"]["transfer"]
        decision = world.domain_state["governance"]["funded_care"][ticket]["decision"]
        self.assertFalse(decision["accepted"])
        self.assertEqual(decision["reason"], "no_local_unserved_request")
        self.assertNotIn(ticket, world.regional_state["public_services"])
        self.assertEqual(world.regional_state["institutions"]["care_office:xian"]["silver"], 2)
        self.assertFalse(any(row["sender"] == "governance" and row["action"] == "execute_service"
                             and row["payload"].get("transfer") == ticket
                             for row in world.kernel_state["intents"].values()))

    def test_zero_budget_still_receives_real_petitions_but_cannot_make_actual_appropriations(self):
        world = World.open_world(edition=2, shock=True, seed=0,
                                 domain_options={"fiscal_policy": {"budget_cap": 0}})
        opening = physical_totals(world)
        for day in (30, 60, 90, 180):
            world.advance_to(day)
            self.assertEqual(physical_totals(world), opening)
        self.assertTrue(world.domain_state["fiscal_policy"]["petitions"])
        self.assertIn("care_office:xian", world.regional_state["institutions"])
        self.assertFalse(any(row["origin"] == "ming_treasury" and row["kind"] in ("allocation", "relief")
                             and row["silver"] > 0 for row in world.regional_state["transfers"].values()))

    def test_unattended_edition_two_needs_no_model_and_keeps_all_physical_holders(self):
        with patch.dict(os.environ, {"OPENAI_API_KEY": "", "ANTHROPIC_API_KEY": ""}), \
                patch("socket.create_connection", side_effect=AssertionError("world attempted network access")), \
                patch("urllib.request.urlopen", side_effect=AssertionError("world attempted a remote request")):
            world = World.open_world(edition=2, seed=0)
            opening = physical_totals(world)
            for day in (45, 90, 180, 365, 450):
                world.advance_to(day)
                self.assertEqual(physical_totals(world), opening)
            self.assertTrue(world.regional_state["named_residents"])
            self.assertTrue(world.domain_state["fiscal_policy"]["petitions"])


if __name__ == "__main__":
    unittest.main()

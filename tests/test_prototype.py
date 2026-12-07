"""Independent acceptance for the maker-only local prototype session."""
import copy
import json
import unittest
from unittest.mock import patch

from mingmo_core.scenarios import ORDER_ID
from mingmo_core.world import World
from prototype.session import GameSession


EXPECTED_OUTPUT = {("A", "work"): 2, ("A", "material"): 1, ("A", "none"): 1,
                   ("B", "work"): 1, ("B", "material"): 2, ("B", "none"): 1}
NODES = (1, 3, 4, 6, 7, 8, 9)


def action_ids(view):
    return {action["id"] for action in view["actions"]}


def roundtrip(session):
    return GameSession.load(json.loads(json.dumps(session.dump())))


def reach(session, day):
    while session.view()["day"] < day:
        session.act("wait")
    if session.view()["day"] != day:
        raise AssertionError(f"prototype skipped the requested known node {day}")
    return session.view()


class PrototypeTests(unittest.TestCase):
    def assert_rejected_without_change(self, session, action):
        before = copy.deepcopy(session.dump())
        with self.assertRaises(ValueError):
            session.act(action)
        self.assertEqual(session.dump(), before)

    def assert_maker_projection(self, session):
        view = session.view()
        self.assertEqual(view["actor"], "maker")
        self.assertEqual(view["day"], session.world.day)
        self.assertEqual(view["order"], session.world.view("maker")["orders"][ORDER_ID])
        self.assertNotIn("accepted", view["order"])
        self.assertNotIn("arrived", view["order"])
        self.assertNotIn("decision", view["order"])
        self.assertTrue(all(isinstance(item, str) for item in view["permissions"]))
        self.assertTrue(all(set(item) >= {"day", "text"} for item in view["journal"]))
        return view

    def test_initial_clues_and_actions_are_maker_local_for_both_buyers(self):
        for variant, workers, material in (("A", 1, 2), ("B", 2, 1)):
            for use in ("independent", "set"):
                with self.subTest(variant=variant, use=use):
                    session = GameSession.new(variant=variant, buyer_use=use)
                    before = session.dump()
                    view = self.assert_maker_projection(session)
                    self.assertEqual(session.dump(), before)
                    self.assertEqual(view["stage"], "choose")
                    self.assertEqual(view["day"], 0)
                    self.assertEqual(view["variant"], variant)
                    self.assertEqual(view["buyer_use"], use)
                    self.assertEqual(action_ids(view), {"work", "material", "none"})
                    self.assertEqual(len(view["order"]["onsite_workers"]), workers)
                    self.assertEqual(view["order"]["material_here"], material)
                    self.assertEqual(view["order"]["partial_agreed"], use == "independent")
                    self.assertIsNone(view["order"]["known_decision"])

    def test_six_routes_and_two_buyers_use_the_same_world_and_known_nodes(self):
        for (variant, intervention), output in EXPECTED_OUTPUT.items():
            for use in ("independent", "set"):
                with self.subTest(variant=variant, intervention=intervention, use=use):
                    session = GameSession.new(variant=variant, buyer_use=use)
                    original_world = session.world
                    self.assertIsInstance(original_world, World)
                    total = original_world.conservation()
                    session.act(intervention)
                    self.assertEqual(session.view()["day"], 0)
                    self.assertEqual(session.view()["stage"], "waiting")
                    for day in NODES:
                        with patch.object(original_world, "advance_to", wraps=original_world.advance_to) as advance:
                            view = session.act("wait")
                            advance.assert_called_once_with(day)
                        self.assertIs(session.world, original_world)
                        self.assertEqual(view["day"], day)
                        self.assertEqual(view, self.assert_maker_projection(session))
                        self.assertEqual(session.world.conservation()["material_and_goods"], total["material_and_goods"])
                        self.assertEqual(session.world.conservation()["people"], total["people"])
                    self.assertEqual(session.world.facts(ORDER_ID)["produced"], output)
                    expected_accepted = output if output == 2 or use == "independent" else 0
                    expected_decision = "accepted" if output == 2 else ("partial" if expected_accepted else "refused")
                    self.assertEqual(view["order"]["confirmed_received"], expected_accepted)
                    self.assertEqual(view["order"]["known_decision"], expected_decision)
                    self.assertEqual(view["stage"], "reply")
                    self.assertEqual(action_ids(view), {"restock", "hold"})

    def test_day_seven_actual_buyer_decision_stays_unknown_until_day_nine(self):
        for use, accepted, decision in (("independent", 1, "partial"), ("set", 0, "refused")):
            with self.subTest(use=use):
                session = GameSession.new(variant="A", buyer_use=use)
                session.act("none")
                reach(session, 6)
                self.assertEqual(session.world.facts(ORDER_ID)["accepted"], 0)
                reach(session, 7)
                self.assertEqual(session.world.facts(ORDER_ID)["accepted"], accepted)
                self.assertEqual(session.world.facts(ORDER_ID)["decision"], decision)
                for day in (7, 8):
                    view = reach(session, day)
                    self.assertEqual(view["order"]["confirmed_received"], 0)
                    self.assertIsNone(view["order"]["known_decision"])
                    self.assertNotIn("restock", action_ids(view))
                    self.assertNotIn("hold", action_ids(view))
                view = reach(session, 9)
                self.assertEqual(view["order"]["confirmed_received"], accepted)
                self.assertEqual(view["order"]["known_decision"], decision)

    def test_supply_action_uses_preexisting_authority_and_personal_agreement(self):
        for action in ("work", "material"):
            with self.subTest(action=action):
                session = GameSession.new(variant="A")
                before = session.world.snapshot()
                session.act(action)
                after = session.world.snapshot()
                self.assertEqual(after["permits"], before["permits"])
                self.assertEqual(after["consents"], before["consents"])
                commands = [value for key, value in after["commands"].items() if key not in before["commands"]]
                self.assertEqual(len(commands), 1)
                command = commands[0]
                self.assertEqual(command["actor"], "maker")
                self.assertIn(command["permit_id"], {value["id"] for value in before["permits"]})
                if action == "work":
                    agreements = {value["id"]: value for value in before["consents"]}
                    self.assertIn(command["consent_id"], agreements)
                    self.assertEqual(agreements[command["consent_id"]]["worker_id"], command["worker_id"])

    def test_premature_foreign_and_repeated_old_actions_do_not_change_session(self):
        session = GameSession.new()
        for action in ("wait", "restock", "hold", "accept", "refuse", "consent", "grant", "buyer", "unknown"):
            with self.subTest(stage="choose", action=action):
                self.assert_rejected_without_change(session, action)
        session.act("work")
        for action in ("work", "material", "none", "restock", "hold", "accept", "refuse"):
            with self.subTest(stage="waiting", action=action):
                self.assert_rejected_without_change(session, action)
        reach(session, 9)
        for action in ("wait", "work", "material", "none"):
            with self.subTest(stage="reply", action=action):
                self.assert_rejected_without_change(session, action)
        session.act("hold")
        for action in ("hold", "restock", "wait", "none"):
            with self.subTest(stage="done", action=action):
                self.assert_rejected_without_change(session, action)

    def test_restock_moves_real_source_material_without_rewriting_old_order(self):
        for variant, intervention, use in (("A", "work", "independent"),
                                           ("B", "none", "set"),
                                           ("B", "material", "independent")):
            with self.subTest(variant=variant, intervention=intervention, use=use):
                session = GameSession.new(variant=variant, buyer_use=use)
                session.act(intervention)
                reach(session, 9)
                before = session.world.snapshot()
                facts = session.world.facts(ORDER_ID)
                total = session.world.conservation()
                view = session.act("restock")
                self.assertEqual(view["stage"], "restocking")
                self.assertEqual(view["day"], 9)
                self.assertEqual(session.world.stocks["west"], before["stocks"]["west"] - 1)
                self.assertEqual(session.world.stocks["town"], before["stocks"]["town"])
                cargos = list(session.world.pending.values())
                self.assertEqual(len(cargos), 1)
                self.assertEqual((cargos[0].kind, cargos[0].origin, cargos[0].destination,
                                  cargos[0].amount, cargos[0].due), ("material", "west", "town", 1, 12))
                self.assert_rejected_without_change(session, "restock")
                self.assert_rejected_without_change(session, "hold")
                self.assertEqual(session.act("wait")["day"], 10)
                session = roundtrip(session)
                view = session.act("wait")
                self.assertEqual(view["day"], 12)
                self.assertEqual(view["stage"], "done")
                self.assertEqual(view["actions"], [])
                self.assertEqual(session.world.stocks["town"], before["stocks"]["town"] + 1)
                self.assertEqual(session.world.pending, {})
                self.assertEqual(session.world.conservation(), total)
                after = session.world.facts(ORDER_ID)
                for key in ("produced", "work_used", "accepted", "confirmed", "owed", "decision"):
                    self.assertEqual(after[key], facts[key])

    def test_hold_finishes_choice_without_world_change(self):
        for variant in ("A", "B"):
            session = GameSession.new(variant=variant)
            session.act("none")
            reach(session, 9)
            before = session.world.snapshot()
            view = session.act("hold")
            self.assertEqual(session.world.snapshot(), before)
            self.assertEqual(view["day"], 9)
            self.assertEqual(view["stage"], "done")
            self.assertEqual(view["actions"], [])

    def test_json_save_during_person_cargo_reply_and_restock_replays_same_session(self):
        for variant, intervention, checkpoint in (("A", "work", 1), ("B", "material", 1),
                                                   ("A", "none", 4), ("B", "none", 7),
                                                   ("A", "material", 8)):
            with self.subTest(variant=variant, intervention=intervention, checkpoint=checkpoint):
                session = GameSession.new(variant=variant)
                session.act(intervention)
                reach(session, checkpoint)
                resumed = roundtrip(session)
                self.assertEqual(resumed.dump(), session.dump())
                self.assertEqual(resumed.view(), session.view())
                reach(session, 9)
                reach(resumed, 9)
                self.assertEqual(resumed.dump(), session.dump())
                session.act("restock")
                resumed.act("restock")
                session.act("wait")
                resumed.act("wait")
                resumed = roundtrip(resumed)
                self.assertEqual(resumed.dump(), session.dump())
                session.act("wait")
                resumed.act("wait")
                self.assertEqual(resumed.dump(), session.dump())

    def test_view_and_export_are_read_only_and_detached_from_live_state(self):
        session = GameSession.new()
        before = session.dump()
        view = session.view()
        view["order"]["confirmed_received"] = 999
        view["actions"].clear()
        dumped = session.dump()
        dumped["world"]["stocks"]["west"] = 999
        self.assertEqual(session.dump(), before)


if __name__ == "__main__":
    unittest.main()

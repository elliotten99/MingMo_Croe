import json
import unittest

from mingmo_core.civil_disputes import CASE, CLAIMANT, RECORD
from mingmo_core.world import World


class CivilInstitutions(unittest.TestCase):
    def test_school_place_appointment_execution_and_news_have_separate_owners(self):
        world = World.open_world(seed=1)
        world.advance_to(3)
        self.assertEqual(len(world.domain_state["education"]["students"]), 1)
        self.assertFalse(world.domain_state["society"]["appointments"])
        self.assertEqual(world.domain_state["justice"]["cases"][CASE]["outcome"], "pending")
        world.advance_to(5)
        self.assertEqual(len(world.domain_state["education"]["qualifications"]), 1)
        self.assertEqual(len(world.domain_state["society"]["appointments"]), 1)
        self.assertFalse(world.domain_state["governance"]["registrars"])
        self.assertEqual(world.domain_state["justice"]["cases"][CASE]["outcome"], "awaiting_execution")
        world.advance_to(7)
        self.assertEqual(world.domain_state["governance"]["civil_register"][RECORD], "confirmed")
        self.assertEqual(world.domain_state["justice"]["cases"][CASE]["outcome"], "awaiting_execution")
        saved = json.loads(json.dumps(world.snapshot()))
        world.advance_to(9)
        self.assertEqual(world.domain_state["justice"]["cases"][CASE]["outcome"], "fulfilled")
        bulletin = {r["topic"] for r in world.view(CLAIMANT)["inbox"]}
        self.assertIn("appointment_bulletin", bulletin)
        self.assertNotIn("case_disposition", bulletin)
        world.advance_to(11)
        topics = [r["topic"] for r in world.view(CLAIMANT)["inbox"]]
        self.assertEqual(topics.count("case_disposition"), 1)
        other = World.from_snapshot(saved)
        other.advance_to(11)
        self.assertEqual(other.snapshot(), world.snapshot())

    def test_empty_school_leaves_real_execution_unstaffed(self):
        # Change only a real input at opening. The court remains free to issue its ruling.
        world = World.open_world(seed=1, domain_options={"education": {"teacher_slots": 0}})
        world.advance_to(11)
        states = world.domain_state
        self.assertFalse(states["education"]["qualifications"])
        self.assertFalse(states["society"]["appointments"])
        self.assertEqual(states["governance"]["civil_register"][RECORD], "disputed")
        self.assertEqual(states["justice"]["cases"][CASE]["outcome"], "execution_refused")
        self.assertEqual([n["payload"]["outcome"] for n in world.view(CLAIMANT)["inbox"]
                          if n["topic"] == "case_disposition"], ["execution_refused"])

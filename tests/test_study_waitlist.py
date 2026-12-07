import unittest

from mingmo_core.world import World


class StudyWaitlistTests(unittest.TestCase):
    def test_freed_place_goes_to_a_willing_candidate_and_does_not_create_an_office(self):
        world = World.open_world(edition=2)
        for day in range(1, 9):
            world.advance_to(day)
            school = world.domain_state["education"]
            active = sum(student["completed"] is None for student in school["students"].values())
            self.assertEqual(active + school["teacher_slots"], 1)
            if day == 4:
                restored = World.from_snapshot(world.snapshot())
        restored.advance_to(8)
        self.assertEqual(restored.snapshot(), world.snapshot())
        society = world.domain_state["society"]
        self.assertEqual(len(school["qualifications"]), 2)
        self.assertEqual(len(society["appointments"]), 1)
        self.assertEqual(len(society["qualified_reserve"]), 1)
        applicant, record = next(iter(society["qualified_reserve"].items()))
        self.assertNotIn(applicant, society["appointments"])
        self.assertLess(school["students"][applicant]["completed"], record["received"])
        self.assertTrue(any(row["topic"] == "recorded_as_candidate" for row in world.view(applicant)["inbox"]))

    def test_no_consent_or_no_teacher_does_not_create_a_qualification(self):
        for options, expected_qualifications, expected_waiting in (
            ({"society": {"willing_to_wait_for_study": []}}, 1, 0),
            ({"education": {"teacher_slots": 0}}, 0, 2),
        ):
            with self.subTest(options=options):
                world = World.open_world(edition=2, domain_options=options)
                world.advance_to(20)
                school = world.domain_state["education"]
                self.assertEqual(len(school["qualifications"]), expected_qualifications)
                self.assertEqual(len(school["waiting_for_study"]), expected_waiting)
                self.assertEqual(world.domain_state["society"]["qualified_reserve"], {})

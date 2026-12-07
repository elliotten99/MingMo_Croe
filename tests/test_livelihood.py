import unittest

from mingmo_core.livelihood import migration_size, settlement


def settle(**changes):
    inputs = dict(people=12, base_people=12, base_yield=9, base_need=12,
                  available=2, season_percent=100, shock_percent=100,
                  previous_shortfall=0)
    return settlement(**(inputs | changes))


class LivelihoodTests(unittest.TestCase):
    def test_residents_consume_only_stock_and_actual_output(self):
        self.assertEqual(settle(), dict(produced=9, consumed=11, unmet=1, able_workers=12, need=12))
        self.assertEqual(settle(people=6, available=0),
                         dict(produced=5, consumed=5, unmet=1, able_workers=6, need=6))
        self.assertEqual(settle(people=0),
                         dict(produced=0, consumed=0, unmet=0, able_workers=0, need=0))

    def test_previous_shortfall_reduces_available_labour_without_removing_residents(self):
        for previous, workers in ((0, 12), (6, 9), (12, 6), (1000, 6)):
            with self.subTest(previous=previous):
                result = settle(base_yield=12, previous_shortfall=previous, available=100)
                self.assertEqual(result, dict(produced=workers, consumed=12, unmet=0,
                                              able_workers=workers, need=12))

    def test_season_and_shock_scale_output_before_one_rounding(self):
        self.assertEqual(settle(base_yield=12, season_percent=150, shock_percent=50)["produced"], 9)
        self.assertEqual(settle(people=1, base_yield=1, season_percent=1, shock_percent=1)["produced"], 1)
        for change in (dict(season_percent=0), dict(shock_percent=0), dict(base_yield=0)):
            with self.subTest(change=change):
                result = settle(**change)
                self.assertEqual((result["produced"], result["consumed"], result["unmet"]), (0, 2, 10))

    def test_migration_needs_persistent_shortfall_and_actual_seats(self):
        self.assertEqual(migration_size(100, min(0, 8), 20, 20), 0)
        for people, unmet, spare, capacity, expected in (
                (0, 8, 8, 8, 0), (100, 8, 0, 8, 0), (100, 8, 8, 0, 0),
                (100, 2, 6, 5, 2), (100, 8, 3, 5, 3), (100, 8, 6, 5, 5),
                (100, 100, 100, 100, 10), (3, 100, 100, 100, 1)):
            with self.subTest(people=people, unmet=unmet, spare=spare, capacity=capacity):
                self.assertEqual(migration_size(people, unmet, spare, capacity), expected)

    def test_only_nonnegative_whole_counts_and_defined_reference_rates(self):
        for change in (dict(people=True), dict(base_people=0), dict(available=-1),
                       dict(season_percent=0.5), dict(shock_percent=101), dict(previous_shortfall=-1)):
            with self.subTest(change=change), self.assertRaises(ValueError):
                settle(**change)
        with self.assertRaises(ValueError):
            migration_size(10, 1, True, 1)

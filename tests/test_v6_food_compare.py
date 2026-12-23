"""Compare synthetic reports produced by the ordinary food audit."""
from copy import deepcopy
import unittest
from unittest.mock import patch

if __package__:
    from .test_v6_food_loop import food, records
else:
    from test_v6_food_loop import food, records
import v6_food_compare as compare


def report(core, caps, meal=0):
    rows = records(caps)
    rows[0]['header'].update(source=core * 64, config='config-' + core)
    if meal:
        rows[-1]['accounts']['a']['Produced'] = meal
        rows[-1]['frame']['local/a']['Numbers']['eaten'] = meal
        rows[-1]['frame']['diet/a']['Numbers']['food_eaten'] = meal
    key = dict(food.panel.identity('normal', 0), core_sha256=core * 64)
    with patch.object(food.panel, 'check_atlas'), patch.object(food.panel, 'identity', return_value=key):
        return food.daily(rows, dict(key, days=len(caps), interrupted=False, raw_sha256=core * 64))


class CompareTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.before = report('a', [0, 0])
        cls.after = report('b', [0, 1], meal=1)

    def test_signed_changes_and_cumulative_food(self):
        result = compare.compare(self.before, self.after)
        self.assertEqual(result['before']['open_zero_sites'], ['a'])
        self.assertEqual(result['after']['open_zero_sites'], [])
        self.assertEqual(result['after']['provenance']['config'], 'config-b')
        self.assertEqual(result['difference']['totals']['zero_days'], -1)
        self.assertEqual(result['difference']['totals']['recoveries'], 1)
        self.assertEqual(result['before']['food']['gap'], 76)
        self.assertEqual(result['difference']['food']['gap'], -1)
        self.assertEqual(result['difference']['food']['eaten'], 1)
        self.assertEqual(result['difference']['food']['output'], 1)

    def test_exit_is_not_open_zero(self):
        result = compare.compare(self.before, report('c', [0, None]))
        self.assertEqual(result['after']['open_zero_sites'], [])
        self.assertEqual(result['difference']['food']['gap'], -2)

    def test_incompatible_inputs(self):
        for field, value in dict(core_sha256='a'*64, runner_sha256='c'*64, seed=1, whole=True,
                                 days=1, start_year=1628, yield_bp=0, interrupted=True,
                                 fixed_reserve=True, reaches={'a': 1}, pace_bp=1).items():
            with self.subTest(field=field), self.assertRaises(ValueError):
                compare.compare(self.before, dict(self.after, manifest=dict(self.after['manifest'], **{field: value})))

    def test_incompatible_reports(self):
        for change in ('version', 'region', 'date', 'totals'):
            other = deepcopy(self.after)
            if change == 'version':
                other['version'] = 'other'
            elif change == 'region':
                other['regions']['new'] = other['regions'].pop('a')
            elif change == 'date':
                other['food']['daily'][0]['day'] = 2
            else:
                other['totals']['open_zero'] = 1
            with self.subTest(change=change), self.assertRaises(ValueError):
                compare.compare(self.before, other)

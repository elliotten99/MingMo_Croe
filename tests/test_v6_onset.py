from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'tools'))
from v6_onset import Decisions


def frame(day, cap, grain=0, light=3, **kwargs):
    n = dict(day=day, opened_people=5, house_work_cap=cap, grain_after_ration=grain,
             house_light_fit=light, harvest_gap=3, need=1, eaten=0)
    n.update(kwargs)
    return {'local/a': dict(Numbers=n), 'granary/a': dict(Numbers={'budget': 4})}


def order(day, **extra):
    return dict(Text={'buyer': 'a', 'purchase_intent': 'p'},
                Numbers=dict(ordered_day=day, **extra))


class DecisionTests(unittest.TestCase):
    def test_preceding_positive_days_only_and_no_future_knowledge(self):
        cuts = Decisions(['a'])
        rows = [frame(1, 2), frame(2, 1), frame(3, 0, grain=5), frame(4, 0, light=0),
                frame(5, 1, grain=1), frame(6, 0)]
        rows[1]['granary/order/x'] = order(2)
        rows[2]['granary/order/x'] = order(2, delivered_day=3)
        rows[4]['granary/order/x'] = order(5, refunded_day=5)
        rows[5]['granary/order/y'] = order(6)
        for d, row in enumerate(rows, 1):
            cuts.observe(row, d)
        windows = [dict(before=2, zero=dict(first=3, last=4)),
                   dict(before=5, zero=dict(first=6, last=6))]
        result = cuts.attach('a', windows)
        self.assertEqual(result['empty'], dict(lost=1, retained=1))
        self.assertEqual(result['stocked'], dict(lost=1, retained=0))
        a, b = [w['onset'] for w in windows]
        self.assertEqual((a['prior']['orders_open'], b['prior']['orders_open']), (1, 0))
        self.assertEqual((a['first_no_light'], b['first_no_light']), (4, None))
        self.assertEqual((a['first']['light'], a['first']['budget']), (3, 4))
        self.assertEqual(b['signed_while_zero'], 1)

    def test_opening_exit_and_reentry_are_not_lost_work(self):
        cuts = Decisions(['a'])
        for day, row in enumerate([frame(1, 0), frame(2, 1), frame(3, 0, opened_people=0), frame(4, 0)], 1):
            cuts.observe(row, day)
        spans = [dict(before=None, zero=dict(first=d, last=d)) for d in (1, 4)]
        result = cuts.attach('a', spans)
        self.assertFalse(sum(sum(v.values()) for v in result.values()))
        self.assertIsNone(spans[1]['onset']['prior'])

    def test_invalid_stock_or_signature_fails(self):
        for x in [-1, None, False]:
            with self.assertRaises(ValueError):
                Decisions(['a']).observe(frame(1, 1, grain=x), 1)
        for x in [order(2), order(1, delivered_day=2)]:
            with self.assertRaises(ValueError):
                Decisions(['a']).observe(dict(frame(1, 1), **{'granary/order/x': x}), 1)

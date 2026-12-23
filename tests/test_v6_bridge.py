"""Falsifying cases for V6-005's opening food comparison."""
from copy import deepcopy
import gzip
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'tools'))
import v6_bridge as bridge
if __package__:
    from .test_v6_food_loop import records
else:
    from test_v6_food_loop import records


def example(days=31):
    rows = records([1] * days)
    opening = rows[0]
    for site, spec in opening['header']['regions'].items():
        seasons = [1] if site == 'a' else [2]
        spec.update(People=2, NeedPerMonth=60, HarvestMonths=seasons, YieldPerMonth=80,
                    YieldByMonthBp=[5000 if m in seasons else 0 for m in range(1, 13)])
        spec['Numbers'].update({'sector_enabled': 1, 'ecology/fish': 4, 'ecology/livestock': 2})
        account = opening['accounts'][site]
        account.update(SectorStock=dict(fish=1, livestock=2))
        opening['frame']['diet/'+site] = dict(Numbers=dict(fresh=1, salted=0, live=2, meat=0))
        source = {k+'/'+kind: units for kind, units in [('fish', 4), ('livestock', 2)]
                  for k in ('opening', 'capacity', 'standing')}
        opening['frame']['resource/'+site] = dict(Numbers=source)
    return rows


class BridgeTests(unittest.TestCase):
    def setUp(self):
        self.enterContext(patch.object(bridge.panel, 'check_atlas'))
        self.path = Path(self.enterContext(tempfile.TemporaryDirectory())) / 'run.jsonl.gz'

    def write(self, rows):
        key = bridge.panel.identity('normal', 0)
        rows[0]['header']['source'] = key['core_sha256']
        with gzip.open(self.path, 'wt', encoding='utf-8') as f:
            for row in rows:
                print(json.dumps(row), file=f)
        meta = dict(key, days=len(rows)-1, interrupted=False, raw_sha256=bridge.panel.digest(self.path))
        self.path.with_name('run.manifest.json').write_text(json.dumps(meta), encoding='utf-8')

    def check(self, rows):
        self.write(rows)
        return bridge.analyze(self.path)

    def test_last_meal_excludes_harvest_and_does_not_duplicate_fish(self):
        rows = example()
        rows[0]['accounts']['store'] = dict(Produced=0, Grain=0, relief_grain=3, SectorStock={})
        for row in rows[1:]:
            row['accounts']['a']['Produced'] = 1 + (2000 if row['day'] >= 30 else 0)
        rows[1]['frame']['local/a']['Numbers']['eaten'] = 1
        rows[1]['frame']['diet/a']['Numbers']['food_eaten'] = 1
        rows[30]['frame']['local/a']['Numbers']['prod_grain_posted'] = 2000
        rows[30]['batch']['Regions']['a'].update(Produced=2000, Consumed=1)
        rows[30]['batch']['Facts']['environment'][0]['Numbers']['production'] = 2000
        result = self.check(rows)
        opening = result['reference']
        self.assertEqual((opening['batch_balance'], opening['daily_balance']), (3, 3-19*60))
        self.assertEqual((opening['nominal_12_seasons'], opening['need_12_periods']), (40*19, 60*19*12))
        x = result['observed']
        self.assertEqual((x['through'], x['posted_after_meal'], x['non_grain']), (30, 2000, 1))
        self.assertEqual((x['minimum_gap'], x['ideal_gap']), (19*60-4, 19*60-3-2*19))
        self.assertEqual(x['ideal_first_deficit'], 2)
        self.assertEqual(result['regions']['b']['cut'], 60)
        self.assertIsNone(result['regions']['b']['grain'])

    def test_zero_crop_is_a_cut_and_adequate_opening_disproves_shortfall(self):
        rows = example()
        rows[0]['accounts']['store'] = dict(Produced=0, Grain=19*60, relief_grain=0, SectorStock={})
        result = self.check(rows)
        self.assertEqual(result['regions']['a']['grain'], 0)
        self.assertEqual(result['observed']['ideal_gap'], 0)
        self.assertIsNone(result['observed']['first_deficit'])
        self.assertEqual(result['observed']['eaten'], 0)
        # A shorter verified archive cannot answer the through-cut question.
        self.assertIsNone(self.check(rows[:30])['observed'])

    def test_later_first_crop_with_daily_demand_distinct_from_reference(self):
        rows = example(60)
        h = rows[0]
        for spec in h['header']['regions'].values():
            spec.update(NeedPerMonth=40, HarvestMonths=[2])
        rows[60]['batch'] = deepcopy(rows[30]['batch'])
        for fact in rows[30]['batch']['Facts']['environment']:
            fact['Numbers']['harvest'] = 0
        for fact in rows[60]['batch']['Facts']['environment']:
            fact['Numbers'].update(day=60, harvest=1)
            rows[60]['frame']['local/'+fact['Subject']]['Numbers']['prod_grain_posted'] = 0
        result = self.check(rows)
        self.assertEqual((result['reference']['batch_due'], result['reference']['daily_due']),
                         (40*19, 80*19))
        x = result['observed']
        # Livestock from D30 can be eaten. Fish from D60 cannot.
        self.assertEqual(x['resource_limits'], {'fish': 0, 'livestock': 19})
        self.assertEqual((x['through'], x['need'], x['ideal_gap']), (60, 120*19, 117*19))

    def test_reject_stale_or_incompatible_evidence(self):
        self.write(example())
        with self.path.open('ab') as f:
            f.write(b'\0')
        with self.assertRaisesRegex(ValueError, 'digest'):
            bridge.analyze(self.path)
        for broken in ('misdated', 'missing', 'reserve', 'age', 'garden', 'extra', 'rate', 'opening'):
            with self.subTest(broken=broken), self.assertRaises(ValueError):
                rows = example()
                h = rows[0]
                spec = h['header']['regions']['a']
                match broken:
                    case 'misdated': spec['HarvestMonths'] = [2]
                    case 'missing': del h['frame']['resource/b']
                    case 'reserve': h['frame']['diet/b']['Numbers']['live'] = 3
                    case 'age': h['frame']['resource/a']['Numbers']['age/fish'] = 1
                    case 'garden': h['frame']['garden/a'] = {}
                    case 'extra': h['accounts']['store'] = dict(Produced=0, Grain=0, relief_grain=0,
                                                               SectorStock=dict(fish=1))
                    case 'rate': spec['YieldByMonthBp'][0] = -1
                    case 'opening': spec['People'] = 4
                self.check(rows)

    def test_resource_timing_and_closed_seasons(self):
        # Only earlier postings count. A newly matured lot needs a later
        # eligible posting before it can be eaten.
        fish = lambda d: bridge.extractable('fish', 4, d)
        self.assertEqual([fish(d) for d in (60, 61, 120, 121, 181, 210)], [0, 3, 3, 3, 3, 3])
        self.assertGreater(fish(211), 3)
        self.assertEqual(bridge.extractable('livestock', 3, 180), 2)
        self.assertEqual(bridge.extractable('fish', 1, 211), 0)

    def test_harvest_crosses_year_and_extended_winter_only_once(self):
        winter = next(i for i in range(1, 100) if bridge.panel.season_window(i)['part'] == 2)
        cuts = bridge.calendar((1, 11), (winter+1)*30)
        self.assertEqual(cuts[-2:], [(winter-2)*30, (winter+1)*30])
        self.assertEqual(bridge.calendar((1, 11), (winter+1)*30-1), cuts[:-1])

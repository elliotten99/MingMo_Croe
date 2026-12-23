"""Counterexamples for the meal ceiling and regional work/harvest observations."""
import gzip
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'tools'))
import v6_food_loop as food
if __package__:
    from .test_v6_work_windows import fixture
else:
    from test_v6_work_windows import fixture


def records(caps):
    rows = fixture(caps)
    for row in rows:
        for account in row['accounts'].values():
            account.update(relief_grain=0, Produced=0)
        day = row['day']
        if not day:
            row.update(pending={}, frame={})
            continue
        for site, local in food.panel.entries(row, 'local/'):
            n = local['Numbers']
            n.update(paced_grain=0, prod_prep=0, house_care_pool=3, house_full_limit=1,
                     house_choice_day=1, prod_farm_days=0)
        if day == 30:
            sites = row['accounts']
            monthly = {s: dict(Produced=0, Need=60, Consumed=0) for s in sites}
            industry = {s: dict(FoodDelivered=0) for s in sites}
            env = []
            for site in sites:
                row['frame']['local/'+site]['Numbers']['prod_grain_posted'] = 0
                env.append(dict(Topic='region_environment_settled', Subject=site,
                                Numbers=dict(day=day, harvest=int(site == 'a'), production=0)))
            row['batch'] = dict(Regions=monthly, Industry=industry, Facts=dict(environment=env))
    return rows


class FoodLoopTests(unittest.TestCase):
    def setUp(self):
        self.enterContext(patch.object(food.panel, 'check_atlas'))
        self.key = food.panel.identity('normal', 0)
        self.key.update(core_sha256='a'*64)
        self.enterContext(patch.object(food.panel, 'identity', return_value=self.key))

    def report(self, rows):
        return food.daily(rows, dict(self.key, days=len(rows)-1))

    def test_onset_uses_same_checked_windows(self):
        rows = records([1, 1, 0, 1])
        for row in rows[1:]:
            for _, local in food.panel.entries(row, 'local/'):
                local['Numbers'].update(grain_after_ration=0, harvest_gap=4, house_light_fit=1)
        result = food.daily(rows, dict(self.key, days=4), onset=True)
        a = result['regions']['a']
        self.assertEqual(a['previous_meal']['empty'], dict(lost=1, retained=1))
        self.assertIsNone(a['windows'][0]['onset']['first_no_light'])
        self.assertEqual(result['regions']['b']['previous_meal']['empty']['retained'], 3)

    def test_meals_before_harvest_and_running_peak(self):
        rows = records([1]*31)
        rows[0]['accounts']['store'] = dict(Grain=0, relief_grain=10, Produced=12)
        for row in rows[1:]:
            row['accounts']['store'] = dict(Grain=0, relief_grain=0, Produced=12)
            row['accounts']['a']['Produced'] = 1 if row['day'] < 30 else 1201
        # One non-grain meal already credited to Produced. A stale posting on D1
        # gives no supply. The D30 crop is first available at D31.
        rows[1]['frame']['local/a']['Numbers'].update(eaten=1, paced_grain=1, prod_grain_posted=500)
        rows[1]['frame']['diet/a']['Numbers']['food_eaten'] = 1
        rows[30]['frame']['local/a']['Numbers']['prod_grain_posted'] = 1200
        rows[30]['batch']['Regions']['a'].update(Produced=1200, Consumed=1)
        rows[30]['batch']['Facts']['environment'][0]['Numbers']['production'] = 1200
        result = self.report(rows)['food']
        self.assertEqual((result['opening'], result['first_deficit'], result['peak_day']), (10, 1, 30))
        self.assertEqual(result['minimum_gap'], 30*38-11)
        first, last = result['daily'][0], result['daily'][-1]
        self.assertEqual((first['ceiling'], first['paced'], first['other']), (11, 1, 36))
        self.assertEqual((result['daily'][29]['ceiling'], last['ceiling']), (11, 1211))
        self.assertEqual(last['minimum_gap'], result['minimum_gap'])
        self.assertEqual(result['gap_above_minimum'], 31*38-1-result['minimum_gap'])

    def test_zero_yield_and_return_without_work(self):
        rows = records([1, 0, 1, 1] + [0]*26)
        rows[1]['frame']['local/a']['Numbers'].update(prod_farm=1, weather_farm_lost=food.panel.SHIFT)
        rows[2]['frame']['local/a']['Numbers'].update(house_care_hold=3)
        rows[3]['frame']['local/a']['Numbers'].update(prod_prep=1)
        for row in rows[4:]:
            row['frame']['local/a']['Numbers']['prod_farm_days'] = 1
        rows[4]['frame']['local/a']['Numbers']['prod_farm'] = 1
        result = self.report(rows)
        self.assertIsNone(result['sowing'])
        a = result['regions']['a']
        first, second = a['windows']
        self.assertEqual(a['nodes'][first['before']]['farm_seconds'], 0)
        self.assertEqual(a['nodes'][2]['limit'], 'care')
        self.assertEqual(first['recovery']['first'], 3)
        self.assertEqual(first['recovery']['food']['first_farm_day'], 4)
        self.assertEqual(first['recovery']['food']['prod_prep'], 1)
        self.assertEqual(first['recovery']['channels']['field_seconds']['observed_days'], 0)
        self.assertEqual(second['last_farm_day_before'], 4)
        self.assertEqual(second['zero']['next_harvest_day'], 30)
        self.assertEqual(a['harvests'][30]['grain'], 0)
        self.assertEqual(a['food']['farm_seconds'], food.panel.SHIFT)
        self.assertEqual(a['nodes'][4]['prior_close']['day'], 3)

    def test_no_farm_carryover_across_relapse_or_exit(self):
        rows = records([1, 0, 1, 0, None, 0])
        for row in rows[1:]:
            row['frame']['local/a']['Numbers']['prod_farm_remainder'] = 60
        rows[1]['frame']['local/a']['Numbers'].update(prod_farm=1, weather_farm_lost=food.panel.SHIFT-60)
        result = self.report(rows)['regions']['a']
        first, second, third = result['windows']
        self.assertEqual(first['last_farm_day_before'], 1)
        self.assertIsNone(first['recovery']['food']['first_farm_day'])
        self.assertIsNone(second['last_farm_day_before'])
        self.assertIsNone(third['before'])
        self.assertIsNone(third['zero']['next_harvest_day'])
        self.assertEqual(result['food']['farm_seconds'], 60)

    def test_missing_and_impossible_observations(self):
        for broken in ('pacing', 'output', 'overlap', 'stale', 'sowing', 'batch', 'farm_days', 'meal', 'clock',
                       'negative', 'deferred', 'settlement', 'unsettled', 'sowing_option'):
            with self.subTest(broken=broken), self.assertRaises(ValueError):
                rows = records([1]*30)
                n = rows[1]['frame']['local/a']['Numbers']
                match broken:
                    case 'pacing': del n['paced_grain']
                    case 'output': rows[1]['accounts']['a']['Produced'] = 1
                    case 'overlap': n.update(prod_prep=1, prod_farm=1)
                    case 'stale': del rows[1]['frame']['local/a']
                    case 'sowing': rows[1]['frame']['sowing/a'] = {}
                    case 'batch': rows[30]['batch']['Regions']['a']['Produced'] = 10
                    case 'farm_days': n['prod_farm_days'] = 1
                    case 'meal': n.update(eaten=1)
                    case 'clock': rows[1]['date'] = 'wrong'
                    case 'negative': rows[0]['accounts']['a']['relief_grain'] = -1
                    case 'deferred': n['paced_grain'] = 3
                    case 'settlement': rows[1]['frame']['settlement/a'] = dict(Numbers=dict(field_seconds=1))
                    case 'unsettled': rows[0]['pending'] = {'grain': 2}
                    case 'sowing_option': rows[0]['options']['Parameters']['v5/sowing'] = dict(Numbers=dict(enabled=1))
                self.report(rows)

    def test_archive_pins_runner_core_and_bytes(self):
        path = Path(self.enterContext(tempfile.TemporaryDirectory())) / 'run.jsonl.gz'
        with gzip.open(path, 'wt', encoding='utf-8') as stream:
            for row in records([0]):
                print(json.dumps(row), file=stream)
        manifest = path.with_name('run.manifest.json')
        expected = dict(self.key, days=1, interrupted=False, raw_sha256=food.panel.digest(path))
        manifest.write_text(json.dumps(expected), encoding='utf-8')
        result = food.analyze(path)
        self.assertIsNone(result['regions']['a']['windows'][0]['before'])
        for change in (dict(raw_sha256='c'*64), dict(interrupted=True), dict(days=2), dict(seed=1),
                       dict(whole=True), dict(core_sha256='f'*64), dict(runner_sha256='f'*64)):
            with self.subTest(change=change), self.assertRaises(ValueError):
                manifest.write_text(json.dumps(expected | change), encoding='utf-8')
                food.analyze(path)

"""Counterexamples for V5 regional capacity spells and the surrounding evidence."""
import gzip
import hashlib
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'tools'))
import v6_work_windows as trace


def fixture(caps):
    # None marks an unpopulated dawn. Site b and all other controls never lose capacity.
    sites = 'abcdefghijklmnopqrs'
    regions = {s: dict(MarketContacts=[], Grain=0, Numbers={}) for s in sites}
    header = dict(source='a'*64, scenario='normal', whole=False, fixedReserve=False, config='config',
                  Version='test', baseline=trace.panel.BASELINE, regions=regions, routes={}, templates={},
                  StartMonth=1, basins={'huai_lower': dict(OpeningWater=81, Numbers={})},
                  startingGrain=dict.fromkeys(sites, 0), grainBasis='')
    options = dict(StartYear=1627, Seed=0, Shock=False, Profile='standard', Parameters={
        'world_baseline': dict(Text=dict(version=trace.panel.BASELINE)), 'earned_livelihood': dict(Numbers={})})

    def accounts(cap):
        return {s: dict(Grain=0, People=0 if s == 'a' and cap is None else 2) for s in sites}

    rows = [dict(day=0, date=trace.panel.closed_date(0), header=header, options=options,
                 accounts=accounts(caps[0]))]
    for day, cap in enumerate(caps, 1):
        frame = dict(clock=dict(Numbers=dict(day=day)))
        closing = accounts(caps[day] if day < len(caps) else cap)
        for s in sites:
            people = rows[-1]['accounts'][s]['People']
            local = dict(day=day, opened_people=people, closed_people=closing[s]['People'],
                         opening_grain=0, closing_grain=0, need=people, eaten=0, house_care_hold=1,
                         house_work_cap=(cap or 0) if s == 'a' else 1, house_full_fit=1, prod_farm=0)
            frame['local/' + s] = dict(Numbers=local, Text={'house_choice': 'recover'})
            frame['diet/' + s] = dict(Numbers=dict(food_eaten=0))
            frame['granary/' + s] = dict(Numbers=dict(seek=1, sale=0, budget=0, sold=0, purchased=0),
                                         Text=dict(stage='await_quote'))
        rows.append(dict(day=day, date=trace.panel.closed_date(day), frame=frame, batch=None, accounts=closing))
    return rows


class WorkWindowsTests(unittest.TestCase):
    def setUp(self):
        # This synthetic map has no route data. Keep all other V5 opening checks live.
        self.enterContext(patch.object(trace.panel, 'check_atlas'))
        self.key = dict(case='normal', core_sha256='a'*64, runner_sha256='b'*64, seed=0, start_year=1627,
                        baseline=trace.panel.BASELINE, whole=False, fixed_reserve=False, reaches={},
                        pace_bp=None, yield_bp=None)
        self.enterContext(patch.object(trace.panel, 'identity', return_value=self.key))

    def test_relapse_and_censored_return(self):
        rows = fixture([2, 0, 0, 1, 1, 0, 1])
        rows[1]['frame']['local/a']['Numbers'].update(advance_warning=1, prod_grain_posted=50)
        rows[3]['frame']['waiting/order'] = dict(Text=dict(region='a', kind='loan'), Numbers=dict(waiting=3))
        rows[3]['frame']['landing_order/a'] = dict(Text=dict(reason='no_free_cash'), Numbers=dict(free_silver=0))
        rows[4]['frame']['settlement/a'] = dict(Numbers=dict(day=4, field_seconds=0, grain_received=4))
        rows[5]['frame']['local/a']['Numbers'].update(prod_farm=1, weather_farm_lost=trace.panel.SHIFT-600)
        rows[5]['frame']['settlement/a'] = dict(Numbers=dict(day=5, field_seconds=600))
        rows[5]['frame']['carrier/a'] = dict(Numbers=dict(worked_today=100), Text=dict(assignment='through'))
        result = trace.daily(rows, dict(self.key, days=7))
        self.assertEqual(result['totals']['populated_days'], 7*19)
        self.assertEqual(result['regions']['b']['windows'], [])
        first, second = result['regions']['a']['windows']
        self.assertEqual((first['before'], first['zero']['first'], first['zero']['last']), (1, 2, 3))
        self.assertEqual((first['end'], first['end_day'], second['before']), ('relapse', 6, 5))
        self.assertEqual((second['end'], second['end_day']), ('right_censored', 7))
        work = first['recovery']
        self.assertEqual((work['first'], work['last'], work['days']), (4, 5, 2))
        self.assertEqual(work['channels']['field_seconds']['first_positive'], 5)
        self.assertEqual(work['channels']['worked_today']['observed_days'], 1)
        self.assertEqual(work['channels']['shop_seconds']['observed_days'], 0)
        nodes = result['regions']['a']['nodes']
        self.assertEqual(nodes[1]['advance_warning'], 1)
        self.assertIsNone(nodes[1]['batch_grain'])
        self.assertEqual((nodes[3]['waiting_units'], nodes[3]['reason']), (3, 'no_free_cash'))
        self.assertEqual((nodes[4]['grain_received'], nodes[4]['field_seconds']), (4, 0))
        self.assertIsNone(nodes[4]['worked_today'])
        self.assertIsNone(nodes[4]['house_resume_cap'])

    def test_care_offer_and_handling_are_independent_of_capacity(self):
        rows = fixture([1, 0, 1])
        first = rows[1]['frame']
        first['local/a']['Numbers'].update(eaten=1, prod_prep=1, house_care_pool=4, house_care_hold=3)
        first['landing_order/a'] = dict(Text=dict(reason='selected'))
        first['settlement/a'] = dict(Numbers=dict(field_seconds=0))
        second = rows[2]['frame']
        second['local/a']['Numbers'].update(house_full_fit=2, house_light_fit=3, house_care_pool=3,
                                            house_care_hold=3)
        second['work_shift/a'] = dict(Text=dict(result='no_free_worker'))
        second['settlement/a'] = dict(Numbers=dict(grain_received=2))
        result = trace.daily(rows, dict(self.key, days=3))['regions']['a']
        before, zero = (result['nodes'][i] for i in (1, 2))
        self.assertEqual((before['prod_prep'], before['field_seconds'], before['reason']), (1, 0, 'selected'))
        self.assertEqual((zero['house_work_cap'], zero['house_full_fit'], zero['house_care_hold']), (0, 2, 3))
        self.assertEqual((zero['result'], zero['handled_today']), ('no_free_worker', None))
        window, = result['windows']
        self.assertEqual(window['zero']['channels']['grain_received']['first_positive'], 2)
        self.assertEqual(window['recovery']['first'], 3)

    def test_unpopulated_is_neither_recovery_nor_relapse(self):
        rows = fixture([0, None, 1, 0, 1, None, 0, 0])
        out = trace.daily(rows, dict(self.key, days=8))['regions']['a']
        counts = out['counts']
        self.assertEqual((counts['recoveries'], counts['relapses'], counts['exits']), (1, 0, 2))
        first, second, third = out['windows']
        self.assertEqual((first['left'], first['before'], first['recovery']), ('opening', None, None))
        self.assertEqual((first['end'], first['end_day']), ('population_exit', 2))
        self.assertEqual((second['recovery']['days'], second['end_day']), (1, 6))
        self.assertEqual((third['left'], third['before']), ('unpopulated', None))
        self.assertEqual((third['end'], third['zero']['days']), ('right_censored', 2))
        self.assertIsNone(third['recovery'])

    def test_work_union_uses_effective_local_time_and_preserves_controls(self):
        rows = fixture([2, 1, 0, 3, 1, 1, 0])
        for day in range(1, len(rows)):
            for site in 'ab':
                frame = rows[day]['frame']
                frame['local/' + site]['Numbers'].update(prod_work_today=0)
                frame['carrier/' + site] = dict(Numbers=dict(day=day, worked_today=0))
        rows[1]['frame']['local/a']['Numbers'].update(prod_farm=1)
        rows[2]['frame']['local/a']['Numbers'].update(prod_farm=1, weather_farm_lost=trace.panel.SHIFT)
        rows[4]['frame']['local/a']['Numbers'].update(prod_farm=1, weather_farm_lost=5, prod_work_today=1)
        rows[4]['frame']['carrier/a']['Numbers']['worked_today'] = 54
        rows[5]['frame']['local/a']['Numbers'].update(prod_work_today_remainder=1)
        rows[6]['frame']['local/a']['Numbers'].update(prod_prep=1)
        rows[2]['frame']['local/b']['Numbers'].update(prod_work_today=1)
        out = trace.daily(rows, dict(self.key, days=7))
        a = out['regions']['a']
        self.assertEqual(a['nodes'][4]['farm_effective_seconds'], trace.panel.SHIFT-5)
        self.assertEqual(a['nodes'][4]['shop_effective_seconds'], trace.panel.SHIFT)
        self.assertIsNone(a['nodes'][4]['shop_seconds'])
        one, two = a['windows']
        self.assertEqual(one['last_work_before'], 1)
        self.assertEqual(two['last_work_before'], 5)
        self.assertEqual(one['recovery']['channels']['observed_work'],
                         dict(observed_days=3, positive_days=2, first_positive=4, last_positive=5))
        b, = out['regions']['b']['ordinary']
        self.assertEqual((b['days'], b['channels']['observed_work']['first_positive']), (7, 2))
        bands = out['activity']
        self.assertEqual((bands['uninterrupted']['days'], bands['uninterrupted']['unknown_days']), (18*7, 17*7))
        self.assertEqual(bands['uninterrupted']['positive_days'], 1)
        self.assertEqual(bands['returned']['positive_days'], 2)
        self.assertEqual(bands['zero']['days'], 2)
        self.assertEqual(bands['before_loss']['days'], 2)
        self.assertEqual(sum(b['days'] for b in bands.values()), out['totals']['populated_days'])

    def test_unknown_is_not_idleness_and_a_departure_ends_the_prior_run(self):
        rows = fixture([1, None, 1, 0, 1])
        rows[1]['frame']['settlement/a'] = dict(Numbers=dict(shop_seconds=3))
        rows[5]['frame']['carrier/a'] = dict(Numbers=dict(worked_today=5))
        result = trace.daily(rows, dict(self.key, days=5))
        track = result['regions']['a']
        self.assertEqual(len(track['ordinary']), 2)
        self.assertIsNone(track['windows'][0]['last_work_before'])
        self.assertIsNone(track['nodes'][3]['observed_work'])
        self.assertEqual(track['nodes'][5]['observed_work'], 1)
        self.assertEqual(result['activity']['uninterrupted']['days'], 18*5)
        self.assertEqual(result['activity']['before_loss']['days'], 1)
        self.assertEqual(result['activity']['partial_population']['positive_days'], 1)

    def test_bad_or_conflicting_work_evidence(self):
        for field, val in [('prod_farm', True), ('weather_farm_lost', trace.panel.SHIFT+1),
                           ('prod_work_today', -1), ('prod_work_today_remainder', trace.panel.SHIFT),
                           ('shop_seconds', 1), ('field_seconds', 1)]:
            with self.subTest(field=field), self.assertRaises(ValueError):
                rows = fixture([1])
                frame = rows[1]['frame']
                n = frame['local/a']['Numbers']
                n['prod_work_today'] = 0
                if field.endswith('_seconds'):
                    frame['settlement/a'] = dict(Numbers={field: val})
                else:
                    n[field] = val
                trace.daily(rows, dict(self.key, days=1))

    def test_broken_stream_cannot_create_a_recovery(self):
        for broken in ('gap', 'clock', 'short', 'extra', 'site', 'cap', 'balance', 'seed', 'whole', 'source'):
            with self.subTest(broken=broken), self.assertRaises(ValueError):
                rows = fixture([0, 0, 1])
                match broken:
                    case 'gap': del rows[2]
                    case 'clock': rows[2]['frame']['clock']['Numbers']['day'] = 1
                    case 'short': rows.pop()
                    case 'extra': rows.append(rows[-1])
                    case 'site': del rows[2]['frame']['local/a']
                    case 'cap': del rows[2]['frame']['local/a']['Numbers']['house_work_cap']
                    case 'balance': rows[2]['frame']['local/a']['Numbers']['opening_grain'] = 1
                    case 'seed': rows[0]['options']['Seed'] = 1
                    case 'whole': rows[0]['header']['whole'] = True
                    case 'source': rows[0]['header']['source'] = 'c'*64
                trace.daily(rows, dict(self.key, days=3))

    def test_archive_version_and_integrity(self):
        path = Path(self.enterContext(tempfile.TemporaryDirectory())) / 'test.jsonl.gz'
        manifest = path.parent / 'test.manifest.json'
        payload = b''.join(json.dumps(row).encode() + b'\n' for row in fixture([1, 0]))

        def save(data, **changes):
            path.write_bytes(gzip.compress(data))
            info = dict(self.key, days=2, interrupted=False, raw_sha256=hashlib.sha256(path.read_bytes()).hexdigest())
            manifest.write_text(json.dumps({**info, **changes}), encoding='utf-8')

        save(payload)
        self.assertEqual(trace.analyze(path)['totals']['open_zero'], 1)
        for field in ('core_sha256', 'runner_sha256', 'interrupted'):
            save(payload, **{field: True if field == 'interrupted' else 'c'*64})
            with self.assertRaises(ValueError):
                trace.analyze(path)
        save(payload, runner_sha256='c'*64)
        self.assertEqual(trace.analyze(path, expect_runner='c'*64)['totals']['zero_days'], 1)
        save(payload[:-1])
        with self.assertRaisesRegex(ValueError, 'incomplete'):
            trace.analyze(path)
        path.write_bytes(b'damaged')
        with self.assertRaisesRegex(ValueError, 'digest'):
            trace.analyze(path)


if __name__ == '__main__':
    unittest.main()

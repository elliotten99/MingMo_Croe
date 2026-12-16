from collections import Counter
import gzip
import hashlib
import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'tools'))
import v5_shortages as trace


def panel():
    header = dict(source='core', scenario='normal',
                  regions={'a': dict(MarketContacts=['b']), 'b': dict(MarketContacts=['a'])},
                  routes={k: dict(Origin=k[0], Destination=k[1], Capacity=1, TravelDays=2)
                          for k in ('ab', 'ba')})
    yield dict(day=0, header=header)
    for day in range(1, 5):
        frame = {}
        for site in header['regions']:
            buyer = site == 'a'
            need = 2 if buyer and day < 4 else 0
            n = dict(day=day, opened_people=2, need=need, eaten=int(buyer and day == 1),
                     paced_grain=int(buyer and day == 1), house_full_fit=1,
                     house_work_cap=int(not buyer or day in (1, 4)), prod_farm=0)
            frame['local/' + site] = dict(Numbers=n)
            frame['diet/' + site] = dict(Numbers=dict(food_eaten=0))
            market = dict(sale=int(not buyer), routine_sale=int(not buyer and day == 1),
                          seek=need, budget=1, sold=0, purchased=0)
            frame['granary/' + site] = dict(Numbers=market, Text=dict(stage='await_quote'))
        yield dict(day=day, frame=frame, batch=None,
                   accounts={s: dict(Grain=0, People=2) for s in header['regions']})


class ShortageTests(unittest.TestCase):
    manifest = dict(case='normal', core_sha256='core', days=4)

    def test_gap_work_and_meals(self):
        r = trace.daily(panel(), self.manifest)
        t = r['totals']
        self.assertEqual((t['gap'], t['deferred'], t['misses']), (5, 1, 2))
        self.assertEqual((t['zero_days'], t['zero_fit_days'], t['recoveries'], t['zero_tail']), (2, 0, 1, 0))
        self.assertEqual(r['first_days']['a']['miss'], 2)
        self.assertEqual(r['gap_units']['supply'], dict(direct_routine=1, direct_emergency_only=4))
        for axis in r['gap_units'].values():
            self.assertEqual(sum(axis.values()), 5)

    def test_local_shortfalls_and_waits_ignore_legacy_service_size(self):
        rows = list(panel())
        rows[0]['header']['routes']['ab']['Capacity'] = 0
        for row in rows[2:4]:
            row['frame']['local/a']['Numbers'].update(house_light_fit=2, house_full_fit=0)
            row['frame']['waiting/loan'] = dict(Text=dict(region='a',kind='loan'),
                Numbers=dict(waiting=1,waiting_days=row['day']-2))
        rows[4]['frame']['waiting/loan'] = dict(Text=dict(region='a',kind='loan'),
            Numbers=dict(waiting=0, waiting_days=2))
        out = trace.daily(iter(rows), self.manifest)
        self.assertEqual(out['gap_units']['supply'], dict(direct_routine=1,direct_emergency_only=4))
        self.assertEqual(out['first_days']['a']['zero_full'], 2)
        self.assertEqual(out['regions']['a']['waiting_without_full'], 2)
        self.assertEqual(out['regions']['a']['waiting_without_light'], 0)
        self.assertEqual(out['waiting']['loan']['unit_days'], 2)
        self.assertEqual(out['waiting']['loan']['at_close'], 0)

    def test_one_way_contact_and_missing_days(self):
        rows = list(panel())
        rows[0]['header']['routes'].pop('ab')
        self.assertEqual(trace.daily(iter(rows), self.manifest)['gap_units']['supply'], dict(remote_only=5))
        with self.assertRaisesRegex(ValueError, 'nonconsecutive'):
            trace.daily(iter(rows[:1] + rows[2:]), self.manifest)
        with self.assertRaisesRegex(ValueError, 'length'):
            trace.daily(iter(rows[:-1]), self.manifest)

    def test_deadline_and_distinct_order_events(self):
        first, counts, prior = {'a': {}}, Counter(), {}
        n = dict(offered=2, heard_day=1, expires=5, requested=2, ordered_day=2, unit_price=2,
                 dispatched_day=5, delivered_day=7, paid_day=9, grain=2, silver=4)
        for day, stage in enumerate(('visible', 'order', 'order', 'order', 'cargo',
                                     'cargo', 'remit', 'remit', 'paid', 'paid'), 1):
            t = dict(stage=stage, buyer='a', quote='test', back='ab')
            frame = {'granary/order/ba': dict(Numbers=n, Text=t)}
            prior, arrived = trace.orders(dict(frame=frame, day=day), prior,
                                          {'ab': dict(TravelDays=2)}, first, counts)
            self.assertEqual(arrived['a'], 2 if day == 7 else 0)
        self.assertEqual((counts['positive_seen'], counts['already_too_late']), (1, 0))
        self.assertEqual((counts['authorized_silver'], counts['received_silver']), (4, 4))
        self.assertEqual((counts['sent_grain'], counts['arrived_grain'], counts['transit_days']), (2, 2, 2))

    def test_positive_reply_cannot_return_before_expiry(self):
        n = dict(offered=4, heard_day=34, expires=48)
        t = dict(stage='visible', buyer='a', quote='test', back='ab')
        frame = {'granary/order/ba': dict(Numbers=n, Text=t)}
        counts = Counter()
        trace.orders(dict(frame=frame, day=34), {}, {'ab': dict(TravelDays=16)}, {'a': {}}, counts)
        self.assertEqual((counts['positive_seen'], counts['already_too_late']), (1, 1))
        self.assertEqual(counts['ordered'], 0)

    def test_manifest_digest(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / 'run.jsonl.gz'
            with gzip.open(path, 'wt') as out:
                for row in panel():
                    print(json.dumps(row), file=out)
            sha = hashlib.sha256(path.read_bytes()).hexdigest()
            (path.parent / 'run.manifest.json').write_text(json.dumps(dict(self.manifest, raw_sha256=sha)))
            self.assertEqual(trace.analyze(path)['totals']['gap'], 5)
            path.write_bytes(b'invalid')
            with self.assertRaisesRegex(ValueError, 'digest'):
                trace.analyze(path)

    def test_checkpoint_counters_are_cumulative(self):
        cols = 'people grain workforce idle_days arrived_grain actual_gap produced grant_cash missed_meals deferred_grain'.split()
        config = dict(kind='configuration', source='x', seed=0, scenario='x', variants=[], through=30,
                      columns=cols, check=[10, 30])
        rows = [config] + [dict(kind='checkpoint', day=d, people=4, grain=2, no_capacity=1, produced=0,
                                regions={'a': [4, 2, 0, d, 2, d, 0, 0, d, 0]}) for d in (10, 30)]
        with self.assertRaisesRegex(ValueError, 'incomplete'):
            trace.endurance(iter(rows))
        rows.append(dict(kind='finished', day=30))
        self.assertEqual(trace.endurance(iter(rows))['checks'][-1]['actual_gap'], 30)


if __name__ == '__main__':
    unittest.main()

"""Independent fixtures exercise the comparison protocol, never as historical runs."""
import copy
import json
import tempfile
import subprocess
from datetime import date, timedelta
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'tools'))
import v5_sources as w


class SourceTests(unittest.TestCase):
    def setUp(self):
        self.receipts = {}
        self.data = w.load()
        self.rows = {r['id']:r for r in self.data['records']}

    def test_transcription_only_and_calendar(self):
        summary = w.check(self.data)
        self.assertEqual('uncompared', summary['status'])
        self.assertFalse(summary['blind'])
        self.assertEqual(2, len(summary['candidates']))
        self.assertEqual(['1633-01-10','1633-02-07'], self.rows['west_lake']['window'])
        self.assertEqual(['1638-05-13']*2, self.rows['hengliang']['window'])
        self.assertEqual(159000, self.rows['guzhen']['lower_exclusive'])
        self.assertIn('chen2024.chongzhen_drought', self.data['used']['chen_drought'])
        self.assertNotIn('shanxi', summary['candidates'])

    def test_age_of_source_and_units_locked(self):
        for key,val in [('quote','改写'), ('window',['1632-12-01','1632-12-30']),
                        ('unit','water_unit'), ('criterion', {'min':0})]:
            with self.subTest(key=key):
                altered = copy.deepcopy(self.data)
                next(r for r in altered['records'] if r['id']=='west_lake')[key] = val
                with self.assertRaises(ValueError):
                    w.check(altered)

    def test_duplicate_source_not_an_extra_observation(self):
        for field in ['family','region','document']:
            other = dict(self.rows['hengliang'], **{field:self.rows['west_lake'][field]})
            with self.assertRaisesRegex(ValueError, 'independent'):
                w.independent([self.rows['west_lake'],other])

    def plan_run(self):
        # Fixtures are hypothetical later, newly measured place-level observations.
        plan = dict(catalog=w.PIN, sealed_utc='2028-01-01T00:00:00Z', core='1'*64,
                    input_sha256='2'*64, observer='3'*64, seeds=[0,5],
                    targets=['west_lake','hengliang'], used_families=['chen_drought'],
                    previously_viewed=[], boundary='fixed_local', fixed_targets=[])
        run = dict(plan=w.sha(plan), started_utc='2028-02-01T00:00:00Z',
                   core=plan['core'], input_sha256=plan['input_sha256'], observer=plan['observer'],
                   rows=[])
        for key in plan['targets']:
            rec = self.rows[key]
            for seed in plan['seeds']:
                for arm in ['continuous_1627','independent_year']:
                    row = {k:rec[k] for k in ('id','site','region','window','unit','metric')}
                    row.update(seed=seed,arm=arm)
                    start = '1627' if arm=='continuous_1627' else rec['window'][0][:4]
                    proof = dict(row,plan=run['plan'],start=start+'-01-01')
                    if key=='west_lake':
                        proof['local_snow_reported'] = {
                            (date(1633,1,10)+timedelta(days=i)).isoformat(): i<3 for i in range(29)}
                    else:
                        proof.update(visit_date='1638-05-13',traveller_present=True,vendor_present=True,
                                     complete_observation=True,
                                     transactions=[dict(salt_paid=True,prepared_food_received=True)])
                    self.receipts[w.sha(proof)] = proof
                    row.update(value=3 if key=='west_lake' else 1,evidence=w.sha(proof))
                    run['rows'].append(row)
        return plan, run

    def compare(self,plan,run):
        return w.compare(self.data,plan,run,w.sha(plan),self.receipts.get)

    def test_all_pairs_and_counterexample(self):
        plan,run = self.plan_run()
        self.assertEqual('within_scope',self.compare(plan,run)['status'])
        run['rows'][0]['value'] = 0
        with self.assertRaisesRegex(ValueError, 'dated receipt'):
            self.compare(plan,run)
        row = run['rows'][0]
        proof = self.receipts[row['evidence']]
        proof['local_snow_reported'] = dict.fromkeys(proof['local_snow_reported'],False)
        self.receipts[w.sha(proof)] = proof
        row['evidence'] = w.sha(proof)
        result = self.compare(plan,run)
        self.assertEqual('mismatch', result['status'])
        self.assertEqual(1,len(result['mismatches']))
        self.assertFalse(result['blind'])

    def test_missing_control_wrong_unit_or_scope(self):
        for k,v in [('unit','grain'),('site','浙江全区'),('window',['1632-12-01']*2),
                    ('value',None),('value',True),('value',-1),('arm','independent_year')]:
            plan,run = self.plan_run()
            run['rows'][0][k] = v
            with self.subTest(k=k), self.assertRaises(ValueError):
                self.compare(plan,run)
        plan,run = self.plan_run()
        run['rows'].pop()
        with self.assertRaises(ValueError):
            self.compare(plan,run)

    def test_previously_seen_forced_or_reused_input(self):
        for k,v in [('used_families',['xu_travels']),('fixed_targets',['west_lake']),
                    ('previously_viewed',['hengliang']),('targets',['west_lake','shanxi']),
                    ('sealed_utc','2028-02-01T00:00:00Z')]:
            plan,run = self.plan_run()
            plan[k] = v
            run['plan'] = w.sha(plan)
            with self.subTest(k=k), self.assertRaises(ValueError):
                self.compare(plan,run)

    def test_after_the_fact_changes_and_duplicate_evidence(self):
        plan,run = self.plan_run()
        pin = w.sha(plan)
        plan['seeds'] = [0]
        run['plan'] = w.sha(plan)
        with self.assertRaises(ValueError):
            w.compare(self.data,plan,run,pin,self.receipts.get)
        plan,run = self.plan_run()
        run['rows'][0]['evidence'] = run['rows'][1]['evidence']
        with self.assertRaises(ValueError):
            self.compare(plan,run)

    def test_missing_exposure_is_not_zero(self):
        _,run = self.plan_run()
        west = self.receipts[run['rows'][0]['evidence']]
        west['local_snow_reported'].pop('1633-01-18')
        with self.assertRaisesRegex(ValueError,'weather'):
            w.measure(self.rows['west_lake'],west)
        encounter = self.receipts[run['rows'][-1]['evidence']]
        encounter['traveller_present'] = False
        with self.assertRaisesRegex(ValueError,'traveller'):
            w.measure(self.rows['hengliang'],encounter)
        encounter.update(traveller_present=True, transactions=[
            dict(salt_paid=True,prepared_food_received=False),
            dict(salt_paid=False,prepared_food_received=True)])
        self.assertEqual(0,w.measure(self.rows['hengliang'],encounter))

    def test_offline_cli_refuses_missing_receipts_and_recomputed_pin(self):
        plan,run = self.plan_run()
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder)
            def save(name,data):
                (path/name).write_text(json.dumps(data),encoding='utf8')
            def call(*args):
                return subprocess.run([sys.executable,'-B',w.__file__,'--plan',str(path/'plan.json'),*args],
                                      capture_output=True,text=True)
            save('plan.json',plan)
            save('run.json',run)
            sealed = json.loads(call().stdout)
            self.assertEqual('uncompared', sealed['status'])
            args = ['--plan-sha256',sealed['plan'],'--run',str(path/'run.json'),'--evidence',folder]
            self.assertEqual(2,call(*args).returncode)
            for key,proof in self.receipts.items():
                save(key+'.json',proof)
            self.assertEqual(0,call(*args).returncode)
            row = run['rows'][-1]
            proof = self.receipts[row['evidence']]
            proof['transactions'] = []
            save(row['evidence']+'.json',proof)
            self.assertEqual(2,call(*args).returncode)
            row.update(evidence=w.sha(proof),value=0)
            save(row['evidence']+'.json',proof)
            save('run.json',run)
            self.assertEqual(1,call(*args).returncode)
            plan['observer'] = 'f'*64
            save('plan.json',plan)
            self.assertEqual(2,call(*args).returncode)

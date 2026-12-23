"""The panel reads a live world and rejects tampered underlying receipts."""
import gzip
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'tools'))


class PanelTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        env = mock.patch.dict(os.environ)
        env.start()
        cls.addClassCleanup(env.stop)
        os.environ.pop('MINGMO_V5_PANEL_CACHE', None)
        cls.tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.tmp.cleanup)
        cls.out = Path(cls.tmp.name)
        cls.cmd = [sys.executable, '-B', str(ROOT / 'tools/v5_panel.py'),
                   '--out', cls.tmp.name, '--cases', 'normal', '--days', '60']

    def test_freight_wait_spanning_closes(self):
        import v5_panel as panel
        # One stop 100 seconds into a one-day journey is still open at D3.
        n = dict(remaining_days=1, elapsed_seconds=100, stopped_seconds=172700,
                 days_stopped=2, **{'hold/86400/100':-1})
        panel.freight_clock(3,1,1,n,'stopped','in_transit',False,'lot')
        with self.assertRaisesRegex(ValueError,'freight arrival time'):
            panel.freight_clock(3,1,1,n,'in_transit','in_transit',False,'lot')
        n.update(remaining_days=0, elapsed_seconds=86400, elapsed_days=1, arrived_day=4,
                 arrived_at=345500, **{'hold/86400/100':259200})
        panel.freight_clock(4,1,1,n,'settled','settled',True,'lot')
        n['stopped_seconds'] += 86300
        with self.assertRaisesRegex(ValueError,'freight arrival time'):
            panel.freight_clock(4,1,1,n,'settled','settled',True,'lot')

    def test_grain_factor_introduction(self):
        import v5_panel as panel
        from collections import Counter
        from copy import deepcopy
        edge, seat = 'market_introduction/V/1', 'member/B/factor/1'
        key, vote = 'granary/order/'+edge, 'grain_choice/'+edge
        routes = {k:dict(TravelDays=1) for k in ('B>V','V>A','A>V','V>B')}
        offer = dict(Text=dict(out=edge,purpose='market_introduction',via='V',seller='A',buyer='B',
                     stage='visible',back='B>V',broker_leg='V>A',seller_leg='A>V',local_leg='V>B',quote='q'),
                     Numbers=dict(inquiry_day=1,heard_day=8,unit_price=2,offered=2))
        previous = dict(day=8,frame={key:offer,'local/B':dict(Numbers={})})
        order = deepcopy(offer)
        order['Text'].update(stage='order',subscriber='agent',purchase_intent='buy',purchase_seat=seat)
        order['Numbers'].update(requested=2,ordered_day=9,escrow=4,held_silver=4)
        decision = dict(Text=dict(actor='agent',intent='buy',seat=seat,out=edge,choice='sign',basis='q',prior=''),
                        Numbers=dict(day=9,risk=1,care=0,learned=0,heard=8,requested=2,days=5,first_meal_day=15,
                            blind=0,charge=4,budget=10,cover=0,unfilled=0,exposure=0,score=5,
                            **{'score:sign':5,'score:wait':1}))
        row = dict(day=9,frame={key:order,vote:decision,
             seat:dict(Text=dict(id='agent',region='B'),Numbers=dict(risk_basis=1,care_basis=0)),
             'local/B':dict(Numbers=dict(opened_people=5,house_care_pool=1,house_light_fit=1))})
        counts = Counter()
        panel.grain_factors(row,previous,counts,routes)
        self.assertEqual(1,counts['factor_signatures'])
        self.assertEqual(4,panel.custody(row,9,counts)[1][36000,'B','Silver'])
        for field in ('subscriber','purchase_intent','purchase_seat'):
            forged = deepcopy(row)
            del forged['frame'][key]['Text'][field]
            del forged['frame'][vote]
            with self.assertRaises(ValueError):
                panel.grain_factors(forged,previous,Counter(),routes)
        for name,field,value in [('local/B','house_care_offered',1),('local/B','journey_workers',1),
                                  ('local/B','canal_today',1),('local/B','house_present_light',0),
                                  (vote,'heard',9),(vote,'days',3),(vote,'blind',1),(key,'heard_day',7)]:
            forged = deepcopy(row)
            forged['frame'][name]['Numbers'][field] = value
            with self.assertRaises(ValueError):
                panel.grain_factors(forged,previous,Counter(),routes)
        autonomous_off = deepcopy(row)
        del autonomous_off['frame'][vote]
        for field in ('subscriber','purchase_intent','purchase_seat'):
            del autonomous_off['frame'][key]['Text'][field]
        panel.grain_factors(autonomous_off,previous,Counter(),routes,personal=False)
        aid = autonomous_off['frame'].pop(key)
        aid['Text'].update(out='food_relief/V%3EB',purpose='food_relief')
        panel.grain_factors(dict(day=9,frame={'granary/order/food_relief/V%3EB':aid}),previous,Counter(),routes)
        # Without a signer the offer can remain visible without tying up cash.
        idle = deepcopy(row)
        del idle['frame'][vote]
        idle['frame'][key] = deepcopy(offer)
        idle['frame']['local/B']['Numbers']['house_care_offered'] = 1
        panel.grain_factors(idle,previous,Counter(),routes)
        idle['frame'][key]['Numbers']['escrow'] = 4
        with self.assertRaises(ValueError):
            panel.grain_factors(idle,previous,Counter(),routes)

    def test_grain_factor_sealed_return(self):
        import v5_panel as panel
        from collections import Counter
        from copy import deepcopy
        key, memory = 'granary/order/A>B', 'grain_memory/A>B'
        routes = {'B>A':dict(TravelDays=1), 'A>B':dict(TravelDays=2)}
        token = 'homeward/granary%2Forder%2FA%3EB/345600'
        ticket = dict(Text=dict(charter='B>A',ticket=key),Refs=['A>B'],Numbers=dict(places=1,left_at=345600))
        order = dict(Text=dict(out='A>B',buyer='B',seller='A',edge='B>A',back='B>A',stage='order',
                     subscriber='agent',purchase_intent='buy',purchase_seat='member/B/factor/1',quote='q'),
                     Numbers=dict(ordered_day=3,order_sent_day=3,leg_start_day=3,leg_days=1,remaining=1,
                                  heard_day=2,unit_price=2,requested=2,escrow=4,held_silver=4))
        sent = dict(day=3,frame={key:deepcopy(order)})
        order['Text'].update(stage='sealed_return',sealed_homeward=token)
        order['Numbers'].update(leg_arrived_at=345600,unpresented_day=4,unpresented_at=345600,remaining=0)
        away = dict(day=4,frame={key:deepcopy(order),token:ticket,
                    'local/A':dict(Numbers=dict(house_light_fit=1,journey_workers=1))})
        road = dict(day=5,frame={key:deepcopy(order),token:ticket})
        order['Text']['stage'] = 'refunded'
        order['Numbers'].update(sealed_home_at=518400,refunded_day=6,refund=4,held_silver=0,escrow=0)
        receipt = dict(Text=dict(actor='agent',intent='buy',cause='q',outcome='unpresented'),
                       Numbers=dict(learned=6,turnaround=3,asked=2,received=0))
        home = dict(day=6,frame={key:order,memory:receipt,'returned/B>A':dict(Numbers=dict(places=1))})
        counts = Counter()
        for a,b in [(sent,away),(away,road),(road,home),(home,dict(day=7,frame={memory:receipt}))]:
            panel.grain_factors(b,a,counts,routes)
            holds, debits, credits = panel.custody(b,b['day'],counts)
            self.assertEqual((4 if b['day']<6 else 0,0,4 if b is home else 0),
                             (holds['Silver'],sum(debits.values()),credits['B','Silver']))
        self.assertEqual((1,1,0,0),tuple(counts['factor_'+k] for k in ('receipts','unpresented','declined','unsent')))
        def reject(old, new, change):
            bad = deepcopy(new)
            change(bad['frame'])
            with self.assertRaises(ValueError):
                panel.grain_factors(bad,old,Counter(),routes)
        reject(sent,away,lambda f:f['local/A']['Numbers'].update(house_present_light=1))
        reject(sent,away,lambda f:f[key]['Text'].update(return_courier='crew'))
        reject(sent,away,lambda f:f[key]['Numbers'].update(unpresented_at=345599))
        reject(sent,away,lambda f:f[token]['Refs'].clear())
        reject(sent,away,lambda f:f[token]['Text'].update(charter='A>B'))
        reject(away,road,lambda f:f.pop(key))
        reject(away,road,lambda f:f.pop(token))
        reject(away,road,lambda f:f.update({'homeward/copy':ticket}))
        reject(away,road,lambda f:f[key]['Text'].update(subscriber='other'))
        reject(away,road,lambda f:f.update({memory:receipt}))
        reject(away,road,lambda f:f[key]['Numbers'].update(held_silver=3))
        for field in ('broker_day','mandate_review_day','declined_day','dispatched_day','grain','refund'):
            reject(away,road,lambda f:f[key]['Numbers'].update({field:1}))
        reject(road,home,lambda f:f.pop('returned/B>A'))
        reject(road,home,lambda f:f['returned/B>A']['Numbers'].update(places=2))
        reject(road,home,lambda f:f.update({token:ticket}))
        reject(road,home,lambda f:f[key]['Numbers'].update(sealed_home_at=518399))
        reject(road,home,lambda f:f[key]['Numbers'].update(refund=3))
        reject(road,home,lambda f:f[memory]['Text'].update(outcome='declined'))
        # Erasing every marker of a failed handoff must not turn it into receipt.
        handed = deepcopy(sent['frame'][key])
        handed['Text']['stage'] = 'at_market'
        handed['Numbers'].update(broker_day=4,leg_arrived_at=345600,remaining=0)
        reject(sent,away,lambda f:f.update({key:handed}))
        accepted = deepcopy(away)
        accepted['frame'][key] = handed
        accepted['frame']['local/A']['Numbers'].update(house_present_light=1,house_care_offered=1)
        panel.grain_factors(accepted,sent,Counter(),routes)
        reject(sent,accepted,lambda f:f[key]['Numbers'].update(mandate_review_day=4))
        # A negative answer travels separately. An unposted letter expires locally.
        for outcome,stage in (('declined','decline'),('unsent','await_letter')):
            prior = deepcopy(sent)
            prior['day'] = 5
            before = prior['frame'][key]
            before['Text']['stage'] = stage
            if outcome=='declined':
                before['Numbers'].update(broker_day=4,declined_day=5)
            else:
                del before['Numbers']['order_sent_day']
                before['Numbers'].update(remaining=0,last_send_day=5)
            after = deepcopy(prior)
            after['day'] = 6
            item = after['frame'][key]
            item['Text']['stage'] = 'refunded'
            item['Numbers'].update(remaining=0,held_silver=0,escrow=0,refunded_day=6,refund=4)
            if outcome=='unsent':
                item['Numbers']['unsent_expired_day'] = 6
            after['frame'][memory] = deepcopy(receipt)
            after['frame'][memory]['Text']['outcome'] = outcome
            panel.grain_factors(after,prior,counts,routes)
            reject(prior,after,lambda f:f[memory]['Text'].update(outcome='unpresented'))
        self.assertEqual((3,1,1,1),tuple(counts['factor_'+k] for k in ('receipts','unpresented','declined','unsent')))
        late = deepcopy(road)
        late['day'] = 6
        with self.assertRaises(ValueError):
            panel.grain_factors(late,road,Counter(),routes)

    def test_return_letter_fee_moves_once(self):
        import v5_panel as panel
        from collections import Counter
        from copy import deepcopy
        wallet, key = 'member/c', 'granary/order/A>B'
        order = dict(Text=dict(buyer='B',seller='A',return_authority='signed',return_courier=wallet,
                               return_intent='post',stage='return_post',return_choice='entrust'),
                     Numbers=dict(order_sent_day=7,return_fee_limit=1))
        crew = dict(Text={'phase':'returning','region':'B','origin':'A','service':'A>B','member/0':wallet,
                          'post_order':key,'post_authority':'signed','post_intent':'post','post_courier':wallet},
                    Numbers=dict(hands=1,post_held=1))
        frame = {key:order,wallet:dict(Numbers=dict(wage_floor=1))}
        before = dict(Text=dict(phase='on_site'),Numbers={})
        debits, pay = Counter(), Counter()
        panel.return_post(7,frame,before,crew,debits,pay)
        panel.return_post(8,frame,crew,crew,debits,pay)
        self.assertEqual((dict(debits),dict(pay)),({(86400,'B','Silver'):1},{}))
        arrival = deepcopy(crew)
        arrival['Text']['phase']='home'
        arrival['Numbers'].update(post_held=0,post_paid=1,home_at=746000)
        order['Text']['stage']='at_market'
        order['Numbers'].update(return_received_at=746000,return_fee_paid=1)
        panel.return_post(9,frame,crew,arrival,debits,pay)
        self.assertEqual((dict(debits),dict(pay)),({(86400,'B','Silver'):1},{wallet:1}))
        for bad in (dict(post_held=1),dict(post_paid=0),dict(home_at=746001)):
            tampered = deepcopy(arrival)
            tampered['Numbers'].update(bad)
            with self.assertRaises(ValueError):
                panel.return_post(9,frame,crew,tampered,debits,pay)

    def test_escort_pack_and_home_fraction(self):
        import v5_panel as panel
        spec = dict(People=2, NeedPerMonth=5)
        self.assertEqual(panel.service_pack(spec,2,3),2)
        before = dict(hands=2,stock=2,fraction=50,eaten_parts=50)
        after = dict(scale=60,need_parts_today=16,served_parts_today=16,used_today=1,
                     used=1,eaten_parts=66,extra_parts=6,returned_grain=1,returned_fraction=6)
        self.assertEqual(panel.travel_meal(before,after,spec,True,True),1)
        for key in ('returned_fraction','returned_grain','used_today','extra_parts'):
            with self.subTest(key=key), self.assertRaisesRegex(ValueError,'escort'):
                panel.travel_meal(before,dict(after,**{key:0}),spec,True,True)
        before['stock'] = 1
        after.update(served_parts_today=10,eaten_parts=60,extra_parts=0,missed_parts=6,
                     returned_grain=0,returned_fraction=0)
        self.assertEqual(panel.travel_meal(before,after,spec,True,True),0)

    def test_local_release_and_personal_wages(self):
        from collections import Counter
        import v5_panel as panel
        seat = 'member/A/household/1'
        terms = dict(employer='A', undertaking='hire_here', service='B>A')
        offer = dict(hands=2, escrow=5, pack=0, journey_days=0, **{'rate/1':2,'rate/2':3})
        prior = dict(frame={'work_offer/A':dict(Numbers=offer, Text=terms)})
        shift = dict(day=2,hands=1,offered=2,escrow=5,pack=0,released_cash=3,released_grain=0,
                     committed=2,paid=2,seconds_per_worker=panel.SHIFT,work_seconds=panel.SHIFT,**{'wage/0':2})
        wallet = dict(index=1,savings=2,earned=2)
        row = dict(day=2,frame={
            'local/A':dict(Numbers=dict(initiative_workers=1)),
            'work_shift/A':dict(Numbers=shift,Text=dict(terms,**{'member/0':seat})),
            seat:dict(Numbers=wallet)})
        _, credits = panel.service_accounts(row,prior,{'A':{}},Counter())
        self.assertEqual(credits['A','Silver'],3)
        for record,key in [(shift,'released_cash'),(shift,'paid'),(wallet,'savings')]:
            with self.subTest(key=key), self.assertRaises(ValueError):
                record[key] += 1
                panel.service_accounts(row,prior,{'A':{}},Counter())
            record[key] -= 1

    def test_directed_river_receipts_and_multiday_cache_key(self):
        import v5_panel as panel
        out = self.out/'river'
        subprocess.run(self.cmd[:4]+[str(out),'--cases','normal','--days','35','--whole',
                       '--reach','middle_yangzi:lower_yangzi:24'],check=True)
        rule = {'middle_yangzi':{'downstream':'lower_yangzi','travel_days':24}}
        raw=panel.lookup(out,panel.identity('normal',0,whole=True,reaches=rule),35)
        self.assertIsNotNone(raw)
        self.assertIsNone(panel.lookup(out,panel.identity('normal',0,whole=True),35))
        with gzip.open(raw,'rt', encoding='utf-8') as stream:
            rows=list(map(json.loads,stream))
        self.check_atlas(rows[0])
        # Same run verifies clothing issued at the accounting close and worn
        # only the following day. Mutate the holding, then the source amount.
        from collections import Counter
        for day in (30,31):
            panel.clothing(rows[day],rows[day-1],rows[0]['header']['regions'],Counter(),True)
        lot=rows[31]['frame']['wear/lot/southeast/30/unknown']['Numbers']
        lot['life/178']-=1
        with self.assertRaisesRegex(ValueError,'wear'):
            panel.clothing(rows[31],rows[30],rows[0]['header']['regions'],Counter(),True)
        lot['life/178']+=1
        rows[30]['batch']['Industry']['southeast']['ClothUsed']+=1
        with self.assertRaisesRegex(ValueError,'wear'):
            panel.clothing(rows[30],rows[29],rows[0]['header']['regions'],Counter(),True)
        rows[30]['batch']['Industry']['southeast']['ClothUsed']-=1
        key='daily_trip/river/middle_yangzi/7'
        trip=rows[7]['water'][key]
        self.assertEqual((7,31,5),tuple(trip[k] for k in ('departed_day','due_day','amount')))
        self.assertEqual(rows[30]['water'][key],trip)
        self.assertNotIn(key,rows[31]['water'])
        self.assertGreaterEqual(rows[31]['basinLedger']['lower_yangzi']['incoming'],5)
        h=rows[0]['header']
        for d,changes in ((8,{'due_day':32}),(29,{'amount':4})):
            batch=rows[d]['water'][key]
            old=batch.copy()
            batch.update(changes)
            with self.assertRaisesRegex(ValueError,'river'):
                panel.water(rows[d],rows[d-1],h)
            batch.update(old)
        rows[30]['water'].pop(key)
        with self.assertRaisesRegex(ValueError,'river'):
            panel.water(rows[30],rows[29],h)
        rows[30]['water'][key]=trip
        rows[31]['basinLedger']['lower_yangzi']['incoming']-=1
        with self.assertRaisesRegex(ValueError,'river'):
            panel.water(rows[31],rows[30],h)

    def test_monthly_processing_follows_the_field_cut(self):
        import v5_panel as panel
        h=dict(basins={'a':dict(Numbers={},Downstream='')},regions={'r':dict(Basin='a')})
        def water(v,used):
            return {'basin/a':dict(water=v),'water_totals':dict(processing_use=used)}
        ledger=dict(incoming=0,outflow=0,opening=96,closing=103,recharge=28,
                    evaporation=3,pressure=0,irrigation=18,spill=0)
        old=dict(water=water(102,4),basinLedger={'a':dict(ledger,closing=102,recharge=27)})
        def receipt(topic,subject,**values):
            return dict(Topic=topic,Subject=subject,Numbers=values)
        issue = receipt('region_environment_settled','r',bast_processing_water=1)
        origin = receipt('basin_water_settled','a',closing_water=102,processing_use=1)
        r=dict(day=270,water=water(102,5),basinLedger={'a':ledger},
               batch=dict(Facts=dict(environment=[issue,origin])))
        panel.river_batches(r,old,h,{})
        for owner,key in ((issue['Numbers'],'bast_processing_water'),(origin['Numbers'],'processing_use'),
                          (r['water']['water_totals'],'processing_use'),(r['water']['basin/a'],'water')):
            owner[key]+=1
            with self.assertRaisesRegex(ValueError,'processing'):
                panel.river_batches(r,old,h,{})
            owner[key]-=1

    def check_atlas(self, opening):
        import v5_panel as panel
        def reject(data, changes):
            with mock.patch.dict(data, changes), self.assertRaisesRegex(ValueError, 'atlas'):
                panel.check_opening(opening, None)

        panel.check_opening(opening, None)
        params = opening['options']['Parameters']
        for value in (0, True, 1.0):
            reject(params['v5/atlas']['Numbers'], {'enabled':value})
        reject(params, {'v5/atlas':None})
        routes = opening['header']['routes']
        self.assertEqual(66, len(routes))
        reject(opening['header'], {'routes':dict(list(routes.items())[1:])})
        upstream = routes['nanjing>middle_yangtze']
        downstream = routes['middle_yangtze>nanjing']
        self.assertGreater(upstream['TravelDays'], downstream['TravelDays'])
        reject(upstream, {k:downstream[k] for k in ('TravelDays','Numbers')})
        for key in ('Origin','Destination','Id','Corridor'):
            reject(upstream, {key:'other'})
        for key in ('Capacity','TravelDays'):
            reject(upstream, {key:upstream[key]+1})
        reject(upstream['Text'], {'route_transport_class':'sea'})
        for edge in ('suzhou>nanjing','southeast>songjiang','middle_yangtze>nanjing'):
            n = routes[edge]['Numbers']
            for field in ('route_metres','transit_seconds','handover_seconds','reference_days'):
                reject(n, {field:n[field]+1})
            # A forged duration can still sum to the right number of days.
            reject(n, {'transit_seconds':n['transit_seconds']+1,
                       'handover_seconds':n['handover_seconds']-1})
            reject(n, {'route_metres':float(n['route_metres'])})

    def test_account_and_transit_evidence(self):
        import v5_panel as panel
        cache = self.out / 'shared'
        subprocess.run(self.cmd + ['--cache-dir', str(cache)], check=True)
        self.assertIs(json.loads((self.out/'panel-60.json').read_text(encoding="utf-8"))['runs'][0]['collection_reused'], False)
        self.check_shared_prefix(cache)
        raw, = self.out.glob('*.jsonl.gz')
        with gzip.open(raw, 'rt', encoding='utf-8') as stream:
            days = [json.loads(line) for line in stream]
        self.assertEqual(list(range(61)), [x['day'] for x in days])
        self.assertEqual(19, sum(k.startswith('local/') for k in days[45]['frame']))
        self.assertEqual(1627, days[0]['options']['StartYear'])
        self.check_atlas(days[0])
        result = panel.audit(iter(days), 60)
        self.assertEqual([0,1,2,3,30,44,45,46,60], [x['day'] for x in result['samples']])
        self.assertFalse(result['two_years'])
        self.assertTrue(result['limitations'])
        # A monthly entitlement does not guarantee meals. Reconcile the
        # actual daily debits, including stock deliberately left in custody.
        for site, month in result['months'][0]['regions'].items():
            meals = [row['frame']['local/'+site]['Numbers'] for row in days[1:31]]
            self.assertEqual(sum(n['eaten'] for n in meals), month['eaten'], site)
        meals = [row['frame']['local/jianghuai']['Numbers'] for row in days[1:31]]
        requirement = days[0]['header']['regions']['jianghuai']['NeedPerMonth']
        held = sum(n['paced_grain'] for n in meals)
        self.assertEqual(58, requirement)
        self.assertEqual(requirement, sum(n['need'] for n in meals))
        self.assertGreater(held, 0)
        self.assertEqual(requirement-held, result['months'][0]['regions']['jianghuai']['eaten'])
        for row, meal in zip(days[1:31], meals):
            if meal['paced_grain']:
                plan = days[row['day']-1]['frame']['kitchen/jianghuai']
                self.assertEqual('stretch', plan['Text']['choice'])
                self.assertLess(plan['Numbers']['known_day'], row['day'])
                self.assertGreater(meal['eaten'], 0)
                self.assertEqual(meal['opening_grain']-meal['eaten'], meal['grain_after_ration'])
        self.assertEqual(60 * 19, result['audit_counts']['regional_days'])
        self.assertGreater(result['audit_counts']['postal_receipts'], 0)
        self.assertGreater(result['audit_counts']['intraday_cuts'], 60)
        self.assertGreater(result['months'][1]['new_offers'], 0)

        def reject(day, data, key, value, reason):
            original = data[key]
            data[key] = value
            with self.assertRaisesRegex(ValueError, f'day {day}.*{reason}'):
                panel.audit(iter(days), day)
            data[key] = original
        self.assertGreater(result['audit_counts']['factor_signatures'], 0)
        self.assertGreater(result['audit_counts']['factor_receipts'], 0)
        turn = next(item['Numbers'] for key,item in days[1]['frame'].items()
                    if key.startswith('irrigation/') and item['Numbers'].get('grant',0)>0)
        for row in days[1:31]:
            decision = row['frame'].get('kitchen/jianghuai')
            if decision is not None and decision['Numbers']['known_day'] == row['day']:
                for key in ('current_capacity', 'wait_capacity'):
                    reject(row['day'], decision['Numbers'], key, decision['Numbers'][key]+1,
                           'household keeper decision')
                break
        else:
            self.fail('no closed pantry review behind the retained grain')
        reject(1, turn, 'rank', turn['rank']+1, 'irrigation turn')
        reject(1, turn, 'permitted_area', 0, 'irrigation right')
        reject(1, days[1]['basinLedger']['huai_lower'], 'released', -1, 'river basin custody')
        review = days[1]['frame']['grain_choice/shanxi>shuntian']
        reject(1, review['Numbers'], 'learned', 1, 'grain decision')
        reject(1, review['Text'], 'choice', 'wait', 'grain decision')
        receipt = days[34]['frame']['grain_memory/shanxi>shuntian']
        reject(34, receipt['Numbers'], 'received', 0, 'grain receipt')
        self.assertEqual(60, len(result['daily']))
        self.assertEqual(result['regional_totals'], result['civil_years']['1627']['regions'])
        self.assertEqual(2, result['daily'][-1]['closed_periods'])
        self.assertEqual('江淮运道腹地', result['region_names']['jianghuai'])
        for d in result['daily']:
            self.assertEqual(d['eaten'], d['grain_eaten']+d['fish_eaten']+d['livestock_eaten'])
        first = days[1]['frame']
        reject(1, first['health/jianghuai']['Numbers'], 'crowded', 1, 'health')
        reject(1, first['mutual/jianghuai']['Numbers'], 'today', 1, 'mutual shifts')
        reject(1, first['administration/jianghuai']['Numbers'], 'free', -1, 'office shifts')
        reject(1, first['diet/joseon']['Numbers'], 'salt_used', 0, 'diet')
        reject(1, first['local/jianghuai']['Numbers'], 'advance_warning', 1, 'harvest')
        age = days[1]['ages']['jianghuai'][0]
        reject(1, age, 6, age[6]+1, 'age')
        reject(1, first['resource/jianghuai']['Numbers'], 'standing/ore', 0, 'resource')
        reject(1, first['local/jianghuai']['Numbers'], 'nutrition_people', 0, 'nutrition')
        reject(1, first['local/jianghuai']['Numbers'], 'house_unfed_milli_days', 1, 'unfed')
        local = days[30]['frame']['local/jianghuai']['Numbers']
        reject(30, local, 'prod_work_days', local['prod_work_days']+1, 'work')
        reject(30, local, 'prod_grain_posted', local['prod_grain_posted']+1, 'production')
        reject(31, days[31], 'cuts', days[31]['cuts'][-1:], 'intraday')
        cut = days[31]['cuts'][-1]['changes']['jianghuai']
        reject(31, cut, 'Grain', cut['Grain'] + 1, 'intraday')
        offer = next(v for k,v in days[31]['frame'].items() if k.startswith('trade/offer/'))
        reject(31, offer['Numbers'], 'bond', 0, 'bond|Silver')
        reject(31, days[31], 'arrivals', {}, 'arrival|freight')
        note = next(iter(days[31]['arrivedMail'].values()))
        reject(31, note, 'readable', 30, 'post')
        day, early = next((r['day'],v) for r in days for k,v in r['frame'].items()
                          if k.startswith('trade/post/') and v['Numbers'].get('ordered_day') == r['day'])
        reject(day, early['Numbers'], 'heard_day', day, 'order')
        account = days[31]['accounts']['jianghuai']
        reject(31, account, 'MigrationIn', account['MigrationIn']+1, 'MigrationIn')
        bag = next(v for k,v in days[30]['frame'].items() if k.startswith('post/bag/'))
        reject(30, days[30], 'known_pending', [bag['Refs'][0]], 'post')
        a,b = [days[30]['accounts'][x] for x in ['jianghuai','suzhou']]
        a['Silver'] += 1
        b['Silver'] -= 1
        with self.assertRaisesRegex(ValueError, 'day 30.*Silver'):
            panel.audit(iter(days), 30)
        a['Silver'] -= 1
        b['Silver'] += 1
        sector = days[30]['accounts']['jianghuai']['SectorStock']
        prior = sector.get('timber', 0)
        sector['timber'] = prior + 1
        with self.assertRaisesRegex(ValueError, 'day 30.*sector/timber'):
            panel.audit(iter(days), 60)
        sector['timber'] = prior
        days[2]['frame']['local/jianghuai']['Numbers']['water_arrived'] += 1
        with self.assertRaisesRegex(ValueError, 'day 2.*delivery'):
            panel.audit(iter(days), 60)
        days[2]['frame']['local/jianghuai']['Numbers']['water_arrived'] -= 1
        for key in ['People', 'Grain', 'Silver', 'Fiber', 'Cloth']:
            with self.subTest(key=key):
                holder = days[30]['accounts']['jianghuai']
                holder[key] += 1
                with self.assertRaisesRegex(ValueError, 'day 30'):
                    panel.audit(iter(days), 60)
                holder[key] -= 1
        days[2]['water']['water_totals']['recharge'] += 1
        with self.assertRaisesRegex(ValueError, 'day 2.*water'):
            panel.audit(iter(days), 60)
        days[2]['water']['water_totals']['recharge'] -= 1
        days[45]['frame']['local/jianghuai']['Numbers']['opened_people'] += 1
        with self.assertRaisesRegex(ValueError, 'day 45'):
            panel.audit(iter(days), 60)
        days[45]['frame']['local/jianghuai']['Numbers']['opened_people'] -= 1
        for prefix in ('trade', 'due', 'canal'):
            if prefix not in result['frame_prefix_days']:
                self.assertIn(prefix, result['unobserved_prefixes'])
        flow = next(iter(days[30]['pending'].values()))
        flow['DueMonth'] += 1
        with self.assertRaisesRegex(ValueError, 'day 30.*route'):
            panel.audit(iter(days), 30)
        flow['DueMonth'] -= 1
        self.assertTrue(days[60]['settled'])
        days[60]['settled'].popitem()
        with self.assertRaisesRegex(ValueError, 'day 60.*settle'):
            panel.audit(iter(days), 60)
        with self.assertRaisesRegex(ValueError, 'day 1'):
            panel.audit(iter(days[:1]+days[2:]), 60)

        interrupted = self.out / 'interrupted'
        interrupted.mkdir()
        tmp = interrupted / 'stream.gz'
        tmp.write_bytes(raw.read_bytes()[:raw.stat().st_size//2])
        key = panel.identity('normal', 0)
        recovered = panel.recover_prefix(tmp, interrupted, key, 60)
        self.assertGreater(recovered, 0)
        self.assertLess(recovered, 60)
        self.assertIsNone(panel.lookup(interrupted, key, recovered+1))
        with gzip.open(panel.lookup(interrupted, key, recovered)) as saved, gzip.open(raw) as full:
            self.assertEqual(saved.readlines(), full.readlines()[:recovered+1])

        stamp = raw.stat().st_mtime_ns
        subprocess.run(self.cmd[:-1]+['45', '--cached-only'], check=True)
        self.assertEqual(stamp, raw.stat().st_mtime_ns)
        manifest = next(self.out.glob('*.manifest.json'))
        data = json.loads(manifest.read_text(encoding="utf-8"))
        for key in ['runner_sha256', 'core_sha256', 'seed', 'case']:
            with self.subTest(key=key):
                manifest.write_text(json.dumps({**data, key:'tampered'}), encoding="utf-8")
                self.assertIsNone(panel.lookup(self.out, panel.identity('normal', 0), 60))
        manifest.write_text(json.dumps(data), encoding="utf-8")
        self.assertIsNone(panel.lookup(self.out, panel.identity('normal', 0), 61))
        raw.write_bytes(raw.read_bytes()[:-32])
        self.assertIsNone(panel.lookup(self.out, panel.identity('normal', 0), 60))

    def check_shared_prefix(self, cache):
        import v5_panel as panel
        key = panel.identity('normal', 0)
        shared = panel.lookup(cache, key, 60)
        local = self.out / 'prefix'
        cmd = self.cmd[:4] + [str(local), '--cases', 'normal', '--days', '45', '--cached-only']
        env = dict(os.environ, MINGMO_V5_PANEL_CACHE=str(cache))
        subprocess.run(cmd, env=env, check=True)
        report = json.loads((local/'panel-45.json').read_text(encoding="utf-8"))['runs'][0]
        self.assertIs(report['collection_reused'], True)
        self.assertEqual(45, report['samples'][-1]['day'])
        copied = panel.lookup(local, key, 60)
        self.assertEqual(copied.name, report['raw'])
        self.assertFalse(copied.samefile(shared))
        self.assertFalse(shared.samefile(self.out / shared.name))
        for flag in ['--whole', '--fixed-reserve', '--yield-bp=0', '--seeds=1', '--days=61']:
            miss = subprocess.run(cmd + [flag], env=env, capture_output=True)
            self.assertIn(b'no intact matching run', miss.stderr)
        manifest, = cache.glob('*.manifest.json')
        original = manifest.read_text(encoding="utf-8")
        for patch in [dict(unknown=True), dict(whole=0), dict(days=61)]:
            manifest.write_text(json.dumps({**json.loads(original), **patch}), encoding="utf-8")
            self.assertIsNone(panel.lookup(cache, key, 45))
        manifest.unlink()
        manifest.symlink_to(local / manifest.name)
        self.assertIsNone(panel.lookup(cache, key, 45))
        manifest.unlink()
        manifest.write_text(original, encoding="utf-8")
        shared.unlink()
        shared.symlink_to(copied)
        self.assertIsNone(panel.lookup(cache, key, 45))
        shared.unlink()
        shared.write_bytes(copied.read_bytes()[:-32])
        self.assertIsNone(panel.lookup(cache, key, 45))
        subprocess.run(cmd, check=True)  # copied pair stands alone

    def test_archive_survives_failed_audit_and_is_reaudited(self):
        import v5_panel as panel
        cache = self.out / 'failed-cache'
        out = self.out / 'failed-audit'
        cmd = self.cmd[2:4] + [str(out), '--cache-dir', str(cache), '--days', '1', '--cases', 'normal']

        def simulate(args, **kwargs):
            if args[0] == 'dotnet' and args[1] != 'build':
                with gzip.open(args[5], 'wb') as f:
                    f.write(b'{}\n{}\n')

        with mock.patch.object(sys, 'argv', cmd), mock.patch.object(subprocess, 'run', simulate):
            with self.assertRaisesRegex(ValueError, 'day 0'):
                panel.main()
        self.assertIsNotNone(panel.lookup(cache, panel.identity('normal', 0), 1))
        self.assertFalse((out/'panel-1.json').exists())
        cmd[2] = str(self.out/'second-audit')
        with mock.patch.object(sys, 'argv', cmd + ['--cached-only']):
            with self.assertRaisesRegex(ValueError, 'day 0'):
                panel.main()

    def test_calendar_cuts_are_not_operating_years(self):
        import v5_panel as panel
        self.assertEqual('1627-12-31', panel.closed_date(365))
        self.assertEqual('1628-02-29', panel.closed_date(425))
        self.assertEqual('1628-12-20', panel.closed_date(720))
        self.assertFalse(panel.coverage(720)['two_years'])
        self.assertTrue(panel.coverage(720)['two_operating_years'])
        self.assertFalse(panel.coverage(730)['two_years'])
        self.assertTrue(panel.coverage(731)['two_years'])

    def test_cross_year_candidates_use_days_and_do_not_recycle_trades(self):
        import v5_panel as panel
        def leg(i, a, b, start, grain=True):
            return dict(sale=f'g{i}', payment=f'p{i}', origin=a, destination=b,
                        days=[start, start+1, start+2], grain=int(grain), fiber=int(not grain))
        links = [leg(0,'A','B',350), leg(1,'B','C',361), leg(2,'B','A',366),
                 leg(3,'B','private:C',366), leg(4,'B','C',366,False), leg(5,'B','C',366),
                 leg(6,'B','C',375), leg(7,'B','D',379), leg(8,'A','B',331)]
        paths = panel.three_region_paths(links, ['A','B','C','D'])
        self.assertEqual([[0,5],[8,7]], paths)
        self.assertEqual([], panel.three_region_paths(links[:5], ['A','B','C']))

    def test_opening_carry_rate_zero_is_not_default(self):
        import v5_panel as panel
        out = self.out / 'carry'
        subprocess.run(self.cmd[:4]+[str(out), '--cases', 'normal', '--days', '1', '--yield-bp','0'],
                       check=True)
        key = panel.identity('normal', 0, 0)
        self.assertIsNone(panel.lookup(out, panel.identity('normal',0), 1))
        self.assertIsNone(panel.lookup(out, panel.identity('normal',0,1), 1))
        with gzip.open(panel.lookup(out, key, 1)) as src:
            rows = list(map(json.loads, src))
        report = panel.audit(rows, 1, key)
        self.assertEqual(0, report['opening_grain']['harvest'])
        self.assertEqual(0, report['opening_grain']['end'])
        rows[0]['header']['regions']['jianghuai']['Numbers']['prior_grain/balance/3'] += 1
        with self.assertRaisesRegex(ValueError, 'carry'):
            panel.audit(rows, 1, key)

    def test_pretend_recovery_and_no_change(self):
        import v5_panel as panel
        stock = dict.fromkeys(panel.STOCK, 1)
        row = dict(day=45, regions={'A': {'people':1}}, totals=stock, water=10)
        ref = dict(case='pressure', days=45, seed=0, samples=[row], observed_modifiers=[],
                   identity=dict(core_sha256='one', runner_sha256='same'))
        placebo = dict(ref, case='recovery')
        pair, = panel.comparisons([ref, placebo])['contrasts']
        self.assertIsNone(pair['first_observed_difference'])
        self.assertGreaterEqual(len(pair['warnings']), 3)
        placebo['samples'] = [dict(row, water=9)]
        pair, = panel.comparisons([ref, placebo])['contrasts']
        self.assertIn('before withdrawal', ' '.join(pair['warnings']))

    def test_return_terms_cannot_be_swapped(self):
        import v5_panel as panel
        prior = dict(Origin='A', Destination='B', SettledMonth=4, Silver=3, Grain=2, Fiber=0)
        payment = dict(Kind='payment', Basis='p', Destination='C', Origin='B', StartMonth=4,
                       UnderlyingFiber=0, UnderlyingGrain=2, Silver=3)
        with self.assertRaisesRegex(ValueError, 'counterparty'):
            panel.trace_payments({'arrivals':{'q':payment}}, {'p':prior}, [])

    def test_reject_mixed_sources_and_intervals(self):
        import v5_panel as panel
        row = dict(day=45, regions={}, totals=dict.fromkeys(panel.STOCK, 1), water=10)
        a = dict(case='normal', days=45, seed=0, samples=[row], observed_modifiers=[],
                 identity=dict(core_sha256='one', runner_sha256='same'))
        b = dict(a, case='pressure', identity=dict(core_sha256='two', runner_sha256='same'))
        with self.assertRaisesRegex(ValueError, 'mixed'):
            panel.comparisons([a, b])
        with self.assertRaisesRegex(ValueError, 'mixed'):
            panel.comparisons([a, dict(a, case='pressure', days=60)])

        with self.assertRaisesRegex(ValueError, 'mixed'):
            panel.comparisons([a, dict(a, case='pressure', identity=dict(a['identity'], yield_bp=0))])

    def test_cash_contrast_can_have_no_grain_effect(self):
        import v5_panel as panel
        stock = dict.fromkeys(panel.STOCK, 1)
        funds = dict.fromkeys(panel.AID, 0)
        row = dict(day=180, regions={'A':funds}, totals=stock, water=10)
        ref = dict(case='normal', days=180, seed=0, samples=[row], observed_modifiers=[],
                   relief_totals=funds, identity=dict(core_sha256='one', runner_sha256='same'))
        grant = dict(funds, grant_received=3)
        pressure = dict(ref, case='pressure', relief_totals=grant, samples=[dict(row, regions={'A':grant})])
        pair, = panel.comparisons([ref, pressure])['contrasts']
        self.assertEqual(grant, pair['relief_delta'])
        self.assertIsNone(pair['first_livelihood_difference'])

    def test_duty_shift_cannot_spend_supply_twice(self):
        import v5_panel as panel
        local = dict(service_today=2, service_worked_today=1, service_unfilled_today=1)
        duty = dict(held_today=2, worked_today=1, worked_days=1, due_days=2, supply_days=59,
                    unfilled_days=1, absence_days=1, arrived_day=30)
        row = dict(day=31, frame={'local/A':dict(Numbers=local),
                                  'duty/order':dict(Numbers=duty, Text=dict(region='A'))})
        panel.duties(row, {'order':60})
        duty['supply_days'] += 1
        with self.assertRaisesRegex(ValueError, 'duty'):
            panel.duties(row, {'order':60})

    def test_treatment_progress_cannot_survive_a_withdrawal(self):
        import v5_panel as panel
        old = {'frame':{'treatment/A':{'Numbers':dict(waiting=1, progress=3, stock=1, issued=1)}}}
        now = dict(opening=1, waiting=0, progress=0, exits=1, admitted=0,
                   withdrawn_shifts=3, stock=0, work_cap=2)
        local = dict(house_care_hold=0, house_work_cap=2, treatment_pending=0)
        row = dict(day=2, frame={'local/A':dict(Numbers=local), 'treatment/A':dict(Numbers=now)})
        panel.treatment(row, old)
        now['withdrawn_shifts'] = 0
        with self.assertRaisesRegex(ValueError, 'treatment'):
            panel.treatment(row, old)

    def test_granary_escrow_is_not_a_second_payment(self):
        import v5_panel as panel
        from collections import Counter
        order = dict(ordered_day=7, heard_day=6, requested=4, unit_price=3,
                     escrow=12, held_silver=12, held_grain=0)
        row = dict(day=7, frame={'granary/order/A>B':dict(Numbers=order, Text=dict(buyer='B', seller='A'))})
        holds, debits, _ = panel.custody(row, 7, Counter())
        self.assertEqual(12, holds['Silver'])
        self.assertEqual(12, debits[36000, 'B', 'Silver'])
        order.update(held_grain=3, escrow=3)
        holds, debits, _ = panel.custody(row, 10, Counter())
        self.assertEqual(3, holds['Silver'])
        self.assertEqual(0, holds['Grain'])
        self.assertEqual(0, sum(debits.values()))

    def test_grain_ticket_must_point_to_actual_goods(self):
        import v5_panel as panel
        order = dict(held_grain=3, held_silver=12, escrow=3, dispatched_day=10)
        refs = dict(goods='sale', seller='A', buyer='B')
        sale = dict(Kind='trade', Origin='A', Destination='B', Grain=3, Silver=9)
        row = dict(day=10, pending={'sale':sale},
                   frame={'granary/order/A>B':dict(Numbers=order, Text=refs)})
        self.assertEqual({'sale'}, panel.grain_tickets(row, {'sale'}))
        refs['goods'] = 'missing'
        with self.assertRaisesRegex(ValueError, 'grain'):
            panel.grain_tickets(row, {'sale'})

    def test_remittance_chain_uses_real_days_inside_one_month(self):
        import v5_panel as panel
        def row(day, ticket, source, detail):
            return dict(day=day, arrivals={ticket:detail},
                        frame={'freight/'+ticket:dict(Numbers=dict(sent_day=source))})
        trade = dict(Kind='trade', Origin='A', Destination='B', StartMonth=1, SettledMonth=1,
                     Silver=4, Grain=2, Fiber=0, Id='cargo')
        pay = dict(Kind='payment', Origin='B', Destination='A', StartMonth=1, SettledMonth=1,
                   Silver=4, UnderlyingGrain=2, UnderlyingFiber=0, Basis='cargo')
        trades, returns = {}, []
        panel.trace_payments(row(12, 'cargo', 9, trade), trades, returns)
        panel.trace_payments(row(15, 'cash', 12, pay), trades, returns)
        self.assertEqual([9, 12, 15], returns[0]['days'])

    def test_contract_payment_is_in_freight_at_close(self):
        import v5_panel as panel
        contract = dict(Numbers=dict(assessed=5, paid=1, in_payment=3, still_due=1,
                                     fund_today=3, due_day=60, last_sent=61),
                        Text={'from':'a','to':'b','kind':'rent','claim':'c','last_ticket':'daily/61/o'})
        order = dict(Text=dict(contract='contract/rent/c',kind='rent'),
                     Numbers=dict(amount=3), Refs=['daily/61/o'])
        ticket = dict(Kind='rent', Origin='a', Destination='b', Basis='c', Silver=3)
        row = dict(day=61, accounts={'a':dict(Location='A')},
                   frame={'contract/rent/c':contract, 'contract_order/rent/c':order},
                   pending={'daily/61/o':ticket})
        debits = panel.contract_debits(row, row['pending'].keys())
        self.assertEqual(3, debits[50400,'A','Silver'])
        contract['Numbers'].update(in_payment=4, still_due=0)
        with self.assertRaisesRegex(ValueError, 'contract'):
            panel.contract_debits(row, row['pending'].keys())
        contract['Numbers'].update(in_payment=3, still_due=1)
        ticket['Silver'] = 2
        with self.assertRaisesRegex(ValueError, 'contract'):
            panel.contract_debits(row, row['pending'].keys())

    def test_grant_receipt_does_not_prove_grain_or_meals(self):
        import v5_panel as panel
        from collections import Counter
        old = dict(relief_silver=0, relief_grain=0, relief_today=0, relief_total=0)
        row = dict(day=5, accounts={'A':dict(old, relief_silver=3)},
                   arrivals={'grant':dict(Kind='relief', Purpose='food_relief',
                                          Silver=3, Destination='A')},
                   frame={'local/A':dict(Numbers=dict(eaten=1))})
        totals = {'A':Counter()}
        panel.relief(row, dict(accounts={'A':old}), totals, True)
        self.assertEqual(3, totals['A']['grant_received'])
        self.assertEqual(0, totals['A']['relief_delivered'])
        row['accounts']['A']['relief_silver'] -= 1
        with self.assertRaisesRegex(ValueError, 'relief'):
            panel.relief(row, dict(accounts={'A':old}), totals, True)
        row['frame']['granary/order/a'] = dict(Numbers=dict(delivered_day=5),
            Text=dict(purpose='food_relief', goods='cargo', quote='food_relief_quote/1', buyer='A'))
        row['accounts']['A'].update(relief_silver=3, relief_today=1, relief_total=1)
        row['arrivals']['cargo'] = dict(Kind='trade', Authorization='food_relief_quote/1',
                                         Grain=1, Destination='A')
        with self.assertRaisesRegex(ValueError, 'relief'):
            panel.relief(row, dict(accounts={'A':old}), totals, True)

        row['accounts']['A'].update(relief_today=0, relief_total=0, relief_grain=1)
        panel.relief(row, dict(accounts={'A':old}), totals, True)
        self.assertEqual(1, totals['A']['relief_delivered'])
        tomorrow = dict(day=6, accounts={'A':dict(old, relief_silver=3, relief_today=1, relief_total=1)},
                        arrivals={}, frame={'local/A':dict(Numbers=dict(eaten=1))})
        panel.relief(tomorrow, row, totals, True)
        self.assertEqual(1, totals['A']['relief_issued'])

    def test_kin_shift_reduces_available_work(self):
        import v5_panel as panel
        local = dict(house_work_cap=2, house_work_days=2, kin_today=1, kin_days=1,
                     kin_care_today=1, kin_formation_today=0)
        kin = dict(offered=3, month_offered=3, formation=0, care=1, month_care=1, month_formation=0)
        panel.kin_work(local, kin, 'A')
        local['house_work_cap'] += 1
        with self.assertRaisesRegex(ValueError, 'kin'):
            panel.kin_work(local, kin, 'A')

    def test_harvest_reserve_is_net_of_fresh_dispatch(self):
        import v5_panel as panel
        row = dict(day=25, frame={'granary/order/shanxi>shuntian': {
            'Numbers': dict(dispatched_day=25, grain=4), 'Text': dict(seller='shanxi', goods='g')}},
            pending={'g': dict(Origin='shanxi', Grain=4)})
        market = dict(crop_reserve=192, reserve=74, routine_sale=20, sale=50)
        panel.check_reserve(row, 'shanxi', market, 216, 192)
        with self.assertRaisesRegex(ValueError, 'harvest reserve'):
            panel.check_reserve(row, 'shanxi', dict(market, routine_sale=24), 216, 192)
        row['pending']['g']['Grain'] += 1
        with self.assertRaisesRegex(ValueError, 'grain dispatch'):
            panel.check_reserve(row, 'shanxi', market, 216, 192)

    def test_winter_can_extend_without_an_extra_harvest_season(self):
        import v5_panel as panel
        windows = [panel.season_window(p) for p in range(36,39)]
        self.assertEqual([(1629,12,1,2),(1629,12,2,2),(1630,1,1,1)], [
            (w['year'],w['season'],w['part'],w['parts']) for w in windows])
        self.assertEqual('1629-12-31', windows[1]['midpoint'])
        self.assertEqual('1630-01-14', windows[1]['through_date'])
        self.assertEqual(36, panel.coverage(1080)['closed_periods'])
        self.assertEqual(35, panel.coverage(1080)['closed_seasons'])
        self.assertEqual(36, panel.coverage(1110)['closed_seasons'])
        self.assertEqual(37, panel.coverage(1140)['closed_seasons'])

    def test_review_dates_do_not_set_season_by_close(self):
        import v5_panel as panel
        from datetime import date, timedelta
        from collections import defaultdict
        calendar = defaultdict(list)
        for p in range(1,225):
            w = panel.season_window(p)
            midpoint = date(1627,1,1) + timedelta(days=30*p-15)
            self.assertEqual(midpoint.year, w['year'])
            calendar[w['year']].append(w['season'])
        for year in range(1627,1645):
            self.assertIn(calendar[year], [list(range(1,13)), list(range(1,13))+[12]])

    def test_month_archive_rejects_early_new_year_and_extra_harvest(self):
        import v5_panel as panel
        batch = dict(Month=37, Year=1629, MonthOfYear=12, PostedFlows=[], SettledFlows=[], Facts={},
                     Regions={'A':dict(Produced=0)})
        row = dict(day=1110, pending={}, arrivals={}, pool_count=0, frame={}, settled={}, batch=batch)

        def audit_month():
            panel.transit(row, dict(pending={}), set(), {}, set(), {})

        audit_month()
        batch.update(Year=1630, MonthOfYear=1)
        with self.assertRaisesRegex(ValueError, 'season calendar'):
            audit_month()
        batch.update(Year=1629, MonthOfYear=12)
        batch['Regions']['A']['Produced'] = 1
        with self.assertRaisesRegex(ValueError, 'harvest'):
            audit_month()

    def test_pacing_is_not_reused_for_an_unrestricted_world(self):
        import v5_panel as p
        base=p.identity('normal',0,None,True)
        paced=p.identity('normal',0,None,True,False,3333)
        self.assertNotEqual(base,paced)
        self.assertNotEqual(p.report_name(30,base,['normal'],[0]),p.report_name(30,paced,['normal'],[0]))
        self.assertIsNone(p.lookup(self.out,paced,30))

    def test_full_profile_and_reserve_are_distinct_inputs(self):
        import v5_panel as p
        keys = [p.identity('normal', 0, whole=w, fixed_reserve=f)
                for w in [True,False] for f in [True,False]]
        self.assertEqual(4, len({json.dumps(k,sort_keys=True) for k in keys}))
        self.assertEqual('panel-90-whole-fixed-reserve.json', p.report_name(90,keys[0],['normal'],[0]))
        self.assertEqual('panel-90.json', p.report_name(90,keys[-1],['normal'],[0]))
        self.assertEqual('panel-90-whole-yield-0-normal-0.json',
                         p.report_name(90,p.identity('normal',0,0,whole=True),['normal'],[0]))
        with self.assertRaisesRegex(ValueError, 'mixed'):
            p.comparisons([dict(identity=k, days=30) for k in keys[:2]])

    def test_civil_cohort_birthday_is_not_a_fiscal_month(self):
        import v5_panel as p
        self.assertEqual((790,790), p.maturity(12, birth=425))
        self.assertEqual((1,31), p.maturity(216, band=1))
        self.assertEqual((426,790), p.maturity(12, arrival=425))
        with self.assertRaisesRegex(ValueError, 'age'):
            p.maturity(12, arrival=425, birth=425)

    def test_physical_grain_does_not_count_meat_or_fish(self):
        import v5_panel as p
        local = dict(eaten=5)
        meal = dict(fresh_eaten=1, salted_eaten=1, fish_eaten=2, livestock_eaten=1, food_eaten=3)
        self.assertEqual(2, p.grain_eaten(local, meal))
        meal['food_eaten'] = 1
        with self.assertRaisesRegex(ValueError, 'diet'):
            p.grain_eaten(local, meal)

    def test_whole_reserve_actual_assets_and_salt(self):
        import v5_panel as p
        out = self.out/'whole'
        subprocess.run(self.cmd[:4]+[str(out),'--cases','normal','--days','2','--whole','--fixed-reserve'], check=True)
        report = json.loads((out/'panel-2-whole-fixed-reserve.json').read_text(encoding="utf-8"))['runs'][0]
        self.assertTrue(report['fixed_reserve'] and report['whole'])
        self.assertEqual(76, len(report['samples'][0]['asset_capacity']))
        self.assertFalse(any(x['warning'] for x in report['daily']))
        self.assertIsNone(p.lookup(out, p.identity('normal',0,whole=True), 2))
        with gzip.open(out/report['raw'], 'rt', encoding='utf-8') as f:
            days = list(map(json.loads, f))
        asset = days[1]['assets']['jianghuai/granary']
        asset['Sound'] += 1
        with self.assertRaisesRegex(ValueError, 'asset stock'):
            p.audit(iter(days),1)
        asset['Sound'] -= 1
        cut = next(c for c in days[1]['cuts'] if c['second']==61200)
        cut['changes']['joseon']['salt'] += 1
        with self.assertRaisesRegex(ValueError, 'intraday diet'):
            p.audit(iter(days),1)

    def test_zero_work_spell_requires_residents_and_actual_return(self):
        import v5_panel as p
        active, periods = {}, []
        for day, people, cap in [(364,3,0),(365,0,0),(366,3,0),(367,3,1)]:
            p.update_recovery(p.time_mark(day),'A',dict(opened_people=people,house_work_cap=cap,
                                                       house_full_fit=cap),active,periods)
        self.assertFalse(active)
        self.assertIsNone(periods[0]['recovered'])
        self.assertEqual(365, periods[0]['population_exit'])
        self.assertEqual('1628-01-02', periods[1]['recovered_date'])
        self.assertEqual((1628,13,12), tuple(p.time_mark(366)[k] for k in ('civil_year','period','closed_periods')))

    def test_daily_mail_exception_only_for_compact_bags(self):
        import v5_panel as p
        bag = dict(Numbers=dict(sent=7))
        row = dict(frame={'post/bag/compact/id':bag}, day=7, known_pending=[], arrivedMail={})
        p.post(row,dict(frame={}),{})
        row['frame'] = {'post/bag/regular/id':bag}
        with self.assertRaisesRegex(ValueError,'post origin'):
            p.post(row,dict(frame={}),{})

    def test_new_diet_archive_is_a_receipt_only(self):
        import v5_panel as p
        values = dict.fromkeys(p.DIET_TOTALS, 0)
        values.update(fresh_eaten=1, fish_eaten=1, food_eaten=1)
        window = {'A':{'diet_'+k:v for k,v in values.items()}}
        batch = dict(Id='t', Facts={})
        self.assertFalse(p.diet_archive(batch, window))
        batch['Facts']['diet'] = [dict(Topic='non_grain_meals', Subject='A', Basis='t', Numbers=values)]
        self.assertTrue(p.diet_archive(batch, window))
        values['food_eaten'] = 2
        with self.assertRaisesRegex(ValueError, 'diet archive'):
            p.diet_archive(batch, window)
        batch['Facts']['diet'] = []
        with self.assertRaisesRegex(ValueError, 'scope'):
            p.diet_archive(batch, window)

    def test_summer_lots_expire_at_close(self):
        import v5_panel as p
        from collections import Counter
        old = {'fresh/0000000120':1,'meat/0000000121':1,'salted/0000000092':2}
        d = Counter(life=2, fresh_lost=1, meat=1, salted_lost=1, salted_eaten=1)
        d['meat/0000000121'] = 1
        p.diet_lots(122,old,d,'A')
        d['meat/0000000121'] = 0
        d['meat/0000000122'] = 1
        with self.assertRaisesRegex(ValueError,'diet lot'):
            p.diet_lots(122,old,d,'A')

    def test_patient_transit_carries_prior_service_without_new_visits(self):
        import v5_panel as p
        from collections import Counter
        # D90 dispatch. Two residents were 25 and 12 visits into a course.
        payload = Counter(sent_day=90,health_waiting=2,health_shifts=37,
                          health_adults=2,nutrition_people=2)
        payload.update({'health/case/0000000065/25/H':1,'health/case/0000000078/12/H':1})
        self.assertEqual((2,37),tuple(p.health_manifest(payload)[k] for k in ('cases','shifts')))
        prior = dict(frame={'freight/id':dict(Numbers=payload)})
        current = dict(day=92,pending={},arrivals={'id':dict(Kind='migration',Destination='suzhou')},
                       frame={'freight/id':dict(Numbers=payload.copy())})
        incoming,_,_ = p.health_flows(current,prior,['suzhou'],Counter())
        self.assertEqual(37,incoming['suzhou']['shifts'])
        changed = current['frame']['freight/id']['Numbers']
        changed['health_shifts'] += 1
        with self.assertRaisesRegex(ValueError,'manifest'):
            p.health_flows(current,prior,['suzhou'],Counter())
        changed.pop('health/case/0000000078/12/H')
        changed['health/case/0000000077/13/H'] = 1
        with self.assertRaisesRegex(ValueError,'transit'):
            p.health_flows(current,prior,['suzhou'],Counter())
        queue = dict(opening=0,waiting=2,progress=37,received=2,received_shifts=37)
        frame = {'treatment/suzhou':dict(Numbers=queue),'local/suzhou':dict(Numbers=dict(treatment_pending=2))}
        old = dict(frame={'treatment/suzhou':dict(Numbers={})})
        p.treatment(dict(day=92,frame=frame),old)
        queue['received_shifts'] = 36
        with self.assertRaisesRegex(ValueError,'treatment'):
            p.treatment(dict(day=92,frame=frame),old)

    def test_search_uses_dawn_offer_before_the_unused_shift_returns(self):
        import v5_panel as p
        from collections import Counter
        n = dict(need=1,grain_after_ration=0,opened_people=1,opening_grain=1,
                 house_work_cap=1,house_full_limit=1,house_care_pool=1,house_care_offered=1,
                 house_future_pressure=1,house_seek_move=0,harvest_cut=30,harvest_meals=28,
                 harvest_need=28,harvest_gap=28,advance_warning=1)
        now = dict(day=2,frame={'local/A':dict(Numbers=n),'granary/A':dict(Numbers=dict(crop_reserve=28))})
        old = dict(frame={'local/A':dict(Numbers=dict(advance_warning=1,grain_after_ration=1))})
        profile = dict(People=1,NeedPerMonth=30,HarvestMonths=[1])
        p.horizon(now,old,'A',profile,Counter(),False)
        n['house_seek_move'] = 1
        with self.assertRaisesRegex(ValueError,'early search'):
            p.horizon(now,old,'A',profile,Counter(),False)

    def test_food_pacing_records_real_draw_and_never_blocks_a_last_meal(self):
        import v5_panel as p
        from collections import Counter
        old = Counter(pace_carry=7000, pace_until=120, paced_total=1)
        n = Counter(need=3,eaten=2,pace_eligible=3,pace_rate_bp=3333,pace_prior=7000,
                    pace_gap=10,pace_carry=6999,pace_forecast=20,pace_stock=10,
                    opening_grain=10,grain_after_ration=8,pace_source_day=5,
                    paced_grain=1,paced_total=2,pace_until=120)
        p.pacing(n,old,6,120,17,3333)
        for field in ['pace_carry','pace_rate_bp','pace_prior','paced_total','pace_stock','pace_forecast',
                      'pace_until','pace_gap','paced_grain','pace_source_day','grain_after_ration']:
            with self.subTest(field=field), self.assertRaisesRegex(ValueError,'ration plan'):
                p.pacing(Counter(n,**{field:n[field]+1}),old,6,120,17,3333)
        with self.assertRaisesRegex(ValueError,'ration plan'):
            p.pacing(n,old,6,120,17,0)

    def test_warning_needs_real_arrival_work_and_following_day_housing(self):
        import v5_panel as p
        from collections import Counter
        receipt='warning/post/1/A/B'
        post=dict(Numbers=dict(delivered_at=2*86400),Text=dict(to='B'))
        old={'frame':{receipt:post}}
        n=dict(day=3,room=9,free=4,workers=4,worked=p.SHIFT*4,stopped=0,held=3,expired=1,
               received_at=2*86400,decision_at=2*86400+28800,finished_at=2*86400+61200)
        row=dict(day=3,frame={'warning/work/B':dict(Refs=[receipt],Numbers=n),
                               'settlement/B':dict(Numbers=dict(warning_held=3))})
        def audit():
            p.warning_work(row,old,'B',Counter(warning_today=4),Counter(outgoing=1),Counter())
        audit()
        for field in ('worked','workers','held','received_at','decision_at','finished_at'):
            n[field]+=1
            with self.subTest(field=field),self.assertRaisesRegex(ValueError,'warning'):
                audit()
            n[field]-=1
        post['Text']['to']='C'
        with self.assertRaisesRegex(ValueError,'warning'):
            audit()

    def test_office_teacher_uses_only_one_paid_seat(self):
        import v5_panel as p
        from collections import Counter
        desk=dict(day=8,free=1,faculty_today=1,extra_today=1,extra_person_seconds=p.SHIFT)
        school=dict(Numbers=dict(office_teacher=1,office_seconds=p.SHIFT,teachers=1),
                    Text=dict(office_source='administration/A'))
        row=dict(day=8,frame={'teaching/A':school,'administration/A':dict(Numbers=desk),
                             'local/A':dict(Numbers={})},arrivedMail={},batch=None)
        p.offices(row,dict(frame={}),{'A':{}},{},Counter())
        school['Numbers']['teachers']=2
        with self.assertRaisesRegex(ValueError,'faculty'):
            p.offices(row,dict(frame={}),{'A':{}},{},Counter())

    def test_exam_requires_two_seats_and_a_delivered_notice(self):
        import v5_panel as p
        from collections import Counter
        desk = dict(day=8,free=2,selection_today=2,extra_today=2,selection_clerical_today=1,
                    extra_clerical_today=1,available_clerical=1,extra_person_seconds=2*p.SHIFT)
        n = dict(day=8,shifts=2,clerks=1,elapsed=p.SHIFT,finished_at=7*86400+61200,notice_received_day=7)
        n.update(exam_day=8,exam_shifts=2,exam_clerks=1,exam_seconds=2*p.SHIFT)
        case = dict(Numbers=n,Text=dict(region='A',task='exam',notice='exam-call',exam_notice='exam-call'))
        row = dict(day=8,frame={'appointment_case/test':case,'administration/A':dict(Numbers=desk)},
                   arrivedMail={},batch=None)
        def audit():
            p.offices(row,dict(frame={}),{'A':{}},{'exam-call':n['notice_received_day']},Counter())
        audit()
        desk['free'] = 1
        with self.assertRaisesRegex(ValueError,'office shifts'):
            audit()
        desk['free'] = 2
        n['notice_received_day'] = 8
        with self.assertRaisesRegex(ValueError,'appointment notice'):
            audit()

    def test_compact_cannot_be_read_on_arrival(self):
        import v5_panel as p
        from collections import Counter
        proposal = 'A/B/1'
        key = 'compact/'+proposal
        offer = dict(Numbers=dict(offer_day=30,until=330),
                     Text=dict(proposal=proposal,issuer='A',partner='B',offer='a'),Refs=['a'])
        n = dict(offer['Numbers'],offer_received=32)
        prior = dict(frame={key:offer})
        now = dict(day=32,frame={key:dict(offer,Numbers=n)},batch=None)
        p.compact_reviews(now,prior,{'a':32},Counter())
        n.update(offer_read_day=32,reply_day=32,offer_signed_at=31*86400+61200)
        with self.assertRaisesRegex(ValueError,'compact delivery'):
            p.compact_reviews(now,prior,{'a':32},Counter())

    def test_mutual_vote_cannot_spend_one_slot_or_fill_both_days(self):
        import v5_panel as p
        from collections import Counter
        old = dict(day=2,batch=None,frame={'mutual/A':dict(Numbers=dict(person_days=2,month_days=2,
                                                                        person_seconds=2*p.SHIFT))})
        n = dict(day=3,today=2,month_days=4,person_days=4,person_seconds=4*p.SHIFT,
                 invited=1,answered=2,formed=3,members=2,until=92)
        t = dict(action='vote',state='active',crew_vote='yes',house_vote='yes',mandate='mutual/mandate/A/1')
        local = dict(mutual_today=2,public_today=2,public_days=4)
        now = dict(day=3,batch=None,frame={'mutual/A':dict(Numbers=n,Text=t),'local/A':dict(Numbers=local)})
        p.mutual(now,old,{'A':{}},Counter())
        n['answered'] = 3
        with self.assertRaisesRegex(ValueError,'mutual mandate'):
            p.mutual(now,old,{'A':{}},Counter())
        n.update(answered=2,today=1)
        with self.assertRaisesRegex(ValueError,'mutual shifts'):
            p.mutual(now,old,{'A':{}},Counter())

    def test_justice_requires_backed_daily_shifts_without_double_booking(self):
        import v5_panel as p
        from collections import Counter
        desk = dict(day=8,free=1,justice_today=1,extra_today=1,extra_person_seconds=p.SHIFT)
        n = dict(day=8,shifts=1,elapsed=p.SHIFT,posted_at=7*86400+61200)
        court = dict(Numbers=n,Text=dict(region='A',task='accept',claim='test'))
        row = dict(day=8,frame={'justice/test':court,'administration/A':dict(Numbers=desk)},
                   arrivedMail={},batch=None)
        def audit():
            counts = Counter()
            p.offices(row,dict(frame={}),{'A':{}},{},counts)
            self.assertEqual(1,counts['justice_shifts'])
        audit()
        n['posted_at'] -= 1
        with self.assertRaisesRegex(ValueError,'justice receipt'):
            audit()
        n['posted_at'] += 1
        desk['introduction_today'] = 1
        with self.assertRaisesRegex(ValueError,'office shifts'):
            audit()
        desk.update(introduction_today=0,justice_today=0)
        with self.assertRaisesRegex(ValueError,'office shifts'):
            audit()

    def test_market_introduction_draws_from_same_desk(self):
        from collections import Counter
        import v5_panel as p
        n = dict(day=25,free=2,available_clerical=1,review_today=1,
                 introduction_today=1,introduction_clerical_today=1,
                 extra_today=1,extra_clerical_today=1,extra_person_seconds=p.SHIFT)
        row = dict(day=25,frame={'administration/A':dict(Numbers=n)},arrivedMail={},batch=None)
        counts = Counter()
        p.offices(row,dict(frame={}),{'A':{}},{},counts)
        self.assertEqual(1,counts['introduction_shifts'])
        n['clerical_today'] = 1
        with self.assertRaisesRegex(ValueError,'office shifts'):
            p.offices(row,dict(frame={}),{'A':{}},{},counts)

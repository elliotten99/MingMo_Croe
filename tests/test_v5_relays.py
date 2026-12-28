"""Damage isolated receipts, including scenarios not guaranteed in a short panel."""
from collections import Counter
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]/'tools'))
import v5_relays as audit


class RelayChecks(unittest.TestCase):
    def test_funded_order_growth_wait_and_partial_dispatch(self):
        route = 'a>b'
        ticket = 'granary/order/'+route
        terms = dict(stage='at_market', seller='a', quote='q')
        before = dict(ordered_day=1, broker_day=2, expires=9, unit_price=1, escrow=30,
                      refusal_day=3, refusal_days=1, refusal_units=20, refusal_peak=20, refusal_new=20)
        current = dict(before, refusal_day=4, refusal_days=2, refusal_units=24,
                       refusal_peak=24, refusal_new=4, unclaimed=30)
        prior = dict(frame={ticket:dict(Text=terms,Numbers=before)})
        order = dict(Text=terms.copy(),Numbers=current)
        row = dict(day=4, frame={ticket:order,'traffic_edge/'+route:dict(Numbers={'denied/a':24})})
        self.assertEqual(audit.investment_queue(row,prior)['a'],
                         Counter(grain_new=4,grain_repeat=20,grain_backlog=24,grain_wait_days=2))
        order['Text']['stage'] = 'cargo'
        self.assertEqual(audit.investment_queue(row,prior)['a'], Counter(grain_new=4,grain_repeat=20))
        for key,value in (('refusal_days',3),('refusal_peak',30),('refusal_new',24),('unclaimed',23)):
            saved = current[key]
            current[key] = value
            with self.subTest(key=key), self.assertRaisesRegex(ValueError, 'order refusal'):
                audit.investment_queue(row,prior)
            current[key] = saved

    def test_marginal_timber_only_counts_backed_work(self):
        work = {'prod_wip/04~00001/iron_tools':2,'prod_wip/07/practice':1,'prod_ready/iron_tools':1}
        stock = dict(ore=1)
        prior = dict(day=30,frame={'local/a':dict(Numbers=work)},accounts={'a':dict(SectorStock=stock)})
        self.assertEqual(audit.timber_risk(prior,'a',2),(4*audit.SHIFT+1,1,0))
        self.assertEqual(audit.timber_risk(prior,'a',3),(0,1,1))
        prior['day'] = 29
        self.assertEqual(audit.timber_risk(prior,'a',1),(30*audit.SHIFT,1,0))
        stock['ore'] = 0
        self.assertEqual(audit.timber_risk(prior,'a',2),(0,0,1))

    def test_refusal_never_counts_as_transit(self):
        edge = 'jianghuai>songjiang'
        row = dict(frame={'traffic_edge/'+edge: dict(Numbers={'denied/jianghuai': 2, 'nanjing': 1}),
                          'traffic/jianghuai': dict(Numbers=dict(denied=2)),
                          'traffic/nanjing': dict(Numbers=dict(through=1))}, batch=None)
        flow, _ = audit.traffic(row, {edge: ('jianghuai', 'nanjing', 'songjiang')})
        self.assertEqual(flow['nanjing']['through'], 1)
        row['frame']['traffic/nanjing']['Numbers'] = dict(inbound=1)
        with self.assertRaisesRegex(ValueError, 'traffic'):
            audit.traffic(row, {edge: ('jianghuai', 'nanjing', 'songjiang')})

    def test_services_share_only_their_origin_and_old_load_survives(self):
        paths = {'a>b': ('a', 'c', 'b'), 'a>c': ('a', 'c'), 'b>a': ('b', 'a')}
        limits = {'a': 4, 'b': 3, 'c': 0, 'a>b': 4, 'a>c': 2, 'b>a': 3}
        old = Counter({'a>b': 5})
        audit.check_room(paths, limits, old, Counter({'b>a': 3}))
        with self.assertRaisesRegex(ValueError, 'overbooked a'):
            audit.check_room(paths, limits, old, Counter({'a>c': 1}))
        with self.assertRaisesRegex(ValueError, 'overbooked a'):
            audit.check_room(paths, limits, Counter(), Counter({'a>b': 3, 'a>c': 2}))
        with self.assertRaisesRegex(ValueError, 'overbooked a>c'):
            audit.check_room(paths, limits, Counter(), Counter({'a>c': 3}))
        with self.assertRaisesRegex(ValueError, 'reservation'):
            audit.check_room(paths, limits, Counter({'a>b':-1}), Counter())

    def test_projected_service_obeys_staffing_bookings_and_repair_clock(self):
        n = Counter(households=6, teams=1, wear_unit=2, wear=10, committed_away=1)
        # With three places and one away, five whole losses must fall to one.
        self.assertEqual(audit.service_offer(n, 12), dict(
            projected_places=0, repair_gain=0, repair_shifts=4, team_gain=0, cart_gain=0))
        n['teams'] = 3
        self.assertEqual(audit.service_offer(n, 12), dict(
            projected_places=0, repair_gain=0, repair_shifts=2, team_gain=0, cart_gain=2))
        # The closed ticket clears two wear, then each new shift clears one.
        n['teams'], n['wear'] = 4, 5
        self.assertEqual(audit.service_offer(n, 3), dict(
            projected_places=0, repair_gain=1, repair_shifts=1, team_gain=0, cart_gain=2))
        n['wear'] = 2
        self.assertEqual(audit.service_offer(n, 3), dict(
            projected_places=2, repair_gain=0, repair_shifts=0, team_gain=0, cart_gain=0))

    def test_service_ticket_is_bound_to_its_rules_and_all_scores(self):
        site, seat = 'a', 'member/a/steward/1'
        old = Counter(households=41, wear_unit=14, wear=28, teams=1, pressure=15,
                      investment_memory=15, **{'progress/organization':audit.SHIFT})
        prior = dict(day=56, frame={'local/a':dict(Numbers={}), seat:dict(Numbers=dict(relay_confidence=2))})
        profile = dict(public_duty=1, risk_basis=1, care_basis=0)
        tags = dict(actor=seat, seat=seat, intent='intent', choice='organization',
                    **{'reason:keep':'lower_score', 'reason:organization':'selected',
                       'reason:maintenance':'lower_score', 'reason:equipment':'no_timber'})
        offer = dict(projected_places=13, repair_gain=1, repair_shifts=1, team_gain=1, cart_gain=3)
        meta = dict(day=57, observed_day=56, pressure=15, investment_demand=15, denied=0,
                    waiting_value=0, loss=2, shortage=2, free_shifts=114, free_timber=0,
                    duty=1, risk=1, care=0, confidence=2, competing_shifts=0, work_at_risk_seconds=0,
                    backed_tools=0, kit_cost=0, reserve_value=1, organization_risk=1, score=6, **offer,
                    **{'score:keep':1, 'score:maintenance':4, 'score:organization':6})
        row = dict(day=57, frame={seat:dict(Text=dict(id=seat), Numbers=profile),
                                  'judgment/a/relay':dict(Numbers=meta, Text=tags)})
        def review():
            return audit.relay_decision(site,row,prior,old,old.copy(),Counter(),114,0,2,
                                        'maintenance',True,{})
        self.assertEqual(review(), 'organization')
        for k in [*offer,'score:maintenance']:
            meta[k] += 1
            with self.subTest(k=k), self.assertRaises(ValueError):
                review()
            meta[k] -= 1
        tags['reason:equipment'] = 'no_added_service'
        with self.assertRaises(ValueError):
            review()
        tags['reason:equipment'] = 'no_timber'
        for k in offer:
            del meta[k]
        with self.assertRaisesRegex(ValueError, 'relay service offer'):
            review()

    def test_cart_needs_operators_even_with_timber_and_demand(self):
        seat = 'member/a/steward/1'
        old = Counter(households=9, wear_unit=1, hands=5, teams=1, pressure=12, investment_memory=12)
        prior = dict(day=1, frame={'local/a':dict(Numbers={})}, accounts={'a':dict(SectorStock=dict(timber=1))})
        tags = dict(actor=seat, seat=seat, intent='intent', choice='organization',
                    **{'reason:keep':'lower_score', 'reason:organization':'selected',
                       'reason:maintenance':'no_wear_loss', 'reason:equipment':'declined'})
        meta = dict(day=2, observed_day=1, pressure=12, investment_demand=12, denied=0,
                    waiting_value=0, loss=0, shortage=3, free_shifts=3, free_timber=1,
                    duty=1, risk=1, care=0, confidence=0, competing_shifts=0, work_at_risk_seconds=0,
                    backed_tools=0, kit_cost=0, reserve_value=1, organization_risk=1, score=4,
                    projected_places=2, repair_gain=0, repair_shifts=0, team_gain=1, cart_gain=1,
                    **{'score:keep':1, 'score:equipment':-3, 'score:organization':4})
        profile = dict(public_duty=1, risk_basis=1, care_basis=0)
        row = dict(day=2, frame={seat:dict(Text=dict(id=seat), Numbers=profile),
                                 'judgment/a/relay':dict(Numbers=meta, Text=tags)})
        def review(hands):
            return audit.relay_decision('a',row,prior,old,old.copy(),Counter(),hands,1,3,
                                        'equipment',True,{})
        self.assertEqual(review(3), 'organization')
        meta.update(free_shifts=2, team_gain=0, cart_gain=0, score=1)
        tags.update(choice='keep', **{'reason:keep':'selected', 'reason:organization':'no_added_service',
                                      'reason:equipment':'no_added_service'})
        # Reject a scored option even if it loses and leaves the same assignment.
        del meta['score:organization']
        with self.assertRaisesRegex(ValueError, 'relay decision'):
            review(2)
        del meta['score:equipment']
        self.assertEqual(review(2), '')

    def test_stock_and_spent_shift(self):
        old = Counter(teams=1, pressure=30, hands=20, self_carry=4, wear_unit=4,
                      **{'progress/equipment': 57600})
        local = Counter(carrier_workers=1, timber_held=1)
        row = dict(day=5, frame={}, batch=None, accounts={'a':dict(SectorStock={})},
                   cuts=[dict(second=t, changes={}) for t in (61199, 61200)])
        before = dict(accounts={'a':dict(SectorStock=dict(timber=1))})
        with self.assertRaisesRegex(ValueError, 'relay review'):
            audit.shift('a', row, before, old, local, 20, enabled=True)
        with self.assertRaisesRegex(ValueError, 'timber'):
            audit.shift('a', row, before, old, local, 20, enabled=False)
        row['cuts'][1]['changes']['a'] = dict(timber=0)
        expected, _ = audit.shift('a', row, before, old, local, 20, enabled=False)
        self.assertEqual((expected['timber_used'], expected['equipment']), (1, 1))
        row['accounts']['a']['SectorStock']['timber'] = 1
        with self.assertRaisesRegex(ValueError, 'closing timber'):
            audit.shift('a', row, before, old, local, 20, enabled=False)
        local['prod_farm'] = 20
        with self.assertRaisesRegex(ValueError, 'shift'):
            audit.shift('a', row, before, old, local, 20, enabled=False)

    def test_cross_month_return_claim_is_not_new_traffic(self):
        routes = {'a>b': dict(TravelDays=2), 'b>a': dict(TravelDays=3)}
        cargo = dict(Id='lot', Kind='trade', Basis='seller', Load=3, Route=['a>b'], ReturnRoute=['b>a'])
        cash = dict(Id='pay', Kind='payment', Load=1, Route=['b>a'], ReturnRoute=[], Basis='lot')
        prior = dict(day=30, pending={'lot':cargo}, frame={
            'freight/lot': dict(Numbers=dict(sent_day=29, load=3, elapsed_seconds=86400))})
        frame = {'freight/lot': dict(Text=dict(state='settled'), Numbers=dict(sent_day=29, load=3, remaining_days=0, elapsed_seconds=172800,
                                                 stopped_seconds=0, leg=1, arrived_day=31, arrived_at=31*86400)),
                 'freight/pay': dict(Numbers=dict(sent_day=31, load=1)),
                 'traffic_edge/a>b': dict(Numbers={'b':3})}
        row = dict(day=31, pending={'pay':cash}, arrivals={'lot':cargo}, frame=frame)
        payments = {}
        def reserve():
            return audit.reservations(row, prior, routes, {'a>b':[]}, {}, payments, Counter())
        held, fresh = reserve()
        self.assertEqual(held, Counter({'a>b':3}))
        self.assertFalse(fresh)
        self.assertEqual(payments, {'pay':('a>b', 3)})
        tomorrow = dict(day=32, pending={'pay':cash}, arrivals={}, frame={
            'freight/pay':dict(Text=dict(state='in_transit'),Numbers=dict(sent_day=31, load=1, remaining_days=2, elapsed_seconds=86400,
                                            stopped_seconds=0, leg=0, arrived_at=0)),
            'traffic_edge/b>a':dict(Numbers={'b':1})})
        held, fresh = audit.reservations(tomorrow, row, routes, {'b>a':[]}, {}, payments, Counter())
        self.assertEqual(held, Counter({'a>b':3}))
        self.assertFalse(fresh)
        frame['traffic_edge/a>b']['Numbers']['b'] -= 1
        with self.assertRaisesRegex(ValueError, 'passage'):
            reserve()
        frame['traffic_edge/a>b']['Numbers']['b'] += 1
        cash['Route'] = ['a>b']
        with self.assertRaisesRegex(ValueError, 'unreserved return'):
            reserve()

    def test_public_works_stay_on_contracted_line(self):
        frame = {'carrier/'+s:dict(Numbers=dict(hands=10, places=4 if s == 'a' else 9))
                 for s in 'abc'}
        frame['carrier/a']['Numbers']['service/a:b'] = 5
        prior = dict(frame=frame)
        paths = {'a>b':('a', 'b'), 'a>c':('a', 'c')}
        calls, works = Counter(), Counter()
        job = dict(Subject='a', Topic='route_upkeep_requested', Text=dict(edge='a>b'),
                   Numbers=dict(work_month=2, requested=2, funded=3))
        row = dict(day=30, batch=dict(Facts=dict(public=[job])))
        audit.upkeep(row, prior, works, calls, paths)
        self.assertFalse(works)
        row['day'] = 90
        job.update(Topic='public_service_performed', Text=dict(edge='a>b', purpose='route_upkeep'),
                   Numbers=dict(labor_month=2, effective_month=4, units=2, workers_used=2, requested=2))
        audit.upkeep(row, prior, works, calls, paths)
        limits = audit.limits_at(prior, paths, works)
        self.assertEqual((limits['a'], limits['a>b'], limits['a>c']), (6, 6, 4))
        row['day'] = 180
        row['batch']['Facts']['public'] = []
        audit.upkeep(row, prior, works, calls, paths)
        self.assertEqual(works['a>b'], 1)

    def test_real_passage_wears_kit_denial_only_adds_pressure(self):
        old = dict(teams=1, equipment=1, timber_used=1, equipment_use=59,
                   hands=8, self_carry=2, wear_unit=2)
        prior = dict(frame={'carrier/a':dict(Numbers=old)}, accounts={'a':dict(SectorStock={})})
        now = dict(old, day=2, equipment=0, equipment_use=0, retired=1, wear=1, wear_loss=0,
                   pressure=3, outbound=1, outbound_total=1, denied=2, denied_total=2,
                   through=0, inbound=0, workers=0, worked_today=0, stopped_today=0,
                   timber_today=0, households=4, specialist_places=1, places=3,
                   **{'service/a:b':3})
        frame = {'carrier/a':dict(Numbers=now, Text=dict(region='a', assignment='', completed='', hold='')),
                 'local/a':dict(Numbers=dict(house_work_cap=8)), 'kin/a':dict(Numbers=dict(units_closed=4)),
                 'traffic/a':dict(Numbers=dict(outbound=1, denied=2)),
                 'traffic_edge/a>b':dict(Numbers={'a':1, 'denied/a':2})}
        row = dict(day=2, frame=frame, accounts={'a':dict(People=12, SectorStock={})}, batch=None,
                   cuts=[dict(second=t, changes={}) for t in (61199, 61200)])
        audit.carriers(row, prior, {'a>b':('a', 'b')}, ['a'], Counter(), enabled=False)
        frame['local/a']['Numbers'].update(initiative_workers=1, journey_workers=1, house_work_cap=9)
        audit.carriers(row, prior, {'a>b':('a', 'b')}, ['a'], Counter(), enabled=False)
        for key in ('places', 'retired', 'wear', 'pressure', 'specialist_places', 'hands'):
            with self.subTest(key=key), self.assertRaisesRegex(ValueError, key):
                now[key] += 1
                audit.carriers(row, prior, {'a>b':('a', 'b')}, ['a'], Counter(), enabled=False)
            now[key] -= 1

    def test_multiple_legs_and_empty_return_stay_with_first_origin(self):
        routes = {edge:dict(TravelDays=1) for edge in ('a>b','b>c','c>b','b>a')}
        trip = audit.Trip('granary/order/x', 86400, ('a>b','b>c'), 1, 'post', 'leg')
        opening = dict(day=1, frame={}, pending={})
        letter = dict(Numbers=dict(leg_start_day=2, remaining=2),
                      Text=dict(edge='a>b', second_edge='b>c'))
        row = dict(day=2, frame={trip.ticket:letter,
                   'road/a>b':dict(Numbers=dict(load=1,new_load=1))}, pending={}, arrivals={})
        held, fresh = audit.reservations(row, opening, routes, {}, {}, {}, Counter())
        self.assertEqual((held, fresh), (Counter(), Counter({'a>b':1})))
        row['frame']['road/b>c'] = dict(Numbers=dict(load=1,new_load=1))
        with self.assertRaisesRegex(ValueError, 'road coverage'):
            audit.reservations(row, opening, routes, {}, {}, {}, Counter())
        close = 3*86400
        key = 'homeward/granary%2Forder%2Fx/'+str(close)
        empty = dict(Text=dict(ticket=trip.ticket,charter='a>b'), Numbers=dict(left_at=close,places=1),
                     Refs=['c>b','b>a'])
        now = dict(day=3, frame={key:empty})
        audit.homeward(now, opening, routes, [(trip,close)], Counter())
        early = dict(day=4, frame={'returned/a>b':dict(Numbers=dict(places=1))})
        with self.assertRaisesRegex(ValueError, 'physical return'):
            audit.homeward(early, now, routes, [], Counter())
        early['day'] = 5
        prior = dict(day=4, frame={key:empty}, pending={})
        audit.homeward(early, prior, routes, [], Counter())
        self.assertEqual(audit.booked(prior, {}), Counter({'a>b':1}))

    def test_station_clock_uses_reverse_speed_and_only_the_reached_prefix(self):
        report = dict(Refs=['nanjing>jianghuai'],Numbers=dict(step=0),Text=dict(site='zhenjiang'))
        self.assertEqual(audit.station_seconds(report), (76046,158429))
        report['Text']['site'] = 'huai'
        with self.assertRaisesRegex(ValueError, 'station contact'):
            audit.station_seconds(report)

    def test_station_service_consumes_places_through_homecoming_day(self):
        edge = 'songjiang>jianghuai'
        offer = dict(Text=dict(service=edge,employer='songjiang',undertaking='send_relief'),
                     Numbers=dict(places=3))
        charter = dict(Text=dict(service=edge,phase='outbound',site='kunshan'),
                       Numbers=dict(places=2,step=1,started_at=2*86400), Refs=[edge])
        prior = dict(day=1,frame={'work_offer/songjiang':offer})
        active = dict(day=2,frame={'outstation/'+edge:charter}, pending={})
        self.assertEqual(audit.offers(prior), Counter({edge:3}))
        audit.stations(active, prior, Counter())
        self.assertEqual(audit.booked(active, {}), Counter({edge:2}))
        with self.assertRaisesRegex(ValueError, 'vanished'):
            audit.stations(dict(day=3,frame={}), active, Counter())
        offer['Numbers']['places'] = 1
        with self.assertRaisesRegex(ValueError, 'unreserved'):
            audit.stations(active, prior, Counter())
        # The trip stops at Kunshan, not the end of the service.
        out, back = audit.station_seconds(charter)
        self.assertEqual((out,back), (88227,88227))
        returning = dict(charter,Text=dict(charter['Text'],phase='returning'),
                         Numbers=dict(charter['Numbers'],left_at=5*86400))
        home = dict(returning,Text=dict(charter['Text'],phase='home'),
                    Numbers=dict(returning['Numbers'],home_at=5*86400+back))
        before = dict(day=5,frame={'outstation/'+edge:returning},pending={})
        after = dict(day=6,frame={'outstation/'+edge:home},pending={})
        with self.assertRaisesRegex(ValueError, 'station return'):
            audit.stations(after, before, Counter())
        after['day'] = 7
        before['day'] = 6
        audit.stations(after, before, Counter())
        self.assertFalse(audit.booked(after, {}))


class LandingChecks(unittest.TestCase):
    def setUp(self):
        self.trip = audit.Trip('freight/id', 86400, ('a>b',), 4, 'tax', 'freight')
        self.routes = {'a>b':dict(TravelDays=1)}
        self.contacts = {'a>b':[(100,0,'pier','c'), (200,1,'port','b')]}
        self.mark = 'hold/86400/100'
        self.key = 'waiting/freight%2Fid/86400/100'
        self.visit = dict(Text=dict(ticket='freight/id',region='c',site='pier',service='a>b',
                                    origin='a',kind='tax'), Refs=['a>b'],
                          Numbers=dict(units=4,started_at=86400,observed_at=86500,offset=100,step=0,
                                       leg=0,ordinary=1,served_today=1,waiting=3))
        self.desk = dict(opening=1,arrived=4,ordinary=1,hired=0,unserved=3)
        self.freight = dict(sent_day=1,remaining_days=1,elapsed_seconds=100,stopped_seconds=86300,
                            leg=0,arrived_at=0, **{self.mark:-1})
        self.row = dict(day=2,arrivals={},frame={self.key:self.visit,
                        'handling/c':dict(Numbers=self.desk), 'freight/id':dict(Numbers=self.freight,Text=dict(state='stopped'))})
        self.prior = dict(day=1,frame={'freight/id':dict(Numbers=dict(sent_day=1))})

    def replay(self):
        return audit.handling(self.row, self.prior, [self.trip], self.routes, self.contacts,
                              {'c':1,'b':4}, Counter())

    def test_wait_stops_next_contact_and_progress(self):
        delay = self.replay()['freight/id']
        self.assertEqual(delay, 86300)
        audit.journey(self.row, self.prior, self.trip, self.routes, delay, Counter())
        self.freight['elapsed_seconds'] += 1
        with self.assertRaisesRegex(ValueError, 'progress'):
            audit.journey(self.row, self.prior, self.trip, self.routes, delay, Counter())
        self.row['frame']['handling/b'] = dict(Numbers=dict(arrived=4,ordinary=4,opening=4))
        with self.assertRaisesRegex(ValueError, 'coverage'):
            self.replay()

    def test_damage_waiting_and_desk_receipts(self):
        for target, key, amount in ((self.desk,'opening',2),(self.desk,'ordinary',2),
                                    (self.desk,'unserved',0),(self.desk,'hired',-1),
                                    (self.visit['Numbers'],'waiting',0),(self.visit['Numbers'],'served_today',4),
                                    (self.visit['Numbers'],'offset',101),(self.freight,self.mark,86500)):
            before = target[key]
            target[key] = amount
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.replay()
            target[key] = before
        del self.row['frame'][self.key]
        with self.assertRaisesRegex(ValueError, 'lost waiting'):
            self.replay()

    def test_backlog_and_assistance_release_only_at_close(self):
        self.replay()
        self.prior = self.row
        carried = dict(self.visit, Text=dict(self.visit['Text'],assisted_by='local'),
                       Numbers=dict(self.visit['Numbers'],waiting_days=1,ordinary=2,served_today=3,
                                    hired=1,assisted=1,waiting=0,released_at=259200))
        self.row = dict(day=3,frame={self.key:carried,'freight/id':dict(Numbers={self.mark:-1}),
                        'handling/c':dict(Numbers=dict(opening=1,carried=3,ordinary=1,assisted=1,hired=1))})
        self.assertEqual(self.replay()['freight/id'], 259200-86500)
        self.prior = self.row
        self.row = dict(day=4,frame={'freight/id':dict(Numbers={self.mark:259200}),
                        'handling/b':dict(Numbers=dict(opening=4,arrived=4,ordinary=4))})
        self.assertEqual(self.replay()['freight/id'], 259200-86500)
        self.row['frame']['freight/id']['Numbers'][self.mark] -= 1
        with self.assertRaisesRegex(ValueError, 'physical hold'):
            self.replay()

    def test_ordinary_backlog_resumes_at_morning_cut(self):
        self.prior = self.row
        self.row = dict(day=3,frame={'freight/id':dict(Numbers={self.mark:201600}),
                        'handling/c':dict(Numbers=dict(opening=3,carried=3,ordinary=3)),
                        'handling/b':dict(Numbers=dict(opening=4,arrived=4,ordinary=4))})
        delays = audit.handling(self.row, self.prior, [self.trip], self.routes, self.contacts,
                                {'c':3,'b':4}, Counter())
        self.assertEqual(delays['freight/id'], 201600-86500)

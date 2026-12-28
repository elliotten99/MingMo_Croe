"""Stream V5 panel archives from D0. python -B tools/v5_relays.py --days 120 *.jsonl.gz

Check civil charters against the previous close, replay physical calls and
returns on the panel's uninterrupted atlas. Public post contributes traffic only.
Use the matching core checkout for historical investment decisions.
The panel has no map readout. Limits are reconstructed, not UI observations.
"""
import argparse
from collections import Counter, defaultdict
from dataclasses import dataclass
from functools import cache
import gzip
import json
from urllib.parse import quote

if __package__:
    from .v5_panel import atlas, entries, require, SHIFT, CORE, core_source_digest
else:
    from v5_panel import atlas, entries, require, SHIFT, CORE, core_source_digest

KINDS = ('outbound', 'through', 'inbound', 'denied')
DURATIONS = {'maintenance': SHIFT, 'organization': 2*SHIFT, 'equipment': 3*SHIFT}


def corridor(edge):
    return ':'.join(sorted(edge.split('>')))


@cache
def geometry():
    sites, lines, edges = atlas.read()
    segments = atlas.segment_table(edges, atlas.rows(atlas.DATA, 'segments'))
    rates = dict(road=30000, canal=45000, up=36000, down=75000, sea=110000,
                 estuary=47000, ferry=36000)
    paths, contacts, steps = {}, {}, {}
    for (a, b), line in lines.items():
        start, *legs = line.split()
        stops, times = [start], [[], []]
        for leg in legs:
            mode, end = leg.split('/')
            metres, _, _, _, rough = segments[atlas.canonical(stops[-1], mode, end)]
            for durations, kind in zip(times, (mode, atlas.REVERSE.get(mode, mode))):
                extra = rough*86400//3200 if kind == 'road' else dict(ferry=7200, estuary=14400).get(kind, 0)
                durations.append(-(-86400*metres//rates[kind])+extra)
            stops.append(end)
        path = tuple(dict.fromkeys(sites[s]['group'] for s in stops if sites[s]['group']))
        paths[a+'>'+b], paths[b+'>'+a] = path, path[::-1]
        for edge, destinations, seconds in ((a+'>'+b, stops[1:], times[0]),
                                            (b+'>'+a, stops[-2::-1], times[1][::-1])):
            offset, seen = 0, {'', a, b}
            steps[edge] = tuple(zip(destinations, seconds))
            contacts[edge] = []
            for step, (site, duration) in enumerate(steps[edge]):
                region = sites[site]['group']
                offset += duration
                if region not in seen or step == len(seconds)-1:
                    contacts[edge].append((offset, step, site, region))
                    seen.add(region)
    return paths, contacts, steps


def network(header):
    paths, contacts, _ = geometry()
    for edge, calls in contacts.items():
        require(header['routes'][edge]['TravelDays'] == -(-calls[-1][0]//86400), 'route duration '+edge)
    require({s for path in paths.values() for s in path} == set(header['regions']) and
            paths.keys() == header['routes'].keys() and
            all(r['Corridor'] == corridor(e) and type(r['Capacity']) is int and r['Capacity']>=0
                for e, r in header['routes'].items()), 'route coverage')
    return paths, contacts


def station_seconds(record):
    """Outward and reverse seconds along a travelled prefix, without terminal slack."""
    _, _, steps = geometry()
    route = record['Refs']
    last = record['Numbers']['step']
    require(route and type(last) is int and 0 <= last < len(steps[route[-1]]) and
            steps[route[-1]][last][0] == record['Text']['site'], 'station contact')
    out, back = 0, 0
    for i, edge in enumerate(route):
        a, b = edge.split('>')
        require(i == 0 or route[i-1].split('>')[1] == a, 'station connection '+edge)
        length = last+1 if i == len(route)-1 else len(steps[edge])
        out += sum(duration for _, duration in steps[edge][:length])
        back += sum(duration for _, duration in steps[b+'>'+a][-length:])
    return out, back


def traffic(row, paths):
    totals, lines, denied = defaultdict(Counter), defaultdict(Counter), Counter()
    for edge, rec in entries(row, 'traffic_edge/'):
        origin, dest = edge.split('>')
        for key, amount in rec['Numbers'].items():
            site = key.removeprefix('denied/')
            require(type(amount) is int and amount > 0 and site in paths[edge], 'traffic '+edge)
            if site != key:
                require(site == origin, 'refusal '+edge)
                kind = 'denied'
                denied[edge] += amount
            else:
                kind = 'outbound' if site == origin else 'inbound' if site == dest else 'through'
            totals[site][kind] += amount
            lines[site]['service/'+corridor(edge)] += amount
    for fact in (row['batch'] or {}).get('Facts', {}).get('carrier_requests', []):
        edge, amount = fact['Text']['edge'], fact['Numbers']['attempted']
        require(0 < amount <= denied[edge] and fact['Subject'] == edge.split('>')[0], 'refusal '+edge)
        denied[edge] -= amount
    require({k:dict(v) for k, v in totals.items()} == {k:v['Numbers'] for k, v in entries(row, 'traffic/')},
            'regional traffic')
    return totals, lines


def investment_queue(row, prior):
    """Trace seller refusals to a received, funded order and its own history."""
    queue = defaultdict(Counter)
    refusals = Counter()
    day = row['day']
    fields = ('refusal_units', 'refusal_day', 'refusal_peak', 'refusal_days', 'refusal_new')
    for route, order in entries(row, 'granary/order/'):
        n, t = order['Numbers'], order['Text']
        old = prior['frame'].get('granary/order/'+route, {})
        last = old.get('Numbers', {})
        if old.get('Text', {}).get('quote') != t.get('quote') or last.get('ordered_day') != n.get('ordered_day'):
            last = {}
        if n.get('refusal_day') != day:
            require(all(n.get(k)==last.get(k) for k in fields), 'refusal carry '+route)
            continue
        units = n['refusal_units']
        site = t['seller']
        edge = t['seller_leg'] if t.get('via') else t.get('local_leg', route)
        refusals[edge] += units
        peak = last.get('refusal_peak', 0)
        age = last['refusal_days']+1 if last.get('refusal_day')==day-1 else 1
        fresh = max(0, units-peak)
        require(all(type(n[k]) is int for k in fields) and
                old['Text']['stage']=='at_market' and 0 < last['broker_day'] < day <= n['expires'] and
                0 < units <= min(n['unclaimed'], last['escrow']//last['unit_price']) and
                edge.startswith(site+'>') and refusals[edge]<=row['frame']['traffic_edge/'+edge]['Numbers']['denied/'+site]
                and (n['refusal_days'],n['refusal_peak'],n['refusal_new'])==(age,max(peak,units),fresh),
                'order refusal '+route)
        receipt = queue[site]
        receipt['grain_new'] += fresh
        receipt['grain_repeat'] += units-fresh
        if t['stage']=='at_market' and day<n['expires']:
            receipt['grain_backlog'] += units
            receipt['grain_wait_days'] = max(receipt['grain_wait_days'],age)
    return queue


def timber_risk(prior, site, timber):
    """Identify the marginal workpiece losing an input to the cart."""
    local = prior['frame']['local/'+site]['Numbers']
    ore = prior['accounts'][site]['SectorStock'].get('ore',0)
    pieces = []
    for key, count in local.items():
        if not key.endswith(('/practice', '/iron_tools')):
            continue
        if key.startswith('prod_ready/') and prior['day']%30:
            age = SHIFT*30
        elif key.startswith('prod_wip/'):
            days, _, part = key.split('/')[1].partition('~')
            age = int(days)*SHIFT + int(part or 0)
        else:
            continue
        # Completed jobs use ascending keys; unfinished cohorts resume
        # oldest first, in reverse key order for ties.
        iron = key.endswith('/iron_tools')
        pieces.append((age,iron if age==SHIFT*30 else not iron,iron,count))
    tools = 0
    for age, _, iron, count in sorted(pieces, reverse=True):
        if iron:
            count = min(ore,count)
            ore -= count
            tools += min(timber,count)
        timber -= count
        if timber<=0:
            return age,tools,0
    return 0,tools,timber


def service_offer(n, hands):
    """Forecast before work and traffic, with the prior household count."""
    basic = (min(n['households'], hands//2)+2)//3
    unit = max(1, basic)
    gross = basic + n['teams'] + 3*n['equipment']
    away, wear = n['committed_away'], n['wear']
    def free(extra=0, damage=wear):
        return max(0, min(hands, gross+extra-damage//unit)-away)
    places = free()
    gain = shifts = 0
    # Find the largest wear still allowing one more place. Only the
    # first shift pays down the old unit, subsequent shifts use today's.
    target = away + places + 1
    if wear >= n['wear_unit'] and target <= min(gross, hands):
        threshold = (gross-target+1)*unit-1
        after = wear-n['wear_unit']
        gain = free(damage=after)-places
        shifts = 1 + (max(0, after-threshold)+unit-1)//unit
    return dict(projected_places=places, repair_gain=gain, repair_shifts=shifts,
                team_gain=free(1)-places, cart_gain=free(3)-places)


def relay_decision(site, row, prior, old, n, local, free, stock, gap, legacy, enabled, policy):
    """Rebuild each feasible local task and compare the steward's actual choice."""
    key = 'judgment/'+site+'/relay'
    choice = row['frame'].get(key)
    require(bool(choice)==bool(legacy and free and enabled), 'relay review '+site)
    if not choice:
        return legacy
    meta, tags = choice['Numbers'], choice['Text']
    seat = 'member/'+site+'/steward/1'
    manager = row['frame'][seat]
    prior_m = Counter(prior['frame'].get(seat,{}).get('Numbers',{}))
    profile = manager['Numbers']
    duty = profile['public_duty']
    confidence = prior_m['relay_confidence']
    risk = profile['risk_basis']+max(0,prior_m['failed']-prior_m['helped'])
    care = profile['care_basis']+min(1,local['house_care_gap'])
    unit = old['wear_unit']
    loss, denied = old['wear']//unit, min(3, old['denied'])
    reserve = 1+min(2,local['window_gap'])+int(free==1)
    basis = {}
    loss_cost = 0
    can_build = n['teams'] and gap>=3 and stock
    if policy is not None:
        previous = Counter(prior['frame']['local/'+site]['Numbers'])
        competing = previous['prod_prep']+previous['prod_target']+previous['prod_industry']
        reserve += int(free<=competing)
        denied = min(3,old['denied']-old['grain_repeat']+old['grain_wait_days'])
        lost = tools = kit = 0
        offer = service_offer(n, free+local['diet_workers'])
        require(all(type(meta.get(k)) is int and meta[k]==v for k,v in offer.items()),
                'relay service offer '+site)
        can_build = can_build and offer['cart_gain']
        if can_build:
            lost, tools, spare = timber_risk(prior, site, stock)
            canal = prior['frame'].get('canal/'+site, {})
            case = Counter(canal.get('Numbers', {}))
            tags_before = canal.get('Text', {})
            sector = prior['accounts'][site]['SectorStock']
            if (spare==1 and tools and not sector.get('iron_tools') and
                tags_before.get('stage')=='Registered' and tags_before.get('reason')=='ShortStock' and
                case['pledged']==1 and case['reviewed_day']>case['registered_day'] and
                row['day']<=case['pledge_through'] and previous['available_cash']>=case['wage']):
                kit = 2
            loss_cost = (lost+SHIFT-1)//SHIFT+kit
        basis.update(competing_shifts=competing,work_at_risk_seconds=lost,backed_tools=tools,kit_cost=kit,
                     investment_demand=max(old['investment_memory'],old['grain_backlog']),waiting_value=denied)
    def remaining(action):
        return (DURATIONS[action]-old['progress/'+action]+SHIFT-1)//SHIFT
    scores = {'keep':reserve+care}
    proven = not n['teams'] and not denied and old['wear']>=max(3,unit//3)
    if policy is None:
        if loss:
            scores['maintenance'] = 2+loss+2*duty+denied-remaining('maintenance')
        cart_value = 10
    else:
        basis['organization_risk'] = int(not proven)
        if offer['repair_shifts']:
            scores['maintenance'] = 2+max(1,offer['repair_gain'])+2*duty+denied-offer['repair_shifts']
        cart_value = 4*offer['cart_gain']-2
    if gap>0 and (policy is None or offer['team_gain']):
        scores['organization'] = 4+min(3,gap)+denied+confidence-remaining('organization')-risk*int(not proven)
    if can_build:
        scores['equipment'] = cart_value+denied+confidence-remaining('equipment')-2*risk-loss_cost
    best = min(scores,key=lambda k:(-scores[k],k))
    if policy is not None:
        reasons = dict(maintenance='no_wear_loss' if not loss else 'no_added_service',
                       organization='no_shortage' if not gap else 'no_added_service',
                       equipment='no_team' if not n['teams'] else 'no_timber' if not stock else
                                 'insufficient_demand' if gap<3 else 'no_added_service')
        for action, score in scores.items():
            reasons[action] = ('declined' if score<=0 else 'selected' if action==best else
                               'tie_break' if score==scores[best] else 'lower_score')
        require({k[7:]:v for k,v in tags.items() if k.startswith('reason:')}==reasons,
                'relay reasons '+site)
    basis.update(day=row['day'],observed_day=prior['day'],pressure=old['pressure'],denied=old['denied'],
                 loss=loss,shortage=gap,free_shifts=free,free_timber=stock,duty=duty,confidence=confidence,
                 risk=risk,care=care,reserve_value=reserve,score=scores[best])
    require(tags['actor']==manager['Text']['id'] and tags['seat']==seat and tags['intent']
            and all(type(meta.get(k)) is int and meta[k]==v for k,v in basis.items()) and tags['choice']==best and
            {k[6:]:v for k,v in meta.items() if k.startswith('score:')}==scores, 'relay decision '+site)
    return '' if best=='keep' else best


def shift(site, row, prior, old, local, room, enabled, policy=None):
    n = old.copy()
    if old['teams'] > old['teams_away'] and old['idle_days'] and old['idle_days'] % 30 == 0:
        n['teams'] -= 1
        n['disbanded'] += 1
    canal = row['frame'].get('canal/'+site, {})
    pledge = (canal.get('Text', {}).get('supply') == 'pledge' and
              canal.get('Numbers', {}).get('released_day') == row['day'])
    stock = prior['accounts'][site]['SectorStock'].get('timber', 0)
    unit = old['wear_unit']
    demand = old['pressure'] if policy is None else max(old['investment_memory'],old['grain_backlog'])
    gap = demand//max(3, unit//3) - n['teams'] - 3*n['equipment']
    if old['self_carry'] + n['teams'] + 3*n['equipment'] >= old['hands']:
        gap = 0
    gap = max(gap,0)
    task = ''
    if old['wear'] >= unit:
        task = 'maintenance'
    elif gap > 0 and old['self_carry'] + n['teams'] + 3*n['equipment'] < old['hands']:
        task = 'equipment' if n['teams'] and gap >= 3 and stock > pledge else 'organization'
    free = room-local['diet_workers']-local['initiative_workers']
    task = relay_decision(site,row,prior,old,n,local,free,stock-pledge,gap,task,enabled,policy)
    workers = int(bool(task) and free>0)
    used = sum(local[k] for k in ('diet_workers', 'initiative_workers', 'tender_workers', 'moving_today', 'warning_today',
                                   'garden_workers', 'prod_prep', 'prod_farm', 'prod_industry'))
    require(workers == local['carrier_workers'] and used + workers <= room, 'shift '+site)
    lost = workers*local['weather_farm_lost']
    require(0 <= lost <= workers*SHIFT, 'stopped '+site)
    work = workers*SHIFT-lost
    n['workers'], n['worked_today'], n['stopped_today'] = workers, work, lost
    n['work_seconds'] += work
    done = ''
    if task:
        key = 'progress/'+task
        complete, n[key] = divmod(n[key]+work, DURATIONS[task])
        if complete:
            done = task
            if done == 'maintenance':
                n['maintained'] += unit
                n['wear'] -= unit
            else:
                n['teams' if done == 'organization' else 'equipment'] += 1
    timber = n['timber_today'] = int(done == 'equipment')
    n['timber_used'] += timber
    cuts = {c['second']:c['changes'].get(site, {}).get('timber', stock) for c in row['cuts']}
    held = int(task=='equipment' and workers and old['progress/equipment']+SHIFT>=DURATIONS['equipment'])
    require(stock >= local['timber_held'] == pledge+held and timber <= held and
            cuts[61199] == stock-pledge and cuts[61200] == stock-pledge-timber, 'timber '+site)
    # The monthly workshop and outbound repair kits post after the shift.
    closing = cuts[61200]
    if row['batch']:
        industry = row['batch']['Industry'].get(site, {})
        closing += industry.get('SectorProduced', {}).get('timber', 0)
        closing -= industry.get('SectorUsed', {}).get('timber', 0)
        closing -= sum(p['Kind'] in ('repair_purchase', 'repair_gift') and p['Origin'] == site
                       for k, p in row['pending'].items() if k not in prior['pending'])
    require(row['accounts'][site]['SectorStock'].get('timber', 0) == closing >= 0, 'closing timber '+site)
    hold = 'no_free_shift' if task and not workers else 'weather' if lost == SHIFT else ''
    return n, dict(assignment=task, completed=done, hold=hold)


def carriers(row, prior, paths, regions, counts, enabled, policy=None):
    if prior and policy is not None:
        queue = investment_queue(row, prior)
    totals, lines = traffic(row, paths)
    require({k for k, _ in entries(row, 'carrier/')} == set(regions), 'carrier coverage')
    for site in regions:
        key = 'carrier/'+site
        people = row['accounts'][site]['People']
        if prior is None:
            n, tags = Counter(), {}
            homes = (people+3)//4
            hands = people-row['census'][site]['dependents']
        else:
            old = Counter(prior['frame'][key]['Numbers'])
            if policy is not None and 'canal/'+site in row['frame']:
                order = row['frame']['canal/'+site]
                case = Counter(order['Numbers'])
                grant = policy.get('v5/canal/'+site, {}).get('Numbers', {})
                through = 0
                if (order['Text'].get('reason')=='ShortStock' and case['pledged']==1 and
                        grant.get('stock_limit',1)>0):
                    through = min(case['reviewed_day']//10*10+10, grant.get('last_day',2**31-1))
                require(case['pledge_through']==through, 'canal review '+site)
            local = Counter(row['frame']['local/'+site]['Numbers'])
            room = local['house_work_cap']-sum(local[k] for k in ('canal_today', 'public_today', 'service_today'))
            require(type(local['initiative_workers']) is int and 0 <= local['initiative_workers'] <= room,
                    'initiative shifts '+site)
            hands, homes = min(people, room-local['initiative_workers']), row['frame']['kin/'+site]['Numbers']['units_closed']
            n, tags = shift(site, row, prior, old, local, room, enabled, policy)
            decision = row['frame'].get('judgment/'+site+'/relay')
            if decision:
                counts['steward_'+decision['Text']['choice']] += 1
            n['day'] = row['day']
            signal = sum(totals[site].values())
            passed = signal-totals[site]['denied']
            n['idle_days'] = 0 if signal else old['idle_days']+1
            n['pressure'] = old['pressure']*6//7+signal
            if policy is not None:
                for field in ('grain_new', 'grain_repeat', 'grain_backlog', 'grain_wait_days'):
                    n[field] = queue[site][field]
                n['investment_memory'] = old['investment_memory']*6//7+signal-n['grain_repeat']
            for k in {k for k in old if k.startswith('service/')} | lines[site].keys():
                n[k] = old[k]*6//7+lines[site][k]
            n['wear'] += passed
            if n['equipment']:
                broken, remainder = divmod(n['equipment_use']+passed, 60)
                broken = min(n['equipment'], broken)
                n['retired'] += broken
                n['equipment'] -= broken
                n['equipment_use'] = remainder if n['equipment'] else 0
            for k in KINDS:
                n[k] = totals[site][k]
                n[k+'_total'] += n[k]
            counts.update(totals[site])
            counts.update(timber_used=n['timber_today'], worked_seconds=n['worked_today'],
                          stopped_seconds=n['stopped_today'])
            counts.update({k:n[k]-old[k] for k in ('maintained', 'retired', 'disbanded')})
        basic = (min(homes, hands//2)+2)//3
        specialist, loss = n['teams']+3*n['equipment'], n['wear']//max(1, basic)
        places = min(hands, max(0, basic+specialist-loss))
        n['hands'], n['households'] = hands, homes
        n['self_carry'], n['wear_unit'], n['wear_loss'] = basic, max(1, basic), loss
        n['specialist_places'], n['places'] = specialist, places
        actual = row['frame'][key]
        require(actual['Text'] == dict(region=site, **tags), 'assignment '+site)
        numbers = actual['Numbers']
        required = {'places', 'hands', 'households', 'self_carry', 'wear_unit', 'wear_loss', 'specialist_places'}
        if prior:
            required.update((*KINDS, 'worked_today', 'stopped_today', 'timber_today', 'workers', 'day', 'wear'))
        if policy is not None:
            required.add('investment_memory')
            if prior:
                required.update(('grain_new','grain_repeat','grain_backlog','grain_wait_days'))
        require(required <= numbers.keys(), 'missing receipt '+site)
        for k in n.keys() | numbers.keys():
            value = numbers.get(k, 0)
            require(type(value) is int and value == n[k] >= 0, f'{key} {k} {value} != {n[k]}')


def limits_at(row, paths, works):
    roster = {id_:r['Numbers'] for id_, r in entries(row, 'carrier/')}
    by_site = Counter()
    for edge, amount in works.items():
        by_site[edge.split('>')[0]] += amount
    def limit(site, extra):
        n = roster[site]
        return min(n['hands'], n['places']+extra)
    limits = {s:limit(s, by_site[s]) for s in roster}
    for edge in paths:
        limits[edge] = limit(edge.split('>')[0], works[edge])
    return limits


def upkeep(row, prior, works, calls, paths):
    month = row['day']//30
    def demand(edge):
        site = edge.split('>')[0]
        return prior['frame']['carrier/'+site]['Numbers'].get('service/'+corridor(edge), 0)
    if month % 6 == 0:
        for site in {e.split('>')[0] for e in works if works[e]}:
            edges = [e for e in works if works[e] and e.startswith(site+'>')]
            works[min(edges, key=lambda e:(demand(e), e))] -= 1
    for f in row['batch']['Facts']['public']:
        n, t, s = f['Numbers'], f['Text'], f['Subject']
        if f['Topic'] == 'route_upkeep_requested':
            edges = [e for e in paths if e.startswith(s+'>')]
            edge = min(edges, key=lambda e:(-demand(e), e))
            require(t['edge'] == edge and demand(edge) > 0 and n['work_month'] == month+1 and
                    0 < n['requested'] <= n['funded'], 'upkeep call '+s)
            calls[s, month+1, edge] += n['requested']
        elif f['Topic'] in ('public_service_performed', 'route_upkeep_unfilled') and t.get('purpose') == 'route_upkeep':
            edge = t['edge']
            require(n['labor_month'] == month-1 and n['effective_month'] == month+1 and
                    0 <= n['units'] == n['workers_used'] <= n['requested'] ==
                    calls.pop((s, month-1, edge), 0) and n['requested'] > 0, 'upkeep receipt '+s)
            works[edge] += n['units']
    require(all(m >= month for _, m, _ in calls), 'missing upkeep result')


def check_room(paths, limits, old, fresh):
    def pooled(loads):
        amounts = Counter()
        for edge, value in loads.items():
            require(type(value) is int and value >= 0, 'reservation '+edge)
            require(edge in paths, 'unknown service '+edge)
            for pool in (edge.split('>')[0], edge):
                amounts[pool] += value
        return amounts
    held, added = pooled(old), pooled(fresh)
    for pool, amount in added.items():
        require(amount <= max(0, limits[pool]-held[pool]), 'overbooked '+pool)
    return sum(held[k] > limits[k] for k in held)


DAY = 86400
SALES = ('trade', 'fiber_trade', 'repair_purchase')
PAYMENTS = ('payment', 'repair_payment')


@dataclass(frozen=True)
class Trip:
    ticket: str
    start: int
    route: tuple
    units: int
    kind: str
    clock: str


def daily_trips(row):
    """Private correspondence, work crews and obligations in road/load."""
    for key, rec in row['frame'].items():
        n, t = rec['Numbers'], rec.get('Text', {})
        if key.startswith(('trade/post/', 'trade/review/', 'granary/order/', 'foreign/order/')):
            if not n.get('remaining'):
                continue
            route = (t['edge'],) + ((t['second_edge'],) if t.get('second_edge') else ())
            stage = t.get('stage')
            kind = 'post'
            if stage == 'remit':
                kind = 'money'
            elif stage in ('cargo', 'return') or (stage == 'reply' and n.get('cargo') == 1):
                kind = 'goods'
            yield Trip(key, n['leg_start_day']*DAY, route, 1, kind, 'leg')
        elif key.startswith('canal/') and not key.startswith('canal/previous/'):
            for leg, field in (('offer','offer_sent'), ('work','released_day'), ('return','return_day')):
                if t.get(leg+'_edge') and n.get(field) and not n.get(leg+'_arrived_at'):
                    yield Trip(key, n[field]*DAY, (t[leg+'_edge'],), 1,
                               'post' if leg == 'offer' else 'people', leg)
        elif key.startswith('duty/') and n.get('return_at') and not n.get('home_at'):
            route = tuple(t['return_edge/'+str(i)] for i in range(n['return_legs']))
            yield Trip(key, n['return_at'], route, n['returning'], 'people', 'duty')
        elif key.startswith('due/') and n.get('sent_day') and not n.get('paid_day'):
            start = (n['sent_day']-1)*DAY+n.get('start_second', 28800)
            yield Trip(key, start, (t['route'],), 1, 'money', 'due')


def naturals(numbers, label):
    require(all(type(x) is int and x >= 0 for x in numbers.values()), label)


def handling(row, prior, trips, routes, contacts, limits, counts):
    """Reconstruct the shared queues from the atlas, independently of reported progress."""
    close = row['day']*DAY
    dawn = close-DAY
    desks = defaultdict(Counter)
    waiting = dict(entries(row, 'waiting/'))
    old = dict(entries(prior, 'waiting/'))
    delay, blocked, holds = Counter(), set(), defaultdict(dict)

    def serve(key, visit, first):
        t, n = visit['Text'], Counter(visit['Numbers'])
        ticket, region = t['ticket'], t['region']
        mark = f"hold/{n['started_at']}/{n['offset']}"
        if not first and not n['waiting']:
            require(n['released_at'] == dawn, 'invalid release '+key)
            release = dawn
        else:
            desk = desks[region]
            desk['opening'] = limits[region]
            desk['arrived' if first else 'carried'] += n['waiting']
            served = min(n['waiting'], desk['opening']-desk['ordinary'])
            desk['ordinary'] += served
            n['waiting'] -= served
            if not n['waiting']:
                if first:
                    return
                release = dawn+28800
            else:
                actual = waiting.pop(key, None)
                require(actual and actual['Refs'] == visit['Refs'], 'lost waiting '+key)
                recorded = actual['Numbers']
                naturals(recorded, 'negative waiting '+key)
                n['ordinary'] += served
                n['served_today'] = served
                n['waiting_days'] += int(not first)
                # A completed shift can clear only this residual, at close.
                for kind in ('hired','assisted'):
                    extra = recorded.get(kind, 0)-n[kind]
                    require(0 <= extra <= n['waiting'], 'excess '+kind+' '+key)
                    n[kind] += extra
                    n['waiting'] -= extra
                    n['served_today'] += extra
                    desk[kind] += extra
                if n['served_today'] > served:
                    require(not first and actual['Text'].get('assisted_by'), 'premature assistance '+key)
                    t = dict(t, assisted_by=actual['Text']['assisted_by'])
                require(actual['Text'] == t, 'waiting identity '+key)
                if not n['waiting']:
                    n['released_at'] = close
                desk['unserved'] += n['waiting']
                require(n == Counter(recorded) and {'units','waiting','ordinary','served_today','step','leg'}
                        <= recorded.keys(), 'waiting balance '+key)
                blocked.add(ticket)
                release = -1
        holds[ticket][mark] = release

    for key, visit in sorted(old.items(), key=lambda p:(p[1]['Numbers']['observed_at'], p[0])):
        serve(key, visit, False)

    parties, shared = {}, Counter()
    for trip in trips:
        if trip.kind == 'migration':
            leader = 'freight/'+prior['frame'][trip.ticket]['Text']['passage_lead']
            parties[trip.ticket] = leader
            shared[leader] += trip.units
    require(shared.keys() <= parties.keys(), 'lost journey leader')
    calls = []
    for trip in trips:
        ticket = trip.ticket
        if trip.kind == 'post' or parties.get(ticket, ticket) != ticket:
            continue
        before = prior['frame'].get(ticket, {}).get('Numbers', {})
        begin = 0
        for leg, edge in enumerate(trip.route):
            for at, step, site, region in contacts[edge]:
                offset = begin+at
                wall = trip.start+offset+delay[ticket]
                if wall > close or ticket in blocked and wall > dawn:
                    break
                mark = f'hold/{trip.start}/{offset}'
                if wall <= dawn:
                    release = holds[ticket].get(mark, before.get(mark))
                    if release is not None:
                        if release == -1:
                            delay[ticket] += close-wall
                            break
                        require(wall <= release <= close, 'invalid hold '+ticket)
                        delay[ticket] += release-wall
                    continue
                key = f"{quote(ticket, safe='')}/{trip.start}/{offset}"
                units = shared.get(ticket, trip.units)
                visit = dict(Numbers=dict(started_at=trip.start, observed_at=wall, offset=offset,
                                          step=step, leg=leg, units=units, waiting=units),
                             Text=dict(site=site, region=region, ticket=ticket, kind=trip.kind,
                                       service=edge, origin=trip.route[0].split('>')[0]),
                             Refs=list(trip.route[:leg+1]))
                calls.append((wall, key, visit))
            begin += routes[edge]['TravelDays']*DAY

    for wall, key, visit in sorted(calls, key=lambda p:p[:2]):
        ticket = visit['Text']['ticket']
        if ticket not in blocked:
            serve(key, visit, True)
            if ticket in blocked:
                delay[ticket] += close-wall
    for member, leader in parties.items():
        if member != leader:
            delay[member] = delay[leader]
            holds[member].update(holds[leader])
    require(not waiting, 'unreached waiting '+str(list(waiting)[:1]))
    require(holds.keys() <= {trip.ticket for trip in trips}, 'detached waiting')
    for trip in trips:
        ticket = trip.ticket
        changes = holds[ticket]
        before = prior['frame'].get(ticket, {}).get('Numbers', {})
        expected = {k:v for k,v in before.items() if k.startswith('hold/')}
        expected.update(changes)
        actual = row['frame'][ticket]['Numbers']
        require({k:v for k,v in actual.items() if k.startswith('hold/')} == expected, 'physical hold '+ticket)
    actual = dict(entries(row, 'handling/'))
    require(desks.keys() == actual.keys(), 'handling coverage')
    for region, expected in desks.items():
        n = actual[region]['Numbers']
        naturals(n, 'negative handling '+region)
        require({'opening','ordinary'} <= n.keys() and expected == Counter(n), 'handling balance '+region)
        for key in ('arrived','carried','ordinary','hired','assisted','unserved'):
            counts['handling_'+key] += expected[key]
    return delay


def journey(row, prior, trip, routes, delay, passed):
    """Match actual time and position before issuing any return charter."""
    ticket = trip.ticket
    rec = row['frame'][ticket]
    n = rec['Numbers']
    old = prior['frame'].get(ticket, {}).get('Numbers', {})
    close = row['day']*DAY
    total = sum(routes[e]['TravelDays']*DAY for e in trip.route) or DAY
    elapsed = min(total, close-trip.start-delay)
    left = total-elapsed
    arrival = 0 if left else trip.start+elapsed+delay
    if trip.clock == 'freight':
        leg, end = 0, 0
        before = old.get('elapsed_seconds', 0)
        for edge in trip.route:
            a,b = edge.split('>')
            if before <= end < elapsed:
                passed[edge,a] += trip.units
            end += routes[edge]['TravelDays']*DAY
            if before < end <= elapsed:
                passed[edge,b] += trip.units
            leg += int(end <= elapsed)
        waiting = any(v == -1 for k,v in n.items() if k.startswith('hold/'))
        state = 'settled' if arrival else 'stopped' if waiting else 'in_transit'
        require(rec['Text']['state'] == state and n['remaining_days'] == -(-left//DAY) and
                n['elapsed_seconds'] == elapsed and n['leg'] == leg and
                n['sent_day']*DAY == trip.start and n['stopped_seconds'] == delay and
                n['arrived_at'] == arrival and n.get('arrived_day', 0) == (row['day'] if arrival else 0) and
                (ticket.removeprefix('freight/') in row['arrivals']) == bool(arrival), 'freight progress '+ticket)
    elif trip.clock == 'leg':
        if n['leg_start_day']*DAY == trip.start:
            require(n['leg_stopped_seconds'] == delay and n['leg_arrived_at'] == arrival and
                    n['remaining'] == -(-left//DAY), 'letter progress '+ticket)
        else:
            require(arrival and n['leg_start_day'] == row['day'], 'replaced letter '+ticket)
    elif trip.clock == 'duty':
        require(n['return_stopped'] == delay and n['return_remaining'] == left and
                n.get('home_at', 0) == arrival, 'duty progress '+ticket)
    else:
        prefix = '' if trip.clock == 'due' else trip.clock+'_'
        require(n[prefix+'stopped_seconds'] == delay and n.get(prefix+'arrived_at', 0) == arrival,
                'journey progress '+ticket)
    return arrival


def homeward(row, prior, routes, departures, counts):
    """Arrivals become empty charters. Only a physical return releases one."""
    expected, returned = {}, Counter()
    close = row['day']*DAY
    for key, rec in entries(prior, 'homeward/'):
        n, edge = rec['Numbers'], rec['Text']['charter']
        end = n['left_at']+sum(routes[e]['TravelDays']*DAY for e in rec['Refs'])
        if end > close:
            expected[key] = rec
        else:
            returned[edge] += n['places']
    for trip, at in departures:
        key = quote(trip.ticket, safe='')+'/'+str(at)
        reverse = ['>'.join(reversed(e.split('>'))) for e in reversed(trip.route)]
        places = (prior['frame'][trip.ticket]['Numbers'].get('charter_units', trip.units)
                  if trip.kind=='migration' else trip.units)
        expected[key] = dict(Text=dict(ticket=trip.ticket, charter=trip.route[0]),
                             Numbers=dict(left_at=at, places=places), Refs=reverse)
    for _, rec in entries(row,'homeward/'):
        naturals(rec['Numbers'], 'invalid empty return')
    require(expected == dict(entries(row, 'homeward/')), 'physical return mismatch')
    released = dict(entries(row, 'returned/'))
    require(returned.keys() == released.keys(), 'return coverage')
    for edge, amount in returned.items():
        n = released[edge]['Numbers']
        naturals(n, 'invalid return '+edge)
        require(n == {'places':amount}, 'return balance '+edge)
    counts['returned_places'] += sum(returned.values())


def offers(row):
    reservations = Counter()
    for home, rec in entries(row, 'work_offer/'):
        t, n = rec['Text'], rec['Numbers']
        edge, places = t['service'], n['places']
        require(type(places) is int and places >= 0 and t['employer'] == home and
                ((places == 0 and t['undertaking'] == 'hire_here') or
                 (places > 0 and t['undertaking'] == 'send_relief' and edge.split('>')[0] == home)),
                'charter offer '+home)
        if places:
            reservations[edge] += places
    return reservations


def stations(row, prior, counts):
    """A second-day crew inherits at most the places reserved by yesterday's offer."""
    old = dict(entries(prior, 'outstation/'))
    promised = offers(prior)
    close = row['day']*DAY
    for key, r in entries(row, 'outstation/'):
        edge, phase, places = r['Text']['service'], r['Text']['phase'], r['Numbers']['places']
        n = r['Numbers']
        require(type(places) is int and places > 0 and phase and r['Refs'] and key == edge == r['Refs'][0],
                'station charter '+key)
        out, back = station_seconds(r)
        previous = old.pop(key, None)
        before = previous['Text']['phase'] if previous else 'home'
        if before == 'home':
            require(phase == 'outbound' and places <= promised.pop(edge, 0) and n['started_at'] == close,
                    'unreserved station '+key)
            counts['outstations_started'] += 1
        else:
            prior_n = previous['Numbers']
            require(previous['Refs'] == r['Refs'] and all(prior_n[k] == n[k]
                    for k in ('places','step','started_at')), 'changed station '+key)
            if before == 'outbound':
                at = n.get('departure_at', n['started_at'])+out
                require((phase == 'outbound' and at > close) or
                        (phase == 'on_site' and at <= close and n['arrived_at'] == at), 'station arrival '+key)
            elif before == 'on_site':
                require(phase == 'on_site' or (phase == 'returning' and n['left_at'] == close),
                        'station departure '+key)
            else:
                at = prior_n['left_at']+back
                require(n['left_at'] == prior_n['left_at'] and ((phase == 'returning' and at > close) or
                        (phase == 'home' and at <= close and n['home_at'] == at)), 'station return '+key)
        if phase != 'home':
            counts['outside_place_days'] += places
    require(all(r['Text']['phase']=='home' for r in old.values()), 'station vanished')


def booked(row, payments):
    """All physical commitments at a close, before admitting that evening's offers."""
    held = Counter()
    for key, p in row['pending'].items():
        if p['Kind'] in PAYMENTS:
            edge, units = payments[key]
            if edge:
                held[edge] += units
        elif p['Route']:
            seats = p['Load']
            if p['Kind']=='migration':
                seats = row['frame']['freight/'+key]['Numbers'].get('charter_units',seats)
            held[p['Route'][0]] += seats
    for edge, rec in entries(row, 'road/'):
        held[edge] += rec['Numbers'].get('load', 0)
    for _, rec in entries(row, 'homeward/'):
        held[rec['Text']['charter']] += rec['Numbers']['places']
    for _, rec in entries(row, 'outstation/'):
        if rec['Text']['phase'] != 'home':
            held[rec['Text']['service']] += rec['Numbers']['places']
    return held


def reservations(row, prior, routes, contacts, limits, payments, counts):
    # Only a first service and its origin are charged. Remittances inherit
    # the original load, which can outlive a monthly settlement archive.
    held = booked(prior, payments)
    held.update(offers(prior))
    fresh, daily = Counter(), Counter()
    old, pending = prior['pending'], row['pending']
    require(old.keys()-pending.keys() == row['arrivals'].keys(), 'ticket continuity')
    due = {}
    trips = list(daily_trips(prior))
    for key, p in old.items():
        current = pending[key] if key in pending else row['arrivals'][key]
        ticket = 'freight/'+key
        n = row['frame'][ticket]['Numbers']
        start = prior['frame'][ticket]['Numbers']['sent_day']*DAY
        eaten = n.get('passage_used', 0)+n.get('passage_private_used', 0) if p['Kind']=='migration' else 0
        require(type(current['Load']) is int and all(current[k] == p[k] for k in ('Id','Route','ReturnRoute','Kind','Basis')) and
                current['Load'] == n['load'] == p['Load']-eaten > 0 and eaten >= 0,
                'changed booking '+key)
        if p['Kind']=='migration' and 'charter_units' in n:
            require(prior['frame'][ticket]['Numbers']['charter_units']==n['charter_units']>=p['Load'],
                    'eating released a carrier '+key)
        trips.append(Trip(ticket, start, tuple(p['Route']), p['Load'], p['Kind'], 'freight'))
        if key not in pending:
            if p['Kind'] in PAYMENTS:
                del payments[key]
            elif p['Kind'] in SALES:
                due[key] = p

    grain = {r['Text']['goods'] for _, r in entries(row, 'granary/order/')
             if r['Numbers'].get('dispatched_day') == row['day']}
    for key in sorted(pending.keys()-old.keys()):
        p = pending[key]
        n = row['frame']['freight/'+key]['Numbers']
        require(p['Id'] == key and type(p['Load']) is int and p['Load'] == n['load'] > 0 and
                n['sent_day'] == row['day'] and not n.get('elapsed_seconds') and not n.get('stopped_seconds'),
                'dispatch '+key)
        require(not any(k.startswith('hold/') for k in n), 'premature hold '+key)
        if p['Kind']=='migration' and 'charter_units' in n:
            require(n['charter_units']==p['Load'], 'incorrect opening charter')
        if p['Kind'] in PAYMENTS:
            sale = due.pop(p['Basis'], None)
            require(sale and p['Load'] == 1 and sale['ReturnRoute'] == p['Route'] and
                    (sale['Kind']=='repair_purchase') == (p['Kind']=='repair_payment') and
                    bool(p['Route']) == bool(sale['Route']), 'unreserved return '+key)
            payments[key] = (next(iter(sale['Route']), None), sale['Load'])
            counts['converted_returns'] += 1
        elif p['Route']:
            edge = p['Route'][0]
            if key.startswith('daily/') or key in grain:
                daily[edge] += p['Load']
            else:
                require(row['day']%30 == 0, 'off-cycle booking '+key)
                fresh[edge] += p['Load']
        counts['multi_leg'] += int(len(p['Route']) > 1)
    require(not due, 'missing return')

    active = set()
    underway = set(trips)
    current_trips = list(daily_trips(row))
    for trip in current_trips:
        require(trip.route and trip.units > 0 and trip.ticket not in active, 'invalid trip '+trip.ticket)
        active.add(trip.ticket)
        start = (row['day']-1)*DAY if trip.clock in ('due','duty') else row['day']*DAY
        if trip.start >= start:
            require(trip.start <= row['day']*DAY, 'early dispatch '+trip.ticket)
            daily[trip.route[0]] += trip.units
            if trip.clock in ('due','duty'):
                trips.append(trip)
        else:
            require(trip in underway, 'changed road trip '+trip.ticket)
    delay = handling(row, prior, trips, routes, contacts, limits, counts)
    departures, passed, road = [], Counter(), Counter()
    for trip in trips:
        at = journey(row, prior, trip, routes, delay[trip.ticket], passed)
        if at and trip.route and trip.kind not in SALES+PAYMENTS:
            departures.append((trip, at))
        if not at and trip.clock != 'freight':
            require(trip.ticket in active, 'missing road trip '+trip.ticket)
    for (edge, site), amount in passed.items():
        require(row['frame']['traffic_edge/'+edge]['Numbers'].get(site, 0) >= amount, 'passage '+edge)
    for trip in current_trips:
        road[trip.route[0]] += trip.units
    actual = dict(entries(row, 'road/'))
    require(actual.keys() == road.keys() | daily.keys(), 'road coverage')
    for edge, rec in actual.items():
        n = rec['Numbers']
        naturals(n, 'negative road '+edge)
        require(Counter(n) == Counter(load=road[edge], new_load=daily[edge]), 'road balance '+edge)
    fresh.update(daily)
    homeward(row, prior, routes, departures, counts)
    stations(row, prior, counts)
    counts['fresh_charter_units'] += sum(fresh.values())
    counts['held_charter_unit_days'] += sum(held.values())
    return held, fresh


class RelayAudit:
    """Use the panel's current and previous daily record without a second parse."""
    def __init__(self):
        self.header, self.paths, self.day = None, None, -1
        self.counts = Counter(dict.fromkeys(KINDS, 0))
        self.works, self.calls, self.payments = Counter(), Counter(), {}

    def check(self, row, prior):
        self.day += 1
        day = self.day
        require(row['day'] == day, 'nonconsecutive day')
        if day == 0:
            self.header = row['header']
            self.paths, self.contacts = network(self.header)
            self.policy = row['options']['Parameters'] if any(
                'investment_memory' in r['Numbers'] for _,r in entries(row,'carrier/')) else None
            require(self.policy is not None or self.header['source'] != core_source_digest(CORE),
                    'missing relay investment ledger')
            self.enabled = row['options']['Parameters'].get('v5/autonomy',{}).get('Numbers',{}).get('enabled',1)
            require(not row['pending'] and not any(k.startswith(('road/','waiting/','handling/','outstation/','work_offer/',
                    'homeward/','returned/')) for k in row['frame']), 'opening reservations')
        else:
            limits = limits_at(prior, self.paths, self.works)
            held, fresh = reservations(row, prior, self.header['routes'], self.contacts, limits,
                                       self.payments, self.counts)
            self.counts['overhang_pool_days'] += check_room(self.paths, limits, held, fresh)
            if day % 30 == 0:
                upkeep(row, prior, self.works, self.calls, self.paths)
        carriers(row, prior, self.paths, self.header['regions'], self.counts, self.enabled, self.policy)
        # Evening offers may use today's completed work and physical returns.
        offered = offers(row)
        if offered:
            check_room(self.paths, limits_at(row, self.paths, self.works), booked(row, self.payments), offered)
            self.counts['fresh_charter_units'] += sum(offered.values())

    def summary(self):
        return dict(case=self.header['scenario'], days=self.day, regions=len(self.header['regions']),
                    public_places=sum(self.works.values()), **self.counts)


def audit(rows, days=None):
    check, prior = RelayAudit(), None
    for day, row in enumerate(rows):
        try:
            check.check(row, prior)
            prior = row
        except (KeyError, TypeError, ValueError, ZeroDivisionError) as exc:
            raise ValueError(f'D{day}: {exc}') from exc
    require(check.day > 0 and days in (None, check.day), 'incomplete panel')
    return check.summary()


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--days', type=int)
    parser.add_argument('archives', nargs='+')
    args = parser.parse_args()
    for path in args.archives:
        with gzip.open(path, 'rt', encoding='utf8') as stream:
            print(json.dumps(audit(map(json.loads, stream), args.days), sort_keys=True))

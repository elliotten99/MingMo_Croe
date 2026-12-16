"""Stream a V5 panel archive (with sibling manifest) or Endurance log to JSON.

Model observations only. Gap = need - eaten, including deferred rations. A miss
requires positive need and zero eaten. Supply is the remaining daily sale
ceiling, not a shipment. Direct sellers have mutual contacts and two static
routes, ignoring closures, competition and licences. Gap breakdowns overlap
across axes, not within an axis. Current receipts cannot feed today's meal.
The market funnel covers granary orders only. positive_seen counts newly
observed positive offers, already_too_late uses the signing deadline rule.
Transit days sum dispatch-to-delivery spans. Zero tails count consecutive
zero-work days at the end. Zero work means populated with
house_work_cap == 0, distinct from zero full fitness. Checkpoints cannot date
daily onsets. No simulation, history reconstruction or parameter fitting.
"""
import argparse
from collections import Counter, defaultdict
import gzip
import hashlib
import json
from pathlib import Path


def contacts(header):
    # Reference capacity is not a booking limit. This axis is purely
    # geographic, including corridors whose opening reference is zero.
    edges = {(r['Origin'], r['Destination']) for r in header['routes'].values()}
    regions = header['regions']
    return {b: {s for s in spec['MarketContacts'] if s != b and
                b in regions[s]['MarketContacts'] and (s, b) in edges and (b, s) in edges}
            for b, spec in regions.items()}


def orders(row, previous, routes, first, counts):
    """Count events once despite persistent rows and delayed regional reports."""
    active = {}
    delivered = Counter()
    day = row['day']
    for key, record in row['frame'].items():
        if not key.startswith('granary/order/'):
            continue
        t, n = record['Text'], record['Numbers']
        stage, buyer = t['stage'], t['buyer']
        quote = t.get('quote')
        active[key] = quote, stage
        old_quote, old_stage = previous.get(key, (None, None))
        if stage == 'at_market' and n['broker_day'] < day:
            counts['at_market_wait_days'] += 1
        if n.get('inquiry_day') == day:
            counts['inquiries'] += 1
        if n.get('quoted_day') == day and not n['offered']:
            counts['zero_replies'] += 1
            if day - n['inquiry_day'] > 30:
                counts['zero_replies_over_30d'] += 1
        if n.get('offered') and n.get('heard_day') and (old_quote != quote or old_stage == 'quote'):
            counts['positive_seen'] += 1
            first[buyer].setdefault('offer_seen', day)
            # Earliest possible seller review, without queues or closures.
            reverse = routes[t['back']]['TravelDays']
            if t.get('via'):
                reverse += routes[t['broker_leg']]['TravelDays']
            review = max(day, n['heard_day'] + 1) + reverse + 1
            limit = n['expires']
            if t.get('channel') == 'licensed_market':
                limit = min(limit, 30 * n['market_valid_until'])
            counts['already_too_late'] += int(review > limit)
        if stage == 'expired' and active[key] != previous.get(key):
            counts['expired'] += 1
        for event in ('ordered', 'declined', 'dispatched', 'delivered', 'refunded', 'paid'):
            if n.get(event + '_day') != day:
                continue
            counts[event] += 1
            first[buyer].setdefault(event, day)
            if event == 'ordered':
                counts['requested_grain'] += n['requested']
                counts['authorized_silver'] += n['requested'] * n['unit_price']
            if event == 'dispatched':
                counts['sent_grain'] += n['grain']
            if event == 'delivered':
                delivered[buyer] += n['grain']
                counts['arrived_grain'] += n['grain']
                counts['transit_days'] += day - n['dispatched_day']
            if event == 'paid':
                counts['received_silver'] += n['silver']
            if event == 'refunded':
                counts['returned_silver'] += n['refund']
    return active, delivered


def daily(rows, manifest):
    opening = next(rows)
    h = opening['header']
    if opening['day'] != 0 or h['source'] != manifest['core_sha256'] or h['scenario'] != manifest['case']:
        raise ValueError('opening does not match manifest')
    direct = contacts(h)
    first = {s: {} for s in direct}
    by_site = {s: Counter() for s in direct}
    gap = defaultdict(Counter)
    funnel = Counter(ordered=0, dispatched=0, delivered=0, paid=0, arrived_grain=0,
                     received_silver=0, already_too_late=0, positive_seen=0)
    prior = {}
    zero = Counter()
    waiting, last = defaultdict(Counter), Counter()
    cuts = defaultdict(dict)
    days = 0
    for days, row in enumerate(rows, 1):
        if row['day'] != days:
            raise ValueError('nonconsecutive panel day')
        frame = row['frame']
        prior, delivered = orders(row, prior, h['routes'], first, funnel)
        last.clear()
        stalled = Counter()
        for k, ticket in frame.items():
            if not k.startswith('waiting/'):
                continue
            area, kind = (ticket['Text'][x] for x in ('region','kind'))
            units = ticket['Numbers']['waiting']
            if not units:
                continue
            if units < 0 or area not in by_site:
                raise ValueError('invalid handling queue')
            last[kind] += units
            stalled[area] += units
            bucket = waiting[kind]
            bucket.update(unit_days=units, ticket_days=1)
            bucket['oldest'] = max(bucket['oldest'],ticket['Numbers'].get('waiting_days',0))
        books = {s: frame['granary/' + s] for s in direct}
        sale = {s for s, b in books.items() if b['Numbers']['sale']}
        regular = {s for s in sale if books[s]['Numbers'].get('routine_sale', 1)}
        for site, totals in by_site.items():
            n = frame['local/' + site]['Numbers']
            m = books[site]['Numbers']
            start = first[site]
            need, eaten = n['need'], n['eaten']
            short = need - eaten
            if n['day'] != days or not 0 <= eaten <= need:
                raise ValueError('invalid ration record')
            miss = need > 0 and eaten == 0
            empty = n['opened_people'] > 0 and n['house_work_cap'] == 0
            no_full = n['opened_people'] > 0 and not n['house_full_fit']
            no_light = n['opened_people'] > 0 and n.get('house_light_fit') == 0
            totals.update(waiting_units=stalled[site],waiting_without_full=stalled[site]*int(no_full),
                          waiting_without_light=stalled[site]*int(no_light),
                          no_light_days=int(no_light))
            if empty:
                zero[site] += 1
            else:
                if zero[site] and n['opened_people']:
                    totals['recoveries'] += 1
                zero[site] = 0
            if days%30==0 or (empty and zero[site]==1) or (miss and 'miss' not in start):
                cuts[site][days] = dict({k:n[k] for k in ('opened_people','need','eaten','house_debt_milli',
                    'house_full_fit','house_full_limit','house_light_fit','house_work_cap','house_care_hold',
                    'house_care_pool','house_care_gap','house_waiting_present','harvest_need','harvest_gap',
                    'prod_grain_posted','prod_farm','window_gap') if k in n},waiting=stalled[site],
                    stock=row['accounts'][site]['Grain'], stage=books[site]['Text']['stage'])
            for tag, yes in [('gap', short), ('miss', miss), ('zero_work', empty),
                             ('zero_full',no_full), ('zero_light',no_light), ('waiting',stalled[site]),
                             ('warning', n.get('advance_warning')), ('seek', m['seek'])]:
                if yes:
                    start.setdefault(tag, days)
            food = frame['diet/' + site]['Numbers']['food_eaten']
            totals.update(need=need, eaten=eaten, gap=short, deferred=n.get('paced_grain', 0),
                          misses=int(miss), zero_days=int(empty),
                          zero_fit_days=int(n['opened_people'] > 0 and not n['house_full_fit']),
                          zero_with_miss=int(empty and miss), arrived_grain=delivered[site],
                          arrived_at_zero=delivered[site] if empty else 0,
                          farm_days=n['prod_farm'], non_grain_eaten=food,
                          harvest_posted=n['prod_grain_posted'] if row['batch'] else 0)
            if short:
                nearby = direct[site] & sale
                supply = ('direct_routine' if nearby & regular else 'direct_emergency_only' if nearby
                          else 'remote_only' if sale - {site} else 'none')
                gap['supply'][supply] += short
                gap['book_stage'][books[site]['Text']['stage']] += short
                gap['ordinary_budget']['positive' if m['budget'] else 'zero'] += short
                gap['work']['zero' if empty else 'positive'] += short
    if not days or days != manifest['days']:
        raise ValueError('panel length does not match manifest')
    for site, totals in by_site.items():
        totals['zero_tail'] = zero[site]
        totals['final_grain'] = row['accounts'][site]['Grain']
        totals['final_people'] = row['accounts'][site]['People']
        totals['sold_grain'] = books[site]['Numbers']['sold']
        if totals['arrived_grain'] != books[site]['Numbers']['purchased']:
            raise ValueError('delivery mismatch at ' + site)
    overall = Counter()
    for totals in by_site.values():
        overall.update(totals)
    for kind, bucket in waiting.items():
        bucket['at_close'] = last[kind]
    return dict(mode='daily', manifest=manifest, totals=overall, gap_units=gap, granary=funnel,
                waiting=waiting, cuts=cuts,
                first_days=first, regions=by_site)


def endurance(rows):
    config = next(rows)
    if config['kind'] != 'configuration':
        raise ValueError('expected Endurance configuration')
    fields = config['columns']
    checks = []
    day = 0
    finished = False
    for row in rows:
        if finished:
            raise ValueError('unexpected data after finish')
        if row['kind'] == 'finished':
            if not day == row['day'] == config['through']:
                raise ValueError('wrong final day')
            finished = True
            continue
        if row['kind'] != 'checkpoint' or row['day'] <= day:
            raise ValueError('invalid or failed checkpoint')
        day = row['day']
        sites = {s: dict(zip(fields, v, strict=True)) for s, v in row['regions'].items()}
        if day in config['check'] or day == config['through']:
            sums = {k: sum(v[k] for v in sites.values()) for k in
                    ('arrived_grain', 'actual_gap', 'missed_meals', 'idle_days', 'deferred_grain')}
            checks.append(dict(day=day, people=row['people'], no_capacity=row['no_capacity'],
                               grain=row['grain'], produced=row['produced'], **sums))
    if not finished or not day:
        raise ValueError('incomplete Endurance log')
    return dict(mode='checkpoints', source=config['source'], variants=config['variants'], seed=config['seed'],
                scenario=config['scenario'], checks=checks,
                final={s: {k: v[k] for k in ('people', 'grain', 'workforce', 'idle_days', 'arrived_grain',
                                             'actual_gap', 'produced', 'grant_cash')} for s, v in sites.items()})


def analyze(path):
    if path.name.endswith('.jsonl.gz'):
        manifest = json.loads(path.with_suffix('').with_suffix('.manifest.json').read_text(encoding='utf-8'))
        with path.open('rb') as raw:
            digest = hashlib.sha256()
            for block in iter(lambda: raw.read(1 << 20), b''):
                digest.update(block)
            if digest.hexdigest() != manifest['raw_sha256']:
                raise ValueError('archive digest mismatch')
            raw.seek(0)
            with gzip.GzipFile(fileobj=raw) as stream:
                return daily(map(json.loads, stream), manifest)
    with path.open(encoding='utf-8') as stream:
        return endurance(map(json.loads, stream))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('input', type=Path, help='panel *.jsonl.gz or Endurance *.jsonl')
    args = parser.parse_args()
    print(json.dumps(analyze(args.input), sort_keys=True))

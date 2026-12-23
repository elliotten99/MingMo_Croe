"""Trace food, care, farm work and harvest from one ordinary V5 panel.

python -B tools/v6_food_loop.py RUN.jsonl.gz [--onset] > PRIVATE.json

Requires the sibling manifest, current core and runner, normal plain or whole
opening, and default policy inputs. Output retains the V6 work window schema.
food.daily reports cumulative demand and intake, output through close, and
the current batch posted_after_meal excluded from the cumulative ceiling.
"""
import argparse
from bisect import bisect_left
from collections import Counter
import gzip
import hashlib
import json
from pathlib import Path

if __package__:
    from . import v5_panel as panel, v6_work_windows as windows
    from .v6_onset import Decisions
else:
    import v5_panel as panel, v6_work_windows as windows
    from v6_onset import Decisions


LIMITS = [
    'Pool all opening grain including relief and observed output instantly, ignoring '
    'ownership, transport, reserves, other uses and losses. Hold demand and output fixed. '
    'The running maximum deficit bounds missed meals. Later crops cannot repair them.',
    'Paced and other split the observed gap. The physical bound overlaps both. '
    'The excess over the bound cannot be attributed to distribution or execution alone.',
    'Before is the last adjacent day with capacity. Its prior_close precedes the '
    'recorded choice. Other same-day outcomes need not have been known then. '
    'A choice or remaining roster does not demonstrate an executable alternative. '
    'Last farm day before refers to the preceding continuous positive span only.',
    'Farm seconds are derived from farm assignments and weather loss. Settlement seconds '
    'measure the same work when present. Prep and crop stage do not establish sowing. '
    'Sowing is unobserved in these standard panels.',
    'Next harvest is the first observed harvest close on or after a span starts, '
    'including zero yield. Multiple windows can point to one harvest. Links are temporal.'
]


def opening_stock(row):
    panel.require(row['pending'] in ({}, []) and
                  not any(k.startswith(('work_offer/', 'outstation/')) for k in row['frame']),
                  'unreconciled opening custody')
    panel.require(row['options']['Parameters'].get('v5/sowing', {}).get('Numbers', {}).get('enabled', 0) == 0,
                  'unexpected sowing option')
    accounts = row['accounts'].values()
    panel.require(all(windows.count(a[k]) for a in accounts for k in ('Grain', 'relief_grain', 'Produced')),
                  'invalid opening stock')
    return sum(a['Grain'] + a['relief_grain'] for a in accounts)


def close_food(food, day, totals, output, posted):
    ceiling = food['opening'] + output - posted
    need, eaten = totals['need'], totals['eaten']
    if need - ceiling > food['minimum_gap']:
        food.update(first_deficit=food['first_deficit'] or day, peak_day=day, minimum_gap=need-ceiling)
    excess = need - eaten - food['minimum_gap']
    panel.require(excess >= 0, 'meals above food ceiling')
    food['gap_above_minimum'] = excess
    food['daily'].append(dict(day=day, need=need, eaten=eaten, paced=totals['paced'], other=totals['other'],
                              output=output, posted_after_meal=posted, ceiling=ceiling,
                              minimum_gap=food['minimum_gap']))


def region_day(row, site, month):
    frame = row['frame']
    n = frame['local/' + site]['Numbers']
    meal = frame['diet/' + site]['Numbers']['food_eaten']
    lost = n.get('weather_farm_lost', 0)
    other = n['need'] - n['eaten'] - n['paced_grain']
    cap, pool, hold = n['house_work_cap'], n['house_care_pool'], n['house_care_hold']
    full, limit = n['house_full_fit'], n['house_full_limit']
    panel.require(all(windows.count(v) for v in (meal, lost, n['paced_grain'], other, cap, pool, hold,
                  full, limit, n['prod_prep'], n['prod_farm'])) and meal <= n['eaten'] and
                  n['prod_prep'] + n['prod_farm'] <= cap <= min(pool-hold, limit) and limit <= full and
                  lost <= panel.SHIFT, 'invalid meal or labor split ' + site)
    seconds = n['prod_farm'] * (panel.SHIFT - lost)
    settlement = frame.get('settlement/' + site, {}).get('Numbers', {})
    month.update(need=n['need'], eaten=n['eaten'], seconds=seconds)
    panel.require(divmod(month['seconds'], panel.SHIFT) == (n['prod_farm_days'], n.get('prod_farm_remainder', 0)) and
                  settlement.get('field_seconds', seconds) == seconds, 'inconsistent farm work ' + site)
    return dict(need=n['need'], eaten=n['eaten'], non_grain=meal, paced=n['paced_grain'], other=other,
                house_care_hold=hold, prod_prep=n['prod_prep'], prod_farm=n['prod_farm'],
                farm_seconds=seconds, harvest=0, populated_with_capacity=int(n['opened_people'] > 0 and cap > 0))


def batch_close(row, sites, months, harvests):
    batch = row['batch']
    panel.require(batch['Regions'].keys() == sites.keys() == batch['Industry'].keys() and
                  'sowing' not in batch['Facts'], 'unexpected batch scope')
    receipts = [f for f in batch['Facts']['environment'] if f['Topic'] == 'region_environment_settled']
    env = {f['Subject']: f['Numbers'] for f in receipts}
    panel.require(len(receipts) == len(env) and env.keys() == sites.keys(), 'harvest scope')
    for site, m in months.items():
        region, e = batch['Regions'][site], env[site]
        posted = row['frame']['local/' + site]['Numbers']['prod_grain_posted']
        panel.require(windows.count(posted) and posted == region['Produced'] == e['production'] and
                      e['day'] == row['day'] and e['harvest'] in (0, 1) and (e['harvest'] or not posted) and
                      region['Consumed'] == m['eaten'] and region['Need'] == m['need'] and
                      batch['Industry'][site]['FoodDelivered'] == 0, 'inconsistent batch ' + site)
        if e['harvest']:
            harvests[site][row['day']] = dict(grain=posted, month_farm_seconds=m['seconds'],
                                               crop_water_need=e.get('crop_water_need'),
                                               crop_water_used=e.get('crop_water_used'))
        sites[site][-1]['harvest'] = posted
        m.clear()


def capacity_limit(node):
    if not node['opened_people']:
        return 'unpopulated'
    if node['house_work_cap']:
        return 'open'
    if not node['house_full_fit']:
        return 'no_full_fit'
    if not node['house_full_limit']:
        return 'no_full_available'
    if not node['house_care_pool']:
        return 'empty_pool'
    return 'care' if node['house_care_pool'] == node['house_care_hold'] else 'later_duties'


def summarize(days, start, end):
    totals = Counter()
    first = None
    for day in range(start, end+1):
        item = days[day-1]
        totals.update(item)
        if item['farm_seconds'] and first is None:
            first = day
    return dict(totals, first_farm_day=first)


def link(track, days, harvests):
    track.update(food=summarize(days, 1, len(days)), harvests=harvests)
    dates = list(harvests)
    for day, node in track['nodes'].items():
        cut = days[day-1]
        prior = days[day-2] if day > 1 else None
        node.update(limit=capacity_limit(node), other=cut['other'], farm_seconds=cut['farm_seconds'],
                    prior_close=dict(day=day-1, need=prior['need'], eaten=prior['eaten'],
                                     grain=node['opening_grain']) if prior else None)
    for window in track['windows']:
        previous = window['before'] or 0
        while previous and days[previous-1]['populated_with_capacity'] and not days[previous-1]['farm_seconds']:
            previous -= 1
        window['last_farm_day_before'] = previous if previous and days[previous-1]['farm_seconds'] else None
        for period in (window['zero'], window['recovery']):
            if period:
                index = bisect_left(dates, period['first'])
                period.update(food=summarize(days, period['first'], period['last']),
                              next_harvest_day=dates[index] if index < len(dates) else None)


def daily(rows, manifest, onset=False):
    decisions = None
    sites, months, harvests = {}, {}, {}
    food = dict(first_deficit=None, peak_day=None, minimum_gap=0, daily=[])
    totals = Counter()

    def observe():
        nonlocal decisions
        for day, row in enumerate(rows):
            # Let the existing clock, opening, roster, stock and shortage checks
            # consume the same frame before interpreting its food observations.
            yield row
            try:
                panel.require(not any(k.startswith('sowing/') for k in row['frame']), 'unexpected sowing')
                if day == 0:
                    food['opening'] = opening_stock(row)
                    initial = sum(a['Produced'] for a in row['accounts'].values())
                    for site in row['header']['regions']:
                        sites[site], months[site], harvests[site] = [], Counter(), {}
                    if onset:
                        decisions = Decisions(sites)
                    continue
                if decisions:
                    decisions.observe(row["frame"], day)
                for site, days in sites.items():
                    days.append(region_day(row, site, months[site]))
                if row['batch'] is not None:
                    batch_close(row, sites, months, harvests)
                posted = 0
                for days in sites.values():
                    totals.update(days[-1])
                    posted += days[-1]['harvest']
                amounts = [a['Produced'] for a in row['accounts'].values()]
                output = sum(amounts) - initial
                panel.require(all(map(windows.count, amounts)) and output == totals['harvest'] + totals['non_grain'],
                              'production disagrees with meals and harvest')
                close_food(food, day, totals, output, posted)
            except (KeyError, TypeError, ValueError, AttributeError) as exc:
                raise ValueError(f'day {day}: {exc}') from exc

    result = windows.daily(observe(), manifest)
    for site, track in result['regions'].items():
        link(track, sites[site], harvests[site])
        if decisions:
            track['previous_meal'] = decisions.attach(site, track['windows'])
    limits = windows.LIMITS + LIMITS
    if decisions:
        limits.append('Compare populated positive-capacity days followed by a populated day. '
                      'Empty means zero regional staple after issue, before subsequent receipts. '
                      'Orders open at close include only signed purchases without delivery or refund. '
                      'First-day facts may post later than the roster. These are repeated observations, '
                      'not independent events, actor knowledge or proof of causation.')
    return dict(result, food=food, sowing=None, limitations=limits)


def analyze(path, onset=False):
    panel.require(path.name.endswith('.jsonl.gz'), 'expected a daily V5 panel')
    meta = json.loads(path.with_suffix('').with_suffix('.manifest.json').read_text(encoding='utf-8'))
    panel.require(isinstance(meta, dict) and windows.count(meta.get('seed')) and
                  type(meta.get('whole')) is bool and windows.count(meta.get('days')) and meta['days'] > 0,
                  'invalid panel manifest')
    key = panel.identity('normal', meta['seed'], whole=meta['whole'])
    def decode(stream):
        for line in stream:
            panel.require(line.endswith(b'\n'), 'incomplete panel line')
            yield json.loads(line)

    with path.open('rb') as raw:
        digest = hashlib.file_digest(raw, 'sha256').hexdigest()
        expected = dict(key, days=meta['days'], raw_sha256=digest, interrupted=False)
        panel.require(meta == expected and all(type(meta[k]) is type(v) for k, v in expected.items()),
                      'unexpected panel identity or digest')
        raw.seek(0)
        with gzip.GzipFile(fileobj=raw) as stream:
            return daily(decode(stream), meta, onset=onset)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('input', type=Path)
    parser.add_argument('--onset', action='store_true', help='compare retained and lost capacity by prior meal')
    args = parser.parse_args()
    print(json.dumps(analyze(args.input, args.onset), sort_keys=True))

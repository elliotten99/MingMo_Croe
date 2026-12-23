"""V6-005. Compare the opening food balance under two settlement clocks.

python -B tools/v6_bridge.py RUN.jsonl.gz > PRIVATE.json

Use a current ordinary panel with its manifest. The reference comparison
holds opening residents at home. The bounds use observed resident demand.
"""
import argparse
from collections import Counter
import gzip
import hashlib
import json
from pathlib import Path

if __package__:
    from . import v6_food_loop as food
else:
    import v6_food_loop as food

panel, count = food.panel, food.windows.count
require = panel.require
PERIOD = 30  # ProductionClock.Period, also the denominator in World.DailyHouseholdFood.
# ResourceClock.Duration and Advance. These are growth intervals in effective
# days for the normal synthetic opening, independent of dates of settlement.
GROWTH = {'fish': 60, 'livestock': 180}


def calendar(seasons, days):
    """Scheduled settlements, including zero yields. Skip the extra winter part."""
    cuts = []
    for period in range(1, days // PERIOD + 1):
        window = panel.season_window(period)
        if window['part'] == 1 and window['season'] in seasons:
            cuts.append(period * PERIOD)
    return cuts


def extractable(kind, capacity, through):
    """Upper bound on resource units posted strictly before this meal."""
    if capacity <= 1:  # ResourceClock.Reserve
        return 0
    closes = [d for d in range(PERIOD, through, PERIOD) if kind != 'fish' or
              panel.season_window(d // PERIOD)['season'] not in (1, 5, 6, 12)]
    if not closes:
        return 0
    # A full fish habitat has no vacancy until the first legal posting.
    # Allow herd growth even from opening in case of an early animal loss.
    # Relax habitat/feed constraints, allow one lot at a time. Growth on
    # the last eligible day cannot be in that day's opening offer.
    start = closes[0] if kind == 'fish' else 0
    renewed = max(0, closes[-1] - start - 1) // GROWTH[kind]
    return capacity - 1 + renewed


def resources(row, regions):
    frame = row['frame']
    require(not any(k.startswith('garden/') for k in frame) and
            not any(k.startswith('v5/garden') for k in row['options']['Parameters']),
            'unexpected short crop')
    require({s for s, _ in panel.entries(row, 'resource/')} == regions.keys(), 'resource scope')
    for name, account in row['accounts'].items():
        if name not in regions:
            require(not any(account['SectorStock'].get(k, 0) for k in GROWTH), 'untracked food')
    stocks = Counter()
    habitats = Counter()
    for site, spec in regions.items():
        a = row['accounts'][site]['SectorStock']
        diet = frame['diet/'+site]['Numbers']
        source = frame['resource/'+site]['Numbers']
        require(count(a['fish']) and count(a['livestock']) and spec['Numbers']['sector_enabled'] == 1
                and (a['fish'], a['livestock'], 0, 0) ==
                (diet['fresh'], diet['live'], diet['salted'], diet['meat']), 'opening diet '+site)
        stocks.update(fresh=a['fish'], live=a['livestock'], dressing_limit=max(0, a['livestock']-1))
        for kind in GROWTH:
            cap = spec['Numbers']['ecology/'+kind]
            require(count(cap) and cap == source['capacity/'+kind] == source['opening/'+kind] ==
                    source['standing/'+kind] and source.get('age/'+kind, 0) == 0,
                    'expected full opening habitat '+site)
            stocks['standing_'+kind] += cap
            habitats[kind, cap] += 1
    return stocks, habitats


def observed(daily, opening, stocks, habitats, cut):
    if len(daily) < cut:
        return None
    first = ideal_first = None
    gap = 0
    for row in daily[:cut]:
        day = row['day']
        require(day == cut or not row['posted_after_meal'], 'early crop')
        # No earlier grain settlement. The output remainder is already
        # served fish and meat. Replace it entirely in the relaxed bound.
        other = row['output'] - row['posted_after_meal']
        if row['minimum_gap'] and first is None:
            first = day
        if (day-1) % PERIOD == 0:
            take = {k: sum(n * extractable(k, cap, day) for (kind, cap), n in habitats.items() if k == kind)
                    for k in GROWTH}
            limit = stocks['fresh'] + stocks['dressing_limit'] + sum(take.values())
        require(0 <= other <= limit, 'non-grain exceeds physical bound')
        gap = max(gap, row['need'] - opening - limit)
        if gap and ideal_first is None:
            ideal_first = day
    require(gap <= row['minimum_gap'] and opening + other == row['ceiling'], 'inconsistent food bound')
    return dict(through=cut, first_deficit=first, non_grain=other, resource_limits=take,
                ideal_supply=opening+limit, ideal_gap=gap, ideal_first_deficit=ideal_first,
                **{k: row[k] for k in ('need', 'eaten', 'paced', 'other', 'ceiling', 'minimum_gap',
                                      'posted_after_meal')})


def reference(need, stock, cut):
    # macro_environment.py settles after adding this batch's crop. Compare
    # only obligations falling BEFORE receipt. No crop is credited here.
    due = need * (cut // PERIOD)
    return dict(cut=cut, monthly_need=need, opening=stock, batch_due=due-need,
                daily_due=due, batch_balance=stock-(due-need), daily_balance=stock-due)


def compare(opening, report):
    regions = opening['header']['regions']
    stocks, habitats = resources(opening, regions)
    days = report['manifest']['days']
    local = {}
    nominal_bp = 0
    for site, spec in regions.items():
        a = opening['accounts'][site]
        seasons, shares = spec['HarvestMonths'], spec['YieldByMonthBp']
        require(seasons and all(count(m) and 1 <= m <= 12 for m in seasons)
                and len(set(seasons)) == len(seasons) and len(shares) == 12 and all(map(count, shares))
                and count(spec['YieldPerMonth']) and count(spec['NeedPerMonth'])
                and count(spec['People']) and spec['People'] == a['People'] > 0, 'invalid basis '+site)
        harvests = report['regions'][site]['harvests']
        cut = panel.harvest_close(1, tuple(seasons))
        require(sorted(harvests) == calendar(seasons, days), 'harvest calendar '+site)
        nominal_bp += spec['YieldPerMonth'] * sum(shares[m-1] for m in seasons)
        local[site] = reference(spec['NeedPerMonth'], a['Grain']+a['relief_grain'], cut)
        local[site]['grain'] = harvests[cut]['grain'] if cut <= days else None
    first = min(x['cut'] for x in local.values())
    monthly = sum(x['monthly_need'] for x in local.values())
    stock = report['food']['opening']
    pooled = reference(monthly, stock, first)
    pooled.update(nominal_12_seasons=nominal_bp / 10000, need_12_periods=monthly*12)
    for clock in ('batch', 'daily'):
        deficits = [-x[clock+'_balance'] for x in local.values() if x[clock+'_balance'] < 0]
        pooled[clock+'_local_gap'] = sum(deficits)
        pooled[clock+'_local_short'] = len(deficits)
    return dict(manifest=report['manifest'], config=report['config'], regions=local, reference=pooled,
                stocks=stocks, growth_days=GROWTH,
                observed=observed(report['food']['daily'], stock, stocks, habitats, first),
                limitations=[
                    'Reference balances compare grain including relief before the first scheduled posting. '
                    'Local totals use each local cutoff without transfers. Nominal yields assume reference '
                    'work, area and moisture, and grant no edible stock.',
                    'Observed uses the actual demand path through the final meal, including pacing. '
                    'Null means the archive ends before settlement. A zero crop is observed.',
                    'Both gaps pool stocks instantly without losses or other uses. Ideal replaces actual '
                    'non-grain meals with all processable stocks and possible earlier landings, keeping '
                    'one live animal and one breeding lot of each kind per site. Bounds overlap. '
                    'A zero bound proves neither access nor recovery.'])


def analyze(path):
    report = food.analyze(path)
    # Only the opening needs a second read. Pin that descriptor to the
    # archive checked by food.analyze, even if the path has been replaced.
    with path.open('rb') as raw:
        require(hashlib.file_digest(raw, 'sha256').hexdigest() == report['manifest']['raw_sha256'],
                'opening digest changed')
        raw.seek(0)
        with gzip.GzipFile(fileobj=raw) as stream:
            opening = json.loads(stream.readline())
    try:
        return compare(opening, report)
    except (KeyError, AttributeError, TypeError) as exc:
        raise ValueError('missing or invalid opening evidence') from exc


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('input', type=Path)
    args = parser.parse_args()
    try:
        print(json.dumps(analyze(args.input), sort_keys=True))
    except (OSError, ValueError, EOFError) as exc:
        parser.error(str(exc))

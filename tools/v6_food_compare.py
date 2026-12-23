"""Compare two verified v6_food_loop reports. Differences are after minus before."""
import argparse
import json
from pathlib import Path
import re

if __package__:
    from . import v6_work_windows as windows
else:
    import v6_work_windows as windows

require = windows.panel.require


def snapshot(report):
    meta = report['manifest'].copy()
    for key in ('core_sha256', 'runner_sha256', 'raw_sha256'):
        require(re.fullmatch('[0-9a-f]{64}', meta[key]), 'invalid ' + key)
    provenance = dict(core_sha256=meta.pop('core_sha256'), raw_sha256=meta.pop('raw_sha256'),
                      config=report['config'])
    days = meta['days']
    require(meta['baseline'] == windows.panel.BASELINE and meta['case'] == 'normal'
            and meta['interrupted'] is False and type(meta['whole']) is bool
            and windows.count(meta['seed']) and windows.count(days) and days > 0
            and meta['start_year'] == 1627 and meta['fixed_reserve'] is False
            and meta['yield_bp'] is None and meta['pace_bp'] is None and meta['reaches'] == {}
            and report['sowing'] is None, 'expected a complete ordinary panel')
    daily = report['food']['daily']
    require(len(daily) == days and all(type(row['day']) is int and row['day'] == day
                                      for day, row in enumerate(daily, 1)), 'invalid daily range')
    # The last row already contains cumulative quantities.
    food = {k: daily[-1][k] for k in ('need', 'eaten', 'output', 'minimum_gap')}
    food['gap'] = food['need'] - food['eaten']
    totals, regions = report['totals'], report['regions']
    require(regions and totals.keys() == windows.Region().counts.keys()
            and all(map(windows.count, [*totals.values(), *food.values()])), 'invalid totals')
    zero = sorted(site for site, region in regions.items() if region['counts']['open_zero'])
    require(len(zero) == totals['open_zero'], 'inconsistent open_zero')
    inputs = dict(version=report['version'], manifest=meta, sites=sorted(regions))
    return inputs, dict(provenance=provenance, totals=totals, food=food, open_zero_sites=zero)


def compare(before, after):
    inputs, left = snapshot(before)
    other, right = snapshot(after)
    require(inputs == other, 'different version, panel inputs, runner or sites')
    require(left['provenance']['core_sha256'] != right['provenance']['core_sha256'],
            'expected different cores')
    difference = {group: {k: right[group][k] - v for k, v in left[group].items()}
                  for group in ('totals', 'food')}
    return dict(inputs=inputs, before=left, after=right, difference=difference,
                limitations=['Assumes verified v6_food_loop reports. Raw archives and hashes are not rechecked.',
                             'Differences are after minus before. Matching inputs do not establish causality.',
                             'Open zero means zero household capacity at the final dawn in a populated region '
                             'with no inference beyond the observation period.'])


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('before', type=Path)
    parser.add_argument('after', type=Path)
    args = parser.parse_args()
    try:
        result = compare(*(json.loads(path.read_bytes()) for path in (args.before, args.after)))
    except (OSError, ValueError, KeyError, TypeError, AttributeError) as exc:
        parser.error(str(exc))
    print(json.dumps(result, sort_keys=True))

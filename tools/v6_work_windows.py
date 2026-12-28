"""Observe regional loss and return of household capacity in one V5 daily panel.

python -B tools/v6_work_windows.py RUN.jsonl.gz [--expect-core SHA256 --expect-runner SHA256]

The sibling manifest is required. To read another core or collector, pin its
digest explicitly. Output contains private observations, indexed by closed day.
D0 is an opening, never evidence of work. No simulation or parameter changes.
"""
import argparse
from collections import Counter
import gzip
import hashlib
import json
from pathlib import Path
import re

if __package__:
    from . import v5_panel as panel, v5_shortages as shortages
else:
    import v5_panel as panel, v5_shortages as shortages


LIMITS = [
    'A spell starts on a populated dawn with zero household capacity. Before and return '
    'require adjacent populated days. Exit ends observation even if people come back.',
    'Capacity is after care, teaching and kin duties. Full fitness, remaining assignments, '
    'recorded choices and performed work are separate. No inference of refusal or intent.',
    'Field seconds cover farm shifts after weather losses. They exclude prep. Harvest is '
    'posted at batch close only. Shop, carrier and handling evidence can overlap.',
    'Observed work is the union of effective farm, workshop and carrier time per populated '
    'day, not unique people, net output, all occupations, or proof of a feasible alternative. '
    'Local work covers days without a settlement record. A missing input is not a zero.',
    'Waiting counts outstanding units at close. A queue, an order, work and reception '
    'are different events. Today’s closing receipts cannot explain today’s roster.',
    'Short meals include deferral. Local warnings and orders do not establish remote '
    'knowledge. These regional observations identify neither individual workers nor causes.',
    'Null means unobserved or inapplicable. First positive refers to observed days only. '
    'Right censoring gives a minimum observed duration, never a permanent outcome.'
]

# Names follow the records. Keep the candidate-only participation fields nullable.
FIELDS = {
    'local': 'need eaten paced_grain opening_grain closing_grain house_debt_milli '
             'house_no_food_streak house_full_fit house_light_fit house_full_limit '
             'house_light_limit house_occupied house_care_pool house_care_hold house_care_gap '
             'house_waiting_present house_restored_adults house_resume_cap teaching_today '
             'kin_today public_today service_today canal_today prod_target prod_prep prod_farm '
             'water_shortfall weather_farm_lost advance_warning house_future_pressure '
             'house_choice_day house_seek_move',
    'diet': 'food_eaten',
    'health': 'waiting_open light_open household public unattended',
    'granary': 'seek pending budget',
    'settlement': 'field_seconds shop_seconds grain_received cargo',
    'carrier': 'worked_today stopped_today workers',
    'handling': 'arrived carried ordinary hired assisted unserved',
    'landing_order': 'hands free_silver due_soon',
    'work_shift': 'work_seconds handled_today paid',
}
TEXT = {
    'local': 'house_choice prod_stage',
    'carrier': 'assignment hold',
    'granary': 'stage',
    'landing_order': 'reason',
    'work_shift': 'result',
}
WORK = ('farm_effective_seconds', 'shop_effective_seconds', 'worked_today')
CHANNELS = ('observed_work', *WORK[:2], 'field_seconds', 'shop_seconds', 'worked_today', 'grain_received', 'waiting_units')


def count(value):
    return type(value) is int and value >= 0


def work_evidence(local, cut, site):
    # Match SettlementClock on days with both sources. Optional sub-shift keys
    # are sparse zeros. An absent whole-day counter is not a sparse zero.
    lost = local.get('weather_farm_lost', 0)
    part = local.get('prod_work_today_remainder', 0)
    farm, shop = local.get('prod_farm'), local.get('prod_work_today')
    panel.require(count(lost) and lost <= panel.SHIFT and count(part) and part < panel.SHIFT and
                  all(v is None or count(v) for v in (farm, shop, cut['worked_today'])),
                  'invalid work inputs ' + site)
    for key, raw, value in (
        ('farm_effective_seconds', 'field_seconds', None if farm is None else farm * (panel.SHIFT - lost)),
        ('shop_effective_seconds', 'shop_seconds', None if shop is None else shop * panel.SHIFT + part)
    ):
        posted = cut[raw]
        panel.require(posted is None or (count(posted) and (value is None or value == posted)),
                      'inconsistent ' + key + ' ' + site)
        cut[key] = posted if value is None else value
    times = [cut[k] for k in WORK]
    cut['observed_work'] = 1 if any(times) else (None if None in times else 0)


def observation(row, site, prior, waiting):
    day, frame = row['day'], row['frame']
    local = frame['local/' + site]['Numbers']
    people, cap = local['opened_people'], local['house_work_cap']
    panel.require(all(count(x) for x in (people, cap, local['need'], local['eaten'])) and
                  type(local['day']) is int and local['day'] == day and local['eaten'] <= local['need'],
                  'invalid roster or ration ' + site)
    account = row['accounts'][site]
    for key, start, end in [('People', 'opened_people', 'closed_people'),
                            ('Grain', 'opening_grain', 'closing_grain')]:
        panel.require(count(local[start]) and local[start] == prior[key] and
                      count(account[key]) and local[end] == account[key], 'broken ' + key + ' balance ' + site)
    cut = dict(day=day, date=row['date'], opened_people=people, closed_people=account['People'],
               house_work_cap=cap, waiting_units=waiting, relief_today=account.get('relief_today'),
               batch_grain=local.get('prod_grain_posted') if row['batch'] is not None else None)
    for group, names in FIELDS.items():
        record = frame.get(group + '/' + site, {})
        numbers = record.get('Numbers', {})
        panel.require(numbers.get('day', day) == day, 'stale ' + group + '/' + site)
        cut.update({k: numbers.get(k) for k in names.split()})
        cut.update({k: record.get('Text', {}).get(k) for k in TEXT.get(group, '').split()})
    work_evidence(local, cut, site)
    panel.require(all(cut[k] is None or count(cut[k]) for k in CHANNELS),
                  'invalid observation ' + site)
    return cut


def state(cut):
    if not cut['opened_people']:
        return 'unpopulated'
    return 'positive' if cut['house_work_cap'] else 'zero'


def span(day):
    return dict(first=day, last=day, days=0, channels={
        name: dict(observed_days=0, positive_days=0, first_positive=None, last_positive=None)
        for name in CHANNELS})


class Region:
    """Retain boundary days and first/last positives, discarding the large daily frames."""

    def __init__(self):
        self.counts = Counter(populated_days=0, zero_days=0, spells=0, recoveries=0,
                              relapses=0, exits=0, open_zero=0, open_positive=0)
        self.previous = self.active = self.positive = None
        self.ordinary = []
        self.windows = []
        self.nodes = {}

    def remember(self, cut):
        self.nodes[cut['day']] = cut
        return cut['day']

    def observe(self, cut):
        today, day = state(cut), cut['day']
        prior = state(self.previous) if self.previous else 'opening'
        self.counts['populated_days'] += today != 'unpopulated'
        self.counts['zero_days'] += today == 'zero'
        if self.active and (today == 'unpopulated' or (today == 'zero' and prior == 'positive')):
            exit_region = today == 'unpopulated'
            self.counts['exits' if exit_region else 'relapses'] += 1
            self.active.update(end='population_exit' if exit_region else 'relapse',
                               end_day=self.remember(cut))
            self.remember(self.previous)
            self.active = None
        if today == 'zero' and prior != 'zero':
            self.counts['spells'] += 1
            prior_span = None
            if prior == 'positive':
                # A previous return may end in this new spell. Never reach
                # through a preceding loss or a population exit.
                prior_span = self.positive
            self.active = dict(last_work_before=(prior_span['channels']['observed_work']['last_positive']
                                                 if prior_span else None),
                               left=prior, before=self.remember(self.previous) if prior == 'positive' else None,
                               zero=span(self.remember(cut)), recovery=None)
            self.windows.append(self.active)
        if today == 'positive':
            if prior == 'zero':
                self.counts['recoveries'] += 1
                self.remember(self.previous)
                self.positive = self.active['recovery'] = span(self.remember(cut))
            elif prior != 'positive':
                self.positive = span(day)
                self.ordinary.append(self.positive)
        if today != 'unpopulated':
            period = self.positive if today == 'positive' else self.active['zero']
            period['last'] = day
            period['days'] += 1
            for key, stats in period['channels'].items():
                value = cut[key]
                if value is None:
                    continue
                stats['observed_days'] += 1
                if value:
                    stats['positive_days'] += 1
                    stats['first_positive'] = stats['first_positive'] or day
                    stats['last_positive'] = day
        self.previous = cut

    def finish(self, reference):
        if self.active:
            self.active.update(end='right_censored', end_day=self.remember(self.previous))
            self.counts['open_' + state(self.previous)] = 1
        panel.require(all(self.counts[name] == reference[name] for name in ('zero_days', 'recoveries')),
                      'disagreement with V5 shortages')
        return dict(counts=self.counts, windows=self.windows, ordinary=self.ordinary, nodes=self.nodes)


def activity(results, days, populated):
    # A never-interrupted control must have a populated positive dawn every day.
    totals = {band: Counter(days=0, segments=0, positive_days=0, unknown_days=0)
              for band in ('uninterrupted', 'before_loss', 'partial_population', 'returned', 'zero')}

    def add(band, period):
        stats = period['channels']
        union = stats['observed_work']
        totals[band].update(segments=1, days=period['days'], positive_days=union['positive_days'],
                            unknown_days=period['days']-union['observed_days'])
        for key in WORK:
            totals[band][key + '_positive_days'] += stats[key]['positive_days']
            totals[band][key + '_unknown_days'] += period['days']-stats[key]['observed_days']

    for r in results.values():
        before = {w['before'] for w in r['windows']}
        for period in r['ordinary']:
            if period['days'] == days:
                add('uninterrupted', period)
            elif period['last'] in before:
                add('before_loss', period)
            else:
                add('partial_population', period)
        for w in r['windows']:
            add('zero', w['zero'])
            if w['recovery']:
                add('returned', w['recovery'])
    panel.require(sum(t['days'] for t in totals.values()) == populated, 'lost or duplicate activity day')
    return totals


def daily(rows, manifest):
    regions = {}
    identity = {}

    def observe():
        previous = None
        for day, row in enumerate(rows):
            try:
                panel.require(type(row['day']) is int and row['day'] == day <= manifest['days'] and
                              row['date'] == panel.closed_date(day), 'nonconsecutive day or date')
                if day == 0:
                    panel.check_opening(row, manifest)
                    panel.opening_grain(row, manifest)
                    h = row['header']
                    regions.update({site: Region() for site in h['regions']})
                    identity.update(config=h['config'], version=h['Version'])
                else:
                    panel.require(row.get('header') is None and row.get('options') is None and
                                  row['frame']['clock']['Numbers']['day'] == day and
                                  (row['batch'] is not None) == (day % 30 == 0), 'unexpected opening or clock')
                    panel.require({k for k, _ in panel.entries(row, 'local/')} == regions.keys(),
                                  'regional scope')
                    waiting = Counter()
                    for _, ticket in panel.entries(row, 'waiting/'):
                        units, site = ticket['Numbers']['waiting'], ticket['Text']['region']
                        panel.require(site in regions and count(units), 'invalid queue')
                        waiting[site] += units
                    for site, track in regions.items():
                        track.observe(observation(row, site, previous[site], waiting[site]))
                previous = row['accounts']
            except (KeyError, TypeError, ValueError, AttributeError) as exc:
                raise ValueError(f'day {day}: {exc}') from exc
            yield row
        panel.require(previous is not None, 'empty panel')

    # Run the existing daily checks and cross-check independently counted spells
    # while decoding each large frame only once. Never join two panel identities.
    reference = shortages.daily(observe(), manifest)
    results = {s: t.finish(reference['regions'][s]) for s, t in regions.items()}
    totals = Counter()
    for track in regions.values():
        totals.update(track.counts)
    return dict(manifest=manifest, **identity, totals=totals, regions=results, limitations=LIMITS,
                activity=activity(results, manifest['days'], totals['populated_days']))


def analyze(path, expect_core=None, expect_runner=None):
    panel.require(path.name.endswith('.jsonl.gz'), 'expected a daily V5 panel')
    manifest = json.loads(path.with_suffix('').with_suffix('.manifest.json').read_text(encoding='utf-8'))
    key = panel.identity('normal', 0)
    panel.require(isinstance(manifest, dict) and manifest.keys() == key.keys() | {
        'days', 'raw_sha256', 'interrupted'}, 'invalid panel manifest')
    panel.require(manifest['baseline'] == panel.BASELINE and manifest['start_year'] == key['start_year']
                  and count(manifest['seed']) and count(manifest['days']) and manifest['days'] > 0
                  and manifest['interrupted'] is False and type(manifest['whole']) is bool
                  and type(manifest['fixed_reserve']) is bool, 'invalid or interrupted panel')
    for name, expected in [('core_sha256', expect_core), ('runner_sha256', expect_runner)]:
        actual = manifest[name]
        panel.require(isinstance(actual, str) and re.fullmatch('[0-9a-f]{64}', actual) and
                      actual == (key[name] if expected is None else expected), 'wrong ' + name)

    def decode(stream):
        for line in stream:
            panel.require(line.endswith(b'\n'), 'incomplete panel line')
            yield json.loads(line)

    with path.open('rb') as raw:
        panel.require(hashlib.file_digest(raw, 'sha256').hexdigest() == manifest['raw_sha256'],
                      'archive digest mismatch')
        raw.seek(0)
        with gzip.GzipFile(fileobj=raw) as stream:
            return daily(decode(stream), manifest)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('input', type=Path)
    parser.add_argument('--expect-core', help='core_sha256 (default current tree)')
    parser.add_argument('--expect-runner', help='runner_sha256 (default current tree)')
    args = parser.parse_args()
    print(json.dumps(analyze(args.input, args.expect_core, args.expect_runner), sort_keys=True))

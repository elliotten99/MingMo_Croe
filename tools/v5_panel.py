"""Collect one private all-region run per input. Re-audit any closed prefix.

python -B tools/v5_panel.py --out /tmp/panel --cases normal --days 90
python -B tools/v5_panel.py --out /tmp/panel --seeds 0 1 --days 731 --yield-bp 8500
python -B tools/v5_panel.py --out /tmp/panel --days 180 --cached-only

Raw *.jsonl.gz contains one line per closed day incl. day zero. "frame" is
the complete day_frame.Rows (Numbers, Text, Refs), not an allowlist. Daily cuts
are sparse account snapshots relative to dawn. pending and arrivals are actual
daily tickets. batch, settled and modifiers are monthly reports.
Audits are regenerated on every invocation, including on cache hits. Only
the collector and production inputs control reuse of the raw archive.
--cache-dir (or MINGMO_V5_PANEL_CACHE) shares private archives across runs.
--out keeps an independent copy. --cached-only forbids new simulations.
On Ctrl-C, complete lines of the failed arm are audited before indexing as
an interrupted prefix. A longer request reruns that arm from its opening.
Hard kills cannot guarantee recovery. Never repair an existing cache entry.

The default horizon covers all 731 Gregorian days of 1627–28. Each 360 days
closes 12 synthetic operating periods. Calendar years and periods differ.
Omit --yield-bp to preserve the original opening. Supplying 0..10000 instead
carries grain from a synthetic prior cycle for every selected arm. Run each
arm separately if needed, then use --cached-only with matching inputs.

--whole selects WholeWorld.Prepare for every arm, including its synthetic
building capacities. --fixed-reserve disables crop-horizon forecasts without
changing the opening inventory. Raw archives distinguish all four settings.

Normal uses Game.WorldBaseline without pressure. Synthetic Huai cases require
panel/huai_v1, never a silent fallback to the normal opening. Pressure applies
8500 bp recharge loss and 1800 bp soil freezing in months 2–12 of 1627 and
1628. Buffer adds 81 opening reservoir units. Recovery omits the second
exposure. Compare those arms with pressure. The default Shock switch can
also enable later historical templates if extending through 1640.
"""
from __future__ import annotations

import argparse
from calendar import monthrange
from collections import Counter
from functools import lru_cache
from fractions import Fraction
from datetime import date, timedelta
import gzip
import hashlib
import itertools
import json
import os
import shutil
from pathlib import Path
import statistics
import subprocess
import sys
import tempfile
import zlib
from urllib.parse import quote

if __package__:
    from . import v5_atlas as atlas
    from .core_source_inventory import core_source_digest, core_source_files
else:
    import v5_atlas as atlas
    from core_source_inventory import core_source_digest, core_source_files

ROOT = Path(__file__).resolve().parents[1]
CORE = ROOT / 'src/MingMo.Core'
PROBE = ROOT / 'tests/MingMo.Panel'
CASES = ('normal', 'pressure', 'buffer', 'recovery')
BASELINE = 'daily-world-v5'
KEY_DAYS = {0, 1, 2, 3, 44, 45, 46, 179, 180, 181, 360, 361, 365, 366, 390, 391, 425, 720, 730, 731}
CARGO = ('People', 'Grain', 'Silver', 'Fiber')
TEXTILES = ('Fiber', 'BastFiber', 'Yarn', 'Cloth')
STOCK = ('People', 'Grain', 'Silver') + TEXTILES


def digest(path):
    h = hashlib.sha256()
    with path.open('rb') as stream:
        for block in iter(lambda: stream.read(1 << 20), b''):
            h.update(block)
    return h.hexdigest()


def closed_date(day):
    # D0 is the opening. D1 closes the first day.
    return (date(1627, 1, 1) + timedelta(days=max(0, day - 1))).isoformat()


@lru_cache(maxsize=512)
def season_window(period):
    """The midpoint selects the solar year. Its zero-based day ranks the window."""
    require(period >= 1, 'invalid period')
    mid = date(1627, 1, 1) + timedelta(days=period*30-15)
    index = (mid - date(mid.year, 1, 1)).days // 30 + 1
    season = min(12, index)
    part = index-season+1
    stretches = season == 12 and (mid + timedelta(days=30)).year == mid.year
    return dict(year=mid.year, season=season, part=part, parts=part+int(stretches),
                midpoint=mid.isoformat(), through_date=closed_date(period*30))


def coverage(days):
    periods = days // 30
    seasons = 0
    if periods:
        w = season_window(periods)
        seasons = (w['year']-1627)*12 + w['season'] - int(w['part'] < w['parts'])
    return dict(days=days, through_date=closed_date(days), closed_periods=periods,
                closed_seasons=seasons,
                two_operating_years=days >= 720, two_years=closed_date(days) >= '1628-12-31')


def identity(case, seed, yield_bp=None, whole=False, fixed_reserve=False, pace_bp=None, reaches=None):
    files = [CORE / 'MingMo.Core.csproj', PROBE / 'MingMo.Panel.csproj',
             *(file for _, file in core_source_files(PROBE))]
    runner = hashlib.sha256()
    for file in files:
        runner.update(file.name.encode() + b'\0' + file.read_bytes() + b'\0')
    return dict(case=case, seed=seed, start_year=1627, baseline=BASELINE, yield_bp=yield_bp,
                whole=whole, fixed_reserve=fixed_reserve, pace_bp=pace_bp, reaches=reaches or {},
                core_sha256=core_source_digest(CORE), runner_sha256=runner.hexdigest())


def collection_name(key, days, sha):
    return f"{key['case']}-{key['seed']}-{days}-{sha}"


def matching_collection(out, key, days):
    """Only closed prefixes of an intact, matching collection are reusable."""
    for path in sorted(out.glob('*.manifest.json')):
        try:
            if path.is_symlink() or not path.is_file():
                continue
            info = json.loads(path.read_text(encoding='utf-8'))
            if (not isinstance(info, dict)
                    or info.keys() != key.keys() | {'days', 'raw_sha256', 'interrupted'}
                    or any(type(info[k]) is not type(v) or info[k] != v for k, v in key.items())
                    or type(info['interrupted']) is not bool
                    or type(info['days']) is not int or info['days'] < days):
                continue
            name = collection_name(key, info['days'], info['raw_sha256'])
            if path.name != name + '.manifest.json':
                continue
            raw = out / (name + '.jsonl.gz')
            if raw.is_symlink() or not raw.is_file() or digest(raw) != info['raw_sha256']:
                continue
            # Even a short audit needs an intact archive, including its gzip trailer.
            with gzip.open(raw, 'rb') as stream:
                lines = sum(block.count(b'\n') for block in iter(lambda: stream.read(1 << 20), b''))
                if lines == info['days'] + 1:
                    return raw, info
        except (EOFError, OSError, ValueError, zlib.error):
            continue
    return None


def lookup(out, key, days):
    match = matching_collection(out, key, days)
    return match[0] if match else None


def copy_collection(raw, info, out):
    # Stage private bytes first. Publish the manifest last, from the validated snapshot.
    target = out / raw.name
    with tempfile.TemporaryDirectory(dir=out) as folder:
        tmp = Path(folder) / raw.name
        shutil.copyfile(raw, tmp, follow_symlinks=False)
        if tmp.is_symlink() or digest(tmp) != info['raw_sha256']:
            raise ValueError('collection changed during copy')
        tmp.replace(target)
    write(out / (raw.name.removesuffix('.jsonl.gz') + '.manifest.json'), info)
    return target


def write(path, value):
    with tempfile.NamedTemporaryFile(mode='w', encoding='utf-8', dir=path.parent, delete=False) as f:
        json.dump(value, f, ensure_ascii=False, indent=2)
    Path(f.name).replace(path)


def archive(tmp, out, key, days, interrupted=False, cache=None):
    if identity(key['case'], key['seed'], key['yield_bp'], key['whole'], key['fixed_reserve'], key.get('pace_bp'), key.get('reaches')) != key:
        raise ValueError('source or collector changed during simulation')
    sha = digest(tmp)
    name = collection_name(key, days, sha)
    target = out / (name + '.jsonl.gz')
    tmp.replace(target)
    info = dict(key, days=days, raw_sha256=sha, interrupted=interrupted)
    write(out / (name + '.manifest.json'), info)
    if cache is not None:
        cache.mkdir(parents=True, exist_ok=True)
        copy_collection(target, info, cache)
    return target


def recover_prefix(tmp, out, key, days, cache=None):
    """Salvage only newline-terminated days from our own interrupted writer."""
    if not tmp.exists():
        return 0
    prefix = tmp.with_suffix('.prefix.gz')
    last = -1
    with gzip.open(tmp, 'rb') as src, gzip.open(prefix, 'wb', compresslevel=1) as dst:
        try:
            for line in src:
                if last+1 >= days or not line.endswith(b'\n'):
                    break
                dst.write(line)
                last += 1
        except EOFError:
            pass  # unfinished gzip block or trailer
    if last <= 0:
        return 0
    with gzip.open(prefix, 'rt', encoding='utf-8') as f:
        audit(map(json.loads, f), last, key)
    archive(prefix, out, key, last, interrupted=True, cache=cache)
    return last


def collect(out, key, days, cache=None):
    args = [key['case'], str(key['seed']), str(days)]
    with tempfile.TemporaryDirectory(dir=out) as folder:
        tmp = Path(folder) / 'days.gz'
        try:
            subprocess.run(['dotnet', str(PROBE / 'bin/Release/net8.0/MingMo.Panel.dll'),
                            *args, str(tmp), '-' if key['yield_bp'] is None else str(key['yield_bp']),
                            str(key['whole']), str(key['fixed_reserve']),
                            '-' if key.get('pace_bp') is None else str(key['pace_bp']),
                            *(f"{k}:{v['downstream']}:{v['travel_days']}" for k,v in key.get('reaches',{}).items())],
                           check=True)
        except (KeyboardInterrupt, subprocess.CalledProcessError):
            last = recover_prefix(tmp, out, key, days, cache)
            print(f'Interrupted {args}: recovered {last} days', file=sys.stderr)
            raise
        return archive(tmp, out, key, days, cache=cache)


def require(condition, label):
    if not condition:
        raise ValueError(label)


def check_atlas(header, option):
    """Rebuild both directions from the survey and the original Connect table."""
    require(option == dict(Numbers={'enabled':1}, Text={}, Refs=[]) and
            type(option['Numbers']['enabled']) is int, 'atlas option')
    groups, original = atlas.coverage()
    _, lines, edges = atlas.read()
    segments = atlas.segment_table(edges, atlas.rows(atlas.DATA, 'segments'))
    routes = header.get('routes')
    require(groups == set(header['regions']) and isinstance(routes, dict) and
            routes.keys() == {a+'>'+b for pair in lines for a,b in (pair,pair[::-1])},
            'atlas coverage')
    rates = dict(road=30000, canal=45000, up=36000, down=75000, sea=110000,
                 estuary=47000, ferry=36000)
    transfers = dict(ferry=7200, estuary=14400)
    for (a,b), line in lines.items():
        capacity, reference = original[frozenset((a,b))]
        corridor = ':'.join(sorted((a,b)))
        if corridor in ('joseon:southeast','lingnan:southeast','songjiang:southeast'):
            transport = 'sea'
        elif 'jianghuai' in (a,b) or corridor in ('middle_yangtze:nanjing','songjiang:suzhou'):
            transport = 'river'
        else:
            transport = 'overland'
        start, *legs = line.split()
        distance = 0
        seconds = [0,0]
        for leg in legs:
            mode, end = leg.split('/')
            metres, _, _, _, rough = segments[atlas.canonical(start, mode, end)]
            distance += metres
            for i, kind in enumerate((mode, atlas.REVERSE.get(mode, mode))):
                seconds[i] += -(-86400 * metres // rates[kind]) + transfers.get(kind, 0)
                if kind == 'road':
                    seconds[i] += rough * 86400 // 3200
            start = end
        for origin, dest, duration in ((a,b,seconds[0]), (b,a,seconds[1])):
            edge = origin+'>'+dest
            days = -(-duration // 86400)
            numbers = dict(reference_days=reference, route_metres=distance,
                           transit_seconds=duration, handover_seconds=days*86400-duration)
            expected = dict(Id=edge, Origin=origin, Destination=dest, Corridor=corridor,
                            Capacity=capacity, TravelDays=days, Numbers=numbers,
                            Text=dict(route_transport_class=transport), Refs=[])
            route = routes[edge]
            require(route == expected and type(route['TravelDays']) is int and
                    type(route['Capacity']) is int and
                    all(type(n) is int for n in route['Numbers'].values()), 'atlas route '+edge)


def check_opening(r, key):
    h, o = r['header'], r['options']
    case = h['scenario']
    require(case in CASES and h['baseline'] == o['Parameters']['world_baseline']['Text']['version']
            == BASELINE and o['StartYear'] == 1627 and h['StartMonth'] == 1 and
            o['Profile'] == 'standard' and o['Shock'] == (case != 'normal'), 'opening')
    if key:
        require((case, h['source'], o['Seed']) == (key['case'], key['core_sha256'], key['seed']),
                'opening identity')
        require((h['whole'], h['fixedReserve']) == (key['whole'], key['fixed_reserve']), 'profile identity')
    params = o['Parameters']
    check_atlas(h, params.get('v5/atlas'))
    reaches = {k.removeprefix('v5/reach/'):v for k,v in params.items() if k.startswith('v5/reach/')}
    actual = {}
    for src,basin in h['basins'].items():
        if 'downstream_travel_days' not in basin['Numbers']:
            continue
        days, dest = basin['Numbers']['downstream_travel_days'], basin['Downstream']
        require(src != dest and dest in h['basins'] and type(days) is int and 1<=days<=30
                and reaches.get(src)==dict(Text={'downstream':dest},Numbers={'travel_days':days},Refs=[]),
                'river opening')
        actual[src]=dict(downstream=dest,travel_days=days)
    require(actual.keys()==reaches.keys() and (key is None or actual==key.get('reaches',{})),
            'river case identity')
    pacing_input = params.get('v5/grain/pacing')
    if key:
        limit = key.get('pace_bp')
        require(pacing_input == (None if limit is None else
                dict(Numbers={'max_defer_bp':limit},Text={},Refs=[])), 'ration policy identity')
    forecast = params.get('v5/grain/horizon')
    require((forecast == dict(Numbers={'enabled':0}, Text={}, Refs=[]) if h['fixedReserve']
             else forecast is None), 'reserve options')
    for name in ('v5/wear','building_assets','cabinet_opportunity','outcome_feedback','repair_procurement',
                 'resident_mobility_choices'):
        require(params[name]['Numbers']['enabled'] == 1 if h['whole'] else name not in params, 'whole '+name)
    require(params['earned_livelihood']['Numbers'].get('production_attribution_enabled',0) == int(h['whole']),
            'whole attribution')
    require(len(h['regions']) == 19 and set(h['regions']) <= r['accounts'].keys(), 'regional scope')
    require(h['basins']['huai_lower']['OpeningWater'] == (162 if case == 'buffer' else 81),
            'opening buffer')
    periods = {'normal': 0, 'recovery': 1}.get(case, 2)
    require(len(h['templates']) == periods*2, 'pressure count')
    for year in range(1627, 1627 + periods):
        for kind, target, channel, bp in [('dry', 'huai_lower', 'recharge_loss_bp', 8500),
                                          ('ice', 'jianghuai', 'freeze_water_bp', 1800)]:
            t = h['templates'][f'panel/{year}/{kind}']
            n, s = t['Numbers'], t['Text']
            require((n['start_year'], n['end_year'], n['start_month'], n['end_month'], n['value_bp'],
                     s['target'], s['physics_target'], s['channel']) ==
                    (year, year, 2, 12, bp, 'jianghuai', target, channel), 'pressure specification')


def opening_grain(r, key):
    h = r['header']
    carry = r['options']['Parameters'].get('v5/opening/carry')
    bp = carry['Numbers']['yield_bp'] if carry is not None else None
    if key:
        require(key['yield_bp'] == bp, 'carry identity')
    if carry is not None:
        require(type(bp) is int and 0 <= bp <= 10000 and not carry['Refs']
                and carry['Numbers'] == {'yield_bp':bp}
                and carry['Text'] == {'basis':'synthetic_prior_cycle'}
                and h['grainBasis'] == 'synthetic_prior_cycle', 'carry options')
    else:
        require(not h['grainBasis'], 'unexpected carry')
    require(h['startingGrain'].keys() == h['regions'].keys(), 'carry scope')
    totals, regions = Counter(), {}
    for site, spec in h['regions'].items():
        stock = start = h['startingGrain'][site]
        terms = dict(start=start)
        observed = {k[12:]:v for k,v in spec['Numbers'].items() if k.startswith('prior_grain/')}
        if carry is not None:
            used = harvest = 0
            balances = {}
            for month, share in enumerate(spec['YieldByMonthBp'], 1):
                eaten = min(stock, spec['NeedPerMonth'])
                crop = (spec['YieldPerMonth'] * share * bp // 100_000_000
                        if month in spec['HarvestMonths'] else 0)
                used += eaten
                harvest += crop
                stock += crop - eaten
                balances['balance/'+str(month)] = stock
            terms.update(used=used, harvest=harvest, unmet=12*spec['NeedPerMonth']-used)
            require(len(balances) == 12 and observed == dict(terms, **balances, periods=12,
                    yield_bp=bp, end=stock), 'carry cycle '+site)
        else:
            require(not observed, 'unexpected carry '+site)
        require(stock == spec['Grain'] == r['accounts'][site]['Grain'], 'carry stock '+site)
        terms.update(end=stock, delta=stock-start)
        regions[site] = terms
        totals.update(terms)
    return dict(totals, yield_bp=bp, basis=h['grainBasis'] or 'original', regions=regions)


def clothing(row, prior, sites, counts, enabled):
    """Reconstruct service independently from yesterday's lots, then receive today's cloth."""
    def stock(r):
        return {k:v for k,v in r['frame'].items() if k.startswith('wear/lot/')}
    frame, day = row['frame'],row['day']
    if not enabled:
        require(not any(k.startswith('wear/') for k in frame),'wear without option')
        return
    shipped = Counter()
    if row['batch']:
        for x in row['batch']['Facts']['nonfarm']:
            if x['Topic']=='cloth_provided':
                shipped[x['Subject']]+=x['Numbers']['amount']
    old = stock(prior) if prior else {}
    fresh = stock(row)
    keep = {k for k,v in old.items() if v['Numbers']['remaining']}
    require(keep<=fresh.keys(),'wear missing lot')
    gains = fresh.keys()-keep
    require(all(fresh[k]['Numbers']['issue_day']==day and
                fresh[k]['Text']['region'] in sites for k in gains),'wear unknown receipt')
    def cost(period):
        j=season_window(period)['season']
        return 2 if j<=2 or j>=11 else 1
    period=day//30+1
    horizon=(30-day%30)*cost(period)+30*cost(period+1)
    for site in sites:
        book=frame['wear/'+site]['Numbers']
        require((book['day'],book['life_per_place'],book['places_per_unit'])==(day,180,160),
                'wear units '+site)
        if not day:
            require(not fresh and book['remaining']==0 and book['next_need']==(sites[site]['People']+159)//160,
                    'wear opening inventory')
            continue
        prev=prior['frame']['wear/'+site]['Numbers']
        people=left=prior['accounts'][site]['People']
        residents=row['accounts'][site]['People']
        debit=issued=retired=places=durable=value=0
        rate=cost((day+29)//30)
        for k in sorted((k for k,x in fresh.items() if x['Text']['region']==site),
                        key=lambda k:(fresh[k]['Numbers']['issue_day'],k)):
            f=fresh[k]
            n,t=f['Numbers'],f['Text']
            require(k==f"wear/lot/{site}/{n['issue_day']}/{t['grade']}" and
                    t['grade'] in ('unknown','coarse','fine','named') and n['units']>0,'wear lot identity')
            bins=Counter()
            used=0
            if k in gains:
                require(row['batch'] and t['batch']==row['batch']['Id'] and
                        not n.get('used',0),'wear premature issue')
                issued+=n['units']
                bins['life/180']=n['units']*160
            else:
                a=old[k]['Numbers']
                require(t==old[k]['Text'] and f['Refs']==old[k]['Refs'] and
                        n['units']==a['units'] and n['issue_day']==a['issue_day'],'wear source changed')
                for name,v in sorted(a.items()):
                    if not name.startswith('life/'): continue
                    life=int(name[5:])
                    take=min(left,v)
                    left-=take
                    if take<v: bins[name]+=v-take
                    if life>rate and take: bins[f'life/{life-rate:03d}']+=take
                    elif take: retired+=take
                    used+=take*min(rate,life)
                require(n['used']==used and n['remaining']==a['remaining']-used,'wear repeated charge')
            require(dict(bins)=={name:v for name,v in n.items() if name.startswith('life/')} and
                    sum(int(name[5:])*v for name,v in bins.items())==n['remaining'],'wear remaining life')
            debit+=used
            value+=n['remaining']
            places+=sum(bins.values())
            durable+=sum(v for name,v in bins.items() if int(name[5:])>=horizon)
        if row['batch']:
            require(issued+shipped[site]==row['batch']['Industry'][site]['ClothUsed'],'wear source debit')
        expected=dict(issued=issued,retired=retired,used=debit,remaining=value,places=places,durable=durable,
                      gap=people*rate-debit,requested=prev['next_need'],opening=prev['remaining'],
                      people=people,residents=residents,users=people-left,rate=rate,horizon_cost=horizon,
                      next_need=(max(0,residents-durable)+159)//160)
        for key in ('issued','retired','used','gap'):
            expected['total_'+key]=prev.get('total_'+key,0)+expected[key]
        require(all(book.get(k)==v for k,v in expected.items()) and
                value==prev['remaining']-debit+issued*160*180,'wear totals '+site)
        counts.update(wear_site_days=1,wear_issued=issued,wear_service=debit,wear_retired=retired)


def river_batches(r, prior, header, trips):
    """No cross-month reset of water that has not reached the next basin."""
    day = r['day']
    basins = header['basins']
    old = prior['water'] if prior else {}
    incoming, outgoing = Counter(), Counter()
    for name, v in old.items():
        if not name.startswith('daily_trip/river/'):
            continue
        if v['due_day']==day:
            incoming[basins[name.split('/')[2]]['Downstream']]+=v['amount']
        else:
            require(trips.get(name)==v, 'missing or changed river batch '+name)
    for name,v in trips.items():
        parts=name.split('/')
        if len(parts)==3 and parts[1]=='field' and parts[2] in header['regions']:
            require(v['departed_day']==day>0 and v['due_day']==day+1 and v['amount']>0, 'water trip '+name)
            continue
        require(len(parts) in (3,4) and parts[1]=='river' and parts[2] in basins, 'river path '+name)
        source=parts[2]
        edge=basins[source]
        travel=edge['Numbers'].get('downstream_travel_days',1)
        sent,due,amount=(v[k] for k in ('departed_day','due_day','amount'))
        require(edge['Downstream'] in basins and 0<sent<=day<due==sent+travel and
                0<amount<=edge['Numbers']['downstream_capacity'] and
                parts[3:]==([str(sent)] if travel>1 else []) and
                (sent==day or old.get(name)==v), 'river trip '+name)
        if sent==day:
            outgoing[source]+=amount
    if not prior:
        require(not r['basinLedger'] and not trips,'river opening flow')
        return
    # D30 23:59:59 follows the field posting. The monthly processing
    # allocation comes one second later. Match it to the recipient plot,
    # the source basin, final custody and the cumulative world debit.
    processing=Counter()
    if day%30==0:
        receipts=r['batch']['Facts']['environment']
        fields, sources = set(), set()
        for line in receipts:
            name,n=line['Subject'],line['Numbers']
            if line['Topic']=='region_environment_settled':
                require(name not in fields and name in header['regions'] and n['bast_processing_water']>=0,
                        'processing grant '+name)
                processing[header['regions'][name]['Basin']]+=n['bast_processing_water']
                fields.add(name)
        for line in receipts:
            if line['Topic']!='basin_water_settled': continue
            name,n=line['Subject'],line['Numbers']
            require(name not in sources and name in basins and n['processing_use']==processing[name]
                    and n['closing_water']==r['water']['basin/'+name]['water'],'processing basin '+name)
            sources.add(name)
        require(fields==header['regions'].keys() and sources==basins.keys(),'processing scope')
    require(old['water_totals']['processing_use']+sum(processing.values())==
            r['water']['water_totals']['processing_use'],'processing cumulative')
    start=day%30==1
    require(r['basinLedger'].keys()==basins.keys(),'river ledger scope')
    for name,ledger in r['basinLedger'].items():
        previous={} if start else prior['basinLedger'][name]
        require(ledger['incoming']==incoming[name]+previous.get('incoming',0) and
                ledger['outflow']==outgoing[name]+previous.get('outflow',0) and
                ledger['outflow']<=basins[name]['Numbers'].get('downstream_capacity',0),
                'river arrival or gate '+name)
        require(ledger['closing']==r['water']['basin/'+name]['water']+processing[name],
                'processing debit '+name)
        require(ledger['opening']==(prior['water']['basin/'+name]['water'] if start else previous['opening']) and
                min(ledger.values())>=0 and ledger['opening']+ledger['incoming']+ledger['recharge']==
                sum(ledger[x] for x in ('closing','evaporation','pressure','irrigation','outflow','spill')),
                'river basin custody '+name)


def irrigation_turns(row, prior, header):
    """Replay the release queue from the previous close and this basin's receipts."""
    if not prior:
        return
    turns = dict(entries(row, 'irrigation/'))
    if not header.get('irrigationTurns') and not turns:
        return
    day = row['day']
    require(turns.keys()==header['regions'].keys(), 'irrigation turn scope')
    queues = {}
    for site, spec in header['regions'].items():
        record = turns[site]
        basin = spec['Basin']
        n = Counter(record['Numbers'])
        land = spec['Numbers']['land_units']
        right = n['permitted_area']
        limit = max(n['expires'],n['interim_through'])
        require(record['Text']['source']==basin and n['day']==day
                and 0<=right<=n['occupied']<=land and 0<=n['holding_allowed']+n['unaffected']<=land
                and right<=n['holding_allowed']+n['unaffected']
                and (limit>=(day+29)//30 or n['holding_allowed']==0)
                and (right or n['demand']==0), 'irrigation right '+site)
        previous = prior['frame'].get('irrigation/'+site,{})
        old = Counter(previous.get('Numbers',{}))
        local = Counter(row['frame']['local/'+site]['Numbers'])
        same = (right>0 and old['permitted_area']>0 and n['operating_version']==old['operating_version']
                and n['holding_allowed']==old['holding_allowed'] and previous['Text']['source']==basin)
        short = prior['frame']['local/'+site]['Numbers'].get('water_shortfall',0)
        require(n['waiting']==(old['waiting_next'] if same else 0)
                and n['prior_shortfall']==(short if same else 0)
                and n['prior_unmet']==(old['unmet'] if same else 0)
                and n['waiting_next']==(n['waiting']+1 if n['requested'] and not n['released'] else 0)
                and n['unmet']==n['requested']-n['released']
                and 0<=n['grant']==n['released']==local['water_released']<=n['requested']<=n['demand']
                and n['loss']==local['water_loss'] and n['sent']==local['water_sent'],
                'irrigation ledger '+site)
        queues.setdefault(basin, {})[site] = n

    for basin, regions in queues.items():
        ledger = row['basinLedger'][basin]
        old = {} if day%30==1 else prior['basinLedger'][basin]
        incoming = sum(ledger[k]-old.get(k,0) for k in ('incoming','recharge'))
        losses = sum(ledger[k]-old.get(k,0) for k in ('evaporation','pressure'))
        source = prior['water']['basin/'+basin]['water'] + incoming - losses
        limit = header['basins'][basin]['ReleaseCapacity']
        gate = min(limit-old.get('released',0),source)
        sent, released, rank = 0, 0, 0
        for site in sorted(regions,key=lambda k:(-regions[k]['waiting'],-regions[k]['prior_shortfall'],
                                                  -regions[k]['prior_unmet'],k)):
            n = regions[site]
            if n['requested']:
                rank += 1
            require(n['rank']==(rank if n['requested'] else 0) and n['gate']>=0
                    and ('released' not in ledger or gate==n['gate'])
                    and n['grant']==min(n['requested'],n['gate']-released), 'irrigation turn '+site)
            sent += n['sent']
            released += n['released']
        require(ledger['irrigation']==old.get('irrigation',0)+sent and
                ('released' not in ledger or ledger['released']==old.get('released',0)+released<=limit),
                'irrigation release '+basin)


def water(r, prior, header):
    w = r['water']
    t = w['water_totals']
    trips = {k: v for k, v in w.items() if k.startswith('daily_trip/')}
    river_batches(r, prior, header, trips)
    irrigation_turns(r, prior, header)
    total = sum(v['amount'] for v in trips.values())
    for name, spec in header['basins'].items():
        amount = w['basin/'+name]['water']
        require(0 <= amount <= spec['StorageCapacity'], 'water basin ' + name)
        total += amount
    for region, spec in header['regions'].items():
        soil = w['region/'+region]
        liquid, ice = soil['soil_water'], soil['frozen_water']
        require(min(liquid, ice) >= 0 and liquid+ice <= spec['SoilCapacity'], 'water soil ' + region)
        total += liquid + ice
        if prior:
            n = r['frame']['local/'+region]['Numbers']
            trip = 'daily_trip/field/'+region
            amount = trips.get(trip, {}).get('amount', 0)
            require(n['water_arrived'] == prior['water'].get(trip, {}).get('amount', 0)
                    and n['water_released'] == amount + n['water_loss']
                    and amount == n['water_sent'] == n['water_due']
                    and n['water_due_day'] == (r['day']+1 if amount else 0)
                    and n['water_need'] == n['water_used'] + n['water_shortfall'],
                    'water delivery ' + region)
    if prior:
        require(t['initial_water'] == prior['water']['water_totals']['initial_water'], 'water reset')
    losses = sum(t[x] for x in ('evaporation','pressure_loss','crop_use','processing_use','spill'))
    require(total + losses == t['initial_water'] + t['recharge'], 'water custody')
    return total


def entries(row, prefix):
    for k, v in row['frame'].items():
        if k.startswith(prefix):
            yield k[len(prefix):], v


def freight_clock(day, start, travel, n, state, status, arrived, key):
    # Panel routes have no closures. Replay each distinct contact from its
    # moving-time offset. A hold spanning several days is a single interval.
    close, sent, total = day*86400, start*86400, travel*86400
    stops = []
    for name, release in n.items():
        if name.startswith('hold/'):
            _, departure, offset = name.split('/')
            require(int(departure)==sent and 0<int(offset)<=total, 'freight contact '+key)
            stops.append((int(offset),release))
    delay, waiting = 0, False
    for offset, release in sorted(stops):
        reach = sent+offset+delay
        require(not waiting and reach <= close and (release == -1 or reach <= release <= close),
                'freight wait '+key)
        waiting = release == -1
        delay += (close if waiting else release)-reach
    due = sent+total+delay
    settled = not waiting and close>=due
    elapsed = min(total,close-sent-delay)
    require(n['remaining_days']==(total-elapsed+86399)//86400 and arrived==settled and
            n.get('arrived_day',0)==(day if settled else 0) and n.get('arrived_at',0)==(due if settled else 0)
            and n.get('elapsed_seconds',0)==elapsed and n.get('elapsed_days',0)==elapsed//86400
            and n.get('stopped_seconds',0)==delay and n.get('days_stopped',0)==(delay+86399)//86400
            and status==('settled' if settled else 'in_transit')
            and state==('stopped' if waiting else status), 'freight arrival time '+key)


def transit(r, prior, seen, routes, posted, received):
    """Match actual dispatch and arrival days first, then their monthly archive."""
    b, pending, arrivals = r['batch'], r['pending'], r['arrivals']
    old = prior['pending']
    day = r['day']
    month = (day+29)//30
    new = pending.keys()-old.keys()
    require(old.keys()-pending.keys() == arrivals.keys(), 'freight arrival mismatch')
    require(not new & seen and len(seen)+len(new) == r['pool_count'], 'missing or duplicate ticket')
    seen.update(new)
    posted.update(new)
    received.update(arrivals)
    freight = dict(entries(r, 'freight/'))
    require(freight.keys() == pending.keys() | received.keys(), 'freight register')
    for k, p in itertools.chain(pending.items(), arrivals.items()):
        receipt = freight[k]
        n, text = receipt['Numbers'], receipt['Text']
        travel = max(1, sum(routes[edge]['TravelDays'] for edge in p['Route']))
        start = n['sent_day']
        require(p['Id'] == k == receipt['Refs'][0] and min(p[x] for x in CARGO) >= 0 and
                (text['origin'], text['destination'], n['load']) ==
                (p['Origin'], p['Destination'], p['Load']), 'freight terms ' + k)
        if k in new:
            require(start == day and p['StartMonth'] == month and
                    p['BatchId'] == (b['Id'] if b else f'freight/{month}'), 'posting ' + k)
            require(p['DueMonth'] == (day+travel+29)//30, 'route due month ' + k)
        else:
            terms = old[k].copy()
            if b and terms['BatchId'] == f'freight/{month}':
                terms['BatchId'] = b['Id']
            if p['Kind'] == 'migration':
                common, private = n['passage_used'], n['passage_private_used']
                require(common >= 0 and private >= 0 and sum(v for key,v in n.items()
                    if key.startswith('passage_owner/')) == private, 'unbacked travel meal')
                before = prior['frame']['freight/'+k]['Numbers']
                accrued = 0 if day%30 == 1 else before.get('passage_period_used',0)
                require(n['passage_day'] == day and n['passage_meal_at'] == (day-1)*86400+43200 and
                        n['passage_period_used'] == accrued + common + private and
                        n['passage_issued'] == before.get('passage_issued',0) + common + private,
                        'traveller meal date or accumulation')
                terms['Grain'] -= common
                terms['Load'] -= common + private
            if k in arrivals:
                terms.update(Status='settled', SettledMonth=month)
            require(p == terms and start == prior['frame']['freight/'+k]['Numbers']['sent_day'],
                    'transit rewritten ' + k)
        freight_clock(day, start, travel, n, text['state'], p['Status'], k in arrivals, k)
    if b:
        window = season_window(month)
        require((b['Month'], b['Year'], b['MonthOfYear']) ==
                (month, window['year'], window['season']), 'season calendar')
        if window['part'] > 1:
            require(all(region['Produced'] == 0 for region in b['Regions'].values()),
                    'harvest in extended winter')
        require(posted == set(b['PostedFlows']) and len(posted) == len(b['PostedFlows']),
                'posted archive')
        require(received.keys() == r['settled'].keys() == set(b['SettledFlows'])
                and len(received) == len(b['SettledFlows']), 'settled archive')
        for k, p in received.items():
            archive = dict(p, BatchId=b['Id']) if p['BatchId'] == f'freight/{month}' else p
            require(r['settled'][k] == archive, 'settled archive terms ' + k)
        migration = {k:v['Numbers'] for k,v in freight.items() if v['Text']['kind']=='migration'}
        archive = b['Facts'].get('passage_food',[])
        for tag, keys in [('traveller_pack', posted.intersection(migration)), ('passage_rations', migration.keys())]:
            receipts = [f for f in archive if f['Topic']==tag]
            require({f['Basis'] for f in receipts} == keys and len(receipts)==len(keys), 'passage archive')
            for f in receipts:
                n, a = migration[f['Basis']], f['Numbers']
                if tag=='traveller_pack':
                    require(a['packed']==n['passage_packed'] and a['private']==n['passage_private_packed']
                            and 0<=a['packed']<=min(a['free'],a['road_room'],a['required']), 'passage packing limits')
                else:
                    for metric in ('passage_period_used','passage_issued','passage_stock','passage_carry',
                                   'passage_private_stock','arrived_day','sent_day','nutrition_debt_total'):
                        require(a.get(metric,0)==n.get(metric,0), 'passage archive '+metric)
        posted.clear()
        received.clear()
    return new


def post(r, prior, routes):
    day = r['day']
    bags = dict(entries(r, 'post/bag/'))
    require(not r['known_pending'], 'unreceived post in Known')
    expected = set()
    for k, bag in entries(prior, 'post/bag/'):
        n = bag['Numbers']
        days = sum(routes[bag['Text'][f'post_edge/{i}']]['TravelDays'] for i in range(n['legs']))
        arrived = n['sent'] + max(1, days)
        if day == max(arrived, n['earliest']):
            for ref in bag['Refs']:
                require(ref not in expected and r['arrivedMail'].get(ref) == dict(
                    Status='received', ReceivedMonth=(day+29)//30, sent=n['sent'],
                    arrived=arrived, received=day, readable=day+1), 'post timing ' + ref)
                expected.add(ref)
        else:
            current = bags.pop(k)
            require(current['Refs'] == bag['Refs'] and
                    current['Numbers']['remaining'] == max(0, arrived-day), 'post custody ' + k)
    require(all(b['Numbers']['sent'] == day and (day % 30 == 0 or k.startswith('compact/'))
                for k,b in bags.items()), 'post origin')
    require(expected == r['arrivedMail'].keys(), 'unexpected post delivery')


def travel_meal(previous, current, spec, active, returned):
    """Settle noon from yesterday's pack, then check any evening handback."""
    old, n = Counter(previous), Counter(current)
    scale = 30 * spec['People']
    rate = spec['NeedPerMonth']
    ordinary = old['hands'] * rate
    need = ordinary + (old['hands'] * ((rate+1)//2) if active else 0)
    available = old['stock']*scale-old['fraction']
    taken = min(need, available)
    used, fraction = divmod(taken+old['fraction'], scale)
    left = old['stock']-used
    require(available >= 0 and (n['scale'], n['need_parts_today'], n['served_parts_today'], n['used_today']) ==
            (scale, need, taken, used) and
            all(n[k] == old[k]+amount for k, amount in (
                ('used', used), ('eaten_parts', taken), ('extra_parts', max(0,taken-ordinary)),
                ('missed_parts', need-taken))), 'escort meal')
    require((n['stock'], n['fraction'], n['returned_grain'], n['returned_fraction']) ==
            ((0, 0, left, fraction) if returned else (left, fraction, 0, 0)), 'escort remainder')
    return left if returned else 0


def return_post(day, frame, before, crew, debits, pay):
    """The host pays at embarkation. The courier earns the fee upon physical return."""
    t, n = crew['Text'], Counter(crew['Numbers'])
    old, prev = before['Text'], Counter(before['Numbers'])
    key = t.get('post_order')
    if not key:
        require(not old.get('post_order') and not n['post_held'] and not n['post_paid'], 'lost return post')
        return
    require(key == 'granary/order/'+t['service'] and key in frame, 'return post order')
    order = frame[key]
    p, q = order['Text'], Counter(order['Numbers'])
    courier = t['post_courier']
    fee = frame[courier]['Numbers']['wage_floor']
    home = t['phase']=='home'
    require(courier in {t['member/'+str(i)] for i in range(n['hands'])} and
            p['buyer']==t['region'] and p['seller']==t['origin'] and
            p['return_authority']==t['post_authority'] and p['return_choice']=='entrust' and
            p['return_courier']==courier and p['return_intent']==t['post_intent'] and
            0 < fee <= q['return_fee_limit'] == 1 and
            (n['post_held'],n['post_paid']) == ((0,fee) if home else (fee,0)) and
            q['return_fee_paid']==n['post_paid'] and q['return_received_at']==n['home_at'] and
            (p['stage'],t['phase']) == (('at_market','home') if home else ('return_post','returning')),
            'return post custody')
    if q['order_sent_day']==day:
        require(not home and old['phase']=='on_site' and not prev['post_held'], 'duplicate return post')
        debits[86400,p['buyer'],'Silver'] += fee
    else:
        require(0 < q['order_sent_day'] < day and prev['post_held']==fee and
                all(old.get(k)==t[k] for k in ('post_order','post_courier','post_intent','post_authority')),
                'unfunded return post')
    if home:
        require((day-1)*86400 < n['home_at'] <= day*86400, 'early return pay')
        pay[courier] += fee


def service_accounts(row, prior, regions, counts):
    """Follow each evening reserve into released funds, crew custody and resident wallets."""
    day = row['day']
    old = prior['frame'] if prior else {}
    frame = row['frame']
    offers = dict(entries(row, 'work_offer/'))
    shifts = dict(entries(row, 'work_shift/'))
    crews = dict(entries(row, 'outstation/'))
    jobs = dict(entries(prior, 'work_offer/')) if prior else {}
    travelling = {k:v for k,v in entries(prior, 'outstation/') if v['Text']['phase'] != 'home'} if prior else {}
    require(shifts.keys() == jobs.keys(), 'missing or unbacked work shift')
    pay, away, debits, credits = Counter(), Counter(), Counter(), Counter()
    launched = set()

    if travelling or any(job['Text']['undertaking']=='send_relief' for job in offers.values()):
        if __package__:
            from .v5_relays import station_seconds
        else:
            from v5_relays import station_seconds

    for home, offer in offers.items():
        n, t = offer['Numbers'], offer['Text']
        hands = n['hands']
        require(t['employer'] == home and n['agreed_day'] == day and
                0 < hands <= frame['carrier/'+home]['Numbers']['hands'], 'work offer '+home)
        rates = [n['rate/'+str(i)] for i in range(1,hands+1)]
        seats = [n.get('slot/'+str(i),i) for i in range(1,hands+1)]
        absent = {r['Text']['member/'+str(i)] for r in crews.values() if r['Text']['phase']!='home'
                  for i in range(r['Numbers']['hands'])}
        require(len(set(seats)) == hands and min(seats)>0 and all(
            f'member/{home}/household/{i}' not in absent for i in seats), 'unavailable resident '+home)
        travel = t['undertaking'] == 'send_relief'
        days = 0
        if travel:
            outward, back = station_seconds(offer)
            days = (outward+n.get('muster_second',0)+86399)//86400 + (back+86399)//86400
            if n.get('expected_units'):
                signed = {t['manifest/'+str(i)] for i in range(n['expected_units'])}
                due = [frame[k] for k in signed]
                require(len(signed)==n['expected_units'] and all(k.startswith('due/') for k in signed) and
                        n['departure_at']==(day+1)*86400+n['muster_second'] and
                        all(r['Text']['from']==home and r['Text']['route']==t['service'] and
                            r['Numbers']['due_day']==day+2 and r['Numbers'].get('start_second',28800)==n['muster_second']
                            for r in due) and sum(r['Numbers']['silver'] for r in due)==n['expected_silver'],
                        'uncosted follow-up '+home)
        if 'pay_basis' in t:
            periodic = t['pay_basis']=='tasks_and_travel_periods'
            exposure = (days+29)//30 if periodic else days
            tasks = 2 if periodic else 1
            require(n['billable_periods']==exposure and n['task_quotes']==tasks and
                    all(rate==n['unit/'+str(i)]*(exposure+tasks) for i,rate in enumerate(rates,1)),
                    'wage terms '+home)
        require(n['journey_days'] == days and min(rates)>0 and n['escrow']==sum(rates) and
                n['pack']==service_pack(regions[home], hands, days) and
                n['escrow']<=frame['landing_order/'+home]['Numbers']['free_silver'], 'work reserve '+home)
        # Signed at close, after the last intraday cut.
        debits[86400,home,'Silver'] += sum(rates)
        debits[86400,home,'Grain'] += n['pack']
        counts['service_reserved_silver'] += sum(rates)

    for home, job in jobs.items():
        offer = job['Numbers']
        shift = shifts[home]
        n, t = Counter(shift['Numbers']), shift['Text']
        travel = t['undertaking'] == 'send_relief'
        hands = n['hands']
        local = Counter(frame['local/'+home]['Numbers'])
        seconds = SHIFT-local['weather_farm_lost'] if hands else 0
        require(0 <= hands <= n['offered'] == offer['hands'] and
                all(t[key]==job['Text'][key] for key in ('employer','undertaking','service')) and
                (n['day'], n['escrow'], n['pack'], n['seconds_per_worker'], n['work_seconds']) ==
                (day, offer['escrow'], offer['pack'], seconds, seconds*hands), 'work shift '+home)
        committed = 0
        for i in range(hands):
            seat = t['member/'+str(i)]
            index = frame[seat]['Numbers']['index']
            wages = {offer.get('slot/'+str(j),j): offer['rate/'+str(j)] for j in range(1,offer['hands']+1)}
            wage = wages[index]
            require(seat==f'member/{home}/household/{index}' and wage == n['wage/'+str(i)], 'shift wage '+home)
            committed += wage
            if seconds and not travel:
                pay[seat] += wage
        wage = committed if seconds else 0
        pack = service_pack(regions[home], hands, offer['journey_days']) if wage and travel else 0
        refund = offer['escrow']-wage, offer['pack']-pack
        require(min(refund)>=0 and (n['released_cash'],n['released_grain']) == refund and
                n['committed']==committed and n['paid']==(0 if travel else wage), 'work release '+home)
        credits[home,'Silver'] += refund[0]
        credits[home,'Grain'] += refund[1]
        if travel and wage:
            edge = t['service']
            launch = crews[edge]
            c = Counter(launch['Numbers'])
            require(edge not in travelling and launch['Text']['phase']=='outbound' and
                    launch['Text']['origin']==home and (c['hands'],c['held'],c['packed'],c['stock']) ==
                    (hands,wage,pack,pack) and not any(c[k] for k in
                    ('fraction','used','used_today','eaten_parts','extra_parts','missed_parts',
                     'need_parts_today','served_parts_today','returned_fraction','returned_grain','paid')) and
                    all(launch['Text']['member/'+str(i)]==t['member/'+str(i)] and
                        c['wage/'+str(i)]==n['wage/'+str(i)] for i in range(hands)), 'crew funding '+home)
            launched.add(edge)
            away[home] += hands

    require(crews.keys() == launched | travelling.keys(), 'crew coverage')
    for edge, before in travelling.items():
        crew = crews[edge]
        prev, n = before['Numbers'], crew['Numbers']
        origin = before['Text']['origin']
        home = crew['Text']['phase']=='home'
        hands = prev['hands']
        require(crew['Text']['origin']==origin and n['hands']==hands and n['day']==day and
                (n['held'],n['paid']) == ((0,prev['held']) if home else (prev['held'],0)), 'crew payroll '+edge)
        # Panel routes have no closures. A party already at the station
        # draws the supplement even if weather later stops the shift.
        phase = before['Text']['phase']
        active = phase=='on_site'
        if not active:
            back = phase=='returning'
            start = prev['left_at'] if back else prev.get('departure_at', prev['started_at'])
            noon = (day-1)*86400+43200
            at_meal = min(station_seconds(before)[int(back)],noon-start)
            active = at_meal>prev.get('leg_elapsed',0)
        return_post(day,frame,before,crew,debits,pay)
        credits[origin,'Grain'] += travel_meal(prev,n,regions[origin],active,home)
        local = Counter(frame['local/'+origin]['Numbers'])
        require((local['ration_away'],local['ration_away_need'],local['ration_away_served']) ==
                (hands,n['need_parts_today'],n['served_parts_today']) and
                (local['nutrition_away_covered'],local['nutrition_away_fraction']) ==
                divmod(hands*n['served_parts_today'],max(1,n['need_parts_today'])), 'traveller exposure '+origin)
        require(sum(n.get('served/'+str(i),0) for i in range(hands))==n.get('helped',0),
                'unassigned escort handling '+edge)
        for i in range(hands):
            key, wage = 'member/'+str(i), 'wage/'+str(i)
            require(crew['Text'][key]==before['Text'][key] and n[wage]==prev[wage], 'crew contract '+edge)
            if home:
                pay[before['Text'][key]] += prev[wage]
        if not home:
            # Crew strata stay inside the origin's resident ledger. Subtract
            # their exact loads before rounding home work and care margins.
            nutrition(n,hands,hands)
            present = local.copy()
            for key,value in n.items():
                if key.startswith('nutrition/') or key in ('nutrition_adults','nutrition_people','nutrition_debt_total'):
                    present[key] -= value
                    if present[key]==0 and key.startswith('nutrition/'):
                        del present[key]
            require(nutrition(present,local['nutrition_people']-hands)==
                    (local['resident_light_home'],local['resident_full_home']), 'present roster '+origin)
            away[origin] += hands
        counts['service_worker_days_away'] += hands

    members = {'member/'+k for k,_ in entries(row,'member/')}
    require(all(k in members for k in old if k.startswith('member/')) and pay.keys() <= members,
            'missing resident wallet')
    for seat in members:
        prev = Counter(old.get(seat,{}).get('Numbers',{}))
        n = Counter(frame[seat]['Numbers'])
        require(all(n[k]==prev[k]+pay[seat]>=0 for k in ('savings','earned')), 'resident payroll '+seat)
    counts['service_paid_silver'] += sum(pay.values())
    for site, local in entries(row,'local/'):
        n = Counter(local['Numbers'])
        require(n['crew_away']==away[site] and n['initiative_workers']==
                shifts.get(site,{}).get('Numbers',{}).get('hands',0), 'service roster '+site)
    return debits, credits


def service_pack(spec, hands, days):
    if not days:
        return 0
    rate = spec['NeedPerMonth']
    parts = (days+1)*hands*(rate+(rate+1)//2)
    return -(-parts//(30*spec['People']))


def light_here(local):
    return local.get('house_present_light', max(0,local.get('house_light_fit',0)-local.get('journey_workers',0)))


def introduced_choice(edge, home, vote, order, old, routes):
    """Read the offer that was on the buyer's desk before this morning."""
    n, t = vote['Numbers'], vote['Text']
    x, s = order['Numbers'], order['Text']
    via, seller = s['via'], s['seller']
    legs = dict(back=home+'>'+via,broker_leg=via+'>'+seller,seller_leg=seller+'>'+via,local_leg=via+'>'+home)
    require(edge=='market_introduction/'+quote(via,safe='')+'/'+str(x['inquiry_day']) and
            s['buyer']==home and all(s.get(k)==v for k,v in legs.items()) and
            old and old['Text']['stage']=='visible' and
            all(old['Text'].get(k)==s.get(k) for k in (*legs,'out','purpose','via','buyer','seller','quote')) and
            all(old['Numbers'].get(k)==x[k] for k in ('heard_day','unit_price','offered','inquiry_day')) and
            x['inquiry_day']<x['heard_day']==n['heard'] and s['quote']==t['basis'] and
            n['requested']<=x['offered'] and n['charge']==n['requested']*x['unit_price'] and
            not n['blind'] and n['days']==1+sum(routes[k]['TravelDays'] for k in legs.values()) and
            n['first_meal_day']==n['day']+n['days']+1, 'introduced grain offer '+edge)


def sealed_letter(row, previous, edge, order, old, routes, counts):
    """A personal letter can come back unopened only on its original charter."""
    day, frame = row['day'], row['frame']
    n, t = Counter(order['Numbers']), order['Text']
    pn, pt = old['Numbers'], old['Text']
    missed, at = n['unpresented_day'], n['unpresented_at']
    back, ticket = t['back'], 'granary/order/'+edge
    key = 'homeward/'+quote(ticket,safe='')+'/'+str(at)
    amount = n['requested']*n.get('max_unit_price',n['unit_price'])
    # Like freight_clock, these panel arms have no road closures. The two
    # directions can have different transit and handover times.
    require(t.get('subscriber') and t.get('purchase_intent') and not t.get('return_courier') and
            edge==t['seller']+'>'+t['buyer'] and t['edge']==back==t['buyer']+'>'+t['seller'] and
            0<n['ordered_day']<=n['order_sent_day']==n['leg_start_day']<missed<=day and
            n['leg_days']==routes[back]['TravelDays']==missed-n['order_sent_day'] and
            at==n['leg_arrived_at']==missed*86400 and t.get('sealed_homeward')==key and
            not any(n[k] for k in ('remaining','broker_day','mandate_review_day','declined_day',
                    'unsent_expired_day','dispatched_day','grain','held_grain','silver','delivered_day',
                    'return_fee_paid','leg_stopped_seconds')) and not t.get('goods') and not t.get('payment') and
            amount>0 and all(pn.get(k)==n.get(k) for k in ('order_sent_day','leg_start_day','leg_days',
                              'requested','unit_price','max_unit_price')), 'sealed order '+edge)
    charter = dict(Text=dict(charter=back,ticket=ticket),Refs=[edge],Numbers=dict(places=1,left_at=at))
    if missed==day:
        require(key not in previous['frame'] and pt['stage']=='order' and pn['remaining']==1 and
                not light_here(frame['local/'+t['seller']]['Numbers']), 'unpresented letter '+edge)
        counts['grain_unpresented'] += 1
    else:
        require(pt.get('sealed_homeward')==key and pn.get('unpresented_at')==at, 'sealed continuity '+edge)
    home = at+routes[edge]['TravelDays']*86400
    due = -(-home//86400)
    if day<=due:
        require(pn['held_silver']==pn['escrow']==amount, 'sealed principal '+edge)
        if day>missed:
            require(previous['frame'].get(key)==charter, 'lost original charter '+edge)
    # Distinct legs can share an order id. Only one ticket left at this time.
    require(not any('homeward/'+name!=key and item['Text']['ticket']==ticket and item['Numbers']['left_at']==at
                    for name,item in entries(row,'homeward/')), 'duplicate sealed charter '+edge)
    if day<due:
        require(t['stage']=='sealed_return' and n['held_silver']==n['escrow']==amount and
                not (n['refund'] or n['refunded_day'] or n['sealed_home_at']) and
                frame.get(key)==charter, 'sealed charter '+edge)
        counts['sealed_return_days'] += 1
    else:
        require(t['stage']=='refunded' and n['sealed_home_at']==home and n['refunded_day']==due and
                n['refund']==amount and n['held_silver']==n['escrow']==0 and key not in frame, 'sealed refund '+edge)
        if day==due:
            # The desk reports all places returning on this service together.
            returned = sum(item['Numbers']['places'] for name,item in entries(previous,'homeward/')
                           if item['Text']['charter']==back and 'homeward/'+name not in frame)
            require(frame.get('returned/'+back,{}).get('Numbers',{}).get('places',0)==returned>0,
                    'sealed return places '+edge)


def grain_factors(row, previous, counts, routes, personal=True):
    """Use only the last local receipt when reconstructing a purchase decision."""
    day, frame = row['day'], row['frame']
    prior = previous['frame']
    last = dict(entries(previous, 'grain_memory/'))
    orders = dict(entries(row, 'granary/order/'))
    former = dict(entries(previous, 'granary/order/'))
    votes = dict(entries(row, 'grain_choice/'))
    memory = dict(entries(row, 'grain_memory/'))
    resolved = set()
    for edge, item in votes.items():
        n, t = item['Numbers'], item['Text']
        actor = frame[t['seat']]
        home = actor['Text']['region']
        old = Counter(prior.get(t['seat'], {}).get('Numbers',{}))
        profile = actor['Numbers']
        risk = profile['risk_basis'] + max(0,old['failed']-old['helped'])
        care = profile['care_basis'] + min(1,prior['local/'+home]['Numbers'].get('house_care_gap',0))
        trace = last.get(edge)
        observed = trace and trace['Text']['actor']==t['actor']
        learned = trace['Numbers']['learned'] if observed else 0
        cause = trace['Text']['cause'] if observed else ''
        requested, days = n['requested'], n['days']
        fresh = (observed and day-learned <= max(days,trace['Numbers']['turnaround']) and
                 (n['heard']<=learned or trace['Text']['outcome']=='unsent'))
        missed = trace['Numbers']['asked'] - trace['Numbers']['received'] if fresh else 0
        exposure = n['blind']
        if missed:
            exposure += -(-missed*min(4,requested)//trace['Numbers']['asked'])
        score = (min(4,requested)+1 + int(n['cover']<days)+int(n['cover']<2*days)
                 - int(2*n['charge']>n['budget']) - exposure*risk)
        scores = dict(sign=score,wait=1+care)
        if missed and n['blind']:
            scores['ask'] = 1+min(4,missed)-int(n['cover']<days)-int(n['cover']<2*days)
        choice = min(scores, key=lambda k: (-scores[k], k))
        signed = choice=='sign'
        order = orders.get(edge, {})
        ox = Counter(order.get('Numbers',{}))
        local = Counter(frame['local/'+home]['Numbers'])
        require(personal and local['opened_people']>0 and
                min(light_here(local),local['house_care_pool'])>local['house_care_offered']+local['canal_today'],
                'grain signer '+edge)
        if edge.startswith('market_introduction/'):
            introduced_choice(edge,home,item,order,former.get(edge),routes)
        require(t['actor']==actor['Text']['id'] and t['seat']=='member/'+home+'/factor/1'
                and t['out']==edge and t['intent'] and n['day']==day and n['heard']<day
                and n['risk']==risk and n['care']==care and n['learned']==learned<day
                and t['prior']==cause and n['unfilled']==missed and n['exposure']==exposure
                and {k[6:]:v for k,v in n.items() if k.startswith('score:')}==scores
                and n['score']==scores[choice] and t['choice']==choice
                and (ox['ordered_day']==day)==signed and 0<n['charge']<=n['budget']
                and requested>0 and days>0 and n['blind'] in (0,1), 'grain decision '+edge)
        if signed:
            require(order['Text'].get('purchase_intent')==t['intent'] and order['Text'].get('subscriber')==t['actor']
                    and order['Text'].get('purchase_seat')==t['seat'] and order['Text']['buyer']==home
                    and order['Text']['quote']==t['basis'] and ox['escrow']==n['charge']
                    and ox['requested']==requested and ox['heard_day']==n['heard']
                    and ('max_unit_price' in ox)==bool(n['blind']), 'grain signature '+edge)
            counts['factor_signatures'] += 1
        elif choice=='ask':
            posted = t['inquiry_result']=='posted'
            require(t['inquiry_result'] in ('posted','withdrawn','no_service') and
                    posted==(ox['inquiry_day']==day and order['Text'].get('inquiry_intent')==t['intent']),
                    'grain inquiry '+edge)
            counts['factor_followups'] += 1
            counts['factor_posted'] += int(posted)
        else:
            counts['factor_waits'] += 1
        if missed:
            counts['factor_recent_shortfall'] += 1
    for edge, old in former.items():
        pt = old['Text']
        if pt.get('subscriber') and old['Numbers'].get('held_silver',0)>0:
            require(edge in orders and orders[edge]['Numbers'].get('ordered_day')==old['Numbers']['ordered_day'],
                    'missing grain letter '+edge)
    for edge, order in orders.items():
        n, t = Counter(order['Numbers']), order['Text']
        old = former.get(edge)
        relief = edge.startswith('food_relief/')
        introduced = edge.startswith('market_introduction/')
        require(t['out']==edge and relief==(t.get('purpose')=='food_relief') and
                introduced==(t.get('purpose')=='market_introduction'), 'grain order identity '+edge)
        if not n['ordered_day']:
            require(not n['escrow'] and not n['held_silver'] and not t.get('subscriber'),
                    'unsigned grain order '+edge)
        if not personal or relief:
            require(not t.get('subscriber') and not t.get('purchase_intent'), 'unexpected grain signer '+edge)
        if personal and not relief and n['ordered_day']:
            require(t.get('subscriber') and t.get('purchase_intent') and t.get('purchase_seat') and
                    0<n['ordered_day']<=day, 'unsigned grain order '+edge)
            if n['ordered_day']==day:
                require(edge in votes, 'missing grain decision '+edge)
            else:
                require(old and old['Numbers'].get('ordered_day')==n['ordered_day'] and
                        all(old['Text'].get(k)==t[k] for k in ('subscriber','purchase_intent','purchase_seat',
                                                             'quote','seller','buyer','back')),
                        'grain subscription '+edge)
        sealed = (n['unpresented_day'] or n['unpresented_at'] or n['sealed_home_at'] or
                  t.get('sealed_homeward') or t['stage']=='sealed_return')
        if old and old['Text'].get('subscriber') and not introduced and not relief:
            pt, pn = old['Text'], old['Numbers']
            if pt['stage']=='order' and pn['remaining']>1:
                require(t['stage']=='order' and pn['remaining']==n['remaining']+1, 'grain letter still away '+edge)
            if pt['stage']=='order' and pn['remaining']==1:
                present = light_here(frame['local/'+pt['seller']]['Numbers'])>0
                require((present and t['stage']=='at_market' and n['broker_day']==day and
                         not any(n[k] for k in ('remaining','mandate_review_day','declined_day','dispatched_day','grain'))) or
                        (not present and n['unpresented_day']==day), 'grain handoff '+edge)
            if pt.get('sealed_homeward') and pn['ordered_day']==n['ordered_day']:
                require(sealed, 'lost sealed letter '+edge)
        if sealed:
            require(personal and old and not introduced and not relief, 'sealed source '+edge)
            sealed_letter(row,previous,edge,order,old,routes,counts)
        if 'subscriber' not in t:
            continue
        landed = n['delivered_day']==day
        if not landed and n['refunded_day']!=day:
            continue
        resolved.add(edge)
        asked, received = n['requested'], n['grain'] if landed else 0
        outcome = ('fulfilled' if received==asked else 'partial') if landed else (
            'unsent' if n['unsent_expired_day']==day else 'unpresented' if sealed else 'declined')
        receipt = memory.get(edge)
        require(receipt and receipt['Text']==dict(actor=t['subscriber'],intent=t['purchase_intent'],
                    cause=t['goods'] if landed else t['quote'],outcome=outcome)
                and receipt['Numbers']==dict(learned=day,turnaround=day-n['ordered_day'],
                    asked=asked,received=received), 'grain receipt '+edge)
        counts['factor_receipts'] += 1
        counts['factor_'+outcome] += 1
    require(set(memory)==set(last)|resolved and all(memory[k]==last[k] for k in last if k not in resolved),
            'grain receipt without a local event')


def custody(r, day, counts):
    """Derive changes by place, separating debits from the closing deliveries."""
    holds, credits, debits = Counter(), Counter(), Counter()
    # A granary order owns only its unspent escrow. Its held_silver and
    # held_grain index the same freight pools already counted in stocks().
    for _, record in entries(r, 'granary/order/'):
        n, t = record['Numbers'], record['Text']
        escrow = n.get('escrow', 0)
        require(0 <= escrow <= n.get('held_silver', 0), 'grain escrow')
        holds['Silver'] += escrow
        if n.get('ordered_day') == day:
            if 'max_unit_price' in n:
                require('heard_day' not in n and n['ordinary_days'] > n['covered_days'] and
                        n['harvest_gap'] >= n['requested']+n['pending_at_bid'] and
                        0 < n['requested'] <= 4 and 1 <= n['max_unit_price'] <= 2 and
                        escrow == n['requested'] * n['max_unit_price'], 'unbacked purchase mandate')
                counts['grain_mandates'] += 1
            else:
                require(n['heard_day'] < day and escrow == n['requested'] * n['unit_price'],
                        'grain order before quote')
            debits[10*3600, t['buyer'], 'Silver'] += escrow
            counts['grain_orders'] += 1
            if t.get('purpose')=='market_introduction':
                counts['introduced_orders'] += 1
        if 'max_unit_price' in n:
            limit = n['requested'] * n['max_unit_price']
            require(limit == escrow+n.get('refund',0)+n.get('silver',0), 'mandate escrow custody')
            sent, broker = n.get('order_sent_day',0), n.get('broker_day',0)
            require(not sent or n['ordered_day'] <= sent <= day, 'mandate dispatch')
            require(not broker or 0 < sent < broker <= day, 'mandate delivery')
            if n.get('dispatched_day') == day:
                require(0 < broker < day == n['mandate_review_day'] and
                        n['unit_price'] == n['seller_floor'] <= n['max_unit_price'] and
                        n['silver'] == n['grain'] * n['unit_price'] and
                        0 < n['grain'] <= n['offered'] <= n['requested'], 'mandate execution')
            if n.get('unsent_expired_day') == day:
                require(not sent and n['last_send_day'] < day and
                        n['refund'] == limit and not escrow, 'unposted order refund')
        if n.get('refunded_day') == day:
            credits[t['buyer'], 'Silver'] += n['refund']
    for site, record in entries(r, 'canal/'):
        n, t = record['Numbers'], record['Text']
        holds['Silver'] += n.get('wage_held', 0)
        if n.get('released_day') == day:
            debits[7*3600, site, 'Silver'] += n['wage']
            counts['canal_releases'] += 1
        if n.get('paid_day') == day:
            require(n['released_day'] <= n['worked_day'] <= day and n['paid'] == n['wage'],
                    'canal payment ' + site)
            credits[t['origin'], 'Silver'] += n['paid']
            counts['canal_payments'] += 1
        if t.get('supply') == 'pledge':
            for k in ('sector/timber','sector/iron_tools'):
                holds[k] += n.get('held_kits', 0)
    for _, record in entries(r, 'due/'):
        n, t = record['Numbers'], record['Text']
        holds['Silver'] += n.get('held', 0)
        debits[n.get('start_second', 8*3600), t['from'], 'Silver'] += n.get('fund_today', 0)
        credits[t['to'], 'Silver'] += n.get('deliver_today', 0)
    for site, record in entries(r, 'trade/offer/'):
        n = record['Numbers']
        require(0 <= n['bond'] <= 1 and 0 <= n['cloth'] <= 1, 'cloth bond ' + site)
        holds['Silver'] += n['bond']
        holds['Cloth'] += n['cloth']
        if n['quoted_day'] == day:
            debits[9*3600, site, 'Cloth'] += 1
            debits[9*3600, site, 'Silver'] += 1
            counts['new_offers'] += 1
        if day in (n.get('withdrawn_day'), n.get('returned_day')):
            credits[site, 'Cloth'] += 1
        if day in (n.get('withdrawn_day'), n.get('receipt_day')):
            credits[site, 'Silver'] += 1
    for _, record in entries(r, 'trade/post/'):
        n, t = record['Numbers'], record['Text']
        buyer, seller = t['buyer'], t['seller']
        holds['Silver'] += n.get('escrow', 0)
        require(n.get('escrow', 0) in (0, n['total']), 'partial escrow')
        if n.get('ordered_day') == day:
            require(n['sent_day'] < n['heard_day'] < day and n['escrow'] == n['total'],
                    'order before quote ' + buyer)
            debits[9*3600, buyer, 'Silver'] += n['total']
            counts['cloth_orders'] += 1
        if n.get('refunded_day') == day:
            credits[buyer, 'Silver'] += n['refund']
        if n.get('rejected_day') == day:
            credits[buyer, 'Silver'] += n['compensation']
        if n.get('accepted_day') == day:
            require(n['ordered_day'] < n['departed_day'] and n['departed_day']+n['days'] <= day,
                    'cloth handover ' + buyer)
            credits[buyer, 'Cloth'] += 1
            counts['cloth_delivered'] += 1
        if n.get('paid_day') == day:
            require(n['accepted_day'] < day and n['total'] == n['paid'], 'cloth payment ' + seller)
            credits[seller, 'Silver'] += n['paid']
            counts['cloth_paid'] += 1
    require(all(v >= 0 for v in holds.values()), 'negative custody')
    return holds, debits, credits


def contract_debits(row, new):
    """Working cash is withheld at 14:00, then handed to ordinary freight once."""
    charged, debits, used = Counter(), Counter(), set()
    outstanding = Counter()
    for ticket, pool in row['pending'].items():
        if ticket.startswith('daily/') and pool['Kind'] in ('rent','repayment','court_collection'):
            kind = 'rent' if pool['Kind'] == 'rent' else 'credit'
            name = kind+'/'+pool['Basis']
            require('contract/'+name in row['frame'], 'unclaimed contract '+name)
            outstanding[name] += pool['Silver']
    day = row['day']
    for name, order in entries(row, 'contract_order/'):
        t = order['Text']
        key = t['contract']
        claim = row['frame'][key]
        c = claim['Text']
        amount = order['Numbers']['amount']
        ticket, = order['Refs']
        require(ticket in new and ticket not in used and amount > 0 and
                name == t['kind']+'/'+c['claim'] and day > claim['Numbers']['due_day'],
                'contract payment '+key)
        used.add(ticket)
        flow = row['pending'][ticket]
        require((flow['Kind'], flow['Origin'], flow['Destination'], flow['Basis'], flow['Silver'])
                == (t['kind'], c['from'], c['to'], c['claim'], amount), 'contract freight '+key)
        debits[14*3600, row['accounts'][c['from']]['Location'], 'Silver'] += amount
        charged[key] += amount
    for name, row_ in entries(row, 'contract/'):
        n, t = Counter(row_['Numbers']), row_['Text']
        amount = charged['contract/'+name]
        require(name == t['kind']+'/'+t['claim'] and min(n['paid'], n['in_payment'], n['still_due']) >= 0
                and n['assessed'] == n['paid']+n['in_payment']+n['still_due']
                and amount == n['fund_today'] <= n['in_payment'] == outstanding[name]
                and (not amount or (n['last_sent'] == day and t['last_ticket'] in used)),
                'contract balance '+name)
    require(used == {k for k in new if k.startswith('daily/') and
                     row['pending'][k]['Kind'] in ('rent','repayment','court_collection')},
            'missing contract order')
    return debits


AID = ('grant_received','relief_ordered','relief_refunded','relief_delivered','relief_issued')


def relief(row, prior, totals, dedicated):
    """Separate signed orders, cash in escrow, physical receipts and later issues."""
    movements = {site:Counter() for site in totals}
    charged, cargo = Counter(), set()
    for ticket, p in row['arrivals'].items():
        if p['Kind'] == 'relief' and p['Purpose'] == 'food_relief':
            movements[p['Destination']]['grant_received'] += p['Silver']
        if p['Kind'] == 'trade' and p['Authorization'].startswith('food_relief_quote/'):
            cargo.add(ticket)
            movements[p['Destination']]['relief_delivered'] += p['Grain']
    for _, order in entries(row, 'granary/order/'):
        t, n = order['Text'], order['Numbers']
        if t.get('purpose') != 'food_relief':
            continue
        require(dedicated, 'relief order without custody')
        buyer = t['buyer']
        if n.get('ordered_day') == row['day']:
            charged[buyer] += n['escrow']
            movements[buyer]['relief_ordered'] += n['escrow']
        if n.get('refunded_day') == row['day']:
            movements[buyer]['relief_refunded'] += n['refund']
        if n.get('delivered_day') == row['day']:
            p = row['arrivals'][t['goods']]
            require(t['goods'] in cargo and p['Authorization'] == t['quote'] and
                    p['Destination'] == buyer, 'relief cargo '+buyer)
            cargo.remove(t['goods'])
    require(not cargo, 'relief cargo without matching order')
    for site, m in movements.items():
        a, old = row['accounts'][site], prior['accounts'][site]
        issue = a['relief_today']
        credit = m['grant_received'] if dedicated else 0
        require(0 <= charged[site] <= old['relief_silver'] and
                old['relief_silver']+credit+m['relief_refunded']-charged[site] == a['relief_silver']
                and 0 <= issue <= min(old['relief_grain'],row['frame']['local/'+site]['Numbers']['eaten'])
                and a['relief_total'] == old['relief_total']+issue
                and old['relief_grain']+m['relief_delivered']-issue == a['relief_grain'],
                'relief balance '+site)
        m['relief_issued'] = issue
        totals[site].update(m)
    return charged


def intraday(r, prior, debits, relief_orders):
    # Meal wallets may be private accounts. Verify their combined regional
    # debit against the daily receipts, before monthly production or arrivals.
    opening = prior['accounts']
    times = [c['second'] for c in r['cuts']]
    detailed = r['day'] % 30 == 0 or r['day'] in (1, 2, 31, 45, 181)
    required = [25199, 25200, 32399, 32400] if detailed else []
    required.extend([35999, 36000, 43199, 43200, 50399, 50400, 61199, 61200, 86399])
    require(times == required, 'intraday sampling')
    for cut in r['cuts']:
        second = cut['second']
        delta = Counter()
        for id_, current in cut['changes'].items():
            a = opening[id_]
            for k in ('People', 'Silver', 'Grain', 'Cloth'):
                require(current[k] >= 0, 'negative intraday balance')
                delta[a['Location'], k] += current[k]-a[k]
            for commodity, name in (('Silver','relief_silver'), ('Grain','relief_grain')):
                require(current[name] >= 0, 'negative intraday relief')
                delta[a['Location'], commodity] += current[name]-a[name]
        for site, _ in entries(r, 'local/'):
            a = opening[site]
            current = cut['changes'].get(site, a)
            if second == 43200:
                n = r['frame']['local/'+site]['Numbers']
                require((current['Grain'],current['relief_grain']) ==
                        (n['grain_after_ration'],n.get('relief_after_ration',0)), 'intraday ration '+site)
            stock = a['SectorStock'].get('timber', 0)
            canal = r['frame'].get('canal/'+site, {})
            pledged = (canal.get('Text', {}).get('supply') == 'pledge' and
                       canal.get('Numbers', {}).get('released_day') == r['day'])
            carrier = r['frame'].get('carrier/'+site, {}).get('Numbers', {})
            drawn = int(pledged and second >= 7*3600)
            if second >= 17*3600:
                drawn += carrier.get('timber_today', 0)
            require(stock-current.get('timber', stock) == drawn, 'intraday timber '+site)
            food = Counter(r['frame']['diet/'+site]['Numbers'])
            for k in FOODS:
                start = a['SectorStock'].get(k,0)
                at, quantity = ((17*3600,food['salt_used']) if k == 'salt'
                                else (12*3600,food[k+'_eaten']))
                require(start-current.get(k,start) == (quantity if second >= at else 0),
                        'intraday diet '+site+'/'+k)
            require(a['relief_silver']-current['relief_silver'] ==
                    (relief_orders[site] if second >= 10*3600 else 0)
                    and a['relief_grain']-current['relief_grain'] ==
                    (r['accounts'][site]['relief_today'] if second >= 12*3600 else 0),
                    'intraday relief '+site)
        for (at, site, k), amount in debits.items():
            if second >= at:
                delta[site, k] += amount
        if second >= 12*3600:
            for site, used in passage_owners(r):
                delta[site,'Grain'] += used
            for site, v in entries(r, 'local/'):
                delta[site, 'Grain'] += v['Numbers']['eaten']-r['frame']['diet/'+site]['Numbers']['food_eaten']
        for key, amount in delta.items():
            require(not amount, f'intraday {second} {key} residual {amount}')


def grain_tickets(r, new):
    """Return only freshly posted sales already funded by a signed order."""
    dispatched = set()
    for route, record in entries(r, 'granary/order/'):
        n, t = record['Numbers'], record['Text']
        goods, payment = t.get('goods'), t.get('payment')
        cargo = r['pending'].get(goods)
        remit = r['pending'].get(payment)
        require(n.get('held_grain', 0) == (cargo['Grain'] if cargo else 0)
                and n.get('held_silver', 0) == n.get('escrow', 0)
                    + (cargo['Silver'] if cargo else 0) + (remit['Silver'] if remit else 0),
                'grain custody '+route)
        if n.get('dispatched_day') == r['day']:
            require(goods in new and goods not in dispatched and cargo['Kind'] == 'trade' and
                    (cargo['Origin'], cargo['Destination']) == (t['seller'], t['buyer']),
                    'grain dispatch '+route)
            dispatched.add(goods)
        if n.get('delivered_day') == r['day']:
            require(goods in r['arrivals'] and payment in new and remit['Kind'] == 'payment'
                    and remit['Basis'] == goods, 'grain delivery '+route)
        if n.get('paid_day') == r['day']:
            require(payment in r['arrivals'], 'grain remittance '+route)
    return dispatched


def regional(r, prior, new, debits, credits, counts):
    """Cancel transfers inside a location, including its treasury and private accounts."""
    day, b = r['day'], r['batch']
    delta = Counter(credits)
    for (_, site, k), amount in debits.items():
        delta[site, k] -= amount
    for sign, row in [(1, prior), (-1, r)]:
        for a in row['accounts'].values():
            for k in STOCK:
                delta[a['Location'], k] += sign*a[k]
            delta[a['Location'], 'Silver'] += sign*(a['locked'] + a['relief_silver'])
            delta[a['Location'], 'Grain'] += sign*a['relief_grain']

    for site, used in passage_owners(r):
        delta[site,'Grain'] -= used
    incoming, outgoing = Counter(), Counter()
    def place(account):
        return r['accounts'][account]['Location']

    # A trade locks the buyer's silver on the outward cargo. On handover
    # it rolls into the return ticket without touching either cash account.
    sales = ('trade', 'fiber_trade', 'repair_purchase', 'repair_gift')
    prepaid = grain_tickets(r, new)
    for k in new:
        p = r['pending'][k]
        src = place(p['Origin'])
        payer = place(p['Destination']) if p['Kind'] in sales else src
        outgoing[src] += p['People']
        for kind in ('Fiber', 'People', 'Grain'):
            delta[src, kind] -= p[kind]
        # Explicit daily orders already debited at signing. A release to
        # freight is custody transfer, not another purchase by the buyer.
        if p['Kind'] not in ('payment', 'repair_payment') and k not in prepaid:
            delta[payer, 'Silver'] -= p['Silver']
    for p in r['arrivals'].values():
        dest = place(p['Destination'])
        incoming[dest] += p['People']
        for kind in CARGO:
            if kind != 'Silver' or p['Kind'] not in sales:
                delta[dest, kind] += p[kind]
    if b:
        for p in b['Provisions']:
            delta[p['Region'], 'Grain'] -= p['Grain']
            delta[p['Region'], 'Silver'] += p['Silver']
            delta[place(p['Treasury']), 'Silver'] -= p['Silver']
        for site, unit in b['Industry'].items():
            delta[site, 'Grain'] += unit['FoodDelivered'] + b['Regions'][site]['Produced']
            for k in TEXTILES:
                delta[site, k] += unit[k+'Produced'] - unit[k+'Used']
    for site, record in entries(r, 'local/'):
        n = record['Numbers']
        vitals = r['frame']['vital/'+site]['Numbers']
        a, old = r['accounts'][site], prior['accounts'][site]
        delta[site, 'People'] += n['births']-n['deaths']
        delta[site, 'Grain'] -= n['eaten']-r['frame']['diet/'+site]['Numbers']['food_eaten']
        require(vitals['exposed'] == old['People'], 'vital exposure ' + site)
        for field, event, amount in [('Births','births',n['births']), ('Deaths','deaths',n['deaths']),
                                     ('MigrationIn','incoming',incoming[site]),
                                     ('MigrationOut','outgoing',outgoing[site])]:
            require(a[field]-old[field] == vitals.get(event, 0) == amount >= 0, field+' '+site)
            counts[field] += amount
        counts['regional_days'] += 1
    for key, amount in delta.items():
        require(not amount, f'region {key} residual {amount}')


def stocks(r, pending):
    accounts = r['accounts'].values()
    quantities = Counter()
    for a in accounts:
        require(a['locked'] >= 0 and all(a[k] >= 0 for k in STOCK)
                and all(v >= 0 for v in a['SectorStock'].values()), 'negative account')
        for k in STOCK:
            quantities[k] += a[k]
        require(min(a['relief_silver'], a['relief_grain']) >= 0, 'negative relief')
        quantities['Silver'] += a['locked'] + a['relief_silver']
        quantities['Grain'] += a['relief_grain']
        for k, n in a['SectorStock'].items():
            quantities['sector/'+k] += n
    for prefix, silver, grain in [('work_offer/','escrow','pack'), ('outstation/','held','stock'),
                                  ('member/','savings',None)]:
        for _, record in entries(r,prefix):
            n = record['Numbers']
            quantities['Silver'] += n.get(silver,0)
            if prefix == 'outstation/':
                quantities['Silver'] += n.get('post_held',0)
            if grain:
                quantities['Grain'] += n[grain]
    for pool in pending.values():
        for k in CARGO:
            quantities[k] += pool[k]
    # Count removed kits through transit and handoff, including subsequent
    # warehouse consumption. This checks account release, not warehouse use.
    kits = sum(p['Kind'] in ('repair_purchase','repair_gift') for p in pending.values())
    kits += len(r['warehouse'] or ())
    for k in ('timber','iron_tools'):
        quantities['sector/'+k] += kits
    return quantities


def passage_owners(row):
    for _, trip in entries(row,'freight/'):
        n = trip['Numbers']
        if n.get('passage_day') == row['day']:
            for k, units in n.items():
                if k.startswith('passage_owner/'):
                    yield row['accounts'][k.split('/',1)[1]]['Location'], units


def advance(expected, row, meals):
    expected['Grain'] -= meals
    expected['Grain'] -= sum(v['Numbers'].get('used_today',0) for _,v in entries(row,'outstation/'))
    for _, trip in entries(row,'freight/'):
        n = Counter(trip['Numbers'])
        if n['passage_day'] == row['day']:
            expected['Grain'] -= n['passage_used'] + n['passage_private_used']
    for _, meal in entries(row,'diet/'):
        d = Counter(meal['Numbers'])
        for k in FOODS:
            expected['sector/'+k] -= d[k+'_eaten']+d[k+'_lost']+d[k+'_used']
    for _, carrier in entries(row, 'carrier/'):
        expected['sector/timber'] -= carrier['Numbers']['timber_today']
    for _, local in entries(row, 'local/'):
        n = local['Numbers']
        expected['People'] += n['births'] - n['deaths']
    for _, order in entries(row, 'canal/'):
        if order['Text'].get('supply') == 'pledge' and order['Numbers'].get('worked_day') == row['day']:
            for k in ('sector/timber','sector/iron_tools'):
                expected[k] -= 1
    b = row['batch']
    if b:
        for s in b['Regions'].values():
            expected['Grain'] += s['Produced']
        expected['Grain'] -= sum(p['Grain'] for p in b['Provisions'])
        for unit in b['Industry'].values():
            expected['Grain'] += unit['FoodDelivered']
            for k in TEXTILES:
                expected[k] += unit[k+'Produced'] - unit[k+'Used']
            for sign, field in [(1,'SectorProduced'),(-1,'SectorUsed')]:
                for k, v in unit[field].items():
                    expected['sector/'+k] += sign*v


def trace_payments(row, trades, returns):
    """A reverse shipment of silver is observable. Its effect on choice is not."""
    for k, p in row['arrivals'].items():
        if p['Kind'] in ('trade', 'fiber_trade'):
            trades[k] = dict(p, sent_day=row['frame']['freight/'+k]['Numbers']['sent_day'],
                             arrived_day=row['day'])
        if p['Kind'] != 'payment':
            continue
        require(p['Basis'] in trades, 'orphan or duplicate payment ' + k)
        sale = trades.pop(p['Basis'])
        require((sale['Origin'], sale['Destination'], sale['SettledMonth'], sale['Silver'],
                 sale['Grain'], sale['Fiber']) ==
                (p['Destination'], p['Origin'], p['StartMonth'], p['Silver'],
                 p['UnderlyingGrain'], p['UnderlyingFiber']), 'payment counterparty ' + k)
        require(sale['arrived_day'] == row['frame']['freight/'+k]['Numbers']['sent_day'],
                'payment issue day '+k)
        returns.append(dict(sale=sale['Id'], payment=k, origin=sale['Origin'],
                            days=[sale['sent_day'], sale['arrived_day'], row['day']],
                            destination=sale['Destination'], shipped=sale['StartMonth'],
                            arrived=sale['SettledMonth'], paid=p['SettledMonth'],
                            silver=p['Silver'], grain=sale['Grain'], fiber=sale['Fiber']))


def three_region_paths(returns, regions):
    """Greedy, disjoint A→B→C observations. Neither provenance nor causation."""
    paths, used, places = [], set(), set()
    for i, a in enumerate(returns):
        if a['origin'] not in regions or a['destination'] not in regions:
            continue
        for j, b in enumerate(returns):
            triple = a['origin'], a['destination'], b['destination']
            ids = {a['sale'], a['payment'], b['sale'], b['payment']}
            if (b['origin'] == a['destination'] and b['destination'] in regions
                    and len(set(triple)) == 3 and triple not in places
                    and len(ids) == 4 and not used.intersection(ids)
                    and any(a[k] > 0 and b[k] > 0 for k in ('grain', 'fiber'))
                    and closed_date(a['days'][2])[:4] < closed_date(b['days'][0])[:4]):
                paths.append([i, j])
                used.update(ids)
                places.add(triple)
                break
    return paths


def duties(row, funding):
    if row.get('batch'):
        for payment in row['batch']['Provisions']:
            funding[payment['Id']] = 30*min(payment['Silver'], payment['Grain'])
    held = Counter()
    for ticket, receipt in entries(row, 'duty/'):
        n = Counter(receipt['Numbers'])
        site = receipt['Text']['region']
        require(0 <= n['worked_today'] <= n['held_today'] and
                n['worked_days'] + n['supply_days'] == funding[ticket] and
                n['due_days'] == n['worked_days'] + n['unfilled_days'] and
                n['unfilled_days'] == n['travel_days'] + n['supply_gap_days'] + n['absence_days'] and
                (not n['worked_today'] or 0 < n['arrived_day'] < row['day']), 'duty '+ticket)
        held[site] += n['held_today']
    for site, local in entries(row, 'local/'):
        require(local['Numbers'].get('service_today', 0) == held[site], 'duty roster '+site)


def treatment(row, prior):
    for site, receipt in entries(row, 'treatment/'):
        n = Counter(receipt['Numbers'])
        old = Counter(prior['frame']['treatment/'+site]['Numbers']) if row['day'] > 1 else Counter()
        local = Counter(row['frame']['local/'+site]['Numbers'])
        require(n['opening'] == old['waiting'] and
                n['opening']+n['admitted']+n['received'] == n['waiting']+n['exits']+n['completed'] and
                old['progress']+n['served']+n['received_shifts'] == n['progress']+n['withdrawn_shifts']+30*n['completed'] and
                local['treatment_pending'] == n['waiting'] and local['house_care_hold'] == n['workers'] and
                local['teaching_today'] == local['teacher_today'] + local['student_today'] and
                n['work_cap'] == local['house_work_cap']+local['teaching_today']+local['kin_today'] and
                0 <= n['issued'] <= min(n['qualified_workers'], n['stock']), 'treatment '+site)
        if row['day'] % 30 != 1:
            require(n['stock'] == old['stock']-old['issued'], 'treatment stock '+site)


def patients(n, prefix, day):
    """Reconstruct queue size and prior service, excluding days away."""
    waiting = shifts = 0
    for key,count in n.items():
        if not key.startswith(prefix):
            continue
        fields = key[len(prefix):].split('/')
        require(len(fields) in (3,4), 'health cohort key')
        start, done = map(int,fields[:2])
        away = int(fields[3]) if len(fields)==4 else 0
        require(count > 0 and 0 < start <= day and 0 <= done < 30 and
                0 <= away <= day-start-done and fields[2] in (('Q',) if done==0 else ('A','M','H'))
                and day-start-away+done < 60, 'health cohort '+key)
        waiting += count
        shifts += count*done
    return waiting, shifts


def health_manifest(n):
    cases, shifts = patients(n,'health/case/',n['sent_day'])
    light = sum(n['health/light/'+str(i)] for i in range(1,4))
    require((cases, shifts, light) == (n['health_waiting'],n['health_shifts'],n['health_light']) and
            0 <= cases+light <= n['health_adults']+n['health_provisional'] <=
            n.get('cohort_people',n['nutrition_people']), 'health manifest')
    return Counter(cases=cases, shifts=shifts, light=light)


def health_flows(row, prior, regions, counts):
    day = row['day']
    incoming, outgoing, held = ({s:Counter() for s in regions} for _ in range(3))
    for k,flow in itertools.chain(row['pending'].items(),row['arrivals'].items()):
        if flow['Kind'] != 'migration':
            continue
        n = Counter(row['frame']['freight/'+k]['Numbers'])
        payload = health_manifest(n)
        if n['sent_day']==day:
            outgoing[flow['Origin']].update(payload)
        else:
            old = prior['frame']['freight/'+k]['Numbers']
            require({a:b for a,b in n.items() if a.startswith('health')} ==
                    {a:b for a,b in old.items() if a.startswith('health')}, 'health transit '+k)
        if k in row['arrivals']:
            incoming[flow['Destination']].update(payload)
            counts['patients_arrived'] += payload['cases']
            counts['patient_shifts_arrived'] += payload['shifts']
    for _,receipt in entries(row,'health_age/'):
        site, n = receipt['Text']['region'], Counter(receipt['Numbers'])
        require(n['sent_day']==n['arrived_day']==day and
                any(c[0]==n['cohort_people'] and c[3]>0 and c[6]==n['due'] for c in row['ages'][site]),
                'provisional age '+site)
        held[site].update(health_manifest(n))
    return incoming,outgoing,held


HEALTH_TOTALS = ('new_flood crowded exposed waiting_open light_open onset household public unattended '
                 'completed rested rested_shifts released cases_lost cases_out cases_in shifts_lost shifts_out '
                 'shifts_in light_lost light_out light_in provisional_in provisional_confirmed provisional_lost '
                 'provisional_out provisional_released').split()


def warning_work(row, prior, site, local, vital, counts):
    work = row['frame'].get('warning/work/'+site)
    homes = Counter(row['frame'].get('settlement/'+site,{}).get('Numbers',{}))
    crew = local['warning_today']
    if not work:
        require(not crew and not homes['warning_held'], 'warning without work '+site)
        return
    facts = work['Refs']
    n = Counter(work['Numbers'])
    dawn = (row['day']-1)*86400
    require(facts and len(facts)==len(set(facts)), 'warning receipt list '+site)
    arrivals = []
    for ref in facts:
        post = prior['frame'].get(ref)
        require(ref.startswith('warning/post/') and post and post['Text']['to']==site and
                0<post['Numbers'].get('delivered_at',0)<=dawn, 'warning arrival '+site)
        arrivals.append(post['Numbers']['delivered_at'])
    complete = crew if crew and n['stopped']==0 else 0
    present = max(0, complete-vital['outgoing']-vital['deaths'])
    require((n['received_at'],n['decision_at'],n['day'])==(max(arrivals),dawn+28800,row['day']) and
            0<=crew==n['workers']==min(n['room'],n['free']) and n['worked']>=0 and
            n['worked']+n['stopped']==crew*SHIFT and n['stopped']==crew*local['weather_farm_lost'] and
            n['finished_at']==(dawn+61200 if complete else 0) and
            0<=n['held']==homes['warning_held']==min(present,homes['available']+homes['warning_held']) and
            n['expired']==complete-n['held'], 'warning work '+site)
    counts['warning_shifts']+=crew
    counts['warning_spare_places']+=n['held']


def health(row, prior, regions, counts):
    day, frame = row['day'],row['frame']
    require({s for s,_ in entries(row,'health/')} == {s for s,_ in entries(row,'treatment/')} ==
            regions.keys(), 'health coverage')
    incoming, outgoing, held = health_flows(row,prior,regions,counts)
    for site,spec in regions.items():
        n = Counter(frame['health/'+site]['Numbers'])
        old = Counter(prior['frame']['health/'+site]['Numbers']) if day > 1 else Counter()
        q = Counter(frame['treatment/'+site]['Numbers'])
        local = Counter(frame['local/'+site]['Numbers'])
        vital = Counter(frame['vital/'+site]['Numbers'])
        people = local['opened_people']
        adults = people-vital['dependents']
        eligible = adults-q['opening']-old['light']
        require((n['day'],n['adults'],n['people'],n['waiting_open'],n['light_open'],n['eligible']) ==
                (day,adults,people,q['opening'],old['light'],eligible) and
                n['adult_deaths'] == vital['deaths']-vital['dependent_deaths'] and
                n['closed_adults'] == local['nutrition_adults'] ==
                n['unrestricted']+n['light']+n['waiting'] and n['unrestricted']>=0, 'health roster '+site)
        places = prior['assets'].get(site+'/housing',{}).get('UsableCapacity',-1)
        crowd = max(0,people-places) if places>=0 else 0
        before = 0 if day%30==1 else old['flood_seen']
        flood = max(0,local['flood_exposure_water']-before)
        capacity = max(1,spec['SoilCapacity'])
        warning_work(row,prior,site,local,vital,counts)
        protected = prior['frame'].get('settlement/'+site,{}).get('Numbers',{}).get('warning_held',0)
        contacts = eligible*min(flood,capacity)//capacity
        avoided = min(protected,eligible)*contacts//max(1,eligible)
        require((n['warning_places'],n['warning_avoided'])==(protected,avoided), 'warning protection '+site)
        counts['warning_exposures_avoided'] += avoided
        exposed = max(eligible*crowd//max(1,people),contacts-avoided)
        require((n['places'],n['crowded'],n['new_flood'],n['flood_seen'],n['exposed'],n['environment_units']) ==
                (places,crowd,flood,before+flood,exposed,exposed*max(0,2500-spec['Numbers']['care_need_bp'])),
                'health exposure '+site)
        require(patients(q,'case/',day)==(q['waiting'],q['progress'])==(n['waiting'],n['progress']) and
                n['onset']==q['admitted'] and n['completed']==q['completed'] and
                q['opening']==n['unattended']+q['served'] and q['served']==n['household']+n['public'] and
                n['public']==q['aid'] and n['cases_in']==q['received'] and n['shifts_in']==q['received_shifts']
                and n['cases_lost']+n['cases_out']+n['rested']==q['exits']
                and n['shifts_lost']+n['shifts_out']+n['rested_shifts']==q['withdrawn_shifts'],
                'health treatment '+site)
        require(n['released']==old['light/1'] and n['light']==local['health_light_next']==
                sum(n['light/'+str(i)] for i in range(1,4)) and
                old['light']+n['completed']+n['rested']+n['light_in']==
                n['light']+n['released']+n['light_out']+n['light_lost'], 'health recovery '+site)
        # Provisional-age arrivals may spend time outside the adult queue.
        inc, out, provisional = incoming[site],outgoing[site],held[site]
        require(old['provisional']+n['provisional_in']==n['provisional']+n['provisional_confirmed']+
                n['provisional_out']+n['provisional_released']+n['provisional_lost'] and
                n['provisional']==provisional['cases']+provisional['light'] and
                n['provisional_shifts']==provisional['shifts'] and n['provisional_open']==old['provisional'] and
                n['cases_in']+n['light_in']+n['provisional_in']==inc['cases']+inc['light']+n['provisional_confirmed']
                and n['cases_out']+n['light_out']+n['provisional_out']==out['cases']+out['light'],
                'health migration '+site)
        if not n['provisional_confirmed']:
            new = frame.get(f'health_age/{site}/{day}')
            paused = health_manifest(Counter(new['Numbers'])) if new else Counter()
            require(all(n[k+'_in']+paused[k]==inc[k] for k in ('cases','shifts','light')),
                    'health arrival '+site)
        if not n['provisional_out']:
            require(all(n[k+'_out']==out[k] for k in ('cases','shifts','light')), 'health departure '+site)
        last_home = prior['frame']['local/'+site]['Numbers']
        away = last_home.get('crew_away',0)
        require(local['journey_workers']==away and 0<=away<=local['house_occupied']<=adults,
                'absent workers '+site)
        light = last_home.get('resident_light_home', max(0,local['house_light_fit']-away))
        full = last_home.get('resident_full_home', max(0,local['house_full_fit']-away))
        require(not away or (light,full)==(local['house_present_light'],local['house_present_full']),
                'home fit '+site)
        free = min(adults-local['house_occupied'],light)
        limit = max(0,min(full,adults-local['house_occupied']-old['light']))
        unit = spec['Numbers']['care_labor_per_slot']
        require(n['waiting_open']==local['house_waiting_present'] and old['light']==local['house_light_only'] and
                q['workers']==unit*n['household']<=local['house_care_offered'] and
                q['month_opening']+q['month_admitted']+q['month_received']==
                q['waiting']+q['month_completed']+q['month_exits'] and
                q['month_progress_open']+q['month_served']+q['month_received_shifts']==
                q['progress']+q['month_withdrawn']+30*q['month_completed'] and
                (local['house_care_pool'],local['house_care_offered'],local['house_full_limit'],q['work_cap']) ==
                (free,min(q['opening'],free//unit)*unit,limit,min(limit,free-q['workers'])), 'health shifts '+site)
        require(all(n['month_'+k] == (0 if day%30==1 else old['month_'+k])+n[k] and n[k]>=0
                    for k in HEALTH_TOTALS), 'health month '+site)
        counts['health_days'] += 1
        counts['rest_releases'] += n['rested']
    if row['batch']:
        facts = row['batch']['Facts']['health']
        require(len(facts)==len(regions) and {f['Subject'] for f in facts}==regions.keys() and
                all(f['Topic']=='resident_health' and f['Numbers']==frame['health/'+f['Subject']]['Numbers']
                    for f in facts), 'health archive')


def mutual(row, prior, regions, counts):
    day = row['day']
    reports = {}
    if prior['batch']:
        for f in prior['batch']['Facts']['public']:
            if f['Topic'] != 'mutual_attendance':
                continue
            site,n = f['Subject'], Counter(f['Numbers'])
            require(site not in reports and n['month']*30==day-1 and
                    n['asked']==n['approved']+n['withdrawn'] and
                    n['promised']==n['missed']+n['attended'] and
                    n['attended']==n['volunteers']+n['paid']+n['unissued'] and
                    n['substitutes_present']==n['paid']+n['unconfirmed'] and
                    0<=n['substitutes_present']<=n['substitutes_due'], 'mutual attendance '+site)
            reports[site] = f
    groups = dict(entries(row,'mutual/'))
    require(groups.keys()==regions.keys(), 'mutual coverage')
    archive = set()
    for site,group in groups.items():
        n,t = Counter(group['Numbers']),group['Text']
        old = Counter(prior['frame']['mutual/'+site]['Numbers']) if day>1 else Counter()
        local = Counter(row['frame']['local/'+site]['Numbers'])
        duty = {'':0,'invite':1,'answer':1,'vote':2}[t['action']]
        stopped = local['weather_industry_lost'] if duty else 0
        require(n['day']==day and duty==n['today']==local['mutual_today']<=local['public_today'] and
                n['month_days']==(0 if day%30==1 else old['month_days'])+duty<=local['public_days']
                and n['person_days']==old['person_days']+duty and n['stopped_seconds']==stopped and
                n['person_seconds']==old['person_seconds']+duty*(SHIFT-stopped) and
                n['lost_seconds']==old['lost_seconds']+duty*stopped, 'mutual shifts '+site)
        if t['state']=='active':
            require(n['members']==2 and 0<n['invited']<n['answered']<n['formed']<=day<=n['until']==n['formed']+89
                    and t['crew_vote']==t['house_vote']=='yes' and
                    t['mandate']==f"mutual/mandate/{site}/{n['invited']}", 'mutual mandate '+site)
        else:
            require(n['members']==0, 'mutual members '+site)
        delta = Counter(reports[site]['Numbers']) if site in reports else Counter()
        require(n['last_month']==(delta['month'] or old['last_month']) and
                all(n[k]==old[k]+delta[field] for k,field in
                    [('volunteers','volunteers'),('paid','paid'),('absent','missed'),
                     ('unissued','unissued'),('declined','withdrawn')]), 'mutual receipt '+site)
        if n['month_days'] or n['ended']>day-30:
            archive.add(site)
        counts['mutual_person_seconds'] += duty*(SHIFT-stopped)
        counts['mutual_formations'] += int(n['formed']==day)
    if row['batch']:
        facts = row['batch']['Facts'].get('mutual',[])
        require(len(facts)==len(archive) and {f['Subject'] for f in facts}==archive and
                all(f['Topic']=='mutual_session' and f['Numbers']==groups[f['Subject']]['Numbers']
                    and f['Text']==groups[f['Subject']]['Text'] for f in facts), 'mutual archive')


def compact_reviews(row, prior, mail, counts):
    day = row['day']
    office = Counter()
    history = {}
    letters = {ref:bag['Numbers']['sent'] for _,bag in entries(row,'post/bag/') for ref in bag['Refs']}
    for proposal,record in entries(row,'compact/'):
        n,t = Counter(record['Numbers']),record['Text']
        agree = t.get('decision')=='agree'
        require(proposal==t['proposal']==f"{t['issuer']}/{t['partner']}/{n['offer_day']//30}" and
                n['offer_day']%30==0 and n['reply_day']==n['offer_read_day'] and
                n['confirmation_day']==n['issuer_recognized']==(n['reply_read_day'] if agree else 0) and
                n['partner_recognized']==(n['confirmation_read_day'] if agree else 0), 'compact consent '+proposal)
        previous = prior['frame'].get('compact/'+proposal, {})
        old = previous.get('Numbers', {})
        refs = []
        for stage in ('offer','reply','confirmation'):
            key = t.get(stage)
            sent, arrived, read, signed = (n[stage+s] for s in ('_day','_received','_read_day','_signed_at'))
            if not key:
                require(not any((sent,arrived,read,signed)) and stage not in previous.get('Text',{}),
                        'compact missing letter')
                continue
            refs.append(key)
            require(0<sent<=day and (letters.get(key)==day if sent==day else
                    previous['Text'][stage]==key and old[stage+'_day']==sent) and
                    arrived==mail.get(key,0) and (not arrived or sent<arrived<=day) and
                    (not read or 0<arrived<read<=min(day,n['until'])) and
                    (read==day or read==old.get(stage+'_read_day',0)) and
                    signed==((read-1)*86400+61200 if read else 0), 'compact delivery '+key)
            if day-30<read<=day and row['batch']:
                history[key] = proposal,stage,read
            if read==day:
                side = 'issuer' if stage=='reply' else 'partner'
                require(t['action']==stage and n['office_day']==day and t['actor']==t[side]
                        and t['office']==t[side+'_seat'], 'compact office '+proposal)
                if stage=='offer':
                    require(all(0<mail.get(t[field],0)<day for field in ('report','statement')),
                            'compact local evidence '+proposal)
                office[t['office']] += 1
                counts['compact_'+stage+'_reviews'] += 1
        require(record['Refs']==refs, 'compact chain '+proposal)
    if row['batch']:
        facts = row['batch']['Facts'].get('civil_compact',[])
        require(len(facts)==len(history) and {f['Basis']:(f['Text']['proposal'],f['Text']['stage'],
                f['Numbers']['read_day']) for f in facts}==history, 'compact archive')
    for _,order in entries(row,'granary/order/'):
        t,n = order['Text'],Counter(order['Numbers'])
        if not t.get('compact_proposal'):
            continue
        for party, event in [('buyer','inquiry_day'),('seller','quoted_day')]:
            if n[event]!=day and n['dispatched_day']!=day and not (party=='buyer' and n['ordered_day']==day):
                continue
            proof = t.get('compact_'+party+'_receipt')
            if party=='seller' and not proof:
                require(n['offered']==n['unit_price']==0 and n['dispatched_day']!=day, 'compact unlicensed quote')
                continue
            terms = prior['frame']['compact/'+t['compact_proposal']]
            fields,dates = terms['Text'],Counter(terms['Numbers'])
            side = 'issuer' if t[party]==fields['issuer_seat'] else 'partner'
            require(t[party]==fields[side+'_seat'] and 0<dates[side+'_recognized']<day<=
                    dates['until']==n['compact_until'] and not dates[side+'_suspended_day'] and
                    proof==fields['reply' if side=='issuer' else 'confirmation'], 'compact market proof')
            counts['compact_'+party+'_checks'] += 1
    return office


def offices(row, prior, regions, mail, counts):
    day = row['day']
    for key,receipt in row['arrivedMail'].items():
        require(key not in mail,'repeated mail '+key)
        mail[key] = receipt['received']
    meetings = compact_reviews(row,prior,mail,counts)
    shifts, clerks = Counter(), Counter()
    for key,r in entries(row,'appointment_case/'):
        t,n = r['Text'],Counter(r['Numbers'])
        if n['shifts']:
            task = t['task']
            require(task in ('exam','review','accept','checkin','report') and n[task+'_day']==day and
                    (n[task+'_shifts'],n[task+'_clerks'],n[task+'_seconds'],t[task+'_notice'])==
                    (n['shifts'],n['clerks'],n['shifts']*SHIFT,t['notice']), 'appointment receipt '+key)
            require(n['day']==day and 0<n['notice_received_day']==mail[t['notice']]<day and
                    n['shifts']==(2 if t['task']=='exam' else 1) and 0<=n['clerks']<=n['shifts'] and
                    n['elapsed']==SHIFT and n['finished_at']==(day-1)*86400+61200,
                    'appointment notice '+key)
            shifts[t['region']] += n['shifts']
            clerks[t['region']] += n['clerks']
            counts['appointment_shifts'] += n['shifts']
    judicial, legal_clerks = Counter(), Counter()
    for key,r in entries(row,'justice/'):
        t,n = r['Text'],Counter(r['Numbers'])
        require(t['claim']==key and t['region'] in regions and n['day']==day and
                0<=n['clerks']<=n['shifts']<=1 and n['elapsed']==n['shifts']*SHIFT and
                (not n['shifts'] or (t.get('task') and n['posted_at']==(day-1)*86400+61200)) and
                0<=n['executed']<=n['claimed'], 'justice receipt '+key)
        judicial[t['region']] += n['shifts']
        legal_clerks[t['region']] += n['clerks']
        counts['justice_shifts'] += n['shifts']
    desks = dict(entries(row,'administration/'))
    require(desks.keys()==regions.keys() and meetings.keys()<=regions.keys() and shifts.keys()<=regions.keys(),
            'office coverage')
    for site,desk in desks.items():
        n = Counter(desk['Numbers'])
        # Introductions book their own time, sharing the same office and clerks.
        introductions = n['introduction_today']
        introduced_clerks = n['introduction_clerical_today']
        school = row['frame'].get('teaching/'+site,{})
        classlog = Counter(school.get('Numbers',{}))
        faculty = classlog['office_teacher']
        teaching_clerks = classlog['office_clerk']
        local = Counter(row['frame'].get('local/'+site,{}).get('Numbers',{}))
        require(0<=teaching_clerks<=faculty<=1 and
                (n['faculty_today'],n['faculty_clerical_today'])==(faculty,teaching_clerks) and
                classlog['office_seconds']==faculty*SHIFT and
                (not faculty or school['Text'].get('office_source')=='administration/'+site) and
                classlog['teachers']==local['teacher_today']+faculty, 'faculty seats '+site)
        counts['office_teaching_shifts'] += faculty
        require(n['day']==day and meetings[site]==n['compact_today'] and
                0<=introduced_clerks<=introductions and
                shifts[site]==n['selection_today'] and clerks[site]==n['selection_clerical_today'] and
                0<=n['compact_clerical_today']<=meetings[site] and
                (n['justice_today'],n['justice_clerical_today'])==(judicial[site],legal_clerks[site]) and
                n['extra_today']==shifts[site]+meetings[site]+introductions+judicial[site]+faculty and
                n['extra_clerical_today']==clerks[site]+n['compact_clerical_today']+introduced_clerks+legal_clerks[site]+teaching_clerks and
                n['extra_today']+n['review_today']+n['service_today']<=n['free'] and
                n['extra_clerical_today']+n['clerical_today']<=n['available_clerical'] and
                (day%30 or not n['extra_today']) and n['extra_person_seconds']==n['extra_today']*SHIFT,
                'office shifts '+site)
        counts['extra_office_person_seconds'] += n['extra_person_seconds']
        counts['introduction_shifts'] += introductions
        counts['introduction_clerical_shifts'] += introduced_clerks


def kin_work(local, kin, site):
    require(kin['formation'] == local['kin_formation_today'] >= 0 and
            kin['care'] == local['kin_care_today'] >= 0 and
            kin['formation']+kin['care'] == local['kin_today'] and
            kin['offered'] == local['kin_today']+local['house_work_cap'] and
            kin['month_offered'] == local['kin_days']+local['house_work_days'] and
            kin['month_formation']+kin['month_care'] == local['kin_days'], 'kin work '+site)


def soil_stocks(row, prior, regions):
    if 'soil_policy' not in row['frame']:
        require(not (prior and 'soil_policy' in prior['frame']), 'missing soil policy')
        return
    for site in regions:
        key = 'soil/'+site
        n = Counter(row['frame'][key]['Numbers'])
        require(0 <= n['stock'] <= n['capacity'] and
                n['capacity']+n['restored_total'] == n['stock']+n['cultivated_total']+
                n['eroded_total']+n['removed_total'], 'soil balance '+site)
        if prior:
            old = Counter(prior['frame'][key]['Numbers'])
            require(old['stock'] == n['opening'] and old['capacity'] == n['capacity'],
                    'soil opening '+site)
            for k in ('cultivated','restored','eroded','removed'):
                require(n[k+'_total']-old[k+'_total'] == n[k] >= 0, 'soil change '+site)
        if row['batch']:
            b = row['batch']
            industry = b['Industry'][site]
            require((n['grain'],n['cotton'],n['bast']) == (b['Regions'][site]['Produced'],
                    industry['FiberProduced'],industry['BastFiberProduced']), 'soil harvest '+site)


FOODS = ('fish', 'livestock', 'salt')
RESOURCES = ('fish', 'livestock', 'salt', 'timber', 'medicine', 'ore')
SHIFT = 8 * 3600


def grain_eaten(n, food):
    require(food['fresh_eaten'] + food['salted_eaten'] == food['fish_eaten'] and
            food['fish_eaten'] + food['livestock_eaten'] == food['food_eaten'] <= n['eaten'] and
            min(food[k] for k in ('fresh_eaten','salted_eaten','livestock_eaten')) >= 0,
            'diet conversion')
    return n['eaten'] - food['food_eaten']


DIET_TOTALS = ('fresh_eaten','salted_eaten','fish_eaten','livestock_eaten','food_eaten',
               'fish_lost','livestock_lost','salt_used','workers','worked_seconds')


def diet_archive(batch, window):
    """Optional on pre-archive revisions. Never add these receipts to food stocks."""
    if 'diet' not in batch['Facts']:
        return False
    receipts = batch['Facts']['diet']
    require(len(receipts) == len(window) and {r['Subject'] for r in receipts} == window.keys(),
            'diet archive scope')
    for receipt in receipts:
        site = receipt['Subject']
        require((receipt['Topic'],receipt['Basis']) == ('non_grain_meals',batch['Id']) and
                all(receipt['Numbers'][k] == window[site]['diet_'+k] for k in DIET_TOTALS),
                'diet archive '+site)
    return True


def diet_lots(day, old, d, site):
    """Retire old lots first, expire at dusk and admit production after service."""
    life = 2 if 5 <= int(closed_date(day)[5:7]) <= 8 else 3
    require(d['life'] == life, 'diet shelf life '+site)
    for kind, used, made in [('fresh',d['fresh_eaten']+d['salt_used'],d['landed_fish']),
                             ('salted',d['salted_eaten'],d['salt_used']),
                             ('meat',d['livestock_eaten'],d['dressed'])]:
        lots, expired = {}, 0
        for key in sorted(k for k in old if k.startswith(kind+'/')):
            left = max(0, old[key]-used)
            used = max(0, used-old[key])
            if day-int(key.split('/')[1]) >= (30 if kind=='salted' else life):
                expired += left
            elif left:
                lots[key] = left
        if made:
            lots[f'{kind}/{day:010d}'] = made
        require(used == 0 and expired == d[kind+'_lost'] and sum(lots.values()) == d[kind]
                and lots == {k:v for k,v in d.items() if k.startswith(kind+'/')},
                'diet lot '+site+'/'+kind)
    for task, done in [('cure',d['salt_used']),('dress',d['dressed'])]:
        spent = d[task+'_opening']+d[task+'_worked']
        require(0 <= spent <= SHIFT and int(spent == SHIFT) == done and
                0 <= done <= d[task+'_workers'] <= 1, 'diet shift '+site)


def diet(row, old, site, n, window):
    d = Counter(row['frame']['diet/'+site]['Numbers'])
    current = row['accounts'][site]
    stock = current['SectorStock']
    require(d['live'] >= d['reserve'] >= 0 and d['fresh'] + d['salted'] == stock.get('fish',0)
            and d['live'] + d['meat'] == stock.get('livestock',0)
            and d['fish_lost'] == d['fresh_lost']+d['salted_lost'] and d['livestock_lost'] == d['meat_lost'], 'diet inventory '+site)
    if not old:
        return 0
    meal = grain_eaten(n,d)
    a = old['accounts'][site]
    old_food = old['frame']['diet/'+site]['Numbers']
    require(d['fresh_eaten'] <= old_food['fresh'] and d['salted_eaten'] <= old_food['salted']
            and d['livestock_eaten'] <= old_food['meat']
            and current['IndustryFoodProduced'] - a['IndustryFoodProduced'] == d['food_eaten'],
            'diet early or duplicate issue '+site)
    made = {}
    if row['batch']:
        unit = row['batch']['Industry'][site]
        require(unit['FoodDelivered'] == 0 and not any(unit['SectorUsed'].get(k) for k in FOODS),
                'diet duplicate conversion '+site)
        made = unit['SectorProduced']
    for k in FOODS:
        loss = d[k+'_eaten']+d[k+'_lost']+d[k+'_used']
        require(d['opening_'+k] == a['SectorStock'].get(k,0) and d['landed_'+k] == made.get(k,0)
                and d['closing_'+k] == stock.get(k,0) == d['opening_'+k]+d['landed_'+k]-loss
                and 0 <= loss <= d['opening_'+k], 'diet '+site+'/'+k)
    require(d['workers'] == n['diet_workers'] == d['dress_workers']+d['cure_workers'] and
            d['stopped_seconds'] == d['workers']*n.get('weather_industry_lost',0) and
            0 <= d['worked_seconds'] == d['dress_worked']+d['cure_worked'] <=
            SHIFT*d['workers']-d['stopped_seconds'], 'diet work '+site)
    diet_lots(row['day'], old_food, d, site)
    for k in DIET_TOTALS:
        window['diet_'+k] += d[k]
        require(window['diet_'+k] == d['month_'+k] and d[k] >= 0, 'diet window '+site+'/'+k)
    window['grain_eaten'] += meal
    return meal


def resources(row, prior, regions, window):
    sources = dict(entries(row, 'resource/'))
    require(sources.keys() == {k for k,spec in regions.items() if spec['Numbers'].get('sector_enabled')},
            'resource sites')
    for site, source in sources.items():
        n = Counter(source['Numbers'])
        old = Counter(prior['frame']['resource/'+site]['Numbers']) if prior else Counter()
        require(n['day'] == row['day'] and n['elapsed'] == row['day']*86400 and
                n['feed_opening']+n['feed_grown'] == n['feed_used']+n['feed_remaining'] and
                n['feed_remaining'] >= 0, 'resource feed '+site)
        for k in RESOURCES:
            cap, opening = n['capacity/'+k], n['opening/'+k]
            ready, grown, taken = n['standing/'+k], n['renewed/'+k], n['taken/'+k]
            lost = n['livestock_lost'] if k == 'livestock' else 0
            require(0 <= ready <= cap == regions[site]['Numbers'].get('ecology/'+k,0)
                    and 0 <= opening <= cap and min(grown,taken,lost) >= 0
                    and ready+taken+lost == opening+grown and (k != 'ore' or grown == 0),
                    'resource stock '+site+'/'+k)
            if prior:
                amount = row['batch']['Industry'][site]['SectorProduced'].get(k,0) if row['batch'] else 0
                reserve = 0 if k in ('ore','salt') else 1
                require(opening == old['opening/'+k] and taken-old['taken/'+k] == amount and
                        grown >= old['renewed/'+k] and 0 <= amount <= n['offer/'+k] <=
                        max(0,old['standing/'+k]-reserve), 'resource extraction '+site+'/'+k)
                window[site]['taken/'+k] += amount


def building_stock(row, prior, header):
    families = ('housing','granary','public_service','waterworks')
    expected = {site+'/'+k for site in header['regions'] for k in families} if header['whole'] else set()
    require(row['assets'].keys() == expected, 'asset coverage')
    if header['whole']:
        for site in header['regions']:
            require(row['accounts']['repair_escrow:'+site]['Location'] == site, 'repair escrow '+site)
    for key, a in row['assets'].items():
        site, family = key.split('/')
        spec = header['regions'][site]['Numbers']
        prefix = 'asset/'+family+'/'
        require((a['Region'],a['Family']) == (site,family) and
                a['Basis'] == header['regions'][site]['Text'][prefix+'basis'] and
                a['Opening'] == spec[prefix+'opening'] and
                a['CapacityPerUnit'] == spec[prefix+'capacity_per_unit'] and
                a['DamagedCapacityBp'] == spec[prefix+'damaged_capacity_bp'] and
                a['Opening']+a['NewCompleted'] == sum(a[k] for k in
                    ('Sound','Damaged','Destroyed','Repairing','Rebuilding')) and
                a['UsableCapacity'] == a['Sound']*a['CapacityPerUnit'] +
                a['Damaged']*a['CapacityPerUnit']*a['DamagedCapacityBp']//10000 and
                min(v for v in a.values() if isinstance(v,int)) >= 0, 'asset stock '+key)
        if prior:
            require(all(a[k] >= prior['assets'][key][k] for k in
                        ('NewCompleted','RepairsCompleted','RebuildsCompleted')), 'asset history '+key)


@lru_cache(maxsize=8192)
def maturity(months, birth=0, band=0, arrival=0):
    """Independent Gregorian anniversary with month-end clipping."""
    require(1 <= months <= 1200 and sum(x > 0 for x in (birth,band,arrival)) == 1
            and min(birth,band,arrival) >= 0 and band <= months, 'age basis')
    epoch = date(1627,1,1)

    def shift(d, offset):
        y,m = divmod(d.year*12 + d.month - 1 + offset, 12)
        return date(y,m+1,min(d.day,monthrange(y,m+1)[1]))

    def anniversary(d):
        return (shift(d,months)-epoch).days+1

    if band:
        start = shift(epoch,band-1-months)
        return anniversary(start), anniversary(shift(start,1)-timedelta(days=1))
    due = anniversary(epoch+timedelta(days=(birth or arrival)-1))
    return (due if birth else arrival+1), due


def nutrition(n, population, adults=None):
    total = adult = debt = light = full = 0
    for k, v in n.items():
        if not k.startswith('nutrition/'):
            continue
        tag = k.split('/')[1]
        require(len(tag) == 6 and tag[0] in 'acf' and tag[1:].isdigit() and v > 0, 'nutrition group')
        load = int(tag[1:])
        require(load <= 30000, 'nutrition load')
        total += v
        debt += v*load
        if tag[0] != 'c':
            adult += v
            penalty = max(0,load-1000)
            light += v*(29000-penalty)
            full += v*max(0,29000-penalty*(1 if tag[0]=='f' else 2))
    require(total == population == n['nutrition_people'] and adult == n['nutrition_adults']
            and (adults is None or adult == adults) and debt == n['nutrition_debt_total'],
            'nutrition census')
    return light//29000, full//29000


def living_census(row, prior, regions, fractions):
    day = row['day']
    require(row['census'].keys() == regions.keys() and row['ages'].keys() <= regions.keys(), 'age scope')
    debt_in, debt_out, transferred = Counter(), Counter(), Counter()
    party = Counter()
    for k, flow in itertools.chain(row['pending'].items(),row['arrivals'].items()):
        if flow['Kind'] == 'migration':
            party[row['frame']['freight/'+k]['Text']['passage_lead']] += flow['People']
    for k, flow in itertools.chain(row['pending'].items(),row['arrivals'].items()):
        if flow['Kind'] != 'migration':
            continue
        n = row['frame']['freight/'+k]['Numbers']
        nutrition(n,flow['People'])
        lead = row['frame']['freight/'+k]['Text']['passage_lead']
        require(n['passage_stock'] == flow['Grain'] and
                n['passage_private_stock'] + flow['Grain'] + flow['People'] == flow['Load'] and
                n['passage_packed'] + n['passage_private_packed'] == flow['Load'] - flow['People'] +
                n.get('passage_issued',0), 'journey load')
        if k == lead:
            spec = regions[flow['Origin']]
            unit = 30 * spec['People']
            due,rem = divmod((day-n['sent_day'])*party[k]*spec['NeedPerMonth'], unit)
            require(due == n.get('passage_need_total',0) ==
                    n.get('passage_eaten_total',0)+n.get('passage_gap_total',0) and
                    rem == n.get('passage_carry',0), 'journey party rate')
            if k in row['arrivals']:
                host = flow['Destination']
                total = fractions[host] + Fraction(rem * 30 * regions[host]['People'], unit)
                points = int(total)
                transferred[host] += points
                fractions[host] = total - points
        if n['sent_day'] == day:
            debt_out[flow['Origin']] += n['nutrition_debt_total']
        else:
            old = prior['frame']['freight/'+k]['Numbers']
            a, b = Counter(n), Counter(old)
            require(a['nutrition_adults'] == b['nutrition_adults'] + a['passage_matured_today'] and
                    a['passage_debt_before'] == b['nutrition_debt_total'] and
                    a['nutrition_debt_total'] + a['passage_recovered'] ==
                    a['passage_initial_debt'] + a['passage_added'] and
                    (a['passage_recovered'] == b['passage_recovered'] or
                     row['frame']['freight/'+lead]['Numbers']['passage_eaten'] > 0) and
                    (a['passage_added'] == b['passage_added'] or a['passage_sole'] == 1),
                    'nutrition transit')
        if k in row['arrivals']:
            debt_in[flow['Destination']] += n['nutrition_debt_total']
    for site, spec in regions.items():
        census = row['census'][site]
        due = Counter()
        for count,birth,band,arrival,months,first,last,period in row['ages'].get(site,()):
            require(count > 0 and birth <= day and arrival <= day and last > day
                    and months == spec['Numbers']['maturity_months'] and
                    (first,last) == maturity(months,birth,band,arrival) and period == (last+29)//30,
                    'age window '+site)
            due[last] += count
        require(sum(due.values()) == census['dependents'] and census['people'] == row['accounts'][site]['People'],
                'age count '+site)
        if not prior:
            continue
        n = Counter(row['frame']['local/'+site]['Numbers'])
        old = Counter(prior['frame']['local/'+site]['Numbers'])
        vital = Counter(row['frame']['vital/'+site]['Numbers'])
        adults = n['opened_people']-vital['dependents']
        now_due = sum(c[0] for c in prior['ages'].get(site,()) if c[6] == day)
        require(vital['next_maturity'] == min(due,default=0) and
                vital['dependents'] == prior['census'][site]['dependents'] and
                max(0,now_due-vital['dependent_deaths']) <= vital['matured'] <= now_due, 'age event '+site)
        require(n['passage_in_points'] == transferred[site], 'unbacked arrival carry')
        nutrition(n,census['people'],census['people']-census['dependents'])
        fit = nutrition(old,n['opened_people'],adults) if day > 1 else (adults,adults)
        require(fit == (n['house_light_fit'],n['house_full_fit']), 'nutrition work '+site)
        require(n['ration_away'] == old['crew_away'] and n['nutrition_posted'] == 1 and
                (n['nutrition_covered'],n['nutrition_fraction']) ==
                divmod((n['opened_people']-old['crew_away'])*n['eaten'],max(1,n['need'])) and
                n['nutrition_open_debt'] == old['nutrition_debt_total'] and
                (n['nutrition_debt_in'],n['nutrition_debt_out']) == (debt_in[site],debt_out[site]) and
                n['nutrition_debt_total'] == n['nutrition_after_meal']-vital['nutrition_debt_removed']
                    +debt_in[site]-debt_out[site], 'nutrition balance '+site)


@lru_cache(maxsize=512)
def harvest_close(period, seasons):
    for candidate in range(period, period+14):
        if season_window(candidate)['season'] in seasons:
            return candidate*30
    raise ValueError('missing harvest window')


def check_reserve(row, site, market, stock, future):
    # `stock` is the morning meal reservation. Both offer ceilings in
    # the sealed book have already paid for today's shipments. A sale
    # counted on arrival at the other end is too late for this comparison.
    dispatch = 0
    for route, order in entries(row, 'granary/order/'):
        t, n = order['Text'], order['Numbers']
        if t.get('seller') != site or n.get('dispatched_day') != row['day']:
            continue
        cargo = row['pending'].get(t.get('goods'))
        require(cargo and cargo['Origin'] == site and cargo['Grain'] == n['grain'] and n['grain'] > 0,
                'grain dispatch '+route)
        dispatch += cargo['Grain']
    require(market['crop_reserve'] == max(market['reserve'], future) and
            0 <= market['sale'] <= max(0, stock - market['reserve']) - dispatch and
            market['routine_sale'] == min(market['sale'], max(0, stock - future - dispatch)),
            'harvest reserve '+site)


def kitchen(row, prior, site, spec, counts):
    """Only a preceding closed review can affect the current common meal."""
    day, frame = row['day'], row['frame']
    name = 'kitchen/'+site
    now, before = frame.get(name), prior['frame'].get(name)
    local = Counter(frame['local/'+site]['Numbers'])
    limit = 0
    observed = Counter()
    if before:
        earlier = before['Numbers']
        require(earlier['starts']<=day<=earlier['through'], 'kitchen window '+site)
        limit = earlier['limit_bp'] if day<earlier['crop_cut'] else 0
        observed = Counter(earlier)
        if local['need']:
            observed.update(meals=1,empty_days=int(not local['eaten']),
                            missed=local['need']-local['eaten'],deferred=local['paced_grain'])
    if day != local['review_day']:
        require(bool(now)==bool(before) and (not now or
                (now['Text']==before['Text'] and Counter(now['Numbers'])==observed)),
                'retrospective household change '+site)
        return limit
    account = row['accounts'][site]
    people = account['People']
    grain = account['Grain']
    cut = local['harvest_cut']
    review = frame['review/'+site]['Numbers']
    rate, scale = people*spec['NeedPerMonth'], 30*spec['People']
    def due(d):
        return (rate*(d-day)+local['meal_carry'])//scale
    def possible(after):
        # Rebuild each meal separately. Disallowed whole units cannot
        # be banked and the final meal cannot be reduced voluntarily.
        if after>=cut-1 or rate<=scale:
            return 0
        stock, kept = grain, 0
        fraction = local['pace_carry'] if local['pace_until']==cut else 0
        cap = 2000 if local['house_care_gap'] else 3333
        for on in range(day+1,cut):
            need = due(on)-due(on-1)
            outstanding = due(cut)-due(on-1)
            if stock<need or outstanding<=stock:
                break
            bp = min(cap,(outstanding-stock)*10000//outstanding) if on>after else 0
            units, fraction = divmod(need*bp+(fraction if bp else 0),10000)
            held = min(need-1,units)
            kept += held
            stock -= need-held
        return kept
    demand = due(cut)
    current, wait = possible(day), possible(review['through'])
    cured = frame['diet/'+site]['Numbers']['salted']
    expected = (people and grain and local.get('house_present_light',local['house_light_fit']) and
                (current or cured) and demand-grain>wait and cut>day and
                not account.get('relief_grain') and not local['garden_after_ration'])
    require(bool(now)==bool(expected), 'missing or unsupported household review '+site)
    if now:
        t,n = now['Text'],now['Numbers']
        seat = 'member/'+site+'/keeper/1'
        keeper = frame[seat]
        member = Counter(keeper['Numbers'])
        strain = min(4,local['house_debt_milli']//1000)
        losses = int(member['last_short']>member['last_deferred'])
        goal = max(1,local['review_requirement'])
        windows = (demand-grain+goal-1)//goal
        scores = dict(eat=2+strain+losses-member['risk_basis']+min(1,local['house_care_gap'])+member['care_basis'],
                      stretch=1+min(3,windows))
        outcome = min(scores,key=lambda k:(-scores[k],k))
        ceiling = (2000 if local['house_care_gap'] else 3333) if outcome=='stretch' else 0
        require(t['choice']==outcome and t['seat']==seat and t['actor']==keeper['Text']['id'] and t['intent']
                and t['source']=='review/'+site and n['known_day']==day and n['starts']==day+1 and
                n['through']==review['through'] and n['crop_cut']==cut and n['gap']==demand-grain and
                n['available']==grain and n['limit_bp']==ceiling and
                n['wait_capacity']==wait and n['current_capacity']==current and
                all(n['score:'+k]==v for k,v in scores.items()) and (not before or
                    (member['last_short'],member['last_deferred'])==(observed['missed'],observed['deferred'])),
                'household keeper decision '+site)
        counts['kitchen_'+outcome] += 1
    return limit


def pacing(n, old, day, cut, future, limit, adaptive=False):
    if not limit and not adaptive:
        require('paced_grain' not in n, 'ration plan not requested')
        return
    normal, stock = n['pace_forecast']-future, n['pace_stock']
    gap = max(0,future+normal-stock)
    active = (gap>0 and day<cut and not n['relief_after_ration'] and
              not n['garden_after_ration'] and stock>0 and stock>=normal)
    rate = min(limit,gap*10000//(future+normal)) if active else 0
    previous = old['pace_carry'] if rate and old['pace_until']==cut else 0
    units,fraction = divmod(previous+normal*rate,10000)
    held = min(units,max(0,n['need']-1))
    require(0<=normal<=n['need'] and 0<=stock<=n['opening_grain'] and
            (n['pace_source_day'],n['pace_until'],n['pace_gap'],n['pace_eligible'])==
            (day-1,cut,gap,min(normal,stock)) and
            (n['pace_rate_bp'],n['pace_prior'],n['pace_carry'])==(rate,previous,fraction) and
            n['paced_total']==old['paced_total']+held and
            n['paced_grain']==held and n['grain_after_ration']==stock-min(normal,stock)+held and
            (not held or 0<n['eaten']==n['need']-held), 'ration plan')


def horizon(row, prior, site, spec, carry, fixed, limit=0, adaptive=False):
    day = row['day']
    n = Counter(row['frame']['local/'+site]['Numbers'])
    old = Counter(prior['frame']['local/'+site]['Numbers'])
    unit = spec['People']*30
    daily = n['opened_people']*spec['NeedPerMonth']
    # Only today's issue excludes absent hands. The crop forecast uses
    # the full census. A returned fraction joins the next noon issue once.
    present = daily-old['crew_away']*spec['NeedPerMonth']
    need,carry[site] = divmod(present+carry[site]+old['passage_in_points'],unit)
    require(n['need'] == need, 'ration carry '+site)
    market = Counter(row['frame']['granary/'+site]['Numbers'])
    if fixed:
        require('harvest_cut' not in n and 'advance_warning' not in n and
                'crop_reserve' not in market and not n['house_future_pressure'], 'unexpected forecast')
        return
    cut = harvest_close((day+29)//30,tuple(spec['HarvestMonths']))
    remaining = cut-day
    supply = n['grain_after_ration']+n['relief_after_ration']+n['garden_after_ration']
    future = (daily*remaining+carry[site])//unit
    pacing(n,old,day,cut,future,limit,adaptive)
    covered = min(remaining, ((supply+1)*unit-1-carry[site])//daily) if daily else remaining
    warning = future > supply and covered < 60-day%30
    require((n['harvest_cut'],n['harvest_meals'],n['meal_carry'],n['harvest_need'],
             n['harvest_gap'],n['emergency_days'],n['advance_warning']) ==
            (cut,remaining,carry[site],future,max(0,future-supply),covered,int(warning)),
            'harvest forecast '+site)
    check_reserve(row, site, market, n['grain_after_ration'], future)
    early = old['advance_warning'] and 0 < n['opening_grain'] <= old['grain_after_ration']
    # Search is chosen before unused treatment offers release labour.
    free = min(n['house_care_pool']-n['house_care_offered'], n['house_full_limit'])
    require(n['house_future_pressure'] == int(early) and
            n['house_seek_move']<=int(free>0) and (not early or n['house_seek_move']==int(free>0)),
            'early search '+site)


def work(n, window, name):
    """Daily labour against the cumulative household and production windows."""
    elapsed = (n['day'] - 1) % 30 + 1
    require(n['house_month_days'] == n['prod_days'] == elapsed, 'work window ' + name)
    for field, counter in [('house_work_cap','house_work_days'), ('canal_today','canal_workers'),
                           ('initiative_workers','house_initiative_days'), ('kin_today','kin_days'), ('service_today','service_days'), ('prod_farm','prod_farm_days'),
                           ('prod_industry','prod_industry_days'), ('prod_work_today','prod_work_days'),
                           ('prod_candidate','prod_candidate_days'), ('prod_held_today','prod_held_days')]:
        amount = n.get(field, 0) if field in ('canal_today', 'service_today', 'kin_today', 'initiative_workers') else n[field]
        window[counter] += amount
        require(amount >= 0 and window[counter] == n.get(counter, 0), 'work ' + name + '/' + field)
    require(n.get('public_today', 0) >= n.get('project_today', 0) >= 0 and
            n['prod_industry'] == n['prod_work_today'] + n['prod_candidate'] + n['prod_held_today'],
            'work overlap ' + name)
    prep = n['prod_land_days'] + n['prod_establish_days']
    today = prep - window['prep']
    window['prep'] = prep
    duty = n.get('public_today', 0) + n.get('service_today', 0)
    window['prod_public_days'] += duty
    require(window['prod_public_days'] == n['prod_public_days'], 'work service '+name)
    room = n['house_work_cap'] - n.get('canal_today', 0) - duty
    window['net'] += room
    weather = n.get('weather_farm_lost',0), n.get('weather_industry_lost',0)
    require(0 <= min(weather) <= max(weather) <= SHIFT, 'weather time '+name)
    window['field_seconds'] += (today+n['prod_farm'])*(SHIFT-weather[0])
    window['industry_seconds'] += n['prod_industry']*(SHIFT-weather[1])
    window['missed_meals'] += int(n['need']>0 and not n['eaten'])
    away, due = n.get('ration_away',0), n.get('ration_away_need',0)
    window['unfed_milli_days'] += (n['opened_people']-away)*1000*(n['need']-n['eaten'])//max(1,n['need'])
    window['unfed_milli_days'] += away*1000*(due-n.get('ration_away_served',0))//max(1,due)
    require((window['missed_meals'],window['unfed_milli_days']) ==
            (n['house_missed_days'],n['house_unfed_milli_days']), 'unfed '+name)
    private = sum(n.get(k, 0) for k in ('diet_workers', 'initiative_workers', 'moving_today', 'tender_workers', 'garden_workers', 'warning_today', 'carrier_workers'))
    require(today == n['prod_prep'] >= 0 and today+n['prod_farm']+n['prod_industry']+private <= room and
            n['prod_net_days'] == window['net'], 'work over capacity ' + name)


def local_accounts(r, prior, regions, window):
    local = {k[6:]: v['Numbers'] for k, v in r['frame'].items() if k.startswith('local/')}
    require(set(local) == set(regions), 'missing or unexpected local region')
    require(r['frame']['clock']['Numbers'].get('day', 0) == r['day'], 'day clock')
    meals = 0
    for name, n in local.items():
        a = r['accounts'][name]
        require((n['closed_people'], n['closing_grain']) == (a['People'], a['Grain']),
                'local close ' + name)
        meals += diet(r, prior, name, n, window[name])
        if prior:
            p = prior['accounts'][name]
            require(n['day'] == r['day'] and 0 <= n['eaten'] <= n['need'] and
                    (n['opened_people'], n['opening_grain']) == (p['People'], p['Grain']),
                    'missing or changed prior balance ' + name)
            if 'kin_today' in n or 'kin/'+name in r['frame']:
                kin_work(n, r['frame']['kin/'+name]['Numbers'], name)
            work(n, window[name], name)
            for k in ('births', 'deaths', 'need', 'eaten', 'water_need', 'water_used', 'water_arrived',
                      'water_shortfall', 'basin_recharge'):
                window[name][k] += n[k]
            if r['batch']:
                batch = r['batch']['Regions'][name]
                require(n['prod_industry_posted'] == r['batch']['Industry'][name]['WorkersUsed'] and
                        n['prod_grain_posted'] == batch['Produced'], 'production '+name)
                require((window[name]['births'], window[name]['deaths']) ==
                        (batch['Births'], batch['Deaths']), 'vital month mismatch '+name)
                require((window[name]['eaten'], window[name]['need']) ==
                        (batch['Consumed'], batch['Need']), 'daily to month mismatch ' + name)
    return meals


def time_mark(day):
    return dict(day=day, date=closed_date(day), civil_year=int(closed_date(day)[:4]),
                period=(day+29)//30, closed_periods=day//30)


def update_recovery(row, site, n, active, periods):
    """Observe zero-capacity spells, separating same-day deliveries from earlier support."""
    if n['opened_people'] <= 0:
        if site in active:
            active.pop(site)['population_exit'] = row['day']
        return
    if n['house_work_cap'] == 0 and site not in active:
        active[site] = dict(site=site, start=row['day'], start_date=row['date'], recovered=None,
                            first_fit=n['house_full_fit'], arrivals=[])
        periods.append(active[site])
    if site in active and n['house_work_cap'] > 0:
        active.pop(site).update(recovered=row['day'], recovered_date=row['date'],
                                restored_capacity=n['house_work_cap'])


def observe_day(row, totals, yearly, active, spells):
    results = Counter()
    groups = {k:[] for k in ('warning','early_search','seeking','missed','zero_fit','zero_work')}
    for site, record in entries(row,'local/'):
        n = Counter(record['Numbers'])
        d = Counter(row['frame']['diet/'+site]['Numbers'])
        gap = n['need'] - n['eaten']
        missing = n['opened_people']*1000*gap//max(1,n['need'])
        tags = dict(warning=n['advance_warning'], early_search=n['house_future_pressure'] and n['house_seek_move'],
                    seeking=n['house_seek_move'], missed=n['need'] > 0 and not n['eaten'],
                    zero_fit=n['opened_people'] and not n['house_full_fit'],
                    zero_work=n['opened_people'] and not n['house_work_cap'])
        for name,yes in tags.items():
            if yes:
                groups[name].append(site)
            totals[site][name+'_days'] += int(bool(yes))
            yearly[site][name+'_days'] += int(bool(yes))
        h = Counter(row['frame']['health/'+site]['Numbers'])
        measures = dict(waiting_days=h['waiting_open'], light_days=h['light_open'],
                        household_care=h['household'], public_care=h['public'],
                        completed_courses=h['completed'], rest_releases=h['rested'],
                        mutual_shifts=n['mutual_today'],
                        extra_office_seconds=row['frame']['administration/'+site]['Numbers'].get('extra_person_seconds',0),
                        person_days=n['opened_people'], births=n['births'], deaths=n['deaths'], need=n['need'], eaten=n['eaten'], shortage=gap,
                        grain_eaten=n['eaten']-d['food_eaten'], fish_eaten=d['fish_eaten'],
                        livestock_eaten=d['livestock_eaten'], unfed_milli_days=missing,
                        fish_lost=d['fish_lost'], livestock_lost=d['livestock_lost'], salt_used=d['salt_used'],
                        field_seconds=(n['prod_prep']+n['prod_farm'])*(SHIFT-n['weather_farm_lost']),
                        industry_seconds=n['prod_industry']*(SHIFT-n['weather_industry_lost']),
                        diet_seconds=d['worked_seconds'], work_days=n['house_work_cap'],
                        net_days=n['house_work_cap']-n['public_today']-n['service_today']-n['canal_today'],
                        full_fit_days=n['house_full_fit'], matured=row['frame']['vital/'+site]['Numbers'].get('matured',0),
                        grain_produced=n['prod_grain_posted'] if row['batch'] else 0)
        totals[site].update(measures)
        yearly[site].update(measures)
        results.update(measures)
        update_recovery(row,site,n,active,spells)
    # Roster decisions predate all closing arrivals on the recovery day.
    for ticket,p in row['arrivals'].items():
        dst = row['accounts'][p['Destination']]['Location']
        src = row['accounts'][p['Origin']]['Location']
        if dst in active and src != dst and (p['People'] or p['Grain'] or p['Kind'] == 'relief'):
            active[dst]['arrivals'].append(dict(**time_mark(row['day']), origin=src, destination=dst, ticket=ticket, kind=p['Kind'],
                people=p['People'], grain=p['Grain'], relief_silver=p['Silver'] if p['Kind']=='relief' else 0))
    return dict(**time_mark(row['day']), **results, **groups)


def spread(values):
    return dict(n=len(values), minimum=min(values), median=statistics.median(values),
                maximum=max(values))


def sample(r, regions, actual, water_amount, pending, aid):
    local = {}
    for name in regions:
        a = r['accounts'][name]
        n = r['frame']['local/'+name]['Numbers']
        d = r['frame']['diet/'+name]['Numbers']
        local[name] = dict(people=a['People'], grain=a['Grain'], silver=a['Silver'],
                           relief_silver=a['relief_silver'], relief_grain=a['relief_grain'],
                           **{k:aid[name][k] for k in AID},
                           produced=a['Produced'], consumed=a['Consumed'],
                           grain_produced=a['Produced']-a['IndustryFoodProduced'],
                           physical_rations=a['Grain']+a['relief_grain']+d['fresh']+d['salted']+d['meat'],
                           fresh=d['fresh'], salted=d['salted'], meat=d['meat'],
                           nutrition_debt=n.get('nutrition_debt_total'), full_fit=n.get('house_full_fit'),
                           work_cap=n.get('house_work_cap'), warning=n.get('advance_warning'),
                           seeking=n.get('house_seek_move'), dependents=r['census'][name]['dependents'],
                           gap=n['need'] - n['eaten'] if r['day'] else None,
                           ice=n.get('frozen_water'), recharge=n.get('basin_recharge'),
                           water_used=n.get('water_used'), shortfall=n.get('water_shortfall'))
    distribution = {k: spread([x[k] for x in local.values()]) for k in ('people','grain','silver')}
    return dict(**time_mark(r['day']), totals=actual, water=water_amount,
                asset_capacity={k:a['UsableCapacity'] for k,a in r['assets'].items()},
                in_transit={k: sum(p[k] for p in pending.values()) for k in CARGO},
                regions=local, distribution=distribution,
                grain_per_person=actual['Grain']/actual['People'] if actual['People'] else None)


LIMITS = [
    'Waiting_days and light_days count restricted adults at dawn. Household_care and '
    'public_care count attended patient shifts. Full courses and rest releases are distinct. '
    'Health transfers aggregate anonymous cases and prior service, without identifying patients. '
    'Mutual shifts are included in public work. Extra office seconds occupy separate desks. '
    'A compact review is neither a shipment nor proof of a livelihood effect.',
    'Regional physical_rations at close combine ordinary and dedicated relief grain, fresh and '
    'salted fish and dressed meat. Excludes live herds, private wallets and pending arrivals. '
    'Consumed and Produced include non-grain meals. Grain_eaten and grain_produced exclude them.',
    'Unfed_milli_days estimates unmet regional demand in thousandths of person-days. Missed '
    'means no meal despite demand. Zero_fit means no full-shift adults. Zero_work means '
    'household capacity after teaching and kin tasks is zero in a populated region. Net_days '
    'also deduct public, service and canal duties. Field and industry seconds are weather-adjusted '
    'scheduled person-seconds. Diet seconds count work actually performed.',
    'Early_search combines prior-day food warning pressure and a migration search, not movement. '
    'Recovery means positive household capacity resumed. Earlier inbound tickets during the spell '
    'document timing only. Population exit does not count as recovery. Unfinished spells remain open.',
    'Civil_years sum observed days only. Period is the current 30-day business period. '
    'Closed_periods counts completed periods. D0 is the opening, D1 the first day close.',
    'Synthetic aggregate geography and 30-day accounting periods. The midpoint year '
    'determines the seasonal window. A second winter period completes the same window. '
    'Payment and shipment years use actual daily dates. No independent historical holdout.',
    'Regional distributions use regional accounts only. Treasury, private, locked and transit '
    'quantities enter world totals. No household panel or proofs of individual identity.',
    'Exact stock checks depend on reported births, deaths, industry, meals, provisions and '
    'cumulative water fluxes. They do not verify input truth or the models of yield and weather.',
    'Relief totals distinguish cash receipts, signed silver, refunds, grain delivered and '
    'grain issued. Without the dedicated ledger only cash receipts are identifiable. '
    'The order and escrow measures are silver, distinct from the physical grain amounts.',
    'Working cuts are sparse by location for people, grain, silver and cloth. Closed ledgers '
    'add locked balances, cotton, bast, yarn and daily freight. Account release checks count '
    'kits handed to warehouses through consumption. Public store contents need separate receipts.',
    'Route times assume the specified open calendars. Checks cover bag custody, Known and '
    'receipt dates. Relay totals reconcile transport reservations and locally observed passage. Missing prefixes are unobserved.',
    'A cross-year candidate indexes two paid sales of a common good, A to B then B to C. '
    'The second departs in a later Gregorian year than the first payment. Each ticket and '
    'ordered triplet appears at most once. No proof the same goods moved on.',
    'A matched payment proves a return transfer only. No isolated forward or return-channel '
    'cut, proof of feedback on later choice, third-party crowding out or W01–W12 certification.'
]


def audit(records, days, key=None):
    if __package__:
        from .v5_relays import RelayAudit
    else:
        from v5_relays import RelayAudit
    relays = RelayAudit()
    samples, returns, months = [], [], []
    daily, spells, zero, annual = [], [], {}, {}
    kinds, prefixes = Counter(), Counter()
    old, previous, seen, trades = {}, None, set(), {}
    active = []
    meal_carry, passage_fractions = Counter(), Counter()
    mail = {}
    counts, posted, received, funding = Counter(introduced_orders=0, appointment_shifts=0), set(), {}, {}
    records = iter(records)
    for day in range(days+1):
        try:
            r = next(records)
            require(r['day'] == day, 'missing prior record or out of order')
            if day == 0:
                check_opening(r, key)
                grain = opening_grain(r, key)
                h = r['header']
                options = r['options']
                expected = stocks(r, old)
                aid = {site: Counter() for site in h['regions']}
                totals = {site: Counter() for site in h['regions']}
                require(not any(a[k] for a in r['accounts'].values() for k in
                        ('relief_silver','relief_grain','relief_total','relief_today')), 'opening relief')
            require(r['date'] == closed_date(day), 'Gregorian date')
            prefixes.update(set(k.partition('/')[0] for k in r['frame']))
            if day % 30 == 1 or day == 0:
                window = {name: Counter() for name in h['regions']}
            meals = local_accounts(r, previous, h['regions'], window)
            water_amount = water(r, previous, h)
            clothing(r,previous,h['regions'],counts,h['whole'])
            soil_stocks(r, previous, h['regions'])
            resources(r, previous, h['regions'], window)
            building_stock(r, previous, h)
            living_census(r, previous, h['regions'], passage_fractions)
            if previous:
                for _, crew in entries(previous, 'outstation/'):
                    meal_carry[crew['Text']['origin']] += crew['Numbers'].get('returned_fraction',0)
                for site,spec in h['regions'].items():
                    limit = options['Parameters'].get('v5/grain/pacing',{}).get('Numbers',{}).get('max_defer_bp',0)
                    adaptive = h.get('householdReviews',False)
                    if adaptive:
                        require(not h['fixedReserve'] and 'v5/grain/pacing' not in options['Parameters'],
                                'contradictory household policy')
                        limit = kitchen(r, previous, site, spec, counts)
                    horizon(r, previous, site, spec, meal_carry, h['fixedReserve'], limit, adaptive)
            cutoff = day > 0 and day % 30 == 0
            require((r['batch'] is not None) == cutoff, 'missing or misplaced batch')
            if day % 30 == 1:
                offers_at_open = counts['new_offers']
            if previous:
                personal = options['Parameters'].get('v5/autonomy',{}).get('Numbers',{}).get('enabled',1)!=0
                grain_factors(r, previous, counts, h['routes'], personal)
            holds, debits, credits = custody(r, day, counts)
            charges, refunds = service_accounts(r, previous, h['regions'], counts)
            debits.update(charges)
            credits.update(refunds)
            if previous:
                new = transit(r, previous, seen, h['routes'], posted, received)
                post(r, previous, h['routes'])
                counts['postal_receipts'] += len(r['arrivedMail'])
                contracts = contract_debits(r, new)
                counts['contract_silver'] += sum(contracts.values())
                orders = relief(r, previous, aid, h['reliefLedger'])
                contracts.update(debits)
                intraday(r, previous, contracts, orders)
                counts['intraday_cuts'] += len(r['cuts'])
                regional(r, previous, new, debits, credits, counts)
                duties(r, funding)
                treatment(r, previous)
                health(r, previous, h['regions'], counts)
                mutual(r, previous, h['regions'], counts)
                offices(r, previous, h['regions'], mail, counts)
                trace_payments(r, trades, returns)
                kinds.update(x['Kind'] for x in r['arrivals'].values())
                year = r['date'][:4]
                if year not in annual:
                    annual[year] = dict(first_day=day, regions={site:Counter() for site in h['regions']})
                annual[year]['last_day'] = day
                daily.append(observe_day(r, totals, annual[year]['regions'], zero, spells))
            old = r['pending']
            if cutoff:
                archived = diet_archive(r['batch'],window)
                require(archived, 'missing diet archive')
                months.append(dict(**time_mark(day), month=day//30, diet_archived=archived,
                                   season_window=season_window(day//30), regions=window,
                                   new_offers=counts['new_offers']-offers_at_open))
                # A month-end proposal may first take effect next month.
                active.extend(m for m in r['modifiers'] if m['Source'].startswith('panel/')
                              and m not in active)
            if day:
                advance(expected, r, meals)
            actual = stocks(r, old)
            actual.update(holds)
            for k in sorted(expected.keys() | actual.keys()):
                require(expected[k] == actual[k], f'{k} expected {expected[k]}, got {actual[k]}')
            if day in KEY_DAYS or cutoff or day == days:
                samples.append(sample(r, h['regions'], actual, water_amount, old, aid))
            relays.check(r, previous)
            previous = r
        except (ValueError, KeyError, TypeError, StopIteration) as exc:
            raise ValueError(f'day {day}: {str(exc) or "missing sample"}') from exc
    return dict(case=h['scenario'], relays=relays.summary(), whole=h['whole'], fixed_reserve=h['fixedReserve'], seed=options['Seed'], config=h['config'], options=options,
                templates=h['templates'], observed_modifiers=active, opening_grain=grain, **coverage(days),
                relief_ledger=h['reliefLedger'],
                relief_totals={k:sum(m[k] for m in aid.values()) for k in AID},
                daily=daily, regional_totals=totals, civil_years=annual, zero_work_spells=spells,
                region_names={k:v['Label'] for k,v in h['regions'].items()},
                frame_prefix_days=prefixes, samples=samples, settled=kinds, pending=len(old),
                unobserved_prefixes=sorted({'local','diet','resource','trade','due','canal','duty','treatment',
                                            'health','mutual','compact','administration','appointment_case','justice',
                                            'project','granary','post','freight','contract','contract_order','kin','soil'} - prefixes.keys()),
                returned=returns, delivered_awaiting_payment=list(trades), months=months,
                cross_year_trade_candidates=three_region_paths(returns, h['regions']),
                audit_counts=counts, limitations=LIMITS)


def comparisons(reports):
    versions = {(r['days'], r['identity']['core_sha256'], r['identity']['runner_sha256'],
                 r['identity'].get('yield_bp'), r['identity'].get('whole'), r['identity'].get('fixed_reserve'),
                 r['identity'].get('pace_bp'))
                for r in reports}
    require(len(versions) == 1, 'mixed versions or intervals')
    by_input = {(x['case'], x['seed']): x for x in reports}
    require(len(by_input) == len(reports), 'duplicate simulation input')
    contrasts = []
    for seed in sorted({x['seed'] for x in reports}):
        for case, control in [('pressure','normal'), ('buffer','pressure'), ('recovery','pressure')]:
            target, ref = by_input.get((case, seed)), by_input.get((control, seed))
            if not target or not ref:
                continue
            differences = []
            require(len(target['samples']) == len(ref['samples']), 'unaligned sample counts')
            for x, y in zip(target['samples'], ref['samples']):
                require(x['day'] == y['day'], 'unaligned cutoffs')
                pairs = {}
                for rid, a in x['regions'].items():
                    b = y['regions'][rid]
                    pairs[rid] = {k: a[k]-b[k] for k in a if a[k] is not None and b[k] is not None}
                differences.append(dict(**time_mark(x['day']), regions=pairs, water=x['water']-y['water']))
            changed = [d['day'] for d in differences if d['water'] or
                       any(any(row.values()) for row in d['regions'].values())]
            warnings = []
            if not changed:
                warnings.append('No measured difference at sampled cutoffs. Cannot credit a counterexample.')
            social = [d['day'] for d in differences if any(
                v for row in d['regions'].values() for k, v in row.items()
                if k in ('people', 'grain', 'produced', 'consumed', 'silver', 'gap'))]
            if not social:
                warnings.append('No observed regional livelihood divergence, even if physical inputs differ.')
            if case == 'recovery':
                # Withdrawal first affects operating period 14.
                if any(day <= 13*30 for day in changed):
                    warnings.append('Differences before withdrawal. Check for advance knowledge.')
                if target['days'] <= 390:
                    warnings.append('No exposure to a second season after withdrawal.')
            if not target['observed_modifiers']:
                warnings.append('No scheduled synthetic pressure observed in this window.')
            stages = {k: target['relief_totals'][k]-ref['relief_totals'][k] for k in AID
                      if 'relief_totals' in target and 'relief_totals' in ref}
            contrasts.append(dict(seed=seed, relief_delta=stages, case=case, control=control, differences=differences,
                                  first_observed_difference=changed[0] if changed else None,
                                  first_livelihood_difference=social[0] if social else None,
                                  warnings=warnings))
    across = {}
    for case in CASES:
        ends = [r['samples'][-1] for r in reports if r['case'] == case]
        if ends:
            across[case] = {k: spread([s['totals'][k] for s in ends]) for k in STOCK}
    return dict(contrasts=contrasts, final_across_seeds=across)


def report_name(days, key, cases, seeds):
    suffix = ('-whole' if key['whole'] else '') + ('-fixed-reserve' if key['fixed_reserve'] else '')
    if key.get('reaches'):
        suffix += '-river-'+hashlib.sha256(json.dumps(key['reaches'],sort_keys=True).encode()).hexdigest()[:16]
    if key.get('pace_bp') is not None:
        suffix += f"-pace-{key['pace_bp']}"
    if key['yield_bp'] is not None:
        suffix += f"-yield-{key['yield_bp']}-" + '-'.join(cases) + '-' + '-'.join(map(str, seeds))
    return f'panel-{days}{suffix}.json'


def main():
    p = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    p.add_argument('--out', type=Path, required=True)
    p.add_argument('--cases', nargs='+', choices=CASES, default=CASES)
    p.add_argument('--days', type=int, default=731)
    p.add_argument('--yield-bp', type=int, help='Synthetic prior-cycle yield share in 0..10000')
    p.add_argument('--seeds', type=int, nargs='+', default=[0])
    p.add_argument('--whole', action='store_true', help='Use V5 linked regional ledgers')
    p.add_argument('--pace-bp', type=int, help='Synthetic household deferral ceiling in basis points')
    p.add_argument('--reach', action='append', default=[], metavar='SOURCE:DOWNSTREAM:DAYS',
                   help='Synthetic river travel time on a directed connection. Repeat for multiple edges.')
    p.add_argument('--fixed-reserve', action='store_true', help='Disable seasonal reserve projections')
    p.add_argument('--cached-only', action='store_true',
                   help='Require an intact local or shared collection. Always rerun the audit.')
    p.add_argument('--cache-dir', type=Path, default=os.getenv('MINGMO_V5_PANEL_CACHE') or None,
                   help='Private raw collection store (default MINGMO_V5_PANEL_CACHE)')
    args = p.parse_args()
    if args.days < 1 or min(args.seeds) < 0:
        p.error('positive days and nonnegative seeds required')
    if args.pace_bp is not None and (not 0 <= args.pace_bp <= 10000 or args.pace_bp and args.fixed_reserve):
        p.error('positive pacing requires the crop forecast, pace-bp in 0..10000')
    if args.yield_bp is not None and not 0 <= args.yield_bp <= 10000:
        p.error('yield-bp must be in 0..10000')
    reaches={}
    for edge in args.reach:
        parts=edge.split(':')
        if len(parts)!=3 or not parts[2].isdecimal() or not 1<=int(parts[2])<=30 or parts[0] in reaches:
            p.error('use --reach SOURCE:DOWNSTREAM:DAYS, 1..30 days once per source')
        reaches[parts[0]]=dict(downstream=parts[1],travel_days=int(parts[2]))
    args.out.mkdir(exist_ok=True, parents=True)
    cache = args.cache_dir
    if cache is not None:
        if any(part.is_symlink() for part in (cache, *cache.parents)):
            p.error('shared cache path must not contain symlinks')
        if cache.resolve() == args.out.resolve():
            cache = None
    reports, built = [], False
    for case, seed in itertools.product(dict.fromkeys(args.cases), dict.fromkeys(args.seeds)):
        key = identity(case, seed, args.yield_bp, args.whole, args.fixed_reserve, args.pace_bp, reaches)
        raw = lookup(args.out, key, args.days)
        if raw is None and cache is not None:
            match = matching_collection(cache, key, args.days)
            if match:
                raw = copy_collection(*match, args.out)
        reused = raw is not None
        if raw is None:
            if args.cached_only:
                p.error(f'no intact matching run for {case}/{seed}')
            if not built:
                subprocess.run([sys.executable, '-B', 'tools/core_identity.py'], cwd=ROOT, check=True)
                subprocess.run(['dotnet','build','-c','Release',str(PROBE)], cwd=ROOT, check=True)
                built = True
            raw = collect(args.out, key, args.days, cache)
        with gzip.open(raw, 'rt', encoding='utf-8') as f:
            report = audit(map(json.loads, f), args.days, key)
        report.update(raw=raw.name, raw_sha256=digest(raw), identity=key, collection_reused=reused)
        reports.append(report)
        print(case, seed, 'reused' if reused else 'collected', raw.name, args.days,
              dict(report['samples'][-1]['totals']), flush=True)
    result = dict(auditor_sha256=digest(Path(__file__)), relay_sha256=digest(ROOT/'tools'/'v5_relays.py'),
                  runs=reports, **comparisons(reports))
    write(args.out / report_name(args.days, key, args.cases, args.seeds), result)


if __name__ == '__main__':
    main()

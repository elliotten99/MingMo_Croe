"""Offline W02 transcription and paired-observation checks. See tests/observations/README.md."""
import argparse
from datetime import date, datetime, timedelta
import hashlib
from html.parser import HTMLParser
import json
from pathlib import Path
import re
import sys
from urllib.parse import unquote

ROOT = Path(__file__).resolve().parents[1]
OBS = ROOT/'tests/observations'
CORE = ROOT/'src/MingMo.Core'
PIN = 'd5149b2cc8f7a2f43b6d60313033bd73fc9898f76afc3214bdaf0624ecb4674e'
ARMS = ('continuous_1627','independent_year')
DIMENSIONS = ('id','metric','site','unit','window','region')


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def pairs(items):
    result = dict(items)
    require(len(result) == len(items), 'duplicate JSON key')
    return result


def load(path=OBS/'w02.json'):
    return json.loads(path.read_text(encoding='utf8'), object_pairs_hook=pairs)


def sha(obj):
    return hashlib.sha256(json.dumps(obj, ensure_ascii=False, sort_keys=True,
                                    separators=(',',':'), allow_nan=False).encode()).hexdigest()


def digest(s):
    return isinstance(s,str) and re.fullmatch('[a-f0-9]{64}',s)


def window(lunar):
    """Read calendar landmarks as data. A year or month is never padded to business periods."""
    table = (CORE/'Continuity/Calendar/CalendarTable.g.cs').read_text(encoding='utf8')
    def values(key):
        return list(map(int,re.findall('-?[0-9]+',table.split(key+' =')[1].split('};')[0])))
    labels, starts = values('MonthLabels'), values('MonthStarts')
    year = lunar[0]
    i = labels.index(year*100+(lunar[1] if len(lunar)>1 else 1))
    j = i+1 if len(lunar)>1 else labels.index((year+1)*100+1)
    begin, stop = [datetime.strptime(str(starts[k]),'%Y%m%d').date() for k in (i,j)]
    if len(lunar) == 3:
        day = begin+timedelta(days=lunar[2]-1)
        require(begin <= day < stop, 'lunar date outside month')
        begin, stop = day, day+timedelta(days=1)
    return [begin.isoformat(), (stop-timedelta(days=1)).isoformat()]


class Text(HTMLParser):
    def __init__(self):
        super().__init__()
        self.parts = []

    def handle_data(self, data):
        self.parts.append(data)


def pages(data, snapshots):
    content = {}
    for name, source in data['pages'].items():
        require(re.fullmatch('[a-z0-9]+',name) and digest(source['html_sha256']), 'page key/hash')
        url = unquote(source['url'])
        require(re.fullmatch(r'https://zh\.wikisource\.org/w/index\.php\?title=[^&]+&oldid=[0-9]+',url),
                'unversioned transcription')
        if snapshots:
            body = (snapshots/(name+'.html')).read_bytes()
            require(hashlib.sha256(body).hexdigest() == source['html_sha256'], 'snapshot digest '+name)
            text = Text()
            text.feed(body.decode('utf8'))
            text.close()
            content[name] = ''.join(text.parts)
            require(url in content[name], 'snapshot revision '+name)
    return content


def independent(rows):
    require(len(rows) >= 2 and all(len({r[k] for r in rows})==len(rows)
            for k in ['family','site','region','document','quote_sha256']), 'independent sites and sources required')


def check(data, snapshots=None):
    lock = load(OBS/'w02.lock.json')
    require(sha(lock) == PIN and sha(data) == lock['catalog'], 'catalog differs from pinned edition')
    content = pages(data,snapshots)
    candidates, other = [], {}
    regions = (CORE/'OpeningRows.cs').read_text(encoding='utf8')
    for r in data['records']:
        key = r['id']
        require(sha(r) == lock['entries'][key], 'changed observation '+key)
        require(hashlib.sha256(r['quote'].encode()).hexdigest() == r['quote_sha256'], 'excerpt digest '+key)
        require(r['document'] in data['pages'] and r['locator'] and r['source'] and
                r['limit'] and r['anchors'] and r['confidence'] in ('high','medium','low'), 'source fields '+key)
        require('Geography.Region(o, "'+r['region']+'"' in regions and
                window(r['lunar']) == r['window'] and 1627 <= r['lunar'][0] <= 1644, 'place/date '+key)
        if snapshots:
            page = content[r['document']]
            require(page.count(r['quote']) == 1, 'absent or ambiguous quotation '+key)
            cursor = 0
            for term in r['anchors']+[r['quote']]:
                i = page.find(term,cursor)
                require(i>=0, 'missing anchor '+term)
                cursor = i+len(term)
        if r['role'] == 'candidate':
            require(r['family'] not in data['used'] and r['criterion']['tolerance']==0, 'contaminated '+key)
            candidates.append(r)
        else:
            other[key] = r['role']
    independent(candidates)
    return dict(status='uncompared',blind=False,pin=PIN,records=len(data['records']),
                candidates=[r['id'] for r in candidates],excluded=other,
                snapshots_verified=len(content), scope='local claims only, not W02 acceptance')


def stamp(value):
    return datetime.strptime(value,'%Y-%m-%dT%H:%M:%SZ')


def validate_plan(data, plan):
    summary = check(data)
    require(set(plan)=={'catalog','core','input_sha256','observer','sealed_utc','seeds','used_families',
                        'targets','previously_viewed','fixed_targets','boundary'}, 'plan fields')
    require(plan['catalog']==PIN and plan['boundary']=='fixed_local' and
            all(digest(plan[k]) for k in ['core','input_sha256','observer']), 'unlocked plan')
    require(plan['targets']==summary['candidates'], 'selection or missing comparison')
    require(plan['fixed_targets']==[] and plan['previously_viewed']==[], 'replay or prior exposure')
    require(stamp(plan['sealed_utc']).date() >= date.fromisoformat(data['accessed_utc']), 'backdated plan')
    seeds = plan['seeds']
    require(isinstance(seeds,list) and seeds and all(type(x) is int and x>=0 for x in seeds)
            and len(set(seeds))==len(seeds), 'seed selection')
    used = plan['used_families']
    require(isinstance(used,list) and set(used) <= data['used'].keys(), 'unknown or reserved input family')
    return {r['id']:r for r in data['records'] if r['role']=='candidate'}


def measure(target, receipt):
    """Recompute the observable from complete local evidence, including negative days."""
    start, end = map(date.fromisoformat,target['window'])
    if target['id']=='west_lake':
        dates = [(start+timedelta(days=i)).isoformat() for i in range((end-start).days+1)]
        daily = receipt['local_snow_reported']
        require(isinstance(daily,dict) and daily.keys()==set(dates) and
                all(type(v) is bool for v in daily.values()), 'incomplete local weather coverage')
        return sum(daily.values())
    require(target['id']=='hengliang' and receipt['visit_date']==start.isoformat() and
            receipt['traveller_present'] is True and receipt['vendor_present'] is True and
            receipt['complete_observation'] is True, 'missing traveller or seller exposure')
    deals = receipt['transactions']
    require(isinstance(deals,list) and all(type(d['salt_paid']) is bool and
            type(d['prepared_food_received']) is bool for d in deals), 'incomplete exchange evidence')
    return int(any(d['salt_paid'] and d['prepared_food_received'] for d in deals))


def compare(data,plan,run,pin,receipts):
    """Verify declarations. A hash cannot attest when the investigator first saw an outcome."""
    targets = validate_plan(data,plan)
    require(sha(plan)==pin==run['plan'] and
            stamp(plan['sealed_utc'])<stamp(run['started_utc']), 'post hoc plan or unpinned edition')
    require(all(plan[k]==run[k] for k in ('core','input_sha256','observer')), 'changed model/inputs/observer')
    pending = {(key,seed,arm) for key in targets for seed in plan['seeds'] for arm in ARMS}
    evidence, failed = set(), []
    for row in run['rows']:
        key = row['id']
        pair = (key,row['seed'],row['arm'])
        require(type(row['seed']) is int and pair in pending, 'duplicate or unplanned arm')
        pending.remove(pair)
        require(digest(row['evidence']) and row['evidence'] not in evidence, 'missing or repeated evidence')
        evidence.add(row['evidence'])
        target = targets[key]
        require(all(row[k]==target[k] for k in DIMENSIONS), 'unit, metric, date or site mismatch')
        proof = receipts(row['evidence'])
        start_year = 1627 if row['arm']==ARMS[0] else int(target['window'][0][:4])
        require(isinstance(proof,dict) and sha(proof)==row['evidence'] and proof['plan']==pin and
                proof['start']==f'{start_year}-01-01' and
                all(proof[k]==row[k] for k in (*DIMENSIONS,'seed','arm')), 'unmatched receipt')
        value, rule = row['value'], target['criterion']
        require(type(value) is int and 0<=value<=rule['max'], 'missing, impossible or imputed observation')
        require(value==measure(target,proof), 'value differs from dated receipt')
        if value < rule['min']-rule['tolerance']:
            failed.append(dict(id=key,seed=row['seed'],arm=row['arm'],observed=value,minimum=rule['min']))
    require(not pending, 'missing comparison arm or seed')
    return dict(status='mismatch' if failed else 'within_scope',blind=False,declared_rows=len(evidence),
                mismatches=failed,plan=pin,run_sha256=sha(run),scope='reported local predicates only',
                unverified=['custody and chronology','input lineage','producer authenticity','variable boundaries'])


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--snapshots', type=Path, help='Verify private, exact HTML snapshots offline')
    p.add_argument('--plan', type=Path)
    p.add_argument('--run', type=Path)
    p.add_argument('--evidence', type=Path, help='Directory of <canonical receipt digest>.json')
    p.add_argument('--plan-sha256', help='Canonical digest recorded independently before running')
    args = p.parse_args()
    if (bool(args.run) != bool(args.plan_sha256) or bool(args.run) != bool(args.evidence)
            or args.run and not args.plan):
        p.error('--run requires --plan, --plan-sha256 and --evidence together')
    try:
        data = load()
        report = check(data,args.snapshots)
        if args.plan:
            plan = load(args.plan)
            validate_plan(data,plan)
            report['plan'] = sha(plan)
            if args.run:
                report.update(compare(data,plan,load(args.run),args.plan_sha256,
                                      lambda key:load(args.evidence/(key+'.json'))))
        print(json.dumps(report,ensure_ascii=False,indent=2))
        return int(report['status']=='mismatch')
    except (KeyError,IndexError,ValueError,TypeError,OSError) as exc:
        print('W02 rejected:', exc, file=sys.stderr)
        return 2


if __name__=='__main__':
    sys.exit(main())

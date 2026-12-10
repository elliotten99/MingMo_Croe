"""Compare observed physical accounts under the prior configuration across C# releases."""
from pathlib import Path
import argparse,gzip,hashlib,json
from collections import Counter

def read(folder):
    m=json.loads((folder/'world.json.metadata.json').read_bytes())
    with (folder/'world.json.gz').open('rb') as raw:
        if hashlib.file_digest(raw,'sha256').hexdigest()!=m['sha256']:
            raise ValueError('Mismatched reference trace')
    return json.load(gzip.open(folder/'world.json.gz','rt'))

def amounts(b):
    return Counter(tuple(s[k] for k in ['Kind','Origin','Destination','Purpose','Grain','Silver','Fiber','People','StartMonth','SettledMonth'])+(tuple(s['Route']),) for s in b['actual_settlements'])

def choices(b):
    return sorted(tuple(f.get(k) for k in ('Topic','Subject'))+(
        tuple(sorted(f['Numbers'].items())),tuple(sorted(f['Text'].items()))) for f in b['facts'].get('settlement',[]) if f['Topic'].startswith('private_wage_'))

def compare(a,b):
    if (a['seed'],a['start_year'],a['day'])!=(b['seed'],b['start_year'],b['day']):
        raise ValueError('Unmatched time or opening')
    diff={key:[] for key in ['all_region_accounts','treasury_cash','private_cash','actual_economic_flows','wages']}
    for x,y in zip(a['periods'],b['periods'],strict=True):
        checks={'all_region_accounts':x['regions']==y['regions'], 'treasury_cash':x['treasury']==y['treasury'],
                'private_cash':x['private_holders']==y['private_holders'],'actual_economic_flows':amounts(x)==amounts(y),'wages':choices(x)==choices(y)}
        for k,match in checks.items():
            if not match:diff[k].append(x['period'])
    return {'rules':[a['rules_sha'],b['rules_sha']],'state':[a['state_sha256'],b['state_sha256']],
            'months':len(a['periods']),'regions_per_month':len(a['periods'][0]['regions']),'different_months':diff,
            'conserved_totals_equal':a['conservation']==b['conservation'],'definitions':'Monthly balances, stock and resource transfers by economic role and amount. Rule identities and technical intervention IDs are not part of the comparison.'}

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('reference',type=Path);p.add_argument('control',type=Path);p.add_argument('output',type=Path)
    a=p.parse_args();out=compare(read(a.reference),read(a.control))
    with a.output.open('x') as f:json.dump(out,f,indent=2);f.write('\n')
    print(json.dumps(out,sort_keys=True))
    raise SystemExit(int(any(out['different_months'].values()) or not out['conserved_totals_equal']))

#!/usr/bin/env python3
"""Read the actual released CLI tracks: one flag, actual settled resources and later production."""
import argparse
from collections import defaultdict
import gzip
import hashlib
import json
from pathlib import Path


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--tracks',type=Path,required=True);p.add_argument('--left',required=True);p.add_argument('--right',required=True);p.add_argument('--control-flag',required=True);p.add_argument('--source',required=True);p.add_argument('--out',type=Path,required=True);a=p.parse_args()
    a.out.mkdir(parents=True,exist_ok=False);index=json.loads((a.tracks/'index.json').read_bytes());data=[]
    for label in [a.left,a.right]:
        raw=(a.tracks/(label+'.json.gz')).read_bytes();record=index['cases'][label]
        assert hashlib.sha256(raw).hexdigest()==record['sha256']
        doc=json.loads(gzip.decompress(raw));assert doc['rules_sha']==record['rules_sha']==a.source and doc['state_sha256']==record['state_sha256'];data.append(doc)
    left,right=data;lc=index['cases'][a.left]['command'];rc=list(index['cases'][a.right]['command']);assert rc.count(a.control_flag)==1;rc.remove(a.control_flag);assert lc==rc,'more than one declared CLI flag differs'
    assert left['seed']==right['seed'] and left['start_year']==right['start_year'] and left['day']==right['day'] and len(left['periods'])==len(right['periods'])
    def transfers(doc):
        d=defaultdict(lambda:[0,0,0,0]);seen=set()
        for b in doc['periods']:
            for x in b['actual_settlements']:
                assert x['Id'] not in seen and x['SettledMonth']==b['period'] and x['StartMonth']<x['SettledMonth'];seen.add(x['Id'])
                key=(x['Kind'],x['Origin'],x['Destination'],x['Purpose'],x['StartMonth'],x['SettledMonth'])
                for i,k in enumerate(['Grain','Silver','People','Fiber']):d[key][i]+=x[k]
        return d
    tl,tr=transfers(left),transfers(right);changed=[{'key':k,'normal':tl.get(k,[0]*4),'cut':tr.get(k,[0]*4)} for k in sorted(tl.keys()|tr.keys()) if tl.get(k,[0]*4)!=tr.get(k,[0]*4)]
    regions=[]
    for x,y in zip(left['periods'],right['periods']):
        assert x['period']==y['period']
        for rid,row in x['regions'].items():
            difference={k:[row[k],y['regions'][rid][k]] for k in ['people','grain','silver','land_yield','workers','TaxRemitted','migration_in','migration_out'] if row[k]!=y['regions'][rid][k]}
            if difference:regions.append({'month':x['period'],'region':rid,'actual_fields':difference})
    source_pools={x['Id']:x for b in left['periods'] for x in b['actual_settlements']};received={x['Id']:x for b in left['periods'] for x in b['received']}
    count=0;bad=[]
    for b in left['periods']:
        for fs in b['facts'].values():
            for f in fs:
                ident=f['Text'].get('last_payment_receipt')
                if f['Topic']!='cabinet_opportunity_rank' or not ident:continue
                count+=1;o=received.get(ident);rid=f['Text']['region'];pid=f['Subject']
                valid=bool(o and o['Topic']=='relief_arrived' and o['Recipient']=='polity:'+pid and o['Source']=='region:'+rid and 0<o['SourceMonth']<o['ReceivedMonth']<b['period'] and o['SourceMonth']==f['Numbers']['last_known_paid_month'])
                refs=[source_pools[q] for q in (o or {}).get('Values',{}).get('Refs',[]) if q in source_pools]
                valid=valid and bool(refs) and all(q['Kind']=='relief' and q['Origin']=='treasury:'+pid and q['Destination']==rid and q['SettledMonth']==o['SourceMonth'] and q['Purpose']==o['Values']['Text']['purpose'] for q in refs) and sum(q['Silver'] for q in refs)==o['Values']['Numbers']['silver']
                if not valid:bad.append({'month':b['period'],'fact':f,'observed_receipt':o})
    result={'source':a.source,'left':a.left,'right':a.right,'cli_sha256':index['cli_sha256'],'core_sha256':index['core_sha256'],'only_declared_flag_changed':a.control_flag,
            'months':len(left['periods']),'exact_payment_reference_checks':count,'invalid_references':bad,
            'actual_settled_resource_changes':changed,'actual_region_resource_production_tax_changes':regions,
            'scope':'Read actual CLI receipts and resources, not hashes alone. Zero actual effect is permitted; no full feedback loop inferred.'}
    (a.out/'comparison.json').write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    print(json.dumps({k:v for k,v in result.items() if k not in ['actual_settled_resource_changes','actual_region_resource_production_tax_changes','invalid_references']}|{'changed_handovers':len(changed),'changed_region_periods':len(regions),'invalid_references':len(bad)}));return int(bool(bad))
if __name__=='__main__':raise SystemExit(main())

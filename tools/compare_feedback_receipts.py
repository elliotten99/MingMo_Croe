#!/usr/bin/env python3
"""Validate actual received-payment references and compare true handovers under one policy cut."""
import argparse
from collections import Counter, defaultdict
import gzip
import hashlib
import json
from pathlib import Path


def read(path):
    return json.loads(gzip.decompress(path.read_bytes()))


def allfacts(batch, topic):
    return [f for group in batch['Facts'].values() for f in group if f['Topic']==topic]


def physical(world, after=0):
    result=defaultdict(lambda:[0,0,0,0])
    for p in world['FlowPools'].values():
        if p['Status']!='settled' or p['StartMonth']<=after:continue
        key=(p['StartMonth'],p['Kind'],p['Origin'],p['Destination'],p['Purpose'])
        for i,k in enumerate(['Grain','Silver','People','Fiber']):result[key][i]+=p[k]
    return dict(result)


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--normal',type=Path,required=True);p.add_argument('--cut',type=Path,required=True);p.add_argument('--out',type=Path,required=True);a=p.parse_args()
    a.out.mkdir(parents=True,exist_ok=False);n=read(a.normal);c=read(a.cut);assert n['source']==c['source'] and n['seed']==c['seed'] and n['scenario']==c['scenario']
    options_n=json.loads(json.dumps(n['options']));options_c=json.loads(json.dumps(c['options']));kn=options_n['Parameters'].get('outcome_feedback',{}).get('Numbers',{});kc=options_c['Parameters'].get('outcome_feedback',{}).get('Numbers',{})
    assert kn.get('enabled')==kc.get('enabled')==1 and kn.get('cabinet_receipt_order',1)==1 and kc.get('cabinet_receipt_order')==0
    kc.pop('cabinet_receipt_order');assert options_n==options_c,'more than the declared receipt-order option changed'
    ns,cs=n['world'],c['world'];failures=[];receipts=[]
    for key,b in ns['Batches'].items():
        month=int(key)
        for rank in allfacts(b,'cabinet_opportunity_rank'):
            stamp=rank['Numbers'].get('last_known_paid_month',0);rid=rank['Text']['region'];pid=rank['Subject'];ident=rank['Text'].get('last_payment_receipt')
            if stamp==0:
                if ident:failures.append(['receipt_without_month',month,pid,rid])
                continue
            o=ns['SignalPools'].get(ident);valid=bool(o and o['Topic']=='relief_arrived' and o['Status']=='received' and o['Recipient']=='polity:'+pid and o['Source']=='region:'+rid and 0<o['SourceMonth']==stamp<o['ReceivedMonth']<month)
            actual=[ns['FlowPools'][x] for x in (o['Values']['Refs'] if o else []) if x in ns['FlowPools']]
            amount=(o or {}).get('Values',{}).get('Numbers',{}).get('silver',0);purpose=(o or {}).get('Values',{}).get('Text',{}).get('purpose')
            valid=valid and amount>0 and purpose in ('food_relief','recovery_service') and bool(actual) and all(x['Kind']=='relief' and x['Status']=='settled' and x['Origin']=='treasury:'+pid and x['Destination']==rid and x['SettledMonth']==stamp and x['Purpose']==purpose for x in actual) and sum(x['Silver'] for x in actual)==amount
            policies=[x for x in b['Policies'] if x['Kind']=='relief' and x['Polity']==pid and x['Region']==rid and x['StartMonth']==month]
            if policies:valid=valid and all(x['Purpose']==purpose for x in policies)
            if not valid:failures.append(['invalid_actual_delivered_payment_reference',month,pid,rid,ident])
            receipts.append({'decision_month':month,'polity':pid,'region':rid,'rank':rank,'actual_receipt':o,'actual_settled_pools':actual,'verified':bool(valid)})
    pn,pc=physical(ns),physical(cs);changes=[]
    for key in sorted(pn.keys()|pc.keys()):
        if pn.get(key,[0]*4)!=pc.get(key,[0]*4):changes.append({'key':key,'normal':pn.get(key,[0]*4),'cut':pc.get(key,[0]*4)})
    relief=[x for x in changes if x['key'][1]=='relief'];queue=[];seen=set()
    for change in relief:
        m,_,treasury,rid,_=change['key'];pid=treasury.removeprefix('treasury:')
        for proof in receipts:
            o=proof['actual_receipt']
            if proof['decision_month']!=m or proof['polity']!=pid or proof['region']!=rid or o['Values']['Text'].get('purpose')!=change['key'][4] or o['Id'] in seen:continue
            if o['ReceivedMonth']>=m or m+2>n['months']:continue
            seen.add(o['Id']);queue.append({'same_polity':pid,'same_recipient_of_earlier_payment':proof['region'],
                'hold_receipt':o['Id'],'hold_month':o['SourceMonth'],'original_received_month':o['ReceivedMonth'],
                'first_related_real_change':change,'suggested_horizon':max(13,m+3),'receipt_lineage':proof})
    region_diff=[]
    for key,b in ns['Batches'].items():
        other=cs['Batches'][key]
        for rid,settlement in b['Regions'].items():
            fields={k:[settlement[k],other['Regions'][rid][k]] for k in ['Produced','Consumed','Births','Deaths','AbleWorkers'] if settlement[k]!=other['Regions'][rid][k]}
            if fields:region_diff.append({'month':int(key),'region':rid,'actual_settlement_fields':fields})
    summary={'source':n['source'],'scenario':n['scenario'],'seed':n['seed'],'months':n['months'],
             'only_declared_order_option_changed':True,'checked_actual_received_payment_rank_records':len(receipts),'failures':failures,
             'actual_settled_handover_differences':len(changes),'actual_settled_relief_differences':len(relief),
             'actual_tax_differences':sum(x['key'][1]=='tax' for x in changes),'actual_production_or_labor_differences':len(region_diff),
             'single_pending_receipt_candidates':len(queue),'scope':'Same-version one-option counterfactual. Changed actual handovers are not proof that a specific receipt caused them until the proposed one-receipt experiment runs.'}
    for name,value in [('summary',summary),('verified-receipt-ranks',receipts),('actual-handover-changes',changes),('actual-production-labor-changes',region_diff),('pending-receipt-experiments',queue)]:
        (a.out/(name+'.json')).write_text(json.dumps(value,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    print(json.dumps(summary,ensure_ascii=False));return int(bool(failures))
if __name__=='__main__':raise SystemExit(main())

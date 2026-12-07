#!/usr/bin/env python3
"""Reconcile zero-interest rank records with actual imports, movement and delivered evidence.

This records documented time/audience prerequisites. It does not recompute policy weights.
"""
import argparse
from collections import Counter
import gzip
import hashlib
import json
from pathlib import Path


def inspect(path, out, late):
    data = path.read_bytes();doc = json.loads(gzip.decompress(data))
    s, opening = doc['world'], doc['opening'];batches = s['Batches'];signals = list(s['SignalPools'].values());pools = list(s['FlowPools'].values())
    control = {r: x['Controller'] for r, x in opening['Regions'].items()};at = {}
    for m in sorted(map(int, batches)):
        at[m] = dict(control)
        for group in batches[str(m)]['Facts'].values():
            for f in group:
                if f['Topic'] in ('aggregate_contested_control', 'aggregate_administration_changed'):
                    control[f['Subject']] = f['Text']['polity']
    def loc(holder):
        return holder if holder in opening['Regions'] else s['Accounts'].get(holder, {}).get('Location')
    def received(o, month, age=None):
        return o['Status'] == 'received' and 0 < o['SourceMonth'] < o['ReceivedMonth'] < month and (age is None or month-o['SourceMonth'] <= age)
    def latest(recipient, source, topic, month, age=3):
        candidates = [o for o in signals if o['Recipient'] == recipient and o['Source'] == source and o['Topic'] == topic and received(o, month, age)]
        return max(candidates, key=lambda o:(o['SourceMonth'],o['ReceivedMonth'],o['Id']), default=None)
    rows = []
    for key, batch in batches.items():
        m = int(key)
        if m < late:continue
        allfacts = [f for g in batch['Facts'].values() for f in g]
        for rank in [f for f in allfacts if f['Topic']=='cabinet_opportunity_rank' and f['Numbers'].get('external')==1 and f['Text'].get('reason')=='no_observed_interest']:
            pid, candidate = rank['Subject'],rank['Text']['region'];own = {r for r,p in at[m].items() if p==pid}
            recent = [p for p in pools if p['Status']=='settled' and 0 < m-p['SettledMonth'] <= 6 and loc(p['Origin'])==candidate and loc(p['Destination']) in own and p['Kind'] in ('trade','migration')]
            locals_seen = [o for o in signals if o['Topic'] in ('trade_received','migration_arrived') and o['Source']=='region:'+candidate and o['Recipient'].removeprefix('region:') in own and o['Values']['Text'].get('origin')==candidate and received(o,m,6) and (o['Values']['Numbers'].get('grain',0)>0 or o['Values']['Numbers'].get('people',0)>0)]
            relay_records = [o for o in signals if o['Recipient']=='polity:'+pid and o['Topic']=='civil_alignment' and (o['Values']['Text'].get('import/'+candidate) or o['Values']['Text'].get('arrivals/'+candidate)) and o['SourceMonth']<m]
            eligible = []
            relay_audit = []
            for relay in relay_records:
                buyer = relay['Values']['Text'].get('region');survey = latest('polity:'+pid,relay['Source'],'regional_return',m)
                audit = {'relay':relay,'current_received_own_return':survey,'relay_fresh_and_received':received(relay,m,3),
                         'current_own_return_has_need':bool(survey and survey['Values']['Text'].get('controller')==pid and survey['Values']['Numbers'].get('food_need',0)>0),
                         'underlying':[]}
                for field in ['import/'+candidate,'arrivals/'+candidate]:
                    if field not in relay['Values']['Text']:continue
                    source_id = relay['Values']['Text'][field];original = s['SignalPools'].get(source_id)
                    stamp = relay['Values']['Numbers'].get(field+'/month',0)
                    valid_stamp = 0 < stamp < relay['SourceMonth'] and m-stamp<=6
                    item={'field':field,'underlying':original,'source_stamp':stamp,'in_upper_window':valid_stamp}
                    audit['underlying'].append(item)
                    if audit['relay_fresh_and_received'] and audit['current_own_return_has_need'] and valid_stamp and relay['Values']['Text'].get('controller')==pid and relay['Values']['Numbers'].get(field,0)>0:
                        eligible.append(relay['Id'])
                if m-relay['SourceMonth']<=6:relay_audit.append(audit)
            local_audit = []
            for o in locals_seen:
                buyer=o['Recipient'].removeprefix('region:');source=o['SourceMonth']
                phases=[]
                for t in range(o['ReceivedMonth']+1,min(m+1,source+5)):
                    need=latest('region:'+buyer,'region:'+buyer,'regional_return',t)
                    phases.append({'possible_relay_month':t,'earlier_local_need':need,
                                   'positive_own_need':bool(need and need['Values']['Text'].get('controller')==pid and need['Values']['Numbers'].get('food_need',0)>0)})
                local_audit.append({'actual_received_local_receipt':o,'local_prerequisite_windows':phases,
                                    'decision_batch_opening_account':batch['OpeningBalances'][buyer]})
            tax = [p for p in pools if p['Kind']=='tax' and p['Origin']==candidate and p['Destination']=='treasury:'+pid and p['Status']=='settled' and 0<m-p['SettledMonth']<=4]
            tax_seen = [o for o in signals if o['Topic']=='tax_arrived' and o['Recipient']=='polity:'+pid and o['Source']=='region:'+candidate and received(o,m,4) and o['Values']['Numbers'].get('amount',0)>0]
            work = []
            for t in range(max(1,m-4),m):
                for service_id,amount in batches[str(t)]['ServiceWorked'].items():
                    service=s.get('ServiceAccounts',{}).get(service_id,{})
                    if amount>0 and service.get('Polity')==pid and service.get('Target')==candidate:
                        work.append({'month':t,'worked':amount,'service':service})
            service_seen=[o for o in signals if o['Topic']=='service_performed' and o['Recipient']=='polity:'+pid and o['Source']=='region:'+candidate and received(o,m,4) and o['Values']['Numbers'].get('units',0)>0 and o['Values']['Numbers'].get('through_month',0)>=m]
            if eligible or tax_seen or service_seen:
                classification='UNRESOLVED_qualifying_record_but_zero_interest'
            elif not recent and not tax and not work:
                classification='no_recent_physical_supply_tax_or_performed_service'
            elif tax or work:
                classification='physical_tax_or_service_but_no_delivered_current_qualifying_receipt'
            elif not locals_seen:
                classification='physical_supply_but_not_an_addressed_region_receipt_before_decision'
            elif not any(p['positive_own_need'] for o in local_audit for p in o['local_prerequisite_windows']):
                classification='received_supply_but_local_shortage_or_control_prerequisite_absent'
            else:
                classification='local_need_and_supply_exist_but_no_fresh_qualifying_upper_relay'
            rows.append({'month':m,'polity':pid,'candidate':candidate,'classification':classification,'rank':rank,
                         'actual_recent_supply':recent,'addressed_local_receipt_prerequisites':local_audit,
                         'upper_relay_audit':relay_audit,'actual_recent_tax':tax,'qualifying_received_tax':tax_seen,
                         'actual_recent_performed_service':work,'qualifying_received_service':service_seen,
                         'own_regions_at_batch_opening':sorted(own),
                         'same_month_cabinet_plan':[f for f in allfacts if f['Topic']=='aggregate_cabinet_plan' and f['Subject']==pid]})
    summary={'source':doc['source'],'scenario':doc['scenario'],'seed':doc['seed'],'months':doc['months'],'late_start':late,
             'raw_sha256':hashlib.sha256(data).hexdigest(),'denominator':len(rows),
             'classifications':dict(Counter(r['classification'] for r in rows)),
             'physical_supply_rows':sum(bool(r['actual_recent_supply']) for r in rows),
             'addressed_local_receipt_rows':sum(bool(r['addressed_local_receipt_prerequisites']) for r in rows),
             'actual_recent_tax_rows':sum(bool(r['actual_recent_tax']) for r in rows),
             'actual_recent_service_rows':sum(bool(r['actual_recent_performed_service']) for r in rows),
             'scope':'Observed fact prerequisites only; no threshold/weight changes. Private counterparty supply is recorded physically but is not promoted to a public region receipt. Unresolved rows remain unresolved.'}
    cross_supply=[]
    for pool in pools:
        if pool['Kind']!='trade' or pool['Status']!='settled' or pool['StartMonth']<late or pool['Grain']<=0:continue
        seller,buyer=loc(pool['Origin']),loc(pool['Destination'])
        if seller not in at[pool['StartMonth']] or buyer not in at[pool['StartMonth']]:continue
        selling_polity,buying_polity=at[pool['StartMonth']][seller],at[pool['StartMonth']][buyer]
        if selling_polity==buying_polity:continue
        related=[o for o in signals if pool['Id'] in o['Values']['Refs']]
        addressed=[o for o in related if o['Recipient']=='region:'+buyer and o['Topic']=='trade_received']
        relayed=[o for o in signals if o['Topic']=='civil_alignment' and o['Recipient']=='polity:'+buying_polity and any(r['Id'] in o['Values']['Refs'] for r in addressed)]
        local_phase=min(doc['months']+1,pool['SettledMonth']+3)
        need=latest('region:'+buyer,'region:'+buyer,'regional_return',local_phase)
        repayments=[p for p in pools if p['Kind']=='payment' and p['Basis']==pool['Id'] and p['Status']=='settled']
        relay_decisions=[]
        for relay in relayed:
            month=relay['ReceivedMonth']+1
            if month>doc['months']:continue
            allfacts=[f for g in batches[str(month)]['Facts'].values() for f in g]
            relay_decisions.append({'decision_month':month,'actual_received_relay':relay,
                'supplier_return_at_receiving_cabinet':latest('polity:'+buying_polity,'region:'+seller,'regional_return',month),
                'supplier_own_local_need':latest('region:'+seller,'region:'+seller,'regional_return',month),
                'actual_supplier_rank':[f for f in allfacts if f['Topic']=='cabinet_opportunity_rank' and f['Subject']==buying_polity and f['Text']['region']==seller],
                'actual_cabinet_plan':[f for f in allfacts if f['Topic']=='aggregate_cabinet_plan' and f['Subject']==buying_polity]})
        cross_supply.append({'actual_goods_pool':pool,'later_upper_decision_observations':relay_decisions,'origin_region':seller,'destination_region':buyer,
            'supplier_controller_at_dispatch':selling_polity,'receiver_controller_at_dispatch':buying_polity,
            'same_goods_settled_payment_pools':repayments,'related_actual_statistics':related,
            'addressed_public_region_goods_receipts':addressed,'upper_relay_of_same_local_receipt':relayed,
            'local_need_before_next_possible_relay':need,
            'scope':'Physical private/local trade is not automatically a public regional receipt or cabinet interest.'})
    summary['late_actual_cross_polity_trade_pools']=len(cross_supply)
    summary['late_actual_cross_polity_trade_grain']=sum(x['actual_goods_pool']['Grain'] for x in cross_supply)
    summary['late_same_goods_actually_returned_silver']=sum(p['Silver'] for x in cross_supply for p in x['same_goods_settled_payment_pools'])
    summary['cross_supply_with_public_local_receipt']=sum(bool(x['addressed_public_region_goods_receipts']) for x in cross_supply)
    summary['cross_supply_relayed_to_own_cabinet']=sum(bool(x['upper_relay_of_same_local_receipt']) for x in cross_supply)
    out.mkdir(parents=True,exist_ok=False)
    with gzip.open(out/'cross-polity-supply.json.gz','wt',encoding='utf-8') as f:json.dump(cross_supply,f,ensure_ascii=False)
    (out/'summary.json').write_text(json.dumps(summary,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    with gzip.open(out/'rows.json.gz','wt',encoding='utf-8') as f:json.dump(rows,f,ensure_ascii=False)
    print(json.dumps(summary,ensure_ascii=False),flush=True)


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--input',type=Path,required=True);p.add_argument('--out',type=Path,required=True);p.add_argument('--late-start',type=int,default=49);a=p.parse_args();inspect(a.input,a.out,a.late_start)
if __name__=='__main__':main()

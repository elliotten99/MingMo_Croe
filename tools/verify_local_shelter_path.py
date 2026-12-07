#!/usr/bin/env python3
"""Independent same-case paid work, received certificate and real local lodging counterfactual."""
import argparse
from collections import defaultdict
import gzip
import hashlib
import json
from pathlib import Path


def load(path):
    return json.loads(gzip.decompress(path.read_bytes()))


def fact(world, month, topic, region):
    return [f for rows in world['Batches'][str(month)]['Facts'].values() for f in rows if f['Topic']==topic and f['Subject']==region]


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--normal',type=Path,required=True);p.add_argument('--withheld',type=Path,required=True);p.add_argument('--office-off',type=Path,required=True);p.add_argument('--out',type=Path,required=True);a=p.parse_args();a.out.mkdir(parents=True,exist_ok=False)
    normal=load(a.normal);held=load(a.withheld);off=load(a.office_off)
    n,h,o=normal['world'],held['world'],off['world'];failures=[];assertions=0
    def check(condition,why):
        nonlocal assertions
        assertions+=1
        if not condition:failures.append(why)
    check(normal['source']==held['source']==off['source'],'different running sources')
    check(normal['options']==held['options'],'withholding changed another opening option')
    options=json.loads(json.dumps(off['options']));record=options['Parameters'].get('local_recovery',{});flag=record.get('Numbers',{}).pop('shelter_feedback_enabled',None)
    if not record.get('Numbers') and not record.get('Text') and not record.get('Refs'):options['Parameters'].pop('local_recovery',None)
    check(flag==0 and options==normal['options'],'office-off changed more than local shelter feedback')
    check(len(h['Interventions'])==1,'more than one intervention')
    intervention=h['Interventions'][0];ident=intervention['PoolId'];receipt=n['SignalPools'][ident];m=receipt['SourceMonth'];region=receipt['Recipient'].removeprefix('region:')
    check(intervention['Day']==m*30,'cut must happen after certificate creation and before delivery')
    check(receipt['Status']=='received' and receipt['Topic']=='local_recovery_return' and receipt['Source']==receipt['Recipient']=='region:'+region and receipt['ReceivedMonth']>m,'real addressed local certificate')
    check(h['SignalPools'][ident]['Status']=='withheld' and not any(x['Id']==ident for x in h['Known'].values()),'withheld certificate reached its actor')
    for month in range(1,m+1):check(n['Batches'][str(month)]==h['Batches'][str(month)],'rewritten frozen prefix '+str(month))
    check(n['Batches'][str(m+1)]['OpeningBalances']==h['Batches'][str(m+1)]['OpeningBalances'],'existing holders changed at fork')
    def prefix_pools(s):
        return {key:{k:v for k,v in pool.items() if k not in ['Status','SettledMonth']} for key,pool in s['FlowPools'].items() if pool['StartMonth']<=m}
    check(prefix_pools(n)==prefix_pools(h),'previous real flows changed at fork')
    completed=[f for f in fact(n,m,'local_recovery_completed',region) if f['Numbers'].get('resident_places',0)>0]
    check(len(completed)==1,'one real completed local reception service required');work=completed[0];num=work['Numbers']
    check(num.get('workers_used',0)>0 and num.get('labor_month',m)==m-1 and num.get('office_hours',0)>0,'certificate lacks actual prior labor and processing capacity')
    social=fact(n,num['labor_month'],'region_social_settled',region)[0]
    check(social['Numbers'].get('public_labor_used',0)>=num['workers_used'],'completed work exceeds actual earlier common labor')
    check(set(work['Refs']).issubset(set(receipt['Values']['Refs'])),'local certificate lost its work/funding provenance')
    check(receipt['Values']['Numbers'].get('resident_places')==num['resident_places'],'certificate changes completed dedicated place count')
    funding=[n['FlowPools'][ref] for ref in work['Refs'] if ref in n['FlowPools']]
    check(bool(funding) and all(x['Status']=='settled' and x['SettledMonth']<m and x['Destination']==region and x['Silver']>0 for x in funding),'reception does not cite actually settled same-place silver')
    for funded in funding:
        check(h['FlowPools'][funded['Id']]==funded,'cut undid actual funding')
        matching=[x for x in o['FlowPools'].values() if (x['Kind'],x['Origin'],x['Destination'],x['Purpose'],x['StartMonth'],x['Silver'])==(funded['Kind'],funded['Origin'],funded['Destination'],funded['Purpose'],funded['StartMonth'],funded['Silver'])]
        check(bool(matching),'office feedback cut removed original real funding')
    evidence=[]
    for key in ['resident_report','rechecked_housing_report']:
        report=n['SignalPools'][work['Text'][key]];check(report['Status']=='received' and report['Recipient']=='region:'+region and report['ReceivedMonth']<m,'review used premature or other-actor housing report');evidence.append(report)
    horizon=min(normal['months'],held['months'],off['months']);timeline=[];differences=[];first_admit=None
    for month in range(m+1,horizon+1):
        housing=[fact(s,month,'regional_shelter_balance',region)[0] for s in (n,h,o)]
        if housing[0]['Text'].get('service_receipt')==ident and housing[0]['Numbers'].get('service_admitted',0)>0 and first_admit is None:first_admit=month
        details=[]
        for s,board in zip((n,h,o),housing):
            labor=fact(s,month,'housing_labor_settled',region)[0];settlement=s['Batches'][str(month)]['Regions'][region]
            check(board['Numbers']['service_hosted']==board['Numbers'].get('service_admitted',0)+board['Numbers'].get('service_continued',0),'occupied places overlap')
            for key,value in board['Numbers'].items():
                if key.startswith('service_places_used/'):
                    paid=s['SignalPools'][key[len('service_places_used/'):]]
                    check(paid['Status']=='received' and paid['ReceivedMonth']<month and 0<=value<=paid['Values']['Numbers'].get('resident_places',0),'place use exceeds a delivered dedicated certificate')
            details.append({'housing':board,'actual_labor':labor,'region_settlement':settlement})
        fields={k:[x['region_settlement'][k] for x in details] for k in ['Produced','Consumed','AbleWorkers','Births','Deaths'] if len({x['region_settlement'][k] for x in details})>1}
        if fields:differences.append({'month':month,'actual_changed_fields':fields})
        timeline.append({'month':month,'normal':details[0],'withheld':details[1],'office_off':details[2]})
    check(first_admit is not None and receipt['ReceivedMonth']<first_admit,'no actual lodging after receipt')
    admission=next(x for x in timeline if x['month']==first_admit)
    check(admission['normal']['housing']['Numbers']['service_hosted']>admission['withheld']['housing']['Numbers']['service_hosted'],'cutting one certificate did not change actual same-place lodging')
    check(admission['normal']['housing']['Numbers']['service_hosted']>admission['office_off']['housing']['Numbers']['service_hosted'],'office feedback off still creates the same local place')
    def actual_tax(s):
        return {(x['StartMonth'],x['SettledMonth'],x['Destination'],x['Purpose']):x['Silver'] for x in s['FlowPools'].values() if x['Kind']=='tax' and x['Origin']==region and x['Status']=='settled' and m<x['StartMonth'] and x['SettledMonth']<=horizon}
    tax=[actual_tax(x) for x in (n,h,o)];public_returns=[x for x in n['SignalPools'].values() if x['Topic']=='local_recovery_return' and x['Source']=='region:'+region and x['SourceMonth']>m and x['SourceMonth']<=horizon and (ident in x['Values']['Refs'] or x['Values']['Numbers'].get('reported_service_released',0)>0)]
    result={'source':normal['source'],'seed':normal['seed'],'region':region,'original_receipt':receipt,'actual_completed_work':work,'actual_funding':funding,'prior_housing_reviews':evidence,'intervention':intervention,'frozen_prefix_equal_through_month':m,'horizon_months':horizon,'first_real_admission':first_admit,'actual_production_or_labor_differences':differences,'actual_same_region_tax_differs':tax[0]!=tax[1] or tax[0]!=tax[2],'later_local_office_feedback':public_returns,'timeline':timeline,'scope':'Paid work -> dedicated local certificate -> actual resident place -> reported use/release is tested. No worker, production, tax or migration benefit is inferred when actual fields are equal.'}
    (a.out/'same-local-receipt.json').write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    matched_failures=[x for x in failures if x!='office feedback cut removed original real funding']
    single_difference=[x for x in timeline if any(x['normal']['region_settlement'][k]!=x['withheld']['region_settlement'][k] for k in ['Produced','Consumed','AbleWorkers','Births','Deaths'])]
    office_difference=[x for x in timeline if any(x['normal']['region_settlement'][k]!=x['office_off']['region_settlement'][k] for k in ['Produced','Consumed','AbleWorkers','Births','Deaths'])]
    matched={'passed':not matched_failures,'source':normal['source'],'scope':'only the same already paid/worked local certificate is withheld','failures':matched_failures,'first_real_admission':first_admit,'later_actual_production_labor_difference_periods':len(single_difference),'later_actual_tax_differs':tax[0]!=tax[1],'full_livelihood_loop_signed':False}
    (a.out/'matched-single-receipt-checks.json').write_text(json.dumps(matched,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    summary={'matched_single_receipt':matched,'office_off_same_funding_gate':{'passed':'office feedback cut removed original real funding' not in failures,'scope':'broad office feedback toggle must not be described as a same-money uptake intervention when the original funding is absent','actual_production_labor_difference_periods':len(office_difference),'actual_tax_differs':tax[0]!=tax[2]},'passed':not failures,'source':normal['source'],'assertions':assertions,'failures':failures,'first_real_admission':first_admit,'actual_production_or_labor_difference_periods':len(differences),'actual_same_region_tax_differs':result['actual_same_region_tax_differs'],'housing_migration_or_full_livelihood_loop_signed':False}
    (a.out/'checks.json').write_text(json.dumps(summary,ensure_ascii=False,indent=2)+'\n',encoding='utf-8');print(json.dumps(summary,ensure_ascii=False));return int(bool(failures))
if __name__=='__main__':raise SystemExit(main())

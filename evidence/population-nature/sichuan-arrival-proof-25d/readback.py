#!/usr/bin/env python3
"""Read the original-archive matched, same-population one-receipt fork."""
import argparse
import gzip
import hashlib
import json
import os
from pathlib import Path

HERE=Path(__file__).resolve().parent
REPO=HERE.parents[2]
RULES='25d7c079b908355e530d9131b40cc8e23e222f05b2a8b32d0e61d923c78536ed'
NOTICE='stat/8/region%3Asouthwest/region%3Asichuan/migration_arrived/'

def read(p):
    with (gzip.open(p,'rt') if p.suffix=='.gz' else p.open()) as f:return json.load(f)
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def facts(row,topic,rid=None):return [f for fs in row['facts'].values() for f in fs if f['Topic']==topic and (rid is None or f['Subject']==rid)]
def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--source',type=Path,default=REPO.parent/'mature-response-evidence/net-livelihood/long/1644-ordinary/world.json.gz')
    ap.add_argument('--output',type=Path,default=HERE/'receipt.json')
    args=ap.parse_args();original=read(args.source)
    on=read(HERE/'reference-run/on.world.json.gz');off=read(HERE/'run/held.world.json.gz')
    states={'on':read(HERE/'reference-run/on.audit.json.gz')['data'],'held':read(HERE/'run/held.audit.json.gz')['data']}
    common=read(HERE/'run/common.M8.audit.json.gz')['data'];checks={}
    def need(ok,label):
        assert ok,label
        checks[label]=checks.get(label,0)+1
    need(original['rules_sha']==on['rules_sha']==off['rules_sha']==RULES,'same_frozen_rules')
    need(len(on['periods'])==len(off['periods'])==24,'actual_two_M24_branches')
    timing=[]
    for a,b in zip(on['periods'],original['periods']):
        for key in a:
            if key!='regions':need(a[key]==b[key],'reference_branch_matches_archived_period')
        for rid,r in a['regions'].items():
            for key,value in r.items():
                expected=b['regions'][rid][key]
                if a['period']==24 and key in ('PublicBacklog','PublicWorks') and value!=expected:
                    actual=states['on']['Domains']['public']['Rows'][rid]['Numbers'].get('backlog' if key=='PublicBacklog' else 'works',0)
                    need(expected==actual,'terminal_projection_cache_matches_actual_public_owner')
                    timing.append({'month':24,'region':rid,'field':key,'terminal_account_cache':value,'current_public_owner':actual,'long_projection_next_opening':expected})
                else:need(value==expected,'reference_branch_matches_archived_regional_field')
    need(states['on']['Interventions']==[] and len(states['held']['Interventions'])==1,'one_and_only_one_intervention')
    change=states['held']['Interventions'][0]
    need(change['Day']==240 and change['PoolId']==NOTICE,'one_pending_destination_notice_at_M8')
    need(common['SignalPools'][NOTICE]['Status']=='pending' and common['SignalPools'][NOTICE]['DueMonth']==9,'common_actual_pending_notice')
    reached=states['on']['SignalPools'][NOTICE];blocked=states['held']['SignalPools'][NOTICE]
    need(reached['Status']=='received' and reached['ReceivedMonth']==9 and blocked['Status']=='withheld','actual_notice_delivery_control')
    need(reached['Values']==blocked['Values'],'no_changed_arrival_payload')
    trip=next(f for f in common['FlowPools'].values() if f['Kind']=='migration' and f['Origin']=='southwest' and f['Destination']=='sichuan')
    for s in states.values():
        actual=s['FlowPools'][trip['Id']]
        need(actual['People']==1 and actual['PeopleGroups']=={'qualified':1} and actual['Status']=='settled' and actual['SettledMonth']==8,'same_actual_qualified_migrant_ticket')
    population_diffs=[];effects=[];labour_diffs=[]
    same_work_fields=('land_yield','household_consumed','workers','service_workers','sector_output','sector_used','sector_workers')
    for a,b in zip(on['periods'],off['periods']):
        m=a['period']
        for rid,r in a['regions'].items():
            need(r['people']==b['regions'][rid]['people'],'same_actual_people_in_every_region_month')
            for key in same_work_fields:need(r[key]==b['regions'][rid][key],'same_actual_food_consumption_and_production_labor')
            for key in ('grain','silver'):
                if r[key]!=b['regions'][rid][key]:effects.append({'month':m,'region':rid,'field':key,'on':r[key],'held':b['regions'][rid][key]})
        if m<=8:
            need(a['id']==b['id'] and a['input_hash']==b['input_hash'] and a['facts']==b['facts'],'both_branches_share_original_M8_prefix')
    def moves(state):
        keys=('Id','Origin','Destination','People','PeopleGroups','StartMonth','DueMonth','SettledMonth','Status')
        return sorted([{k:f[k] for k in keys} for f in state['FlowPools'].values() if f['Kind']=='migration'],key=lambda f:f['Id'])
    need(moves(states['on'])==moves(states['held']),'all_actual_migration_payloads_and_arrivals_same')
    quotes=[]
    for month in (13,14,15):
        key='stat/'+str(month)+'/region%3Asichuan/region%3Asouthwest/regional_offer/'
        a,b=(states[arm]['SignalPools'][key] for arm in ('on','held'))
        need(a['Values']['Numbers']['unit_price']==b['Values']['Numbers']['unit_price']==1,'same_actual_general_quote_price_one')
        need(a['SourceMonth']==b['SourceMonth']==month and a['ReceivedMonth']==b['ReceivedMonth']==month+1,'same_quote_delivery_timing')
        if month in (13,14):
            need(a['Values']['Numbers']['community_grain']==1 and a['Values']['Text']['arrival_source']==NOTICE and NOTICE in a['Values']['Refs'],'actual_limited_community_source_cites_arrival')
            need(b['Values']['Numbers'].get('community_grain',0)==0 and 'arrival_source' not in b['Values']['Text'],'withheld_arrival_removes_only_community_basis')
        quotes.append({'month':month,'on':a,'held':b})
    need(quotes[0]['on']['Values']['Numbers']['market_valid_until']==13,'ordinary_market_permit_expired_before_M15_purchase')
    need(quotes[1]['on']['Values']['Numbers']['grain']==0 and quotes[1]['on']['Values']['Text']['market_channel']=='awaiting_market','M14_zero_is_normal_channel_not_no_physical_food')
    need(quotes[2]['on']['Values']['Numbers']['market_valid_until']==21,'M15_ordinary_market_renewed')
    def trades(d,purpose=None):
        return [{'arrival_month':row['period'],'flow':f} for row in d['periods'] for f in row['actual_settlements'] if f['Kind']=='trade' and f['Origin']=='sichuan' and f['Destination']=='southwest' and (purpose is None or f['Purpose']==purpose)]
    community=trades(on,'community_exchange')
    need([(r['flow']['StartMonth'],r['arrival_month'],r['flow']['Grain'],r['flow']['Silver']) for r in community]==[(15,16,1,1),(16,17,1,1)],'two_actual_community_grain_and_cash_contracts')
    need(trades(off,'community_exchange')==[],'no_community_contracts_after_single_receipt_cut')
    a=next(f for r in on['periods'] for f in r['actual_settlements'] if f['Kind']=='trade' and f['Origin']=='sichuan' and f['Destination']=='southwest' and f['StartMonth']==17)
    b=next(f for r in off['periods'] for f in r['actual_settlements'] if f['Kind']=='trade' and f['Origin']=='sichuan' and f['Destination']=='southwest' and f['StartMonth']==17)
    need(a['Purpose']==b['Purpose']=='licensed_market' and a['Grain']==a['Silver']==2 and b['Grain']==b['Silver']==4,'actual_ordinary_replacement_purchase_at_same_unit_price')
    need(a['SettledMonth']==b['SettledMonth']==18,'replacement_delivery_is_actual_M18')
    for m in range(18,25):
        for rid in on['periods'][m-1]['regions']:
            need(on['periods'][m-1]['regions'][rid]['grain']==off['periods'][m-1]['regions'][rid]['grain'],'regional_food_stocks_rejoin_from_M18')
    for m in range(19,25):
        for rid in on['periods'][m-1]['regions']:
            need(on['periods'][m-1]['regions'][rid]['silver']==off['periods'][m-1]['regions'][rid]['silver'],'regional_cash_rejoins_from_M19')
    qualification=[];office={}
    for arm,d in [('on',on),('held',off)]:
        r=d['periods'][8]
        f=facts(r,'region_social_settled','sichuan')[0]
        need(f['Numbers']['qualified']==41 and f['Numbers']['migration_in']==1 and f['Numbers']['new_qualifications']==0,'true_arrival_qualification_in_next_social_cutoff')
        need(f['Numbers']['qualified_service_workers']==7 and f['Numbers']['clerical_service_workers']==0,'qualification_does_not_invent_an_extra_specialist_seat')
        qualification.append({'arm':arm,'M9_social':f,'M8_source_social':facts(d['periods'][7],'region_social_settled','southwest')[0]})
        state=states[arm];sf=state['Domains']['public']['Rows']['selection/sichuan']['Numbers']
        need(sf.get('credits',0)==sf.get('passed',0)==0,'county_has_no_appointment_or_exam_credit')
        missing={topic:sum(len(facts(row,topic,'sichuan')) for row in d['periods']) for topic in ('local_qualification_examined','local_officers_appointed','clerical_training_completed','regional_register_surveyed','private_wage_settled','worker_food_purchased','worker_food_consumed')}
        need(all(n==0 for n in missing.values()),'no_arrival_attributable_office_or_private_wage_certificate')
        sources=[s for s in state['ServiceAccounts'].values() if s['Region']=='sichuan']
        office[arm]={'actual_county_office_hours':sum(batch.get('OfficeHoursUsed',{}).get('sichuan',0) for batch in state['Batches'].values()),
            'actual_economic_office_hours':sum(batch.get('EconomyOfficeHoursUsed',{}).get('sichuan',0) for batch in state['Batches'].values()),
            'actual_funded_service_terms_from_sichuan':sources,'no_individual_allocation':missing}
    need(office['on']['actual_county_office_hours']==office['held']['actual_county_office_hours']==2,'existing_county_work_is_not_erased_or_attributed_to_arriver')
    need(office['on']['actual_economic_office_hours']==office['held']['actual_economic_office_hours']==7,'existing_economic_work_unchanged')
    need(sum(s['Worked'] for s in office['on']['actual_funded_service_terms_from_sichuan'])==sum(s['Worked'] for s in office['held']['actual_funded_service_terms_from_sichuan'])==3,'existing_funded_service_work_unchanged_and_not_a_migrant_job')
    group_food={arm:{topic:[{'month':row['period'],'fact':f} for row in d['periods'] for f in facts(row,topic)]
        for topic in ('worker_food_purchased','worker_food_consumed','private_wage_settled')} for arm,d in [('on',on),('held',off)]}
    need(all(not values['worker_food_purchased'] and not values['worker_food_consumed'] for values in group_food.values()),'no_changed_actual_worker_group_food')
    need(group_food['on']['private_wage_settled']==group_food['held']['private_wage_settled'],'no_changed_real_private_payroll_elsewhere')
    need(on['conservation']==off['conservation'],'both_world_conservation_totals_match')
    payments={arm:[{'month':r['period'],'flow':f} for r in d['periods'] for f in r['actual_settlements'] if f['Kind']=='payment' and f['Origin']=='southwest' and f['Destination']=='sichuan' and f['StartMonth']>=15] for arm,d in [('on',on),('held',off)]}
    selected=[]
    for month in (8,9,15,16,17,18,19,24):
        selected.append({'month':month,'on':{rid:on['periods'][month-1]['regions'][rid] for rid in ('southwest','sichuan')},
            'held':{rid:off['periods'][month-1]['regions'][rid] for rid in ('southwest','sichuan')},
            'on_market_choices':facts(on['periods'][month-1],'aggregate_market_choice','southwest'),
            'held_market_choices':facts(off['periods'][month-1],'aggregate_market_choice','southwest')})
    preserved={
        'continuation-1644-s0-m144/on.world.json.gz':'31592c2fa6ecc8cbdb1ad853722d699aaae3bc20dc90d359149a0cf648fad7d7',
        'continuation-1644-s0-m144/off.world.json.gz':'d494447a012ff36cb80b3954ef3592039fdf8910ae02daaacebfcbaf2ed937b3',
        'continuation-1644-s0-m144/on.final.mms':'1e186408a5166c93e62231a55e7d522fc8a7546b23befd06967b505ae3779e20',
        'continuation-1644-s0-m144/off.final.mms':'9a5f138f1e536f4bcd23105a2005a600921de6ca6890719878e8c5391bc5d566',
        'continuation-1644-s0-m144/monthly-evidence.json':'4c143e69a7ace8b8efe92f03504654f128b0bc9d1f48dd1454b4feddd6fc77df',
        'm58-passenger-cut-s29/held.trajectory.json.gz':'6b9538b5c4e9fa367e1a5ac61655ff3f4147abd27fc380386f9160ebe235678f',
        'm58-passenger-cut-s29/held.audit.json.gz':'9b7f45483b9af8685df46620defb4038be00c560246bce750dfa83d3286f2de7',
        'm58-passenger-cut-s29/held.mms':'f44fb8787a9adbea5f2e928e0d6005dbf7163b7e89932b6a743f6767b4e2d081'}
    for name,expected in preserved.items():need(sha(REPO/'evidence/nat-qualification-transport'/name)==expected,'preexisting_untracked_main_artifacts_unchanged')
    manifest={os.path.relpath(args.source,REPO):sha(args.source)}
    for folder in ('run','reference-run','prefix-diagnostic'):
        for p in sorted((HERE/folder).iterdir()):
            if p.is_file():manifest[os.path.relpath(p,REPO)]=sha(p)
    result={'rules':RULES,'core_sha256':'da3e09e8355ae962f8b9771e54725ba87d594e4496faee26ca3f3ea13afc3bd0','source_commit':'2be8f03',
        'scope':'same ordinary 1644/0 M8 native; only one pending destination arrival receipt withheld; actual original trip/skill/people remain',
        'exit_codes':{'initial_all_projection_check':134,'diagnostic_all_projection_check':134,'held_branch_M24':0,'reference_branch_M24':0},
        'check_failure_explanation':'No intervention had executed in the failed checks. Only terminal PublicBacklog caches differed; actual owner states match the long trajectory next-opening values.',
        'checks':checks,'assertions':sum(checks.values()),'inputs':manifest,'preserved_untracked_artifacts':preserved,
        'on_state_M24':on['state_sha256'],'held_state_M24':off['state_sha256'],'same_population_region_months':456,
        'common_actual_trip':trip,'normal_delivered_receipt':reached,'held_receipt':blocked,
        'prefix_projection_timing':read(HERE/'run/prefix-projection-timing.json'),'terminal_projection_timing':timing,
        'actual_prices_and_channel_conditions':quotes,'actual_community_arrivals':community,'actual_community_cash_returns':payments,
        'actual_replacement_purchase':{'on':a,'held':b},'actual_stock_and_cash_differences':effects,
        'same_actual_consumption_and_output':True,'same_qualified_arrival_and_limited_seats':qualification,'actual_work_and_missing_attribution':office,
        'selected_monthly_raw_records':selected,'actual_worker_group_food_and_payroll':group_food,
        'limits':['Both general quote prices are one; the difference is the bounded community channel when normal market permission expired or awaited renewal, not a claimed price discount.',
            'Two early one-grain contracts disappear; a later ordinary purchase grows from two to four and physically catches up at M18, cash at M19.',
            'All population, actual resident consumption, grain production and reported production labour match through M24. No extra nutrition or production benefit is claimed.',
            'The migrant is one synthetic resident unit with actual general qualification. No occupation, employer or wage recipient identity links that unit to regional output or to existing service terms.',
            'Actual county and government work exists. No claim is made that the destination has no jobs; only newcomer-specific appointment or private pay is unproved.',
            'HostHistory uses a bounded historical arrival contact, not a continuously identified surviving worker cohort. It cannot serve as current wage-group presence or permanent residence proof.',
            'No shared rules, opening balances, prices, persons or history weights were changed. No statement extends the counterfactual beyond M24.']}
    args.output.write_text(json.dumps(result,ensure_ascii=False,indent=2,sort_keys=True)+'\n')
    print(json.dumps({'assertions':result['assertions'],'same_population_region_months':456,'early_community_grain_on_held':[2,0],
        'replacement_grain_on_held':[2,4],'consumption_and_output_changed':False,'receipt_sha256':sha(args.output)},ensure_ascii=False))
if __name__=='__main__':main()

#!/usr/bin/env python3
"""Independent readback of final attribution exports vs preserved physical ledgers. Does not run a World."""
import argparse,collections,gzip,hashlib,json
from pathlib import Path
RULES='240d40e8b8009c27f72ebf8ce25a16cf62926f8f352646f7f5604dd4bda8a75a'
DLL='7b49aa6c9a98d3dd34ef6eda1749ce841ec58ade2eba0ea9fd29b24d1b4e4d40'
OLD='25d7c079b908355e530d9131b40cc8e23e222f05b2a8b32d0e61d923c78536ed'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def n(f,k):return f.get('Numbers',{}).get(k,0)
def semantics(f):return tuple(f[k]for k in('Kind','Origin','Destination','Grain','Silver','Fiber','People','StartMonth','DueMonth','SettledMonth'))+(tuple(f['Route']),)
def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('--new',type=Path,required=True);p.add_argument('--prior',type=Path,required=True);p.add_argument('--out',type=Path,required=True);a=p.parse_args();a.out.mkdir(exist_ok=False);checks=[];cases={};inputs={}
 def need(v,why):
  checks.append({'passed':bool(v),'why':why})
  if not v:raise AssertionError(why)
 configs=[('1644-0-ordinary','1644-ordinary',144),('1644-29-ordinary','1644-s29',144),('1640-0-ordinary','1640-ordinary',72),('1640-0-pressure','1640-pressure',72),('1640-0-buffer','1640-buffer',72)]
 for name,old_name,length in configs:
  new_path=a.new/name/'world.json.gz';old_path=a.prior/('long'if length==144 else'matrix')/old_name/'world.json.gz';new_meta=json.loads(new_path.with_name('world.json.metadata.json').read_text());old_meta=json.loads(old_path.with_name('world.json.metadata.json').read_text());d=json.loads(gzip.decompress(new_path.read_bytes()));old=json.loads(gzip.decompress(old_path.read_bytes()));need(d['rules_sha']==new_meta['rules']==RULES and new_meta['core_dll_sha256']==DLL,name+' actual new source and DLL');need(old['rules_sha']==old_meta['rules']==OLD,name+' reference is separately identified prior production, not same-version control');
  for label,path,raw,meta in [('new',new_path,d,new_meta),('prior',old_path,old,old_meta)]:need(sha(path)==meta['sha256']and raw['state_sha256']==meta['end'],name+'/'+label+' original raw hash and terminal binding');inputs[name+'/'+label]={'raw_sha256':sha(path),'metadata_sha256':sha(path.with_name('world.json.metadata.json')),'state':raw['state_sha256']}
  by={b['period']:b for b in d['periods']};before={b['period']:b for b in old['periods']};need(list(by)==list(before)==list(range(1,length+1)),name+' all declared periods, no partial tail');opening=json.loads((a.new/name/'opening.json').read_text())['opening'];need(len(opening['Regions'])==19,name+' official 19-region opening');
  # Same selected parameters/initial material world: the longer old run inherited its
  # options from the sealed72-month native save, so compare the actual opening too.
  old_open=a.prior/'matrix'/old_name/'opening.json';need(opening==json.loads(old_open.read_text())['opening'],name+' entire actual opening equals preserved native baseline')
  flows={f['Id']:f for b in by.values()for f in b['actual_settlements']};pays=collections.Counter();records=[];wages=[];unknown=0;known=0
  for m,b in by.items():
   prior=before[m];need(b['regions']==prior['regions'],name+f' M{m} all exported regional people/food/cash/production/labour/control values equal prior rules');need(b['treasury']==prior['treasury']and b['private_holders']==prior['private_holders'],name+f' M{m} all actual exported treasury/private balances equal prior');need(sorted(map(semantics,b['actual_settlements']))==sorted(map(semantics,prior['actual_settlements'])),name+f' M{m} actual commodity/people/payment settlement payloads equal prior');
   fs=b['facts'].get('settlement',[]);paid=[f for f in fs if f['Topic']=='private_wage_settled'];at=[f for f in fs if f['Topic']=='production_attributed'];need(len(at)==len(paid),name+f' M{m} one attribution per actual pay, no attribution to other household output');need([{k:f[k]for k in('Topic','Subject','Numbers','Text')}for f in fs if f['Topic']!='production_attributed']==[{k:f[k]for k in('Topic','Subject','Numbers','Text')}for f in prior['facts'].get('settlement',[])],name+f' M{m} original settlement amount/holder payloads equal; version-specific source IDs are independently joined only within each version');
   for w in paid:pays[w['Text']['recipient']]+=n(w,'paid_silver');wages.append({'month':m,'fact':w})
   # This native set has no food purchase/use; all wage balances must remain the sum
   # of actual earlier payroll, including past unknown-material work.
   need(not any(f['Topic']in('worker_food_purchased','worker_food_consumed')for f in fs),name+f' M{m} no native food event falsely inferred from an attributed job')
   for rid in opening['Regions']:
    h='wage:'+rid+':textile_workers';need(b['private_holders'][h]==pays[h],name+f' M{m}/{rid} actual wage purse balance is counted once')
   for f in at:
    w=next(w for w in paid if w['Basis']==f['Refs'][0]);rid=f['Subject'];t=f['Text'];need(t['operator']==t['input_holder']==t['output_holder']==rid and t['worker_holder']==w['Text']['recipient']and t['rights']=='regional_operating_account'and t['output_sale']=='unobserved',name+f' M{m} regional custody is not private machine/title/sale ownership');need(n(f,'as_of')==m and n(f,'input_units')==n(f,'worked_hours')==n(f,'output_units')==n(f,'paid_silver')==n(w,'paid_silver')and n(f,'input_units')==n(w,'fiber_used')and n(f,'input_units')<=n(f,'batch_cotton_used'),name+f' M{m} attributed paid subset matches actual wages/inputs without claiming total production');
    for ref in f['Refs'][1:]:
     g=flows[ref];need(g['Kind']=='fiber_trade'and g['Destination']==rid and g['SettledMonth']<m and g['Fiber']>0 and g['Silver']>0,name+f' M{m} material evidence is actual earlier same-holder arrival, not an offer')
    if n(f,'material_cost_known'):
     known+=1;need(n(f,'priced_input_min')==n(f,'priced_input_max')==n(f,'input_units')and n(f,'verified_material_and_wage')==n(f,'material_cost_silver')+n(w,'paid_silver'),name+f' M{m} known material-plus-wage is an informational sum, not another debit')
     receipt_prices={flows[ref]['Silver']//flows[ref]['Fiber']for ref in f['Refs'][1:]if flows[ref]['Silver']%flows[ref]['Fiber']==0}
     if len(receipt_prices)==1:need(n(f,'material_cost_silver')==next(iter(receipt_prices))*n(f,'input_units'),name+f' M{m} independently actual uniform receipt price matches paid material cost')
    else:unknown+=1;need('material_cost_silver'not in f['Numbers']and'verified_material_and_wage'not in f['Numbers'],name+f' M{m} unknown inputs do not turn into zero cost or fabricated profit')
    records.append({'month':m,'fact':f,'wage':w})
  cases[name]={'periods':length,'region_months':length*19,'state':d['state_sha256'],'actual_paid_silver':sum(n(x['fact'],'paid_silver')for x in wages),'actual_wage_events':len(wages),'known_cost_jobs':known,'unknown_cost_jobs':unknown,'attributions':records,'native_food_purchase_or_use':0,'physical_projection_equals_prior':True,'cross_version_compare':True,'actual_migrations':len([f for f in flows.values()if f['Kind']=='migration']),'migrants_not_assigned_to_payroll':True}
 result={'passed':True,'rules':RULES,'checks':checks,'input_sha256':inputs,'cases':cases,'region_months':sum(c['region_months']for c in cases.values()),'new_world_runs':0,'limitations':['Original full native simulations were run by INT; this receipt independently reads original exports only.','Original amount/holder payloads match, while opaque source/batch IDs differ across versions; no byte-identical old/new receipt claim.','Physical equivalence across versions is an observation; the separate short actual-World attribution on/off fixture supplies the same-DLL single-flag counterfactual.','Known paid material cost is not verified private machine ownership, complete operating overhead, a later sale or realized yarn profit.','Unknown cost remains absent. No native worker-food, sustained paid renewal, individual migrant employer or retention claimed.','Full raw acquisition buckets/Industry are not exported in CLI; finite native/controlled host provides the stronger ledger detail.']}
 (a.out/'proof.json').write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n');print(json.dumps({'passed':True,'checks':len(checks),'region_months':result['region_months'],'new_world_runs':0,'cases':{k:{'paid':v['actual_paid_silver'],'known':v['known_cost_jobs'],'unknown':v['unknown_cost_jobs']}for k,v in cases.items()}}))
if __name__=='__main__':main()

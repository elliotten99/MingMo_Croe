"""Read the existing authoritative C# opening and derived SQLite; never advance World.
This evidence/check projection is not a second historical catalogue or preset engine.
"""
import argparse, hashlib, json, sqlite3, subprocess, sys
from pathlib import Path
BASE='8a37a6ecfb45ff9bc116f6c26071f6288914d7c4'
RULES='6d4ee42586711f6756a63d22afdcf11fa37c1067a6e1c9d942d160e23ac95762'
SOURCE_IDS=['chen_jiru_seasonal_credit','ming_huidian_registers','grain_carriage','jianghuai_drought','jieyang_1641_earthquake']
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def call(cmd):
 r=subprocess.run([str(x) for x in cmd],capture_output=True,encoding='utf-8')
 return r.returncode,r.stdout,r.stderr
def need(x,m):
 if not x:raise AssertionError(m)
def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('--repo',type=Path,default=Path(__file__).resolve().parents[2]);p.add_argument('--dotnet',required=True,type=Path);p.add_argument('--cli',required=True,type=Path);p.add_argument('--out',type=Path,required=True);a=p.parse_args();repo=a.repo.resolve();out=a.out.resolve();out.mkdir(parents=True,exist_ok=True);raw=out/'raw';raw.mkdir(exist_ok=True)
 # All runtime outputs are under the caller-selected owned data folder. No simulation API is called.
 rc,calculated,err=call([sys.executable,repo/'tools/core_identity.py']);need(rc==0 and calculated.strip()==RULES,'Wrong core source identity')
 need(call(['git','-C',repo,'diff',BASE,'--','src','tools'])[1]=='','Shared executable/query paths changed from the designated baseline')
 exports={}
 for year in range(1627,1645):
  rc,text,err=call([a.dotnet.resolve(),a.cli.resolve(),'--start-year',year,'--content-pack']);need(rc==0,err);obj=json.loads(text);need(obj['rules_source']==RULES,'Wrong official CLI rules')
  need(len(obj['opening']['Regions'])==19,'Unexpected map coverage');(raw/f'opening-{year}.json').write_text(text,encoding='utf-8');exports[year]=obj
 opening=exports[1640]['opening'];rows=opening['Evidence']
 for sid in SOURCE_IDS:need('source/'+sid in rows,'Missing existing source '+sid)
 for sid in ('chen_jiru_seasonal_credit','ming_huidian_registers'):
  n=rows['source/'+sid]['Numbers'];need('source_year_first' not in n and 'source_year_last' not in n,'Undated source became a historical zero/year')
 need(rows['source/jieyang_1641_earthquake']['Text']['evidence_class']=='secondary','Quake grade upgraded')
 need(rows['source/jieyang_1641_earthquake']['Text']['required_locality']=='广东揭阳东材料样区','Quake scope broadened')
 db=raw/'opening.sqlite';rc,text,err=call([sys.executable,repo/'tools/world_reference.py','build','--cli',a.cli.resolve(),'--dotnet',a.dotnet.resolve(),'--first','1627','--last','1644','--output',db]);need(rc==0,err);counts=json.loads(text)
 before=digest(db);queries=[]
 cases=[('chen-undated',['--id','source/chen_jiru_seasonal_credit'],1),('chen-not-exact-1640',['--id','source/chen_jiru_seasonal_credit','--source-year','1640'],0),
 ('register-norm-undated',['--id','source/ming_huidian_registers'],1),('register-not-local-1640',['--id','source/ming_huidian_registers','--source-year','1640'],0),
 ('register-Chinese-alias',['--term','大明会典'],1),('grain-original-year',['--id','source/grain_carriage','--source-year','1629'],1),
 ('grain-not-1640',['--id','source/grain_carriage','--source-year','1640'],0),('quake-dated-secondary',['--id','source/jieyang_1641_earthquake','--source-year','1641','--grade','secondary'],1),
 ('quake-not-primary',['--id','source/jieyang_1641_earthquake','--grade','primary'],0),('quake-not-1640',['--id','source/jieyang_1641_earthquake','--source-year','1640'],0),
 ('quake-local-binding',['--id','source/jieyang_1641_earthquake','--region','lingnan'],1),('quake-not-shuntian',['--id','source/jieyang_1641_earthquake','--region','shuntian'],0),
 ('quake-Chinese-alias',['--term','揭阳1641地震'],1),('legal-empty-id',['--id','source/no_such_source'],0),('legal-empty-runtime-grade',['--grade','runtime_derived','--term','大明会典'],0)]
 for label,flags,expected in cases:
  cmd=[sys.executable,repo/'tools/world_reference.py','query',db,'--year','1640',*flags];rc,text,err=call(cmd);need(rc==0,err);value=json.loads(text);need(len(value['entries'])==expected,label+' query changed')
  queries.append({'id':label,'argv':[str(v) for v in cmd[2:]],'exit_code':rc,'entries':[{k:r[k] for k in ('id','grade','region','source_from','source_to','quality','locator','unit','sources')} for r in value['entries']],'expected_entries':expected,'status':'pass'})
 gaps=[]
 for label,year,flags in [('invalid-grade',1640,['--grade','not_an_existing_grade','--term','大明会典']),('unloaded-opening',1700,['--id','source/ming_huidian_registers'])]:
  cmd=[sys.executable,repo/'tools/world_reference.py','query',db,'--year',year,*flags];rc,text,err=call(cmd);value=json.loads(text) if text.strip().startswith('{') else None
  gaps.append({'id':label,'argv':[str(v) for v in cmd[2:]],'exit_code':rc,'response':value,'stderr':err,'status':'gap' if rc==0 and value and value.get('entries')==[] else 'changed_recheck','required':'Explicitly distinguish invalid filter / opening version not loaded from a valid query with zero matches; no shared tool fix in this data-only batch.'})
 with sqlite3.connect(db.resolve().as_uri()+'?mode=ro',uri=True) as conn:
  fk=list(conn.execute('PRAGMA foreign_key_check'));integrity=conn.execute('PRAGMA integrity_check').fetchone()[0];grades=[r[0] for r in conn.execute('SELECT DISTINCT grade FROM entry ORDER BY grade')];tables=[r[0] for r in conn.execute("SELECT name FROM sqlite_master WHERE type='table' ORDER BY name")]
  try:conn.execute('CREATE TABLE forbidden_write(x)');write_denied=False
  except sqlite3.OperationalError:write_denied=True
 need(not fk and integrity=='ok' and write_denied,'Readonly/index integrity');need(before==digest(db),'Research queries mutated the derived DB')
 # Field presence is observed, not an alternative implementation of activation.
 options=repo/'src/MingMo.Core/Contracts.cs';source=options.read_text();activation={'status':'not_implemented_in_designated_baseline','authority':'existing docs/WORLD_GATE_ONE.md; latest E decision relayed by engineering owner',
 'region_ids':list(opening['Regions']),'no_overseas_candidate_runtime_region':all(k not in opening['Regions'] for k in ('taiwan_south','taiwan_north','manila_luzon','kyushu_trade','macao','batavia','acapulco_entry')),
 'core_owner_confirmation':'prototype_owner: no new preset/activation API in this batch; MarketContacts and existing regional reports must not be treated as activation',
 'behavioral_cases':'Not run: missing public preset/contact API. This script does not simulate or initialize any uncontacted region.',
 'required_cases':['Repeated year/month preset reads, map reveal and rumor reads leave world hash/time/resources/queue/known unchanged.',
 'Uncontacted next month selects that new month preset; no autonomous orders, settlements or feedback.',
 'Actual contact initializes once from the applicable preset version/month, with contact basis and explicit asset-scope inclusion ledger.',
 'Existing actual money/goods relation means active; contradictory uncontacted status is rejected.',
 'After activation, preset edits cannot overwrite real accounts, in-transit commitments or history; restart does not reinitialize.',
 'A missing/overlapping/wrong-month preset or unknown source/unit fails explicitly; it does not silently mean zero or activate.',
 'Knowledge remains recipient/time bound; engine access to a preset does not reveal it to every actor.'],
 'no_threshold_or_new_world_logic':True}
 result={'view':'derived_data_feedback_evidence','base_commit':BASE,'rules_sha':RULES,'content_version':opening['Version'],'evidence_version':rows['source/grain_carriage']['Text']['version'],
 'cli_sha256':digest(a.cli.resolve()),'core_dll_sha256':digest(a.cli.resolve().parent/'MingMo.Core.dll'),'source_file_sha256':{f:digest(repo/f) for f in ('src/MingMo.Core/OpeningEvidence.cs','src/MingMo.Core/Contracts.cs','tools/world_reference.py')},
 'authority':'C# Opening.Evidence is the only content authority; SQLite and this report are disposable projections, not new source/parameter truth.',
 'opening_years':list(exports),'opening_exports_sha256':{str(y):digest(raw/f'opening-{y}.json') for y in exports},'counts':counts,'integrity':integrity,'foreign_key_violations':fk,'readonly_write_denied':write_denied,'database_sha256_before':before,'database_sha256_after':digest(db),'grades_in_this_release':grades,'tables':tables,
 'static_library_contains_runtime_tables':bool(set(tables)&{'SignalPools','Known','event_log','account'}),'queries':queries,'query_interface_gaps':gaps,
 'existing_sources':{sid:{'Text':rows['source/'+sid]['Text'],'Numbers':rows['source/'+sid]['Numbers'],'Refs':rows['source/'+sid]['Refs']} for sid in SOURCE_IDS},'contact_contract':activation,'new_world_advances':0}
 (out/'query-results.json').write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
 print(json.dumps({'output':str(out/'query-results.json'),'years':len(exports),'valid_query_cases':len(queries),'interface_gaps':[(g['id'],g['exit_code']) for g in gaps],'integrity':integrity,'foreign_keys':len(fk),'read_only_hash_equal':before==digest(db),'new_world_advances':0},ensure_ascii=False))
if __name__=='__main__':main()

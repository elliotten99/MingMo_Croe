#!/usr/bin/env python3
"""Read the separately versioned final shelter evidence; no simulation."""
import argparse,gzip,hashlib,json
from pathlib import Path
NAMES={"on":"feedback-final-98a-no-cabinet","held":"feedback-final-98a-one-local-receipt","off":"feedback-final-98a-no-local-shelter"}
SOURCE="226453a96e35e65e5aa83446dfc86261392d0a90b018f5057266318972c08186"
FIELDS={"region_social_settled":("people","care_workers","students","teachers","public_labor_used","service_workers","qualified_service_workers","productive_workers","household_formation_workers"),
"housing_labor_settled":("unhoused_stayers","workers_lost","workers_before","workers_after","source_month"),
"industrial_labor":("workers","land_labor_used","bast_establishment_workers","agricultural_workers"),
"region_environment_settled":("production","need","consumed","able_workers","water_need","water_used","hunger_shortfall"),
"regional_shelter_balance":("as_of","people","housing_capacity","capacity_shortfall","kin_hosted","service_hosted","unsheltered")}
def require(ok,why):
 if not ok:raise ValueError(why)
def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument("--qa-root",type=Path,required=True);p.add_argument("--out",type=Path,required=True);a=p.parse_args();cases={}
 for name,folder in NAMES.items():
  path=a.qa_root/folder/"pressure/world.json.gz";before=path.stat();raw=path.read_bytes();d=json.loads(gzip.decompress(raw));after=path.stat()
  require((before.st_size,before.st_mtime_ns)==(after.st_size,after.st_mtime_ns),"input changed during reading")
  require(d["source"]==SOURCE and max(map(int,d["world"]["Batches"]))==d["months"],"source or cutoff mismatch")
  frames=[]
  for m in range(51,d["months"]+1):
   q=d["world"]["Batches"][str(m)];row={"month":m,"batch":q["Id"]}
   for topic,keys in FIELDS.items():
    dom="economy" if topic=="regional_shelter_balance" else "environment"
    fs=[f for f in q["Facts"][dom] if f["Topic"]==topic and f["Subject"]=="lingnan"]
    require(len(fs)==1,"missing local fact "+topic);f=fs[0]
    row[topic]={"numbers":{k:f["Numbers"][k] for k in keys},"basis":f["Basis"],"refs":f["Refs"]}
   row["completed_public_work"]=[f for f in q["Facts"].get("public",[]) if f["Topic"]=="local_recovery_completed" and f["Subject"]=="lingnan"]
   frames.append(row)
  cases[name]={"source":d["source"],"input":str(path),"gzip_sha256":hashlib.sha256(raw).hexdigest(),"months":d["months"],"state_sha256":d["state_sha256"],"options":d["options"],"interventions":d["world"]["Interventions"],"frames":frames}
 require(cases["on"]["options"]==cases["held"]["options"],"single receipt pair changed options")
 require(len(cases["held"]["interventions"])==1 and cases["held"]["interventions"][0]["PoolId"]=="stat/51/region%3Alingnan/region%3Alingnan/local_recovery_return/","not the intended single source receipt cut")
 pairs={}
 for name in ("held","off"):
  end=min(cases["on"]["months"],cases[name]["months"]);left={r["month"]:r for r in cases["on"]["frames"]};right={r["month"]:r for r in cases[name]["frames"]};changes=[]
  for m in range(54,end+1):
   u=left[m]["region_environment_settled"]["numbers"];v=right[m]["region_environment_settled"]["numbers"]
   diff={k:[u[k],v[k]] for k in u if u[k]!=v[k]}
   if diff:changes.append({"month":m,"physical_differences":diff,"public_labor":[left[m]["region_social_settled"]["numbers"]["public_labor_used"],right[m]["region_social_settled"]["numbers"]["public_labor_used"]],"housing_work_loss":[left[m]["housing_labor_settled"]["numbers"]["workers_lost"],right[m]["housing_labor_settled"]["numbers"]["workers_lost"]]})
  pairs[name]={"start":54,"end":end,"physical_differences":changes}
 out={"source":SOURCE,"scope":"read-only same-region final shelter effects; separate from baseline Core6d evidence","cases":cases,"comparisons":pairs,
      "limits":["hosted people and released beds are not automatically released workers","held receipt run ends at month63, not month72","public_labor_used is allocation; only local_recovery_completed is proof of completed service"]}
 enc=json.dumps(out,ensure_ascii=False,indent=2,sort_keys=True)+"\n";a.out.parent.mkdir(parents=True,exist_ok=True);a.out.write_text(enc)
 print(json.dumps({"out":str(a.out),"sha256":hashlib.sha256(enc.encode()).hexdigest(),"cutoffs":{n:c["months"] for n,c in cases.items()},"status":"verified"},sort_keys=True))
if __name__=="__main__":main()

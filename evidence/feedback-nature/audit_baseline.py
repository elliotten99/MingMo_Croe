#!/usr/bin/env python3
"""Read QA's immutable 72-month worlds; no simulation or world mutation."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path

SOURCE="6d4ee42586711f6756a63d22afdcf11fa37c1067a6e1c9d942d160e23ac95762"

def need(x,why):
    if not x:raise ValueError(why)

def f(batch,topic,rid):
    rows=[x for x in batch["Facts"]["environment"] if x["Topic"]==topic and x["Subject"]==rid]
    need(len(rows)==1,f"missing/duplicate {topic}/{rid}")
    return rows[0]

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument("--input-dir",type=Path,required=True);p.add_argument("--out",type=Path,required=True);a=p.parse_args()
    run_bytes=(a.input_dir/"run.json").read_bytes();run=json.loads(run_bytes);results={}
    for name in ("ordinary","pressure","buffer"):
        path=a.input_dir/name/"world.json.gz";before=path.stat();packed=path.read_bytes();after=path.stat()
        need((before.st_size,before.st_mtime_ns)==(after.st_size,after.st_mtime_ns),"QA still writing input")
        need(hashlib.sha256(packed).hexdigest()==run["cases"][name]["raw_sha256"],"QA input hash mismatch")
        d=json.loads(gzip.decompress(packed));need(d["source"]==SOURCE and d["months"]==72,"wrong source/cutoff")
        w=d["world"];regions=d["opening"]["Regions"];bs=w["Batches"]
        need(len(regions)==19 and sorted(map(int,bs))==list(range(1,73)),"incomplete regional time slice")
        stock={rid:d["initial"][rid]["CareMedicine"] for rid in regions};used={rid:0 for rid in regions}
        checks=0;examples={};all_medicine=0;all_housing=0
        for month in range(1,73):
            q=bs[str(month)]
            for rid in regions:
                s=f(q,"region_social_settled",rid)["Numbers"];e=f(q,"region_environment_settled",rid)["Numbers"]
                pressure=f(q,"group_pressure",rid)["Numbers"];labor=f(q,"industrial_labor",rid)["Numbers"]
                housing=[x for x in q["Facts"]["environment"] if x["Topic"]=="housing_labor_settled" and x["Subject"]==rid]
                lost=housing[0]["Numbers"]["workers_lost"] if housing else 0
                allocated=labor["agricultural_workers"]+labor["workers"]+labor["land_labor_used"]+labor["bast_establishment_workers"]+lost
                need(allocated==s["productive_workers"],f"{name}/{month}/{rid}: farm/nonfarm/housing double allocation")
                roles=sum(s[k] for k in ("productive_workers","care_need","care_workers","students","teachers","public_labor_used","service_workers","qualified_service_workers","household_formation_workers"))
                need(roles<=s["working_age"],f"{name}/{month}/{rid}: occupied roles exceed real adults")
                delivery=[x for x in q["Facts"].get("nonfarm",[]) if x["Topic"]=="regional_supplies_delivered" and x["Subject"]==rid]
                incoming=sum(x["Numbers"].get("medicine",0) for x in delivery)
                medicine=s["medicine_used"];need(0<=medicine<=stock[rid],f"{name}/{month}/{rid}: medicine used before actual delivery")
                stock[rid]+=incoming-medicine;used[rid]+=medicine;all_medicine+=medicine;all_housing+=lost;checks+=1
                if month>1:
                    old=bs[str(month-1)];old_s=f(old,"region_social_settled",rid);old_e=f(old,"region_environment_settled",rid)
                    if "eligible_medicine_recovery" not in examples and old_s["Numbers"]["medicine_used"]>0 and old_e["Numbers"]["need"]>0 and old_e["Numbers"]["consumed"]==old_e["Numbers"]["need"] and pressure["frailty_recovered_bp"]>0:
                        earlier=[{"month":m,"fact":z} for m in range(1,month-1) for z in bs[str(m)]["Facts"].get("nonfarm",[]) if z["Topic"]=="regional_supplies_delivered" and z["Subject"]==rid and z["Numbers"].get("medicine",0)>0]
                        examples["eligible_medicine_recovery"]={"region":rid,"month":month,"batch":q["Id"],"previous_social":old_s,"previous_food":old_e,"recovery":f(q,"group_pressure",rid),"prior_to_used_medicine_deliveries":earlier[-3:]}
                for done in q["Facts"].get("public",[]):
                    if done["Topic"]!="local_recovery_completed" or done["Subject"]!=rid or done["Numbers"].get("care_units",0)<=0 or month==72:continue
                    nq=bs[str(month+1)];ns=f(nq,"region_social_settled",rid);ne=f(nq,"region_environment_settled",rid);np=f(nq,"group_pressure",rid)
                    if "public_care_without_food_recovery" not in examples and ns["Numbers"]["external_care_completed"]>0 and ne["Numbers"]["hunger_shortfall"]>0 and np["Numbers"]["frailty_recovered_bp"]==0:
                        examples["public_care_without_food_recovery"]={"region":rid,"completion_month":month,"effect_month":month+1,"completion_batch":q["Id"],"effect_batch":nq["Id"],"completed":done,"actual_effect_social":ns,"actual_effect_food":ne,"actual_effect_pressure":np,
                            "settled_source_funds":[w["FlowPools"][ref] for ref in done["Refs"] if ref in w["FlowPools"]]}
        for rid in regions:
            need(stock[rid]==w["Accounts"][rid]["CareMedicine"],"closing care medicine stock mismatch")
            need(used[rid]+d["initial"][rid]["MedicineConsumed"]==w["Accounts"][rid]["MedicineConsumed"],"medicine consumption meter mismatch")
        results[name]={"source":d["source"],"gzip_sha256":hashlib.sha256(packed).hexdigest(),"state_sha256":d["state_sha256"],"command":run["cases"][name]["command"],
            "region_months_verified":checks,"medicine_used":all_medicine,"housing_worker_months_lost":all_housing,"examples":examples,
            "closing_medicine_by_region":stock}
        del d,w,bs
    need(run_bytes==(a.input_dir/"run.json").read_bytes(),"QA manifest changed during reading")
    out={"base_commit":run["base_commit"],"source":SOURCE,"qa_core_dll_sha256":run["core_dll_sha256"],"qa_manifest_sha256":hashlib.sha256(run_bytes).hexdigest(),"cases":results,
        "region_months_verified":sum(x["region_months_verified"] for x in results.values()),"scope":"allocation and pharmacy custody are checked independently; examples are linked observations, not complete single-cause counterfactuals"}
    encoded=json.dumps(out,ensure_ascii=False,indent=2,sort_keys=True)+"\n";a.out.parent.mkdir(parents=True,exist_ok=True);a.out.write_text(encoded)
    print(json.dumps({"out":str(a.out),"sha256":hashlib.sha256(encoded.encode()).hexdigest(),"rows":out["region_months_verified"],"status":"passed"},sort_keys=True))

if __name__=="__main__":main()

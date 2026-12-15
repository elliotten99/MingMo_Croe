"""Run the released CLI and preserve comparable full-map trajectories. No simulator rules are defined here."""
import argparse
from collections import Counter, defaultdict
from concurrent.futures import ThreadPoolExecutor
import gzip
import hashlib
import json
from pathlib import Path
import subprocess
import tempfile
import time

def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f,"sha256").hexdigest()

def employment_summary(periods):
    totals=Counter()
    choices=Counter()
    exits=Counter()
    stages=Counter()
    for batch in periods:
        facts=defaultdict(list)
        for rows in batch["facts"].values():
            for row in rows:
                facts[row["Topic"]].append(row)
        def amount(topic,key):
            return sum(row["Numbers"][key] for row in facts[topic])
        def earned(row):
            units="output_units" if row["Text"].get("pay_basis")=="piece" else "worked_hours"
            return row["Numbers"][units]*row["Numbers"]["unit_wage"]
        for row in facts["employment_installment"]:
            if row["Numbers"]["received_silver"]!=row["Numbers"]["paid_silver"]:
                raise ValueError("Installment receipt mismatch: "+row["Basis"])
        spent=amount("worker_food_purchased","silver")+amount("employment_food_choice","silver_spent")
        observed=batch["employment"]
        receipts=amount("employment_installment","received_silver")
        for holder,w in observed["regional_wallets"].items():
            debits=sum(f["Numbers"]["silver"] for f in facts["worker_food_purchased"] if f["Text"]["buyer"]==holder)
            credits=sum(f["Numbers"]["paid_silver"] for f in facts["private_wage_settled"] if f["Text"]["recipient"]==holder)
            if w["closing_silver"]-w["opening_silver"]!=credits-debits:
                raise ValueError("Wage wallet mismatch: "+holder)
            receipts+=credits
        metrics=dict(regional_worked_hours=amount("private_wage_settled","worked_hours"),
            trial_spinning_periods=amount("employment_earned","worked_hours"),
            due_silver=sum(map(earned,facts["private_wage_settled"]+facts["employment_earned"])),
            paid_silver=amount("private_wage_settled","paid_silver")+amount("employment_installment","paid_silver"),
            received_silver=receipts,food_spent_silver=spent,
            purchased_grain=amount("worker_food_purchased","grain")+amount("employment_food_choice","grain_bought"),
            eaten_grain=amount("worker_food_consumed","grain")+amount("employment_food_choice","grain_eaten"))
        if any(observed[k]!=v for k,v in metrics.items()) or receipts!=metrics["paid_silver"]:
            raise ValueError(f'Employment totals disagree in period {batch["period"]}')
        totals.update(metrics)
        choices.update(observed["food_choices"])
        trials=facts["employment_trial"]
        stages.update(contact_decisions=len({f["Text"]["notice"] for f in trials}),
            applications=len({f["Text"]["notice"] for f in trials if f["Text"]["choice"]=="trial"}),
            eligible_group_entries=amount("production_choice","arrival_candidates"),
            agreements=len({f["Basis"] for f in facts["employment_agreement"]}),
            worked_agreements=len({f["Basis"] for f in facts["employment_earned"] if f["Numbers"]["worked_hours"]>0}),
            paid_installments=len({f["Basis"] for f in facts["employment_installment"] if f["Numbers"]["paid_silver"]>0}))
        for topic in ("private_wage_lapsed","private_wage_released","production_choice"):
            exits.update(topic+"/"+f["Text"].get("reason","unspecified") for f in facts[topic])
        exits.update("employment_trial/"+f["Text"]["choice"] for f in trials if f["Text"]["choice"]!="trial")
    return dict(totals,food_choices=choices,trial_stages=stages,
        stage_units="Per period: distinct trial notices, candidate group entries, agreement IDs and installment IDs. No headcount rates.",
        decision_reasons=exits)

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli",required=True,type=Path);parser.add_argument("--dotnet",default="dotnet")
    parser.add_argument("--out",type=Path,required=True)
    parser.add_argument("--world-baseline",choices=["monthly-legacy","daily-livelihood-v1","daily-qualification-v2","daily-employment-v3"])
    parser.add_argument("--years",type=int,default=4)
    parser.add_argument("--workers",type=int,default=2)
    parser.add_argument("--candidate-policies",action="store_true",help="Enable both review-only cabinet ranking and paid repair procurement across all cases.")
    parser.add_argument("--building-assets",action="store_true",help="Enable the regional building and group housing candidate throughout the full map.")
    parser.add_argument("--outcome-feedback",action="store_true",help="Run the candidate with joint housing and fiscal outcome feedback and their independent policy cuts.")
    args=parser.parse_args()
    if args.years<2 or not 1<=args.workers<=3:raise ValueError("Use at least two years and between one and three workers.")
    args.out.mkdir(parents=True,exist_ok=True)
    cli=[args.dotnet,str(args.cli.resolve())]
    core_path=args.cli.resolve().parent/"MingMo.Core.dll"
    cli_sha,core_sha=digest(args.cli),digest(core_path)
    horizon=args.years*360
    cases={
        "ordinary":(["--seed","0","--no-history"],horizon),
        "ordinary_seed7":(["--seed","7","--no-history"],horizon),
        "no_provisions":(["--seed","0","--no-history","--no-strategic-provision"],horizon),
        "no_diplomacy":(["--seed","0","--no-history","--no-diplomacy"],horizon),
        "historical_background":(["--seed","0","--opening-profile","jianghuai_shallow_storage"],horizon),
        "release_limited_buffer":(["--seed","0","--opening-profile","jianghuai_limited_water","--historical-pressure"],horizon),
        "pressure_supported":(["--seed","0","--opening-profile","jianghuai_shallow_storage","--historical-pressure"],horizon),
        "no_jianghuai_drought":(["--seed","0","--opening-profile","jianghuai_shallow_storage","--historical-pressure","--without-history-input","jianghuai.drought.v1"],horizon),
        "no_jieyang_quake":(["--seed","0","--opening-profile","jianghuai_shallow_storage","--historical-pressure","--without-history-input","jieyang.1641.infrastructure.v1"],horizon),
        "pressure_no_recovery":(["--seed","0","--opening-profile","jianghuai_shallow_storage","--historical-pressure","--no-local-recovery"],horizon)}
    single_cuts=[]
    if args.outcome_feedback:
        if not (args.candidate_policies and args.building_assets):
            parser.error("--outcome-feedback requires --candidate-policies and --building-assets for these comparisons")
        for original,control,cut in [
            ("ordinary","ordinary_no_receipt_order","--without-cabinet-receipt-order"),
            ("pressure_supported","pressure_no_receipt_order","--without-cabinet-receipt-order"),
            ("pressure_supported","pressure_no_shelter_request","--without-local-shelter-feedback"),
            ("pressure_supported","pressure_no_housing_uptake","--without-housing-uptake"),
        ]:
            flags,day=cases[original]
            cases[control]=([*flags,cut],day)
            single_cuts.append((original,control))
        flags,day=cases["pressure_supported"]
        cases["pressure_prior_cabinet"]=(list(flags),day)
        cases["pressure_prior_cabinet_no_shelter_request"]=([*flags,"--without-local-shelter-feedback"],day)
        single_cuts.extend([("pressure_supported","pressure_prior_cabinet"),
                            ("pressure_prior_cabinet","pressure_prior_cabinet_no_shelter_request")])
    def run(item):
        label,(flags,day)=item
        flags=list(flags)
        if args.world_baseline:flags.extend(["--world-baseline",args.world_baseline])
        if args.outcome_feedback:
            flags.append("--outcome-feedback")
        if args.building_assets:
            flags.append("--building-assets")
        if args.candidate_policies:
            flags.extend(["--repair-mode","purchase"])
            if label not in {"pressure_prior_cabinet","pressure_prior_cabinet_no_shelter_request"}:
                flags.append("--cabinet-opportunities")
        command=cli+["--start-year","1640",*flags,"--day",str(day),"--trajectory"]
        began=time.perf_counter()
        with tempfile.TemporaryFile() as temp:
            subprocess.run(command,stdout=temp,check=True)
            temp.seek(0);data=json.load(temp)
            file=args.out/(label+".json.gz")
            temp.seek(0)
            with file.open("wb") as raw,gzip.GzipFile(fileobj=raw,mode="wb",mtime=0,filename="") as out:
                while block:=temp.read(1024*1024):out.write(block)
        if args.world_baseline and data["world_baseline"]!=args.world_baseline:
            raise ValueError("CLI ignored requested world baseline")
        periods=data["periods"];assert len(periods)==day//30
        back=None
        for i,b in enumerate(periods,1):
            assert b["period"]==i and len(b["regions"])==19 and len(b["treasury"])>=6
            if back is not None:assert b["parent"]==back
            back=b["id"]
        opening=json.loads(subprocess.check_output(cli+["--start-year","1640",*flags,"--day","0"]))["conservation"]
        totals=data["conservation"]
        assert totals["silver"]==opening["silver"]
        assert totals["people"]==opening["people"]+totals["births"]-totals["deaths"]
        assert totals["grain"]==opening["grain"]+totals["produced"]-totals["consumed"]
        grants=[p for b in periods for p in b["provisions"]]
        traded=[q for b in periods for q in b["actual_settlements"] if q["Kind"]=="trade" and ("private:" in q["Origin"] or "private:" in q["Destination"])]
        events={}
        for b in periods:
            for rows in b["facts"].values():
                for f in rows:
                    key=f["Topic"]; x=events.setdefault(key,{"count":0,"first":b["period"],"last":b["period"],"places":set()})
                    x["count"]+=1;x["last"]=b["period"];x["places"].add(f["Subject"])
        for e in events.values():e["places"]=sorted(e["places"])
        return label,dict(rules_sha=data["rules_sha"],command=command[2:],day=day,sha256=digest(file),bytes=file.stat().st_size,
            wall_seconds=round(time.perf_counter()-began,2),state_sha256=data["state_sha256"],conservation=totals,
            at_end=periods[-1]["regions"],treasury=periods[-1]["treasury"],events=events,
            provisioning=dict(batches=len(grants),grain=sum(x["Grain"] for x in grants),silver=sum(x["Silver"] for x in grants)),
            world_baseline=data["world_baseline"],employment=employment_summary(periods),
            public_service_work=sum(sum(b["worked"].values()) for b in periods),
            merchant_trade=dict(batches=len(traded),grain=sum(p["Grain"] for p in traded)))
    with ThreadPoolExecutor(max_workers=args.workers) as pool:results=dict(pool.map(run,cases.items()))
    if len({row["rules_sha"] for row in results.values()})!=1 or (digest(args.cli),digest(core_path))!=(cli_sha,core_sha):
        raise ValueError("CLI or rule identity changed during trajectory verification")
    pairs=[("ordinary","no_provisions"),("ordinary","no_diplomacy"),("ordinary","ordinary_seed7"),
           ("historical_background","pressure_supported"),("pressure_supported","pressure_no_recovery")]
    contrasts={}
    for left,right in pairs:
        l,r=results[left],results[right]
        changes={k:[field for field in l["at_end"][k] if l["at_end"][k][field]!=r["at_end"][k][field]]
            for k in l["at_end"]}
        contrasts[left+"/"+right]={"regions":{k:v for k,v in changes.items() if v},
            "unchanged_regions":[k for k,v in changes.items() if not v],
            "treasuries":[k for k in l["treasury"] if l["treasury"][k]!=r["treasury"][k]]}
        assert any(changes.values()),(left,right,"no regional consequences")
    assert results["ordinary"]["provisioning"]["grain"]>0 and results["no_provisions"]["provisioning"]["grain"]==0
    assert results["ordinary"]["public_service_work"]>0 and results["no_provisions"]["public_service_work"]==0
    assert results["ordinary"]["events"].get("regional_compact_acknowledged",{}).get("count",0)>0
    assert "regional_compact_acknowledged" not in results["no_diplomacy"]["events"]
    for left,right in [("pressure_supported","no_jianghuai_drought"),("pressure_supported","no_jieyang_quake"),*single_cuts]:
        l,r=results[left],results[right]
        changes={k:[f for f in l["at_end"][k] if l["at_end"][k][f]!=r["at_end"][k][f]] for k in l["at_end"]}
        contrasts[left+"/"+right]={"regions":{k:v for k,v in changes.items() if v},
            "unchanged_regions":[k for k,v in changes.items() if not v],
            "treasuries":[k for k in l["treasury"] if l["treasury"][k]!=r["treasury"][k]]}
    quake="infrastructure_shock_received"
    assert results["pressure_supported"]["events"].get(quake,{}).get("count")==1
    assert quake not in results["no_jieyang_quake"]["events"] and quake not in results["ordinary"]["events"]
    destination=args.out/"index.json"
    destination.write_text(json.dumps({"cli_sha256":cli_sha,"core_sha256":core_sha,"cases":results,"comparisons":contrasts},ensure_ascii=False,sort_keys=True,indent=2)+"\n",encoding="utf-8")
    print(json.dumps({"cases":len(results),"contrasts":len(contrasts),"index":str(destination)}))

if __name__=="__main__":main()

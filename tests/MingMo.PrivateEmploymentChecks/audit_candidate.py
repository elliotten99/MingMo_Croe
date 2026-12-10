"""Reconcile wages to seller proceeds, actual industry and every regional cash balance."""
import argparse
from collections import Counter, defaultdict
import gzip
import hashlib
import json
from pathlib import Path


def require(ok,message):
    if not ok:
        raise ValueError(message)


def read_world(directory):
    path=directory/"world.json.gz"
    with gzip.open(path,"rt",encoding="utf-8") as stream:
        return json.load(stream),hashlib.sha256(path.read_bytes()).hexdigest()


def inspect(directory):
    world,archive=read_world(directory)
    by_id={p["Id"]:p for p in world["flows"]}
    notes={o["Id"]:o for o in world["notes"]}
    ordinary=Counter()
    for f in by_id.values():
        kind=f["Kind"]
        if kind not in {"payment","repair_payment"}:
            payer=f["Destination"] if kind in {"trade","fiber_trade","repair_purchase"} else f["Origin"]
            ordinary[(f["StartMonth"],payer)]-=f["Silver"]
        if f["SettledMonth"] and kind not in {"trade","fiber_trade","repair_purchase","repair_gift"}:
            ordinary[(f["SettledMonth"],f["Destination"])]+=f["Silver"]
    evidence=[]
    regional_totals=Counter()
    claimed=Counter()
    inspected=0
    for batch in world["rows"]:
        month=batch["month"]
        for provision in batch["Provisions"]:
            ordinary[(month,provision["Region"])]+=provision["Silver"]
            ordinary[(month,provision["Treasury"])]-=provision["Silver"]
        facts=[r["fact"] for r in batch["facts"]]
        for rid,local in batch["regions"].items():
            locations={f["Topic"]:f for f in facts if f["Subject"]==rid}
            paid=locations.get("private_wage_settled")
            reserved=locations.get("private_wage_reserved")
            released=locations.get("private_wage_released")
            pay=paid["Numbers"]["paid_silver"] if paid else 0
            hold=reserved["Numbers"]["reserved_silver"] if reserved else 0
            refund=released["Numbers"]["released_silver"] if released else 0
            require(hold==pay+refund and local["wage_close"]-local["wage_open"]==pay,
                    f"Public or private money replaced actual earned pay at {rid}/{month}")
            expected=local["opening"]["Silver"]+ordinary[(month,rid)]-pay
            require(local["closing"]["Silver"]==expected,f"Employer cash {rid}/{month}: wanted {expected}")
            inspected+=1
            if not paid:
                continue
            n=paid["Numbers"]
            src=paid["Text"]
            require(src["employer"]==rid and src["recipient"]==f"wage:{rid}:textile_workers" and
                    src["worker_group"]=="textile_workers" and src["task"]=="cotton_spinning","Actual party/task")
            require(n["unit_wage"]==1 and n["term_end"]==month and
                    n["worked_hours"]==n["paid_silver"]==n["output_units"]==n["fiber_used"] and
                    0<pay<=min(local["FiberUsed"],local["YarnProduced"],local["WorkersUsed"],local["NonfarmWorkers"]),
                    "Pay does not match physical hours, materials or output")
            funding={k.removeprefix("funding/"):v for k,v in n.items() if k.startswith("funding/")}
            require(sum(funding.values())==pay,"Source authorization differs from actual pay")
            sources={}
            for sid,value in funding.items():
                o=notes[sid]
                references=[by_id[i] for i in o["Values"]["Refs"] if i in by_id]
                prices=[p for p in references if p["Kind"]=="payment" and p["Destination"]==rid and
                        p["UnderlyingFiber"]>0 and p["Status"]=="settled" and p["SettledMonth"]==o["SourceMonth"]]
                require(sid in paid["Refs"] and o["Topic"]=="fiber_paid" and o["Status"]=="received" and
                        o["Recipient"]=="region:"+rid and o["SourceMonth"]<o["ReceivedMonth"]<month and
                        local["opening_receipts"].get("cotton_proceeds/"+sid,0)>=value and value>0 and prices,
                        "Wages drew on an unseen, spent or unrelated source")
                claimed[sid]+=value
                require(claimed[sid]<=sum(p["Silver"] for p in prices),"Actual remittance funded the same wages twice")
                sources[sid]={"amount":value,"received":o["ReceivedMonth"],"pools":[p["Id"] for p in prices]}
            choice=locations["private_wage_labor_available"]
            require(choice["Numbers"]["workers"]>=pay and choice["Basis"] in paid["Refs"],"Worker acceptance")
            feedback=world["rows"][month] if month<len(world["rows"]) else None
            next_evidence=None
            if feedback:
                next_evidence=next((r["fact"] for r in feedback["facts"] if r["fact"]["Subject"]==rid and
                                      r["fact"]["Topic"]=="private_wage_labor_available"),None)
                require(next_evidence is not None and next_evidence["Numbers"]["source_paid_silver"]==pay,
                        "Next local work decision lost actual wages")
            regional_totals[rid]+=pay
            evidence.append({"region":rid,"month":month,"pay":pay,"reservation":hold,"release":refund,
                             "wage_open":local["wage_open"],"wage_close":local["wage_close"],
                             "sources":sources,"actual_worker_group":src["recipient"],
                             "next_choice":next_evidence["Text"]["choice"] if next_evidence else None,
                             "next_willing":next_evidence["Numbers"]["workers"] if next_evidence else None})
    migration=[{"from":p["Origin"],"to":p["Destination"],"sent":p["StartMonth"],"arrived":p["SettledMonth"],
                "people":p["People"],"skills":p["PeopleGroups"]} for p in world["flows"] if p["Kind"]=="migration"]
    songjiang={k:sum(b["regions"]["songjiang"][k] for b in world["rows"]) for k in
              ("WorkersUsed","YarnProduced","ClothProduced","FiberUsed")}
    return {"mode":world["mode"],"source":world["rules"],"dll":world["dll"],"archive":archive,
            "end_state":world["endState"],"months":world["months"],"silver":world["totals"]["silver"],
            "regional_cash_balances_checked":inspected,"wage_total":sum(regional_totals.values()),
            "pay_by_region":dict(regional_totals),"actual_jobs":evidence,"songjiang":songjiang,"migrations":migration}


def verify_suzhou_fork(normal_dir,held_dir):
    n,_=read_world(normal_dir)
    h,_=read_world(held_dir)
    sid="stat/5/region%3Asuzhou/region%3Ajianghuai/fiber_paid/"
    fork=json.loads((held_dir/"fork.json").read_text())
    require(fork["month"]==5 and fork["source"]["Id"]==sid and fork["source"]["Status"]=="pending"
            and fork["source"]["Values"]["Numbers"]["silver"]==6 and n["rows"][:5]==h["rows"][:5] and
            len(n["Interventions"])==0 and len(h["Interventions"])==1,"Common pre-intervention world")
    flows=[{p["Id"]:p for p in w["flows"]} for w in (n,h)]
    notes=[next(o for o in w["notes"] if o["Id"]==sid) for w in (n,h)]
    require([o["Status"] for o in notes]==["received","withheld"] and notes[0]["ReceivedMonth"]==6 and
            notes[0]["Values"]==notes[1]["Values"],"Only the original sale notice was withheld")
    prices=[i for i in notes[0]["Values"]["Refs"] if i in flows[0] and flows[0][i]["Kind"]=="payment"]
    require(sum(flows[0][i]["Silver"] for i in prices)==6 and
            all(flows[0][i]==flows[1][i] and flows[0][i]["SettledMonth"]==5 for i in prices),
            "Withholding cannot undo the sale price")
    points=[w["rows"][11]["regions"]["jianghuai"] for w in (n,h)]
    require(points[0]["opening"]==points[1]["opening"] and points[0]["opening_receipts"]==points[1]["opening_receipts"]
            and points[0]["opening_receipts"]=={"cotton_proceeds/"+sid:1},"Physical remaining proceeds at M12")
    require([p["wage_close"]-p["wage_open"] for p in points]==[1,0] and
            [p["closing"]["Silver"] for p in points]==[66,67] and all(p["WorkersUsed"]==4 and
            p["FiberUsed"]==p["YarnProduced"]==2 for p in points),"Actual wages, employer balances and household substitution")
    choice=[next(f["fact"] for f in w["rows"][12]["facts"] if f["fact"]["Topic"]=="private_wage_labor_available"
                 and f["fact"]["Subject"]=="jianghuai") for w in (n,h)]
    require([f["Numbers"]["source_paid_silver"] for f in choice]==[1,0] and
            [f["Numbers"]["workers"] for f in choice]==[2,1],"Next willingness uses the accepted and paid shift")
    schedule=[]
    for w in (n,h):
        paid=[(m["month"],v["fact"]["Subject"],v["fact"]["Numbers"]["paid_silver"])
              for m in w["rows"] for v in m["facts"] if v["fact"]["Topic"]=="private_wage_settled"]
        schedule.append(paid)
    require(schedule==[[(7,"jianghuai",1),(12,"jianghuai",1),(18,"jianghuai",1)],
                       [(7,"jianghuai",1),(18,"jianghuai",1)]],"Actual monthly contracts or region changed")
    baskets=[[(p["StartMonth"],p["SettledMonth"],p["Origin"],p["Destination"],p["People"],p["PeopleGroups"])
              for p in w["flows"] if p["Kind"]=="migration"] for w in (n,h)]
    require(baskets[0]==baskets[1] and len(baskets[0])==5,"Different physical admissions")
    return {"notice":sid,"common_physical_sha":fork["physical"],"original_sale_settled_month":5,"original_silver":6,
            "cash_still_attributable_M12":1,"employer_open_M12":points[0]["opening"],
            "employer_close_silver_M12":[p["closing"]["Silver"] for p in points],
            "worker_close_silver_M12":[p["wage_close"] for p in points],
            "next_willing_M13":[f["Numbers"]["workers"] for f in choice],"new_contracts":schedule,
            "identical_real_movements":baskets[0]}


def release_prefix(candidate,trajectory):
    native,_=read_world(candidate)
    with gzip.open(trajectory,"rt",encoding="utf-8") as stream:
        other=json.load(stream)
    require(native["rules"]==other["rules_sha"]=="7e15f2d55b48ed91d6e47bca3afeb016a36615ed3acdb1dbfb9a3a3e8d9f1056"
            and other["seed"]==0 and other["start_year"]==1644 and len(other["periods"])>=36,
            "The independent official archive is a different world")
    count=0
    for b,c in zip(native["rows"],other["periods"]):
        require(b["month"]==c["period"],"Period mismatch")
        for rid,row in b["regions"].items():
            cli=c["regions"][rid]
            keys=(("People","people"),("Grain","grain"),("Silver","silver"),("Fiber","Fiber"),
                  ("Yarn","Yarn"),("Cloth","Cloth"),("MigrationIn","migration_in"),("MigrationOut","migration_out"))
            require(all(row["closing"][a]==cli[z] for a,z in keys),f"Official physical region {rid}/{b['month']}")
            count+=1
        ours=[f["fact"] for f in b["facts"] if f["fact"]["Topic"]=="private_wage_settled"]
        official=[f for f in c["facts"].get("settlement",[]) if f["Topic"]=="private_wage_settled"]
        require(ours==official,"Independent CLI payroll receipt mismatch")
    return {"official_archive_sha256":hashlib.sha256(trajectory.read_bytes()).hexdigest(),
            "official_terminal_state":other["state_sha256"],"official_months":len(other["periods"]),
            "matching_regional_periods":count,"matching_months":len(native["rows"])}


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory",type=Path,nargs="+")
    parser.add_argument("--suzhou-fork",action="store_true",help="Compare normal and one withheld Suzhou cotton remittance in that order")
    parser.add_argument("--official",type=Path,help="Independent standard 1644/0 CLI trajectory for the first (normal) arm")
    args=parser.parse_args()
    outputs={d.name:inspect(d) for d in args.directory}
    require(len({a["source"] for a in outputs.values()})==1 and len({a["dll"] for a in outputs.values()})==1,
            "Incompatible candidate fingerprints")
    if args.suzhou_fork:
        require(len(args.directory)==2,"Pass the normal and withheld 36-month archives")
        outputs["single_fork"]=verify_suzhou_fork(*args.directory)
    if args.official:
        outputs["official_prefix"]=release_prefix(args.directory[0],args.official)
    print(json.dumps(outputs,indent=2,sort_keys=True))

"""Read commercial income, actual work, worker spending and movement as separate outcomes."""
import argparse
from collections import Counter, defaultdict
import gzip
import hashlib
import json
from pathlib import Path

def sha(path):
    with path.open("rb") as fp:
        return hashlib.file_digest(fp,"sha256").hexdigest()

def read(folder):
    meta=json.loads((folder/"world.json.metadata.json").read_bytes())
    path=folder/"world.json.gz"
    if sha(path)!=meta["sha256"] or sha(folder/"final.mms")!=meta["save_sha256"]:
        raise ValueError("World or save digest differs")
    with gzip.open(path,"rt") as fp:
        world=json.load(fp)
    if world["rules_sha"]!=meta["rules"] or world["state_sha256"]!=meta["end"] or world["details"]:
        raise ValueError("Wrong core or opening")
    initial=json.loads((folder/"opening.json").read_bytes())["opening"]
    people=sum(r["People"] for r in initial["Regions"].values())
    cash=sum(r["Silver"] for r in initial["Regions"].values())+sum(p["TreasurySilver"] for p in initial["Polities"].values())
    totals=world["conservation"]
    if cash!=totals["silver"] or people+totals["births"]-totals["deaths"]!=totals["people"]:
        raise ValueError("Opening silver or population does not reconcile")
    wallets=Counter()
    food=Counter()
    summary=defaultdict(Counter)
    wages=defaultdict(list)
    buying=[]
    margins=[]
    investments=[]
    moves=[]
    qty_by_seller=Counter()
    for b in world["periods"]:
        m=b["period"]; era="M1-48" if m<=48 else "M49+"
        month_wages=Counter();reserved=Counter();released=Counter()
        before=wallets.copy()
        for f in b["facts"].get("settlement",[]):
            kind=f["Topic"];rid=f["Subject"];n=f["Numbers"]
            if kind=="private_wage_reserved":
                reserved[rid]+=n["reserved_silver"]
            elif kind=="private_wage_released":
                released[rid]+=n["released_silver"]
            elif kind=="private_wage_settled":
                if n["paid_silver"]!=n["worked_hours"] or n["fiber_used"]!=n["output_units"] or n["worked_hours"]<=0:
                    raise ValueError("Invalid actual production wage")
                wallets[f["Text"]["recipient"]]+=n["paid_silver"];month_wages[rid]+=n["paid_silver"]
                wages[rid].append([m,n["worked_hours"],n["paid_silver"]]);summary[era]["paid"]+=n["paid_silver"]
            elif kind=="commodity_margin_settled":
                if n["net_earnings"]!=max(0,n["verified_sales"]-n["cost_basis"])-n["loss_recovered"] or n["realized_loss"]!=max(0,n["cost_basis"]-n["verified_sales"]):
                    raise ValueError("Realized earnings do not reconcile")
                if n["net_earnings"]>0 or n["realized_loss"]>0:
                    margins.append([m,rid,f["Text"]["commodity"],n["actual_silver"],n["cost_basis"],n["net_earnings"],n["realized_loss"]])
                summary[era]["general_margin"]+=n["net_earnings"]
            elif kind=="merchant_reinvestment_settled":
                if n["paid_silver"]!=n["earned_silver"]+n["other_capital"] or n["earned_silver"]!=sum(v for k,v in n.items() if k.startswith("funding/")):
                    raise ValueError("Reinvestment draws unequal earned/principal sources")
                investments.append([m,rid,f["Text"]["supplier"],n["earned_silver"],n["other_capital"]]);summary[era]["reinvested"]+=n["earned_silver"]
            elif kind=="worker_food_consumed":
                holder=f["Text"]["holder"]
                if food[holder]<n["grain"] or n["regional_consumed"]<n["grain"]:
                    raise ValueError("Food use exceeds existing stored grain or existing residents' ration")
                food[holder]-=n["grain"];summary[era]["own_food_used"]+=n["grain"]
            elif kind=="worker_food_purchased":
                buyer=f["Text"]["buyer"];seller=f["Text"]["seller"]
                if (n["grain"]<=0 or n["grain"]*n["unit_price"]!=n["silver"] or
                    n["seller_available_before"]-n["reserved_grain"]<n["grain"] or before[buyer]<n["silver"]):
                    raise ValueError("Worker purchase lacks actual cash or saleable goods")
                wallets[buyer]-=n["silver"];food[buyer]+=n["grain"];qty_by_seller[seller]+=n["grain"]
                buying.append([m,buyer,seller,n["grain"],n["silver"]]);summary[era]["food_bought"]+=n["grain"]
        for rid in b["regions"]:
            holder="wage:"+rid+":textile_workers"
            if reserved[rid]!=month_wages[rid]+released[rid] or wallets[holder]!=b["private_holders"][holder]:
                raise ValueError(f"Unreconciled worker cash or reserved wage in month {m} at {rid}")
        for s in b["actual_settlements"]:
            if s["Kind"]=="migration":
                moves.append([m,s["Origin"],s["Destination"],s["People"]]);summary[era]["actual_arrivals"]+=s["People"]
    adjacent={rid:[[prior[0],current[0]] for prior,current in zip(events,events[1:]) if current[0]==prior[0]+1]
              for rid,events in wages.items()}
    return {"consecutive_paid_months_at_same_group":adjacent,"rules":world["rules_sha"],"state":world["state_sha256"],"source":meta["sha256"],"final_people":totals["people"],
            "final_silver":totals["silver"],"windows":summary,"wages":wages,"food_purchases":buying,"margins":margins,
            "reinvestment":investments,"migration":moves,"unspent_group_cash":+wallets,"remaining_group_grain":+food,
            "cross_control": json.loads((folder/"mature_control.json").read_bytes())}

if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__);p.add_argument("out",type=Path);p.add_argument("worlds",nargs="+",type=Path)
    a=p.parse_args();result={f.name:read(f) for f in a.worlds}
    if len({r["rules"] for r in result.values()})!=1:raise ValueError("Mixed rule releases")
    with a.out.open("x") as out:json.dump(result,out,indent=2,sort_keys=True);out.write("\n")
    for name,result in result.items():print(name,json.dumps(result["windows"],sort_keys=True))

"""Capture reproducible receipts from the real C# program, using no Python world rules."""
import argparse
import hashlib
import json
import platform
import subprocess
import time
from pathlib import Path

parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument("--dotnet",default="dotnet")
parser.add_argument("--cli",type=Path,required=True)
parser.add_argument("--output",type=Path,required=True)
parser.add_argument("--save",type=Path,required=True)
parser.add_argument("--long",action="store_true",help="Run three full synthetic openings through the end of 1644")
args=parser.parse_args()
cli=args.cli.resolve()
timings={}

def simulate(label,*flags):
    start=time.perf_counter()
    if "--load" not in flags:
        flags=("--no-history",*flags)
    proc=subprocess.run([args.dotnet,str(cli),*map(str,flags)], check=True,stdout=subprocess.PIPE)
    timings[label]=round(time.perf_counter()-start,3)
    return json.loads(proc.stdout)

def compact(d):
    return {k:d[k] for k in ("start_year","day","seed","details","state_sha256","conservation","settled","in_transit")}

def check_balances(start,end):
    a,b=start["conservation"],end["conservation"]
    assert b["silver"]==a["silver"]
    assert b["grain"]==a["grain"]+b["produced"]-b["consumed"]
    assert b["people"]==a["people"]+b["births"]-b["deaths"]
    for asset in ("fiber","bast_fiber","yarn","cloth"):
        assert b[asset] == a[asset] + b.get(asset+"_produced",0) - b.get(asset+"_used",0)

opening=simulate("default opening","--day",0)
base=simulate("normal two years","--seed",0,"--day",720,"--audit")
check_balances(opening,base)
checkpoint=simulate("normal at 359","--seed",0,"--day",359,"--save",args.save)
resumed=simulate("restore to 720","--load",args.save,"--day",720)
assert base["state_sha256"]==resumed["state_sha256"]
audit=base["audit"]
periods=audit["Batches"]
control=[]
for b in periods.values():
    for fact in b["Facts"]["polities"]:
        if fact["Topic"]!="aggregate_administration_changed": continue
        rid=fact["Subject"]
        origins=[audit["FlowPools"][k] for k in fact["Refs"] if k in audit["FlowPools"]]
        control.append(dict(month=b["Month"],region=rid,polity=fact["Text"].get("polity"),
                            evidence=fact["Refs"],pool_amounts=[p["Silver"] for p in origins],
                            authority_basis=fact["Basis"],terminal=base["regions"][rid]))
assert control, "no realised administration changes in unpressured normal world"
actual=[p for p in audit["FlowPools"].values() if p["Status"]=="settled"]
assert {"trade","payment","investment","tax","relief","migration"} <= {p["Kind"] for p in actual}
forms={}
for b in periods.values():
    for fact in b["Facts"]["public"]:
        if fact["Topic"]=="public_service_performed":
            forms.setdefault(fact["Text"]["purpose"],dict(month=b["Month"],region=fact["Subject"],funding=fact["Basis"],
                amount=fact["Numbers"]["funded"],work=fact["Numbers"]["units"]))
controls={}
for name,flags in (("closed",["--close-corridor","jianghuai","shuntian"]),
                   ("western_route",["--close-corridor","xian","central_plains"]),
                   ("no_relief",["--no-relief"]),("raw_source",["--no-fiber-harvest","jianghuai"]),
                   ("no_credit",["--no-private-credit"]),("no_execution",["--no-civil-execution"]),("seed7",["--seed",7]),("seed29",["--seed",29])):
    result=simulate(name,*flags,"--day",720)
    check_balances(opening,result)
    changes={r:{"base":base["regions"][r],"variant":v} for r,v in result["regions"].items() if base["regions"][r]!=v}
    private_changes={k:{"base":base["private_holders"][k],"variant":v} for k,v in result["private_holders"].items()
                     if base["private_holders"][k]!=v}
    controls[name]=dict(summary=compact(result),affected_regions=sorted(changes),examples=dict(list(changes.items())[:3]),
                        affected_private_holders=sorted(private_changes))
assert all(controls[k]["affected_regions"] for k in ("closed","no_relief"))
# Individual seeds may give equal holdings at this cutoff. At least one ordinary
# alternative must diverge in a real holder, and every tested outcome stays in the report.
assert any(controls[k]["affected_regions"] for k in ("seed7","seed29"))
longs=[]
if args.long:
    for seed in (0,7,29):
        start=simulate("1627 opening "+str(seed),"--start-year",1627,"--seed",seed,"--day",0)
        end=simulate("full 1627-1644 seed "+str(seed),"--start-year",1627,"--seed",seed,"--day",6480)
        check_balances(start,end)
        longs.append(dict(summary=compact(end),end_region_accounts=end["regions"],treasuries=end["treasuries"]))
deep={}
for kind in ("loan","repayment","rent","fiber_trade","court_collection"):
    flows=[p for p in actual if p["Kind"]==kind]
    deep[kind]={"settled":len(flows),"paid_silver":sum(p["Silver"] for p in flows),
                "fiber_delivered":sum(p["Fiber"] for p in flows)}
deep["inheritance_orders_executed"]=[
    {"region":f["Text"].get("region"),"month":b["Month"],"area":f["Numbers"]["area"],
     "from":f["Text"].get("from"),"to":f["Text"].get("to")}
    for b in periods.values() for f in b["Facts"]["land"]
    if f["Topic"]=="inheritance_executed" and f["Numbers"].get("area",0)>0
       and f["Text"].get("result")!="refused"]
deep["private_balance_sheet"]={
    "principal":sum(c["Principal"] for c in audit["Credits"].values()),
    "repaid":sum(c["Repaid"] for c in audit["Credits"].values()),
    "working_spent":sum(c["WorkingSpent"] for c in audit["Credits"].values()),
    "working_released":sum(c["WorkingReleased"] for c in audit["Credits"].values()),
    "working_still_held":sum(c["WorkingBalance"] for c in audit["Credits"].values()),
    "written_down":sum(v["Numbers"].get("written_off_total",0) for k,v in audit["Domains"]["economy"]["Rows"].items() if k.startswith("credit/account/")),
    "recovered_after_charge":sum(v["Numbers"].get("recovered_after_writeoff",0) for k,v in audit["Domains"]["economy"]["Rows"].items() if k.startswith("credit/account/"))}
def regional_receipts(report):
    audit=report["audit"]
    batches=sorted(audit["Batches"].values(),key=lambda b:b["Month"])
    facts=[(b["Month"],f) for b in batches for domain in ("public","economy")
           for f in b["Facts"].get(domain,[])]
    events={}
    for topic in ("regional_register_surveyed","regional_register_certified","regional_dues_roll_reviewed"):
        rows=[dict(month=m,region=f["Subject"],basis=f["Basis"],values=f["Numbers"],refs=f["Refs"])
              for m,f in facts if f["Topic"]==topic]
        events[topic]=dict(count=len(rows),first=rows[:1],last=rows[-1:])
    settled=[p for p in audit["FlowPools"].values() if p["Status"]=="settled"]
    loan=[p for p in settled if p["Kind"]=="loan" and p["Origin"].startswith("private:")]
    imported={}
    for p in settled:
        if p["Kind"]=="fiber_trade" and "southeast" in (p["Origin"],p["Destination"]):
            key=p["Origin"]+">"+p["Destination"]
            imported[key]=imported.get(key,0)+p["Fiber"]
    funded=[p for p in settled if p["Kind"]=="investment" and p["Purpose"]=="register_review"]
    return dict(events=events,credited_private_silver=sum(p["Silver"] for p in loan),
        private_origin_loan_ids=[p["Id"] for p in loan],cash_arrived_for_register=sum(p["Silver"] for p in funded),
        southeast_fiber_trade=imported,southeast=report["regions"]["southeast"],
        treasuries=report["treasuries"],state_sha256=report["state_sha256"])

regional={"normal":regional_receipts(base)}
for name,flag in (("no_bast_spinning","--no-bast-spinning"),("no_register_certification","--no-register-certification")):
    counter=simulate(name,flag,"--day",720,"--audit")
    check_balances(opening,counter)
    witness=regional_receipts(counter)
    witness["changed_regions"]=[k for k,v in base["regions"].items() if counter["regions"][k]!=v]
    witness["changed_treasuries"]=[k for k,v in base["treasuries"].items() if counter["treasuries"][k]!=v]
    regional[name]=witness
result=dict(regional=regional,depth=deep,system=platform.platform(),core_dll_sha256=hashlib.sha256((cli.parent/"MingMo.Core.dll").read_bytes()).hexdigest(),
  agency_dll_sha256=hashlib.sha256((cli.parent/"MingMo.People.Agency.dll").read_bytes()).hexdigest(),
  opening=compact(opening),normal=compact(base),controls=controls,control_transfers=control,public_services=forms,
  replay=dict(saved_day=359,checkpoint_state=checkpoint["state_sha256"],direct=base["state_sha256"],resumed=resumed["state_sha256"]),
  whole_1627_1644=longs,elapsed_seconds=timings)
args.output.write_text(json.dumps(result,ensure_ascii=False,sort_keys=True,indent=2)+"\n",encoding="utf-8")
print(json.dumps({"years":len(longs),"changes":len(control),"services":sorted(forms),"seconds":timings,"output":str(args.output)}))

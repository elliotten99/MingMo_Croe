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
for name,flags in (("closed",["--close-corridor","xian","central_plains"]),
                   ("no_relief",["--no-relief"]),("seed7",["--seed",7]),("seed29",["--seed",29])):
    result=simulate(name,*flags,"--day",720)
    check_balances(opening,result)
    changes={r:{"base":base["regions"][r],"variant":v} for r,v in result["regions"].items() if base["regions"][r]!=v}
    controls[name]=dict(summary=compact(result),affected_regions=sorted(changes),examples=dict(list(changes.items())[:3]))
assert all(controls[k]["affected_regions"] for k in ("closed","no_relief","seed7"))
longs=[]
if args.long:
    for seed in (0,7,29):
        start=simulate("1627 opening "+str(seed),"--start-year",1627,"--seed",seed,"--day",0)
        end=simulate("full 1627-1644 seed "+str(seed),"--start-year",1627,"--seed",seed,"--day",6480)
        check_balances(start,end)
        longs.append(dict(summary=compact(end),end_region_accounts=end["regions"],treasuries=end["treasuries"]))
result=dict(system=platform.platform(),core_dll_sha256=hashlib.sha256((cli.parent/"MingMo.Core.dll").read_bytes()).hexdigest(),
  opening=compact(opening),normal=compact(base),controls=controls,control_transfers=control,public_services=forms,
  replay=dict(saved_day=359,checkpoint_state=checkpoint["state_sha256"],direct=base["state_sha256"],resumed=resumed["state_sha256"]),
  whole_1627_1644=longs,elapsed_seconds=timings)
args.output.write_text(json.dumps(result,ensure_ascii=False,sort_keys=True,indent=2)+"\n",encoding="utf-8")
print(json.dumps({"years":len(longs),"changes":len(control),"services":sorted(forms),"seconds":timings,"output":str(args.output)}))

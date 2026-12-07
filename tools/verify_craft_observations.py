"""Read actual craft receipts, local practice and production from one fixed C# World.

The temporary observer calls only public Game/World APIs. It records state; it
never computes production or writes domain accounts. The explicit counterfactual
withholds only already-pending craft statistics through World.WithholdStatistic.
"""
import argparse
import gzip
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time
from xml.sax.saxutils import escape

OBSERVER = r'''
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MingMo.Core;
class Observer {
 static readonly JsonSerializerOptions Json = new JsonSerializerOptions { IncludeFields=true };
 static long V(IDictionary<string,long> d,string k) { return d.TryGetValue(k,out var v)?v:0; }
 static object Receipt(Observation o) { return new {o.Id,o.Source,o.Recipient,o.SourceMonth,o.DueMonth,o.ReceivedMonth,o.Status,o.Topic,o.Values}; }
 static void Main(string[] args) {
  long seed=long.Parse(args[0]);int months=int.Parse(args[1]);bool cut=args[2]=="cut";
  var options=new WorldOptions{Seed=seed,StartYear=1640,HistoryEnabled=false,Shock=false};
  var opening=Geography.Create(options);var world=Game.Open(options);var previous=world.State;
  var rows=new List<object>();var withheld=new List<string>();var initial=world.Conservation().Numbers;
  for(int month=1;month<=months;month++) {
   world.AdvanceTo(month*30);var state=world.State;var batch=state.Batches[month];
   foreach(var id in opening.Regions.Keys) {
    var cfg=opening.Regions[id];var prior=previous.Domains["nonfarm"].Rows[id];var local=state.Domains["nonfarm"].Rows[id];
    if(!local.Numbers.ContainsKey("iron_skill")||!local.Numbers.ContainsKey("craft_practice")||
      month>1&&(!prior.Numbers.ContainsKey("iron_skill")||!prior.Numbers.ContainsKey("craft_practice")))
      throw new InvalidOperationException("Missing committed craft state; unknown cannot be zero.");
    var work=batch.Industry[id];var stock=batch.OpeningBalances[id].SectorStock;
    var eligible=previous.Known.Values.Where(o=>o.Recipient=="region:"+id&&o.Topic=="craft_report"&&o.Status=="received"&&
     o.ReceivedMonth<month&&month-o.SourceMonth<=5&&o.Values.S("skill")=="ironworking"&&cfg.MarketContacts.Any(k=>o.Source=="region:"+k))
     .OrderByDescending(o=>o.SourceMonth).ThenBy(o=>o.Id,StringComparer.Ordinal).ToArray();
    var sent=state.SignalPools.Values.Where(o=>o.Topic=="craft_report"&&o.Recipient=="region:"+id&&o.SourceMonth==month).ToArray();
    var arrived=state.SignalPools.Values.Where(o=>o.Topic=="craft_report"&&o.Recipient=="region:"+id&&o.ReceivedMonth==month&&o.Status=="received").ToArray();
    long issued=batch.Facts["nonfarm"].Where(f=>f.Subject==id&&f.Topic=="regional_supplies_delivered").Sum(f=>f.N("building_material"));
    rows.Add(new {region=id,month,batch_id=batch.Id,initial_skill=cfg.N("local_iron_skill"),
     before_skill=prior.N("iron_skill",cfg.N("local_iron_skill")),after_skill=local.N("iron_skill"),
     before_practice=prior.N("craft_practice"),after_practice=local.N("craft_practice"),
     before_practice_implicit= !prior.Numbers.ContainsKey("craft_practice"),
     opening_stock=stock,closing_stock=state.Accounts[id].SectorStock,
     produced=work.SectorProduced,used=work.SectorUsed,sector_workers=work.SectorWorkers,
     available_nonfarm_workers=batch.Regions[id].NonfarmWorkers,public_building_material_issued=issued,
     eligible_receipts=eligible.Select(Receipt).ToArray(),new_reports=sent.Select(Receipt).ToArray(),
     arrived_this_period=arrived.Select(Receipt).ToArray()});
   }
   if(cut) foreach(var o in state.SignalPools.Values.Where(o=>o.Topic=="craft_report"&&o.Status=="pending").OrderBy(o=>o.Id,StringComparer.Ordinal)) {
    world.WithholdStatistic(o.Id,"craft-evidence/"+o.Id);withheld.Add(o.Id);
   }
   previous=cut?world.State:state;
  }
  var final=world.State;var witness=final.SignalPools.Values.Where(o=>o.Topic=="craft_report"&&o.Status=="received")
    .OrderBy(o=>o.ReceivedMonth).ThenBy(o=>o.Id,StringComparer.Ordinal).FirstOrDefault();
  object visibility=null;
  if(witness!=null) {
   string other=opening.Regions.Keys.Select(k=>"region:"+k).First(k=>k!=witness.Source&&k!=witness.Recipient);
   visibility=new {receipt=Receipt(witness),outsider=other,
    visible_before=world.Recall(witness.Recipient,witness.ReceivedMonth-1,"craft_report").Any(o=>o.Id==witness.Id),
    visible_when_received=world.Recall(witness.Recipient,witness.ReceivedMonth,"craft_report").Any(o=>o.Id==witness.Id),
    visible_to_outsider=world.Recall(other,witness.ReceivedMonth,"craft_report").Any(o=>o.Id==witness.Id)};
  }
  File.WriteAllText(args[3],world.Save());
  Console.WriteLine(JsonSerializer.Serialize(new {rules_sha=SourceIdentity.Sha256,seed,months,mode=cut?"withheld_craft":"ordinary",
   state_sha256=world.StateHash(),initial_conservation=initial,final_conservation=world.Conservation().Numbers,
   rows,withheld,visibility,service_accounts=final.ServiceAccounts},Json));
 }
}'''


def check(value, message):
    if not value:
        raise AssertionError(message)


def run(command, **kwargs):
    result = subprocess.run([str(x) for x in command], check=True, stdout=subprocess.PIPE, **kwargs)
    return result.stdout


def canonical(value):
    return json.dumps(value, ensure_ascii=False, sort_keys=True, separators=(",", ":"))


def source_identity(root):
    digest = hashlib.sha256()
    for path in sorted((root / "src/MingMo.Core").glob("*.cs"), key=lambda p:p.name):
        if path.name == "SourceIdentity.cs":
            continue
        digest.update(path.name.encode() + b"\0")
        digest.update(path.read_bytes().replace(b"\r\n", b"\n") + b"\0")
    return digest.hexdigest()


def build_observer(args, directory):
    (directory / "Program.cs").write_text(OBSERVER, encoding="utf-8")
    (directory / "NuGet.Config").write_text("<configuration><packageSources><clear /></packageSources></configuration>", encoding="utf-8")
    reference = escape(str(args.cli.resolve().parent / "MingMo.Core.dll"))
    (directory / "Observer.csproj").write_text(
        '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework>'
        '<LangVersion>8.0</LangVersion><ImplicitUsings>disable</ImplicitUsings><Nullable>disable</Nullable>'
        '</PropertyGroup><ItemGroup><Reference Include="MingMo.Core"><HintPath>' + reference +
        '</HintPath></Reference></ItemGroup></Project>', encoding="utf-8")
    log = run([args.dotnet, "build", directory / "Observer.csproj", "-c", "Release", "--configfile", directory / "NuGet.Config", "--nologo", "-v", "quiet"],
              env={**os.environ, "DOTNET_CLI_TELEMETRY_OPTOUT":"1", "DOTNET_SKIP_FIRST_TIME_EXPERIENCE":"1"})
    (directory / "build.log").write_bytes(log)
    return directory / "bin/Release/net8.0/Observer.dll"


def evidence_rows(observed, audit, opening):
    check(len(observed["rows"]) == observed["months"] * len(opening["Regions"]), "Missing a region/period")
    by_region = {region:[] for region in opening["Regions"]}
    for row in observed["rows"]:
        region, month = row["region"], row["month"]
        batch = audit["Batches"][str(month)]
        work = batch["Industry"][region]
        check(work["SectorProduced"] == row["produced"] and work["SectorUsed"] == row["used"], "Observer and raw audit disagree")
        produced, used = row["produced"], row["used"]
        practice = row["after_practice"] - row["before_practice"]
        check(practice in (0,1), "Unexpected practice change")
        if practice:
            check(row["before_skill"] == 0 and row["eligible_receipts"], "Practice lacks prior received local knowledge")
            for receipt in row["eligible_receipts"]:
                check(receipt["ReceivedMonth"] < month and receipt["Recipient"] == "region:"+region, "Future or foreign lesson")
                check(receipt["Source"][7:] in opening["Regions"][region]["MarketContacts"], "Source outside actual local contacts")
        iron = produced.get("iron_tools",0)
        check(used.get("ore",0) == iron, "Actual iron output does not debit ore")
        check(used.get("timber",0) == iron + practice + row["public_building_material_issued"], "Actual wood use has an unexplained source/use")
        check(row["sector_workers"] == sum(produced.values()) + practice, "Actual shared work does not cover output and practice")
        check(row["sector_workers"] <= row["available_nonfarm_workers"], "Sector work exceeds actual workforce")
        for asset in set(row["opening_stock"]) | set(row["closing_stock"]) | set(produced) | set(used):
            check(row["closing_stock"].get(asset,0) == row["opening_stock"].get(asset,0)+produced.get(asset,0)-used.get(asset,0), "Sector stock equation failed")
        by_region[region].append(row)
    signals = [o for o in audit["SignalPools"].values() if o["Topic"] == "craft_report"]
    for receipt in signals:
        src = receipt["Source"][7:]
        backing = audit["Batches"][str(receipt["SourceMonth"])]["Industry"][src]["SectorProduced"].get("iron_tools",0)
        check(backing > 0 and receipt["DueMonth"] > receipt["SourceMonth"], "Craft report lacks real output or delay")
    regions = {}
    learned_no_output = []
    not_received = []
    for region, rows in by_region.items():
        practices = [r for r in rows if r["after_practice"] > r["before_practice"]]
        skill = next((r for r in rows if r["initial_skill"] == 0 and r["after_skill"] > 0), None)
        output = next((r for r in rows if r["produced"].get("iron_tools",0)>0),None)
        reached = sorted((o for o in signals if o["Recipient"] == "region:"+region and o["Status"] == "received"), key=lambda o:(o["ReceivedMonth"],o["Id"]))
        regions[region] = dict(initial_skill=rows[0]["initial_skill"], first_received=reached[:1], practice_periods=[r["month"] for r in practices],
                               first_acquired_skill=skill, first_actual_iron=output,
                               final_skill=rows[-1]["after_skill"], final_practice=rows[-1]["after_practice"])
        learned_no_output.extend(r for r in rows if r["initial_skill"]==0 and r["after_skill"]>0 and not r["produced"].get("iron_tools",0))
        not_received.extend(r for r in rows if r["initial_skill"]==0 and r["before_skill"]==0 and not r["eligible_receipts"] and r["new_reports"] and r["after_practice"]==0)
    for region, summary in regions.items():
        if summary["initial_skill"]==0 and summary["first_actual_iron"]:
            check(summary["first_acquired_skill"] is not None and summary["practice_periods"], "New output without actual acquired skill")
    return dict(regions=regions, craft_reports=len(signals), craft_report_statuses={status:sum(o["Status"]==status for o in signals) for status in sorted({o["Status"] for o in signals})},
                learned_no_output_examples=learned_no_output[:4], unreceived_no_practice_examples=not_received[:4])


def obligations(audit, service_accounts):
    settlements = [(int(month),p) for month,b in audit["Batches"].items() for p in b["Provisions"]]
    examples = []
    for month, provision in settlements:
        receipt = audit["SignalPools"][provision["Basis"]]
        check(receipt["Status"]=="received" and receipt["ReceivedMonth"]<month and receipt["Recipient"]=="polity:"+provision["Polity"], "Funded service lacks prior cabinet receipt")
        worked = [(int(m),b["ServiceWorked"][provision["Id"]]) for m,b in audit["Batches"].items() if provision["Id"] in b["ServiceWorked"]]
        known = [o for o in audit["SignalPools"].values() if o["Topic"]=="muster_ready" and provision["Id"] in o["Values"]["Refs"]]
        if worked and len(examples)<3:
            examples.append(dict(actual_month=month,settlement=provision,known_source=receipt,worked=worked,availability_notices=known))
    pledged = []
    for month, provision in settlements:
        if not provision["PledgeRenewal"]:
            continue
        service = service_accounts[provision["Id"]]
        worked = [(int(m),b["ServiceWorked"][provision["Id"]]) for m,b in audit["Batches"].items() if provision["Id"] in b["ServiceWorked"]]
        check(sum(n for _,n in worked)==service["Worked"]<=min(service["FundedGrain"],service["FundedSilver"]), "Service exceeds actual funding or recorded work")
        if worked and len(pledged)<3:
            receipt = audit["SignalPools"][provision["Basis"]]
            returns = [o for o in audit["SignalPools"].values() if o["Values"]["Text"].get("service_id")==provision["Id"] and o["Topic"] in ("service_performed","service_suspended") and o["Recipient"]=="polity:"+provision["Polity"]]
            pledged.append(dict(actual_month=month,settlement=provision,known_source=receipt,service_account=service,actual_work=worked,returned_statistics=returns))
    return dict(actual_funded_provisions=len(settlements),examples=examples,pledged_funded_service_examples=pledged,
                limitation="Actual funding, performed work and renewal failure notices are recorded separately. A source-region silver credit is not an independent supplier-consent/bargaining receipt; renewal shortfall is not by itself a legal debt or proof of its motive.")


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source-root",type=Path,required=True)
    parser.add_argument("--expected-commit",required=True)
    parser.add_argument("--expected-rules",required=True)
    parser.add_argument("--cli",type=Path,required=True)
    parser.add_argument("--dotnet",default="dotnet")
    parser.add_argument("--months",type=int,default=24)
    parser.add_argument("--seeds",type=int,nargs="+",default=[0,7,29])
    parser.add_argument("--output",type=Path,required=True)
    args=parser.parse_args()
    check(1<=args.months<=120 and args.seeds and min(args.seeds)>=0,"Invalid finite run")
    root=args.source_root.resolve()
    commit=run(["git","-C",root,"rev-parse","HEAD"]).decode().strip()
    check(commit==args.expected_commit,"Source checkout is not the requested fixed commit")
    check(source_identity(root)==args.expected_rules,"C# source identity mismatch")
    content=json.loads(run([args.dotnet,args.cli.resolve(),"--content-pack"]))
    check(content["rules_source"]==args.expected_rules,"CLI/source mismatch")
    args.output=args.output.resolve();args.output.parent.mkdir(parents=True,exist_ok=True)
    directory=Path(tempfile.mkdtemp(prefix="craft-observer-",dir=args.output.parent))
    observer=build_observer(args,directory)
    all_runs=[];start=time.perf_counter()
    for seed in args.seeds:
        pair={}
        for mode in ("ordinary","cut"):
            label=str(seed)+"-"+mode;save=directory/(label+".mms")
            observed=json.loads(run([args.dotnet,observer,seed,args.months,mode,save]))
            raw=run([args.dotnet,args.cli.resolve(),"--load",save,"--day",args.months*30,"--audit"])
            report=json.loads(raw);check(report["state_sha256"]==observed["state_sha256"],"Official audit/replay differs from observed World")
            with gzip.open(directory/(label+"-audit.json.gz"),"wb") as stream:stream.write(raw)
            (directory/(label+"-observed.json")).write_text(canonical(observed),encoding="utf-8")
            result=evidence_rows(observed,report["audit"],content["opening"])
            result.update(mode=mode,seed=seed,state_sha256=report["state_sha256"],withheld_count=len(observed["withheld"]),visibility=observed["visibility"],
                          obligation_receipts=obligations(report["audit"],observed["service_accounts"]),raw_audit=str(directory/(label+"-audit.json.gz")))
            a,b=observed["initial_conservation"],observed["final_conservation"]
            check(a["silver"]==b["silver"] and b["grain"]==a["grain"]+b["produced"]-b["consumed"] and b["people"]==a["people"]+b["births"]-b["deaths"],"Basic physical conservation")
            if mode=="cut":
                check(not any(v["practice_periods"] or v["first_actual_iron"] for v in result["regions"].values() if v["initial_skill"]==0),"Withheld knowledge produced learning or newly adopted ironworking")
                check(result["craft_report_statuses"].get("received",0)==0,"Counterfactual allowed a craft report to arrive")
            else:
                check(sum(v["first_acquired_skill"] is not None for v in result["regions"].values())>=2,"No multi-region actual learning")
                check(result["learned_no_output_examples"] and result["unreceived_no_practice_examples"],"Required actual negative examples absent at this horizon")
                v=result["visibility"];check(v and not v["visible_before"] and v["visible_when_received"] and not v["visible_to_outsider"],"Knowledge boundary failed")
            pair[mode]=result
            print(canonical(dict(seed=seed,mode=mode,regions=len(result["regions"]),reports=result["craft_reports"],newly_skilled=sum(v["first_acquired_skill"] is not None for v in result["regions"].values()))),flush=True)
        all_runs.append(pair)
    trajectory=(root/"src/MingMo.Cli/WorldTrajectory.cs").read_text(encoding="utf-8")
    result=dict(view="craft_evidence",source_commit=commit,rules_sha=args.expected_rules,months=args.months,seeds=args.seeds,
                projection_omits_craft_reports='"craft_report"' not in trajectory,
                methodology="Actual monthly public World snapshots + official CLI raw audit replay; intervention only withholds existing pending craft statistics.",
                training_evidence="Observed committed craft_practice/iron_skill deltas; no mastery is inferred from receipt alone. Initial practice=0 is the documented fresh-state default, not an unknown historical value.",
                audience="Research evidence only; this tool grants no additional participant visibility.",
                source_sha256={str(p.relative_to(root)):hashlib.sha256(p.read_bytes()).hexdigest() for p in [root/"src/MingMo.Core/RegionalProduction.cs",root/"src/MingMo.Core/World.Depth.cs",root/"src/MingMo.Cli/WorldTrajectory.cs"]},
                elapsed_seconds=round(time.perf_counter()-start,3),artifact_directory=str(directory),runs=all_runs)
    args.output.write_text(json.dumps(result,ensure_ascii=False,indent=2)+"\n",encoding="utf-8")
    print(canonical(dict(output=str(args.output),seconds=result["elapsed_seconds"],source_commit=commit,rules_sha=args.expected_rules)))

if __name__=="__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    main()

"""Reopen a native mature checkpoint and hold one real cabinet report selected from the ordinary trajectory."""
import argparse
import gzip
import json
from pathlib import Path
from shutil import copyfileobj
import subprocess
from audit_cabinet_report_cut import audit, digest, load_trajectory


def write(path, value):
    with path.open("x", encoding="utf-8") as stream:
        json.dump(value, stream, indent=2)
        stream.write("\n")


def run(args):
    out = args.output
    out.mkdir(parents=True, exist_ok=False)
    meta = json.loads((args.normal/"world.json.metadata.json").read_text())
    if not digest(args.cli.with_name("MingMo.Core.dll")) == meta["core_dll_sha256"] == digest(args.inspector.with_name("MingMo.Core.dll")):
        raise ValueError("Inspector, CLI and ordinary world must load the same core")
    trace = args.normal/"world.json.gz"
    if digest(trace) != meta["sha256"]:
        raise ValueError("Reference trajectory hash differs")
    normal = load_trajectory(trace)
    end = normal["day"]
    cut = args.month
    decision = normal["periods"][cut+1]
    candidates = []
    for fact in decision["facts"]["polities"]:
        values = fact["Numbers"]
        if (fact["Topic"] != "cabinet_opportunity_rank" or not values["external"] or
            values["budget_before"] <= 0 or values["slots_before"] <= 0):
            continue
        if args.basis == "regional-report" and fact["Text"]["reason"] == "no_observed_interest":
            refs = [fact["Basis"]]
        elif args.basis == "settled-tax" and values["fiscal_interest"] > 0 and values["authorized"] > 0:
            refs = [ref for ref in fact["Refs"] if "/tax_arrived/" in ref]
        else:
            refs = []
        candidates.extend((fact,ref) for ref in refs if ref.startswith(f"stat/{cut}/"))
    if not candidates:
        raise ValueError("No originally observed eligible report for this month and basis")
    candidate, reported = min(candidates, key=lambda pair:(-pair[0]["Numbers"]["budget_before"],pair[1]))
    del normal
    args0 = meta["args"]
    if args0[-3:] != ["--day", str(end), "--trajectory"]:
        raise ValueError("Unsupported reference invocation")
    cli = [str(args.sdk), str(args.cli)]
    common, control, held, final = [out/n for n in ("common.mms","control.mms","held.mms","final.mms")]

    def execute(label, argv, trajectory=None):
        with (out/(label+".err")).open("xb") as err:
            if trajectory is None:
                result = subprocess.run(argv,stdout=subprocess.PIPE,stderr=err)
                code, result_out = result.returncode, result.stdout
            else:
                with subprocess.Popen(argv,stdout=subprocess.PIPE,stderr=err) as proc:
                    with trajectory.open("xb") as raw, gzip.GzipFile(filename="",fileobj=raw,mode="wb",mtime=0,compresslevel=3) as target:
                        copyfileobj(proc.stdout,target)
                    proc.stdout.close()
                    code, result_out = proc.wait(), b""
        write(out/(label+".exit.json"), {"exit":code})
        if code:
            raise RuntimeError(label+" exited "+str(code))
        return result_out

    execute("checkpoint",cli+args0[:-3]+["--day",str(cut*30),"--save",str(common)])
    execute("restore",cli+["--load",str(common),"--day",str(end),"--save",str(control)])
    if digest(control) != digest(args.normal/"final.mms"):
        raise ValueError("Direct and resumed native final saves differ")
    notice = execute("hold-notice",[str(args.sdk),str(args.inspector),"--hold-pending",str(common),reported,str(held)])
    write(out/"hold.json",{"exit":0,"notice":notice.decode(),"candidate":candidate})
    alternative=out/"held-world.json.gz"
    execute("advance",cli+["--load",str(held),"--day",str(end),"--save",str(final),"--trajectory"],alternative)
    audit(args.normal,alternative,out/"hold.json",out/"political-feedback.json")
    write(out/"replay.json",{"rules":meta["rules"],"month":cut,"day":end,
                             "checkpoint_sha256":digest(common),"direct_sha256":digest(args.normal/"final.mms"),
                             "resumed_sha256":digest(control),"held_final_sha256":digest(final)})


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for field in ("sdk","cli","inspector","normal","output"):
        parser.add_argument("--"+field, type=Path, required=True)
    parser.add_argument("--month",type=int,required=True)
    parser.add_argument("--basis", choices=["regional-report","settled-tax"], default="regional-report")
    run(parser.parse_args())

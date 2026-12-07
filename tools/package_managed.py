"""Create a deterministic portable CLI and the matching Unity-compatible source package."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

root=Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument("output",type=Path)
parser.add_argument("--cli-dir",type=Path,default=root/"src/MingMo.Cli/bin/Release/net8.0",help="Directory containing the exact verified Release assemblies.")
parser.add_argument("--save",required=True,type=Path)
parser.add_argument("--evidence",required=True,type=Path)
parser.add_argument("--reference-db",type=Path)
parser.add_argument("--trajectories",type=Path)
parser.add_argument("--reference-check",type=Path)
args=parser.parse_args()
core=root/"src/MingMo.Core"
bin_dir=args.cli_dir
files={}
for name in ("MingMo.Cli.dll","MingMo.Core.dll","MingMo.Cli.deps.json","MingMo.Cli.runtimeconfig.json"):
    files["cli/"+name]=(bin_dir/name).read_bytes()
for path in [*core.glob("*.cs"),core/"MingMo.Core.asmdef",core/"link.xml"]:
    files["unity/Runtime/"+path.name]=path.read_bytes()
files["unity/package.json"]=json.dumps({"name":"org.mingmo.world","version":"0.4.0","displayName":"MingMo aggregate world","unity":"2023.2","description":"Headless aggregate world rules."},indent=2).encode()
for name in ("MACRO_WORLD.md","MANAGED_WORLD.md","MANAGED_RESULT.md","DEPTH_WORLD.md","REGIONAL_WORLD.md","WORLD_GATE_ONE.md","GATE_ONE_EXECUTION.md","LOCAL_INSTITUTIONS_REVIEW.md"):
    files["docs/"+name]=(root/"docs"/name).read_bytes()
files["docs/QA_01_02.md"]=(root/"tests/MingMo.Tests/QA_01_02.md").read_bytes()
files["day359.mms"]=args.save.read_bytes()
files["verification.json"]=args.evidence.read_bytes()
evidence=json.loads(files["verification.json"])
if evidence.get("candidate_options"):
    for name in ("NAT02_PHYSICAL_ACCEPTANCE.md","REGIONAL_SOURCE_BOUNDS.md"):
        files["docs/"+name]=(root/"docs"/name).read_bytes()
if "--outcome-feedback" in evidence.get("candidate_options",[]):
    for name in ("DATA_QUERY_FILTER_STATUS.md","DATA_FEEDBACK_EVIDENCE.md"):
        files["docs/"+name]=(root/"docs"/name).read_bytes()
    files["tools/audit_outcome_feedback.py"]=(root/"tools/audit_outcome_feedback.py").read_bytes()
if evidence["core_dll_sha256"] != hashlib.sha256(files["cli/MingMo.Core.dll"]).hexdigest():
    raise ValueError("Verification evidence belongs to a different core DLL")
if args.reference_db:
    import sqlite3
    with sqlite3.connect(args.reference_db.resolve().as_uri()+"?mode=ro",uri=True) as db:
        sources={row[0] for row in db.execute("SELECT DISTINCT rules_sha FROM release")}
    source_text=files["unity/Runtime/SourceIdentity.cs"].decode()
    if len(sources)!=1 or next(iter(sources)) not in source_text:
        raise ValueError("Content index and core have different rule identities")
    files["research/opening.sqlite"]=args.reference_db.read_bytes()
    files["research/world_reference.py"]=(root/"tools/world_reference.py").read_bytes()
if args.trajectories:
    index=json.loads((args.trajectories/"index.json").read_bytes())
    for identity, member in (("core_sha256","MingMo.Core.dll"),("cli_sha256","MingMo.Cli.dll")):
        if identity in index and index[identity] != hashlib.sha256(files["cli/"+member]).hexdigest():
            raise ValueError("Trajectory index and packaged assembly differ: "+member)
    for key, row in index["cases"].items():
        name=key+".json.gz"
        payload=(args.trajectories/name).read_bytes()
        if hashlib.sha256(payload).hexdigest()!=row["sha256"]:
            raise ValueError("Trajectory differs from its receipt: "+key)
        rules=row.get("rules_sha")
        if rules is None:
            # Receipts created before the per-case rule field still bind the raw trajectory.
            with gzip.open(args.trajectories/name, "rt", encoding="utf-8") as stream:
                rules=json.load(stream).get("rules_sha")
        if not rules or rules not in files["unity/Runtime/SourceIdentity.cs"].decode():
            raise ValueError("Trajectory belongs to another or unknown rule version: "+key)
        files["trajectories/"+name]=payload
    files["trajectories/index.json"]=(args.trajectories/"index.json").read_bytes()
if args.reference_check:
    files["research/smoke.json"]=args.reference_check.read_bytes()
files["README.md"]=("运行需要 .NET 8 Runtime。解压后执行：\n\n"
    "`dotnet cli/MingMo.Cli.dll --no-history --seed 0 --day 720`\n\n"
    "`dotnet cli/MingMo.Cli.dll --load day359.mms --day 720`\n\n"
    "全图责任、可验证回路和缺口见 docs/WORLD_GATE_ONE.md。按月记录在 trajectories/，存读回执在 verification.json。\n"
    "史料查询示例：python research/world_reference.py query research/opening.sqlite --year 1640 --term 黄册。角色当时所知使用 CLI 的 --actor 与 --recall-month。\n\nunity 子目录包含同一规则源码与程序集定义。当前版本的 Player 尚待宿主回放验证。\n").encode()
if evidence.get("candidate_options"):
    candidate_flags=" ".join(evidence["candidate_options"])
    cutoff=evidence.get("end_day",1440)
    files["README.md"] += (
        "\n本候选与冻结 PR #12 分开验收。运行与原账相同的复合压力样件：\n\n"
        f"`dotnet cli/MingMo.Cli.dll --start-year {evidence['start_year']} --seed {evidence['seed']} --opening-profile {evidence['profile']} {candidate_flags} --day {cutoff}`\n\n"
        f"从随包 day359.mms 续至第{cutoff}日可核对 verification.json 的终态。"
        "在不加候选选项的通常开局中，内阁与公料采购沿用冻结行为。\n").encode()
files["contents.sha256"]="".join(hashlib.sha256(files[k]).hexdigest()+"  "+k+"\n" for k in sorted(files)).encode()
with ZipFile(args.output,"w") as z:
    for name,payload in sorted(files.items()):
        entry=ZipInfo(name,(2026,1,1,0,0,0))
        entry.compress_type=ZIP_DEFLATED
        z.writestr(entry,payload)
raw=args.output.read_bytes()
print(json.dumps({"file":args.output.name,"bytes":len(raw),"sha256":hashlib.sha256(raw).hexdigest(),
                  "core_dll_sha256":hashlib.sha256(files["cli/MingMo.Core.dll"]).hexdigest()}))

"""Create a deterministic portable CLI and the matching Unity-compatible source package."""
import argparse
import hashlib
import json
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

root=Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument("output",type=Path)
parser.add_argument("--save",required=True,type=Path)
parser.add_argument("--evidence",required=True,type=Path)
args=parser.parse_args()
core=root/"src/MingMo.Core"
bin_dir=root/"src/MingMo.Cli/bin/Release/net8.0"
files={}
for name in ("MingMo.Cli.dll","MingMo.Core.dll","MingMo.Cli.deps.json","MingMo.Cli.runtimeconfig.json"):
    files["cli/"+name]=(bin_dir/name).read_bytes()
for path in [*core.glob("*.cs"),core/"MingMo.Core.asmdef",core/"link.xml"]:
    files["unity/Runtime/"+path.name]=path.read_bytes()
files["unity/package.json"]=json.dumps({"name":"org.mingmo.world","version":"0.2.0","displayName":"MingMo aggregate world","unity":"2023.2","description":"Headless aggregate world rules."},indent=2).encode()
for name in ("MACRO_WORLD.md","MANAGED_WORLD.md","MANAGED_RESULT.md","DEPTH_WORLD.md"):
    files["docs/"+name]=(root/"docs"/name).read_bytes()
files["day359.mms"]=args.save.read_bytes()
files["verification.json"]=args.evidence.read_bytes()
evidence=json.loads(files["verification.json"])
if evidence["core_dll_sha256"] != hashlib.sha256(files["cli/MingMo.Core.dll"]).hexdigest():
    raise ValueError("Verification evidence belongs to a different core DLL")
files["README.md"]=("运行需要 .NET 8 Runtime。解压后执行：\n\n"
    "`dotnet cli/MingMo.Cli.dll --no-history --seed 0 --day 720`\n\n"
    "`dotnet cli/MingMo.Cli.dll --load day359.mms --day 720`\n\n"
    "本包实跑与范围见 docs/DEPTH_WORLD.md 及 verification.json。docs/MANAGED_RESULT.md 记录上一版 PR #10 的基线。\n"
    "unity 子目录包含同一规则源码与程序集定义。当前版本的 Player 尚待宿主回放验证。\n").encode()
files["contents.sha256"]="".join(hashlib.sha256(files[k]).hexdigest()+"  "+k+"\n" for k in sorted(files)).encode()
with ZipFile(args.output,"w") as z:
    for name,payload in sorted(files.items()):
        entry=ZipInfo(name,(2026,1,1,0,0,0))
        entry.compress_type=ZIP_DEFLATED
        z.writestr(entry,payload)
raw=args.output.read_bytes()
print(json.dumps({"file":args.output.name,"bytes":len(raw),"sha256":hashlib.sha256(raw).hexdigest(),
                  "core_dll_sha256":hashlib.sha256(files["cli/MingMo.Core.dll"]).hexdigest()}))

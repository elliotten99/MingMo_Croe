"""Run against two prebuilt Release CLIs in a fresh output directory."""
from pathlib import Path
from subprocess import run
import argparse
import json
import shutil

def check(ok, why):
    if not ok:
        raise AssertionError(why)

def test_cli(cli, out):
    def call(*flags, fail=False):
        result = run(["dotnet", cli, *flags], cwd=out, capture_output=True)
        if fail:
            check(result.returncode==2 and not result.stdout.strip(), ("expected rejection", flags))
            return
        check(result.returncode==0, (flags, result.stderr.decode()))
        return json.loads(result.stdout)

    for name in ("1636","1636-open","whole-2592000","whole-10411217"):
        source = out/(name+".sav")
        target = out/(name+".upgraded")
        before = source.read_bytes()
        cmd = ["--upgrade-geography",source,"--save"]
        call("--load",source,"--clock",fail=True)
        call(*cmd,source,fail=True)
        receipt = call(*cmd,target)["receipt"]
        check(receipt==json.loads((out/(name+".receipt")).read_text()),"receipt mismatch")
        expected = (out/(name+".expected")).read_bytes()
        check(expected==target.read_bytes(),"different upgraded file")
        call(*cmd,target,fail=True)
        check(before==source.read_bytes() and expected==target.read_bytes(),"overwrote save")
        verify = call("--load",target,"--clock")
        check(verify["state_sha256"]==receipt["Text"]["target_state"] and
              verify["now"]==receipt["Numbers"]["source_seconds"],"unreadable new archive")
        print("PASS CLI",name,verify["state_sha256"],flush=True)

    bad = out/"bad.sav"
    bad.write_bytes((out/"1636.sav").read_bytes()[:-13])
    for name in ("bad.sav","label.sav","district.sav","subpolicy.sav","rule.sav","1636.upgraded"):
        call("--upgrade-geography",name,"--save","rejected.sav",fail=True)
        check(not (out/"rejected.sav").exists(),"partial invalid import")
    call("--upgrade-geography","1636.sav",fail=True)
    call("--upgrade-geography","1636.sav","--save","rejected.sav","--seed","1",fail=True)
    check(not (out/"rejected.sav").exists() and not list(out.glob("*.tmp")),"leftover files")
    print("PASS CLI rejected mismatches, truncation, overwrite, repeated import, and extra options")

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("old_cli",type=Path)
    p.add_argument("new_cli",type=Path)
    p.add_argument("output",type=Path)
    args=p.parse_args()
    root=args.output.resolve()
    root.mkdir(parents=True,exist_ok=False)
    out=root/"saves"
    out.mkdir()
    project=root/"project"
    project.mkdir()
    for ext in ("*.cs","*.csproj"):
        for item in Path(__file__).parent.glob(ext):
            shutil.copyfile(item,project/item.name)
    (root/"NuGet.Config").write_text("<configuration><packageSources><clear /></packageSources></configuration>")
    for kind,cli in (("legacy",args.old_cli),("current",args.new_cli)):
        core=cli.resolve().with_name("MingMo.Core.dll")
        check(core.exists() and cli.exists(),"expected Release CLI and adjacent core")
        exe=root/kind
        run(["dotnet","build",project/"UpgradeChecks.csproj","-c","Release","-o",exe,
             "-p:Legacy="+str(kind=="legacy").lower(),"-p:CoreDll="+str(core),"--disable-build-servers"],
            cwd=root,check=True)
        run(["dotnet",exe/"UpgradeChecks.dll",out],cwd=root,check=True)
    test_cli(args.new_cli.resolve(),out)

if __name__=="__main__":
    main()

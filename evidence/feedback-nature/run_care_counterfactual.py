#!/usr/bin/env python3
"""Build the isolated actual-World test against a selected existing Core DLL."""
import argparse
import hashlib
import json
import subprocess
import tempfile
from pathlib import Path
from xml.sax.saxutils import escape


def main():
    root=Path(__file__).resolve().parents[2]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--core",type=Path,default=root/"src/MingMo.Core/bin/Release/netstandard2.1/MingMo.Core.dll")
    parser.add_argument("--dotnet",type=Path,default=root.parent/"dotnet-sdk/dotnet")
    parser.add_argument("--out",type=Path,default=root/"evidence/feedback-nature/care-counterfactual.json")
    args=parser.parse_args()
    core=args.core.resolve();sdk=args.dotnet.resolve();test=root/"tests/MingMo.Tests/NatureFeedbackChecks.cs"
    out={"core_sha256":hashlib.sha256(core.read_bytes()).hexdigest(),"test_sha256":hashlib.sha256(test.read_bytes()).hexdigest()}
    with tempfile.TemporaryDirectory(prefix="mingmo-feedback-nature-") as td:
        t=Path(td)
        (t/"NuGet.Config").write_text('<configuration><packageSources><clear/></packageSources></configuration>')
        (t/"Probe.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework><LangVersion>8.0</LangVersion><OutputType>Exe</OutputType><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><Reference Include="MingMo.Core"><HintPath>'+escape(str(core))+'</HintPath></Reference><Compile Include="'+escape(str(test))+'"/><Compile Include="Main.cs"/></ItemGroup></Project>')
        (t/"Main.cs").write_text('using System;using System.Text.Json;using MingMo.Tests;class Probe{static int Main(){try{NatureFeedbackChecks.Run();Console.WriteLine("EVIDENCE="+JsonSerializer.Serialize(NatureFeedbackChecks.Evidence));return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}}')
        build=subprocess.run([str(sdk),"build",str(t/"Probe.csproj"),"-c","Release","--nologo","--configfile",str(t/"NuGet.Config")],capture_output=True,text=True)
        out.update(build_exit=build.returncode,build_log=build.stdout+build.stderr)
        if build.returncode==0:
            run=subprocess.run([str(sdk),str(t/"bin/Release/net8.0/Probe.dll")],capture_output=True,text=True)
            out.update(run_exit=run.returncode,stderr=run.stderr)
            evidence=[s[len("EVIDENCE="):] for s in run.stdout.splitlines() if s.startswith("EVIDENCE=")]
            out["stdout"]="\n".join(s for s in run.stdout.splitlines() if not s.startswith("EVIDENCE="))
            if evidence:out["evidence"]=json.loads(evidence[0])
    args.out.parent.mkdir(parents=True,exist_ok=True)
    encoded=json.dumps(out,ensure_ascii=False,indent=2,sort_keys=True)+"\n"
    args.out.write_text(encoded)
    print(json.dumps({"out":str(args.out),"sha256":hashlib.sha256(encoded.encode()).hexdigest(),"build_exit":out["build_exit"],"run_exit":out.get("run_exit"),"stdout":out.get("stdout","")},ensure_ascii=False,sort_keys=True))
    raise SystemExit(out.get("run_exit",out["build_exit"]))


if __name__=="__main__":main()

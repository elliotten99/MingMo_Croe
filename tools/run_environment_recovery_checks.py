#!/usr/bin/env python3
"""Compile natural-domain checks against a supplied actual C# Core DLL.

Uses only the installed .NET SDK reference packs, an empty NuGet source list,
and an isolated temporary harness. It never rebuilds or edits the supplied core.
"""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import tempfile
from xml.sax.saxutils import escape


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--dotnet", type=Path, required=True)
    p.add_argument("--core-dll", type=Path, required=True)
    p.add_argument("--out", type=Path, required=True)
    a = p.parse_args()
    root = Path(__file__).resolve().parents[1]
    files = [root / "tests/MingMo.Tests" / (n + ".cs") for n in
             ("EnvironmentChecks", "EnvironmentDynamicsChecks", "EnvironmentRecoveryChecks")]
    core = a.core_dll.resolve()
    result = {"scope": "pure natural-domain tests, not procurement/world integration proof",
              "core_dll_sha256": hashlib.sha256(core.read_bytes()).hexdigest(),
              "test_sha256": {f.name: hashlib.sha256(f.read_bytes()).hexdigest() for f in files}}
    with tempfile.TemporaryDirectory(prefix="mingmo-nature-check-") as temporary:
        tmp = Path(temporary)
        (tmp / "NuGet.Config").write_text("<configuration><packageSources><clear /></packageSources></configuration>")
        includes = "".join('<Compile Include="' + escape(str(f), {'"': '&quot;'}) + '" />' for f in files)
        (tmp / "check.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'
            '<OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><LangVersion>8.0</LangVersion>'
            '<EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup>'
            '<Reference Include="MingMo.Core"><HintPath>' + escape(str(core)) + '</HintPath></Reference>' +
            includes + '<Compile Include="Main.cs" /></ItemGroup></Project>')
        (tmp / "Main.cs").write_text('using System; using MingMo.Core; using MingMo.Tests; '
            'class Probe { static int Main() { try { Console.WriteLine("core-rules="+SourceIdentity.Sha256); '
            'EnvironmentChecks.Run(); EnvironmentDynamicsChecks.Run(); EnvironmentRecoveryChecks.Run(); '
            'return 0; } catch(Exception e) { Console.Error.WriteLine(e); return 1; } } }')
        build = subprocess.run([str(a.dotnet.resolve()), "build", str(tmp / "check.csproj"), "-c", "Release",
            "--nologo", "--configfile", str(tmp / "NuGet.Config")], capture_output=True, text=True)
        result["build_exit"] = build.returncode
        result["build_log"] = build.stdout + build.stderr
        if build.returncode == 0:
            run = subprocess.run([str(a.dotnet.resolve()), str(tmp / "bin/Release/net8.0/check.dll")],
                                 capture_output=True, text=True)
            result.update(run_exit=run.returncode, stdout=run.stdout, stderr=run.stderr)
    a.out.parent.mkdir(parents=True, exist_ok=True)
    a.out.write_text(json.dumps(result, ensure_ascii=False, indent=2, sort_keys=True) + "\n")
    print(json.dumps(result, ensure_ascii=False, indent=2, sort_keys=True))
    raise SystemExit(result.get("run_exit", result["build_exit"]))


if __name__ == "__main__":
    main()

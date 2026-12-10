#!/usr/bin/env python3
"""Independently compile one supplied test against the fixed real Core; preserve its evidence."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile


def sha(data):
    return hashlib.sha256(data).hexdigest()


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--test-file',type=Path,required=True);p.add_argument('--type',required=True);p.add_argument('--core-dll',type=Path,required=True);p.add_argument('--expected-source',required=True);p.add_argument('--sdk',type=Path,required=True);p.add_argument('--out',type=Path,required=True);a=p.parse_args()
    if not re.fullmatch(r'[A-Za-z_][A-Za-z_0-9.]*',a.type):raise ValueError('Expected a C# qualified type name')
    out=a.out.resolve();out.mkdir(parents=True,exist_ok=False);core=a.core_dll.read_bytes();test=a.test_file.read_bytes();sdk=a.sdk.resolve();dotnet=sdk/('dotnet.exe' if os.name=='nt' else 'dotnet');ref=sorted((sdk/'packs/Microsoft.NETCore.App.Ref').glob('8.*/ref/net8.0'))[-1];csc=sorted((sdk/'sdk').glob('8.*/Roslyn/bincore/csc.dll'))[-1]
    main_source='''using System;using System.IO;using System.Text.Json;using MingMo.Core;
public static class PeerCheckEntry {public static int Main(string[] args){try{
if(SourceIdentity.Sha256!=args[1])throw new Exception("running source mismatch");
TYPE.Run();File.WriteAllText(Path.Combine(args[0],"evidence.json"),JsonSerializer.Serialize(TYPE.Evidence,new JsonSerializerOptions{IncludeFields=true})+"\\n");
File.WriteAllText(Path.Combine(args[0],"checks.json"),JsonSerializer.Serialize(new{passed=true,source=SourceIdentity.Sha256})+"\\n");return 0;
}catch(Exception e){File.WriteAllText(Path.Combine(args[0],"checks.json"),JsonSerializer.Serialize(new{passed=false,source=SourceIdentity.Sha256,reason=e.ToString()})+"\\n");Console.Error.WriteLine(e);return 1;}}}'''.replace('TYPE',a.type)
    (out/'Main.cs').write_text(main_source,encoding='utf-8');(out/a.test_file.name).write_bytes(test)
    manifest={'core_dll_sha256':sha(core),'test_code_sha256':sha(test),'entry_sha256':sha(main_source.encode()),'test_type':a.type,'expected_source':a.expected_source}
    with tempfile.TemporaryDirectory(prefix='mingmo-peer-feedback-qa-') as temporary:
        temp=Path(temporary);(temp/'MingMo.Core.dll').write_bytes(core);(temp/a.test_file.name).write_bytes(test);(temp/'Main.cs').write_text(main_source,encoding='utf-8');exe=temp/'peer-check.dll'
        command=[str(dotnet),str(csc),'-nologo','-langversion:8.0','-optimize+','-target:exe','-main:PeerCheckEntry','-out:'+str(exe),'-reference:'+str(temp/'MingMo.Core.dll')]+['-reference:'+str(r) for r in sorted(ref.glob('*.dll'))]+[str(temp/'Main.cs'),str(temp/a.test_file.name)]
        built=subprocess.run(command,capture_output=True);(out/'build.stdout').write_bytes(built.stdout);(out/'build.stderr').write_bytes(built.stderr)
        if built.returncode:raise RuntimeError('Peer test did not compile')
        (temp/'peer-check.runtimeconfig.json').write_text(json.dumps({'runtimeOptions':{'tfm':'net8.0','framework':{'name':'Microsoft.NETCore.App','version':ref.parents[1].name}}}))
        with (out/'run.stdout').open('wb') as stdout,(out/'run.stderr').open('wb') as stderr:result=subprocess.run([str(dotnet),str(exe),str(out),a.expected_source],stdout=stdout,stderr=stderr)
        manifest['exit']=result.returncode
    (out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n',encoding='utf-8');print(json.dumps(manifest));return result.returncode
if __name__=='__main__':raise SystemExit(main())

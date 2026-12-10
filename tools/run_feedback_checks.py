#!/usr/bin/env python3
"""Compile only the independent QA entry point against a fixed real Core DLL and run it."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile
import time


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--core-dll', type=Path, required=True);p.add_argument('--sdk', type=Path, required=True)
    p.add_argument('--expected-source', required=True);p.add_argument('--out', type=Path, required=True)
    p.add_argument('--cases', nargs='+', default=['ordinary', 'pressure', 'buffer'])
    p.add_argument('--seed', type=int, default=0);p.add_argument('--months', type=int, default=72)
    p.add_argument('--set', action='append', nargs=3, default=[], metavar=('DOMAIN', 'KEY', 'INTEGER'))
    p.add_argument('--cli', type=Path);p.add_argument('--hold');p.add_argument('--hold-month', type=int)
    a = p.parse_args();out=a.out.resolve();out.mkdir(parents=True,exist_ok=False)
    core=a.core_dll.resolve();sdk=a.sdk.resolve();dotnet=sdk/('dotnet.exe' if os.name=='nt' else 'dotnet')
    code=Path(__file__).resolve().parents[1]/'tests/MingMo.FeedbackChecks/Program.cs'
    csc=sorted((sdk/'sdk').glob('8.*/Roslyn/bincore/csc.dll'))[-1]
    ref=sorted((sdk/'packs/Microsoft.NETCore.App.Ref').glob('8.*/ref/net8.0'))[-1]
    manifest={'core_dll_sha256':sha(core),'check_code_sha256':sha(code),'expected_source':a.expected_source,'cases':{}}
    if a.cli:manifest['cli_sha256']=sha(a.cli)
    with tempfile.TemporaryDirectory(prefix='mingmo-feedback-qa-') as temporary:
        temp=Path(temporary);frozen_core=temp/'MingMo.Core.dll';frozen_core.write_bytes(core.read_bytes())
        frozen_code=temp/'FeedbackChecks.cs';frozen_code.write_bytes(code.read_bytes());exe=temp/'FeedbackChecks.dll'
        command=[str(dotnet),str(csc),'-nologo','-optimize+','-langversion:8.0','-target:exe','-main:MingMo.FeedbackChecks.Program','-out:'+str(exe),'-reference:'+str(frozen_core)]
        command+=['-reference:'+str(r) for r in sorted(ref.glob('*.dll'))]+[str(frozen_code)]
        built=subprocess.run(command,capture_output=True);(out/'build.stdout').write_bytes(built.stdout);(out/'build.stderr').write_bytes(built.stderr)
        if built.returncode:raise RuntimeError('Independent QA entry point did not compile')
        (temp/'FeedbackChecks.runtimeconfig.json').write_text(json.dumps({'runtimeOptions':{'tfm':'net8.0','framework':{'name':'Microsoft.NETCore.App','version':ref.parents[1].name}}}))
        manifest['probe_dll_sha256']=sha(exe)
        for case in a.cases:
            dest=out/case;command=[str(dotnet),str(exe),'--case',case,'--seed',str(a.seed),'--months',str(a.months),'--out',str(dest)]
            for setting in a.set:command+=['--set',*setting]
            if a.hold:command+=['--hold',a.hold,'--hold-month',str(a.hold_month)]
            print(json.dumps({'starting':case,'seed':a.seed,'settings':a.set}),flush=True);began=time.monotonic()
            with (out/(case+'.stdout')).open('wb') as stdout,(out/(case+'.stderr')).open('wb') as stderr:
                result=subprocess.run(command,stdout=stdout,stderr=stderr)
            row={'command':command[2:],'exit':result.returncode,'seconds':round(time.monotonic()-began,3)}
            if (dest/'checks.json').exists():
                row['checks']=json.loads((dest/'checks.json').read_bytes())
                if row['checks']['source']!=a.expected_source:raise ValueError('Actual running source differs from fixed expected source')
            if (dest/'world.json.gz').exists():row['raw_sha256']=sha(dest/'world.json.gz')
            if a.cli and result.returncode==0 and not a.hold:
                raw=subprocess.check_output([str(dotnet),str(a.cli.resolve()),'--load',str(dest/'day359.mms'),'--day','390'])
                (dest/'cli-day390.json').write_bytes(raw);cli=json.loads(raw)
                row['independent_cli_replay_matches']=cli['state_sha256']==row['checks']['replay_day390_state_sha256']
                if not row['independent_cli_replay_matches']:raise ValueError('Formal CLI differs after same saved cross-year prefix')
            manifest['cases'][case]=row
            (out/'run.json').write_text(json.dumps(manifest,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
            print(json.dumps({'finished':case,'exit':result.returncode,'seconds':row['seconds']}),flush=True)
    if sha(core)!=manifest['core_dll_sha256']:raise ValueError('Original Core DLL changed during run')
    if a.cli and sha(a.cli)!=manifest['cli_sha256']:raise ValueError('CLI changed during run')
    return int(any(row['exit'] for row in manifest['cases'].values()))


if __name__=='__main__':
    raise SystemExit(main())

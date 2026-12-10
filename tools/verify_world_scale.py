#!/usr/bin/env python3
"""Offline compile and one fresh headless C# process per quantity scale. No simulated rules in Python."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import time


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--source-tree',type=Path,required=True);p.add_argument('--revision',default='HEAD')
    p.add_argument('--working-tree',action='store_true');p.add_argument('--sdk',type=Path,required=True)
    p.add_argument('--out',type=Path,required=True);p.add_argument('--months',type=int,default=6)
    p.add_argument('--base-people-per-region',type=int,default=10000);p.add_argument('--scales',type=int,nargs='+',default=[1,10,100])
    p.add_argument('--extra-active-regions',type=int,default=0);p.add_argument('--building-assets',action='store_true');p.add_argument('--asset-checks',action='store_true');p.add_argument('--quick',action='store_true');p.add_argument('--timeout',type=int,default=180)
    a=p.parse_args();tree=a.source_tree.resolve();out=a.out.resolve();out.mkdir(parents=True,exist_ok=False)
    def git(*args):return subprocess.check_output(['git','-C',str(tree),*args])
    commit=git('rev-parse',a.revision+'^{commit}').decode().strip()
    if a.working_tree:
        sources={str(f.relative_to(tree)).replace(os.sep,'/'):f.read_bytes() for f in (tree/'src/MingMo.Core').glob('*.cs')}
    else:
        names=git('ls-tree','-r','--name-only',commit,'src/MingMo.Core').decode().splitlines()
        sources={n:git('show',commit+':'+n) for n in names if n.endswith('.cs') and '/obj/' not in n and '/bin/' not in n}
    h=hashlib.sha256()
    for name,data in sorted(sources.items(),key=lambda x:Path(x[0]).name):
        if Path(name).name!='SourceIdentity.cs':h.update(Path(name).name.encode()+b'\0'+data.replace(b'\r\n',b'\n')+b'\0')
    declared=re.search(rb'Sha256\s*=\s*"([a-f0-9]{64})"',sources['src/MingMo.Core/SourceIdentity.cs']).group(1).decode()
    if h.hexdigest()!=declared:raise ValueError('Source snapshot identity mismatch')
    if a.working_tree and any((tree/n).read_bytes()!=data for n,data in sources.items()):raise ValueError('Source changed while freezing input')
    sdk=a.sdk.resolve();dotnet=sdk/('dotnet.exe' if os.name=='nt' else 'dotnet')
    csc=sorted((sdk/'sdk').glob('8.*/Roslyn/bincore/csc.dll'))[-1];ref=sorted((sdk/'packs/Microsoft.NETCore.App.Ref').glob('8.*/ref/net8.0'))[-1]
    probe=Path(__file__).resolve().parents[1]/'tests/MingMo.Tests/MacroScaleProbe.cs'
    manifest={'base_commit':commit,'source_mode':'working_snapshot' if a.working_tree else 'commit','rules':declared,'probe_sha256':hashlib.sha256(probe.read_bytes()).hexdigest(),'source_files':{n:hashlib.sha256(d).hexdigest() for n,d in sources.items()},'compiler_optimization':True,'method':'asset custody/authority checks' if a.asset_checks else 'one fresh process per scale; same existing region/route/resource families; no thresholds'}
    (out/'source-manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    cases=[]
    with tempfile.TemporaryDirectory(prefix='mingmo-headless-scale-') as d:
        d=Path(d);files=[]
        for name,data in sources.items():f=d/Path(name).name;f.write_bytes(data);files.append(f)
        f=d/probe.name;f.write_bytes(probe.read_bytes());files.append(f)
        if a.asset_checks:
            asset_test=probe.with_name('BuildingAssetChecks.cs');f=d/asset_test.name;f.write_bytes(asset_test.read_bytes());files.append(f);manifest['asset_test_sha256']=hashlib.sha256(asset_test.read_bytes()).hexdigest()
            (out/'source-manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
        exe=d/'probe.dll'
        command=[str(dotnet),str(csc),'-nologo','-langversion:8.0','-optimize+','-target:exe','-main:MingMo.Tests.'+('BuildingAssetChecks' if a.asset_checks else 'MacroScaleProbe'),'-out:'+str(exe)]
        command+=['-reference:'+str(r) for r in sorted(ref.glob('*.dll'))]+[str(f) for f in files]
        built=subprocess.run(command,capture_output=True);(out/'build.stdout').write_bytes(built.stdout);(out/'build.stderr').write_bytes(built.stderr)
        if built.returncode:raise RuntimeError('Real C# probe compilation failed; inspect build output')
        (d/'probe.runtimeconfig.json').write_text(json.dumps({'runtimeOptions':{'tfm':'net8.0','framework':{'name':'Microsoft.NETCore.App','version':ref.parents[1].name}}}))
        for scale in ([1] if a.asset_checks else a.scales):
            result_file=out/'checks/checks.json' if a.asset_checks else out/f'scale-{scale}.json'
            command=[str(dotnet),str(exe),'--population-multiplier',str(scale),'--asset-multiplier',str(scale),'--base-people-per-region',str(a.base_people_per_region),'--months',str(a.months),'--extra-active-regions',str(a.extra_active_regions),'--out',str(result_file)]
            if a.asset_checks:command=[str(dotnet),str(exe),'--out',str(out/'checks')]+(['--quick'] if a.quick else [])
            elif a.building_assets:command+=['--building-assets']
            began=time.perf_counter();status='completed'
            with (out/f'scale-{scale}.stdout').open('wb') as stdout,(out/f'scale-{scale}.stderr').open('wb') as stderr:
                try:result=subprocess.run(command,stdout=stdout,stderr=stderr,timeout=a.timeout,env=dict(os.environ,DOTNET_CLI_TELEMETRY_OPTOUT='1'));code=result.returncode
                except subprocess.TimeoutExpired:status='not_completed_within_measurement_window';code=None
            record={'scale':scale,'command':command,'status':status,'exit':code,'process_wall_seconds':round(time.perf_counter()-began,3)}
            if result_file.exists():
                record['measurement']=json.loads(result_file.read_text());record['sha256']=hashlib.sha256(result_file.read_bytes()).hexdigest()
            else:record['scope']='No performance pass/fail inferred; retained failed or incomplete operation.'
            cases.append(record);print(json.dumps({k:v for k,v in record.items() if k!='measurement'}),flush=True)
    report={'manifest':manifest,'cases':cases,'threshold':'No acceptance threshold invented','fixed_axes_checks':{}}
    done=[r['measurement'] for r in cases if r['exit']==0]
    if done and not a.asset_checks:
        for key in ('active_regions','directional_routes','physical_corridors','stock_resource_kind_count'):
            report['fixed_axes_checks'][key]=len({r[key] for r in done})==1
        for stage in ('initial_records','final_records'):
            report['fixed_axes_checks'][stage]={key:len({r[stage][key] for r in done})==1 for key in ('age_cohort_records','training_cohort_records','pending_qualification_records','population_category_cells','asset_stock_records','asset_family_count','asset_segment_count')}
    (out/'measurements.json').write_text(json.dumps(report,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    print(json.dumps({'out':str(out/'measurements.json'),'completed':len(done),'attempted':len(cases),'fixed_axes_checks':report['fixed_axes_checks']},ensure_ascii=False))
    return 0 if len(done)==len(cases) else 1


if __name__=='__main__':raise SystemExit(main())

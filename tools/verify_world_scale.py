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

from core_source_inventory import core_source_digest_from_sources, rule_sources, has_agency, AGENCY


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--source-tree',type=Path,required=True);p.add_argument('--revision',default='HEAD')
    p.add_argument('--working-tree',action='store_true');p.add_argument('--sdk',type=Path,required=True)
    p.add_argument('--world-baseline',choices=['auto','daily-livelihood-v1','daily-qualification-v2','daily-employment-v3','monthly-legacy'],default='auto',
                   help='auto selects the new default when the source exposes it; older sources remain explicitly labeled monthly legacy')
    p.add_argument('--day-timing',action='store_true',help='Time each AdvanceTo(day), reporting ordinary and month-end days separately.')
    p.add_argument('--out',type=Path,required=True);p.add_argument('--months',type=int,default=6)
    p.add_argument('--start-year',type=int,default=1627)
    p.add_argument('--preserve-opening-quantities',action='store_true',help='Keep native per-region people. Use --scales 1.')
    p.add_argument('--day-checkpoints',action='store_true',help='Persist actual daily state, including midpoint replay.')
    p.add_argument('--detailed-census',action='store_true',help='Synthetic opening splits the qualification census into three published buckets, no extra people.')
    p.add_argument('--extra-corridors',type=int,default=0,help='Add ordered non-adjacent region pairs to the existing transport network.')
    p.add_argument('--base-people-per-region',type=int,default=10000);p.add_argument('--scales',type=int,nargs='+',default=[1,10,100])
    p.add_argument('--extra-active-regions',type=int,default=0);p.add_argument('--building-assets',action='store_true');p.add_argument('--asset-checks',action='store_true');p.add_argument('--quick',action='store_true');p.add_argument('--timeout',type=int,default=180)
    a=p.parse_args()
    if a.asset_checks and (a.day_timing or a.day_checkpoints or a.extra_corridors or a.detailed_census or a.preserve_opening_quantities or a.start_year!=1627):
        p.error('Select either asset checks or a scale workload')
    if a.preserve_opening_quantities and a.scales!=[1]:p.error('Use --scales 1 when preserving quantities')
    if len(set(a.scales))!=len(a.scales) or min(a.scales)<1:p.error('Scales must be unique positive integers')
    if min(a.extra_active_regions,a.extra_corridors)<0:p.error('Negative topology changes are invalid')
    if a.day_checkpoints and a.world_baseline=='monthly-legacy':p.error('Checkpoints require a daily baseline')
    if a.detailed_census and not a.preserve_opening_quantities:p.error('Synthetic census requires native opening quantities')
    if a.months<1 or a.timeout<=0:p.error('Use a positive horizon and timeout')
    tree=a.source_tree.resolve();out=a.out.resolve();out.mkdir(parents=True,exist_ok=False)
    def git(*args):return subprocess.check_output(['git','-C',str(tree),*args])
    commit=git('rev-parse',a.revision+'^{commit}').decode().strip()
    core_prefix='src/MingMo.Core/'
    agency_prefix='src/'+AGENCY+'/'
    if a.working_tree:
        sources={f.relative_to(tree).as_posix():f.read_bytes() for _,f in rule_sources(tree/'src/MingMo.Core')}
    else:
        roots=[core_prefix]
        if has_agency(git('show',commit+':'+core_prefix+'MingMo.Core.csproj')):
            roots.append(agency_prefix)
        names=git('ls-tree','-r','--name-only',commit,*roots).decode().splitlines()
        sources={n:git('show',commit+':'+n) for n in names if n.endswith('.cs')
                 and '/obj/' not in n and '/bin/' not in n}
    relative_sources={name.removeprefix(core_prefix) if name.startswith(core_prefix)
                      else name.removeprefix('src/'):data for name,data in sources.items()}
    declared=re.search(rb'Sha256\s*=\s*"([a-f0-9]{64})"',sources[core_prefix+'SourceIdentity.cs']).group(1).decode()
    if core_source_digest_from_sources(relative_sources.items())!=declared:raise ValueError('Source snapshot identity mismatch')
    if a.working_tree and any((tree/n).read_bytes()!=data for n,data in sources.items()):raise ValueError('Source changed while freezing input')
    sdk=a.sdk.resolve();dotnet=sdk/('dotnet.exe' if os.name=='nt' else 'dotnet')
    csc=sorted((sdk/'sdk').glob('8.*/Roslyn/bincore/csc.dll'))[-1];ref=sorted((sdk/'packs/Microsoft.NETCore.App.Ref').glob('8.*/ref/net8.0'))[-1]
    probe=Path(__file__).resolve().parents[1]/'tests/MingMo.Tests/MacroScaleProbe.cs'
    manifest={'base_commit':commit,'source_mode':'working_snapshot' if a.working_tree else 'commit','rules':declared,'world_baseline_requested':a.world_baseline,'probe_sha256':hashlib.sha256(probe.read_bytes()).hexdigest(),'source_files':{n:hashlib.sha256(d).hexdigest() for n,d in sources.items()},'compiler_optimization':True,'method':'asset custody/authority checks' if a.asset_checks else 'one fresh process per scale; same existing region/route/resource families; no thresholds'}
    (out/'source-manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
    cases=[]
    with tempfile.TemporaryDirectory(prefix='mingmo-headless-scale-') as d:
        d=Path(d);files=[];agency_files=[]
        for name,data in sources.items():
            f=d/name;f.parent.mkdir(parents=True,exist_ok=True);f.write_bytes(data)
            (agency_files if name.startswith(agency_prefix) else files).append(f)
        probe_relative=Path('tests/MingMo.Tests')/probe.name
        f=d/probe_relative;f.parent.mkdir(parents=True,exist_ok=True);f.write_bytes(probe.read_bytes());files.append(f)
        if a.asset_checks:
            asset_test=probe.with_name('BuildingAssetChecks.cs');f=d/'tests/MingMo.Tests'/asset_test.name;f.write_bytes(asset_test.read_bytes());files.append(f);manifest['asset_test_sha256']=hashlib.sha256(asset_test.read_bytes()).hexdigest()
            (out/'source-manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
        exe=d/'probe.dll'
        command=[str(dotnet),str(csc),'-nologo','-langversion:8.0','-optimize+','-target:exe','-main:MingMo.Tests.'+('BuildingAssetChecks' if a.asset_checks else 'MacroScaleProbe'),'-out:'+str(exe)]
        framework=['-reference:'+str(r) for r in sorted(ref.glob('*.dll'))]
        if agency_files:
            assembly=d/(AGENCY+'.dll')
            subprocess.run([str(dotnet),str(csc),'-nologo','-langversion:8.0','-optimize+',
                            '-target:library','-out:'+str(assembly),*framework,*map(str,agency_files)],check=True)
            command.append('-reference:'+str(assembly))
        command+=framework+[str(f) for f in files]
        built=subprocess.run(command,capture_output=True);(out/'build.stdout').write_bytes(built.stdout);(out/'build.stderr').write_bytes(built.stderr)
        if built.returncode:raise RuntimeError('Real C# probe compilation failed; inspect build output')
        (d/'probe.runtimeconfig.json').write_text(json.dumps({'runtimeOptions':{'tfm':'net8.0','framework':{'name':'Microsoft.NETCore.App','version':ref.parents[1].name}}}))
        for scale in ([1] if a.asset_checks else a.scales):
            result_file=out/'checks/checks.json' if a.asset_checks else out/f'scale-{scale}.json'
            command=[str(dotnet),str(exe),'--population-multiplier',str(scale),'--asset-multiplier',str(scale),'--base-people-per-region',str(a.base_people_per_region),'--months',str(a.months),'--extra-active-regions',str(a.extra_active_regions),'--world-baseline',a.world_baseline,'--out',str(result_file)]
            if a.asset_checks:command=[str(dotnet),str(exe),'--out',str(out/'checks')]+(['--quick'] if a.quick else [])
            elif a.building_assets:command+=['--building-assets']
            if a.day_timing:command+=['--day-timing']
            if not a.asset_checks:
                command+=['--start-year',str(a.start_year),'--extra-corridors',str(a.extra_corridors)]
                if a.day_checkpoints:command+=['--day-checkpoints']
                if a.preserve_opening_quantities:command+=['--preserve-opening-quantities']
                if a.detailed_census:command+=['--detailed-census']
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
        for measurement in done:
            if a.world_baseline!='auto' and measurement['world_baseline']!=a.world_baseline:
                raise ValueError('Scale probe used a different world baseline')
            work=measurement['workload']
            if (work['start_year'],work['preserve_opening_quantities'],work['day_checkpoints'],
                work['detailed_census'],work['extra_corridors'])!=(a.start_year,a.preserve_opening_quantities,
                    a.day_checkpoints,a.detailed_census,a.extra_corridors):
                raise ValueError('Requested workload was not applied')
            if measurement['rules']!=declared or measurement['day']!=30*a.months or measurement['extra_active_regions']!=a.extra_active_regions:
                raise ValueError('Probe snapshot mismatch')
            if a.months>=2 and not measurement['replay']['equal_final_state']:raise ValueError('No equal replay')
            if a.day_timing:
                for kind,expected in [('ordinary',29*a.months),('month_end',a.months)]:
                    if measurement['day_latency'][kind]['samples']!=expected:
                        raise ValueError('Incomplete daily timing sample')
        for key in ('active_regions','directional_routes','physical_corridors','stock_resource_kind_count'):
            report['fixed_axes_checks'][key]=len({r[key] for r in done})==1
        for stage in ('initial_records','final_records'):
            report['fixed_axes_checks'][stage]={key:len({r[stage][key] for r in done})==1 for key in ('age_cohort_records','training_cohort_records','pending_qualification_records','population_category_cells','asset_stock_records','asset_family_count','asset_segment_count')}
    (out/'measurements.json').write_text(json.dumps(report,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    print(json.dumps({'out':str(out/'measurements.json'),'completed':len(done),'attempted':len(cases),'fixed_axes_checks':report['fixed_axes_checks']},ensure_ascii=False))
    return 0 if len(done)==len(cases) else 1


if __name__=='__main__':raise SystemExit(main())

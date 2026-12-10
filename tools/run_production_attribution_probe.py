#!/usr/bin/env python3
"""Build a short independent host against the provided production DLL. Never builds or edits simulation rules."""
import argparse,hashlib,json,shutil,subprocess,time
from pathlib import Path
from xml.sax.saxutils import escape
RULES='240d40e8b8009c27f72ebf8ce25a16cf62926f8f352646f7f5604dd4bda8a75a'
CORE='7b49aa6c9a98d3dd34ef6eda1749ce841ec58ade2eba0ea9fd29b24d1b4e4d40'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def main():
 p=argparse.ArgumentParser(description=__doc__)
 for x in ('core','sdk','out'):p.add_argument('--'+x,type=Path,required=True)
 p.add_argument('--mode',choices=['fixtures','native','loss'],required=True);p.add_argument('--checkpoint',type=Path);a=p.parse_args();assert sha(a.core)==CORE,'Production DLL mismatch';assert a.mode!='native'or a.checkpoint
 a.out.mkdir(exist_ok=False);h=a.out/'host';h.mkdir();src=Path(__file__).with_name('ProductionAttributionProbe.cs');shutil.copy2(src,h/src.name)
 (h/'Probe.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType><LangVersion>8.0</LangVersion><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><Reference Include="MingMo.Core"><HintPath>'+escape(str(a.core.resolve()))+'</HintPath></Reference><Compile Include="ProductionAttributionProbe.cs"/></ItemGroup></Project>',encoding='utf-8');(h/'NuGet.Config').write_text('<configuration><packageSources><clear /></packageSources></configuration>',encoding='utf-8')
 (a.out/'inputs.json').write_text(json.dumps({'rules':RULES,'core_sha256':CORE,'probe_sha256':sha(src),'mode':a.mode,'checkpoint_sha256':sha(a.checkpoint)if a.checkpoint else None},indent=2)+'\n')
 ops=[];cmds=[('build',['build','--nologo','-c','Release',str(h/'Probe.csproj'),'--configfile',str(h/'NuGet.Config')]),('run',[str(h/'bin/Release/net8.0/Probe.dll'),RULES,str(a.out/'run'),a.mode]+([str(a.checkpoint)]if a.checkpoint else[]))]
 for name,args in cmds:
  t=time.monotonic()
  with(a.out/(name+'.stdout')).open('wb')as so,(a.out/(name+'.stderr')).open('wb')as se:r=subprocess.run([str(a.sdk.resolve()),*args],stdout=so,stderr=se)
  row={'name':name,'actual_exit':r.returncode,'seconds':round(time.monotonic()-t,3),'stdout_sha256':sha(a.out/(name+'.stdout')),'stderr_sha256':sha(a.out/(name+'.stderr'))};ops.append(row);(a.out/'operations.json').write_text(json.dumps(ops,indent=2)+'\n');print(json.dumps(row),flush=True)
  if r.returncode:return r.returncode
 return 0
if __name__=='__main__':raise SystemExit(main())

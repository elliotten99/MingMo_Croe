"""Compare equal-population synthetic scenarios and reject invalid opening inputs."""
import argparse
import json
from pathlib import Path
import subprocess
import tempfile

parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument("--cli",required=True)
parser.add_argument("--dotnet",default="dotnet")
args=parser.parse_args()
root=Path(__file__).resolve().parents[2]/"tests"/"fixtures"/"occupation"
def run(path,year=1627):
    return subprocess.run([args.dotnet,args.cli,"--start-year",str(year),"--population-composition",str(path),"--content-pack"],capture_output=True,text=True)
with tempfile.TemporaryDirectory() as tmp:
    paths=[root/"sparse-1627.json", root/"available-1627.json"]
    openings=[json.loads(run(p).stdout)["opening"] for p in paths]
    a,b=openings
    assert set(a["Regions"])==set(b["Regions"]) and len(a["Regions"])==19
    assert a["Metadata"]["Numbers"]["population_composition_enabled"]==1
    for k in a["Regions"]:
        x,y=a["Regions"][k],b["Regions"][k]
        assert x["People"]==y["People"] and x["Silver"]==y["Silver"] and x["Grain"]==y["Grain"]
        assert x["Numbers"]["initial_qualified_bp"]==y["Numbers"]["initial_qualified_bp"]
        for o in openings:
            row=o["Evidence"]["composition/"+k+"/initial_clerical"]
            assert row["Numbers"]["opening"]==o["Regions"][k]["Numbers"]["initial_clerical_qualified"]
            assert row["Text"]["numeric_historical_status"]=="unknown"
        assert y["Numbers"]["initial_clerical_qualified"]-x["Numbers"]["initial_clerical_qualified"]==(3 if k=="central_plains" else 0)
    assert run(paths[0],1640).returncode==2
    for issue in ["missing","negative","too_many","unknown","duplicate"]:
        d=json.loads(paths[0].read_text());g=d["initial_clerical"]
        if issue=="missing": del g["shuntian"]
        if issue=="unknown":g["unmapped"]=1
        if issue=="negative":g["shuntian"]=-1
        if issue=="too_many":g["shuntian"]=10**8
        s=json.dumps(d)
        if issue=="duplicate":s=s.replace('"shuntian":','"shuntian": 1, "shuntian":')
        f=Path(tmp)/"bad.json";f.write_text(s)
        assert run(f).returncode==2,issue
print("PASS two scoped synthetic openings and six invalid inputs")

"""Verify natural branch events against on-book funds, official arrivals and actual authority."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path

R="25d7c079b908355e530d9131b40cc8e23e222f05b2a8b32d0e61d923c78536ed"
HERE=Path(__file__).resolve().parent


def read(path):
    return json.loads(path.read_bytes())


def single(xs):
    rows=list(xs)
    assert len(rows)==1, rows
    return rows[0]


def district(w,month,rid):
    return single(r for r in w["checkpoints"] if r["m"]==month and r["rid"]==rid)


def events(w,topic,rid=None):
    return [r for r in w["events"] if r["fact"]["Topic"]==topic and (rid is None or r["fact"]["Subject"]==rid)]


def cash(w,ref,rid,purpose):
    receipt=single(r for r in w["receipts"] if r["Id"]==ref)
    assert receipt["Topic"]=="investment_settled" and receipt["Status"]=="received" and receipt["Recipient"]=="region:"+rid
    assert receipt["Values"]["Text"]["purpose"]==purpose
    transfer=single(f for f in w["flows"] if f["Id"] in receipt["Values"]["Refs"])
    assert (transfer["Origin"],transfer["Destination"],transfer["Purpose"],transfer["SettledMonth"],transfer["Silver"])==(
        "treasury:ming",rid,purpose,receipt["SourceMonth"],receipt["Values"]["Numbers"]["amount"])
    assert transfer["Status"]=="settled" and transfer["StartMonth"]<transfer["SettledMonth"]<receipt["ReceivedMonth"]
    return dict(id=transfer["Id"],silver=transfer["Silver"],posted=transfer["StartMonth"],settled=transfer["SettledMonth"],
                received=receipt["ReceivedMonth"],notice=receipt["Id"])


def pair(a,b,key):
    assert a["rules"]==b["rules"]==R and a["openingResources"]==b["openingResources"]
    assert a["distinctPeopleAtStart"]==b["distinctPeopleAtStart"]==4295 and a["totalSilver"]==b["totalSilver"]
    oa=a["options"].copy();ob=b["options"].copy()
    assert not oa.get("regional_office") and ob.pop("regional_office")["Numbers"]=={key:0} and oa==ob
    assert (a["fixture"],a["seed"],a["year"],a["months"])==(b["fixture"],b["seed"],b["year"],b["months"])


def short():
    a,b=(read(HERE/t/"witness.json") for t in ("ordinary","no-delegation"))
    pair(a,b,"register_delegation_enabled")
    assert a["year"]==1640 and a["months"]==72 and a["totalSilver"]==1899
    positive=events(a,"regional_register_surveyed")
    assert [(e["Month"],e["fact"]["Subject"]) for e in positive]==[(10,"nanjing"),(19,"songjiang")]
    assert not events(b,"regional_register_surveyed")
    comparisons=[]
    for e in positive:
        f=e["fact"];rid=f["Subject"]
        assert f["Text"]["signer_role"]=="commissioned_survey_clerks" and f["Numbers"]["clerical_hours"]==1
        assert e["availableClerks"]>=1 and e["sharedHours"]>=e["specialtyHours"]>=1
        ref=single(f["Refs"]);paid=cash(a,ref,rid,"register_review")
        assert paid==cash(b,ref,rid,"register_review") and paid["received"]==e["Month"]-1
        for m in (24,48,60,72):
            x,y=district(a,m,rid),district(b,m,rid)
            assert (x["People"],x["QualifiedWorkers"],x["ClericalServiceWorkers"])==(y["People"],y["QualifiedWorkers"],y["ClericalServiceWorkers"])
            assert x["registerSpent"]==1 and y["registerSpent"]==0 and x["registerReceived"]==y["registerReceived"]==2
            assert x["appointmentReceived"]==y["appointmentReceived"]==0
            assert x["vacant"]==1 and y["vacant"]==0
        comparisons.append(dict(month=e["Month"],place=rid,survey_basis=f["Basis"],money=paid,
                                ordinary_m60=district(a,60,rid),withheld_m60=district(b,60,rid)))
    for w in (a,b):
        assert not events(w,"register_officer_appointed") and not events(w,"register_officer_reported_for_duty")
        assert not events(w,"regional_register_certified") and not any(n["Topic"]=="regional_office_return" for n in w["receipts"])
    return {"same_opening":a["openingResources"],"final_states":[a["state"],b["state"]],"comparisons":comparisons}


def release_worlds(release):
    result=[]
    for f in (release/"matrix"/"1640-ordinary",release/"long"/"1644-ordinary",release/"long"/"1644-s29"):
        path=f/"world.json.gz";raw=path.read_bytes();w=json.loads(gzip.decompress(raw))
        meta=read(f/"world.json.metadata.json")
        assert w["rules_sha"]==meta["rules"]==R
        assert hashlib.sha256(raw).hexdigest()==meta["sha256"] and w["state_sha256"]==meta["end"]
        assert "--population-composition" not in meta["args"]
        specific=[];other=[]
        for bt in w["periods"][48:]:
            for event in bt["facts"].get("public",[]):
                topic=event["Topic"]
                if "signer_role" in event["Text"] or topic.startswith("register_officer_"):
                    specific.append([bt["period"],topic,event["Subject"]])
                if topic=="local_officers_appointed":other.append([bt["period"],event["Subject"],event["Numbers"]["persons"]])
        assert not specific
        result.append(dict(path=str(f.relative_to(release)),year=w["start_year"],seed=w["seed"],months=len(w["periods"]),
                           trajectory_sha=meta["sha256"],specific=specific,general_appointments_m49_on=other))
    return result


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument("release",type=Path)
    args=parser.parse_args()
    print(json.dumps(dict(rules=R,formal=release_worlds(args.release),ordinary1640=short()),indent=2))

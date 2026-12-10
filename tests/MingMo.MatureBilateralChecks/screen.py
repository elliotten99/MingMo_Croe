"""Classify mature-period traffic in each released 132-month world by actual legal endpoints."""
import argparse
from collections import Counter, defaultdict
from itertools import combinations
import gzip
import hashlib
import json
from pathlib import Path

RULES = "375d4ececa159fceb91ba565d7f338d99846fbdf883d24fcf6bac08d55c6e844"

def owner(holder, opening):
    if holder.startswith("treasury:"):
        return holder.split(":")[1]
    region = holder.split(":")[1] if ":" in holder else holder
    return opening[region]["control"]

def screen(path):
    with gzip.open(path, "rt") as f:
        w = json.load(f)
    metadata = json.loads(path.with_suffix("").with_suffix(".json.metadata.json").read_text())
    assert w["rules_sha"] == metadata["rules"] == RULES and w["state_sha256"] == metadata["end"]
    assert hashlib.sha256(path.read_bytes()).hexdigest() == metadata["sha256"] and len(w["periods"]) == 132
    periods = w["periods"]
    pairs = {" | ".join(p):defaultdict(Counter) for p in combinations(sorted(periods[0]["treasury"]), 2)}
    all_counts = Counter()
    def pair(a,b):
        return pairs[" | ".join(sorted((a,b)))]
    for b in periods[48:]:
        for o in b["received"]:
            if o["Topic"] == "diplomatic_reply":
                a, c = o["Source"].split(":")[1], o["Recipient"].split(":")[1]
                pair(a,c)["government_reply"][a+">"+c+"/"+o["Values"]["Text"]["decision"]] += 1
                all_counts["government_reply"] += 1
        for f in b["facts"]["polities"]:
            if f["Topic"] == "regional_compact_acknowledged":
                pair(f["Subject"], f["Text"]["partner"])["acknowledged"][f["Subject"]] += 1
        for p in b["provisions"]:
            origin = p["Polity"]
            dest = owner(p["Target"], periods[b["period"]-2]["regions"])
            all_counts["provision/domestic" if origin==dest else "provision/foreign"] += 1
            if origin!=dest: pair(origin,dest)["external_provision"][origin] += 1
        for p in b["actual_settlements"]:
            assert p["SettledMonth"] == b["period"] and p["StartMonth"] > 1
            opening = periods[p["StartMonth"]-2]["regions"]
            a, c = owner(p["Origin"],opening), owner(p["Destination"],opening)
            cat = p["Kind"] + ("/domestic" if a==c else "/foreign")
            all_counts[cat] += 1
            if a==c: continue
            group = pair(a,c)
            typ = p["Kind"]
            key = a+">"+c+"/"+typ
            group["settled_count"][key] += 1
            for asset in ["Grain","Silver","Fiber","People"]:
                if p[asset]: group["settled_"+asset][key] += p[asset]
            if p["Origin"].startswith("treasury:") and p["Destination"].startswith("treasury:"):
                group["treasury_to_treasury"][typ] += 1
    return {"archive_sha":metadata["sha256"],"count":all_counts,"pairs":pairs}

if __name__=="__main__":
    ap=argparse.ArgumentParser(__doc__)
    ap.add_argument("source",type=Path)
    ap.add_argument("result",type=Path)
    args=ap.parse_args()
    paths=sorted(args.source.glob("*.json.gz"))
    assert len(paths)==10
    result={p.name:screen(p) for p in paths}
    args.result.write_text(json.dumps(result,sort_keys=True,indent=2)+"\n")

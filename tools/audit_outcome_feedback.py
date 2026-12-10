"""Audit the released CLI's aggregate-period evidence. Takes two trajectories differing by one option."""
import argparse
from collections import Counter
import gzip
import json
from pathlib import Path


def read_trajectory(path):
    with gzip.open(path, "rt", encoding="utf-8") as source:
        return json.load(source)


def cabinet_ranks(period):
    return [row for row in period["facts"]["polities"] if row["Topic"] == "cabinet_opportunity_rank"]


def amounts(rows, keys, measure):
    result = Counter()
    for row in rows:
        result[tuple(row[key] for key in keys)] += row[measure]
    return result


def audit_history(periods):
    settlements = {}
    received = {}
    evidence = Counter()
    goals = {}
    for period in periods:
        month = period["period"]
        for rank in cabinet_ranks(period):
            receipt_id = rank["Text"].get("last_payment_receipt")
            if not receipt_id:
                continue
            note = received[receipt_id]
            region = rank["Text"]["region"]
            payer = "treasury:" + rank["Subject"]
            assert note["Recipient"] == "polity:" + rank["Subject"] and note["Source"] == "region:" + region
            assert note["Topic"] == "relief_arrived" and rank["Numbers"]["last_known_paid_month"] == note["SourceMonth"]
            assert note["SourceMonth"] < note["ReceivedMonth"] < month and receipt_id in rank["Refs"]
            source = note["Values"]
            paid = [settlements[ref] for ref in source["Refs"]]
            assert paid and all(row["Origin"] == payer and row["Destination"] == region and row["Kind"] == "relief"
                                and row["SettledMonth"] == note["SourceMonth"] and row["Purpose"] == source["Text"]["purpose"]
                                for row in paid)
            assert 0 < source["Numbers"]["silver"] == sum(row["Silver"] for row in paid)
            evidence[rank["Subject"]] += 1
        for rule in period["facts"]["polities"]:
            if rule["Topic"] == "aggregate_cabinet_plan":
                goals.setdefault(rule["Subject"], set()).add(rule["Text"]["strategy"])
        settlements.update((row["Id"], row) for row in period["actual_settlements"])
        received.update((row["Id"], row) for row in period["received"])
    return {"payment_evidence_used_in_ranking": dict(evidence), "assessed_goals": {k:sorted(v) for k,v in goals.items()}}


def actual_settlement(row):
    return row["Kind"] in {"relief", "tax", "investment", "trade", "payment"}


def political_windows(periods):
    result = []
    for start, end in [(1,min(48,len(periods))), (49,len(periods))]:
        if end < start:
            continue
        foreign = Counter()
        for period in periods[start-1:end]:
            for row in period["actual_settlements"]:
                if row["Kind"] not in {"relief", "tax"}:
                    continue
                is_tax = row["Kind"] == "tax"
                polity = (row["Destination"] if is_tax else row["Origin"]).split(":",1)[1]
                region = row["Origin"] if is_tax else row["Destination"]
                if period["regions"][region]["control"] != polity:
                    foreign[(polity, row["Kind"])] += row["Silver"]
        result.append({"first":start, "last":end, "external_silver_at_settlement": [
            {"polity":p,"kind":k,"silver":v} for (p,k),v in sorted(foreign.items())]})
    return result


def compare(left, right):
    assert left["rules_sha"] == right["rules_sha"] and len(left["periods"]) == len(right["periods"])
    first = {}
    by_region = {}
    for a,b in zip(left["periods"],right["periods"]):
        month = a["period"]
        assert month == b["period"] and a["regions"].keys() == b["regions"].keys()
        for kind, field, keys, measure in [
            ("authorization","policies",("Kind","Polity","Region","Purpose"),"Limit"),
            ("settlement","actual_settlements",("Kind","Origin","Destination","Purpose"),"Silver"),
        ]:
            if kind in first:
                continue
            def posting(batch):
                rows = batch[field]
                return amounts(rows if kind == "authorization" else filter(actual_settlement,rows),keys,measure)
            full,cut = posting(a),posting(b)
            delta = [{"account":key,"full":full[key],"cut":cut[key]} for key in sorted(full.keys() | cut.keys()) if full[key] != cut[key]]
            if delta:
                first[kind] = {"month":month,"delta":delta}
        for region,area in a["regions"].items():
            for field in ("produced","TaxRemitted","workers","grain","people","control","collector"):
                y = b["regions"][region]
                if area[field] != y[field]:
                    by_region.setdefault(region,{}).setdefault(field,{"first_month":month,"full":area[field],"cut":y[field]})
        if "public_balance" not in first and a["treasury"] != b["treasury"]:
            first["public_balance"] = {"month":month,"delta":{p:[a["treasury"][p],v] for p,v in b["treasury"].items() if a["treasury"][p] != v}}
    return {"months":len(left["periods"]),"rules_sha":left["rules_sha"],"first_difference":first,
            "first_regional_changes":by_region,"full":audit_history(left["periods"]),
            "full_external":political_windows(left["periods"]),"cut_external":political_windows(right["periods"])}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("full",type=Path)
    parser.add_argument("cut",type=Path)
    options = parser.parse_args()
    print(json.dumps(compare(read_trajectory(options.full),read_trajectory(options.cut)),indent=2,sort_keys=True))

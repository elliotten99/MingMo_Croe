"""Compare a mature world against the same save with one pending cabinet report withheld."""
import argparse
from collections import Counter
import gzip
import hashlib
import json
from pathlib import Path

from screen import owner

RESOURCES = ("Grain", "Silver", "Fiber", "People")
PUBLIC = {"tax", "relief", "investment"}


def load_trajectory(path):
    with gzip.open(path, "rt", encoding="utf-8") as stream:
        return json.load(stream)


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def economic_flows(batch):
    return Counter((row["Kind"], row["Origin"], row["Destination"], row["Purpose"],
                    row["StartMonth"], row["SettledMonth"], tuple(row["Route"]),
                    *(row[key] for key in RESOURCES)) for row in batch["actual_settlements"])


def public_account(periods, cut, opening, notice, target):
    ranks = Counter()
    receipts = Counter()
    decision = []
    same_target = []
    for month in periods[cut:]:
        for rank in month["facts"]["polities"]:
            values = rank["Numbers"]
            if rank["Topic"] != "cabinet_opportunity_rank" or not values["external"]:
                continue
            ranks[(rank["Text"]["reason"], values["budget_before"] > 0)] += 1
            if (month["period"], rank["Subject"], rank["Text"]["region"]) == target or notice in rank["Refs"]:
                detail = {"month":month["period"], "polity":rank["Subject"], "basis":rank["Basis"],
                          "refs":rank["Refs"], "region":rank["Text"]["region"], "inputs":values, "result":rank["Text"]}
                if (month["period"],rank["Subject"],rank["Text"]["region"]) == target:
                    same_target.append(detail)
                if notice in rank["Refs"]:
                    decision.append(detail)
        for row in month["actual_settlements"]:
            if row["Kind"] not in PUBLIC:
                continue
            start = row["StartMonth"]
            at_dispatch = periods[start-2]["regions"] if start > 1 else opening
            sender, recipient = (owner(row[key], at_dispatch) for key in ("Origin", "Destination"))
            if sender == recipient:
                continue
            for key in RESOURCES:
                if row[key]:
                    receipts[(sender, recipient, row["Kind"], key)] += row[key]
    return {"external_rank_counts":[[reason, budget, n] for (reason,budget),n in sorted(ranks.items())],
            "rank_using_held_report":decision, "same_decision_window":same_target,
            "cross_control_public_receipts":[[*key,n] for key,n in sorted(receipts.items())]}


def audit(directory, alternative, witness, output):
    original = directory / "world.json.gz"
    meta = json.loads((directory / "world.json.metadata.json").read_text())
    report = json.loads(witness.read_text())
    note = json.loads(report["notice"])
    normal = load_trajectory(original)
    held = load_trajectory(alternative)
    cut = note["Month"]
    if (digest(original) != meta["sha256"] or report["exit"] != 0 or
        not meta["rules"] == note["source"] == normal["rules_sha"] == held["rules_sha"] or
        note["Topic"] not in {"regional_return","tax_arrived"} or note["Id"] not in report["candidate"]["Refs"]):
        raise ValueError("Invalid native witness or mismatched kernel")
    for field in ("day","start_year","seed"):
        if normal[field] != held[field]:
            raise ValueError("Branches differ in " + field)
    a, b = normal["periods"], held["periods"]
    if not 0 < cut < len(a) or a[:cut] != b[:cut]:
        raise ValueError("World history differs before the report was held")
    changed = {key:[] for key in ("economic_deliveries","regional_state","treasuries","private_holders")}
    for x,y in zip(a[cut:],b[cut:],strict=True):
        if economic_flows(x) != economic_flows(y):
            changed["economic_deliveries"].append(x["period"])
        for name,field in (("regional_state","regions"),("treasuries","treasury"),("private_holders","private_holders")):
            if x[field] != y[field]:
                changed[name].append(x["period"])
    content = json.loads((directory / "opening.json").read_text())["opening"]
    opening = {rid:{"control":v["Controller"]} for rid,v in content["Regions"].items()}
    target = (cut+2,report["candidate"]["Subject"],report["candidate"]["Text"]["region"])
    summary = {"rules":meta["rules"],"seed":normal["seed"],"year":normal["start_year"],
               "frozen_through":cut,"end_month":len(a),"held_notice":note["Id"],
               "normal_sha256":meta["sha256"],"alternative_sha256":digest(alternative),
               "normal":public_account(a,cut,opening,note["Id"],target),
               "held":public_account(b,cut,opening,note["Id"],target),"changed_months":changed}
    if not summary["normal"]["rank_using_held_report"] or summary["held"]["rank_using_held_report"]:
        raise ValueError("The single withheld report did not remove its referenced ranking")
    with output.open("x", encoding="utf-8") as stream:
        json.dump(summary,stream,indent=2)
        stream.write("\n")
    print(json.dumps(summary["changed_months"]))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for field in ("original_dir", "alternative", "witness", "output"):
        parser.add_argument(field,type=Path)
    args = parser.parse_args()
    audit(args.original_dir,args.alternative,args.witness,args.output)

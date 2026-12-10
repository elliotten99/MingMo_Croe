"""Read mature regional and treasury receipts on any one pinned C# candidate."""
import argparse
from collections import Counter
import gzip
import json
from pathlib import Path

from screen import owner


def screen_candidate(directory, earliest, expected):
    with gzip.open(directory / "world.json.gz", "rt") as source:
        world = json.load(source)
    content = json.loads((directory / "opening.json").read_bytes())
    if content["rules_source"] != expected or world["rules_sha"] != expected:
        raise ValueError("The opening and the trajectory must belong to the requested rules")
    opening = content["opening"]
    periods = world["periods"]
    if not 1 < earliest <= len(periods):
        raise ValueError("Mature cutoff falls outside this trajectory")
    if [b["period"] for b in periods] != list(range(1, len(periods) + 1)):
        raise ValueError("Month sequence is incomplete")
    opening_control = {region: {"control": value["Controller"]} for region, value in opening["Regions"].items()}
    polities = set(opening["Polities"])
    fiscal, commercial, diplomatic = Counter(), Counter(), Counter()
    rows = []
    seen = set()
    for period in periods[earliest - 1:]:
        for receipt in period["received"]:
            if receipt["Topic"] == "diplomatic_reply":
                diplomatic[(receipt["Source"], receipt["Recipient"])] += 1
        for flow in period["actual_settlements"]:
            month = period["period"]
            start = flow["StartMonth"]
            if flow["Id"] in seen or flow["SettledMonth"] != month or not 1 <= start <= month:
                raise ValueError("Duplicate or mistimed physical settlement")
            seen.add(flow["Id"])
            dispatch = opening_control if start == 1 else periods[start - 2]["regions"]
            a, b = (owner(flow[key], dispatch) for key in ("Origin", "Destination"))
            if a not in polities or b not in polities:
                raise ValueError("Missing actual control at dispatch")
            if flow["Kind"] in {"tax", "relief", "investment"}:
                cross = a != b
                fiscal[(flow["Kind"], cross, "silver")] += flow["Silver"]
                fiscal[(flow["Kind"], cross, "grain")] += flow["Grain"]
                if cross:
                    rows.append({"flow": flow, "dispatch_control": [a, b],
                                 "receipt_control": [owner(flow[key], period["regions"])
                                                     for key in ("Origin", "Destination")]})
            elif a != b:
                for asset in ("Silver", "Grain", "People", "Fiber"):
                    if flow[asset]:
                        commercial[(flow["Kind"], a, b, asset)] += flow[asset]
    amounts = lambda c: [{ "key": list(k), "amount": n} for k, n in sorted(c.items())]
    return {"rules": expected, "first_month": earliest, "last_month": len(periods),
            "seed": world["seed"], "opening_year": world["start_year"],
            "state": world["state_sha256"], "regions": len(opening_control),
            "settled_count": len(seen), "fiscal_by_kind_crossing_and_asset": amounts(fiscal),
            "cross_control_fiscal_receipts": rows, "other_cross_control_settlements": amounts(commercial),
            "delivered_cabinet_replies": amounts(diplomatic)}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--rules", required=True)
    parser.add_argument("--since", type=int, default=49)
    args = parser.parse_args()
    print(json.dumps(screen_candidate(args.directory, args.since, args.rules), indent=2))

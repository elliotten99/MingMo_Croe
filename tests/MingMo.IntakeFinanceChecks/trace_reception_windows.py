"""Read whole-world outputs, reconcile completed flows and test the regional housing/food upper bound."""
import argparse
from collections import Counter
import gzip
import hashlib
import json
from pathlib import Path


def inspect(file, opening):
    meta = json.loads(file.with_suffix(".metadata.json").read_text())
    if hashlib.sha256(file.read_bytes()).hexdigest() != meta["sha256"]:
        raise ValueError("trajectory checksum mismatch")
    with gzip.open(file, "rt") as stream:
        run = json.load(stream)
    regions = opening["opening"]["Regions"]
    reserves = {code: region["SaleReserveMonths"] for code, region in regions.items()}
    options = meta["args"]
    profile = options[options.index("--opening-profile") + 1] if "--opening-profile" in options else "standard"
    if opening["opening"]["Profile"] != profile:
        raise ValueError("opening profile differs from recorded command")
    if (run["rules_sha"] != meta["rules"] or run["rules_sha"] != opening["rules_source"]
            or run["seed"] != opening["opening"]["Seed"] or run["start_year"] != opening["opening"]["StartYear"]):
        raise ValueError("opening does not match trajectory")
    windows, completions, defer = {}, [], []
    opportunities, attempts = [], []
    previous = Counter()
    admitted = set()
    for month, batch in enumerate(run["periods"], 1):
        if month != batch["period"] or set(batch["regions"]) != set(regions):
            raise ValueError("missing month or region")
        interval = 1 + (month - 1) // 48 * 48
        window = windows.setdefault(interval, Counter())
        window["months"] += 1
        shelter = {f["Subject"]: f["Numbers"] for f in batch["facts"]["economy"] if f["Topic"] == "regional_shelter_balance"}
        if set(shelter) != set(regions):
            raise ValueError("missing housing balance")
        arrived = Counter()
        for receipt in batch["actual_settlements"]:
            if receipt["Kind"] == "migration":
                if receipt["Id"] in admitted or receipt["SettledMonth"] != month or receipt["StartMonth"] >= month:
                    raise ValueError("duplicated or mistimed physical arrival")
                arrived[receipt["Destination"]] += receipt["People"]
                admitted.add(receipt["Id"])
        for place, local in batch["regions"].items():
            if local["migration_in"] - previous[place] != arrived[place]:
                raise ValueError((month, place, "population account differs from actual arrivals"))
            previous[place] = local["migration_in"]
            food = shelter[place]["grain_accessible"] > reserves[place] * local["household_need"]
            room = shelter[place]["housing_room"] > 0
            window[("room" if room else "no_room") + ("_surplus" if food else "_no_surplus")] += 1
            if month >= 49 and room and food:
                opportunities.append(dict(month=month, place=place, residents=local["people"],
                    beds=shelter[place]["housing_capacity"], vacant=shelter[place]["housing_room"],
                    usable_grain=shelter[place]["grain_accessible"], household_need=local["household_need"],
                    protected_months=reserves[place], cumulative_births=local["Births"], cumulative_deaths=local["Deaths"]))
            window["arrivals"] += arrived[place]
            window["region_months"] += 1
        for records in batch["facts"].values():
            for fact in records:
                if month >= 49 and fact["Topic"] == "regional_migration_admission":
                    attempts.append(dict(month=month, host=fact["Subject"], origin=fact["Text"]["origin"],
                                         basis=fact["Basis"], quantities=fact["Numbers"]))
                if fact["Topic"] == "local_project_deferred":
                    defer.append(dict(month=month, place=fact["Subject"], reason=fact["Text"], evidence=fact["Refs"]))
                if fact["Topic"] == "asset_project_completed" and fact["Text"]["operation"] == "new_build":
                    n = fact["Numbers"]
                    if min(n[k] for k in ("units", "workers_used", "tools_used", "building_material_used", "silver_used")) < 1:
                        raise ValueError((month, fact["Basis"], "completion missing inputs"))
                    completions.append(dict(month=month, place=fact["Subject"], family=fact["Text"]["family"],
                                            units=n["units"], project=fact["Basis"]))
    last = run["periods"][-1]
    jh = next(f["Numbers"] for f in last["facts"]["economy"]
              if f["Subject"] == "jianghuai" and f["Topic"] == "regional_shelter_balance")
    return dict(state=run["state_sha256"], rules=run["rules_sha"], sha256=meta["sha256"],
                intervals=windows, actual_new_assets=completions, deferred=defer,
                mature_physical_opportunities=opportunities, mature_host_decisions=attempts,
                jianghuai_end={k: jh[k] for k in ("people", "housing_capacity", "housing_room", "grain_accessible")})


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("world", type=Path)
    parser.add_argument("opening", type=Path)
    args = parser.parse_args()
    result = inspect(args.world, json.loads(args.opening.read_text()))
    print(json.dumps(result, ensure_ascii=False, sort_keys=True))

"""Reconcile regional stock changes against the public CLI trajectory and opening index."""
import argparse
import gzip
import hashlib
import json
from collections import Counter
from contextlib import closing
from pathlib import Path
import sqlite3


def require(condition, message):
    if not condition:
        raise ValueError(message)


def opening_assets(database, year, fingerprint):
    with closing(sqlite3.connect(database.resolve().as_uri() + "?mode=ro", uri=True)) as db:
        release = db.execute("SELECT rules_sha FROM release WHERE year=?", (year,)).fetchone()
        require(release == (fingerprint,), "Opening index belongs to a different core or year")
        rows = db.execute(
            "SELECT e.region,e.payload,r.target FROM entry e JOIN reference r "
            "ON r.year=e.year AND r.entry_id=e.id WHERE e.year=? AND e.id LIKE 'binding/%/asset/%'",
            (year,),
        )
        result = {}
        for region, payload, source in rows:
            spec = json.loads(payload)
            text = spec["Text"]
            family = text["domain"].split("/")[1]
            require((region, family) not in result, "Ambiguous asset opening")
            require(source == "source/synthetic_regional_buildings_v1" and
                    text["numeric_historical_status"] == "unknown", "Unsupported building census")
            result[region, family] = (spec["Numbers"], text)
    require(result, "No declared building opening")
    return result


def reconcile(path, receipt, database):
    require(hashlib.sha256(path.read_bytes()).hexdigest() == receipt["sha256"], str(path))
    with gzip.open(path) as raw:
        world = json.load(raw)
    require(world["rules_sha"] == receipt["rules_sha"], "Trajectory and index disagree")
    opening = opening_assets(database, world["start_year"], world["rules_sha"])
    previous = {}
    settlements = {}
    used_funding = Counter()
    projects = []
    stock_changes = []
    labor = Counter()
    shelter = []
    for period in world["periods"]:
        month = period["period"]
        facts = [f for group in period["facts"].values() for f in group]
        for flow in period["actual_settlements"]:
            require(flow["Id"] not in settlements and flow["SettledMonth"] == month, "Duplicate or mistimed settlement")
            settlements[flow["Id"]] = flow
        for fact in facts:
            region, topic, numbers, text = fact["Subject"], fact["Topic"], fact["Numbers"], fact["Text"]
            if topic == "asset_stock_closed":
                key = region, text["family"]
                spec, binding = opening[key]
                before = {k[8:]: v for k, v in numbers.items() if k.startswith("opening/")}
                after = {k[8:]: v for k, v in numbers.items() if k.startswith("closing/")}
                require(text["unit"] == binding["unit"] and text["capacity_unit"] == binding["capacity_unit"], "Unit mismatch")
                if key in previous:
                    require(before == previous[key], f"Unexplained stock movement {key} at {month}")
                else:
                    require(before["sound"] == before["recorded_sites"] == spec["opening"], f"Unmatched opening {key}")
                for state in (before, after):
                    standing = state["sound"] + state["damaged"] + state["repairing"]
                    sites = standing + state["destroyed_sites"] + state["rebuilding"]
                    require(standing == state["existing_structures"] and sites == state["recorded_sites"], "Site count mismatch")
                    require(sites == spec["opening"] + state["net_new_completed"], "Repair or replacement duplicated a site")
                    require(state["gross_new_completed"] == state["net_new_completed"] + state["rebuilds_completed"], "Gross/net completions disagree")
                    capacity = spec["capacity_per_unit"] * state["sound"] + spec["capacity_per_unit"] * state["damaged"] * spec["damaged_capacity_bp"] // 10000
                    require(state["usable_capacity"] == capacity, "Unfinished or destroyed stock supplied capacity")
                previous[key] = after
                stock_changes.append(dict(month=month, region=region, family=key[1], before=before, after=after, basis=fact["Basis"]))
            elif topic == "asset_project_commissioned":
                funding = settlements.get(text["funding_pool"])
                require(funding is not None and funding["SettledMonth"] < month and numbers["silver_used"] > 0, "Unpaid construction funding")
                used_funding[funding["Id"]] += numbers["silver_used"]
                require(used_funding[funding["Id"]] <= funding["Silver"], "Construction reused the same settled silver")
                require(numbers["workers_used"] > 0 and numbers["labor_month"] < numbers["as_of"] < month, "Unperformed construction work")
                projects.append(dict(month=month, region=region, family=text["family"], operation=text["operation"],
                                     units=numbers["units"], workers=numbers["workers_used"], labor_month=numbers["labor_month"],
                                     material=numbers["building_material_used"], tools=numbers["tools_used"], silver=numbers["silver_used"],
                                     funding=funding["Id"], received=funding["SettledMonth"], basis=fact["Basis"]))
            elif topic == "housing_labor_settled":
                labor[region] += numbers["workers_lost"]
            elif topic == "regional_shelter_balance":
                require(numbers["grain_accessible"] <= numbers["grain_held"], "Accessible grain exceeds holdings")
                require(numbers["displaced"] == numbers["kin_hosted"] + numbers["service_hosted"] + numbers["unsheltered"], "Shelter groups overlap")
                if numbers["displaced"]:
                    shelter.append(dict(month=month, region=region, displaced=numbers["displaced"], kin=numbers["kin_hosted"],
                                        service=numbers["service_hosted"], unsheltered=numbers["unsheltered"], basis=fact["Basis"]))
    return dict(sha256=receipt["sha256"], rules=world["rules_sha"], months=len(world["periods"]),
                asset_rows=len(opening), projects=projects, changes=stock_changes, housing_work_loss=dict(labor), shelter=shelter)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--trajectories", type=Path, required=True)
    parser.add_argument("--database", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    index = json.loads((args.trajectories / "index.json").read_bytes())
    results = {name: reconcile(args.trajectories / (name + ".json.gz"), row, args.database)
               for name, row in index["cases"].items()}
    args.output.write_text(json.dumps(results, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({name: {"months": case["months"], "projects": len(case["projects"]), "stock_changes": len(case["changes"])}
                      for name, case in results.items()}))


if __name__ == "__main__":
    main()

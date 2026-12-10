"""Read the five frozen 240d archives; print one local non-cotton sale and its contrast."""
import gzip
import hashlib
import json
import sys
from pathlib import Path

RULES = "240d40e8b8009c27f72ebf8ce25a16cf62926f8f352646f7f5604dd4bda8a75a"
TRACKS = ("1640-0-ordinary", "1640-0-pressure", "1640-0-buffer", "1644-0-ordinary", "1644-29-ordinary")
ITEMS = ("timber", "ore", "iron_tools")
MERCHANT = "private:southeast:port_merchants"


def check(condition, message):
    if not condition:
        raise ValueError(message)


def one(rows):
    value, = list(rows)
    return value


def describe_case(world):
    periods = {p["period"]: p for p in world["periods"]}

    def region(month):
        return periods[month]["regions"]["nanjing"]

    def stock(month):
        return {item: region(month)["SectorStock"].get(item, 0) for item in ITEMS}

    def industry(field):
        return {item: sum(region(m)[field].get(item, 0) for m in range(5, 13)) for item in ITEMS}

    output, use = industry("sector_output"), industry("sector_used")
    check(all(n == 0 for n in stock(4).values()), "M4 inventory")
    for m in range(5, 138):
        current = region(m)
        for item in ITEMS:
            expected = stock(m - 1)[item] + current["sector_output"].get(item, 0) - current["sector_used"].get(item, 0)
            check(expected == stock(m)[item], f"unexplained pre-sale movement {m}/{item}")
    check(all(stock(m) == stock(12) for m in range(12, 138)), "long-held regional stock")
    flows = [t for p in periods.values() for t in p["actual_settlements"]]
    purchase = one(t for t in flows if t["Kind"] == "repair_purchase" and t["Origin"] == "nanjing" and t["StartMonth"] == 138)
    payment = one(t for t in flows if t["Kind"] == "repair_payment" and t["Basis"] == purchase["Id"])
    funding = one(t for t in flows if t["Kind"] == "repair_funding" and t["Purpose"] == purchase["Purpose"]
                  and t["SettledMonth"] <= purchase["StartMonth"])
    check((funding["Origin"], funding["Destination"], funding["Silver"], funding["SettledMonth"]) ==
          ("treasury:southern_court", purchase["Destination"], 3, 136), "funding")
    check((purchase["Destination"], purchase["SettledMonth"], purchase["Silver"]) ==
          ("repair_escrow:jianghuai", 139, 3), "delivery")
    check((payment["Origin"], payment["Destination"], payment["SettledMonth"], payment["Silver"]) ==
          (purchase["Destination"], purchase["Origin"], 140, 3), "seller actually paid")
    for item in ("timber", "iron_tools"):
        check(stock(137)[item] - stock(138)[item] == 1 and
              region(138)["sector_output"].get(item, 0) == region(138)["sector_used"].get(item, 0) == 0,
              f"dispatched kit {item}")
    parcel = one(t for t in periods[138]["facts"]["land"] if t["Topic"] == "land_planned" and t["Subject"] == "nanjing")
    check(all(owner != payment["Destination"] for owner in (parcel["Text"]["title_owner"], parcel["Text"]["operating_holder"])),
          "parcel holder versus regional receipt")
    margin = one(t for t in periods[17]["facts"]["settlement"] if t["Topic"] == "commodity_margin_settled" and t["Subject"] == MERCHANT)
    reinvest = one(t for t in periods[20]["facts"]["settlement"] if t["Topic"] == "merchant_reinvestment_settled" and t["Subject"] == MERCHANT)
    check(margin["Text"]["commodity"] == "grain" and margin["Numbers"]["actual_silver"] == 3 and
          margin["Numbers"]["cost_basis"] == 2 and margin["Numbers"]["net_earnings"] == 1, "reseller margin")
    check(any(reinvest["Numbers"].get("funding/" + ref) == 1 for ref in margin["Refs"]) and
          reinvest["Numbers"]["other_capital"] == 2, "same-holder investment")
    columns = ("Id", "Kind", "Origin", "Destination", "Purpose", "Basis", "StartMonth", "SettledMonth", "Silver")
    return {
        "case": purchase["Purpose"], "opening_check_M4": stock(4), "local_output_M5_M12": output,
        "local_inputs_M5_M12": use, "stock_unchanged_M12_M137": stock(137), "stock_after_dispatch_M138": stock(138),
        "settled_flows": [{k: t[k] for k in columns} for t in (funding, purchase, payment)],
        "distinct_parcel_at_M138": {"holding_units": parcel["Numbers"]["case_operating_units"], **parcel["Text"]},
        "regional_kit_component_cash_cost": None, "private_producer_id": None, "private_producer_net_income": None,
        "port_resale_comparison": {"M17": margin, "M20": reinvest},
    }


def main(archive):
    result = {"git_core": "e98bcf49cf705ac2b667e4f492d01ef8fa9912d1", "rules": RULES, "tracks": {}}
    for case in TRACKS:
        source = archive / case / "world.json.gz"
        with gzip.open(source, "rt", encoding="utf-8") as handle:
            world = json.load(handle)
        check(world["rules_sha"] == RULES, case + " rules")
        credited = set()
        attributed = set()
        private_kit_sellers = set()
        for period in world["periods"]:
            for fact in period["facts"].get("settlement", []):
                if fact["Topic"] == "production_attributed":
                    attributed.add((fact["Text"]["input"], fact["Text"]["output"], fact["Text"]["output_holder"]))
                if fact["Topic"] == "commodity_margin_settled" and fact["Numbers"]["net_earnings"] > 0:
                    credited.add((fact["Subject"], fact["Text"]["commodity"]))
            private_kit_sellers.update(t["Origin"] for t in period["actual_settlements"]
                                       if t["Kind"] == "repair_purchase" and t["Origin"].startswith("private:"))
        result["tracks"][case] = {"months": len(world["periods"]), "archive_sha256": hashlib.sha256(source.read_bytes()).hexdigest(),
                                  "positive_margin_holder_commodity": sorted(credited), "production_attributions": sorted(attributed),
                                  "private_kit_sellers": sorted(private_kit_sellers)}
        if case == "1644-0-ordinary":
            result["nanjing_and_port"] = describe_case(world)
    return result


if __name__ == "__main__":
    print(json.dumps(main(Path(sys.argv[1])), ensure_ascii=False, indent=2, sort_keys=True))

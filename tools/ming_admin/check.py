"""Offline validation for the two fixed, public MingAdmin inputs. No renumbering."""
from collections import Counter
from csv import DictReader
from decimal import Decimal
from hashlib import sha256
from io import StringIO
from pathlib import Path
import re

HERE = Path(__file__).resolve().parent
INPUT = HERE / "20261230"
UNITS = "4ce4ace3d46477a21a0096b3ec93aa5f4562f22598a7f9f50af40006e920ef6b"
POINTS = "c4605c971a56806a834bae7f1197ab601c78a6af00883152309b16cc1847cfe5"


def require(test, message):
    if not test:
        raise ValueError(message)


def read(path, digest=None):
    # The C# resource reader accepts these flat, unquoted UTF-8 tables only.
    data = path.read_bytes().replace(b"\r\n", b"\n")
    require(not any(c in data for c in (b'"', b'\r', b'\x00')), f"unsupported CSV dialect: {path}")
    if digest:
        require(sha256(data).hexdigest() == digest, f"source digest: {path}")
    rows = list(DictReader(StringIO(data.decode("utf-8"))))
    require(all(None not in r and None not in r.values() for r in rows), f"column count: {path}")
    return rows


def validate(rows, points):
    by_id = {r["unit_id"]: r for r in rows}
    require(len(by_id) == len(rows) == len({r["path"] for r in rows}), "duplicate unit or path")
    for r in rows:
        key, parent = r["unit_id"], r["parent_unit_id"]
        level, volume = int(r["level"]), r["source_volume"]
        require(r["source_url"] == "https://zh.wikisource.org/wiki/明史/卷" + volume and
                40 <= int(volume) <= 46, f"source: {key}")
        if not parent:
            require(key == "mingshi.dili.province." + r["name"] and r["path"] == r["name"] and
                    level == 1 and r["record_type"] == "derived_province_root" and
                    r["coordinate_status"] == "not_applicable" and r["admin_level"] == "省级", key)
            continue
        require(parent in by_id, f"missing parent: {key}")
        p = by_id[parent]
        # Strictly decreasing depth to a root also excludes cycles.
        require(level == int(p["level"]) + 1 and r["path"] == p["path"] + "/" + r["name"]
                and volume == p["source_volume"], f"ancestry: {key}")
        require(r["record_type"] == "mingshi_unit" and
                re.fullmatch(r"mingshi\.dili\." + volume + r"\.[0-9]{4}", key), key)
        if r["admin_level"] in ("府", "直隶州", "属州"):
            require((level, r["kind"]) == {"府": (2, "府"), "直隶州": (2, "州"),
                                            "属州": (3, "州")}[r["admin_level"]], key)
    require(Counter(r["admin_level"] for r in rows) ==
            {"省级": 15, "府": 162, "直隶州": 28, "属州": 232, "县": 1173, "特殊建制": 398}, "levels")
    require(Counter(r["coordinate_status"] for r in rows) ==
            dict(retained=805, unmatched=899, ambiguous=262, osm_withheld=27, not_applicable=15), "status")
    require(Counter(p["unit_id"] for p in points) ==
            Counter(r["unit_id"] for r in rows if r["coordinate_status"] == "retained"), "point membership")
    require(len({(p["coordinate_source"], p["source_record_id"]) for p in points}) == 745,
            "shared references")
    for p in points:
        key = p["unit_id"]
        require(-90 <= Decimal(p["latitude"]) <= 90 and -180 <= Decimal(p["longitude"]) <= 180, key)
        ref = p["source_record_id"]
        source = p["coordinate_source"]
        require((source == "GeoNames" and ref.isdigit() and p["license"] == "CC BY 4.0"
                 and p["source_url"].startswith(f"https://www.geonames.org/{ref}/")) or
                (source == "Wikidata" and re.fullmatch(r"Q[0-9]+", ref) and p["license"] == "CC0-1.0"
                 and p["source_url"] == f"https://www.wikidata.org/wiki/{ref}#P625"), key)
        require(p["priority_review"] == by_id[key]["priority_review"] and
                p["historical_seat_review"] in ("0", "1") and p["match_confidence"] in ("medium", "high"), key)
    require(sum(p["priority_review"] == "1" for p in points) == 24 and
            sum(p["historical_seat_review"] == "1" for p in points) == 176, "review flags")
    return by_id


def inputs():
    return read(INPUT / "ming_admin_units.csv", UNITS), read(INPUT / "ming_admin_reference_points.csv", POINTS)


def validate_periods(units, periods):
    editions = {v["chapter"]: v["url"] for v in read(HERE.parent / "atlas" / "volumes.csv")}
    dated, reviews = {}, set()
    for p in periods:
        key = p["unit_id"]
        require(key in units and units[key]["parent_unit_id"], f"unknown unit or derived root: {key}")
        u = units[key]
        require(p["source_url"] == editions[u["source_volume"]] and p["basis"].strip() and
                p["locator"] == f"卷{u['source_volume']}·{u['path']}", f"evidence: {key}")
        parent = p["parent_unit_id"]
        if p["status"] in ("historical_only", "pending"):
            require(not (parent or p["first_year"] or p["last_year"]) and key not in reviews, key)
            reviews.add(key)
            continue
        first, last = int(p["first_year"]), int(p["last_year"])
        require(p["status"] == "inferred" and parent in units and 1627 <= first <= last <= 1644,
                f"invalid window: {key}")
        for year in range(first, last + 1):
            require((key, year) not in dated, f"overlap: {key}/{year}")
            dated[key, year] = parent
    for key, year in dated:
        seen = set()
        node = key
        while units[node]["parent_unit_id"]:
            require(node not in seen and node not in reviews and (node, year) in dated,
                    f"incomplete or cyclic dated path: {key}/{year}")
            seen.add(node)
            node = dated[node, year]
    return dated


if __name__ == "__main__":
    units = validate(*inputs())
    print("15 roots + 1993 units (162/28/232), 805 modern references to 745 source records")
    dates = validate_periods(units, read(HERE / "periods.csv"))
    print(f"{len(dates)} inferred unit-years across {len({key for key, year in dates})} units")

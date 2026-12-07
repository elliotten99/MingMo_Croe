"""Versioned synthetic inputs and addressed variation for the formal world.

Canonical hashes use UTF-8 JSON, sorted object keys, compact separators and
integer-only numbers. List order is retained: route priority is world content.
The checksum detects content changes; it is not a signature or proof of history.
Required simulation quantities are known synthetic values. Historical unknowns
are separate typed records with a null value, never substituted with zero.
"""
from copy import deepcopy
import hashlib
import json

from .regional_data import MING_TREASURY_SILVER, REGIONS, ROUTES, SEASON_PERCENT
from .native_parameters import DEFAULT_SALE_RESERVE_PERIODS


SCHEMA = "mingmo.content-pack/1"
PACKAGE_VERSION = "synthetic-seven-regions/1"
MAX_SEED = 2**63 - 1
RULES_VERSIONS = {
    "regional": "regional-autonomy/2",
    "livelihood": "livelihood/1",
    "variation": "sha256-addressed-integer/1",
}
REGION_IDS = frozenset(("suzhou", "songjiang", "xian", "central_plains", "shuntian", "liaodong", "later_jin"))
REQUIRED_FIELDS = frozenset(("schema", "package_version", "seed", "regions", "routes", "season_percent",
                             "treasury_silver", "rules_versions", "scope", "sources", "historical_attributes", "sha256"))
REGION_FIELDS = frozenset(("label", "polity", "people", "grain", "silver", "yield_per_ten_days",
                           "need_per_ten_days", "sale_reserve_periods"))
SOURCE_FIELDS = frozenset(("people", "grain", "fiscal", "routes", "seasons", "livelihood"))


def _integer(value, minimum=0, maximum=MAX_SEED):
    if type(value) is not int or not minimum <= value <= maximum:
        raise ValueError("expected a bounded integer")


def _text(value):
    if type(value) is not str or not value.strip():
        raise ValueError("expected nonempty text")


def _canonical_bytes(value):
    def check(item):
        if type(item) is dict:
            for key, child in item.items():
                if type(key) is not str:
                    raise ValueError("canonical object keys must be strings")
                check(child)
        elif type(item) is list:
            for child in item:
                check(child)
        elif item is not None and type(item) not in (str, int, bool):
            raise ValueError("content must use JSON objects, lists, strings, integers, booleans or null")
    try:
        check(value)
        return json.dumps(value, sort_keys=True, ensure_ascii=False, separators=(",", ":"), allow_nan=False).encode("utf-8")
    except (RecursionError, UnicodeError) as exc:
        raise ValueError("content is not canonical UTF-8 JSON") from exc


def content_pack_hash(pack):
    """Recompute SHA-256 over every field except the checksum itself."""
    if type(pack) is not dict:
        raise ValueError("content pack must be an object")
    return hashlib.sha256(_canonical_bytes({k: v for k, v in pack.items() if k != "sha256"})).hexdigest()


def stable_variation(seed, region, period, purpose, minimum, maximum):
    """A closed-interval integer addressed by seed/region/period/purpose.

    Calls have no shared cursor or RNG state. Adding a different purpose or
    evaluating another region first cannot alter an existing address.
    """
    _integer(seed)
    _integer(period)
    _text(region)
    _text(purpose)
    _integer(minimum, -MAX_SEED - 1)
    _integer(maximum, -MAX_SEED - 1)
    if minimum > maximum:
        raise ValueError("variation interval is reversed")
    address = [RULES_VERSIONS["variation"], seed, region, period, purpose]
    value = int.from_bytes(hashlib.sha256(_canonical_bytes(address)).digest(), "big")
    return minimum + value % (maximum - minimum + 1)


def _scope():
    from .historical_basis import basis_digest
    return {
        "kind": "seven-region-aggregate",
        "regions": sorted(REGION_IDS),
        "geography": "mutually-exclusive-sample-accounts",
        "complete_national_coverage": False,
        "historical_calibration": "unverified",
        "historical_basis_sha256": basis_digest(),
        "route_order": "within-period-contract-priority",
        "season_index": "month-minus-one",
    }


def freeze_content_pack(seed):
    """Return an isolated JSON pack used by World.open_world and its saves.

    Defaults implied by the old fixture are made explicit in this pack. That
    freezes their meaning without changing any regional endowment.
    """
    _integer(seed)
    regions = deepcopy(REGIONS)
    for region in regions.values():
        region.setdefault("sale_reserve_periods", DEFAULT_SALE_RESERVE_PERIODS)
    data_revision = "84ff6d0a270bbed9066c2a604d4fe9ec22ede980"
    livelihood_revision = "ae9a5c139120ccd7e248fa683aea03f35f113dd8"
    pack = {
        "schema": SCHEMA, "package_version": PACKAGE_VERSION, "seed": seed,
        "regions": regions, "routes": [list(route) for route in ROUTES],
        "season_percent": list(SEASON_PERCENT), "treasury_silver": MING_TREASURY_SILVER,
        "rules_versions": dict(RULES_VERSIONS), "scope": _scope(),
        "sources": {
            "people": {"status": "synthetic", "reference": data_revision,
                       "note": "互斥居民聚合户与人口单位；不声称是真实人口或历史迁移率。"},
            "grain": {"status": "synthetic", "reference": data_revision,
                      "note": "粮食初储、旬产需和自食保护为合成对照；不是历史产量。"},
            "fiscal": {"status": "synthetic", "reference": data_revision,
                       "note": "居民银与明廷独立财政均为合成库存；不是史实税额或国库收入。"},
            "routes": {"status": "synthetic", "reference": data_revision,
                       "note": "有向运力、旅时与同旬优先序为合成路权；不是已核实交通复原。"},
            "seasons": {"status": "synthetic", "reference": data_revision,
                        "note": "十二月产率百分比为合成季节，不是史实农历收成表。"},
            "livelihood": {"status": "synthetic", "reference": livelihood_revision,
                           "note": "人口缩放、饥饿出工与迁移规则为合成规则；版本必须随语义变更。"},
        },
        "historical_attributes": {
            "xian.historical_tax_rate": {
                "status": "unverified", "data_type": "decimal", "value": None,
                "reason": "未核史实税率；不得用居民银、合成税则或零值冒充。",
            },
            "liaodong.historical_garrison_people": {
                "status": "unverified", "data_type": "integer", "value": None,
                "reason": "未核历史军额；当前区域人口单位不是历史驻军人数。",
            },
        },
    }
    pack["sha256"] = content_pack_hash(pack)
    return validate_content_pack(pack)


def validate_content_pack(pack):
    """Reject missing/invalid inputs and return a detached canonical JSON copy.

    This validates content semantics and its checksum. A saved world's owner
    must additionally compare it with the supported current pack for that seed
    before restoring; a recomputed checksum does not authorize changed content.
    """
    if type(pack) is not dict or set(pack) != REQUIRED_FIELDS:
        raise ValueError("missing or unexpected content-pack fields")
    if pack["schema"] != SCHEMA or pack["package_version"] != PACKAGE_VERSION:
        raise ValueError("unsupported content-pack version")
    _integer(pack["seed"])
    if pack["rules_versions"] != RULES_VERSIONS:
        raise ValueError("unsupported world or livelihood rule version")
    if _canonical_bytes(pack["scope"]) != _canonical_bytes(_scope()):
        raise ValueError("unsupported or ambiguous content scope")
    regions = pack["regions"]
    if type(regions) is not dict or set(regions) != REGION_IDS:
        raise ValueError("required regional coverage is incomplete")
    for key, row in regions.items():
        if type(row) is not dict or set(row) != REGION_FIELDS:
            raise ValueError("missing required regional data")
        _text(row["label"])
        if row["polity"] != ("later_jin" if key == "later_jin" else "ming"):
            raise ValueError("invalid regional polity")
        for name in REGION_FIELDS - {"label", "polity"}:
            _integer(row[name], 1)
    routes = pack["routes"]
    if type(routes) is not list or not routes:
        raise ValueError("routes must be an ordered nonempty list")
    edges = set()
    for route in routes:
        if type(route) is not list or len(route) != 4:
            raise ValueError("invalid route record")
        src, dst, capacity, days = route
        if type(src) is not str or type(dst) is not str or src not in regions or dst not in regions or src == dst:
            raise ValueError("invalid route endpoints")
        if (src, dst) in edges:
            raise ValueError("duplicate directional route")
        edges.add((src, dst))
        _integer(capacity, 1)
        _integer(days, 1)
    if any((dst, src) not in edges for src, dst in edges):
        raise ValueError("a trade route lacks its explicit payment return route")
    required_edges = {("central_plains", "xian"), ("xian", "central_plains"),
                      ("liaodong", "later_jin"), ("later_jin", "liaodong")}
    if not required_edges <= edges:
        raise ValueError("required drought or frontier corridor is missing")
    for origin in regions:
        reached, pending = {origin}, [origin]
        while pending:
            source = pending.pop()
            for src, dst in edges:
                if src == source and dst not in reached:
                    reached.add(dst)
                    pending.append(dst)
        if reached != REGION_IDS:
            raise ValueError("content routes do not connect every region")
    season = pack["season_percent"]
    if type(season) is not list or len(season) != 12:
        raise ValueError("twelve monthly season percentages are required")
    for value in season:
        _integer(value, 1)
    _integer(pack["treasury_silver"])
    sources = pack["sources"]
    if type(sources) is not dict or set(sources) != SOURCE_FIELDS:
        raise ValueError("provenance is required for every runtime input group")
    for record in sources.values():
        if type(record) is not dict or set(record) != {"status", "reference", "note"} or record["status"] != "synthetic":
            raise ValueError("this content version requires explicit synthetic provenance")
        _text(record["reference"])
        _text(record["note"])
    history = pack["historical_attributes"]
    if type(history) is not dict:
        raise ValueError("historical attributes must be typed records")
    for name, record in history.items():
        _text(name)
        if (type(record) is not dict or set(record) != {"status", "data_type", "value", "reason"}
                or record["status"] != "unverified" or record["value"] is not None
                or record["data_type"] not in ("integer", "decimal", "string", "boolean", "date")):
            raise ValueError("unverified history must retain its declared type and null value")
        _text(record["reason"])
    digest = pack["sha256"]
    if (type(digest) is not str or len(digest) != 64
            or any(char not in "0123456789abcdef" for char in digest)
            or content_pack_hash(pack) != digest):
        raise ValueError("content-pack hash does not match its payload")
    return json.loads(_canonical_bytes(pack))

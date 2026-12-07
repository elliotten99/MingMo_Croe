"""Read-only provenance for individual inputs, initial facts and rule identities."""
from .historical_basis import SOURCES
FORMAL_REFERENCES = {
    "nature": "Synthetic Wei basin and irrigation content",
    "household": "Synthetic region-resident households and sample papers",
    "education": "Synthetic local school, places and occupation credential",
    "society": "Synthetic membership, vacancies, local practices and NPC plans",
    "governance": "Synthetic local offices, jurisdiction, service time and civil register",
    "health": "Synthetic care episodes, constraints and recovery",
    "justice": "Synthetic civil register correction procedure",
    "information": "Synthetic notices, bearers and publication",
    "external_policy": "Synthetic Later Jin civil subsistence and export decisions",
    "fiscal_policy": "Synthetic Ming petition, ration and public service allocation",
    "player_gateway": "Synthetic local membership and rules for submitting a petition",
    "regional_economy": "Synthetic accounts, contracts, returns and fiscal authority",
}

LOCAL_SCOPE = {
    "nature": ["xian"], "health": ["xian"], "household": ["xian"],
    "justice": ["xian"], "education": ["xian"],
    "governance": ["xian", "songjiang"], "society": ["xian", "songjiang"],
    "information": ["xian", "songjiang"],
    "external_policy": ["later_jin"], "fiscal_policy": ["shuntian", "xian", "liaodong", "songjiang", "suzhou", "central_plains"],
    "player_gateway": ["xian"],
}


def _leaves(value, path=()):
    if isinstance(value, dict) and value:
        for key, child in sorted(value.items()):
            yield from _leaves(child, path + (str(key),))
    elif isinstance(value, list) and value:
        for index, child in enumerate(value):
            yield from _leaves(child, path + (str(index),))
    else:
        yield path, value


def source_rows(pack, registry, *, initial_states=None, continuation=False):
    sources = SOURCES
    if continuation:
        from .continuation_sources import ADDITIONS
        sources = [*SOURCES, *ADDITIONS]
    rows = []
    default_scope = list(pack["scope"]["regions"])

    def add(path, value, category, place, period, citation, *, status="synthetic", basis=None):
        owner = path.split("/")[1] if path.startswith(("rule/", "initial/")) else category
        related = [entry["id"] for entry in sources if owner in entry["applies_to"]]
        rows.append(dict(path=path, value=value, classification=status,
                         geography=place, model_scope=period, historical_year_range=None,
                         source=citation, basis=basis or category, historical_context=related))

    for region, fields in sorted(pack["regions"].items()):
        for key, value in sorted(fields.items()):
            category = ("people" if key == "people" else "fiscal" if key == "silver" else
                        "grain" if key in ("grain", "sale_reserve_periods") else
                        "livelihood" if key in ("yield_per_ten_days", "need_per_ten_days") else "people")
            source = pack["sources"][category]
            add(f"region/{region}/{key}", value, category, [region],
                "opening" if key in {"grain", "silver", "people"} else "this content version",
                source["reference"])
    for src, dst, capacity, days in pack["routes"]:
        for name, value in (("capacity", capacity), ("travel_days", days)):
            add(f"route/{src}/{dst}/{name}", value, "routes", [src, dst], "this content version",
                pack["sources"]["routes"]["reference"])
    for index, percent in enumerate(pack["season_percent"], start=1):
        add(f"season/{index}", percent, "seasons", default_scope, f"model month {index} of each cycle",
            pack["sources"]["seasons"]["reference"])
    add("treasury/opening_silver", pack["treasury_silver"], "fiscal", ["shuntian"],
        "opening Ming treasury", pack["sources"]["fiscal"]["reference"])
    for key, description in sorted(pack["historical_attributes"].items()):
        area = key.split(".", 1)[0]
        add("historical/" + key, description["value"], "historical data gap", [area],
            "unverified", "content pack historical_attributes", status=description["status"], basis=description["reason"])
    for owner, rule in sorted(registry.items()):
        title = FORMAL_REFERENCES.get(owner, "Extension-declared rule and parameters")
        code = rule["handle"]
        scope = LOCAL_SCOPE.get(owner, default_scope if owner == "regional_economy" else ["unspecified by extension"])
        add(f"rule/{owner}/version", rule["version"], title, scope,
            "this rule version", code, status="simulation_rule")
        for path, value in _leaves(rule["params"]):
            explicit = sorted({region for key in path for region in pack["regions"] if region in key.split(":")})
            flat = "/".join(path)
            regions = explicit or ([value] if isinstance(value, str) and value in pack["regions"] else [])
            add(f"rule/{owner}/params/{flat}", value, title, regions or scope,
                "this rule version", code)
        if initial_states is not None:
            for path, value in _leaves(initial_states[owner]):
                add(f"initial/{owner}/" + "/".join(path), value, title, scope,
                    "opening only", rule["initial"])
        for path, item in sorted(rule.get("native_parameters", {}).items()):
            rows.append({**item, "path": path, "historical_context": [
                s["id"] for s in sources if any(tag in path.split("/") for tag in s["applies_to"])
            ]})
    return {"package_version": pack["package_version"], "seed": pack["seed"],
            "content_sha256": pack["sha256"], "historical_sources": sources, "records": rows}

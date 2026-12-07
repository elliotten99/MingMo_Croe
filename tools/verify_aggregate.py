"""Reproduce the multi-year evidence with the public World API and no player."""
import json
from collections import Counter

from mingmo_core.regional_demo import digest, summarize
from mingmo_core.world import World


HORIZONS = (0, 30, 90, 180, 360, 720, 900)
CHECKPOINTS = (1, 31, 51, 55, 61, 119, 359, 719, 889)


def accounting(world):
    state = world.regional_state
    residents = list(state["accounts"].values())
    travelling = [t for t in state["transfers"].values() if t["arrived"] is None]

    def held(field):
        return sum(a[field] for a in residents) + sum(t[field] for t in travelling)

    return {"population": held("people"), "silver": held("silver") + state["treasury"]["silver"],
            "grain_minus_net_production": held("grain") + sum(a["consumed"] - a["produced"] for a in residents)}


def local_evidence(world):
    state = world.regional_state
    account = state["accounts"]["xian"]
    flows = list(state["transfers"].values())
    imports = [t for t in flows if t["destination"] == "xian"]
    return {
        "xian": {k: account[k] for k in ("grain", "silver", "people", "shortfall")},
        "treasury": state["treasury"]["silver"],
        "grain_dispatched_to_xian": sum(t["grain"] for t in imports),
        "grain_arrived_in_xian": sum(t["grain"] for t in imports if t["arrived"] is not None),
        "total_people_travelling": sum(t["people"] for t in flows if t["arrived"] is None),
    }


def characterize(shock, relief):
    world = World.regional_world(shock=shock, relief=relief)
    initial = accounting(world)
    horizons = {}
    short_trace = {}
    for day in range(HORIZONS[-1] + 1):
        world.advance_to(day)
        if accounting(world) != initial:
            raise AssertionError(f"unbalanced grain, silver or population at day {day}")
        if day in HORIZONS:
            horizons[day] = summarize(world)
        if day in (30, 40, 49, 50, 52, 53, 56, 57, 60, 70, 90, 180):
            short_trace[day] = local_evidence(world)
    final = world.snapshot()
    replay = World.regional_world(shock=shock, relief=relief)
    for day in CHECKPOINTS:
        replay.advance_to(day)
        replay = World.from_snapshot(json.loads(json.dumps(replay.snapshot())))
    replay.advance_to(HORIZONS[-1])
    direct = World.regional_world(shock=shock, relief=relief)
    direct.advance_to(HORIZONS[-1])
    if replay.snapshot() != final or direct.snapshot() != final:
        raise AssertionError("a saved or fragmented run differs from the uninterrupted run")
    state = world.regional_state
    reports = [(key, r) for key, r in sorted(state["reports"].items(), key=lambda item: item[1]["created"])
               if r["origin"] == "xian" and r["received"] is not None]
    sample_reports = dict(reports[:3])
    grants = {key: t for key, t in state["transfers"].items() if t["kind"] == "relief" and t["report"] in sample_reports}
    borders = Counter()
    first_border_trade = None
    for t in state["transfers"].values():
        if "later_jin" in (t["origin"], t["destination"]) and t["kind"] == "trade":
            borders[t["origin"] + "->" + t["destination"]] += t["grain"]
            if first_border_trade is None:
                first_border_trade = t
    flows = {node: {"in": sorted({t["origin"] for t in state["transfers"].values() if t["destination"] == node}),
                    "out": sorted({t["destination"] for t in state["transfers"].values() if t["origin"] == node})}
             for node in state["accounts"]}
    return {"days_checked": HORIZONS[-1] + 1, "invariant_totals": initial,
            "daily_equals_direct_equals_reloaded": True, "round_trip_days": CHECKPOINTS,
            "world_sha256": digest(world), "horizons": horizons, "short_trace": short_trace,
            "first_xian_reports": sample_reports, "linked_relief": grants,
            "regional_links_used": flows, "external_grain_trade": dict(borders),
            "first_external_trade": first_border_trade, "external_reserve_refusals": len(state["refusals"])}


def main():
    cases = {"normal": (False, True), "drought": (True, True), "drought_no_relief": (True, False)}
    result = {name: characterize(*options) for name, options in cases.items()}
    print(json.dumps(result, sort_keys=True, indent=2, ensure_ascii=True))


if __name__ == "__main__":
    main()

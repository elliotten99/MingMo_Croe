"""Re-run the integrated formal World and emit bounded, causal JSON evidence.

This is an observer and counterfactual runner, never a world writer. All state
changes go through World.open_world/advance_to/from_snapshot. The schedule
wrapper counts real pending entries without changing or reordering a call;
unwrapped whole/split/reloaded runs must produce the identical final hash.
No snapshots or unbounded event dumps are written by this command.
"""
import argparse
import hashlib
import json
from time import perf_counter

from .world import World


CORRIDOR = (("central_plains", "xian"), ("xian", "central_plains"))
CHECKPOINTS = (30, 60, 90, 180, 360, 720)
BALANCE_FIELDS = ("people", "grain", "silver", "produced", "consumed")


def _require(condition, message):
    if not condition:
        raise AssertionError(message)


def _json_bytes(value):
    return json.dumps(value, ensure_ascii=False, sort_keys=True, separators=(",", ":"), allow_nan=False).encode("utf-8")


def snapshot_hash(world):
    return hashlib.sha256(_json_bytes(world.snapshot())).hexdigest()


def _held_totals(world):
    """Independent physical custody, excluding all delivered old consignments."""
    state = world.regional_state
    residents = list(state["accounts"].values())
    moving = [row for row in state["transfers"].values() if row["arrived"] is None]
    for row in residents:
        for key in BALANCE_FIELDS:
            _require(type(row[key]) is int and row[key] >= 0, f"invalid resident {key}")
    for row in moving:
        for key in ("people", "grain", "silver"):
            _require(type(row[key]) is int and row[key] >= 0, f"invalid consignment {key}")
    treasury = state["treasury"]["silver"]
    _require(type(treasury) is int and treasury >= 0, "invalid independent treasury")
    return {
        "people": sum(a["people"] for a in residents) + sum(t["people"] for t in moving),
        "silver": treasury + sum(a["silver"] for a in residents) + sum(t["silver"] for t in moving),
        "grain": sum(a["grain"] for a in residents) + sum(t["grain"] for t in moving),
        "produced": sum(a["produced"] for a in residents),
        "consumed": sum(a["consumed"] for a in residents),
    }


def _water_totals(world):
    state = world.domain_state["nature"]
    rows = list(state["water_ledger"].values())
    for row in rows:
        _require(row["source_before"] + row["recharge"] - row["source_evaporation"] - row["moved"] == row["source_after"],
                 "headwater flow does not reconcile")
        _require(row["canal_before"] + row["moved"] - row["canal_evaporation"] - row["irrigated"] == row["canal_after"],
                 "canal flow does not reconcile")
    return dict(held=sum(state["water_stocks"].values()),
                recharge=sum(r["recharge"] for r in rows),
                evaporation=sum(r["source_evaporation"] + r["canal_evaporation"] for r in rows),
                irrigated=sum(r["irrigated"] for r in rows))


def _assert_books(world, opening, opening_water):
    totals = _held_totals(world)
    residuals = {
        "people": totals["people"] - opening["people"],
        "silver": totals["silver"] - opening["silver"],
        "grain": totals["grain"] - opening["grain"] - totals["produced"] + totals["consumed"],
    }
    water = _water_totals(world)
    residuals["water"] = water["held"] - opening_water - water["recharge"] + water["evaporation"] + water["irrigated"]
    _require(all(value == 0 for value in residuals.values()), f"independent accounting failed at day {world.day}: {residuals}")
    advertised = world.conservation()
    _require(all(advertised[key] == value for key, value in totals.items()), "World totals disagree with physical custody")
    return totals, water, residuals


def _accounts(world):
    return {key: {field: row[field] for field in BALANCE_FIELDS}
            for key, row in sorted(world.regional_state["accounts"].items())}


def _brief_transfer(row):
    return {key: row[key] for key in ("kind", "origin", "destination", "departed", "due", "arrived", "grain", "silver", "people")}


def _pending_physical(world):
    return [key for key, row in world.regional_state["transfers"].items()
            if row["arrived"] is None and (row["grain"] or row["silver"] or row["people"])]


def _run_case(name, options, days):
    started = perf_counter()
    world = World.open_world(**options)
    _require(world.snapshot()["schema"] == 4, "joint evidence requires the formal schema-4 World")
    opening = _held_totals(world)
    opening_water = _water_totals(world)["held"]
    peak = len(world.events)
    world_type = type(world)
    original_schedule = world_type._schedule

    def observed_schedule(instance, *args, **kwargs):
        nonlocal peak
        # Kernel transactions schedule on a draft World. Preserve that exact
        # receiver; closing over the live instance would change the simulation.
        result = original_schedule(instance, *args, **kwargs)
        peak = max(peak, len(instance.events))
        return result

    checkpoints = {}
    mid_snapshot = None
    mid_transfers = []
    checkpoint_days = set(day for day in (*CHECKPOINTS, days) if day <= days)
    world_type._schedule = observed_schedule
    try:
        for day in range(1, days + 1):
            world.advance_to(day)
            totals, water, residuals = _assert_books(world, opening, opening_water)
            peak = max(peak, len(world.events))
            if mid_snapshot is None and day >= 11 and _pending_physical(world):
                mid_snapshot = json.loads(_json_bytes(world.snapshot()))
                mid_transfers = _pending_physical(world)[:3]
            if day in checkpoint_days:
                checkpoints[str(day)] = dict(accounts=_accounts(world), totals=totals,
                                             water=water, residuals=residuals,
                                             treasury_silver=world.regional_state["treasury"]["silver"],
                                             pending_events=len(world.events))
    finally:
        world_type._schedule = original_schedule
    _require(mid_snapshot is not None, f"{name}: no actual in-transit checkpoint was observed")
    final_bytes = _json_bytes(world.snapshot())
    expected_hash = hashlib.sha256(final_bytes).hexdigest()
    observed_seconds = perf_counter() - started

    replay_started = perf_counter()
    whole = World.open_world(**options)
    advance_started = perf_counter()
    whole.advance_to(days)
    pure_advance_seconds = perf_counter() - advance_started
    whole_hash = snapshot_hash(whole)
    _require(whole_hash == expected_hash, f"{name}: whole and daily advancement differ")
    split = World.open_world(**options)
    for day in sorted({day for day in (1, 7, 13, 31, 57, 97, 181, 361, days) if day <= days}):
        split.advance_to(day)
    split_hash = snapshot_hash(split)
    _require(split_hash == expected_hash, f"{name}: segmented advancement differs")
    resumed = World.from_snapshot(mid_snapshot)
    _require(_json_bytes(resumed.snapshot()) == _json_bytes(mid_snapshot), f"{name}: the JSON checkpoint changed at load")
    resumed.advance_to(days)
    resumed_hash = snapshot_hash(resumed)
    _require(resumed_hash == expected_hash, f"{name}: the in-transit reload changed the final result")
    kernel = world.kernel_state
    summary = dict(
        name=name, options=options, content_sha256=world.snapshot()["content_pack"]["sha256"], opening=opening,
        registry_sha256=hashlib.sha256(_json_bytes(kernel["registry"])).hexdigest(),
        catalog_sha256=hashlib.sha256(_json_bytes(kernel["catalog"])).hexdigest(),
        checkpoints=checkpoints, final_hash=expected_hash,
        replay=dict(whole_hash=whole_hash, segmented_hash=split_hash, json_resumed_hash=resumed_hash,
                    saved_day=mid_snapshot["day"], actual_in_transit_ids=mid_transfers),
        actual_production_hash=hashlib.sha256(_json_bytes([
            dict(day=row["day"], production=row["payload"]["production"])
            for row in kernel["facts"] if row["owner"] == "regional_economy" and row["topic"] == "region_tick"])).hexdigest(),
        measurements=dict(peak_pending_events=peak, peak_includes_transaction_drafts=True,
                          final_pending_events=len(world.events),
                          mid_snapshot_bytes=len(_json_bytes(mid_snapshot)), final_snapshot_bytes=len(final_bytes),
                          uninstrumented_whole_advance_seconds=round(pure_advance_seconds, 6),
                          observed_daily_wall_seconds=round(observed_seconds, 6),
                          replay_wall_seconds=round(perf_counter() - replay_started, 6)),
    )
    return dict(world=world, summary=summary)


def _facts(world, owner=None, topic=None):
    return [row for row in world.kernel_state["facts"]
            if (owner is None or row["owner"] == owner) and (topic is None or row["topic"] == topic)]


def _constraint_ids(value):
    if type(value) is str:
        return {value}
    if type(value) is dict:
        return set().union(*(_constraint_ids(v) for v in value.values())) if value else set()
    if type(value) is list:
        return set().union(*(_constraint_ids(v) for v in value)) if value else set()
    return set()


def _production_uses(world, intent_id):
    for row in _facts(world, "regional_economy", "region_tick"):
        if intent_id in _constraint_ids(row["payload"]["constraints"]):
            return row
    raise AssertionError("a delivered nature/health intent never constrained real regional production")


def _relief_trace(pressure, no_relief):
    world, other = pressure["world"], no_relief["world"]
    state, comparison = world.regional_state, other.regional_state
    transfers = state["transfers"]
    for report_id, report in sorted(state["reports"].items(), key=lambda item: item[1]["created"]):
        if report["origin"] != "xian" or not report["grant"]:
            continue
        grants = [row for row in transfers.values() if row["kind"] == "relief" and row["report"] == report_id
                  and row["arrived"] is not None]
        for grant in grants:
            buys = [(key, row) for key, row in transfers.items()
                    if row["kind"] == "trade" and row["destination"] == report["origin"]
                    and row["departed"] >= grant["arrived"] and row["arrived"] is not None
                    and row["grain"] > comparison["transfers"].get(key, {}).get("grain", 0)]
            if not buys:
                continue
            buy_id, purchase = min(buys, key=lambda pair: pair[1]["departed"])
            _require(report["created"] < report["received"] == grant["departed"] < grant["arrived"],
                     "local report, central receipt and spendable relief must be separate")
            probe = World.open_world(**pressure["summary"]["options"])
            probe.advance_to(report["created"])
            local = probe.view(report["origin"])["region"]["reports"].get(report_id)
            central_before = probe.view("ming_treasury")["region"]["reports"].get(report_id)
            _require(local is not None and central_before is None, "central view learned a local report too early")
            probe.advance_to(report["received"])
            central_after = probe.view("ming_treasury")["region"]["reports"].get(report_id)
            _require(central_after is not None, "central authority did not receive the actual report")
            return dict(report_id=report_id, report=dict(report), relief=_brief_transfer(grant),
                        actual_grain_return=dict(id=buy_id, **_brief_transfer(purchase)),
                        no_relief_same_trade=comparison["transfers"].get(buy_id),
                        role_readback=dict(local_at_creation=local, central_at_creation=central_before,
                                           central_after_delivery=central_after),
                        later_accounts=dict(with_relief=pressure["summary"]["checkpoints"]["180"]["accounts"]["xian"],
                                            without_relief=no_relief["summary"]["checkpoints"]["180"]["accounts"]["xian"]))
    raise AssertionError("no actual report -> received authority -> relief arrival -> extra remote grain purchase was observed")


def _corridor_trace(open_case, closed_case):
    active = open_case["world"].regional_state["transfers"]
    closed = closed_case["world"].regional_state["transfers"]
    pair = set(CORRIDOR)
    removed = [(key, row) for key, row in active.items() if row["kind"] in ("trade", "migration")
               and (row["origin"], row["destination"]) in pair]
    _require(removed, "the allegedly critical corridor carried no real baseline traffic")
    _require(not any(row["kind"] in ("trade", "migration") and (row["origin"], row["destination"]) in pair
                     for row in closed.values()), "blocked corridor still admitted physical proposals")
    for day, baseline in open_case["summary"]["checkpoints"].items():
        changed = closed_case["summary"]["checkpoints"][day]
        for region, account in baseline["accounts"].items():
            if region in {endpoint for route in CORRIDOR for endpoint in route} or account == changed["accounts"][region]:
                continue
            for key in sorted(set(active) | set(closed)):
                left, right = active.get(key), closed.get(key)
                example = left or right
                if (example["kind"] not in ("trade", "migration") or example["departed"] > int(day)
                        or region not in (example["origin"], example["destination"])):
                    continue
                if left is None or right is None or _brief_transfer(left) != _brief_transfer(right):
                    first_id, first = min(removed, key=lambda pair: pair[1]["departed"])
                    return dict(corridor=[list(route) for route in CORRIDOR],
                                actual_removed_flow=dict(id=first_id, **_brief_transfer(first)),
                                third_region=region, day=int(day), open_account=account,
                                blocked_account=changed["accounts"][region],
                                changed_third_region_flow=dict(id=key, open=_brief_transfer(left) if left else None,
                                                               blocked=_brief_transfer(right) if right else None))
    raise AssertionError("corridor closure did not demonstrate a third region's real flow and account divergence")


def _water_care_trace(pressure, normal):
    world = pressure["world"]
    water = next(row for row in _facts(world, "nature", "water_settled") if row["payload"]["yield_percent"] < 100)
    yield_intents = [(key, row) for key, row in world.kernel_state["intents"].items()
                     if row["sender"] == "nature" and row["action"] == "yield_factor"
                     and row["created"] == water["day"]]
    _require(yield_intents, "a water shortage did not send an economic constraint")
    yield_id, yield_intent = yield_intents[0]
    output = _production_uses(world, yield_id)
    normal_output = next(row for row in _facts(normal["world"], "regional_economy", "region_tick") if row["day"] == output["day"])
    _require(output["payload"]["production"]["xian"] != normal_output["payload"]["production"]["xian"],
             "the water condition did not change real production")
    decision = next(row for row in _facts(world, "governance", "care_decided") if row["payload"]["accepted"])
    case_id = decision["payload"]["case_id"]
    completed = next(row for row in _facts(world, "health", "care_completed") if row["payload"]["case_id"] == case_id)
    labor_id, labor = next((key, row) for key, row in world.kernel_state["intents"].items()
                          if row["sender"] == "health" and row["action"] == "labor_factor"
                          and row["created"] == completed["day"])
    used = _production_uses(world, labor_id)
    learned = _notice_readback(pressure, decision["payload"]["household"], "care_completed", "case_id", case_id)
    return dict(water_to_production=dict(water_fact=water, delivered_intent={"id": yield_id, **yield_intent},
                                         affected_tick=output, same_seed_normal_tick=normal_output),
                care_to_production=dict(office_decision=decision, actual_completion=completed,
                                        delivered_intent={"id": labor_id, **labor}, affected_tick=used,
                                        household_readback=learned))


def _notice_readback(case, actor, topic, payload_key, payload_value):
    world = case["world"]
    before_query = snapshot_hash(world)
    notice = next(row for row in world.view(actor)["inbox"]
                  if row["topic"] == topic and row["payload"].get(payload_key) == payload_value)
    _require(snapshot_hash(world) == before_query, "reading an actor changed world facts")
    probe = World.open_world(**case["summary"]["options"])
    probe.advance_to(notice["day"] - 1)
    prior = [row for row in probe.view(actor)["inbox"] if row["id"] == notice["id"]]
    _require(not prior, "an actor saw a notice before actual delivery")
    probe.advance_to(notice["day"])
    delivered = next(row for row in probe.view(actor)["inbox"] if row["id"] == notice["id"])
    return dict(actor=actor, before_day=notice["day"] - 1, before_notice=None, after_delivery=delivered)


def _care_capacity_trace(served, no_capacity):
    world, blocked = served["world"], no_capacity["world"]
    key, episode = next((key, row) for key, row in world.domain_state["health"]["cases"].items()
                        if row["status"] == "recovered")
    refused = blocked.domain_state["governance"]["decisions"][key]
    _require(not refused["accepted"] and refused["reason"] == "no_service_slot", "zero care capacity did not cause a real refusal")
    _require(blocked.domain_state["health"]["cases"][key]["status"] == "waiting", "refused care still recovered the episode")
    tick = next(row for row in _facts(world, "regional_economy", "region_tick") if row["day"] > episode["finished"])
    opposite = next(row for row in _facts(blocked, "regional_economy", "region_tick") if row["day"] == tick["day"])
    _require(tick["payload"]["production"]["xian"] != opposite["payload"]["production"]["xian"],
             "care capacity did not affect actual regional production")
    return dict(actual_care_case=dict(case_id=key, **episode), zero_capacity_decision=refused,
                with_care_production=tick, without_care_production=opposite)


def _cause_chain(index, identifier, limit=20):
    result, seen = [], set()
    while identifier in index and identifier not in seen and len(result) < limit:
        seen.add(identifier)
        row = index[identifier]
        result.append({"id": identifier, **row})
        identifier = row.get("cause")
    return result


def _customs_trace(pressure, no_signal):
    """Keep actual handled facts and their causal ancestry, not event counts."""
    world = pressure["world"]
    kernel = world.kernel_state
    index = {**kernel["intents"], **kernel["transactions"], **{row["id"]: row for row in kernel["facts"]}}
    reports = [(key, row) for key, row in kernel["intents"].items()
               if row["sender"] == "nature" and row["target"] == "society"
               and row["action"] == "receive_condition_report"]
    _require(reports, "nature produced no actual local condition report")
    _require(not any(row["sender"] == "nature" and row["action"] == "receive_condition_report"
                     for row in no_signal["world"].kernel_state["intents"].values()),
             "signal-off counterfactual still received the nature condition")
    society = world.domain_state["society"]
    _require(not no_signal["world"].domain_state["society"]["conditional_events"], "a disconnected condition still made the special event")
    for report_id, report in reports:
        related = []
        for fact in kernel["facts"]:
            if fact["owner"] not in ("society", "governance", "information"):
                continue
            ancestry = _cause_chain(index, fact["id"])
            if report_id in {row["id"] for row in ancestry}:
                related.append(fact)
        if {"society", "governance", "information"} <= {row["owner"] for row in related}:
            source_id = report["payload"]["source_id"]
            event = next(row for row in society["conditional_events"].values() if row["source_id"] == source_id)
            plan = society["custom_plans"][event["plan_id"]]
            decision = world.domain_state["governance"]["mutual_aid_decisions"][plan["id"]]
            _require(decision["accepted"] and decision["slots_before"] - decision["slots_after"] == decision["requested_slots"],
                     "the conditional plan did not reserve finite local service capacity")
            completed = next(row for row in _facts(world, "governance", "custom_service_completed")
                             if row["payload"]["plan_id"] == plan["id"])
            done = completed["payload"]
            _require(done["status"] == "completed" and done["completed"] > done["decided"]
                     and done["released_slots"] == done["requested_slots"]
                     and done["release_after"] - done["release_before"] == done["released_slots"],
                     "a reservation was mistaken for actual service completion and release")
            receipt = next(row for row in society["custom_outcomes"].values()
                           if row["plan_id"] == plan["id"] and row["status"] == "completed")
            _require(receipt["received"] > done["completed"], "society inferred completion before its actual receipt")
            known = {actor: npc["known_conditions"][source_id] for actor, npc in society["custom_npcs"].items()}
            _require(len({row["received"] for row in known.values()}) > 1, "two local NPCs learned the remote condition simultaneously")
            readback = _notice_readback(pressure, plan["actor"], "custom_outcome", "plan_id", plan["id"])
            _require(readback["after_delivery"]["day"] > done["completed"], "the NPC knew a service result before actual completion")
            return dict(condition_intent={"id": report_id, **report}, actual_downstream_facts=related[:12],
                        separately_received_local_knowledge=known, actual_conditional_event=event,
                        revised_plan=plan, service_decision=decision, actual_service_completion=completed,
                        actual_completion_receipt=receipt, organizer_readback=readback,
                        final_local_plans=society["custom_plans"],
                        no_signal_local_plans=no_signal["world"].domain_state["society"]["custom_plans"])
    raise AssertionError("no condition report completed a causally linked society -> governance -> information chain")


def run_joint_evidence(days=720, seeds=(0, 1, 2)):
    _require(type(days) is int and days >= 720, "joint evidence must cover at least two synthetic years (720 days)")
    _require(len(seeds) >= 3 and len(set(seeds)) == len(seeds), "at least three distinct seeds are required")
    _require(hasattr(World, "open_world"), "integrate the formal kernel before running joint evidence")
    started = perf_counter()
    output = dict(schema="mingmo.joint-evidence/1", days=days, seeds=list(seeds), cases=[], causal_examples=[])
    for seed in seeds:
        cases = {}
        configurations = (
            ("normal", dict(shock=False, relief=True, seed=seed)),
            ("pressure_relief", dict(shock=True, relief=True, seed=seed)),
            ("pressure_no_relief", dict(shock=True, relief=False, seed=seed)),
            ("corridor_blocked", dict(shock=True, relief=True, seed=seed, blocked_routes=[list(route) for route in CORRIDOR])),
        )
        for name, options in configurations:
            cases[name] = _run_case(name, options, days)
            output["cases"].append(cases[name]["summary"])
        output["causal_examples"].append(dict(seed=seed,
            relief_and_received_knowledge=_relief_trace(cases["pressure_relief"], cases["pressure_no_relief"]),
            corridor_to_third_region=_corridor_trace(cases["pressure_relief"], cases["corridor_blocked"]),
            actual_domain_constraints=_water_care_trace(cases["pressure_relief"], cases["normal"])))
        if seed == seeds[0]:
            no_signal = _run_case("nature_signal_off", dict(shock=True, relief=True, seed=seed,
                                      domain_options={"nature": {"signal_enabled": False}}), days)
            output["cases"].append(no_signal["summary"])
            output["causal_examples"][-1]["condition_customs_and_real_handling"] = _customs_trace(cases["pressure_relief"], no_signal)
            no_care = _run_case("care_capacity_off", dict(shock=True, relief=True, seed=seed,
                                    domain_options={"governance": {"care_slots": 0}}), days)
            output["cases"].append(no_care["summary"])
            output["causal_examples"][-1]["care_capacity_counterfactual"] = _care_capacity_trace(cases["pressure_relief"], no_care)
    pressure_hashes = [case["actual_production_hash"] for case in output["cases"] if case["name"] == "pressure_relief"]
    _require(len(set(pressure_hashes)) == len(seeds), "three seeds did not change actual regional production")
    output["wall_seconds"] = round(perf_counter() - started, 6)
    output["status"] = "passed"
    return output


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--days", type=int, default=720)
    parser.add_argument("--seeds", type=int, nargs="+", default=[0, 1, 2])
    parser.add_argument("--pretty", action="store_true")
    args = parser.parse_args()
    print(json.dumps(run_joint_evidence(args.days, tuple(args.seeds)), ensure_ascii=False,
                     sort_keys=True, indent=2 if args.pretty else None, allow_nan=False))


if __name__ == "__main__":
    main()

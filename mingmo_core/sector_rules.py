"""Synthetic Wei basin irrigation and local care rules for the shared World.

Water is measured in whole fixture units. Household IDs refer to groups
already included in the Xi'an resident account. Care costs labour capacity,
not additional people. All dates and service authorities are sample data.
"""
from .contracts import integer
from .domain_kernel import DomainRule


REGION = "xian"
HEADWATER = "wei_headwater"
CANAL = "wei_irrigation"
OFFICE = "xian_care_office"
# Case ID -> household group and lost percentage points of local labour.
CASES = {
    "reedbank_care": ("xian_reedbank_households", 20),
    "northfield_care": ("xian_northfield_households", 10),
}


def _water_initial(params):
    for key in ("opening_source", "opening_canal", "recharge", "dry_recharge",
                "source_evaporation", "canal_evaporation", "flow_capacity"):
        integer(params[key])
    integer(params["field_need"], 1)
    if type(params["drought"]) is not bool or type(params["signal_enabled"]) is not bool:
        raise ValueError("basin scenario switches must be booleans")
    return {"water_stocks": {HEADWATER: params["opening_source"], CANAL: params["opening_canal"]},
            "water_ledger": {}}


def _shortage_report(entry):
    return dict(source_id=entry["source_id"], region=entry["region"], observed=entry["day"],
                kind="water_shortage", available=entry["irrigated"], required=entry["field_need"],
                severity=entry["field_need"] - entry["irrigated"])


def _verify_water_report(ctx, payload):
    if (ctx.sender != "society" or set(payload) != {"source_id", "for_region"}
            or payload["for_region"] != "songjiang" or not ctx.params["signal_enabled"]):
        return ctx.reject("water verification request is outside its authority or channel")
    source = payload["source_id"]
    if type(source) is not str or not source.startswith(f"{CANAL}/"):
        return ctx.reject("unknown water account record")
    entry = ctx.state["water_ledger"].get(source.removeprefix(f"{CANAL}/"))
    if (entry is None or entry["source_id"] != source or entry["irrigated"] >= entry["field_need"]
            or "verification_day" in entry):
        return ctx.reject("unverified, non-shortage or already answered source record")
    entry["verification_day"] = ctx.day
    reply = {**_shortage_report(entry), "verified_for": payload["for_region"]}
    ctx.fact("water_report_verified", reply)
    ctx.send("society", "receive_verified_condition", reply, delay=3, key=f"verify/{source}")


def _irrigate(ctx, action, payload):
    if action == "verify_condition_report":
        return _verify_water_report(ctx, payload)
    if action not in ("start", "irrigate") or payload:
        return ctx.reject("unknown basin action")
    period = (ctx.day - 1) // 10 + 1
    key = str(period)
    if key in ctx.state["water_ledger"]:
        return ctx.reject("irrigation for this period already settled")
    params, stocks = ctx.params, ctx.state["water_stocks"]
    source_before, canal_before = stocks[HEADWATER], stocks[CANAL]
    dry = params["drought"] and 4 <= period <= 6
    recharge = params["dry_recharge"] if dry else params["recharge"]
    source = source_before + recharge
    source_evaporation = min(source, params["source_evaporation"])
    moved = min(source - source_evaporation, params["flow_capacity"])
    stocks[HEADWATER] = source - source_evaporation - moved
    canal = canal_before + moved
    canal_evaporation = min(canal, params["canal_evaporation"])
    field_need = params["field_need"]
    irrigated = min(canal - canal_evaporation, field_need)
    stocks[CANAL] = canal - canal_evaporation - irrigated
    percent = irrigated * 100 // field_need
    entry = dict(day=ctx.day, region=REGION, source=HEADWATER, destination=CANAL, source_id=f"{CANAL}/{period}",
                 source_before=source_before, canal_before=canal_before, recharge=recharge,
                 source_evaporation=source_evaporation, moved=moved, canal_evaporation=canal_evaporation,
                 irrigated=irrigated, field_need=field_need, source_after=stocks[HEADWATER],
                 canal_after=stocks[CANAL], yield_percent=percent)
    ctx.state["water_ledger"][key] = entry
    ctx.fact("water_settled", entry)
    ctx.send("regional_economy", "yield_factor",
             {"region": REGION, "percent": percent, "expires": ctx.day + 11}, delay=1, key=f"water/{period}")
    if params["signal_enabled"] and irrigated < field_need:
        ctx.send("society", "receive_condition_report", _shortage_report(entry),
                 delay=2, key=f"shortage/{period}")
    ctx.schedule("irrigate", {}, delay=10, key=f"irrigate/{period + 1}")


def _household_initial(params):
    if type(params["request_care"]) is not bool:
        raise ValueError("request_care must be a boolean")
    households = {actor: {"resident_account": f"residents:{REGION}", "case_id": case}
                  for case, (actor, _) in CASES.items()}
    return {"households": households, "requests": {}}


def _request_care(ctx, action, payload):
    if action != "start" or payload:
        return ctx.reject("unknown household action")
    if not ctx.params["request_care"]:
        return
    # The two routes take different times. The office serves actual arrivals.
    for case, delay in (("reedbank_care", 2), ("northfield_care", 3)):
        actor = CASES[case][0]
        request = {"case_id": case, "household": actor, "region": REGION}
        ctx.state["requests"][case] = {**request, "submitted": ctx.day}
        ctx.fact("care_requested", ctx.state["requests"][case])
        ctx.send("governance", "request_care", request, delay=delay, key=case)


def _office_initial(params):
    integer(params["care_slots"])
    if type(params["authorized"]) is not bool:
        raise ValueError("care authorization must be a boolean")
    return {"office": {"id": OFFICE, "jurisdiction": REGION, "authorized": params["authorized"],
                       "initial_slots": params["care_slots"], "remaining_slots": params["care_slots"]},
            "decisions": {}}


def _assign_care(ctx, action, payload):
    if action == "start":
        return
    if action != "request_care" or ctx.sender != "household":
        return ctx.reject("unknown care request source")
    case = payload.get("case_id")
    if (set(payload) != {"case_id", "household", "region"} or type(case) is not str or case not in CASES
            or CASES[case][0] != payload["household"] or case in ctx.state["decisions"]):
        return ctx.reject("unrecognized or duplicate household request")
    office = ctx.state["office"]
    if not office["authorized"] or payload["region"] != office["jurisdiction"]:
        reason = "outside_authority"
    elif office["remaining_slots"] == 0:
        reason = "no_service_slot"
    else:
        reason = "slot_reserved"
    accepted = reason == "slot_reserved"
    decision = dict(case_id=case, household=payload["household"], region=payload["region"],
                    office=office["id"], day=ctx.day, accepted=accepted, reason=reason)
    ctx.state["decisions"][case] = decision
    if accepted:
        office["remaining_slots"] -= 1
        ctx.send("health", "provide_care", {**payload, "office": office["id"]},
                 delay=3, key=f"service/{case}")
    ctx.fact("care_decided", decision)
    ctx.notify(payload["household"], "care_decision", decision, delay=4, key=f"decision/{case}")


def _health_initial(params):
    integer(params["care_days"], 1)
    cases = {key: dict(household=actor, region=REGION, lost_labor_points=loss, status="waiting",
                       office=None, started=None, finished=None) for key, (actor, loss) in CASES.items()}
    return {"cases": cases, "labor_factors": {}}


def _publish_labor(ctx, cause):
    loss = sum(case["lost_labor_points"] for case in ctx.state["cases"].values()
               if case["status"] != "recovered")
    factor = {"region": REGION, "percent": max(0, 100 - loss), "expires": ctx.day + 11}
    key = f"labor/{ctx.day}/{cause}"
    entry = {**factor, "day": ctx.day, "cause": cause}
    ctx.state["labor_factors"][key] = entry
    ctx.fact("care_labor_capacity", entry)
    ctx.send("regional_economy", "labor_factor", factor, delay=1, key=key)


def _treat(ctx, action, payload):
    if action in ("start", "review_labor"):
        if payload:
            return ctx.reject("unexpected labour review input")
        # A completion at the review date publishes that day's final capacity.
        # This keeps stable delivery-ID ordering from reinstating a stale rate.
        if not any(case["started"] is not None and case["started"] + ctx.params["care_days"] == ctx.day
                   for case in ctx.state["cases"].values()):
            _publish_labor(ctx, "review")
        ctx.schedule("review_labor", {}, delay=10, key=f"review/{ctx.day + 10}")
        return
    key = payload.get("case_id")
    case = ctx.state["cases"].get(key) if type(key) is str else None
    if case is None:
        return ctx.reject("unknown care episode")
    if action == "provide_care":
        if (ctx.sender != "governance" or case["status"] != "waiting"
                or payload != {"case_id": key, "household": case["household"],
                               "region": case["region"], "office": OFFICE}):
            return ctx.reject("service order is outside the episode or provider scope")
        case.update(status="in_care", office=OFFICE, started=ctx.day)
        ctx.fact("care_started", {"case_id": key, "office": OFFICE})
        ctx.schedule("finish_care", {"case_id": key}, delay=ctx.params["care_days"], key=f"finish/{key}")
    elif action == "finish_care" and case["status"] == "in_care":
        if ctx.day != case["started"] + ctx.params["care_days"]:
            return ctx.reject("care duration has not elapsed")
        case.update(status="recovered", finished=ctx.day)
        result = {"case_id": key, "household": case["household"], "office": OFFICE, "finished": ctx.day}
        ctx.fact("care_completed", result)
        if not any(other["status"] == "in_care" and other["started"] + ctx.params["care_days"] == ctx.day
                   for other in ctx.state["cases"].values()):
            _publish_labor(ctx, key)
        ctx.notify(case["household"], "care_completed", result, delay=4, key=f"recovery/{key}")
    else:
        return ctx.reject("unexpected care action or episode state")


def rules():
    """Return fresh rules and sample parameters for each owned domain."""
    water = dict(drought=False, signal_enabled=True, opening_source=2, opening_canal=0, recharge=12, dry_recharge=2,
                 source_evaporation=1, canal_evaporation=1, flow_capacity=11, field_need=10)
    return (
        DomainRule("nature", 2, _water_initial, _irrigate, {"verify_condition_report": ("society",)},
                   water, bindings={"drought": "shock"}),
        DomainRule("household", 1, _household_initial, _request_care, {}, {"request_care": True}),
        DomainRule("governance", 1, _office_initial, _assign_care, {"request_care": ("household",)},
                   {"care_slots": 1, "authorized": True}),
        DomainRule("health", 1, _health_initial, _treat, {"provide_care": ("governance",)},
                   {"care_days": 7}),
    )

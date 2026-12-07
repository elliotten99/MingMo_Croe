"""Synthetic Ming budget requests and local decisions on funded care shifts."""
from .civil_disputes import _extend
from .contracts import integer
from .domain_kernel import DomainRule
from .regional_data import REGIONS


FOOD = "food_relief"
CARE = "care_service"


def _jurisdictions():
    return sorted(region for region, data in REGIONS.items() if data["polity"] == "ming")


def _institution(purpose):
    return "granary" if purpose == "food_relief" else "care_office"


def _initial(params):
    integer(params["budget_cap"])
    if params["budget_cap"] > 8:
        raise ValueError("the synthetic spending mandate is at most eight per petition")
    if params["jurisdictions"] != _jurisdictions():
        raise ValueError("fiscal jurisdiction must match the Ming regional accounts")
    return {"petitions": {}, "last_care": {}, "transfers": {},
            "public_petitions": {}, "pending_petitions": {}}


def _public_petition(ctx, payload):
    # The reserved gateway checks current residence and association membership
    # when the resident submits. The treasury need not keep a second roster.
    if (ctx.sender != "player_gateway" or set(payload) != {"actor", "region", "purpose"}
            or type(payload["actor"]) is not str or not payload["actor"].strip()
            or payload["region"] != "xian" or payload["purpose"] not in (FOOD, CARE)):
        ctx.reject("public petition outside residence or purposes")
    petitions = ctx.state["public_petitions"]
    identifier = ctx.intent_id
    if identifier in petitions:
        return
    pending = ctx.state["pending_petitions"]
    previous = pending.get(payload["region"])
    if previous is not None:
        petitions[previous]["superseded_by"] = identifier
    petitions[identifier] = dict(payload, received=ctx.day, used_for=None, superseded_by=None)
    pending[payload["region"]] = identifier
    ctx.fact("public_budget_petition_received", dict(payload, petition=identifier))
    ctx.notify(payload["actor"], "budget_petition_received", {"purpose": payload["purpose"]},
               delay=2, key="acknowledge-petition")


def _care_share(ctx, region, shortfall, budget, previous_report):
    if region != "xian" or budget < 2:
        return 0, "local_food_relief"
    pilot = max(1, budget // 4)
    if previous_report is None:
        return pilot, "first_care_shift"
    previous = ctx.state["petitions"][previous_report]
    funding = previous["decisions"].get(CARE)
    local = previous["local_decision"]
    service = previous["service"]
    if funding is not None and funding["paid"] == 0:
        return pilot, "previous_request_unfunded"
    if local is not None and not local["accepted"]:
        return 0, "local_office_declined"
    if service is None:
        return 0, "awaiting_service_receipt"
    if not service["delivered"]:
        return 0, "previous_shift_unavailable"
    if shortfall > previous["source"]["shortfall"]:
        return (budget + 2) // 3, "delivered_shift_with_rising_food_need"
    return budget // 2, "delivered_shift"


def _received(ctx, payload):
    if (set(payload) != {"report", "region", "created", "received", "shortfall", "available"}
            or type(payload["report"]) is not str or not payload["report"]
            or type(payload["region"]) is not str or payload["region"] not in ctx.params["jurisdictions"]
            or any(type(payload[k]) is not int for k in ("created", "received", "shortfall", "available"))
            or not 0 <= payload["created"] <= payload["received"] <= ctx.day
            or payload["shortfall"] < 1 or payload["available"] < 0):
        ctx.reject("invalid or out-of-jurisdiction treasury report")
    report, region = payload["report"], payload["region"]
    records = ctx.state["petitions"]
    if report in records:
        if records[report]["source"] != payload:
            ctx.reject("report identity was reused")
        return
    # This is the amount requested on the latest known balance. Only the
    # treasury can settle competing requests against its actual silver.
    budget = min(ctx.params["budget_cap"], payload["shortfall"], payload["available"])
    previous = ctx.state["last_care"].get(region)
    care, basis = _care_share(ctx, region, payload["shortfall"], budget, previous)
    public_id = ctx.state["pending_petitions"].pop(region, None)
    if public_id is not None:
        public = ctx.state["public_petitions"][public_id]
        public["used_for"] = report
        if care > 0:
            step = max(1, budget // 4)
            care = min(budget - 1, care + step) if public["purpose"] == CARE else max(0, care - step)
        ctx.notify(public["actor"], "budget_petition_reviewed",
                   {"report": report, "purpose": public["purpose"], "requested": {FOOD: budget - care, CARE: care}},
                   delay=2, key="return-petition-review")
    requests = {FOOD: budget - care, CARE: care}
    records[report] = {"source": dict(payload), "reviewed": ctx.day, "basis": basis,
                       "prior_care": previous, "public_petition": public_id, "requests": requests,
                       "decisions": {}, "arrivals": {}, "local_decision": None, "service": None}
    if care:
        ctx.state["last_care"][region] = report
    ctx.fact("budget_requests_decided", {"report": report, "region": region, "basis": basis,
                                         "prior_care": previous, "public_petition": public_id, "requests": requests})
    for purpose, amount in requests.items():
        if amount:
            ctx.send("regional_economy", "request_funds", {"report": report, "region": region,
                     "purpose": purpose, "amount": amount, "institution": _institution(purpose)},
                     delay=1, key=purpose)


def _record(ctx, report):
    record = ctx.state["petitions"].get(report) if type(report) is str else None
    if record is None:
        ctx.reject("unknown treasury report")
    return record


def _funding(ctx, payload):
    record = _record(ctx, payload.get("report"))
    purpose, paid, transfer = (payload.get(k) for k in ("purpose", "paid", "transfer"))
    if (set(payload) != {"report", "region", "purpose", "institution", "requested", "paid", "transfer", "reason"}
            or purpose not in (FOOD, CARE) or payload["region"] != record["source"]["region"]
            or payload["institution"] != _institution(purpose) or type(payload["requested"]) is not int
            or not 0 < payload["requested"] == record["requests"][purpose]
            or type(paid) is not int or not 0 <= paid <= payload["requested"]
            or (paid > 0 and (type(transfer) is not str or not transfer))
            or (paid == 0 and transfer is not None) or type(payload["reason"]) is not str):
        ctx.reject("unmatched appropriation decision")
    decisions = record["decisions"]
    if purpose in decisions:
        if decisions[purpose] != payload:
            ctx.reject("conflicting appropriation decision")
        return
    if paid:
        if transfer in ctx.state["transfers"]:
            ctx.reject("transfer already belongs to a different appropriation")
        ctx.state["transfers"][transfer] = {"report": payload["report"], "purpose": purpose}
    decisions[purpose] = dict(payload)
    ctx.fact("appropriation_decision_received", payload)


def _arrival(ctx, payload):
    record = _record(ctx, payload.get("report"))
    purpose = payload.get("purpose")
    known = record["decisions"].get(purpose) if type(purpose) is str else None
    if (known is None or not known["paid"] or type(payload.get("arrived")) is not int
            or not record["reviewed"] <= payload["arrived"] <= ctx.day
            or payload != dict(known, arrived=payload["arrived"])):
        ctx.reject("arrival does not match an actual appropriation")
    if purpose in record["arrivals"]:
        if record["arrivals"][purpose] != payload:
            ctx.reject("conflicting appropriation arrival")
        return
    record["arrivals"][purpose] = dict(payload)
    ctx.fact("appropriation_arrival_received", payload)
    if purpose == CARE:
        ctx.send("governance", "consider_funded_care",
                 {key: payload[key] for key in ("report", "region", "transfer", "paid")},
                 delay=1, key="offer-local-shift")


def _care_record(ctx, payload):
    transfer = payload.get("transfer")
    funded = ctx.state["transfers"].get(transfer) if type(transfer) is str else None
    if funded is None or funded["purpose"] != CARE:
        ctx.reject("unknown funded care shift")
    record = _record(ctx, funded["report"])
    arrival = record["arrivals"].get(CARE)
    if arrival is None or arrival["region"] != payload.get("region"):
        ctx.reject("care office has no matching local remittance")
    return record


def _local_response(ctx, payload):
    record = _care_record(ctx, payload)
    if (set(payload) != {"report", "region", "transfer", "accepted", "reason", "day"}
            or payload["report"] != record["source"]["report"] or type(payload["accepted"]) is not bool
            or type(payload["reason"]) is not str or type(payload["day"]) is not int
            or not record["arrivals"][CARE]["arrived"] <= payload["day"] <= ctx.day):
        ctx.reject("unmatched local office response")
    if record["local_decision"] is not None:
        if record["local_decision"] != payload:
            ctx.reject("conflicting local office response")
        return
    record["local_decision"] = dict(payload)
    ctx.fact("local_shift_decision_received", payload)


def _service_receipt(ctx, payload):
    record = _care_record(ctx, payload)
    if (set(payload) != {"transfer", "region", "paid", "delivered", "day"}
            or type(payload["delivered"]) is not bool or type(payload["paid"]) is not int
            or payload["paid"] != (record["arrivals"][CARE]["paid"] if payload["delivered"] else 0)
            or type(payload["day"]) is not int
            or not record["arrivals"][CARE]["arrived"] <= payload["day"] <= ctx.day):
        ctx.reject("invalid service settlement receipt")
    if record["service"] is not None:
        if record["service"] != payload:
            ctx.reject("conflicting service settlement receipt")
        return
    record["service"] = dict(payload)
    ctx.fact("care_service_receipt_received", payload)
    ctx.send("governance", "funded_care_outcome", dict(payload), delay=1, key="return-actual-outcome")


def _consider_locally(ctx, payload):
    transfer = payload.get("transfer")
    if (set(payload) != {"report", "region", "transfer", "paid"} or type(transfer) is not str or not transfer
            or type(payload["report"]) is not str or type(payload["region"]) is not str
            or type(payload["paid"]) is not int or payload["paid"] < 1):
        ctx.reject("invalid local care offer")
    programs = ctx.state["funded_care"]
    if transfer in programs:
        if programs[transfer]["offer"] != payload:
            ctx.reject("conflicting local care offer")
        return
    office = ctx.state["office"]
    # Actual prior local case decisions establish an unmet demand for a
    # supplemental shift. A shift pays residents for work, not a named cure.
    unmet = any(case["region"] == payload["region"] and case["reason"] == "no_service_slot"
                for case in ctx.state["decisions"].values())
    awaiting = any(row["decision"]["accepted"] and row["outcome"] is None for row in programs.values())
    if not office["authorized"] or office["jurisdiction"] != payload["region"]:
        reason = "outside_local_mandate"
    elif not unmet:
        reason = "no_local_unserved_request"
    elif awaiting:
        reason = "prior_shift_unsettled"
    else:
        reason = "local_shift_requested"
    accepted = reason == "local_shift_requested"
    decision = {k: payload[k] for k in ("report", "region", "transfer")}
    decision.update(accepted=accepted, reason=reason, day=ctx.day)
    programs[transfer] = {"offer": dict(payload), "decision": decision, "outcome": None}
    ctx.fact("funded_care_considered", decision)
    ctx.send("fiscal_policy", "local_service_response", decision, delay=1, key="local-response")
    if accepted:
        ctx.send("regional_economy", "execute_service", {"transfer": transfer}, delay=1, key="request-paid-shift")


def _local_outcome(ctx, payload):
    transfer = payload.get("transfer")
    program = ctx.state["funded_care"].get(transfer) if type(transfer) is str else None
    if (program is None or not program["decision"]["accepted"] or program["offer"]["region"] != payload.get("region")
            or set(payload) != {"transfer", "region", "paid", "delivered", "day"}
            or type(payload["delivered"]) is not bool or type(payload["paid"]) is not int
            or payload["paid"] != (program["offer"]["paid"] if payload["delivered"] else 0)
            or type(payload["day"]) is not int or not program["decision"]["day"] <= payload["day"] <= ctx.day):
        ctx.reject("execution receipt does not belong to this office shift")
    if program["outcome"] is not None:
        if program["outcome"] != payload:
            ctx.reject("conflicting local execution receipt")
        return
    program["outcome"] = dict(payload)
    ctx.fact("local_shift_outcome_received", payload)


def _handle(ctx, action, payload):
    if action == "start":
        return
    handlers = {"received_petition": _received, "funding_decision": _funding, "funds_arrived": _arrival,
                "local_service_response": _local_response, "service_receipt": _service_receipt,
                "public_petition": _public_petition}
    if action not in handlers:
        ctx.reject("unknown budget review action")
    handlers[action](ctx, payload)


def fiscal_rule():
    accepts = {name: ("regional_economy",) for name in
               ("received_petition", "funding_decision", "funds_arrived", "service_receipt")}
    accepts.update(local_service_response=("governance",), public_petition=("player_gateway",))
    return DomainRule("fiscal_policy", 1, _initial, _handle, accepts,
                      {"budget_cap": 8, "jurisdictions": _jurisdictions()})


def install(rules):
    """Install upper-level review and an offer handler at the existing local office."""
    result = []
    for rule in rules:
        if rule.id == "governance":
            rule = _extend(rule, {"funded_care": {}},
                           {"consider_funded_care": (("fiscal_policy",), _consider_locally),
                            "funded_care_outcome": (("fiscal_policy",), _local_outcome)})
        result.append(rule)
    result.append(fiscal_rule())
    return result

"""Continue named residents' existing obligations after real population moves.

Regional economy alone owns population, trip membership and actual residence.
Household records below are received evidence, not another population account.
Registration is owned by governance; cases, care and appointments retain their
original IDs and owners. Sample reception rights are synthetic content.
"""
from copy import deepcopy
from dataclasses import replace

from .contracts import integer


NORTHFIELD = "xian_northfield_households"
REGISTRAR = "person:xian:wu"
MEMBERS = (NORTHFIELD, REGISTRAR, "person:xian:lin")
REPORT_FIELDS = {"trip_id", "origin", "destination", "people", "member_ids", "departed", "due", "arrived", "source_event"}


def _check_report(ctx, data, arrived):
    if type(data) is not dict or set(data) != REPORT_FIELDS:
        return ctx.reject("mobility needs a complete authoritative trip report")
    for field in ("trip_id", "origin", "destination", "source_event"):
        if type(data[field]) is not str or not data[field]:
            return ctx.reject("mobility trip reference is empty")
    integer(data["people"], 1)
    integer(data["departed"])
    integer(data["due"], data["departed"] + 1)
    ids = data["member_ids"]
    if (type(ids) is not list or not ids or any(member not in MEMBERS for member in ids)
            or len(set(ids)) != len(ids) or len(ids) > data["people"]
            or data["origin"] == data["destination"] or data["departed"] > ctx.day):
        return ctx.reject("trip has inconsistent named membership")
    if arrived:
        integer(data["arrived"], data["due"])
        if data["arrived"] > ctx.day:
            return ctx.reject("a future arrival is not residence")
    elif data["arrived"] is not None:
        return ctx.reject("departure report cannot certify arrival")


def _offer(ctx, member, reason):
    if member in ctx.state["mobility_offers"]:
        return
    offer = dict(member=member, origin="xian", destination="central_plains",
                 expires=ctx.day + ctx.params["mobility_offer_days"])
    ctx.state["mobility_offers"][member] = dict(offer, offered=ctx.day, receipt=None)
    ctx.fact("resident_mobility_offered", dict(offer, reason=reason))
    ctx.send("regional_economy", "offer_mobility", offer, delay=1, key=f"offer/{member}")


def _work_choice(ctx):
    job = ctx.state["employment_mobility_context"].get(REGISTRAR)
    service = ctx.state["work_service_bulletins"].get(REGISTRAR)
    if job is None or service is None or REGISTRAR in ctx.state["mobility_personal_decisions"]:
        return
    willing = ctx.params["mobility_work_preference"] == "seek_relocation" and service["available_slots"] == 0
    decision = dict(member=REGISTRAR, willing=willing, known_at=ctx.day,
                    appointment=deepcopy(job), service=deepcopy(service))
    ctx.state["mobility_personal_decisions"][REGISTRAR] = decision
    ctx.fact("resident_personal_mobility_decided", decision)
    if willing:
        _offer(ctx, REGISTRAR, "own_preference_after_real_appointment_and_service_news")


def _care_context(ctx, data):
    member = data.get("household")
    local = ctx.state["households"].get(member)
    if local is None or local["case_id"] != data.get("case_id") or type(data.get("accepted")) is not bool:
        return ctx.reject("mobility decision does not concern this household's real care request")
    ctx.state["mobility_context"][data["case_id"]] = deepcopy(data)
    if member == NORTHFIELD and not data["accepted"] and ctx.params["mobility_offer_after_refusal"]:
        _offer(ctx, member, f"unmet_original_care/{data['case_id']}")
    _work_choice(ctx)


def _work_service_bulletin(ctx, data):
    if (set(data) != {"member", "office", "region", "as_of", "available_slots", "source_event"}
            or data["member"] != REGISTRAR or data["region"] != "xian"
            or type(data["as_of"]) is not int or data["as_of"] > ctx.day
            or type(data["available_slots"]) is not int or data["available_slots"] < 0
            or type(data["source_event"]) is not str):
        return ctx.reject("service bulletin is outside this worker's authorized receipt scope")
    previous = ctx.state["work_service_bulletins"].get(REGISTRAR)
    if previous is None or previous["as_of"] < data["as_of"]:
        ctx.state["work_service_bulletins"][REGISTRAR] = dict(data, received=ctx.day)
    _work_choice(ctx)


def _employment_context(ctx, data):
    if (data.get("member") != REGISTRAR or data.get("office") != "registrar:xian"
            or type(data.get("appointed")) is not int or data["appointed"] > ctx.day
            or type(data.get("source_event")) is not str):
        return ctx.reject("mobility employment news is not this person's actual appointment")
    ctx.state["employment_mobility_context"][REGISTRAR] = deepcopy(data)
    _work_choice(ctx)


def _education_context(ctx, data):
    if data.get("member") != "person:xian:lin" or data.get("accepted") is not False:
        return ctx.reject("mobility education news is not this person's declined place")
    member = data["member"]
    if member in ctx.state["mobility_personal_decisions"]:
        return
    willing = ctx.params["mobility_education_preference"] == "seek_relocation"
    ctx.state["mobility_personal_decisions"][member] = dict(data, willing=willing, known_at=ctx.day)
    ctx.fact("resident_personal_mobility_decided", ctx.state["mobility_personal_decisions"][member])
    if willing:
        _offer(ctx, member, "own_preference_after_real_declined_study_place")


def _offer_receipt(ctx, data):
    offer = ctx.state["mobility_offers"].get(data.get("member"))
    if offer is None or type(data.get("accepted")) is not bool or type(data.get("reason")) is not str:
        return ctx.reject("unmatched mobility offer receipt")
    if offer["receipt"] is not None:
        if offer["receipt"] != data:
            return ctx.reject("conflicting mobility offer receipt")
        return
    offer["receipt"] = deepcopy(data)
    ctx.fact("resident_mobility_offer_received", dict(data, known_at=ctx.day))


def _population_report(ctx, data, arrived):
    _check_report(ctx, data, arrived)
    phase = "arrived" if arrived else "departed"
    key = f"{data['trip_id']}/{phase}"
    previous = ctx.state["mobility_reports"].get(key)
    if previous is not None:
        if previous["evidence"] != data:
            return ctx.reject("conflicting evidence for one population movement")
        return
    if arrived:
        departure = ctx.state["mobility_reports"].get(f"{data['trip_id']}/departed")
        if departure is None or any(departure["evidence"][field] != data[field]
                                    for field in REPORT_FIELDS - {"arrived", "source_event"}):
            return ctx.reject("arrival has no matching received departure")
    ctx.state["mobility_reports"][key] = dict(evidence=deepcopy(data), received=ctx.day)
    for member in data["member_ids"]:
        record = ctx.state["resident_reports"][member]
        if not arrived and record["reported_location"] != data["origin"]:
            return ctx.reject("member is not reported at this trip's origin")
        record.update(reported_location=data["destination"] if arrived else None,
                      trip_id=None if arrived else data["trip_id"], last_trip=data["trip_id"],
                      source_event=data["source_event"], known_at=ctx.day)
        report = dict(member=member, phase=phase, trip=deepcopy(data))
        for owner in ("health", "justice", "society", "governance"):
            ctx.send(owner, f"resident_{phase}", report, delay=1, key=f"{phase}/{owner}/{member}")
        if arrived:
            ctx.send("governance", "register_resident", report, delay=2, key=f"register/{member}")
        ctx.notify(member, "residence_report", report, delay=1, key=f"residence/{phase}/{member}")
    ctx.fact("resident_population_report_received", dict(phase=phase, trip_id=data["trip_id"],
             source_event=data["source_event"], members=list(data["member_ids"]), known_at=ctx.day))


def _departed(ctx, data):
    _population_report(ctx, data, False)


def _arrived(ctx, data):
    _population_report(ctx, data, True)


def _registration_receipt(ctx, data):
    member = data.get("member")
    record = ctx.state["resident_reports"].get(member)
    if record is None or data.get("trip_id") != record["last_trip"] or type(data.get("accepted")) is not bool:
        return ctx.reject("registration receipt has no matching reported arrival")
    key = f"{data['trip_id']}/{member}"
    old = ctx.state["registration_receipts"].get(key)
    if old is not None:
        if old != data:
            return ctx.reject("conflicting registration receipt")
        return
    ctx.state["registration_receipts"][key] = deepcopy(data)
    if data["accepted"]:
        record["reported_registered_region"] = data["registered_region"]
    ctx.fact("resident_registration_known", dict(data, known_at=ctx.day))
    ctx.notify(member, "registration_receipt", data, delay=2, key=f"register-known/{key}")


def _registration(ctx, data):
    if data.get("phase") != "arrived" or data.get("member") not in data.get("trip", {}).get("member_ids", []):
        return ctx.reject("registration requires actual named arrival evidence")
    trip, member = data["trip"], data["member"]
    _check_report(ctx, trip, True)
    key = f"{trip['trip_id']}/{member}"
    if key in ctx.state["resident_registration_decisions"]:
        return
    accepted = trip["destination"] in ctx.params["mobility_registration_regions"]
    if accepted:
        ctx.state["resident_registration"][member] = trip["destination"]
    result = dict(member=member, trip_id=trip["trip_id"], accepted=accepted,
                  registered_region=ctx.state["resident_registration"][member], decided=ctx.day,
                  reason="registered" if accepted else "destination_registration_not_authorized")
    ctx.state["resident_registration_decisions"][key] = result
    ctx.fact("resident_registration_decided", result)
    ctx.send("household", "registration_receipt", result, delay=2, key=f"registration/{key}")


def _references(ctx, member):
    if ctx.domain == "health":
        return [(key, item, item["status"] != "recovered") for key, item in ctx.state["cases"].items()
                if item["household"] == member]
    if ctx.domain == "justice":
        return [(key, item, item["outcome"] != "fulfilled") for key, item in ctx.state["cases"].items()
                if item["who"] == member]
    return [(member, item, True) for key, item in ctx.state["appointments"].items() if key == member]


def _obligation_report(ctx, data):
    member, trip, phase = data.get("member"), data.get("trip"), data.get("phase")
    if phase not in ("departed", "arrived") or type(trip) is not dict or member not in trip.get("member_ids", []):
        return ctx.reject("obligation continuity requires its named population trip")
    _check_report(ctx, trip, phase == "arrived")
    for reference, item, active in _references(ctx, member):
        key = f"{trip['trip_id']}/{reference}"
        record = ctx.state["resident_obligation_moves"].setdefault(key, dict(
            member=member, reference=reference, owner=ctx.domain, trip_id=trip["trip_id"],
            origin=trip["origin"], destination=trip["destination"], status="in_transit"))
        record.update(phase=phase, source_event=trip["source_event"], received=ctx.day)
        item["residency_notice"] = dict(phase=phase, trip_id=trip["trip_id"], destination=trip["destination"],
                                       source_event=trip["source_event"], received=ctx.day)
        if not active:
            record["status"] = "historical_completed"
            ctx.fact("resident_completed_reference_preserved", deepcopy(record))
            continue
        if phase == "departed":
            ctx.fact("resident_obligation_pending_in_transit", deepcopy(record))
            continue
        if record["status"] != "in_transit":
            continue
        record["status"] = "awaiting_reception"
        request = dict(request_id=f"{ctx.domain}/{key}", member=member, owner=ctx.domain,
                       reference=reference, trip=deepcopy(trip))
        record["request_id"] = request["request_id"]
        ctx.fact("resident_obligation_reception_requested", request)
        ctx.send("governance", "receive_resident_obligation", request, delay=2,
                 key=f"handover/{reference}/{trip['trip_id']}")


def _receive_obligation(ctx, data):
    required = {"request_id", "member", "owner", "reference", "trip"}
    if type(data) is not dict or set(data) != required or data["owner"] != ctx.sender:
        return ctx.reject("obligation intake cannot impersonate its actual source owner")
    _check_report(ctx, data["trip"], True)
    if data["member"] not in data["trip"]["member_ids"]:
        return ctx.reject("obligation intake is not for a named traveller")
    key = data["request_id"]
    if key in ctx.state["resident_intakes"]:
        if ctx.state["resident_intakes"][key]["request"] != data:
            return ctx.reject("conflicting obligation intake identity")
        return
    destination = data["trip"]["destination"]
    care = data["owner"] == "health"
    slots = ctx.state["resident_care_slots"]
    accepted = care and slots.get(destination, 0) > 0
    if accepted:
        slots[destination] -= 1
    reason = "care_slot_reserved" if accepted else ("no_destination_care_provider" if care else "original_holder_retains_obligation")
    receipt = dict(request_id=key, owner=data["owner"], member=data["member"], reference=data["reference"],
                   trip_id=data["trip"]["trip_id"], destination=destination, accepted=accepted,
                   responsible_office=f"care:{destination}" if accepted else None, reason=reason, decided=ctx.day)
    ctx.state["resident_intakes"][key] = dict(request=deepcopy(data), receipt=receipt,
                                             service_released=False)
    ctx.fact("resident_obligation_intake_decided", receipt)
    ctx.send(data["owner"], "resident_handover_receipt", receipt, delay=2, key=f"intake/{key}")


def _handover_receipt(ctx, data):
    record = next((r for r in ctx.state["resident_obligation_moves"].values()
                   if r.get("request_id") == data.get("request_id")), None)
    if (record is None or data.get("owner") != ctx.domain or data.get("reference") != record["reference"]
            or data.get("member") != record["member"] or data.get("trip_id") != record["trip_id"]
            or type(data.get("accepted")) is not bool):
        return ctx.reject("handover receipt does not match this owner's original obligation")
    if "receipt" in record:
        if record["receipt"] != data:
            return ctx.reject("conflicting obligation reception receipt")
        return
    record["receipt"] = deepcopy(data)
    record["status"] = "accepted" if data["accepted"] else "unaccepted"
    ctx.fact("resident_obligation_reception_recorded", dict(data, received=ctx.day))
    ctx.notify(record["member"], "obligation_reception", dict(data, received=ctx.day),
               delay=3, key=f"reception-known/{data['request_id']}")
    if data["accepted"] and ctx.domain == "health":
        case = ctx.state["cases"][record["reference"]]
        if case["status"] != "waiting":
            return ctx.reject("the original care episode is no longer waiting")
        case["mobility_provider"] = data["responsible_office"]
        ctx.schedule("begin_resident_care", {"request_id": data["request_id"]}, delay=1,
                     key=f"care-begin/{data['request_id']}")


def _resident_care(ctx, data, finish=False):
    record = next((r for r in ctx.state["resident_obligation_moves"].values()
                   if r.get("request_id") == data.get("request_id")), None)
    if record is None or record["status"] != "accepted":
        return ctx.reject("resident care has no accepted original episode")
    case = ctx.state["cases"][record["reference"]]
    if not finish:
        if case["status"] != "waiting":
            return ctx.reject("care episode is already active or completed")
        case.update(status="in_care", office=case["mobility_provider"], started=ctx.day)
        ctx.fact("resident_care_started", dict(reference=record["reference"], member=record["member"],
                 request_id=record["request_id"], office=case["office"], day=ctx.day))
        ctx.schedule("finish_resident_care", data, delay=ctx.params["care_days"],
                     key=f"care-finish/{record['request_id']}")
        return
    if case["status"] != "in_care" or ctx.day != case["started"] + ctx.params["care_days"]:
        return ctx.reject("resident care has not completed its real service interval")
    case.update(status="recovered", finished=ctx.day)
    record["status"] = "completed"
    result = dict(request_id=record["request_id"], reference=record["reference"], member=record["member"],
                  completed=ctx.day, office=case["office"])
    ctx.fact("resident_care_completed", result)
    # Retain the legacy coverage model; never copy its percentage to a new region.
    _publish_resident_labor(ctx, f"resident/{record['reference']}")
    if record["reference"] == "northfield_care":
        _publish_member_availability(ctx)
    ctx.send("governance", "resident_service_completed", result, delay=2,
             key=f"release-care/{record['request_id']}")
    ctx.notify(record["member"], "resident_care_completed", result, delay=4,
               key=f"resident-care-known/{record['request_id']}")


def _release_care(ctx, data):
    intake = ctx.state["resident_intakes"].get(data.get("request_id"))
    if (intake is None or not intake["receipt"]["accepted"] or intake["request"]["owner"] != "health"
            or intake["request"]["reference"] != data.get("reference")):
        return ctx.reject("care release has no actual admitted original obligation")
    if intake["service_released"]:
        return
    region = intake["receipt"]["destination"]
    ctx.state["resident_care_slots"][region] += 1
    intake["service_released"] = True
    ctx.fact("resident_care_slot_released", deepcopy(data))


def _publish_member_availability(ctx):
    case = ctx.state["cases"]["northfield_care"]
    available = case["status"] == "recovered"
    if ctx.state["resident_member_availability"].get(NORTHFIELD) == available:
        return
    ctx.state["resident_member_availability"][NORTHFIELD] = available
    payload = dict(member=NORTHFIELD, reference="northfield_care", available=available)
    ctx.fact("resident_member_availability", payload)
    ctx.send("regional_economy", "member_availability", payload, delay=1,
             key=f"member-availability/{NORTHFIELD}/{ctx.day}")


def _publish_resident_labor(ctx, cause):
    # The named case has zero percentage in edition two; its exact one-person
    # availability is held by the regional population owner at the actual site.
    # Other edition-one coverage percentages retain their existing scope.
    loss = sum(case["lost_labor_points"] for case in ctx.state["cases"].values()
               if case["status"] != "recovered" and not case.get("residency_notice"))
    factor = dict(region="xian", percent=max(0, 100-loss), expires=ctx.day+11)
    key = f"resident-labor/{ctx.day}/{cause}"
    entry = dict(factor, day=ctx.day, cause=cause)
    ctx.state["labor_factors"][key] = entry
    ctx.fact("care_labor_capacity", entry)
    ctx.send("regional_economy", "labor_factor", factor, delay=1, key=key)


def _health_action(ctx, action, payload):
    if action in ("start", "review_labor"):
        if payload:
            return ctx.reject("unexpected health review input")
        if not any(case["started"] is not None and case["started"] + ctx.params["care_days"] == ctx.day
                   for case in ctx.state["cases"].values()):
            _publish_resident_labor(ctx, "review")
        if action == "start":
            _publish_member_availability(ctx)
        ctx.schedule("review_labor", {}, delay=10, key=f"review/{ctx.day+10}")
        return True
    if action == "finish_care":
        key = payload.get("case_id")
        case = ctx.state["cases"].get(key)
        if case is None or case["status"] != "in_care" or ctx.day != case["started"]+ctx.params["care_days"]:
            return ctx.reject("original care episode has not completed")
        case.update(status="recovered", finished=ctx.day)
        result = dict(case_id=key, household=case["household"], office=case["office"], finished=ctx.day)
        ctx.fact("care_completed", result)
        _publish_resident_labor(ctx, key)
        if key == "northfield_care":
            _publish_member_availability(ctx)
        ctx.notify(case["household"], "care_completed", result, delay=4, key=f"recovery/{key}")
        return True
    return False


def _staff_notice(ctx, data):
    trip = data.get("trip", {})
    phase, member = data.get("phase"), data.get("member")
    if phase not in ("departed", "arrived") or member not in trip.get("member_ids", []):
        return ctx.reject("staff location notice lacks its population source")
    _check_report(ctx, trip, phase == "arrived")
    if member in ctx.state["registrars"]:
        ctx.state["registrars"][member]["residency_notice"] = deepcopy(data)
        ctx.fact("resident_office_absence_known", dict(member=member, trip_id=trip["trip_id"], phase=phase))


def _wrap(rule, fields, params, actions, after=None):
    original_initial, original_handle = rule.initial, rule.handle
    if set(actions) & set(rule.accepts):
        raise ValueError("resident mobility would replace an existing action")

    def initial(options):
        state = original_initial(options)
        fresh = fields(options)
        if state.keys() & fresh.keys():
            raise ValueError("resident mobility would replace an existing state")
        state.update(fresh)
        if rule.id == "health":
            case = state["cases"]["northfield_care"]
            if case["household"] != NORTHFIELD:
                raise ValueError("named care case has no real household identity")
            case["lost_labor_points"] = 0
        return state

    def handle(ctx, action, payload):
        if ctx.domain == "justice" and action == "rule_on_entry" and ctx.params["mobility_review_delay"]:
            case = ctx.state["cases"][payload["case"]]
            if case["ruling"] is not None or "mobility_review_due" in case:
                return ctx.reject("civil review was already deferred or ruled")
            case["mobility_review_due"] = ctx.day + ctx.params["mobility_review_delay"]
            ctx.fact("resident_civil_review_deferred", dict(case=payload["case"], claimant=case["who"],
                     due=case["mobility_review_due"]))
            ctx.schedule("resume_resident_case", payload, delay=ctx.params["mobility_review_delay"],
                         key="resident-review-"+payload["case"])
            return
        if ctx.domain == "health" and action not in actions and _health_action(ctx, action, payload):
            return
        if ctx.domain == "governance" and action == "apply_register_correction" and REGISTRAR in ctx.state["registrars"]:
            if not ctx.physical_presence(REGISTRAR, "xian"):
                ctx.fact("resident_registrar_unavailable", dict(member=REGISTRAR, record=payload["record"]))
                ctx.send("justice", "execution_receipt", dict(case=payload["case"], record=payload["record"], executed=False),
                         delay=2, key="absent-"+payload["case"])
                return
        if action in actions:
            actions[action][1](ctx, payload)
        else:
            original_handle(ctx, action, payload)
            if after is not None:
                after(ctx, action, payload)

    return replace(rule, version=rule.version + 1, initial=initial, handle=handle,
                   params={**rule.params, **deepcopy(params)},
                   accepts={**rule.accepts, **{key: value[0] for key, value in actions.items()}})


def _household_fields(params):
    if (params["mobility_work_preference"] not in ("stay", "seek_relocation")
            or params["mobility_education_preference"] not in ("stay", "seek_relocation")
            or type(params["mobility_offer_after_refusal"]) is not bool):
        raise ValueError("unknown resident mobility preference")
    integer(params["mobility_offer_days"], 1)
    return dict(resident_reports={member: dict(reported_location="xian", reported_registered_region="xian",
                trip_id=None, last_trip=None, known_at=0, source_event=None) for member in MEMBERS},
                mobility_context={}, employment_mobility_context={}, work_service_bulletins={}, mobility_personal_decisions={},
                mobility_offers={}, mobility_reports={}, registration_receipts={})


def _governance_fields(params):
    if type(params["mobility_work_bulletin_enabled"]) is not bool:
        raise ValueError("service bulletin switch must be a boolean")
    integer(params["mobility_work_bulletin_delay"], 1)
    slots = deepcopy(params["mobility_destination_care_slots"])
    for value in slots.values():
        integer(value)
    return dict(resident_registration={member: "xian" for member in MEMBERS},
                resident_registration_decisions={}, resident_care_slots=slots, resident_intakes={})


def _care_decision_after(ctx, action, payload):
    if action == "request_care":
        decision = ctx.state["decisions"].get(payload.get("case_id"))
        if decision is not None and decision["household"] == NORTHFIELD:
            ctx.send("household", "care_mobility_context", deepcopy(decision), delay=4,
                     key=f"mobility-care-context/{decision['case_id']}")
    # The actual new clerk receives an office-capacity bulletin after entering
    # duty. No household, episode ID, patient or private care decision is shared.
    if (action == "accept_registrar" and payload.get("person") == REGISTRAR
            and REGISTRAR in ctx.state["registrars"] and ctx.params["mobility_work_bulletin_enabled"]):
        office = ctx.state["office"]
        public = dict(member=REGISTRAR, office=office["id"], region=office["jurisdiction"],
                      as_of=ctx.day, available_slots=office["remaining_slots"], source_event=ctx.intent_id)
        ctx.fact("resident_work_service_bulletin_sent", public)
        ctx.send("household", "work_service_bulletin", public,
                 delay=ctx.params["mobility_work_bulletin_delay"], key=f"work-service/{REGISTRAR}")


def _society_after(ctx, action, payload):
    member = payload.get("person")
    if action == "qualification" and member == REGISTRAR and member in ctx.state["appointments"]:
        job = ctx.state["appointments"][member]
        ctx.send("household", "employment_mobility_context", dict(member=member, office=job["office"],
                 appointed=job["appointed"], employer=ctx.state["association"], source_event=ctx.intent_id),
                 delay=2, key=f"employment-context/{member}")


def _education_after(ctx, action, payload):
    member = payload.get("person")
    if action == "enrol" and member == "person:xian:lin" and member not in ctx.state["students"]:
        ctx.send("household", "education_mobility_context", dict(member=member, accepted=False,
                 school=ctx.params["school"], decided=ctx.day, source_event=ctx.intent_id),
                 delay=1, key=f"education-context/{member}")


def _obligation_fields(params):
    if "mobility_review_delay" in params:
        integer(params["mobility_review_delay"])
    return {"resident_obligation_moves": {}}


def _health_fields(params):
    return dict(resident_obligation_moves={}, resident_member_availability={})


def _resume_case(ctx, data):
    case = ctx.state["cases"].get(data.get("case"))
    if case is None or case.get("mobility_review_due") != ctx.day or case["ruling"] is not None:
        return ctx.reject("original civil case has no due deferred review")
    from .civil_disputes import _justice
    _justice(ctx, "rule_on_entry", data)


def _begin(ctx, data):
    _resident_care(ctx, data)


def _finish(ctx, data):
    _resident_care(ctx, data, True)


def decorate(rules):
    """Install received-evidence and original-owner continuity handlers only."""
    result = []
    for rule in rules:
        if rule.id == "household":
            rule = _wrap(rule, _household_fields, dict(mobility_offer_after_refusal=True, mobility_offer_days=120,
                         mobility_work_preference="stay", mobility_education_preference="stay"), {
                "care_mobility_context": (("governance",), _care_context),
                "employment_mobility_context": (("society",), _employment_context),
                "work_service_bulletin": (("governance",), _work_service_bulletin),
                "education_mobility_context": (("education",), _education_context),
                "mobility_offer_receipt": (("regional_economy",), _offer_receipt),
                "population_departed": (("regional_economy",), _departed),
                "population_arrived": (("regional_economy",), _arrived),
                "registration_receipt": (("governance",), _registration_receipt),
            })
        elif rule.id == "governance":
            rule = _wrap(rule, _governance_fields,
                         dict(mobility_registration_regions=["central_plains"],
                              mobility_destination_care_slots={"central_plains": 0},
                              mobility_work_bulletin_enabled=True, mobility_work_bulletin_delay=4), {
                "register_resident": (("household",), _registration),
                "receive_resident_obligation": (("health", "justice", "society"), _receive_obligation),
                "resident_service_completed": (("health",), _release_care),
                "resident_departed": (("household",), _staff_notice),
                "resident_arrived": (("household",), _staff_notice),
            }, after=_care_decision_after)
        elif rule.id in ("health", "justice", "society"):
            actions = {
                "resident_departed": (("household",), _obligation_report),
                "resident_arrived": (("household",), _obligation_report),
                "resident_handover_receipt": (("governance",), _handover_receipt),
            }
            if rule.id == "justice":
                actions["resume_resident_case"] = (("justice",), _resume_case)
            if rule.id == "health":
                actions.update(begin_resident_care=(("health",), _begin), finish_resident_care=(("health",), _finish))
            rule = _wrap(rule, _health_fields if rule.id == "health" else _obligation_fields,
                         {"mobility_review_delay": 0} if rule.id == "justice" else {}, actions,
                         after=_society_after if rule.id == "society" else None)
        elif rule.id == "education":
            rule = _wrap(rule, lambda params: {}, {}, {}, after=_education_after)
        result.append(rule)
    return result

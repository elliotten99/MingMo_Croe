"""Synthetic local customs, revisable NPC plans and received-condition events.

These named organizers are already part of their regional residents. This
plugin adds no population, grain or silver account. It decorates the owners of
plans, limited mutual-aid service slots and delivered public notices. Dates,
customs and willingness are test content, not claims about historical practice.
"""
from copy import deepcopy
from dataclasses import replace

from .civil_disputes import _extend
from .contracts import integer
from .content_pack import stable_variation


ACTORS = {
    "customs:xian:organizer": {
        "region": "xian", "practice": "canal_roster", "credential": "canal_member",
        "ordinary_lead": 44, "emergency_lead": 3, "travel_days": 2,
    },
    "customs:songjiang:organizer": {
        "region": "songjiang", "practice": "guild_witness", "credential": "guild_witness",
        "ordinary_lead": 51, "emergency_lead": 5, "travel_days": 3,
    },
}
CUSTOMS = {
    "xian": {"practice": "canal_roster", "credential": "canal_member", "slots": 2, "service_days": 4},
    "songjiang": {"practice": "guild_witness", "credential": "guild_witness", "slots": 2, "service_days": 6},
}
REPORT_FIELDS = {"source_id", "region", "observed", "kind", "severity", "available", "required"}


def _add_state(rule, additions, params):
    """Keep added content and initial keys in the registered parameter closure."""
    original = rule.initial

    def initial(options):
        state = original(options)
        fresh = additions(options)
        if state.keys() & fresh.keys():
            raise ValueError("customs state would overwrite another mechanism")
        state.update(fresh)
        return state

    return replace(rule, initial=initial, params={**rule.params, **deepcopy(params)})


def _society_state(params):
    integer(params["world_seed"])
    integer(params["custom_minimum_severity"], 1)
    integer(params["custom_relay_days"], 1)
    npcs = {}
    for actor, data in params["custom_actors"].items():
        if (type(actor) is not str or not actor or data["region"] not in params["local_customs"]
                or any(type(data[key]) is not str or not data[key] for key in ("practice", "credential"))):
            raise ValueError("custom NPC requires an existing locality and explicit eligibility")
        for field in ("ordinary_lead", "emergency_lead", "travel_days"):
            integer(data[field], 1)
        npcs[actor] = {**deepcopy(data), "population_account": f"residents:{data['region']}",
                       "plan_version": 0, "current_plan": None, "known_conditions": {},
                       "pending_condition": None}
    return dict(local_customs=deepcopy(params["local_customs"]), custom_npcs=npcs,
                custom_plans={}, condition_reports={}, conditional_events={}, custom_outcomes={})


def _governance_state(params):
    offices = {}
    for region, data in params["custom_service_offices"].items():
        integer(data["slots"])
        integer(data["service_days"], 1)
        offices[region] = {**deepcopy(data), "id": f"mutual_aid:{region}",
                           "remaining_slots": data["slots"]}
    return dict(mutual_aid_offices=offices, mutual_aid_decisions={})


def _information_state(params):
    return {"custom_bulletins": {}}


def _plan(ctx, actor, purpose, lead, source=None):
    npc = ctx.state["custom_npcs"][actor]
    custom = ctx.state["local_customs"][npc["region"]]
    old = ctx.state["custom_plans"].get(npc["current_plan"])
    if old is not None and old["status"] == "scheduled":
        old["status"] = "superseded"
        ctx.fact("custom_plan_superseded", {"plan_id": old["id"], "actor": actor,
                                            "reason": "new_delivered_condition"})
    npc["plan_version"] += 1
    version = npc["plan_version"]
    key = f"{actor}/plan/{version}"
    future = ctx.day + lead
    feasible = npc["practice"] == custom["practice"] and npc["credential"] == custom["credential"]
    plan = dict(id=key, actor=actor, region=npc["region"], version=version,
                purpose=purpose, created=ctx.day, future_day=future,
                earliest_service=future + npc["travel_days"], practice=npc["practice"],
                credential=npc["credential"], requested_slots=1,
                source_id=source, feasible=feasible, status="scheduled" if feasible else "infeasible")
    ctx.state["custom_plans"][key] = plan
    npc["current_plan"] = key
    ctx.fact("custom_plan_proposed", plan)
    if feasible:
        ctx.schedule("execute_custom_plan", {"plan_id": key, "actor": actor, "version": version},
                     delay=lead, key=f"depart/{key}")
    return key


def _ordinary_plans(ctx):
    for actor, npc in sorted(ctx.state["custom_npcs"].items()):
        _plan(ctx, actor, "ordinary_mutual_aid", npc["ordinary_lead"])


def _check_report(ctx, report):
    if type(report) is not dict or set(report) != REPORT_FIELDS:
        return ctx.reject("condition report has an unsupported shape")
    for field in ("observed", "severity", "available", "required"):
        integer(report[field])
    if (type(report["source_id"]) is not str or not report["source_id"].startswith("wei_irrigation/")
            or report["region"] != "xian" or report["kind"] != "water_shortage"
            or report["required"] < 1 or report["available"] >= report["required"]
            or report["severity"] != report["required"] - report["available"]
            or report["observed"] > ctx.day):
        return ctx.reject("condition report has no valid scoped water deficit")


def _consider_condition(ctx, actor, source):
    npc = ctx.state["custom_npcs"][actor]
    known = npc["known_conditions"][source]
    current = ctx.state["custom_plans"].get(npc["current_plan"])
    if not known["verified"]:
        return
    latest = max(item["observed"] for item in npc["known_conditions"].values() if item["verified"])
    if (known["severity"] < ctx.params["custom_minimum_severity"] or known["observed"] < latest
            or ctx.day - known["observed"] > ctx.params["custom_condition_lifetime"]):
        ctx.fact("custom_plan_retained", {"actor": actor, "source_id": source,
                   "plan_id": npc["current_plan"], "reason": "insufficient_or_old_evidence"})
        if npc["pending_condition"] == source:
            npc["pending_condition"] = None
        return
    # A distant guild honors its local arrangement even after verifying foreign
    # news. The village's own water roster has priority over its unsent ordinary
    # plan. Neither custom can undo a request already received by an office.
    committed = current is not None and current["status"] in ("submitted", "in_service")
    guild_commitment = (npc["practice"] == "guild_witness" and current is not None
                        and current["purpose"] == "ordinary_mutual_aid" and current["status"] == "scheduled")
    if committed or guild_commitment:
        npc["pending_condition"] = source
        ctx.fact("custom_plan_retained", {"actor": actor, "source_id": source,
                   "plan_id": npc["current_plan"], "reason": "actual_service_commitment" if committed else "local_guild_commitment"})
        return
    seed = ctx.params["world_seed"]
    choice = stable_variation(seed, npc["region"], known["observed"],
                              f"custom-response/{actor}/{source}", 0, 4)
    event_id = f"water_assistance/{seed}/{actor}/{source}"
    if event_id in ctx.state["conditional_events"]:
        npc["pending_condition"] = None
        return
    lead = npc["emergency_lead"] + choice
    plan_id = _plan(ctx, actor, "water_shortage_assistance", lead, source)
    npc["pending_condition"] = None
    event = dict(id=event_id, actor=actor, region=npc["region"], source_id=source,
                 observed=known["observed"], received=known["received"], decided=ctx.day,
                 verified=known["verified"], plan_id=plan_id, variation=choice,
                 kind="water_shortage_assistance")
    ctx.state["conditional_events"][event_id] = event
    ctx.fact("custom_special_event", event)


def _respond(ctx, actor, report, via):
    npc = ctx.state["custom_npcs"][actor]
    source = report["source_id"]
    if source in npc["known_conditions"]:
        return
    local = npc["region"] == report["region"]
    known = {**deepcopy(report), "received": ctx.day, "via": via,
             "verified": local, "verified_at": ctx.day if local else None}
    npc["known_conditions"][source] = known
    ctx.fact("custom_condition_known", {"actor": actor, **known})
    if local:
        _consider_condition(ctx, actor, source)
    else:
        ctx.fact("custom_plan_retained", {"actor": actor, "source_id": source,
                   "plan_id": npc["current_plan"], "reason": "foreign_report_not_verified"})
        ctx.send("nature", "verify_condition_report", {"source_id": source, "for_region": npc["region"]},
                 delay=npc["travel_days"], key=f"verify/{actor}/{source}")


def _verified(ctx, payload):
    if type(payload) is not dict or set(payload) != REPORT_FIELDS | {"verified_for"}:
        return ctx.reject("unsupported condition verification")
    report = {key: value for key, value in payload.items() if key != "verified_for"}
    _check_report(ctx, report)
    matched = False
    for actor, npc in sorted(ctx.state["custom_npcs"].items()):
        if npc["region"] != payload["verified_for"]:
            continue
        known = npc["known_conditions"].get(report["source_id"])
        if known is None or any(known[key] != value for key, value in report.items()):
            return ctx.reject("verification cannot create or change an unseen report")
        matched = True
        if known["verified"]:
            continue
        known.update(verified=True, verified_at=ctx.day)
        ctx.fact("custom_condition_verified", {"actor": actor, "source_id": report["source_id"],
                                               "verified_at": ctx.day})
        _consider_condition(ctx, actor, report["source_id"])
    if not matched:
        return ctx.reject("verification has no receiving local organization")


def _receive_report(ctx, report):
    if ctx.sender != "nature":
        return ctx.reject("water condition must come from its natural record holder")
    _check_report(ctx, report)
    source = report["source_id"]
    old = ctx.state["condition_reports"].get(source)
    if old is not None:
        if old["report"] != report:
            return ctx.reject("conflicting condition for one source identity")
        return
    ctx.state["condition_reports"][source] = {"report": deepcopy(report), "received": ctx.day}
    for actor, npc in sorted(ctx.state["custom_npcs"].items()):
        if npc["region"] == report["region"]:
            _respond(ctx, actor, report, ctx.sender)
    ctx.schedule("relay_condition_report", deepcopy(report), delay=ctx.params["custom_relay_days"],
                 key=f"relay/{source}")


def _relay_report(ctx, report):
    _check_report(ctx, report)
    source = report["source_id"]
    original = ctx.state["condition_reports"].get(source)
    if original is None or original["report"] != report:
        return ctx.reject("cannot relay an unseen or changed condition")
    for actor, npc in sorted(ctx.state["custom_npcs"].items()):
        if npc["region"] != report["region"]:
            _respond(ctx, actor, report, "local_association_relay")


def _execute(ctx, payload):
    if type(payload) is not dict or set(payload) != {"plan_id", "actor", "version"}:
        return ctx.reject("invalid plan departure")
    plan = ctx.state["custom_plans"].get(payload["plan_id"])
    npc = ctx.state["custom_npcs"].get(payload["actor"])
    if plan is None or npc is None or plan["actor"] != payload["actor"] or plan["version"] != payload["version"]:
        return ctx.reject("unknown plan identity")
    if (plan["status"] != "scheduled" or npc["current_plan"] != plan["id"]
            or npc["plan_version"] != plan["version"]):
        ctx.fact("custom_plan_skipped", {"plan_id": plan["id"], "reason": "superseded_or_already_sent"})
        return
    if plan["future_day"] != ctx.day or not plan["feasible"]:
        return ctx.reject("plan is not feasible at this date")
    plan["status"] = "submitted"
    request = {field: plan[field] for field in
               ("actor", "region", "version", "practice", "credential", "purpose", "requested_slots", "source_id")}
    request.update(plan_id=plan["id"], requested_day=plan["earliest_service"])
    ctx.send("governance", "custom_assistance", request, delay=npc["travel_days"],
             key=f"request/{plan['id']}")
    ctx.fact("custom_plan_departed", {"plan_id": plan["id"], "arrives": plan["earliest_service"]})


def _assist(ctx, request):
    required = {"plan_id", "actor", "region", "version", "practice", "credential",
                "purpose", "requested_slots", "requested_day", "source_id"}
    if type(request) is not dict or set(request) != required:
        return ctx.reject("unsupported mutual-aid request")
    key = request["plan_id"]
    if type(key) is not str or not key or key in ctx.state["mutual_aid_decisions"]:
        return ctx.reject("mutual-aid request is unknown or already decided")
    integer(request["requested_slots"], 1)
    office = ctx.state["mutual_aid_offices"].get(request["region"])
    member = ctx.params["custom_service_actors"].get(request["actor"])
    if (office is None or member is None or member["region"] != request["region"]
            or request["practice"] != office["practice"] or request["credential"] != office["credential"]
            or request["practice"] != member["practice"] or request["credential"] != member["credential"]):
        reason = "outside_local_custom_or_authority"
    elif request["requested_day"] != ctx.day:
        reason = "missed_service_date"
    elif office["remaining_slots"] < request["requested_slots"]:
        reason = "no_mutual_aid_slot"
    else:
        reason = "slot_reserved"
    accepted = reason == "slot_reserved"
    before = office["remaining_slots"] if office is not None else 0
    finish = ctx.day + office["service_days"] if accepted else None
    if accepted:
        office["remaining_slots"] -= request["requested_slots"]
    active = [d["finishes"] for d in ctx.state["mutual_aid_decisions"].values()
              if d["region"] == request["region"] and d["status"] == "in_service"]
    decision = {**deepcopy(request), "decided": ctx.day, "accepted": accepted, "reason": reason,
                "office": office["id"] if office is not None else None,
                "slots_before": before, "slots_after": office["remaining_slots"] if office is not None else 0,
                "status": "in_service" if accepted else "refused", "finishes": finish,
                "completed": None, "retry_after": min(active) if active else ctx.day + 7}
    ctx.state["mutual_aid_decisions"][key] = decision
    ctx.fact("custom_service_decided", decision)
    ctx.send("society", "custom_service_decision", decision, delay=2, key=f"receipt/{key}/reserved")
    if accepted:
        ctx.schedule("complete_custom_service", {"plan_id": key}, delay=office["service_days"],
                     key=f"finish/{key}")
    else:
        ctx.send("information", "publish_custom_outcome", decision, delay=1, key=f"public/{key}")


def _finish_service(ctx, payload):
    decision = ctx.state["mutual_aid_decisions"].get(payload.get("plan_id"))
    if decision is None or decision["status"] != "in_service" or ctx.day != decision["finishes"]:
        return ctx.reject("service is not due or was already completed")
    office = ctx.state["mutual_aid_offices"][decision["region"]]
    before = office["remaining_slots"]
    after = before + decision["requested_slots"]
    if after > office["slots"]:
        return ctx.reject("service release would duplicate its original slot")
    office["remaining_slots"] = after
    decision.update(status="completed", completed=ctx.day, released_slots=decision["requested_slots"],
                    release_before=before, release_after=after, reason="service_completed")
    ctx.fact("custom_service_completed", decision)
    key = decision["plan_id"]
    ctx.send("society", "custom_service_decision", decision, delay=2, key=f"receipt/{key}/completed")
    ctx.send("information", "publish_custom_outcome", decision, delay=1, key=f"public/{key}")


def _service_decision(ctx, decision):
    plan = ctx.state["custom_plans"].get(decision.get("plan_id"))
    if plan is None or decision.get("actor") != plan["actor"]:
        return ctx.reject("unmatched service decision")
    stage = decision.get("status")
    if stage not in ("in_service", "completed", "refused"):
        return ctx.reject("unknown service receipt state")
    key = f"{plan['id']}/{stage}"
    if key in ctx.state["custom_outcomes"]:
        return ctx.reject("service outcome already received")
    if plan["status"] not in ("submitted", "in_service"):
        return ctx.reject("service outcome cannot rewrite an obsolete plan")
    plan["status"] = "performed" if stage == "completed" else stage
    ctx.state["custom_outcomes"][key] = {**deepcopy(decision), "received": ctx.day}
    ctx.fact("custom_plan_resolved", {"plan_id": plan["id"], "actor": plan["actor"],
                                      "status": stage, "received": ctx.day})
    if stage in ("completed", "refused"):
        ctx.schedule("reassess_custom_plan", {"actor": plan["actor"], "version": plan["version"],
                     "retry_after": decision.get("retry_after", ctx.day)},
                     delay=1, key=f"reassess/{plan['id']}")


def _reassess(ctx, payload):
    npc = ctx.state["custom_npcs"].get(payload.get("actor"))
    if npc is None or npc["plan_version"] != payload.get("version"):
        ctx.fact("custom_reassessment_skipped", {"actor": payload.get("actor"), "reason": "a_newer_plan_exists"})
        return
    actor = payload["actor"]
    current = ctx.state["custom_plans"][npc["current_plan"]]
    if current["status"] not in ("performed", "refused"):
        return ctx.reject("ordinary reassessment requires an actual final service receipt")
    pending = npc["pending_condition"]
    if pending is not None:
        _consider_condition(ctx, actor, pending)
        if npc["plan_version"] != payload["version"]:
            return
    lead = stable_variation(ctx.params["world_seed"], npc["region"], ctx.day,
                            f"next-custom-service/{actor}", 20, 40)
    if current["status"] == "refused":
        lead = max(lead, payload.get("retry_after", ctx.day) - ctx.day + 1)
    _plan(ctx, actor, "ordinary_mutual_aid", lead)


def _publish(ctx, decision):
    key = decision.get("plan_id")
    if type(key) is not str or not key or key in ctx.state["custom_bulletins"]:
        return ctx.reject("customs notice is missing or already published")
    record = {**deepcopy(decision), "posted": ctx.day}
    ctx.state["custom_bulletins"][key] = record
    ctx.fact("custom_outcome_posted", record)
    ctx.notify(decision["actor"], "custom_outcome", record, delay=2, key=f"custom-notice/{key}")


def decorate(rules):
    """Extend existing owners; there is no customs world or extra money ledger."""
    result = []
    for rule in rules:
        if rule.id == "society":
            rule = _add_state(rule, _society_state, dict(world_seed=0, custom_actors=ACTORS,
                              local_customs=CUSTOMS, custom_minimum_severity=3, custom_relay_days=9,
                              custom_condition_lifetime=40))
            rule = _extend(rule, {}, {
                "receive_condition_report": (("nature",), _receive_report),
                "relay_condition_report": (("society",), _relay_report),
                "receive_verified_condition": (("nature",), _verified),
                "reassess_custom_plan": (("society",), _reassess),
                "execute_custom_plan": (("society",), _execute),
                "custom_service_decision": (("governance",), _service_decision),
            }, after_start=_ordinary_plans)
        elif rule.id == "governance":
            rule = _add_state(rule, _governance_state,
                              dict(custom_service_offices=CUSTOMS, custom_service_actors=ACTORS))
            rule = _extend(rule, {}, {"custom_assistance": (("society",), _assist),
                                      "complete_custom_service": (("governance",), _finish_service)})
        elif rule.id == "information":
            rule = _add_state(rule, _information_state, {})
            rule = _extend(rule, {}, {"publish_custom_outcome": (("governance",), _publish)})
        result.append(rule)
    required = {"society", "governance", "information"}
    if not required <= {rule.id for rule in result}:
        raise ValueError("local customs need the real plan, service and information owners")
    return result

"""Civil correction of a disputed entry. Judgment, execution and notice have distinct owners."""
from copy import deepcopy
from dataclasses import replace

from .domain_kernel import DomainRule


CASE = "civil/xian/entry-1"
CLAIMANT = "household:xian:weaver"
RECORD = "register/xian/weaver"
DOCUMENT = "receipt/xian/registration"


def _extend(rule, initial_fields, topics, after_start=None):
    """Attach handlers to their existing owner's rule without creating a second ledger."""
    overlap = set(topics) & set(rule.accepts)
    if overlap:
        raise ValueError(f"duplicate {rule.id} actions: {sorted(overlap)}")

    def initial(params):
        state = rule.initial(params)
        if state.keys() & initial_fields.keys():
            raise ValueError(f"duplicate {rule.id} state identity")
        state.update(deepcopy(initial_fields))
        return state

    def handle(ctx, action, payload):
        if action in topics:
            topics[action][1](ctx, payload)
        else:
            rule.handle(ctx, action, payload)
            if action == "start" and after_start is not None:
                after_start(ctx)

    return replace(rule, initial=initial, handle=handle,
                   accepts={**rule.accepts, **{k: v[0] for k, v in topics.items()}})


def _petition(ctx):
    copy = ctx.state["civil_papers"]
    if copy["notified_entry"] != copy["evidence_entry"]:
        ctx.send("justice", "file_petition",
                 {"case": CASE, "who": CLAIMANT, "record": RECORD, "evidence": DOCUMENT},
                 delay=2, key="file-registration-dispute")


def _correct_register(ctx, payload):
    entry = ctx.state["civil_register"]
    record = payload["record"]
    executed = (record in entry and ctx.state["clerk_slots"] > 0 and entry[record] == "disputed")
    if executed:
        ctx.state["clerk_slots"] -= 1
        entry[record] = "confirmed"
        ctx.fact("register_corrected", {"case": payload["case"], "record": record})
    ctx.send("justice", "execution_receipt", {"case": payload["case"], "record": record,
             "executed": executed}, delay=2, key="return-" + payload["case"])


def _initial_justice(params):
    return {"cases": {}, "venue": "xian", "admissible": deepcopy(params["admissible"])}


def _justice(ctx, action, payload):
    if action == "start":
        return
    cases = ctx.state["cases"]
    key = payload.get("case")
    if action == "file_petition":
        evidence = ctx.state["admissible"].get(payload.get("evidence"))
        if (not isinstance(key, str) or not key or key in cases or evidence is None
                or payload.get("record") != evidence["record"] or payload.get("who") != evidence["who"]):
            ctx.reject("petition outside venue, unsupported, or already filed")
            return
        cases[key] = {"who": payload["who"], "record": payload["record"], "filed": ctx.day,
                      "ruling": None, "outcome": "pending", "receipt": None}
        ctx.fact("petition_received", {"case": key})
        ctx.schedule("rule_on_entry", {"case": key}, delay=2, key="review-" + key)
    elif action == "rule_on_entry":
        case = cases[key]
        case.update(ruling=ctx.day, outcome="awaiting_execution")
        ctx.fact("correction_ordered", {"case": key, "record": case["record"]})
        ctx.send("governance", "apply_register_correction", {"case": key, "record": case["record"]},
                 delay=2, key="serve-" + key)
    elif action == "execution_receipt":
        case = cases.get(key)
        if case is None or case["outcome"] != "awaiting_execution" or payload.get("record") != case["record"]:
            ctx.reject("unmatched execution receipt")
            return
        outcome = "fulfilled" if payload.get("executed") is True else "execution_refused"
        case.update(receipt=ctx.day, outcome=outcome)
        ctx.fact("execution_recorded", {"case": key, "outcome": outcome})
        ctx.notify(case["who"], "case_disposition", {"case": key, "outcome": outcome},
                   delay=2, key="notify-" + key)


def decorate(rules):
    """Install court rules and the corresponding actions at the actual registrars."""
    result = []
    for rule in rules:
        if rule.id == "household":
            rule = _extend(rule, {"civil_papers": {"notified_entry": "disputed",
                           "evidence_entry": "confirmed"}}, {}, after_start=_petition)
        elif rule.id == "governance":
            rule = _extend(rule, {"civil_register": {RECORD: "disputed"}, "clerk_slots": 0},
                           {"apply_register_correction": (("justice",), _correct_register)})
        result.append(rule)
    result.append(DomainRule(id="justice", version=1, initial=_initial_justice, handle=_justice,
                             accepts={"file_petition": ("household",), "rule_on_entry": ("justice",),
                                      "execution_receipt": ("governance",)},
                             params={"admissible": {DOCUMENT: {"record": RECORD, "who": CLAIMANT}}}))
    return result

"""A declined applicant may wait for a real seat in the same school (edition two)."""
from dataclasses import replace

from .civil_disputes import _extend


def _accept_waiter(ctx, data):
    person = data.get("person")
    waiting = ctx.state["waiting_for_study"]
    if data.get("school") != ctx.params["school"] or person not in ctx.state["declined_places"]:
        ctx.reject("no earlier refused place at this school")
    if person in waiting or person in ctx.state["students"]:
        ctx.reject("candidate already waiting or enrolled")
    waiting[person] = ctx.day
    ctx.fact("candidate_waitlisted", {"person": person, "school": data["school"]})


def _candidate_decides(ctx, data):
    person = data.get("person")
    if person not in ctx.state["members"] or person in ctx.state["study_intentions"]:
        ctx.reject("unknown applicant or repeated invitation")
    will_wait = person in ctx.params["willing_to_wait_for_study"]
    ctx.state["study_intentions"][person] = {"decided": ctx.day, "wait": will_wait, "school": data["school"]}
    ctx.fact("study_intention", {"person": person, "wait": will_wait})
    if will_wait:
        ctx.send("education", "request_waiting_place", {"person": person, "school": data["school"]},
                 delay=1, key="wait-" + person)


def _education(rule):
    original = rule.handle
    extended = _extend(rule, {"declined_places": {}, "waiting_for_study": {}},
                       {"request_waiting_place": (("society",), _accept_waiter)})

    def handle(ctx, action, data):
        extended.handle(ctx, action, data)
        if action == "enrol":
            person = data["person"]
            if person not in ctx.state["students"] and person not in ctx.state["declined_places"]:
                ctx.state["declined_places"][person] = ctx.day
                ctx.send("society", "school_place_unavailable", {"person": person, "school": ctx.params["school"]},
                         delay=1, key="place-unavailable-" + person)
        if action in ("complete_training", "request_waiting_place"):
            waiting = ctx.state["waiting_for_study"]
            while waiting and ctx.state["teacher_slots"] > 0:
                candidate = min(waiting, key=lambda name: (waiting[name], name))
                del waiting[candidate]
                # Use the school's existing admission, seat debit and completion event.
                original(ctx, "enrol", {"person": candidate})

    return replace(extended, handle=handle)


def _society(rule):
    rule = replace(rule, params={**rule.params, "willing_to_wait_for_study": list(rule.params["members"])})
    extended = _extend(rule, {"study_intentions": {}, "qualified_reserve": {}},
                       {"school_place_unavailable": (("education",), _candidate_decides)})

    def handle(ctx, action, data):
        person = data.get("person")
        if (action == "qualification" and ctx.state["vacancies"] == 0
                and person in ctx.state["members"] and data.get("type") == "records"
                and person not in ctx.state["appointments"] and ctx.state["study_intentions"].get(person, {}).get("wait")):
            if person in ctx.state["qualified_reserve"]:
                ctx.reject("credential already received")
            ctx.state["qualified_reserve"][person] = {"received": ctx.day, "qualification": data["type"]}
            ctx.fact("qualified_candidate_retained", {"person": person, "qualification": data["type"]})
            ctx.notify(person, "recorded_as_candidate", {"association": ctx.state["association"], "vacancies": 0},
                       delay=1, key="candidate-notice-" + person)
        else:
            extended.handle(ctx, action, data)

    def initial(params):
        willing = params["willing_to_wait_for_study"]
        if (type(willing) is not list or any(type(name) is not str or not name for name in willing)
                or len(set(willing)) != len(willing)):
            raise ValueError("willing applicants must be distinct person IDs")
        return extended.initial(params)

    return replace(extended, handle=handle, initial=initial)


def decorate(rules):
    result = []
    for rule in rules:
        if rule.id == "education":
            rule = _education(rule)
        elif rule.id == "society":
            rule = _society(rule)
        result.append(rule)
    return result

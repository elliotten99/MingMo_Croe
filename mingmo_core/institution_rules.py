"""Qualification, appointment and publication are decisions of different institutions."""
from .civil_disputes import _extend
from .domain_kernel import DomainRule


def _education_initial(params):
    return {"teacher_slots": params["teacher_slots"], "students": {}, "qualifications": {}}


def _education(ctx, action, data):
    if action == "start":
        return
    person = data["person"]
    if action == "enrol":
        if ctx.state["teacher_slots"] < 1 or person in ctx.state["students"]:
            ctx.fact("place_declined", {"person": person})
            ctx.notify(person, "enrolment_declined", {"school": ctx.params["school"]},
                       delay=1, key="decline-" + person)
            return
        ctx.state["teacher_slots"] -= 1
        ctx.state["students"][person] = {"enrolled": ctx.day, "completed": None}
        ctx.fact("study_started", {"person": person, "school": ctx.params["school"]})
        ctx.schedule("complete_training", {"person": person}, delay=ctx.params["study_days"],
                     key="finish-" + person)
    elif action == "complete_training":
        student = ctx.state["students"][person]
        if student["completed"] is not None:
            ctx.reject("training already completed")
            return
        student["completed"] = ctx.day
        ctx.state["teacher_slots"] += 1
        ctx.state["qualifications"][person] = ctx.params["qualification"]
        ctx.fact("qualification_earned", {"person": person, "qualification": ctx.params["qualification"]})
        ctx.send("society", "qualification", {"person": person, "type": ctx.params["qualification"]},
                 delay=1, key="credential-" + person)


def _society_initial(params):
    return {"association": params["association"], "members": list(params["members"]),
            "vacancies": params["vacancies"], "appointments": {}}


def _society(ctx, action, data):
    if action == "start":
        if ctx.state["vacancies"] > 0:
            for person in sorted(ctx.state["members"]):
                ctx.send("education", "enrol", {"person": person}, delay=1, key="enrol-" + person)
        return
    person = data["person"]
    if (person not in ctx.state["members"] or data["type"] != "records"
            or ctx.state["vacancies"] < 1 or person in ctx.state["appointments"]):
        ctx.reject("appointment requires membership, an earned qualification and a vacancy")
        return
    ctx.state["vacancies"] -= 1
    ctx.state["appointments"][person] = {"office": "registrar:xian", "appointed": ctx.day}
    ctx.fact("registrar_appointed", {"person": person, "office": "registrar:xian"})
    ctx.send("governance", "accept_registrar", {"person": person, "office": "registrar:xian"},
             delay=1, key="present-" + person)
    ctx.send("information", "publish_appointment", {"person": person, "office": "registrar:xian"},
             delay=2, key="post-" + person)


def _take_office(ctx, data):
    person = data["person"]
    if data["office"] != ctx.state["registry_office"] or person in ctx.state["registrars"]:
        ctx.reject("unknown office or repeated presentation")
        return
    ctx.state["registrars"][person] = {"entered_duty": ctx.day}
    ctx.state["clerk_slots"] += 1
    ctx.fact("registrar_entered_duty", {"person": person, "office": data["office"]})


def _information_initial(params):
    return {"public_records": {}, "subscribers": list(params["subscribers"])}


def _information(ctx, action, data):
    if action == "start":
        return
    person = data["person"]
    ctx.state["public_records"][person] = {"office": data["office"], "posted": ctx.day}
    ctx.fact("appointment_posted", {"person": person, "office": data["office"]})
    for actor in ctx.state["subscribers"]:
        ctx.notify(actor, "appointment_bulletin", {"person": person, "office": data["office"]},
                   delay=2, key="bulletin-" + actor + "-" + person)


def install(rules):
    result = []
    for rule in rules:
        if rule.id == "governance":
            rule = _extend(rule, {"registry_office": "registrar:xian", "registrars": {}},
                           {"accept_registrar": (("society",), _take_office)})
        result.append(rule)
    result.extend([
        DomainRule(id="education", version=1, initial=_education_initial, handle=_education,
                   accepts={"enrol": ("society",), "complete_training": ("education",)},
                   params={"school": "school:xian", "teacher_slots": 1, "study_days": 2, "qualification": "records"}),
        DomainRule(id="society", version=1, initial=_society_initial, handle=_society,
                   accepts={"qualification": ("education",)},
                   params={"association": "association:xian", "members": ["person:xian:lin", "person:xian:wu"],
                           "vacancies": 1}),
        DomainRule(id="information", version=1, initial=_information_initial, handle=_information,
                   accepts={"publish_appointment": ("society",)}, params={"subscribers": ["household:xian:weaver"]}),
    ])
    return result

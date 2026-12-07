"""Aggregate local service and public capital. Cash custody belongs to World."""
from copy import deepcopy
from .macro_network import _Roads, _routes


def initial_state(content):
    return {"regions":{rid:dict(works=0, backlog=int(r["controller"] != r["legal_polity"]),
                                collector=r["controller"], controller=r["controller"], appointments_reviewed=0,
                                last_investment={}, administrative_slots=0, public_labor=0)
                       for rid,r in content["regions"].items()},
            "authorizations":{}, "month":0}


def plan_aggregate(*, month, day, year, month_of_year, seed, content, state, accounts, known,
                   jurisdictions, options):
    if month != state["month"] + 1:
        raise ValueError("public settlement must consume the next closed period")
    state = deepcopy(state)
    state["month"] = month
    flows, facts, capacity, admin = [], [], {}, {}
    edges = _routes(content)
    roads = _Roads(edges,{k:v["capacity"] for k,v in edges.items()})
    for rid, office in sorted(state["regions"].items()):
        local = jurisdictions[rid]
        # A change in exercised or entrusted office opens a real local jurisdiction review.
        changes = sum(office[field] != local[field] for field in ("collector","controller"))
        office["backlog"] += changes
        office.update(collector=local["collector"],controller=local["controller"],public_labor=0)
        # Weathering consumes improvements only. The ordinary network is accounted for separately.
        if month % 6 == 0 and office["works"]:
            office["works"] -= 1
        if month % 4 == 0 and office["administrative_slots"]:
            office["administrative_slots"] -= 1
        labor = max(0, accounts[rid].get("able_workers",0)//25)
        mail = known.get("region:"+rid,{}).get("investment_settled",{})
        for sender, report in sorted(mail.items()):
            funding = report["values"]
            period = report["source_month"]
            if period <= office["last_investment"].get(sender,0) or funding.get("region") != rid:
                continue
            office["last_investment"][sender] = period
            if funding.get("polity") not in {local["collector"],local["controller"]}:
                continue
            available = min(labor, funding["amount"])
            if funding["purpose"] == "commission_review":
                settled = min(available, office["backlog"])
                office["backlog"] -= settled
                office["appointments_reviewed"] += settled
                office["administrative_slots"] = min(4,office["administrative_slots"] + settled)
            elif funding["purpose"] == "route_upkeep":
                settled = min(available, max(0,8-office["works"]))
                office["works"] += settled
            else:
                continue
            labor -= settled
            office["public_labor"] += settled
            if settled:
                facts.append(dict(topic="public_service_performed", region=rid, polity=funding["polity"],
                                  purpose=funding["purpose"], units=settled, actual_funding=funding["amount"],
                                  funding_batch=report["batch_id"],as_of=month,effective_month=month+1))
        admin[rid] = office["administrative_slots"]
        if office["works"]:
            services = sorted(roads.outgoing[rid],key=lambda k:(-edges[k]["capacity"],k))
            if services:
                capacity[services[0]] = office["works"]
    # Each treasury sees its own cash/seat. Other places become eligible via dated regional returns.
    for pid, polity in sorted(content["polities"].items()):
        seat = polity["seat"]
        funds = accounts["treasury:"+pid]["silver"]
        room = max(0, funds-polity["civil_policy"]["reserve"])
        if not polity["active"] or not room:
            continue
        prior = state["authorizations"].get(pid,{})
        if month-prior.get("month",-4) < 3:
            continue
        returns = known.get("polity:"+pid,{}).get("regional_return",{})
        candidates = []
        for rid, cfg in sorted(content["regions"].items()):
            observation = returns.get("region:"+rid)
            if rid != seat and not observation:
                continue
            values = observation["values"] if observation else {}
            # Fiscal custody and publicly reported local service needs are distinct.
            custodian = values.get("collector", cfg["controller"])
            if pid != custodian:
                continue
            path = roads.path(seat,rid)
            if path is None:
                continue
            if rid == seat:
                local = state["regions"][rid]
                reviews, works = local["backlog"],local["works"]
            else:
                reviews, works = values.get("public_backlog",0), values.get("public_works")
                if works is None:
                    continue
            if not reviews and works >= 5:
                continue
            purpose = "commission_review" if reviews else "route_upkeep"
            candidates.append((-reviews, works, rid == prior.get("region"), path[0], rid, purpose, path[1],
                               observation["batch_id"] if observation else "opening:seat:"+seat))
        if candidates:
            _,_,_,_,rid,purpose,path,basis = min(candidates)
            amount = min(2,room)
            state["authorizations"][pid] = dict(month=month,region=rid,purpose=purpose,basis=basis)
            flows.append(dict(kind="investment", origin="treasury:"+pid,destination=rid,route=list(path),
                              grain=0,silver=amount,people=0,priority=24,purpose=purpose,basis=basis))
            facts.append(dict(topic="public_appropriation_proposed",region=rid,polity=pid,purpose=purpose,
                              amount=amount,basis=basis))
    return dict(state=state,flows=flows,capacity_bonus=capacity,admin_bonus=admin,facts=facts)

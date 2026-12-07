"""Macro events on the World queue. Only this adapter commits regional custody."""
from copy import copy, deepcopy
from dataclasses import asdict
from hashlib import sha256
import json
from math import gcd
from heapq import heappop, heappush

from . import regions
from .contracts import identifier, integer as validate_integer
from .domain_kernel import encoded, json_copy


ASSETS = ("grain", "silver", "people")
PHASES = ("environment", "history", "polities", "network")


def integer(value, minimum=0):
    validate_integer(value, minimum)
    return value


def _modules():
    from . import macro_environment, macro_geography, macro_history, macro_network, macro_polities
    return dict(environment=macro_environment, history=macro_history, polities=macro_polities,
                network=macro_network, geography=macro_geography)


def _rule_lock(modules):
    from . import contracts, macro_runtime, world as world_module
    result = {}
    for name, module in {**modules, "settlement": macro_runtime, "world": world_module, "consignment": regions, "due": contracts}.items():
        source = module.__loader__.get_source(module.__name__)
        result[name] = sha256(source.encode("utf8")).hexdigest()
    return result


def _content(world):
    pack = world._content_pack
    return dict(pack, routes={edge["id"]: edge for edge in pack["routes"]})


def _calendar(pack, month):
    offset = pack.get("start_month", 1) - 1 + max(month - 1, 0)
    return pack["start_year"] + offset // 12, 1 + offset % 12


def initialize(world, seed, start_year, shock, relief, blocked_routes, domain_options):
    if type(shock) is not bool or type(relief) is not bool:
        raise ValueError("macro scenario switches must be booleans")
    integer(seed)
    integer(start_year)
    modules = _modules()
    original = modules["geography"].opening_pack(seed=seed, start_year=start_year)
    world._content_pack = json_copy(original)
    pack = _content(world)
    routes = pack["routes"]
    if len(routes) != len(original["routes"]):
        raise ValueError("duplicate route identity")
    known = {(e["origin"], e["destination"]) for e in routes.values()}
    try:
        blocked = frozenset(tuple(edge) for edge in blocked_routes)
    except TypeError as exc:
        raise ValueError("invalid blocked corridor") from exc
    if not blocked <= known:
        raise ValueError("closed corridor not in opening geography")
    world._blocked_routes = blocked
    world._edition = 3
    options = {} if domain_options is None else json_copy(domain_options)
    if type(options) is not dict or options.keys() - set(PHASES) or any(type(v) is not dict for v in options.values()):
        raise ValueError("unknown macro policy domain")
    world._domain_options = options
    accounts = {}
    for rid, row in pack["regions"].items():
        accounts[rid] = dict(holder="residents:" + rid, location=rid, polity=row["polity"],
                             grain=integer(row["grain"]), silver=integer(row["silver"]),
                             people=integer(row["people"]), need=integer(row["need_per_month"]),
                             produced=0, consumed=0, births=0, deaths=0, shortfall=0,
                             migration_pressure=0, able_workers=row["people"], last_yield=0, water_percent=100)
    treasuries = {p: dict(holder="treasury:" + p, location=cfg["seat"], polity=p,
                          silver=integer(cfg["treasury_silver"]), grain=0, people=0)
                  for p, cfg in pack["polities"].items()}
    world.regional_state = dict(version=3, shock=shock, relief=relief, accounts=accounts, treasuries=treasuries,
                                reservations={}, transfers={}, waiting={}, settled_mandates={})
    year, mo = _calendar(pack, 1)
    world._macro = dict(interventions=[], month=0, year=year, month_of_year=mo, rules=_rule_lock(modules),
                        messages={}, inboxes={}, monthly={}, reviews={}, modifiers=[], policy_orders=[],
                        **{key: json_copy(modules[key].initial_state(deepcopy(pack)))
                           for key in ("environment", "history", "polities")})
    world._schedule("macro_month", "1", 30)
    world._schedule("macro_review", "1", 10)


def _holders(state):
    return {**state["accounts"], **{"treasury:" + p: a for p, a in state["treasuries"].items()}}


def _active_orders(state):
    return [o for o in state["reservations"].values() if o["status"] in ("reserved", "in_transit", "arrived")]


def _available(state):
    accounts = {key: dict(a, **{"held_" + asset: a[asset] for asset in ASSETS})
                for key, a in _holders(state).items()}
    for order in _active_orders(state):
        if order["status"] == "reserved":
            for asset in ASSETS:
                payer = order["destination"] if order["kind"] == "trade" and asset == "silver" else order["origin"]
                accounts[payer][asset] -= order[asset]
                if accounts[payer][asset] < 0:
                    raise ValueError("reserved balance exceeds physical account")
    return accounts


def _room(world):
    routes = _content(world)["routes"]
    room = {k: (0 if (r["origin"], r["destination"]) in world._blocked_routes else r["capacity"])
            for k, r in routes.items()}
    for order in world.regional_state["reservations"].values():
        if order["status"] in ("reserved", "in_transit"):
            for edge in order["route"]:
                room[edge] -= order["load"]
        if order.get("return_pending"):
            for edge in order["return_route"]:
                room[edge] -= 1
    return room


def _route(pack, route_ids, origin, destination, blocked):
    if type(route_ids) is not list or len(set(route_ids)) != len(route_ids):
        raise ValueError("a consignment requires a finite, non-repeating itinerary")
    here = origin
    days = 0
    for key in route_ids:
        edge = pack["routes"].get(key)
        if not edge or edge["origin"] != here or (here, edge["destination"]) in blocked:
            return None
        here = edge["destination"]
        days += integer(edge["travel_days"], 1)
    return max(1, days) if here == destination else None


def _reverse(pack, route_ids, room):
    reverse = []
    for key in reversed(route_ids):
        edge = pack["routes"][key]
        options = [(arc["travel_days"], arc_id) for arc_id, arc in pack["routes"].items()
                   if arc["origin"] == edge["destination"] and arc["destination"] == edge["origin"]
                   and room[arc_id] >= 1]
        if not options:
            return None
        reverse.append(min(options)[1])
    return reverse


def _mandate(world, order, month):
    if order["kind"] not in ("tax", "relief"):
        return True
    macro = world._macro
    state = world.regional_state
    tax = order["kind"] == "tax"
    region = order["origin"] if tax else order["destination"]
    treasury = order["destination"] if tax else order["origin"]
    for m in macro["policy_orders"]:
        if (m["key"] == order["basis"] and m["kind"] == order["kind"] + "_mandate"
                and m["region"] == region and treasury == "treasury:" + m["polity"]
                and m["start_month"] <= month <= m["end_month"]
                and sum(order[a] for a in ASSETS) <= m["limit"]):
            if tax and macro["polities"]["jurisdictions"][region]["collector"] != m["polity"]:
                return False
            return tax or state["relief"]
    return False


def _reserve(world, order, month, room, free, *, retry=False):
    state, pack = world.regional_state, _content(world)
    key, kind = order["key"], order["kind"]
    identifier(key)
    if key in state["reservations"]:
        return 0
    if kind not in ("trade", "tax", "relief", "migration"):
        raise ValueError("unknown macro order kind")
    src, dst = order["origin"], order["destination"]
    for asset in ASSETS:
        integer(order[asset])
    if src == dst or src not in free or dst not in free or not any(order[a] for a in ASSETS):
        raise ValueError("invalid counterparties or empty order")
    if kind == "trade" and (not order["grain"] or not order["silver"] or order["people"]):
        raise ValueError("trade requires grain and its agreed positive price")
    fiscal = kind in ("tax", "relief")
    if fiscal and (not _mandate(world, order, month) or order["basis"] in state["settled_mandates"]):
        return 0
    route = order["route"]
    days = _route(pack, route, free[src]["location"], free[dst]["location"], world._blocked_routes)
    if days is None:
        return 0
    back = _reverse(pack, route, room) if kind == "trade" else []
    if back is None:
        return 0
    # Preserve the exact agreed exchange ratio when a scarce route or balance only admits part.
    lots = gcd(gcd(order["people"], order["grain"]), order["silver"])
    units = {a: order[a] // lots for a in ASSETS}
    parts = lots
    for a, amount in units.items():
        if amount:
            holder = dst if a == "silver" and kind == "trade" else src
            parts = min(parts, free[holder][a] // amount)
    bulk = units["grain"] + units["people"]
    for edge in route:
        available = room[edge] - int(edge in back)
        parts = min(parts, available // bulk if bulk else (lots if available >= 1 else 0))
    if parts < 1:
        if not fiscal:
            state["waiting"][key] = dict(order=deepcopy(order), deadline=month * 30 + 29)
        return 0
    qty = {a: units[a] * parts for a in ASSETS}
    load = max(1, qty["grain"] + qty["people"])
    for edge in route:
        room[edge] -= load
    for edge in back:
        room[edge] -= 1
    for a, amount in qty.items():
        free[dst if a == "silver" and kind == "trade" else src][a] -= amount
    record = dict(order)
    record.update(qty, day=world.day, due=world.day + 1 + days, status="reserved", load=load,
                  return_route=back, return_pending=kind == "trade", month=month)
    state["reservations"][key] = record
    if fiscal:
        state["settled_mandates"][order["basis"]] = key
    state["waiting"].pop(key, None)
    if parts < lots and not fiscal and not retry:
        remainder = dict(order, key=key + "/remainder")
        remainder.update({a: order[a] - qty[a] for a in ASSETS})
        state["waiting"][remainder["key"]] = dict(order=remainder, deadline=month * 30 + 29)
    world._schedule("macro_depart", key, world.day + 1)
    return parts


# Message types declare the authorized participant classes. Separate namespaces
# prevent an external government from reading a market town with the same ID.
MAIL_PORTS = {
    "regional_return": ("region", "polity"), "treasury_statement": ("treasury", "polity"),
    "market_offer": ("region", "region"), "trade_received": ("region", "region"),
    "trade_paid": ("region", "region"), "relief_arrived": ("region", "region"),
    "tax_arrived": ("treasury", "polity"), "civil_offer": ("polity", "region"),
    "civil_decision": ("region", "polity"), "collection_ack": ("polity", "region"),
    "succession_claim": ("polity", "region"), "seat_change_notice": ("region", "polity"),
    "historical_condition_report": ("region", "polity"),
    "historical_comparison_report": ("region", "polity"),
}


def _address(pack, value, kind):
    who = value.removeprefix("treasury:") if kind == "treasury" else value
    population = pack["regions"] if kind == "region" else pack["polities"]
    if kind not in ("region", "polity", "treasury") or who not in population:
        raise ValueError("unknown participant or message address")
    site = who if kind == "region" else population[who]["seat"]
    return kind + ":" + who, site


def _mail_travel(world, origin, destination):
    if origin == destination:
        return 0
    paths = {}
    for edge in world._content_pack["routes"]:
        if (edge["origin"], edge["destination"]) not in world._blocked_routes:
            paths.setdefault(edge["origin"], []).append((edge["travel_days"], edge["destination"]))
    queue, seen = [(0, origin)], set()
    while queue:
        days, here = heappop(queue)
        if here == destination:
            return days
        if here not in seen:
            seen.add(here)
            for extra, place in paths.get(here, ()):
                if place not in seen:
                    heappush(queue, (days + extra, place))
    return None


def _send(world, proposal, cause):
    macro = world._macro
    identifier(proposal["key"])
    for field in ("sender", "recipient", "topic"):
        identifier(proposal[field])
    delay = integer(proposal["delay"], 1)
    kinds = MAIL_PORTS.get(proposal["topic"], (proposal.get("sender_type"), proposal.get("recipient_type")))
    source, src = _address(world._content_pack, proposal["sender"], kinds[0])
    target, dst = _address(world._content_pack, proposal["recipient"], kinds[1])
    travel = _mail_travel(world, src, dst) if cause.endswith(("/polities", "/history")) else 0
    key = cause + "/mail/" + proposal["key"]
    if key in macro["messages"]:
        raise ValueError("duplicate message identity")
    record = dict(id=key, sender=proposal["sender"], recipient=proposal["recipient"], topic=proposal["topic"],
                  payload=json_copy(proposal["payload"]), sent=world.day, due=world.day + delay,
                  received=None, cause=cause, sender_address=source, recipient_address=target)
    if travel is None:
        record.update(status="undeliverable", due=None)
    else:
        record.update(status="pending", due=world.day + delay + travel)
        world._schedule("macro_mail", key, record["due"])
    macro["messages"][key] = record


def _deliver(world, key):
    data = world._macro
    message = dict(data["messages"][key], received=world.day, status="received")
    data["messages"][key] = message
    actor = message["recipient_address"]
    data["inboxes"][actor] = [*data["inboxes"].get(actor, ()), message]


def _review(world, event):
    state = world.regional_state
    room, free = _room(world), _available(state)
    month = world._macro["month"]
    waiting = sorted(list(state["waiting"].items()), key=lambda pair: (pair[1]["order"]["priority"], pair[0]))
    dispatches = []
    for key, item in waiting:
        if item["deadline"] < world.day:
            state["waiting"].pop(key, None)
        elif _reserve(world, item["order"], month, room, free, retry=True):
            dispatches.append(key)
    if waiting:
        world._macro["reviews"][str(world.day)] = dict(considered=[k for k, _ in waiting], reserved=dispatches)
    tick = int(event.ref) + 1
    if tick % 3 == 0:
        tick += 1
    world._schedule("macro_review", str(tick), tick * 10)

def _options(world, name):
    return dict(world._domain_options.get(name, {}), blocked_routes=[list(edge) for edge in sorted(world._blocked_routes)], shock=world.regional_state["shock"],
                relief=world.regional_state["relief"])


def _month(world, event):
    modules = _modules()
    pack, regional, macro = _content(world), world.regional_state, world._macro
    month = int(event.ref)
    if month != macro["month"] + 1 or world.day != month * 30:
        raise ValueError("monthly cutoff is not the next world period")
    year, mo = _calendar(pack, month)
    moment = dict(month=month, day=world.day, year=year, month_of_year=mo, seed=pack["seed"])
    opening = deepcopy(regional["accounts"])
    polities = modules["polities"].plan_month(**moment, content=deepcopy(pack), state=deepcopy(macro["polities"]),
                      inboxes=deepcopy(macro["inboxes"]), options=_options(world, "polities"))
    history = modules["history"].plan_month(**moment, content=deepcopy(pack), state=deepcopy(macro["history"]),
                      accounts=deepcopy(opening), polities=deepcopy(macro["polities"]),
                      environment=deepcopy(macro["environment"]), options=_options(world, "history"))
    applicable = [m for m in macro["modifiers"] if m["start_month"] <= month <= m["end_month"]]
    ecological = modules["environment"].plan_month(**moment, content=deepcopy(pack), state=deepcopy(macro["environment"]),
                       accounts=deepcopy(opening), modifiers=deepcopy(applicable), options=_options(world, "environment"))
    jurisdictions = polities["state"]["jurisdictions"]
    if set(ecological["regions"]) != set(opening) or set(jurisdictions) != set(opening):
        raise ValueError("the common monthly cutoff must cover every region exactly once")
    for rid, result in ecological["regions"].items():
        a = regional["accounts"][rid]
        for k in ("produced", "consumed", "births", "deaths", "need", "able_workers", "migration_pressure", "water_percent"):
            integer(result[k])
        if (result["consumed"] > min(result["need"], a["grain"] + result["produced"])
                or result["deaths"] > a["people"] + result["births"]):
            raise ValueError("regional settlement exceeds its actual people or grain")
        a["grain"] += result["produced"] - result["consumed"]
        a["people"] += result["births"] - result["deaths"]
        for k in ("produced", "consumed", "births", "deaths"):
            a[k] += result[k]
        a.update(need=result["need"], able_workers=result["able_workers"], last_yield=result["produced"],
                 migration_pressure=result["migration_pressure"], shortfall=result["need"] - result["consumed"],
                 water_percent=result["water_percent"])
    # Only a previously delivered mandate can consume shared public stock. Fresh
    # civil proposals and historical constraints become eligible in a later month.
    orders = [o for o in macro["policy_orders"] if o["start_month"] <= month <= o["end_month"]
              and o["key"] not in regional["settled_mandates"]]
    macro.update(month=month, year=year, month_of_year=mo, environment=ecological["state"],
                 polities=polities["state"], history=history["state"])
    room, free = _room(world), _available(regional)
    active = deepcopy(_active_orders(regional))
    network = modules["network"].plan_month(month=month, day=world.day, content=deepcopy(pack),
             accounts=deepcopy(free), route_room=dict(room), reservations=active, policy_orders=deepcopy(orders),
             inboxes=deepcopy(macro["inboxes"]), jurisdictions=deepcopy(jurisdictions), options=_options(world, "network"))
    effects, mandates = history.get("modifiers", []), polities["orders"]
    for row in [*effects, *mandates]:
        if row["start_month"] <= month or row["end_month"] < row["start_month"]:
            raise ValueError("a newly issued constraint cannot rewrite the cutoff")
    macro["modifiers"] = [*macro["modifiers"], *json_copy(effects)]
    macro["policy_orders"] = [*macro["policy_orders"], *json_copy(mandates)]
    for key, item in list(regional["waiting"].items()):
        if item["deadline"] < world.day:
            del regional["waiting"][key]
    booked = []
    proposals = sorted(network["orders"], key=lambda o: (o["priority"], o["key"]))
    if len({o["key"] for o in proposals}) != len(proposals):
        raise ValueError("ambiguous transport order identity")
    for item in proposals:
        if _reserve(world, item, month, room, free):
            booked.append(item["key"])
    domains = dict(environment=ecological, history=history, polities=polities, network=network)
    facts = {}
    for name, plan in domains.items():
        facts[name] = json_copy(plan.get("facts", []))
        for report in plan.get("reports", []):
            _send(world, report, event.id + "/" + name)
    for proposal in network.get("deferred_orders", []):
        key = proposal["key"]
        if key not in regional["reservations"] and key not in regional["waiting"]:
            regional["waiting"][key] = dict(order=deepcopy(proposal), deadline=month * 30 + 29)
    macro["monthly"][str(month)] = dict(day=world.day, year=year, month_of_year=mo,
                regions=json_copy(ecological["regions"]), modifiers=[m["key"] for m in applicable],
                booked=booked, proposed=[o["key"] for o in proposals], facts=facts)
    world._schedule("macro_month", str(month + 1), world.day + 30)


def _holder(world, name):
    if name.startswith("treasury:"):
        return world.regional_state["treasuries"][name.removeprefix("treasury:")]
    return world.regional_state["accounts"][name]


def _depart(world, key):
    state = world.regional_state
    record = state["reservations"][key]
    if record["status"] != "reserved":
        raise ValueError("consignment is not reserved for departure")
    if not _mandate(world, record, world._macro["month"]):
        state["reservations"][key] = dict(record, status="cancelled", reason="mandate no longer effective")
        return
    src, dst, kind = record["origin"], record["destination"], record["kind"]
    for asset in ASSETS:
        holder = _holder(world, dst if kind == "trade" and asset == "silver" else src)
        if holder[asset] < record[asset]:
            raise ValueError("reserved assets are no longer in custody")
        holder[asset] -= record[asset]
    # Reuse the original consignment creation and due-ID contract for every cargo.
    regions._book(world, key, kind, src, dst, record["due"] - world.day,
                  **{asset: record[asset] for asset in ASSETS})
    state["transfers"][key].update(accepted=None, order_key=key, route=list(record["route"]))
    state["reservations"][key] = dict(record, status="in_transit", departed=world.day)


def _arrive(world, key):
    state = world.regional_state
    row = dict(state["transfers"][key], arrived=world.day)
    state["transfers"][key] = row
    if row["kind"] != "payment":
        state["reservations"][key] = dict(state["reservations"][key], status="arrived")
    world._schedule("macro_accept", key, world.day + 1)


def _accept(world, key):
    state = world.regional_state
    transfer = dict(state["transfers"][key])
    if transfer["arrived"] is None or transfer["accepted"] is not None:
        raise ValueError("custody has no delivered unaccepted consignment")
    dest = _holder(world, transfer["destination"])
    kind, ref = transfer["kind"], transfer["order_key"]
    order = dict(state["reservations"][ref])
    for asset in ASSETS:
        if asset != "silver" or kind != "trade":
            dest[asset] += transfer[asset]
    transfer["accepted"] = world.day
    state["transfers"][key] = transfer
    if kind == "trade":
        back = order["return_route"]
        days = sum(_content(world)["routes"][edge]["travel_days"] for edge in back) or 1
        payment = "payment/" + key
        regions._book(world, payment, "payment", order["destination"], order["origin"], days,
                      silver=transfer["silver"], settles=key)
        state["transfers"][payment].update(accepted=None, order_key=ref, route=list(back))
    if kind != "payment":
        order.update(status="accepted", accepted=world.day)
    else:
        order["return_pending"] = False
    state["reservations"][ref] = order
    cause = "accept/" + key
    if kind in ("trade", "payment"):
        local = order["destination"] if kind == "trade" else order["origin"]
        payload = {k: order[k] for k in ("origin", "destination", "grain", "silver")}
        payload.update(order_key=ref, transfer_id=key, as_of=world._macro["month"])
        topic = "trade_received" if kind == "trade" else "trade_paid"
        _send(world, dict(key=topic, sender=local, recipient=local, topic=topic, payload=payload, delay=1), cause)
    elif kind in ("tax", "relief"):
        tax = kind == "tax"
        region = order["origin"] if tax else order["destination"]
        pid = (order["destination"] if tax else order["origin"]).removeprefix("treasury:")
        local = "treasury:" + pid if tax else region
        topic = kind + "_arrived"
        payload = dict(region=region, polity=pid, order_key=ref, mandate_key=order["basis"], transfer_id=key,
                       amount=transfer["silver"], asset="silver", as_of=world._macro["month"])
        _send(world, dict(key=topic, sender=local, recipient=pid if tax else region, topic=topic,
                          payload=payload, delay=1), cause)


def handle_event(world, event):
    """Stage writes on detached account/ledger containers, publishing only after the entire event succeeds."""
    draft = copy(world)
    draft.events = dict(world.events)
    macro, state = dict(world._macro), dict(world.regional_state)
    draft._macro, draft.regional_state = macro, state
    if event.kind in ("macro_month", "macro_review", "macro_depart", "region_arrival", "macro_accept"):
        for field in ("reservations", "transfers", "waiting", "settled_mandates"):
            state[field] = dict(state[field])
    if event.kind in ("macro_month", "macro_depart", "macro_accept"):
        for field in ("accounts", "treasuries"):
            state[field] = {k: dict(v) for k, v in state[field].items()}
    if event.kind in ("macro_month", "macro_accept", "macro_mail"):
        macro["messages"] = dict(macro["messages"])
    if event.kind == "macro_month":
        macro["monthly"] = dict(macro["monthly"])
        _month(draft, event)
    elif event.kind == "macro_review":
        macro["reviews"] = dict(macro["reviews"])
        _review(draft, event)
    elif event.kind == "macro_depart":
        _depart(draft, event.ref)
    elif event.kind == "region_arrival":
        _arrive(draft, event.ref)
    elif event.kind == "macro_accept":
        _accept(draft, event.ref)
    elif event.kind == "macro_mail":
        macro["inboxes"] = dict(macro["inboxes"])
        _deliver(draft, event.ref)
    else:
        raise ValueError("unregistered aggregate event")
    world.events, world.regional_state, world._macro = draft.events, state, macro


def conservation(world):
    state = world.regional_state
    accounts = _holders(state).values()
    moving = [t for t in state["transfers"].values() if t["accepted"] is None]
    result = {a: sum(h[a] for h in accounts) + sum(t[a] for t in moving) for a in ASSETS}
    for k in ("produced", "consumed", "births", "deaths"):
        result[k] = sum(a[k] for a in state["accounts"].values())
    return result


def view(world, actor):
    state = world.regional_state
    identifier(actor)
    if ":" not in actor:
        choices = (["region:" + actor] if actor in state["accounts"] else []) + (
                   ["polity:" + actor] if actor in state["treasuries"] else [])
        if len(choices) > 1:
            raise ValueError("choose region: or polity: for this shared name")
        actor = choices[0] if choices else actor
    result = dict(day=world.day, address=actor, inbox=deepcopy(world._macro["inboxes"].get(actor, [])))
    if actor.startswith("region:") and actor.removeprefix("region:") in state["accounts"]:
        result["region"] = deepcopy(state["accounts"][actor.removeprefix("region:")])
    if actor.startswith("treasury:") and actor.removeprefix("treasury:") in state["treasuries"]:
        result["treasury"] = deepcopy(_holder(world, actor))
    return result


def snapshot(world):
    return dict(schema=6, day=world.day, content_pack=deepcopy(world._content_pack),
                domain_options=deepcopy(world._domain_options),
                blocked_routes=[list(edge) for edge in sorted(world._blocked_routes)],
                regional_state=deepcopy(world.regional_state), macro_state=deepcopy(world._macro),
                events=[asdict(world.events[k]) for k in sorted(world.events)], processed=sorted(world.processed))


def withhold_report(world, message_id, key):
    from .world import event_id
    identifier(message_id)
    identifier(key)
    macro = world._macro
    for previous in macro["interventions"]:
        if previous["key"] == key:
            if previous["message"] != message_id:
                raise ValueError("conflicting intervention identity")
            return key
    message = macro["messages"].get(message_id)
    scheduled = event_id("macro_mail", message_id)
    if not message or message["status"] != "pending" or scheduled not in world.events:
        raise ValueError("only a genuine undelivered letter can be withheld")
    updated = dict(message, status="withheld", withheld_day=world.day, withheld_by=key)
    action = dict(key=key, kind="withhold_report", message=message_id, day=world.day,
                  after=len(world.processed))
    events = dict(world.events)
    del events[scheduled]
    world._macro = dict(macro, messages={**macro["messages"], message_id: updated},
                        interventions=[*macro["interventions"], action])
    world.events = events
    return key


def restore(world_type, data, registry):
    if registry is not None:
        raise ValueError("macro world requires its native registered authorities")
    try:
        pack, state = data["content_pack"], data["regional_state"]
        day = integer(data["day"])
        expected = world_type.open_world(edition=3, seed=pack["seed"], start_year=pack["start_year"],
                        domain_options=data["domain_options"], blocked_routes=data["blocked_routes"],
                        shock=state["shock"], relief=state["relief"])
        if (encoded(expected._content_pack) != encoded(pack)
                or expected._macro["rules"] != data["macro_state"]["rules"]):
            raise ValueError("macro content or authority versions differ")
        done = set(data["processed"])
        if len(done) != len(data["processed"]) or day // 30 > len(done):
            raise ValueError("impossible macro event prefix")
        actions = data["macro_state"]["interventions"]
        if type(actions) is not list:
            raise ValueError("invalid intervention history")
        index = 0
        for count in range(len(done) + 1):
            while index < len(actions) and actions[index]["after"] == count:
                row = actions[index]
                when = integer(row["day"])
                event = expected._next_event()
                if (row["kind"] != "withhold_report" or not expected.day <= when <= day
                        or event and event.due < when):
                    raise ValueError("noncausal report intervention")
                expected.day = when
                expected.withhold_report(row["message"], key=row["key"])
                index += 1
            if count == len(done):
                break
            event = expected._next_event()
            if event is None or event.due > day or event.id not in done:
                raise ValueError("macro pending and processed event identities disagree")
            expected._run_event(event)
        if index != len(actions):
            raise ValueError("external intervention is outside the confirmed prefix")
        next_event = expected._next_event()
        if next_event is not None and next_event.due < day:
            raise ValueError("overdue macro event")
        expected.day = day
        if encoded(snapshot(expected)) != encoded(data):
            raise ValueError("macro facts, custody or pending events disagree with their causes")
        return expected
    except (KeyError, TypeError, IndexError) as exc:
        raise ValueError("invalid macro checkpoint") from exc

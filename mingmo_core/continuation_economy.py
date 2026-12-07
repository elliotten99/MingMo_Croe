"""Edition-two economic commands and their receipts, posted by the existing sole ledger owner."""
from . import native_parameters, regions
from .contracts import integer
from .native_parameters import COURIER_DAYS, RELIEF_CAP, TEN_DAYS, TREASURY_FLOOR


MEMBERS = ("xian_northfield_households", "person:xian:wu", "person:xian:lin")
PURPOSES = {"food_relief": "granary", "care_service": "care_office"}
COMMANDS = {"offer_mobility": ("household",), "set_export_reserve": ("external_policy",),
            "request_funds": ("fiscal_policy",), "execute_service": ("governance",),
            "member_availability": ("health",)}
ECONOMIC_PARAMS = {"service_capacity": 2, "service_feedback_enabled": True,
                   "service_labor_points": 10, "report_delay": 1,
                   "max_reserve_periods": 5, "statement_max_age": 4, "reserve_term_days": 20}


def initialize(world):
    state = world.regional_state
    cfg = {**ECONOMIC_PARAMS, **world._domain_options.get("regional_economy", {})}
    for field in ("service_capacity", "service_labor_points", "statement_max_age"):
        integer(cfg[field])
    for field in ("max_reserve_periods", "report_delay", "reserve_term_days"):
        integer(cfg[field], 1)
    if type(cfg["service_feedback_enabled"]) is not bool or cfg["service_labor_points"] > 100:
        raise ValueError("invalid local service configuration")
    state["named_residents"] = {
        member: dict(home="xian", location="xian", trip_id=None, weight=1, offer=None)
        for member in MEMBERS
    }
    state["institutions"] = {
        f"care_office:{region}": dict(region=region, silver=0, service_slots=cfg["service_capacity"])
        for region, account in state["accounts"].items() if account["polity"] == state["treasury"]["polity"]
    }
    state.update(member_capacities={}, appropriations={}, public_services={}, service_effects={}, market_statements={},
                 export_reserve=None)


def _tell(ctx, target, action, payload, key):
    ctx.send(target, action, payload, delay=ctx.params["report_delay"], key=key)


def _at_issue(state, member, origin, destination, day):
    record = state["named_residents"][member]
    offer = record["offer"]
    return (record["location"] == origin and offer is not None
            and offer["destination"] == destination and day < offer["expires"])


def _mobility_offer(world, ctx, payload):
    state = world.regional_state
    member = payload.get("member")
    record = state["named_residents"].get(member) if type(member) is str else None
    valid = (set(payload) == {"member", "origin", "destination", "expires"} and record is not None
             and record["location"] == payload["origin"] == "xian" and payload["destination"] == "central_plains"
             and type(payload["expires"]) is int and payload["expires"] > world.day)
    if valid:
        record["offer"] = dict(destination=payload["destination"], expires=payload["expires"], cause=ctx.intent_id)
    receipt = dict(member=member, accepted=valid, reason="recorded" if valid else "outside current residence or term")
    _tell(ctx, "household", "mobility_offer_receipt", receipt, "offer-receipt")
    ctx.fact("mobility_offer_reviewed", receipt)


def _received_basis(world, ctx, action, field, value, source):
    """Follow this instruction's retained causes to an actual delivered mandate."""
    intents = world._kernel.data["intents"]
    current = intents[ctx.intent_id]["cause"]
    while current in intents:
        message = intents[current]
        if (message["sender"] == source and message["target"] == ctx.sender
                and message["action"] == action and message["status"] == "accepted"
                and message["payload"].get(field) == value):
            return True
        current = message["cause"]
    return False


def _reserve(world, ctx, payload):
    state = world.regional_state
    day = payload.get("as_of")
    periods = payload.get("reserve_periods")
    previous = state["export_reserve"]
    statement = state["market_statements"].get(str(day))
    valid = (set(payload) == {"region", "as_of", "reserve_periods", "expires"} and payload["region"] == "later_jin"
             and type(day) is int and statement is not None
             and _received_basis(world, ctx, "local_market_statement", "as_of", day, "regional_economy")
             and day < world.day <= day + ctx.params["statement_max_age"]
             and type(periods) is int and 1 <= periods <= ctx.params["max_reserve_periods"]
             and type(payload["expires"]) is int and world.day < payload["expires"] <= day + ctx.params["reserve_term_days"]
             and (previous is None or day > previous["as_of"]))
    if valid:
        state["export_reserve"] = dict(payload, effective=world.day, cause=ctx.intent_id)
    receipt = dict(request=ctx.intent_id, as_of=day, region="later_jin", reserve_periods=periods,
                   status="applied" if valid else "refused", reason="local mandate" if valid else "invalid or stale mandate")
    _tell(ctx, "external_policy", "policy_receipt", receipt, "reserve-receipt")
    ctx.fact("export_policy_reviewed", receipt)


def _fund(world, ctx, payload):
    state = world.regional_state
    report_id, purpose = payload.get("report"), payload.get("purpose")
    if (set(payload) != {"report", "region", "purpose", "amount", "institution"} or type(report_id) is not str
            or type(purpose) is not str or purpose not in PURPOSES or PURPOSES[purpose] != payload["institution"]
            or type(payload["amount"]) is not int or not 1 <= payload["amount"] <= RELIEF_CAP):
        ctx.reject("invalid appropriation mandate")
    report = state["reports"].get(report_id)
    region = payload["region"]
    if (report is None or report["received"] is None or report["origin"] != region
            or not _received_basis(world, ctx, "received_petition", "report", report_id, "regional_economy")):
        ctx.reject("only an actually received local petition can spend public money")
    key = report_id + "/" + purpose
    if key in state["appropriations"]:
        ctx.reject("this purpose has already received a decision for this petition")
    treasury = state["treasury"]
    remaining = max(0, min(RELIEF_CAP, report["shortfall"]) - report["grant"])
    funds = max(0, treasury["silver"] - TREASURY_FLOOR)
    paid = min(payload["amount"], remaining, funds) if state["relief"] else 0
    ticket = "appropriation/" + key if paid else None
    receipt = dict(report=report_id, region=region, purpose=purpose, institution=payload["institution"],
                   requested=payload["amount"], paid=paid, transfer=ticket,
                   reason="paid" if paid == payload["amount"] else "limited" if paid else "no available appropriation")
    if paid:
        destination = region if purpose == "food_relief" else "care_office:" + region
        regions._book(world, ticket, "allocation", regions.TREASURY, destination, COURIER_DAYS,
                      silver=paid, report=report_id)
        state["transfers"][ticket].update(purpose=purpose, appropriation=key)
        treasury["silver"] -= paid
        report["grant"] += paid
    state["appropriations"][key] = dict(receipt, day=world.day, cause=ctx.intent_id)
    _tell(ctx, "fiscal_policy", "funding_decision", receipt, "funding-decision")
    ctx.fact("appropriation_decided", receipt)


def _service(world, ctx, payload):
    state = world.regional_state
    ticket = payload.get("transfer")
    transfer = state["transfers"].get(ticket) if type(ticket) is str else None
    if (set(payload) != {"transfer"} or transfer is None or transfer.get("purpose") != "care_service"
            or transfer["arrived"] is None or ticket in state["public_services"]
            or not _received_basis(world, ctx, "consider_funded_care", "transfer", ticket, "fiscal_policy")):
        ctx.reject("service requires an unspent, arrived care appropriation")
    institution = state["institutions"][transfer["destination"]]
    region, amount = institution["region"], transfer["silver"]
    delivered = institution["service_slots"] > 0 and institution["silver"] >= amount
    if delivered:
        institution["service_slots"] -= 1
        institution["silver"] -= amount
        state["accounts"][region]["silver"] += amount
        state["service_effects"][region] = dict(start=world.day, expires=world.day + TEN_DAYS + 1,
                                                points=ctx.params["service_labor_points"], cause=ctx.intent_id)
    receipt = dict(transfer=ticket, region=region, paid=amount if delivered else 0,
                   delivered=delivered, day=world.day)
    state["public_services"][ticket] = dict(receipt)
    if ctx.params["service_feedback_enabled"]:
        _tell(ctx, "fiscal_policy", "service_receipt", receipt, "service-receipt")
    ctx.fact("local_service_decided", receipt)


def _member_capacity(world, ctx, payload):
    member = "xian_northfield_households"
    if (set(payload) != {"member", "reference", "available"} or payload["member"] != member
            or payload["reference"] != "northfield_care" or type(payload["available"]) is not bool):
        ctx.reject("care may report only its own named episode and member")
    record = dict(payload, received=world.day, cause=ctx.intent_id)
    world.regional_state["member_capacities"][member] = record
    ctx.fact("member_work_capacity_received", record)


def execute(world, ctx, action, payload):
    {"set_export_reserve": _reserve, "offer_mobility": _mobility_offer,
     "request_funds": _fund, "execute_service": _service, "member_availability": _member_capacity}[action](world, ctx, payload)


def _movement_notice(world, ctx, key, transfer, departed):
    ids = transfer["member_ids"]
    if not ids:
        return
    for member in ids:
        record = world.regional_state["named_residents"][member]
        if departed:
            record.update(location=None, trip_id=key, offer=None)
        else:
            if record["trip_id"] != key:
                raise ValueError("arrival does not match the named traveller")
            record.update(location=transfer["destination"], trip_id=None)
    message = {k: transfer[k] for k in ("origin", "destination", "people", "member_ids", "departed", "due", "arrived")}
    message.update(trip_id=key, source_event=ctx.intent_id)
    action = "population_departed" if departed else "population_arrived"
    _tell(ctx, "household", action, message, action + "/" + key)


def _settle_labor(world, period):
    """Settle on the private event draft, including measured units absent from their actual workplace."""
    state = world.regional_state
    absences = {}
    for member, capacity in state["member_capacities"].items():
        resident = state["named_residents"][member]
        region = resident["location"]
        if region and not capacity["available"]:
            absences[region] = absences.get(region, 0) + resident["weight"]
    openings = {k: (a["grain"], a["shortfall"]) for k, a in state["accounts"].items() if k in absences}
    persistent_hunger = regions._settle_residents(world, period)
    seasons = world._content_pack["season_percent"]
    season = seasons[((period - 1) // native_parameters.PERIODS_PER_MONTH) % len(seasons)]
    for region, missing in absences.items():
        account = state["accounts"][region]
        base = world._content_pack["regions"][region]
        opening_grain, old_shortfall = openings[region]
        workers = max(0, account["able_workers"] - missing)
        # Reuse the shipped production function with the physically available workforce.
        # No ledger, mail, or market observes the provisional aggregate on this draft.
        produced = regions.settlement(
            people=workers, base_people=base["people"], base_yield=base["yield_per_ten_days"],
            base_need=0, available=0, season_percent=(season * account["weather_percent"] + 50) // 100,
            shock_percent=account["water_percent"], previous_shortfall=0)["produced"]
        consumed = min(account["need"], opening_grain + produced)
        account["produced"] += produced - account["last_yield"]
        account["consumed"] += consumed - (account["need"] - account["shortfall"])
        account.update(able_workers=workers, last_yield=produced, grain=opening_grain + produced - consumed,
                       shortfall=account["need"] - consumed)
        persistent_hunger[region] = min(old_shortfall, account["shortfall"])
    return persistent_hunger


def _settle(world, ctx, period):
    state = world.regional_state
    hunger = _settle_labor(world, period)
    # Protect named residents from automatic dispatch. A consenting Xian resident
    # can use its single open, same-polity corridor when its host offers a place.
    for region in hunger:
        residents = [key for key, r in state["named_residents"].items() if r["location"] == region]
        willing = sum(_at_issue(state, key, region, "central_plains", world.day) for key in residents)
        hunger[region] = min(hunger[region], state["accounts"][region]["people"] - len(residents) + willing)
    previous = set(state["transfers"])
    original_pack = world._content_pack
    policy = state["export_reserve"]
    if policy and policy["effective"] <= world.day < policy["expires"]:
        sellers = dict(original_pack["regions"])
        sellers["later_jin"] = dict(sellers["later_jin"], sale_reserve_periods=policy["reserve_periods"])
        world._content_pack = dict(original_pack, regions=sellers)
    try:
        inbound = regions._market_and_migration(world, hunger)
    finally:
        world._content_pack = original_pack
    for key in sorted(state["transfers"].keys() - previous):
        transfer = state["transfers"][key]
        if transfer["kind"] == "migration":
            willing = [member for member in sorted(state["named_residents"])
                       if _at_issue(state, member, transfer["origin"], transfer["destination"], world.day)]
            transfer["member_ids"] = willing[:transfer["people"]]
            _movement_notice(world, ctx, key, transfer, True)
    regions._local_administration(world, period, inbound)
    local = state["accounts"]["later_jin"]
    trades = [t for t in state["transfers"].values() if t["kind"] == "trade"]
    statement = dict(region="later_jin", as_of=world.day,
                     **{k: local[k] for k in ("grain", "silver", "people", "need", "consumed")},
                     sales=sum(t["grain"] for t in trades if t["origin"] == "later_jin"),
                     imported=sum(t["grain"] for t in trades if t["destination"] == "later_jin" and t["arrived"] is not None))
    state["market_statements"][str(world.day)] = dict(statement)
    _tell(ctx, "external_policy", "local_market_statement", statement, "local-market-statement")
    world._schedule("region_tick", str(period + 1), world.day + TEN_DAYS)


def native_event(world, event, ctx):
    state = world.regional_state
    if event.kind == "region_tick":
        _settle(world, ctx, int(event.ref))
    elif event.kind == "region_report":
        report = state["reports"][event.ref]
        report.update(received=world.day, grant=0)
        payload = dict(report=event.ref, region=report["origin"], created=report["created"], received=world.day,
                       shortfall=report["shortfall"], available=max(0, state["treasury"]["silver"] - TREASURY_FLOOR))
        _tell(ctx, "fiscal_policy", "received_petition", payload, "petition-received")
    elif event.kind == "region_arrival":
        transfer = state["transfers"][event.ref]
        if transfer["kind"] == "allocation":
            holder = transfer["destination"]
            ledger = state["institutions"][holder] if holder in state["institutions"] else state["accounts"][holder]
            ledger["silver"] += transfer["silver"]
            transfer["arrived"] = world.day
            record = state["appropriations"][transfer["appropriation"]]
            receipt = {k: v for k, v in record.items() if k not in ("day", "cause")}
            _tell(ctx, "fiscal_policy", "funds_arrived", dict(receipt, arrived=world.day), "funds-arrived")
        else:
            regions._arrive(world, event.ref)
            if transfer["kind"] == "migration":
                _movement_notice(world, ctx, event.ref, transfer, False)
    else:
        raise ValueError("unknown regional event")


def resident_view(world, actor):
    state = world.regional_state
    result = regions.view(world, actor)
    if actor in state["named_residents"]:
        record = state["named_residents"][actor]
        result["residence"] = {key: record[key] for key in ("home", "location", "trip_id", "weight")}
    if actor in state["institutions"]:
        result["institution"] = dict(state["institutions"][actor])
    return result

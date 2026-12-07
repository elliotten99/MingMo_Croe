"""Regional accounts and autonomous event handlers for the shared World clock.

Quantities, standing market arrangements, calendar and transit times belong to
this synthetic fixture. Each asset is held by a resident account, the Ming
treasury, or a consignment. Observations never settle an event.
"""
from copy import deepcopy
from dataclasses import asdict
import json

from .contracts import DueEvent, integer
from . import native_parameters as policy
from .livelihood import migration_limit, migration_size, settlement
from .native_parameters import COURIER_DAYS, RELIEF_CAP, REPORT_DAYS, TEN_DAYS, TREASURY_FLOOR
from .regional_data import MING_TREASURY_SILVER, REGIONS, ROUTES, SEASON_PERCENT


TREASURY = "ming_treasury"


def initialize(world, shock, relief):
    if type(shock) is not bool or type(relief) is not bool:
        raise ValueError("regional scenario switches must be booleans")
    accounts = {}
    data_regions = world._content_pack["regions"] if world._content_pack else REGIONS
    routes = world._content_pack["routes"] if world._content_pack else ROUTES
    treasury_silver = world._content_pack["treasury_silver"] if world._content_pack else MING_TREASURY_SILVER
    for key, data in sorted(data_regions.items()):
        accounts[key] = dict(holder=f"residents:{key}", polity=data["polity"],
                             people=data["people"], grain=data["grain"], silver=data["silver"],
                             produced=0, consumed=0, last_yield=0, need=data["need_per_ten_days"],
                             shortfall=0, weather="seasonal", able_workers=data["people"])
    world.regional_state = dict(
        version=1, shock=shock, relief=relief, accounts=accounts,
        treasury=dict(id=TREASURY, seat="shuntian", polity=data_regions["shuntian"]["polity"],
                      silver=treasury_silver),
        market_priority=[[src, dst] for src, dst, _, _ in routes if (src, dst) not in world._blocked_routes],
        transfers={}, reports={}, refusals=[],
    )
    world._schedule("region_tick", "1", TEN_DAYS)


def _funds(state, holder):
    return state["treasury"] if holder == TREASURY else state["accounts"][holder]


def _book(world, key, kind, origin, destination, days, *, grain=0, silver=0, people=0,
          report=None, settles=None):
    state = world.regional_state
    if key in state["transfers"]:
        raise ValueError("duplicate consignment")
    due = world.day + days
    world._schedule("region_arrival", key, due)
    state["transfers"][key] = dict(kind=kind, origin=origin, destination=destination,
                                   departed=world.day, due=due, arrived=None, grain=grain,
                                   silver=silver, people=people, report=report, settles=settles)


def _dispatch(world, kind, origin, destination, days, *, grain=0, silver=0, people=0, report=None):
    """Debit goods/people at origin and reserve the buyer's payment on a trade."""
    state = world.regional_state
    source = _funds(state, origin)
    payer = _funds(state, destination) if kind == "trade" else source
    if grain > source.get("grain", 0) or people > source.get("people", 0) or silver > payer["silver"]:
        raise ValueError("insufficient custody")
    key = f"{kind}/{world.day}/{origin}/{destination}"
    _book(world, key, kind, origin, destination, days, grain=grain, silver=silver,
          people=people, report=report)
    if grain:
        source["grain"] -= grain
    if people:
        source["people"] -= people
    payer["silver"] -= silver


def _arrive(world, key):
    state = world.regional_state
    transfer = state["transfers"][key]
    src, dst = transfer["origin"], transfer["destination"]
    destination = _funds(state, dst)
    if transfer["grain"]:
        destination["grain"] += transfer["grain"]
    if transfer["people"]:
        destination["people"] += transfer["people"]
    if transfer["kind"] == "trade":
        # Custody moves once from the buyer's reserved silver into the return
        # consignment. The seller can spend it only after the courier arrives.
        routes = world._content_pack["routes"] if world._content_pack else ROUTES
        days = next(days for origin, target, _, days in routes if (origin, target) == (dst, src))
        _book(world, f"payment/{key}", "payment", dst, src, days,
              silver=transfer["silver"], settles=key)
    else:
        destination["silver"] += transfer["silver"]
    transfer["arrived"] = world.day


def _receive_report(world, key):
    state = world.regional_state
    report = state["reports"][key]
    treasury = state["treasury"]
    report["received"] = world.day
    available = max(0, treasury["silver"] - TREASURY_FLOOR)
    amount = min(RELIEF_CAP, report["shortfall"], available) if state["relief"] else 0
    report["grant"] = amount
    if amount:
        _dispatch(world, "relief", TREASURY, report["origin"], COURIER_DAYS,
                  silver=amount, report=key)


def _settle_residents(world, period):
    state = world.regional_state
    seasons = world._content_pack["season_percent"] if world._content_pack else SEASON_PERCENT
    data_regions = world._content_pack["regions"] if world._content_pack else REGIONS
    season = seasons[((period - 1) // policy.PERIODS_PER_MONTH) % len(seasons)]
    persistent_hunger = {}
    for key, account in state["accounts"].items():
        base = data_regions[key]
        drought = state["shock"] and key == "xian" and policy.LEGACY_DROUGHT_FIRST <= period <= policy.LEGACY_DROUGHT_LAST
        moisture = policy.LEGACY_DROUGHT_PERCENT if drought else 100
        work_capacity = 100
        local_season = season
        if world._kernel is not None:
            from .content_pack import stable_variation
            moisture = world._kernel.factor("yield_factor", key, world.day)
            work_capacity = world._kernel.factor("labor_factor", key, world.day)
            weather = stable_variation(world._content_pack["seed"], key, period, policy.WEATHER_PURPOSE,
                                       policy.WEATHER_MIN_PERCENT, policy.WEATHER_MAX_PERCENT)
            local_season = (season * weather + 50) // 100
        result = settlement(
            people=account["people"], base_people=base["people"],
            base_yield=base["yield_per_ten_days"], base_need=base["need_per_ten_days"],
            available=account["grain"], season_percent=local_season,
            shock_percent=moisture, previous_shortfall=account["shortfall"],
        )
        if work_capacity < 100:
            # Care changes available labour, not resident mouths. Use the same
            # production function with the actual reduced workforce.
            able = result["able_workers"] * work_capacity // 100
            produced = settlement(people=able, base_people=base["people"],
                                  base_yield=base["yield_per_ten_days"], base_need=0, available=0,
                                  season_percent=local_season, shock_percent=moisture,
                                  previous_shortfall=0)["produced"]
            consumed = min(result["need"], account["grain"] + produced)
            result.update(able_workers=able, produced=produced, consumed=consumed,
                          unmet=result["need"] - consumed)
        persistent_hunger[key] = min(account["shortfall"], result["unmet"])
        account["grain"] += result["produced"] - result["consumed"]
        account["produced"] += result["produced"]
        account["consumed"] += result["consumed"]
        account.update(last_yield=result["produced"], need=result["need"],
                       shortfall=result["unmet"], able_workers=result["able_workers"],
                       weather=("water_limited" if moisture < 100 else "seasonal")
                               if world._kernel is not None else ("drought" if drought else "seasonal"))
        if world._kernel is not None:
            account.update(weather_percent=weather, water_percent=moisture, labor_percent=work_capacity)
    return persistent_hunger


def _market_and_migration(world, hunger):
    state = world.regional_state
    accounts = state["accounts"]
    inbound = dict.fromkeys(accounts, 0)
    expected_people = dict.fromkeys(accounts, 0)
    for key, account in accounts.items():
        hunger[key] = min(hunger[key], migration_limit(account["people"]))
    data_regions = world._content_pack["regions"] if world._content_pack else REGIONS
    routes = world._content_pack["routes"] if world._content_pack else ROUTES
    room = {(src, dst): cap for src, dst, cap, days in routes if (src, dst) not in world._blocked_routes}
    for transfer in state["transfers"].values():
        if transfer["arrived"] is None and transfer["kind"] in ("trade", "migration"):
            route = (transfer["origin"], transfer["destination"])
            room[route] -= transfer["grain"] + transfer["people"]
            inbound[route[1]] += transfer["grain"]
            expected_people[route[1]] += transfer["people"]

    # The route list is the fixture's explicit within-period contract priority.
    # Routes are standing bilateral arrangements. A host offers limited places
    # from its own surplus, and the supplier sets its own reserve and quote.
    for src, dst, capacity, days in routes:
        if (src, dst) not in room:
            continue
        seller, buyer = accounts[src], accounts[dst]
        if seller["polity"] == buyer["polity"] and hunger[src]:
            spare_grain = max(0, buyer["grain"] - buyer["need"] * policy.HOST_FOOD_PERIODS)
            spare_people = spare_grain * data_regions[dst]["people"] // data_regions[dst]["need_per_ten_days"]
            free_places = max(0, spare_people - expected_people[dst])
            moving = migration_size(seller["people"], hunger[src], free_places, room[src, dst])
            if moving:
                _dispatch(world, "migration", src, dst, days, people=moving)
                hunger[src] -= moving
                room[src, dst] -= moving
                expected_people[dst] += moving
        wanted = max(0, policy.BUY_COVER_PERIODS * buyer["need"] - buyer["grain"] - inbound[dst])
        base = data_regions[src]
        hosting = (expected_people[src] * base["need_per_ten_days"] + base["people"] - 1) // base["people"]
        reserve = seller["need"] * base.get("sale_reserve_periods", policy.DEFAULT_SALE_RESERVE_PERIODS) + hosting
        offered = max(0, seller["grain"] - reserve)
        if wanted and not offered and seller["polity"] != buyer["polity"]:
            state["refusals"].append(dict(day=world.day, origin=src, destination=dst,
                                          kind="trade", reason="local_food_reserve", requested=wanted))
        below_price_line = seller["grain"] < policy.PRICE_STOCK_PERIODS * seller["need"]
        price = policy.LOW_STOCK_PRICE if below_price_line else policy.ABUNDANT_PRICE
        grain = min(offered, wanted, room[src, dst], buyer["silver"] // price)
        if grain and (dst, src) in room:
            _dispatch(world, "trade", src, dst, days, grain=grain, silver=grain * price)
            inbound[dst] += grain
            room[src, dst] -= grain
    return inbound


def _local_administration(world, period, inbound):
    state = world.regional_state
    for key, account in state["accounts"].items():
        if account["polity"] != state["treasury"]["polity"]:
            continue
        # Only a locality's own shortfall and its own booked arrivals enter its petition.
        gap = max(account["shortfall"], policy.REPORT_COVER_PERIODS * account["need"] - account["grain"] - inbound[key])
        if gap > 0:
            ref = f"report/{world.day}/{key}"
            due = world.day + REPORT_DAYS
            state["reports"][ref] = dict(origin=key, created=world.day, due=due,
                                         received=None, shortfall=gap, grant=None)
            world._schedule("region_report", ref, due)
        if period % policy.PERIODS_PER_MONTH == 0:
            # Remit only a small share of spendable private balances over a local floor.
            retained = max(policy.LOCAL_SILVER_FLOOR, account["need"] // policy.LOCAL_NEED_DIVISOR)
            taxable = max(0, account["silver"] - retained)
            levy = min(policy.REMIT_CAP, taxable // policy.REMIT_SURPLUS_DIVISOR)
            if levy:
                _dispatch(world, "remittance", key, TREASURY, COURIER_DAYS, silver=levy)


def handle_event(world, event):
    if event.kind == "region_arrival":
        _arrive(world, event.ref)
    elif event.kind == "region_report":
        _receive_report(world, event.ref)
    elif event.kind == "region_tick":
        period = int(event.ref)
        hunger = _settle_residents(world, period)
        inbound = _market_and_migration(world, hunger)
        _local_administration(world, period, inbound)
        world._schedule("region_tick", str(period + 1), world.day + TEN_DAYS)
    else:
        raise ValueError("unknown regional event")


def view(world, actor):
    """Return facts available to the local holder or the separate authority."""
    state = world.regional_state
    result = dict(day=world.day)
    if actor != TREASURY and actor not in state["accounts"]:
        return result
    reports = {}
    for key, report in state["reports"].items():
        if actor == TREASURY and report["received"] is not None:
            reports[key] = dict(report)
        elif actor == report["origin"]:
            reports[key] = {field: report[field] for field in ("origin", "created", "shortfall")}
    transfers = {}
    for key, transfer in state["transfers"].items():
        outgoing = transfer["origin"] == actor
        incoming = transfer["destination"] == actor
        if outgoing or (incoming and (transfer["arrived"] is not None or transfer["kind"] == "trade")):
            record = dict(transfer)
            if outgoing:
                del record["arrived"]  # A departing courier does not certify remote receipt.
            transfers[key] = record
    refusals = [dict(r) for r in state["refusals"] if actor == r["origin"]]
    result["region"] = dict(account=dict(_funds(state, actor)), reports=reports,
                            transfers=transfers, refusals=refusals)
    return result


def conservation(world):
    state = world.regional_state
    accounts = state["accounts"].values()
    in_transit = [t for t in state["transfers"].values() if t["arrived"] is None]
    return dict(grain=sum(a["grain"] for a in accounts) + sum(t["grain"] for t in in_transit),
                silver=state["treasury"]["silver"] + sum(a["silver"] for a in accounts)
                       + sum(t["silver"] for t in in_transit),
                people=sum(a["people"] for a in accounts) + sum(t["people"] for t in in_transit),
                produced=sum(a["produced"] for a in accounts), consumed=sum(a["consumed"] for a in accounts))


def snapshot(world):
    return dict(schema=3, day=world.day, regional_state=deepcopy(world.regional_state),
                events=[asdict(world.events[k]) for k in sorted(world.events)],
                processed=sorted(world.processed))


def restore(world_type, data):
    """Reconcile an autonomous fixture with its deterministic history before loading it."""
    if set(data) != {"schema", "day", "regional_state", "events", "processed"}:
        raise ValueError("invalid regional checkpoint fields")
    integer(data["day"])
    if (type(data["processed"]) is not list or data["day"] // TEN_DAYS > len(data["processed"])
            or type(data["regional_state"]) is not dict or not {"shock", "relief"} <= data["regional_state"].keys()):
        raise ValueError("missing regional history")
    replay = world_type.regional_world(shock=data["regional_state"]["shock"], relief=data["regional_state"]["relief"])
    replay.advance_to(data["day"])
    # Compare typed JSON as well: True, 1 and 1.0 are distinct financial entries.
    if json.dumps(data, sort_keys=True, allow_nan=False) != json.dumps(replay.snapshot(), sort_keys=True):
        raise ValueError("regional balances, custody, messages or event history disagree")
    restored = world_type({}, day=data["day"], regional_state=deepcopy(data["regional_state"]))
    restored.events = {row["id"]: DueEvent(**row) for row in data["events"]}
    restored.processed = set(data["processed"])
    return restored

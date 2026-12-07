"""Pure monthly hydrology, crop exposure and resident livelihood calculations.

All quantities and rates are synthetic content. Only World may commit the
returned births, deaths and food quantities. Environmental state holds physical
water, crop/shortage memory and fractional remainders; it never holds a second
population, grain or silver balance. Births/deaths occur at the period end;
food need and available work use the opening residents.
"""
from copy import deepcopy
from hashlib import sha256
import json

from .content_pack import stable_variation
from .contracts import integer


SCHEMA = "macro-environment/2"
BP = 10000
POLICY_DEFAULTS = dict(max_hunger_labor_loss_bp=5000, birth_rate_bp=5,
                       base_death_rate_bp=3, hunger_death_rate_bp=50,
                       weather_variation_bp=500)
REGION_FIELDS = ("people", "basin", "yield_per_month", "need_per_month", "water_need",
                 "soil_capacity", "opening_soil_water", "soil_evaporation_bp",
                 "yield_by_month_bp", "harvest_months", "growing_months")
BASIN_FIELDS = ("opening_water", "storage_capacity", "recharge_by_month", "evaporation_bp",
                "release_capacity", "downstream", "downstream_capacity")


def _json(value):
    return json.dumps(value, sort_keys=True, separators=(",", ":"), allow_nan=False)


def _policy(content):
    supplied = content.get("nature_policy", {})
    if type(supplied) is not dict or not supplied.keys() <= POLICY_DEFAULTS.keys():
        raise ValueError("unknown nature policy")
    result = {**POLICY_DEFAULTS, **supplied}
    for value in result.values():
        integer(value)
        if value > BP:
            raise ValueError("nature rates must be bounded basis points")
    return result


def _month_list(values, name):
    if (type(values) is not list or len(set(values)) != len(values)
            or any(type(v) is not int or not 1 <= v <= 12 for v in values)):
        raise ValueError(f"invalid {name} calendar")


def _validate_content(content):
    if (type(content) is not dict or type(content.get("regions")) is not dict
            or not content["regions"] or type(content.get("basins")) is not dict or not content["basins"]):
        raise ValueError("environment needs regions and named basins")
    integer(content.get("start_year"), 1)
    integer(content.get("start_month"), 1)
    if content["start_month"] > 12:
        raise ValueError("invalid opening calendar month")
    for key, region in content["regions"].items():
        if type(key) is not str or not key or type(region) is not dict or not set(REGION_FIELDS) <= region.keys():
            raise ValueError("missing regional environmental configuration")
        integer(region["people"], 1)
        for field in ("yield_per_month", "need_per_month", "water_need", "soil_capacity", "opening_soil_water"):
            integer(region[field])
        if region["basin"] not in content["basins"] or region["opening_soil_water"] > region["soil_capacity"]:
            raise ValueError("orphan basin or excessive opening soil water")
        integer(region["soil_evaporation_bp"])
        if region["soil_evaporation_bp"] > BP:
            raise ValueError("soil evaporation is not a valid rate")
        for field in ("growing_months", "harvest_months"):
            _month_list(region[field], field)
        values = region["yield_by_month_bp"]
        if type(values) is not list or len(values) != 12:
            raise ValueError("monthly yield profile needs twelve entries")
        for value in values:
            integer(value)
    for key, basin in content["basins"].items():
        if type(key) is not str or not key or type(basin) is not dict or not set(BASIN_FIELDS) <= basin.keys():
            raise ValueError("missing basin configuration")
        for field in BASIN_FIELDS:
            if field not in ("downstream", "recharge_by_month"):
                integer(basin[field])
        if basin["opening_water"] > basin["storage_capacity"] or basin["evaporation_bp"] > BP:
            raise ValueError("invalid basin opening or evaporation")
        if basin["downstream"] is not None and (basin["downstream"] not in content["basins"] or basin["downstream"] == key):
            raise ValueError("orphan downstream water route")
        values = basin["recharge_by_month"]
        if type(values) is not list or len(values) != 12:
            raise ValueError("monthly basin recharge needs twelve entries")
        for value in values:
            integer(value)
    for key in content["basins"]:
        seen, cursor = set(), key
        while cursor is not None:
            if cursor in seen:
                raise ValueError("water routes contain a cycle")
            seen.add(cursor)
            cursor = content["basins"][cursor]["downstream"]
    _policy(content)


def _content_key(content):
    fields = dict(regions={key: {f: value[f] for f in REGION_FIELDS} for key, value in content["regions"].items()},
                  basins={key: {f: value[f] for f in BASIN_FIELDS} for key, value in content["basins"].items()},
                  policy=_policy(content), start_year=content["start_year"], start_month=content["start_month"])
    return sha256(_json(fields).encode()).hexdigest()


def _water_total(state):
    return (sum(item["water"] for item in state["basins"].values())
            + sum(item["soil_water"] for item in state["regions"].values())
            + sum(item["amount"] for item in state["pending_flows"]))


def initial_state(content):
    """Create water stocks and zeroed exposure/remainders from explicit content."""
    _validate_content(content)
    state = dict(schema=SCHEMA, content_key=_content_key(content), last_month=0,
                 basins={}, regions={}, pending_flows=[], ledger={},
                 water_totals=dict(initial_water=0, recharge=0, evaporation=0, pressure_loss=0, crop_use=0, spill=0))
    for key, basin in sorted(content["basins"].items()):
        state["basins"][key] = dict(water=basin["opening_water"], evaporation_remainder=0,
                                     pressure_remainder=0, recharge_remainder=0)
    for key, region in sorted(content["regions"].items()):
        state["regions"][key] = dict(soil_water=region["opening_soil_water"], soil_evaporation_remainder=0,
            pressure_remainder=0, crop_cycle=0, crop_started_month=1, last_harvest_month=0,
            crop_opening_soil=region["opening_soil_water"], crop_prior_exposure="unknown_at_opening",
            crop_water_sum=0, crop_water_need=0, crop_months=0,
            production_remainder=0, need_remainder=0, birth_remainder=0, death_remainder=0,
            hunger_shortfall=0, previous_need=0, last_month=0, water_need=0, water_used=0,
            water_percent=100, production=0, able_workers=region["people"])
    state["water_totals"]["initial_water"] = _water_total(state)
    return state


def _rate(amount, bp, remainder):
    return divmod(amount * bp + remainder, BP)


def _modifiers(modifiers, month, content):
    if type(modifiers) is not list:
        raise ValueError("environmental modifiers must be a list")
    unique = {}
    for item in modifiers:
        required = {"target", "channel", "value", "start_month", "end_month", "source"}
        if type(item) is not dict or not required <= item.keys():
            raise ValueError("incomplete physical modifier")
        if item["channel"] != "water_loss_bp":
            continue  # Other channels are owned by their registered domains.
        if item["target"] not in content["regions"] and item["target"] not in content["basins"]:
            raise ValueError("physical modifier has no region or basin")
        if type(item["source"]) is not str or not item["source"]:
            raise ValueError("physical modifier requires a stable source")
        integer(item["value"])
        integer(item["start_month"], 1)
        integer(item["end_month"], item["start_month"])
        if item["value"] > BP:
            raise ValueError("physical loss exceeds available water")
        body = {f: item[f] for f in required}
        key = (item["source"], item["target"], item["channel"])
        if key in unique and unique[key] != body:
            raise ValueError("conflicting physical modifier identity")
        unique[key] = body
    return [item for _, item in sorted(unique.items()) if item["start_month"] <= month <= item["end_month"]]


def _allocate(available, requested):
    total = sum(requested.values())
    if total == 0:
        return dict.fromkeys(requested, 0)
    volume = min(available, total)
    result = {key: volume * need // total for key, need in requested.items()}
    remainder = volume - sum(result.values())
    for key in sorted(result):
        if remainder and result[key] < requested[key]:
            result[key] += 1
            remainder -= 1
    return result


def _validate_state(state, content):
    if (type(state) is not dict or state.get("schema") != SCHEMA
            or state.get("content_key") != _content_key(content)):
        raise ValueError("environment state/version does not match content")
    integer(state.get("last_month"))
    if (type(state.get("basins")) is not dict or state["basins"].keys() != content["basins"].keys()
            or type(state.get("regions")) is not dict or state["regions"].keys() != content["regions"].keys()
            or type(state.get("pending_flows")) is not list or type(state.get("ledger")) is not dict):
        raise ValueError("environment contains missing physical holders")
    for bid, row in state["basins"].items():
        if type(row) is not dict:
            raise ValueError("invalid basin state")
        integer(row.get("water"))
        if row["water"] > content["basins"][bid]["storage_capacity"]:
            raise ValueError("basin exceeds physical storage")
        for field in ("evaporation_remainder", "pressure_remainder", "recharge_remainder"):
            integer(row.get(field))
            if row[field] >= BP:
                raise ValueError("invalid water fractional remainder")
    for rid, row in state["regions"].items():
        if type(row) is not dict:
            raise ValueError("invalid soil state")
        for field in ("soil_water", "soil_evaporation_remainder", "pressure_remainder",
                      "crop_water_sum", "crop_water_need", "crop_months", "crop_started_month",
                      "last_harvest_month", "crop_opening_soil", "production_remainder",
                      "need_remainder", "birth_remainder", "death_remainder", "hunger_shortfall",
                      "previous_need", "last_month", "water_need", "water_used", "water_percent",
                      "production", "able_workers"):
            integer(row.get(field))
        integer(row.get("crop_cycle"))
        if row.get("crop_prior_exposure") not in ("unknown_at_opening", "after_observed_harvest"):
            raise ValueError("invalid crop observation boundary")
        if (row["soil_water"] > content["regions"][rid]["soil_capacity"]
                or row["last_month"] != state["last_month"] or row["water_percent"] > 100
                or row["crop_water_sum"] > row["crop_water_need"]):
            raise ValueError("invalid regional physical memory")
        limits = {"soil_evaporation_remainder": BP, "pressure_remainder": BP,
                  "production_remainder": content["regions"][rid]["people"]*BP*BP,
                  "need_remainder": content["regions"][rid]["people"],
                  "birth_remainder": BP*BP, "death_remainder": BP*BP}
        if any(row[field] >= limit for field, limit in limits.items()):
            raise ValueError("invalid regional fractional remainder")
    flow_ids = set()
    for flow in state["pending_flows"]:
        if type(flow) is not dict or not {"id", "origin", "destination", "amount", "departed_month", "due_month"} <= flow.keys():
            raise ValueError("incomplete physical river flow")
        origin = flow["origin"]
        if (origin not in content["basins"] or flow["destination"] != content["basins"][origin]["downstream"]
                or flow["id"] != f"{origin}/{flow['departed_month']}" or flow["id"] in flow_ids):
            raise ValueError("orphan or duplicate physical river flow")
        integer(flow["amount"], 1)
        integer(flow["departed_month"], 1)
        if (flow["departed_month"] != state["last_month"]
                or flow["due_month"] != state["last_month"]+1
                or flow["amount"] > content["basins"][origin]["downstream_capacity"]):
            raise ValueError("river flow does not match its physical departure")
        flow_ids.add(flow["id"])
    totals = state.get("water_totals")
    if type(totals) is not dict:
        raise ValueError("missing cumulative water audit")
    for field in ("initial_water", "recharge", "evaporation", "pressure_loss", "crop_use", "spill"):
        integer(totals.get(field))
    if totals["initial_water"]+totals["recharge"] != _water_total(state)+sum(totals[f] for f in ("evaporation", "pressure_loss", "crop_use", "spill")):
        raise ValueError("saved physical water is not conserved")


def plan_month(*, month, day, year, month_of_year, seed, content, state, accounts, modifiers, options):
    """Plan one consecutive global month without mutating any supplied object.

    Positive water_loss_bp destroys only held water at the named target. Region
    effects act once on that region's soil/delivered water; basin effects act on
    that basin. No second shock multiplier is applied to food production.
    """
    _validate_content(content)
    integer(month, 1)
    integer(day)
    integer(year, 1)
    integer(month_of_year, 1)
    integer(seed)
    _validate_state(state, content)
    if month != state["last_month"] + 1:
        raise ValueError("environment month is not consecutive")
    offset = content["start_month"] - 1 + month - 1
    if year != content["start_year"] + offset // 12 or month_of_year != offset % 12 + 1:
        raise ValueError("environment calendar is not the authoritative world month")
    if type(options) is not dict or type(accounts) is not dict or accounts.keys() != content["regions"].keys():
        raise ValueError("environment requires the complete opening account snapshot")
    for account in accounts.values():
        if type(account) is not dict or not {"people", "grain"} <= account.keys():
            raise ValueError("resident account lacks people or grain")
        integer(account["people"])
        integer(account["grain"])
    active = _modifiers(modifiers, month, content)
    policy, next_state = _policy(content), deepcopy(state)
    facts, settlements = [], {}
    budget = dict(opening_water=_water_total(state), recharge=0, evaporation=0,
                  pressure_loss=0, crop_use=0, spill=0, closing_water=0)
    basin_ledger = {bid: dict(opening_water=row["water"], incoming=0)
                    for bid, row in state["basins"].items()}
    region_ledger = {rid: dict(opening_soil=row["soil_water"], irrigation=0)
                     for rid, row in state["regions"].items()}
    pending = []
    for flow in next_state["pending_flows"]:
        if flow["due_month"] <= month:
            next_state["basins"][flow["destination"]]["water"] += flow["amount"]
            basin_ledger[flow["destination"]]["incoming"] += flow["amount"]
            facts.append(dict(kind="basin_water_arrived", month=month, day=day, **flow))
        else:
            pending.append(flow)
    next_state["pending_flows"] = pending
    soil_demand = {}
    for rid, cfg in sorted(content["regions"].items()):
        region = next_state["regions"][rid]
        evaporated, region["soil_evaporation_remainder"] = _rate(
            region["soil_water"], cfg["soil_evaporation_bp"], region["soil_evaporation_remainder"])
        region["soil_water"] -= evaporated
        budget["evaporation"] += evaporated
        region_ledger[rid]["evaporation"] = evaporated
        need = cfg["water_need"] if month_of_year in cfg["growing_months"] else 0
        region["water_need"] = need
        soil_demand[rid] = need + cfg["soil_capacity"] - region["soil_water"]
    for bid, cfg in sorted(content["basins"].items()):
        basin = next_state["basins"][bid]
        opening = basin["water"]
        variation = stable_variation(seed, bid, month, "macro-basin-recharge", -policy["weather_variation_bp"], policy["weather_variation_bp"])
        recharge, basin["recharge_remainder"] = _rate(cfg["recharge_by_month"][month_of_year-1], BP+variation, basin["recharge_remainder"])
        basin["water"] += recharge
        budget["recharge"] += recharge
        sources = [m for m in active if m["target"] == bid]
        pressure, basin["pressure_remainder"] = _rate(basin["water"], min(BP, sum(m["value"] for m in sources)), basin["pressure_remainder"])
        basin["water"] -= pressure
        budget["pressure_loss"] += pressure
        evaporated, basin["evaporation_remainder"] = _rate(basin["water"], cfg["evaporation_bp"], basin["evaporation_remainder"])
        basin["water"] -= evaporated
        budget["evaporation"] += evaporated
        requested = {rid: soil_demand[rid] for rid, r in sorted(content["regions"].items()) if r["basin"] == bid}
        allocated = _allocate(min(basin["water"], cfg["release_capacity"]), requested)
        basin["water"] -= sum(allocated.values())
        for rid, amount in allocated.items():
            next_state["regions"][rid]["soil_water"] += amount
            region_ledger[rid]["irrigation"] += amount
        outflow = min(basin["water"], cfg["downstream_capacity"]) if cfg["downstream"] is not None else 0
        if outflow:
            basin["water"] -= outflow
            flow = dict(id=f"{bid}/{month}", origin=bid, destination=cfg["downstream"], amount=outflow,
                        departed_month=month, due_month=month+1)
            next_state["pending_flows"].append(flow)
            facts.append(dict(kind="basin_water_departed", month=month, day=day, **flow))
        spill = max(0, basin["water"] - cfg["storage_capacity"])
        basin["water"] -= spill
        budget["spill"] += spill
        basin_ledger[bid].update(recharge=recharge, pressure_loss=pressure, evaporation=evaporated,
                                 irrigation=sum(allocated.values()), outflow=outflow, spill=spill,
                                 closing_water=basin["water"])
        facts.append(dict(kind="basin_water_settled", month=month, day=day, basin=bid,
                          opening=opening, recharge=recharge, pressure_loss=pressure, evaporation=evaporated,
                          to_soil=sum(allocated.values()), outflow=outflow, spill=spill,
                          closing=basin["water"], sources=[m["source"] for m in sources]))
    for rid, cfg in sorted(content["regions"].items()):
        region, opening = next_state["regions"][rid], accounts[rid]
        sources = [m for m in active if m["target"] == rid]
        pressure, region["pressure_remainder"] = _rate(region["soil_water"], min(BP, sum(m["value"] for m in sources)), region["pressure_remainder"])
        region["soil_water"] -= pressure
        budget["pressure_loss"] += pressure
        used = min(region["soil_water"], region["water_need"])
        region["soil_water"] -= used
        budget["crop_use"] += used
        # A crop retains every observed growing-month exposure until its actual
        # harvest. The next period starts the following crop; civil quarters do
        # not erase a July drought before an October harvest. Opening prehistory
        # is explicitly unknown rather than synthesized as fully watered.
        if month > 1 and region["last_harvest_month"] == month-1:
            region.update(crop_cycle=region["crop_cycle"]+1, crop_started_month=month,
                          crop_opening_soil=region_ledger[rid]["opening_soil"],
                          crop_prior_exposure="after_observed_harvest",
                          crop_water_sum=0, crop_water_need=0, crop_months=0)
        if month_of_year in cfg["growing_months"]:
            region["crop_water_sum"] += used
            region["crop_water_need"] += region["water_need"]
            region["crop_months"] += 1
        water_bp = region["crop_water_sum"]*BP//region["crop_water_need"] if region["crop_water_need"] else BP
        previous_ratio = min(BP, region["hunger_shortfall"]*BP//max(1, region["previous_need"]))
        lost = (opening["people"] * previous_ratio * policy["max_hunger_labor_loss_bp"] + BP*BP-1)//(BP*BP)
        workers = max(0, opening["people"] - lost)
        produced = 0
        harvest = month_of_year in cfg["harvest_months"]
        if harvest:
            region["last_harvest_month"] = month
            numerator = cfg["yield_per_month"] * workers * cfg["yield_by_month_bp"][month_of_year-1] * water_bp
            produced, region["production_remainder"] = divmod(numerator + region["production_remainder"], cfg["people"]*BP*BP)
        need, region["need_remainder"] = divmod(cfg["need_per_month"]*opening["people"] + region["need_remainder"], cfg["people"])
        consumed = min(need, opening["grain"] + produced)
        unmet = need - consumed
        current_ratio = min(BP, unmet*BP//max(1, need))
        births, region["birth_remainder"] = divmod(opening["people"]*policy["birth_rate_bp"]*(BP-previous_ratio) + region["birth_remainder"], BP*BP)
        deaths, region["death_remainder"] = divmod(opening["people"]*(policy["base_death_rate_bp"]*BP + policy["hunger_death_rate_bp"]*current_ratio) + region["death_remainder"], BP*BP)
        deaths = min(opening["people"]+births, deaths)
        closing_people = opening["people"] + births - deaths
        pressure_people = (closing_people*min(previous_ratio, current_ratio) + BP-1)//BP
        result = dict(produced=produced, consumed=consumed, births=births, deaths=deaths,
                      need=need, able_workers=workers, migration_pressure=min(closing_people, pressure_people),
                      water_percent=used*100//region["water_need"] if region["water_need"] else 100)
        settlements[rid] = result
        region.update(last_month=month, water_used=used, water_percent=result["water_percent"],
                      production=produced, able_workers=workers, hunger_shortfall=unmet, previous_need=need)
        if not 0 <= region["soil_water"] <= cfg["soil_capacity"]:
            raise ValueError("soil water exceeds physical storage")
        region_ledger[rid].update(pressure_loss=pressure, crop_use=used, closing_soil=region["soil_water"])
        facts.append(dict(kind="region_environment_settled", month=month, day=day, region=rid,
                          water_need=region["water_need"], water_used=used, pressure_loss=pressure,
                          harvest=harvest, crop_started_month=region["crop_started_month"],
                          crop_opening_soil=region["crop_opening_soil"],
                          crop_water_need=region["crop_water_need"], crop_water_used=region["crop_water_sum"],
                          sources=[m["source"] for m in sources], **result))
    budget["closing_water"] = _water_total(next_state)
    if budget["opening_water"] + budget["recharge"] != budget["closing_water"] + sum(budget[k] for k in ("evaporation", "pressure_loss", "crop_use", "spill")):
        raise ValueError("physical water settlement is not conserved")
    budget.update(basins=basin_ledger, regions=region_ledger)
    next_state["last_month"] = month
    next_state["ledger"][str(month)] = budget
    for field in ("recharge", "evaporation", "pressure_loss", "crop_use", "spill"):
        next_state["water_totals"][field] += budget[field]
    return dict(state=next_state, regions=settlements, facts=facts)

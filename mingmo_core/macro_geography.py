"""Versioned, low-resolution opening data. All accounting units are synthetic."""
from copy import deepcopy
from hashlib import sha256
import json


# Disjoint holders: each row owns exactly its own population, grain and cash.
# ID, display, catchment, people, stores, cash, annual-average yield, monthly need, calendar.
REGIONS = (
    ("suzhou", "苏州府", "taihu", 230, 217, 101, 66, 50, "delta"),
    ("songjiang", "松江府", "taihu", 205, 171, 105, 42, 45, "delta"),
    ("nanjing", "南京及南直隶其余南部", "lower_yangzi", 298, 230, 140, 80, 63, "delta"),
    ("jianghuai", "江淮运道腹地", "huai_lower", 276, 287, 66, 104, 58, "mixed"),
    ("xian", "西安府", "wei", 188, 119, 67, 32, 43, "north"),
    ("shaanxi_frontier", "陕西其余及西北边区", "upper_yellow", 174, 77, 39, 33, 37, "north"),
    ("central_plains", "中原河南", "middle_yellow", 282, 127, 71, 66, 60, "mixed"),
    ("shuntian", "顺天府", "hai", 248, 71, 144, 35, 54, "north"),
    ("north_china", "其余北直隶及山东", "lower_yellow", 310, 226, 82, 92, 68, "mixed"),
    ("shanxi", "山西", "fen", 173, 118, 54, 46, 37, "north"),
    ("liaodong", "辽东边镇走廊", "liao", 161, 57, 55, 23, 36, "north"),
    ("later_jin", "辽东东北腹地", "liao", 209, 172, 81, 64, 46, "north"),
    ("southeast", "浙江福建", "coast", 224, 166, 130, 58, 48, "south"),
    ("middle_yangtze", "湖广江西", "middle_yangzi", 340, 270, 72, 113, 72, "south"),
    ("sichuan", "四川", "upper_yangzi", 278, 226, 65, 92, 58, "south"),
    ("southwest", "云南贵州", "southwest", 158, 116, 43, 41, 35, "south"),
    ("lingnan", "两广", "pearl", 223, 192, 77, 64, 48, "south"),
    ("steppe", "北方草原诸部汇总", "steppe", 113, 95, 48, 26, 25, "north"),
    ("joseon", "朝鲜", "peninsula", 205, 179, 74, 58, 45, "mixed"),
)
# Undirected geographic links. Each direction has an explicit route identity.
LINKS = (
    ("suzhou","songjiang",29,2), ("suzhou","nanjing",31,3),
    ("songjiang","southeast",23,4), ("songjiang","jianghuai",20,5),
    ("suzhou","jianghuai",30,4), ("nanjing","jianghuai",32,3),
    ("nanjing","middle_yangtze",27,7), ("jianghuai","north_china",33,9),
    ("jianghuai","shuntian",25,12), ("jianghuai","central_plains",26,6),
    ("north_china","shuntian",26,4), ("north_china","central_plains",20,6),
    ("xian","central_plains",17,8), ("xian","shaanxi_frontier",13,5),
    ("shaanxi_frontier","shanxi",12,6), ("shanxi","central_plains",16,5),
    ("shanxi","shuntian",13,7), ("shanxi","steppe",10,7),
    ("shuntian","liaodong",15,9), ("shuntian","steppe",11,7),
    ("liaodong","later_jin",16,5), ("liaodong","joseon",11,8),
    ("later_jin","joseon",16,7), ("later_jin","steppe",12,7),
    ("middle_yangtze","central_plains",20,6), ("middle_yangtze","sichuan",19,10),
    ("middle_yangtze","southeast",24,7), ("middle_yangtze","lingnan",15,9),
    ("sichuan","xian",10,12), ("sichuan","southwest",11,9),
    ("southwest","lingnan",12,10), ("lingnan","southeast",18,7),
)
DOWNSTREAM = {"upper_yellow":"middle_yellow", "wei":"middle_yellow", "fen":"middle_yellow",
              "middle_yellow":"lower_yellow", "upper_yangzi":"middle_yangzi",
              "middle_yangzi":"lower_yangzi", "taihu":"lower_yangzi"}
HARVEST = {"delta":(5,10), "mixed":(6,9), "north":(6,10), "south":(4,7,11)}
GROWING = {"delta":(2,3,4,5,6,7,8,9,10), "mixed":(2,3,4,5,6,7,8,9),
           "north":(3,4,5,6,7,8,9,10), "south":tuple(range(1,12))}
SEASON = (75,73,84,95,108,119,130,127,109,94,80,76)
FOCAL = {"suzhou","songjiang","xian","shuntian","liaodong","central_plains","shaanxi_frontier"}
SOURCES = {
    "jianghuai_drought":{"kind":"reconstruction", "scope":"eastern China, 1640–41; no simulated magnitude",
                         "url":"https://cp.copernicus.org/articles/20/2287/2024/"},
    "beijing_transition":{"kind":"museum_chronology", "scope":"Beijing, 1644; dated comparison only",
                          "url":"https://www.dpm.org.cn/court/event/159873.html"},
    "southern_court":{"kind":"museum_chronology","scope":"Nanjing, 1644; institutional presence",
                      "url":"https://www.dpm.org.cn/court/event/159031.html"},
    "northwest":{"kind":"museum_study","scope":"northwestern coalition and Dashun; no fiscal quantities",
                 "url":"https://www.dpm.org.cn/research_talk/252316.html"},
    "crop_water":{"kind":"agricultural_text","scope":"local farm practice; does not calibrate catchments",
                  "url":"https://upload.wikimedia.org/wikipedia/commons/7/7f/NLC511-023031404036407-36514_%E8%BE%B2%E8%AA%AA.pdf#page=26"},
    "remittance":{"kind":"period_memorial","scope":"a specific official transport case, 1629; no network capacities",
                  "url":"https://www.shidianguji.com/book/CADAL02082992/chapter/1lanufgv65fl5"},
}


def _polities(year):
    late = year == 1644
    items = [
        ("ming", "明廷", "shuntian", 0 if late else 104, not late, None),
        ("later_jin", "后金" if year < 1636 else "清", "shuntian" if late else "later_jin", 86, True, None),
        ("northwest", "大顺" if late else "西北结社", "xian" if late else "shaanxi_frontier",
         0 if year == 1627 else 74, year > 1627, None),
        ("southern_court","南京明廷", "nanjing", 65 if late else 0, late, "ming"),
        ("joseon","朝鲜","joseon",63,True,None),
        ("steppe","草原诸部（合成汇总）","steppe",58,True,None),
    ]
    # Synthetic fiscal room, decision persistence and public purposes differ by institution.
    fields = ("reserve","aid_ceiling","partners","home_grant","challenger_grant","priority","persistence")
    policy = {
        "ming":(12,8,3,3,3,"hold_districts",2), "later_jin":(9,9,2,3,5,"seek_commissions",1),
        "northwest":(5,8,2,2,5,"seek_commissions",1), "southern_court":(8,7,2,3,4,"keep_partners",2),
        "joseon":(18,5,2,3,3,"keep_partners",3), "steppe":(7,6,2,2,4,"keep_partners",1),
    }
    return {pid:dict(label=label, seat=seat, treasury_silver=cash, active=active,
                     civil_policy=dict(zip(fields,policy[pid])),
                     predecessor=prior) for pid,label,seat,cash,active,prior in items}


def _authority(rid, year):
    own = rid if rid in {"later_jin","steppe","joseon"} else "ming"
    controller = own
    if rid == "shaanxi_frontier" and year > 1627:
        controller = "northwest"
    if year == 1644 and own == "ming":
        controller = ("northwest" if rid in {"shaanxi_frontier","xian"} else
                      "later_jin" if rid in {"shuntian","north_china","liaodong","shanxi"} else
                      "southern_court")
    contested = {"xian":("northwest",), "shaanxi_frontier":("northwest",),
                 "central_plains":("northwest",), "shanxi":("northwest","steppe"),
                 "north_china":("later_jin",), "shuntian":("later_jin",),
                 "liaodong":("later_jin",), "later_jin":("ming",)}
    claims = sorted({own,controller,*contested.get(rid,())})
    return own, controller, claims


def _basins(regions):
    basins = {}
    for bid in sorted({r["basin"] for r in regions.values()}):
        use = sum(r["water_need"] for r in regions.values() if r["basin"] == bid)
        basins[bid] = dict(opening_water=use*3,storage_capacity=use*6,
                           recharge_by_month=[max(1,use*n//88) for n in SEASON],
                           evaporation_bp=300,release_capacity=use*2,
                           downstream=DOWNSTREAM.get(bid),downstream_capacity=max(1,use//6))
    return basins


def validate_opening(pack):
    regions, polities = pack["regions"], pack["polities"]
    for rid,r in regions.items():
        if r["basin"] not in pack["basins"] or not all(p in polities for p in r["authority_contacts"]):
            raise ValueError(f"unknown jurisdiction or basin: {rid}")
        if not all(r[name] >= 0 for name in ("grain","silver","people","yield_per_month")):
            raise ValueError(f"negative opening: {rid}")
        if r["need_per_month"] <= 0 or not r["harvest_months"] or len(r["yield_by_month_bp"]) != 12:
            raise ValueError(f"incomplete crop opening: {rid}")
    route_ids = set()
    neighbors = {rid:set() for rid in regions}
    for route in pack["routes"]:
        a,b = route["origin"],route["destination"]
        if a not in regions or b not in regions or a == b or route["id"] in route_ids:
            raise ValueError("invalid or duplicate route")
        if min(route["capacity"],route["travel_days"]) <= 0:
            raise ValueError("invalid route capacity or travel time")
        neighbors[a].add(b)
        route_ids.add(route["id"])
    reached = set()
    todo = [next(iter(regions))]
    while todo:
        r = todo.pop()
        if r not in reached:
            reached.add(r)
            todo.extend(neighbors[r] - reached)
    if reached != set(regions) or any(p["seat"] not in regions for p in polities.values()):
        raise ValueError("isolated region or unknown seat")
    for bid, row in pack["basins"].items():
        if row["downstream"] and row["downstream"] not in pack["basins"]:
            raise ValueError(f"unknown downstream basin for {bid}")


def opening_pack(seed=0, start_year=1640, profile="standard"):
    from .macro_history import DEFAULT_TEMPLATES

    if type(start_year) is not int or not 1627 <= start_year <= 1644:
        raise ValueError("opening year must be in 1627..1644")
    if type(seed) is not int:
        raise ValueError("integer seed required")
    if profile not in ("standard","jianghuai_limited_water"):
        raise ValueError("unknown opening profile")
    regions, routes = {}, []
    for a,b,capacity,days in LINKS:
        for origin,destination in ((a,b),(b,a)):
            routes.append(dict(id=f"{origin}>{destination}",origin=origin,destination=destination,
                               capacity=capacity,travel_days=days, corridor=":".join(sorted((a,b)))))
    for rid,label,basin,people,grain,silver,average_yield,need,calendar in REGIONS:
        own,control,claims = _authority(rid,start_year)
        water = 12 + people//18
        harvest = HARVEST[calendar]
        # These contrasting arrangements are sensitivity parameters, not a census of local customs.
        kin_first = rid in {"songjiang","jianghuai","shaanxi_frontier","middle_yangtze","southwest","lingnan","steppe","joseon"}
        social = dict(dependent_share_bp=2500 if kin_first else 2300, care_need_bp=150 if kin_first else 120,
                      care_slots=max(2,people//65), care_labor_per_slot=1, training_slots=max(2,people//60),
                      training_months=3 if calendar in ("delta","south") else 4, students_per_teacher=4,
                      initial_qualified_bp=1200 if kin_first else 1500, qualified_yield_bonus_bp=1000,
                      custom_priority="care_first" if kin_first else "training_first")
        regions[rid] = dict(social_profile=social,label=label,polity=control,legal_polity=own,controller=control,
                            claimants=claims,authority_contacts=claims,
                            market_contacts=sorted(r["destination"] for r in routes if r["origin"] == rid),
                            basin=basin,area_class="design_focus" if rid in FOCAL else "coarse_background",
                            people=people,grain=grain,silver=silver,need_per_month=need,
                            yield_per_month=average_yield*12//len(harvest),water_need=water,
                            soil_capacity=water*2,opening_soil_water=water,soil_evaporation_bp=300,
                            yield_by_month_bp=[10000 if m in harvest else 0 for m in range(1,13)],
                            growing_months=list(GROWING[calendar]),harvest_months=list(harvest),
                            crop_cycle_months=3,sale_reserve_months=2)
    pack = dict(seed=seed,start_year=start_year,start_month=12 if start_year==1644 else 1,
                regions=regions,polities=_polities(start_year),routes=routes,basins=_basins(regions),
                nature_policy=dict(weather_variation_bp=500,max_hunger_labor_loss_bp=4000,birth_rate_bp=19,base_death_rate_bp=11,
                                   hunger_death_rate_bp=65),
                history_templates=deepcopy(DEFAULT_TEMPLATES),metadata=dict(
                    id="mingmo.macro.opening",version=1,scope="1627–1644 selectable openings; late 1644 opens in month 12",
                    regional_scope="Disjoint coarse accounts. Delta, frontier and basin names identify aggregation, not surveyed boundaries.",
                    source_refs=deepcopy(SOURCES),synthetic_fields=[
                        "all opening balances and civil controllers except the dated examples",
                        "catchments, hydrology, birth and death rates, crop timing, output, routes, capacities",
                        "recognition, claims, sample budgets and decision weights",
                        "all care, training, skill and cooperation profiles; regional differences are synthetic"],
                    yield_unit="reference-population grain per harvest window", grain_unit="synthetic grain units",
                    transit_unit="Each directed service owns a separate finite load capacity. A corridor groups both services for closure; return cash takes a reverse courier slot.",
                    unknown_historical_population=None,unknown_historical_cash=None,
                    missing_values="unknown; never calibrated to zero"))
    pack["metadata"]["opening_profile"] = profile
    if profile == "jianghuai_limited_water":
        # Single synthetic canal-release limit. Soil, crops and all other basins retain their opening.
        pack["basins"]["huai_lower"]["release_capacity"] = regions["jianghuai"]["water_need"]
    validate_opening(pack)
    pack["sha256"] = sha256(json.dumps(pack,sort_keys=True,separators=(",",":"),ensure_ascii=False).encode()).hexdigest()
    return pack

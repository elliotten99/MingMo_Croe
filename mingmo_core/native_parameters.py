"""Synthetic constants read by the native regional and livelihood rules.

Each declaration supplies its executable value and provenance together. The
regional content pack separately owns actual endowments, seasons, routes and
each locality's explicit sale reserve. Percent arithmetic and rounding are
unit conventions, not independent economic estimates.
"""
from dataclasses import dataclass


@dataclass(frozen=True)
class _Parameter:
    path: str
    value: int | str
    geography: str
    model_scope: str
    basis: str
    source: str


_records = {}


def _declare(path, value, geography, period, basis, source):
    key = "native/" + path
    if key in _records:
        raise ValueError("duplicate native parameter")
    _records[key] = _Parameter(key, value, geography, period, basis, source)
    return value


CALENDAR = "mingmo_core.regions.initialize, handle_event, _settle_residents, _local_administration"
LIVELIHOOD = "mingmo_core.livelihood.settlement"
MARKET = "mingmo_core.regions._market_and_migration"
FISCAL = "mingmo_core.regions._local_administration"
RELIEF = "mingmo_core.regions._receive_report"
CLIMATE = "mingmo_core.regions._settle_residents"
MIGRATION = "mingmo_core.livelihood.migration_limit, migration_size; mingmo_core.regions._market_and_migration"

TEN_DAYS = _declare("calendar/period_days", 10, "all", "regional settlement",
                    "每旬结算相隔的合成日数", CALENDAR)
PERIODS_PER_MONTH = _declare("calendar/periods_per_month", 3, "all", "synthetic calendar",
                             "一个合成月的旬数，用于月度季节轮换和月末解银", CALENDAR)
REPORT_DAYS = _declare("governance/report_days", 3, "ming", "petition in transit",
                       "地方报告到达有权财政机关的驿程日数", FISCAL)
COURIER_DAYS = _declare("governance/fiscal_courier_days", 4, "ming", "fiscal silver in transit",
                        "实征解银或拨赈银从出发到可用的驿程日数", FISCAL + ", " + RELIEF)
REPORT_COVER_PERIODS = _declare("governance/report_cover_periods", 1, "ming", "each regional settlement",
                                "按当地实粮和已订在途粮衡量的呈报备粮期数", FISCAL)
RELIEF_CAP = _declare("fiscal/relief_cap", 8, "ming", "one received petition",
                      "同一已到呈报最多可拨的银单位", RELIEF)
TREASURY_FLOOR = _declare("fiscal/treasury_floor", 3, "ming", "available Ming treasury balance",
                          "核拨时朝廷留存的最低银单位", RELIEF)
LOCAL_SILVER_FLOOR = _declare("fiscal/local_silver_floor", 4, "ming", "monthly remittance",
                              "征解前地方居民户至少保留的银单位", FISCAL)
LOCAL_NEED_DIVISOR = _declare("fiscal/local_need_divisor", 2, "ming", "monthly remittance",
                              "本旬需粮量除以本数，取整为另一个留银下限", FISCAL)
REMIT_SURPLUS_DIVISOR = _declare("fiscal/remit_surplus_divisor", 5, "ming", "monthly remittance",
                                 "超过留银线的现银除以本数，再按整单位实收", FISCAL)
REMIT_CAP = _declare("fiscal/remit_cap", 2, "ming", "one household remittance",
                     "一个聚合居民户每月最多解送的银单位", FISCAL)
DEFAULT_SALE_RESERVE_PERIODS = _declare("market/default_sale_reserve_periods", 2, "all", "unconfigured seller",
                                        "未显式配置的卖方售前保留的自食旬数。显式约定从地区内容包读取", MARKET)
BUY_COVER_PERIODS = _declare("market/buyer_cover_periods", 2, "all", "standing grain bid",
                             "买方计入实粮和已订在途粮后的目标覆盖旬数", MARKET)
PRICE_STOCK_PERIODS = _declare("market/price_stock_periods", 3, "all", "seller quote",
                               "按当前库存覆盖旬数区分两种报价的边界", MARKET)
LOW_STOCK_PRICE = _declare("market/low_stock_price", 2, "all", "seller quote below threshold",
                           "库存低于报价线时每单位粮的银价", MARKET)
ABUNDANT_PRICE = _declare("market/abundant_price", 1, "all", "seller quote at or above threshold",
                         "库存达到报价线时每单位粮的银价", MARKET)
HOST_FOOD_PERIODS = _declare("migration/host_food_periods", 2, "all", "within-polity reception",
                             "接纳方先为本地居民留下的粮食覆盖旬数", MARKET)
MIGRATION_DIVISOR = _declare("migration/departure_share_divisor", 10, "all", "one settlement period",
                             "以迁出地实有人口除以此数，限制本旬分批迁出人数", MIGRATION)
MIN_GROUP_CAPACITY = _declare("migration/minimum_group_capacity", 1, "all", "one settlement period",
                              "比例上限不足一人时的最小容量，实际迁出仍受各方条件限制", MIGRATION)
HUNGER_LABOR_DIVISOR = _declare("livelihood/hunger_labor_divisor", 2, "all", "next settlement period",
                                "上旬缺粮折减本旬劳力的比例分母，最大折减为在场人数除以本数", LIVELIHOOD)
MIN_POSITIVE_YIELD = _declare("livelihood/minimum_positive_yield", 1, "all", "one settlement period",
                              "连续计算有正产出时，整数粮账最少记入的粮单位", LIVELIHOOD)
WEATHER_MIN_PERCENT = _declare("weather/seed_min_percent", 95, "all", "schema 4 planted crop, by region and period",
                              "种子寻址的本旬局部产率扰动下界，单位为百分数", CLIMATE)
WEATHER_MAX_PERCENT = _declare("weather/seed_max_percent", 105, "all", "schema 4 planted crop, by region and period",
                              "种子寻址的本旬局部产率扰动上界，单位为百分数", CLIMATE)
WEATHER_PURPOSE = _declare("weather/seed_purpose", "crop_weather", "all", "schema 4 keyed variation",
                           "生产天气的固定随机寻址用途，隔离其他机制的随机流", CLIMATE)
LEGACY_DROUGHT_FIRST = _declare("legacy_drought/first_period", 4, "xian", "schema 3 seven-region regression",
                                "旧七区旱压生效的首旬，正式联合局使用自然域实际给水", CLIMATE)
LEGACY_DROUGHT_LAST = _declare("legacy_drought/last_period", 6, "xian", "schema 3 seven-region regression",
                               "旧七区旱压生效的末旬，含该旬", CLIMATE)
LEGACY_DROUGHT_PERCENT = _declare("legacy_drought/retained_percent", 20, "xian", "schema 3 seven-region regression",
                                  "旧七区旱期保留的产率百分数", CLIMATE)


def native_parameters(regions=None):
    """Return detached JSON provenance for the installed native parameter set."""
    if regions is None:
        from .regional_data import REGIONS
        regions = REGIONS
    scopes = {"all": sorted(regions),
              "ming": sorted(key for key, region in regions.items() if region["polity"] == "ming"),
              "xian": ["xian"]}
    return {key: dict(path=key, value=record.value, classification="synthetic",
                      geography=list(scopes[record.geography]), model_scope=record.model_scope,
                      historical_year_range=None, source=record.source, basis=record.basis)
            for key, record in sorted(_records.items())}

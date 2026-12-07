"""Issue #6 的合成区域夹具；本文件只给数据，不推进或写入世界。

统计口径是互斥的居民聚合户，不是可相加的府、省两套人口：苏州与松江
分别记账；西安样区单列；「陕西中原余域」已扣除西安样区，并且不包含
其余任何已命名样区。辽东仅指明辖样区；后金另列，不计入明廷财政。
这些账户并不声称覆盖真实全国人口，也不代表史实边界、产量或物价。

people 是可实际迁动的合成人口单位；grain 与 silver 是居民户现存实物和
银单位。yield/need 是初始人口下每旬的基准产粮/需粮，人口变化及月度季节
比例由唯一聚合规则计算。季节表的索引 0 是一月，第 10/20/30 日为一月
三旬；它是平衡参数，不是农事日历的史实复原。

路线是有向运输走廊；capacity 是该方向同时在途的运力，travel_days 是
路程日数，不是每旬额外产生的货。反向边明确另列，不隐含瞬时返程。
ROUTES 的列举次序也是同旬合成双边合约的匹配优先序，同旬不重洗牌；
调整次序属于改变这份场景的合成路权，不能当作无行为影响的排版。
辽东—后金可达只提供交易/拒卖的条件，不等于共享资源或自动放行。
sale_reserve_periods 是卖方自食保护旬数，未列者按聚合契约默认两旬。
当地自食保护、成交、付银、财政拨付和冲击均由调用方执行；本文件没有
为缺口补粮、给财政增银或替买卖方作决定的捷径。
"""


REGIONS = {
    "suzhou": {
        "label": "苏州样区", "polity": "ming", "people": 180,
        "grain": 72, "silver": 160,
        "yield_per_ten_days": 32, "need_per_ten_days": 24,
    },
    "songjiang": {
        "label": "松江样区", "polity": "ming", "people": 140,
        "grain": 32, "silver": 150,
        "yield_per_ten_days": 17, "need_per_ten_days": 23,
    },
    "xian": {
        "label": "西安样区", "polity": "ming", "people": 200,
        "grain": 56, "silver": 18,
        "yield_per_ten_days": 29, "need_per_ten_days": 28,
    },
    "central_plains": {
        "label": "陕西中原余域", "polity": "ming", "people": 360,
        "grain": 136, "silver": 50,
        "yield_per_ten_days": 74, "need_per_ten_days": 48,
    },
    "shuntian": {
        "label": "顺天样区", "polity": "ming", "people": 160,
        "grain": 50, "silver": 120,
        "yield_per_ten_days": 18, "need_per_ten_days": 25,
    },
    "liaodong": {
        "label": "辽东明辖样区", "polity": "ming", "people": 150,
        "grain": 40, "silver": 35,
        "yield_per_ten_days": 18, "need_per_ten_days": 24,
    },
    "later_jin": {
        "label": "后金样区", "polity": "later_jin", "people": 130,
        "grain": 66, "silver": 20,
        "yield_per_ten_days": 21, "need_per_ten_days": 20,
        "sale_reserve_periods": 3,
    },
}


# 独立于居民银的明廷财政初值；后金没有份额，也不从顺天居民户暗扣。
# 只有 24 单位，无法无条件抹平三旬旱灾缺口；后续收入/支出必须另记账。
MING_TREASURY_SILVER = 24


ROUTES = (
    ("suzhou", "songjiang", 12, 10),
    ("songjiang", "suzhou", 12, 10),
    ("suzhou", "central_plains", 10, 20),
    ("central_plains", "suzhou", 10, 20),
    ("songjiang", "shuntian", 8, 30),
    ("shuntian", "songjiang", 8, 30),
    ("central_plains", "xian", 8, 20),
    ("xian", "central_plains", 8, 20),
    ("central_plains", "shuntian", 14, 20),
    ("shuntian", "central_plains", 14, 20),
    ("central_plains", "liaodong", 12, 30),
    ("liaodong", "central_plains", 12, 30),
    ("shuntian", "liaodong", 8, 20),
    ("liaodong", "shuntian", 8, 20),
    ("liaodong", "later_jin", 5, 20),
    ("later_jin", "liaodong", 5, 20),
)


# 一年平均 100%，低产月份要靠已有存粮与真实运输平滑，不能借未来收成。
SEASON_PERCENT = (100, 90, 85, 80, 90, 100, 115, 130, 125, 110, 95, 80)


# 调校释义（不在数据模块内执行）：按当前契约，明区留两旬、后金留三旬。
# 初始自食门槛依次为 48/46/56/96/50/48/60。正常一月苏州、中原每旬
# 分别多 8/26 粮，有明确但有限的可售量；松江、顺天、辽东需跨区供给。
# 西安正常一月每旬多 1 粮；第 40/50/60 日产率为 20% 的对照中，季节
# 90% 后约产 5 粮、需 28 粮。其银仅 18，中原来粮最多 8 在途且需 20 日，
# 所以现金、路程、运力均可能先于总资源约束暴露；不要为验收临时补足。
# 后金初粮 66 为 3.3 旬需粮，仅略高于三旬保护 60，银仍仅 20；先有少量
# 可售粮，低产月份需保本地口粮，不能作为辽东的无限补给库。当前合成
# 规则下，先有 2/3/2/1 粮分四笔启运，再因保粮线拒售；该结果由资源、
# 路权、在途和需求共同生成，本文件不指定必卖批次、数量或拒售日期。

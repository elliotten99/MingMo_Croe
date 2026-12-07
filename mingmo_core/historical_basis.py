"""Scoped public evidence for mechanisms. It never supplies simulated outcomes."""
import hashlib
import json


SOURCES = [
    {
        "id": "yellow_registers",
        "title": "《大明会典》卷二十，黄册",
        "url": "https://www.shidianguji.com/book/CADAL02088024/chapter/1lddg8fcon7y8",
        "place": "明代赋役登记与逐级呈报制度；地方实况须另证",
        "time_window": "明代制度汇编，条文跨期；非某个晚明开局年",
        "evidence_kind": "同期制度文献",
        "applies_to": [
            "household",
            "governance",
            "people"
        ],
        "supports": "登记增减、汇报和赋役核算可分别追踪。",
        "limits": "居民实数、县级执行率及税率均另需当地资料。"
    },
    {
        "id": "songjiang_register",
        "title": "《重修松江府志》户口",
        "url": "https://www.shidianguji.com/zh/book/HY0126/chapter/1k4exqistvj8b",
        "place": "松江府",
        "time_window": "清修府志追录明代资料，所涉末期数无确年",
        "evidence_kind": "后世地方追录",
        "applies_to": [
            "household",
            "people"
        ],
        "supports": "该条记录的统计口径为户口人丁，使用时须保留原口径及时代。",
        "limits": "不作为 1627 或 1644 常住总人口，也不推算迁徙率。"
    },
    {
        "id": "songjiang_customs",
        "title": "《正德松江府志》卷四，风俗",
        "url": "https://www.shidianguji.com/book/CADAL02050865/chapter/1l87a90kaxkhs",
        "place": "松江府地方风俗",
        "time_window": "正德时期，早于本项目晚明场景",
        "evidence_kind": "早期地方材料",
        "applies_to": [
            "household",
            "society",
            "information",
            "livelihood"
        ],
        "supports": "地方劳作分工、节令和互助可作为制度或行为设计的地方背景。",
        "limits": "外推到晚明需另标；样件的行会凭据和应对规则为合成。"
    },
    {
        "id": "textiles",
        "title": "《天工开物》乃服，布衣、赶、弹、纺",
        "url": "https://www.shidianguji.com/book/7246308978584453155/chapter/1JAUW6SYNXD8B_45",
        "place": "棉作工序，文中提及松江织造等地方专长",
        "time_window": "1637 年刊本",
        "evidence_kind": "同期工艺记述",
        "applies_to": [
            "production",
            "trade",
            "livelihood"
        ],
        "supports": "棉作存在连续加工和在制环节，并有地域分工。",
        "limits": "本批粮食产率、工日、棉布工价未据此定标。"
    },
    {
        "id": "ming_law",
        "title": "《大明律集解附例》卷二十二，诉讼",
        "url": "https://zh.wikisource.org/wiki/大明律/22",
        "place": "明代律条的制度适用范围，地方办案效果另证",
        "time_window": "明代条文，各版本及地方执行时点需区分",
        "evidence_kind": "制度文献",
        "applies_to": [
            "justice",
            "governance"
        ],
        "supports": "受理、管辖、回避、裁断须区分；裁断以后仍需经手执行。",
        "limits": "合成案情、证件、裁决期限、胜败和执行几率未经史料校准。"
    },
    {
        "id": "farm_water",
        "title": "《沈氏农书》运田地法，钱尔复订正本印页 6–8",
        "url": "https://upload.wikimedia.org/wikipedia/commons/7/7f/NLC511-023031404036407-36514_%E8%BE%B2%E8%AA%AA.pdf#page=26",
        "place": "江南水田的农事经验",
        "time_window": "所述作季；本条不指定全国或西安某历史年",
        "evidence_kind": "地方农事记述",
        "applies_to": [
            "nature",
            "production",
            "seasons",
            "livelihood"
        ],
        "supports": "水分、农时和排灌劳动共同制约耕作。",
        "limits": "渭水样区是机制外推；水量、蒸发、旱压和减产系数是合成值。"
    },
    {
        "id": "tax_transit",
        "title": "毕自严《度支奏议》堂稿二，外解拖欠与考成",
        "url": "https://www.shidianguji.com/book/CADAL02082992/chapter/1lanueungdgdl",
        "place": "明廷与地方外解经手环节",
        "time_window": "崇祯元年（1628）",
        "evidence_kind": "同期奏议",
        "applies_to": [
            "governance",
            "politics",
            "fiscal"
        ],
        "supports": "追征、地方经手、解运和实到有不同责任与后果。",
        "limits": "奏议不保证政策已执行，也不据此推定本局银额或税率。"
    },
    {
        "id": "grain_carriage",
        "title": "毕自严《度支奏议》堂稿五，仪真兑运",
        "url": "https://www.shidianguji.com/book/CADAL02082992/chapter/1lanufgv65fl5",
        "place": "仪真兑运涉及的官运与回程",
        "time_window": "崇祯二年四月初六（1629，原历日期）",
        "evidence_kind": "同期官运个案",
        "applies_to": [
            "transport",
            "trade",
            "routes"
        ],
        "supports": "冻阻、修船、回程与交割责任会约束实际运力。",
        "limits": "该官运个案不直接标定民间运期、船容或交易习惯。"
    }
]


def basis_digest():
    payload = json.dumps(SOURCES, ensure_ascii=False, sort_keys=True, separators=(",", ":"))
    return hashlib.sha256(payload.encode("utf-8")).hexdigest()

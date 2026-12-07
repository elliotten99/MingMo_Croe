"""Public evidence attached to edition two, independent of the original registry."""
import hashlib
import json


ADDITIONS = [
    {
        "id": "chen_jiru_relief_letter",
        "title": "陈继儒尺牍，国立故宫博物院，故书00035600001",
        "url": "https://digitalarchive.npm.gov.tw/opendata/Pub/Detail/19929?dep=P&mode=full",
        "place": "书信所论租户与田主；文物条目没有提供可定标的全国样本",
        "time_window": "明代陈继儒书信，未定确年",
        "evidence_kind": "馆藏原件与馆方释文",
        "applies_to": ["household", "trade", "governance", "fiscal_policy"],
        "supports": "作者区分借工本及冬还的地方旧例、灾期借米或平粜的建议，以及田主意愿和余粮。",
        "limits": "未据建议生成已放粮债；全国借贷率、利率、年份价格与履行几率均未经校准。",
    },
    {
        "id": "xiuning_tenancy_transcription",
        "title": "《明清地权契约中“业”的表述与田骨田皮的“业权”属性》第一（一）、三（一）节，安徽省博物馆编《明清徽州社会经济资料丛编》第一辑第424页",
        "url": "https://html.rhhz.net/njnydxxbskb/20170515.htm",
        "place": "徽州府休宁县，限所引契例",
        "time_window": "崇祯年间契例，现代研究转录",
        "evidence_kind": "学术论文转录与讨论；未独立核见原契",
        "applies_to": ["household", "society", "justice", "production"],
        "supports": "同一块耕地可涉及相互区别的权利和正租、小租；转佃需另有依据。",
        "limits": "迁居不推定为转让。此契不标定西安样区地权或全国租率，亦不证明任何样本户实际欠债。",
    },
]


def continuation_basis_digest():
    payload = json.dumps(ADDITIONS, ensure_ascii=False, sort_keys=True, separators=(",", ":"))
    return hashlib.sha256(payload.encode("utf-8")).hexdigest()

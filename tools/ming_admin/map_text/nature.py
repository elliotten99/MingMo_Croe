"""Conservative candidates for named natural features in gazetteer clauses.

Rows identify source occurrences only. Place identity requires separate review.
Offsets are zero-based, half-open Python Unicode indices in the input string.
"""
import re

# A direction must immediately introduce the occurrence. Do not infer its
# point of origin or inherit a direction from a preceding clause.
_BEARING = r"(?:[東西东][南北]?|[南北])"
_HAN = r"[\u3400-\u4dbf\u4e00-\u9fff\U00020000-\U0002ee5f\U00030000-\U000323af]"
_SUFFIX = "山嶺岭峰峯峽峡江河湖水溪川澗涧泉潭澤泽海"
# Require a complete clause. In particular, exclude list fragments, names
# embedded in longer office titles, and shared or abbreviated suffixes.
_CLAUSE = re.compile(
    rf"(?:\A|[。；，！？,;\n])\s*(?:又)?(?P<bearing>{_BEARING})?有"
    rf"(?P<name>{_HAN}{{1,4}}[{_SUFFIX}])(?=\s*(?:[。；，！？,;]|\Z))"
)
_COUNT = re.compile(r"[零〇一二兩两三四五六七八九十百千萬万數数餘余幾几]+")
# Reject grammatical fragments, collective descriptions, orthographic
# uncertainty and purely descriptive generic heads. Keep the source spelling.
_UNCERTAIN = re.compile(
    r"[等諸诸之其入至逕自曰為为又有所乃即並俱與及各謂谓稱称]|流[經经]|經由|會於|源出|"
    r"巡[檢检]|[衞衛卫县縣府忄]|[城境][內内外中]|[無无]名|[條条座個个道處处]$|"
    r"^[一二兩两三四五六七八九十][大小深高廣广條条座個个道處处]|"
    r"^[故舊旧每凡某或多數数諸诸]|^[大小新舊旧東西东南北]{1,2}[一二兩两三四五六七八九十]"
)
_GENERIC = re.compile(r"[大小深高廣广巨群眾众諸诸濁浊溫温冷熱热山水]+")


def extract(units: dict[str, str]) -> list[tuple[str, int, int, str, str, str]]:
    """Return candidate (unit_id, start, end, name, kind, bearing) rows."""
    result = []
    for unit_id, text in units.items():
        for match in _CLAUSE.finditer(text):
            name = match["name"]
            stem = name[:-1]
            if (_COUNT.fullmatch(stem) or _GENERIC.fullmatch(stem)
                    or _UNCERTAIN.search(stem)):
                continue
            start, end = match.span("name")
            result.append((unit_id, start, end, name, name[-1], match["bearing"] or ""))
    return result

"""Candidate water references, preserved as literal source phrases.

No endpoints, direction, identity, or continuity are assigned to a mention.
Offsets are zero-based half-open Unicode indices in the unmodified source.
"""
import re

_HAN = r"[\u3400-\u4dbf\u4e00-\u9fff\U00020000-\U0002ee5f\U00030000-\U000323af]"
_NAME = rf"(?P<water>{_HAN}{{1,4}}[江河湖水溪川澗涧泉潭澤泽海])"
_DIRECTION = r"(?:[東西东][南北]?|[南北])"
_INTRO = rf"(?:又)?(?:{_DIRECTION}?有)?"
_FLOW = r"流入|流合|流會|流会|注入|匯入|汇入|會於|会于|注於|注于|合流入"
_PASS = r"流經|流经|流逕|流過|流过|流至"
_SOURCE = r"源出|源自"
# Source and passage formulas may preserve a comma directly after the
# explicitly written name. Never traverse an intervening clause.
_RULES = (
    rf"{_INTRO}{_NAME}[，,]?(?P<marker>{_SOURCE}){_HAN}{{1,7}}",
    rf"{_INTRO}{_NAME}[，,]?(?:自{_HAN}{{1,5}}|{_DIRECTION})?"
    rf"(?P<marker>{_PASS}){_HAN}{{1,6}}",
    rf"{_INTRO}{_NAME}(?:之源)?(?P<marker>出焉|經此|经此)",
    rf"{_INTRO}{_NAME}(?:自{_DIRECTION}|{_DIRECTION})?"
    rf"(?P<marker>{_FLOW}|來入|来入)(?:[於于]?{_HAN}{{1,6}})",
    # A named destination alone is enough to preserve the phrase. Its
    # missing subject is never taken from an earlier part of the text.
    rf"(?:又)?(?:俱|皆|下|{_DIRECTION})?"
    rf"(?P<marker>{_FLOW}|{_SOURCE}|{_PASS})[於于]?{_NAME}",
)
_PATTERNS = tuple(
    re.compile(rf"(?:\A|[。；，！？,;\n])\s*(?P<phrase>{rule})(?=\s*(?:[。；，！？,;]|\Z))")
    for rule in _RULES
)
_GENERIC = re.compile(r"[大小高深廣广群眾众山水零一二三四五六七八九十百千萬万兩两數数]+")
_FRAGMENT = re.compile(
    r"[其之諸诸眾众又共有每等凡各俱皆二兩两此彼即與及為为曰名爲前後縣县州府境自於于至入合經经]|"
    r"^[上下來来出流遠远某一舊旧故]|[條条座個个]$"
)


def extract(units: dict[str, str]) -> list[tuple[str, int, int, str, str]]:
    """Return one candidate per source span with its literal relation marker."""
    result = []
    for unit_id, text in units.items():
        spans = {}
        for pattern in _PATTERNS:
            for match in pattern.finditer(text):
                stem = match["water"][:-1]
                if match["water"][-1] == "水" and len(stem) == 1 and stem in "河江溪池泉海川湖潭澗涧":
                    continue
                if _GENERIC.fullmatch(stem) or _FRAGMENT.search(stem):
                    continue
                span = match.span("phrase")
                spans.setdefault(span, (match["phrase"], match["marker"]))
        # Prefer the full literal phrase over a nested tail sharing its end.
        last_end = -1
        for (start, end), (phrase, marker) in sorted(spans.items()):
            if end <= last_end:
                continue
            last_end = end
            result.append((unit_id, start, end, phrase, marker))
    return result

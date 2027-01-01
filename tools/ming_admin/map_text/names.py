"""Extract conservative, review-only civil-name spans from Chinese gazetteer entries."""
import re

_HAN = r"[\u3400-\u9fff\uf900-\ufaff\U00020000-\U000323af]"
_CIVIL = "府州縣县"
# The source often attaches a county heading directly to its location formula.
# Accept a bare county name only if that formula consumes the entire first clause.
_COUNTY = re.compile(
    rf"\s*(?P<head>{_HAN}{{1,3}}?)[ \u3000]*[，,]?"
    r"(?:倚郭?|附郭|[府州][東东西南北]{1,2}(?:少[東东西南北])?)[。；]"
)
_TITLE = re.compile(rf"\s*(?P<head>{_HAN}{{1,4}}?[{_CIVIL}])(?![{_CIVIL}])")
_CLAUSE = re.compile(r"[^，。；、：,;\n]+")
_ERA = r"(?:至正|吳|吴|洪武|建文|永樂|永乐|洪熙|宣德|正統|正统|景泰|天順|天顺|成化|弘治|正德|嘉靖|隆慶|隆庆|萬曆|万历|泰昌|天啟|天启|崇禎|崇祯)"
_YEAR = r"(?:元|[一二三四五六七八九十]{1,3})年"
_MONTH = r"[閏闰]?(?:正|十[一二]?|[一二三四五六七八九])月"
# Recognize written time clauses as grammar only, never as effective dates.
_CYCLE = r"[甲乙丙丁戊己庚辛壬癸][子丑寅卯辰巳午未申酉戌亥]"
_DATE = (rf"(?:(?:太祖)?{_CYCLE}年(?:{_MONTH})?|(?:太祖)?{_ERA}(?:初|{_YEAR}(?:{_MONTH})?)|{_YEAR}(?:{_MONTH})?|"
         rf"{_MONTH}|是年|是月|尋|寻|旋|後|后)")
_DATE_ONLY = re.compile(_DATE)
_NAMING = re.compile(
    rf"(?P<date>{_DATE})?"
    r"(?P<marker>元曰|初名|舊名|旧名|本名|原名|又名|亦名|一名|別名|别名|"
    r"改曰|改名[為为]?|更名[為为]?|復曰|复曰|舊曰|旧曰|初曰|本|曰)"
    rf"(?P<name>{_HAN}{{1,5}})"
)
# These forms are context only. A change of rank or superior is not a name.
_FORMER = re.compile(rf"元{_HAN}{{1,4}}[府州縣县路]")
_SUPERIOR = re.compile(rf"(?:直隸|直隶|屬|属){_HAN}{{1,8}}[府州路省道]")
_BAD_HEAD = re.compile(r"[有置設设治隸隶屬属於于改領领復复為为轄辖]")
_BAD_NAME = re.compile(
    r"[曰為为屬属隸隶置廢废徙治併并領领於改復复]|今名|舊名|旧名|之地|名之|"
    r"巡檢|巡检|長官|长官|知州|知府|知縣|知县|[司所官臣]$"
)


def _stem(name):
    return name[:-1] if name[-1] in _CIVIL else name


def _start(text):
    found = _COUNTY.match(text)
    if found is None:
        found = _TITLE.match(text)
    if not found or _BAD_HEAD.search(found["head"]):
        return None
    at = found.end()
    while at < len(text) and text[at] in " \u3000":
        at += 1
    if at < len(text) and text[at] in "，。；,":
        at += 1
    return found["head"], at


def extract(units: dict[str, str]) -> list[tuple[str, int, int, str, str]]:
    """Return (unit_id, start, end, literal_name, literal_marker) in input order.

    Offsets are zero-based, half-open Unicode character indices in the original
    text. No inferred dates, expanded suffixes, or rewritten spellings.
    """
    out = []
    for uid, text in units.items():
        if not text:
            continue
        start = _start(text)
        if start is None:
            continue
        head, at = start
        # Recognize a short, uninterrupted sequence of heading clauses.
        # Stop permanently on any unknown clause, including physical features.
        lineage = False
        dated = False
        named = False
        for i in range(6):
            while at < len(text) and text[at] in " \u3000":
                at += 1
            part = _CLAUSE.match(text, at)
            if not part:
                break
            end = part.end()
            if end < len(text) and text[end] not in "，。；,;":
                break
            value = part[0]
            hit = _NAMING.fullmatch(text, at, end)
            if hit:
                marker, name = hit["marker"], hit["name"]
                if _BAD_NAME.search(name) or name.startswith(("今", "其", "之", "是")):
                    break
                if marker == "本" and (i or name[-1] not in _CIVIL or name[0] in _CIVIL):
                    break
                if marker == "曰" and not (lineage and (hit["date"] or dated)
                                           and name[-1] in _CIVIL and len(name) > 1):
                    break
                if marker in ("元曰", "本") and (hit["date"] or dated):
                    break
                if i and not (named or dated or hit["date"] or marker in ("改曰", "改名", "更名", "復曰", "复曰")):
                    break
                if _stem(name) != _stem(head):
                    a, b = hit.span("name")
                    out.append((uid, a, b, text[a:b], marker))
                lineage, dated, named = True, False, True
            elif i == 0 and _FORMER.fullmatch(value) and not _BAD_HEAD.search(value):
                lineage = True
            elif i == 1 and lineage and _SUPERIOR.fullmatch(value):
                named = False
            elif not dated and _DATE_ONLY.fullmatch(value):
                dated = True
            else:
                break
            if end == len(text):
                break
            at = end + 1
    return out

"""Conservative locative phrases at the head of a gazetteer entry.

Offsets are half-open Python string indices into the supplied text.  An
expression is evidence of wording only, not a dated administrative assignment.  A city-interior phrase does
not identify a particular administrative seat.
"""

from collections import Counter
import re


# Only abbreviated county names and explicitly titled headings are accepted.
# No free search through the first sentence or the rest of the entry.
_HAN = r"[\u3400-\u9fff\U00020000-\U000323af]"
_TITLE = rf"(?:{_HAN}{{1,10}}?(?:長官司|长官司|千戶所|千户所|衛|卫|州|縣|县|府)|{_HAN}{{1,2}}?)"
_AXIS = r"(?:[東东西](?:[南北]|[，,]?少[南北])?|[南北](?:[，,]?少[東东西])?)"
_BASE = r"(?:宣慰司|司城|所城|府城|州城|府|州|衛|卫|司)"
_HEAD = re.compile(
    rf"\A\s*(?P<title>{_TITLE})\s*(?:[，,]\s*)?"
    rf"(?P<location>"
    rf"(?P<attached_seat>附郭倚|附郭|倚)"
    rf"|(?P<relative_direction>{_BASE}{_AXIS})"
    rf"|(?P<explicit_seat>(?:治所在|治在|治於|治于){_HAN}{{1,5}}?城[內内])"
    rf"|(?P<inside_city>在{_HAN}{{1,5}}?城[內内])"
    rf")(?=[。；;]|\s*\Z|[，,](?:[東东西南北]{{1,2}}有|洪武|永樂|永乐|元屬|元属))"
)
# A historical subject, an intervening verb or a named landmark can look
# like a short county heading. Discard uncertain readings rather than infer.
_UNSAFE = re.compile(r"[在距有為为於于隸隶置改治屬属徙遷迁倚]|[山川河江水溪湖橋桥寺關关渡嶺岭泉塔寨峰岡岗峯谷渠塘廟庙池驛驿堡]$")


def extract(units: dict[str, str]) -> list[tuple[str, int, int, str, str]]:
    """Return at most one directly attested phrase per unshared entry."""
    counts = Counter(units.values())
    result = []
    for uid, text in units.items():
        # Shared excerpts cannot identify the owner of the opening clause.
        if not text or counts[text] != 1 or "。、" in text:
            continue
        match = _HEAD.match(text)
        if not match or _UNSAFE.search(match["title"]):
            continue
        marker = next(key for key in ("relative_direction", "attached_seat", "explicit_seat", "inside_city")
                      if match[key] is not None)
        start, end = match.span("location")
        result.append((uid, start, end, text[start:end], marker))
    return result

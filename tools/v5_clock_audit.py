"""Locate the V5 clock and agency review in a source export without Git or .NET.

Read docs/V5CurrentClock.csv alongside V5TimeScope.csv by id. The former
describes paths found at fa342a0, including opt-in and controlled scenarios.
Rerun commands follow current test entry points. Wage probes marked V1 or V3
use daily-livelihood-v1 or daily-employment-v3, respectively.
V5TimeScope.csv retains its original observations and the design constraints.
Use --book DIR for the original seven hashed books, --json for joined review
notes and rerun commands. Neither mode runs C# or certifies behaviour.

source and downstream are Core File#method anchors on either side of a
handoff or the closest boundary of missing work. They need not be direct
calls. check names a related executable and optional case, probe a separate
challenge for the reviewer, which may require more tests. A period (期)
means the 30-day accounting window unless explicitly marked otherwise.
"""
import argparse
import csv
import json
import re
from collections import Counter
from functools import lru_cache
from pathlib import Path

if __package__:
    from . import v5_coverage as coverage, v5_time_scope as scope
else:
    import v5_coverage as coverage
    import v5_time_scope as scope


REVIEW = "fa342a02dfdfda5b7a3ab5d9d6e56efb79c219d5"
ROWS = coverage.ROOT / "docs/V5CurrentClock.csv"
FIELDS = "id process basis source clock timing actor gap downstream check probe"
CLOCKS = {
    "event": "日内按时点或经过秒推进",
    "day": "按日提交",
    "mixed": "过程与结果使用不同时间粒度",
    "batch": "主要变化受批次门控",
    "cadence": "议事或报告周期",
    "gap": "仅定位相邻或局部机制",
}
NOTICE = "Static locations only. No C# checks run. No acceptance inferred."


def locate(read, ref):
    if not re.fullmatch(r"(?:[A-Za-z]\w*/)*[A-Za-z][\w.]*\.cs#\w+", ref):
        raise ValueError(f"invalid Core path {ref}")
    folder, _, method = ref.rpartition("/")
    coverage.anchor(read, scope.CORE + ("/" + folder if folder else ""), method)


def command(read, check):
    if not re.fullmatch(r"MingMo\.[A-Za-z]\w*Checks(?: (?:--)?[a-z][a-z0-9-]*)?", check):
        raise ValueError(f"invalid check project or case {check}")
    name, _, case = check.partition(" ")
    folder = "tests/" + name
    project = read(f"{folder}/{name}.csproj")
    program = read(f"{folder}/Program.cs").decode("utf-8-sig")
    if b"<OutputType>Exe</OutputType>" not in project or not program.strip():
        raise ValueError(f"missing check executable {name}")
    # The one-argument format cannot supply save files, time spans or output
    # paths. PrivateEmploymentChecks throws on an empty command line.
    if name == "MingMo.PrivateEmploymentChecks" and case not in ("--rules", "--wage-cutoff"):
        raise ValueError(f"expected a standalone employment check case: {check}")
    if name == "MingMo.PeopleCoreChecks":
        # Match the program's three switch dispatch forms, not its help text.
        selector = r'args(?:\.Contains\(|\.SequenceEqual\(new\[\]\{|\[0\]==)'
        if not case or not re.search(selector + re.escape(f'"{case}"'), re.sub(r"\s+", "", program)):
            raise ValueError(f"unlocated people check switch {check}")
    elif case and f'"{case}"' not in program:
        raise ValueError(f"unlocated check case {check}")
    return f"dotnet run -c Release --project {folder}" + (f" -- {case}" if case else "")


def inventory(path=ROWS, book=None, read=coverage.local):
    original = scope.inventory(book=book)
    rows = coverage.table(path, FIELDS, [r["id"] for r in original])
    read = lru_cache(maxsize=None)(read)
    for row, old in zip(rows, original, strict=True):
        key = row["id"]
        for field in ("process", "basis"):
            if row[field] != old[field]:
                raise ValueError(f"{key}: changed {field}")
        if row["clock"] not in CLOCKS:
            raise ValueError(f"{key}: unknown clock")
        try:
            locate(read, row["source"])
            locate(read, row["downstream"])
            row["rerun"] = command(read, row["check"])
        except (OSError, ValueError) as error:
            raise ValueError(f"{key}: {error}") from error
        row["prior_clock"] = old["clock"]
        row["prior_counterexample"] = old["counterexample"]
        row["prior_repair"] = old["repair"]
    return rows


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--book", type=Path)
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args()
    try:
        rows = inventory(book=args.book)
    except (OSError, ValueError, csv.Error) as error:
        parser.error(str(error))
    counts = Counter(r["clock"] for r in rows)
    book = "checked" if args.book else "not supplied"
    if args.json:
        print(json.dumps(dict(review=REVIEW, prior=scope.BASE, declarations="working tree",
                              book=book, notice=NOTICE, clocks=CLOCKS, counts=counts, rows=rows),
                         ensure_ascii=False))
    else:
        print(f"Review at {REVIEW}. {len(rows)} processes located in working tree. "
              f"Book {book}. {dict(counts)}. {NOTICE}")


if __name__ == "__main__":
    main()

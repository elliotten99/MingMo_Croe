"""Review production Account.Silver writes, direct callers and selected obligation types.

python -B tools/v6_commitments.py --check [--report review.csv]

The optional report includes line numbers for review. Update the tracked CSV by
hand after inspecting each delta. Source locations are not keys. This checks
direct, statically bound sites. It cannot certify execution, delegated authority
or balances. Reflection and dynamic dispatch are outside this inventory.
"""
import argparse
from collections import defaultdict
import csv
import json
from pathlib import Path
import subprocess
import sys

if __package__:
    from .core_source_inventory import core_source_files
else:
    from core_source_inventory import core_source_files

TOOLS = Path(__file__).resolve().parent
PROJECT = TOOLS / "V6CommitmentAudit"
CORE = TOOLS.parent / "src/MingMo.Core"
REVIEW = TOOLS / "v6_commitments.csv"
HEADER = ("kind", "source", "method", "expression", "count", "category", "account")
CATEGORIES = {"new", "old", "mixed", "credit", "opening", "projection"}


def build():
    subprocess.run(["dotnet", "build", "-c", "Release", "-v:q", "--configfile",
                    str(TOOLS.parent / "NuGet.Config")], cwd=PROJECT, check=True)
    return PROJECT / "bin/Release/net8.0/V6CommitmentAudit.dll"


def scan(tool, root):
    sources = {name: path.read_text(encoding="utf-8-sig")
               for name, path in core_source_files(root)}
    proc = subprocess.run(["dotnet", tool], input=json.dumps(sources).encode(),
                          stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if proc.returncode:
        raise ValueError(proc.stderr.decode("utf-8", errors="replace").strip())
    rows = defaultdict(list)
    for *key, line in json.loads(proc.stdout):
        rows[tuple(key)].append(int(line))
    return rows


def read_review(path):
    result = {}
    with path.open(encoding="utf-8", newline="") as stream:
        reader = csv.reader(stream, strict=True)
        if tuple(next(reader, ())) != HEADER:
            raise ValueError(f"Expected {HEADER} in {path}")
        for kind, source, method, expression, count, category, account in reader:
            key = (kind, source, method, expression)
            if kind == "write":
                valid = category in CATEGORIES and account.strip()
            else:
                valid = kind in {"call", "reference", "create"} and not category and not account
            if not valid or int(count) < 1 or key in result:
                raise ValueError(f"Invalid or duplicate review at {path}:{reader.line_num}")
            result[key] = (int(count), category, account)
    return result


def changes(review, rows):
    differences = []
    for key in sorted(review.keys() | rows.keys()):
        old = review.get(key, (0,))[0]
        lines = rows.get(key, [])
        if old != len(lines):
            kind, source, method, expression = key
            differences.append(f"{kind} {old} -> {len(lines)} {source}:{lines} {method} {expression}")
    return differences


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", required=True, action="store_true", help="compare with the reviewed CSV")
    parser.add_argument("--report", type=Path, help="also write a separate CSV with current line numbers")
    args = parser.parse_args()
    try:
        review = read_review(REVIEW)
        rows = scan(build(), CORE)
        if args.report:
            with args.report.open("x", newline="", encoding="utf-8") as report:
                out = csv.writer(report)
                out.writerow((*HEADER, "lines"))
                for key, lines in sorted(rows.items()):
                    _, category, account = review.get(key, (0, "", ""))
                    out.writerow((*key, len(lines), category, account, " ".join(map(str, lines))))
        differences = changes(review, rows)
        if differences:
            print("Review commitment changes:", *differences, sep="\n", file=sys.stderr)
            return 1
        total = sum(len(v) for k, v in rows.items() if k[0] == "write")
        print(f"PASS: {total} Account.Silver writes, {sum(map(len, rows.values()))} reviewed sites including calls and creations")
        return 0
    except (OSError, ValueError, csv.Error, subprocess.CalledProcessError) as exc:
        print(f"Audit failed: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())

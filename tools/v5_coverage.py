"""Index of prior C# evidence. Run with --json for joins or --frozen for Git pins.

'located' means a related implementation and check declaration exist. Neither
execution nor integration is implied. Input and timing describe the baseline
slice. Reader, counterexample and gap are review targets. Owner is a proposed
workstream, not authority to edit. Source paths are relative to src/MingMo.Core,
check paths to tests/MingMo.Tests. File#method locates all overloads.
"""

import argparse
import csv
import hashlib
import json
import re
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ROWS = ROOT / "docs/V5Coverage.csv"
DOMAINS = ROOT / "docs/V5Domains.csv"
BASE = "1acc533fc4a879c9349788d3786f84f8e533f69a"
TREE = "32721ee5188ae5308971192beaebf6737e43cd0e"
GAME = "src/MingMo.Core/Game.cs"
DEFAULT = "daily-livelihood-v1"
FIXTURE = "tests/MingMo.Tests/fixtures/pr7-day33.json"
SHA256 = "1401f09900a5176d7243980580b2861193e1c9108501011fa5203846b0e1e025"
FIELDS = ("id check_scope responsibility domains owner source check input timing next_reader "
          "first_counterexample gap status")
OWNERS = {"nature", "people", "production", "exchange", "institutions", "research"}
# Expected F numbers in R order. Each responsibility has a specific join.
LINKS = ("7,10 5,7 5,7,8 1,5,8 1,2,6 2,4,8 1,5 5,6,8 4,5,11 4,8 "
         "3,8,11 6,9 6,7,10 5,7,8 4,8,9 2,8,10 4,8,10 8,10,11 1,3,7 10,11").split()


def table(path, fields, keys):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        reader = csv.DictReader(stream, strict=True)
        if reader.fieldnames != fields.split():
            raise ValueError(f"{path}: unexpected header")
        rows = list(reader)
    if any(None in row or any(not v or not v.strip() for v in row.values()) for row in rows):
        raise ValueError(f"{path}: blank or malformed record")
    if [row[reader.fieldnames[0]] for row in rows] != keys:
        raise ValueError(f"{path}: missing, duplicate or out-of-order key")
    return rows


def anchor(read, folder, ref):
    match = re.fullmatch(r"([A-Za-z][\w.]*\.cs)#(\w+)", ref)
    if match is None:
        raise ValueError(f"Invalid anchor {ref}")
    path, method = match.groups()
    source = read(folder + "/" + path).decode("utf-8-sig")
    # Source inventories locate methods, including decisions that return
    # a tuple of proposal and limit. A call or field initializer is not one.
    simple = r"\w+(?:<[\w.,<>? \t]+>)?"
    item = rf"{simple}(?:\s+\w+)?"
    result = rf"(?:{simple}|\(\s*{item}(?:\s*,\s*{item})+\s*\))"
    declaration = rf"^\s*(?:(?:public|internal|private|static)\s+)+{result}\s+{method}\s*\("
    if not re.search(declaration, source, re.MULTILINE):
        raise ValueError(f"Missing declaration {ref}")


def local(name):
    return (ROOT / name).read_bytes()


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT)


def frozen(name):
    return git("show", f"{BASE}:{name}")


def inventory(path=ROWS, read=local):
    if hashlib.sha256(read(FIXTURE)).hexdigest() != SHA256:
        raise ValueError(f"Archive differs: {FIXTURE}")
    if f'public const string CurrentBaseline = "{DEFAULT}";' not in read(GAME).decode():
        raise ValueError("Unexpected default baseline")
    domains = table(DOMAINS, "domain name", [f"F{i:02}" for i in range(1, 12)])
    rows = table(path, FIELDS, [f"R{i:02}" for i in range(1, 21)])
    for row, numbers in zip(rows, LINKS, strict=True):
        expected = "|".join(f"F{int(n):02}" for n in numbers.split(","))
        if row["domains"] != expected or row["owner"] not in OWNERS or row["status"] != "located":
            raise ValueError(f"{row['id']}: invalid domains, owner or status")
        anchor(read, "src/MingMo.Core", row["source"])
        anchor(read, "tests/MingMo.Tests", row["check"])
    return dict(base=BASE, tree=TREE, default=DEFAULT, fixture=FIXTURE,
                fixture_sha256=SHA256, domains=domains, rows=rows)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--json", action="store_true")
    parser.add_argument("--frozen", action="store_true", help="read evidence from pinned Git objects")
    args = parser.parse_args()
    try:
        if args.frozen and git("rev-parse", BASE + "^{tree}").decode().strip() != TREE:
            raise ValueError("Unexpected baseline tree")
        report = inventory(read=frozen if args.frozen else local)
    except (ValueError, OSError, csv.Error, subprocess.CalledProcessError) as error:
        parser.error(str(error))
    report["checked"] = BASE if args.frozen else "working-tree"
    if args.json:
        print(json.dumps(report, ensure_ascii=False))
    else:
        print(f"{report['checked']}: 11 domains, 20 responsibilities located. No C# checks run.")


if __name__ == "__main__":
    main()

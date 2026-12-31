"""Compare disabled V5 against private C on all four released new-game paths.

python -B tools/v5_audit.py --base /path/to/C --candidate . --out /tmp/audit.json

The probe checks each build's own source-bound configuration, state hash,
closed-day token and MINGMO1 envelope. All business state including every
identifier and emitted order must then agree exactly. Samples cover specified
closed days in a day-stepped run without interventions. Use a private output
location. No old source, generated identity or save is ever rewritten.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

from core_source_inventory import core_source_digest, core_source_files, rule_roots

ROOT = Path(__file__).resolve().parents[1]
PROBE = "MingMo.V5AuditChecks"
BASE_COMMIT = "1acc533fc4a879c9349788d3786f84f8e533f69a"
BASE_RULES = "9e0a036f4fe202e50ee8fb253b4b297ac421695cb4ef3f7e824324f38cc7b37e"
BASE_PROJECT = "b3c26e9dcf6f283d3d5e2745009c1f0be71d1a958deab9ca5cacb98b46316c7e"
BASELINES = ("daily-livelihood-v1", "daily-qualification-v2",
             "daily-employment-v3", "monthly-legacy")
DEFAULT_DAYS = "0,1,2,29,30,31,44,45,46,60,90,179,180,181"


class Difference(ValueError):
    pass


def mismatch(path, expected, actual):
    where = "/".join(map(str, path))
    raise Difference(f"{where}: expected {repr(expected)[:300]}, got {repr(actual)[:300]}")


def compare(left, right, path=()):
    """Compare in emitted order. Do not sort keys, coerce numbers or align lists."""
    if type(left) is not type(right):
        mismatch(path, type(left).__name__, type(right).__name__)
    if isinstance(left, (dict, list)):
        if len(left) != len(right):
            mismatch(path + ("length",), len(left), len(right))
        if isinstance(left, list):
            for index, (a, b) in enumerate(zip(left, right)):
                compare(a, b, path + (index,))
        else:
            for index, (a, b) in enumerate(zip(left, right)):
                if a != b:
                    mismatch(path + (f"key[{index}]",), a, b)
                compare(left[a], right[b], path + (a,))
    elif left != right:
        mismatch(path, left, right)


def verify(frozen, actual, changed):
    # Only the four independently checked source-bound hashes may differ.
    fields = ("configuration", "token", "state_sha256", "save_sha256")
    for snapshot in (frozen, actual):
        compare(list(fields), list(snapshot["native"]), ("native",))
    if not changed:
        compare(frozen, actual)
        return
    compare({k: v for k, v in frozen.items() if k != "native"},
            {k: v for k, v in actual.items() if k != "native"})
    for key in fields:
        if frozen["native"][key] == actual["native"][key]:
            raise Difference(f"native/{key} did not change with the source identity")


def build(source, dest, frozen):
    """Build only temp copies of the inventoried .cs files and SDK projects."""
    original = source / "src" / "MingMo.Core"
    core = dest / "src" / "MingMo.Core"
    host = dest / "tests" / PROBE
    host.mkdir(parents=True)
    for _, folder in rule_roots(original):
        target = core.parent / folder.name
        target.mkdir(parents=True, exist_ok=True)
        project = folder.name + ".csproj"
        shutil.copyfile(folder / project, target / project)
        for name, path in core_source_files(folder):
            (target / name).parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(path, target / name)
    # Same normalized paths and LF bytes as core_identity.py. The generated
    # constant is outside that hash, so also check the running assembly below.
    digest = core_source_digest(core)
    if frozen and digest != BASE_RULES:
        raise Difference(f"expected C {BASE_COMMIT} core {BASE_RULES}, found {digest}")
    project = "MingMo.Core.csproj"
    project_hash = hashlib.sha256((core / project).read_bytes().replace(b"\r\n", b"\n")).hexdigest()
    if frozen and project_hash != BASE_PROJECT:
        raise Difference("unexpected frozen project file")
    for name in ("Program.cs", PROBE + ".csproj"):
        shutil.copyfile(ROOT / "tests" / PROBE / name, host / name)
    shutil.copyfile(ROOT / "NuGet.Config", dest / "NuGet.Config")
    subprocess.run(["dotnet", "build", "-c", "Release", "--nologo", str(host),
                    "--configfile", str(dest / "NuGet.Config")], cwd=dest, check=True)
    dll = host / "bin" / "Release" / "net8.0" / (PROBE + ".dll")
    return dll, {"rules": digest, "project_sha256": project_hash,
                 "assembly_sha256": hashlib.sha256((dll.parent / "MingMo.Core.dll").read_bytes()).hexdigest()}


def capture(build_result, dest, baseline, args, old_save=None):
    dll, identity = build_result
    cmd = ["dotnet", str(dll), str(dest), baseline, str(args.seed), args.days]
    if old_save:
        cmd.append(str(old_save))
    result = subprocess.run(cmd, text=True, capture_output=True)
    if result.returncode:
        raise Difference(f"{baseline} probe failed ({result.returncode}): {result.stderr[:1200]}")
    if result.stdout.strip() != identity["rules"]:
        raise Difference("generated SourceIdentity does not match the inventoried source")


def snapshot(folder, day):
    data = json.loads((folder / f"{day}.json").read_bytes())
    if data["state"]["Day"] != day:
        raise Difference("probe emitted wrong day")
    return data


def audit(args, temp, report):
    base = build(args.base, temp / "base", True)
    candidate = build(args.candidate, temp / "candidate", False)
    report.update(base=base[1], candidate=candidate[1], runs={})
    changed = base[1]["rules"] != candidate[1]["rules"]
    for baseline in BASELINES:
        print(baseline, flush=True)
        run = report["runs"][baseline] = {"samples": []}
        old, new = (temp / baseline / name for name in ("base", "candidate"))
        capture(base, old, baseline, args)
        capture(candidate, new, baseline, args, old / "opening.save" if changed else None)
        run["cross_build_opening_rejected"] = True if changed else None
        for day in report["days"]:
            frozen, actual = snapshot(old, day), snapshot(new, day)
            if day == 0:
                run["options"] = frozen["options"]
                run["opening_sha256"] = frozen["opening_sha256"]
                run["behaviour_keys"] = [frozen["behaviourKey"], actual["behaviourKey"]]
            sample = {"day": day, "base": frozen["native"], "candidate": actual["native"]}
            run["samples"].append(sample)
            try:
                verify(frozen, actual, changed)
            except Difference as exc:
                raise Difference(f"{baseline} day {day} {exc}") from exc
            sample["matched"] = True


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", required=True, type=Path)
    parser.add_argument("--candidate", default=ROOT, type=Path)
    parser.add_argument("--out", required=True, type=Path, help="new private JSON report")
    parser.add_argument("--seed", type=int, default=0)
    parser.add_argument("--days", default=DEFAULT_DAYS, help="increasing comma-separated checkpoints starting at 0")
    args = parser.parse_args()
    if not re.fullmatch(r"0(,[1-9][0-9]*)+", args.days):
        parser.error("--days must include the opening and at least one later checkpoint")
    days = list(map(int, args.days.split(",")))
    if days != sorted(set(days)):
        parser.error("--days must be strictly increasing")
    report = {"frozen_reference": BASE_COMMIT, "seed": args.seed, "days": days,
              "scenario": "1640 standard, explicit baseline, daily steps, no interventions",
              "script_sha256": hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
              "probe_sha256": hashlib.sha256((ROOT / "tests" / PROBE / "Program.cs").read_bytes()).hexdigest(),
              "passed": False}
    with args.out.open("x", encoding="utf-8") as output:
        try:
            with tempfile.TemporaryDirectory() as temp:
                audit(args, Path(temp), report)
            report["passed"] = True
        except (ValueError, OSError, subprocess.CalledProcessError) as exc:
            report["error"] = str(exc)
            print(exc, file=sys.stderr)
        finally:
            json.dump(report, output, ensure_ascii=False, indent=2)
            output.write("\n")
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())

"""Offline V5 checks. From a checkout or a clean source export, run e.g.

  python -B tools/v5_workflow.py quick --out ../private
  python -B tools/v5_workflow.py v5 --out ../private
  python -B tools/v5_workflow.py extended --whole --days 731 --seeds 0 1 --out ../private
  python -B tools/v5_workflow.py legacy --base ../frozen-C --out ../private
  python -B tools/v5_workflow.py full --base ../frozen-C --core --out ../private

quick exercises the live CLI clock. v5 adds Python tests and no-argument V5
check projects. extended adds the four panel arms and a long timeline.
Matching panel data in --out/collections is reusable across auditor changes.
--no-cache forces a fresh private run without consulting that shared pool. legacy compares the four
released new-game paths against frozen C (1acc533f), inspects pr7-day33
and runs the P21 People cases. full combines extended and legacy. The costly
core_check core suite is opt-in. Its policy tests need Git installed and use
a temporary local index of the export, never checkout history.

Use --plan for exact step names and v5 --list-groups for mechanism groups. Python tests are separate by file.
--only python-v5 selects all of them. --only always keeps
identity first. Subsets have separate summary files and can prepare the same
cache for a later complete run. --keep-going collects independent failures.
Keep --out private. summary.json links to separate per-attempt logs, results
and raw reports. Reuse is per matching successful step, never a whole-tier
inference. SHA-256 checks detect damage. Protect the local index from
replacement alongside the evidence. Static inventory gives no simulation credit.
"""
from __future__ import annotations

import argparse
from dataclasses import dataclass
import hashlib
import json
import os
from pathlib import Path
import platform
import shlex
import subprocess
import sys
import tempfile
import time
import uuid

ROOT = Path(__file__).resolve().parents[1]
PY = ["python", "-B"]
CLI = "src/MingMo.Cli/bin/Release/net8.0/MingMo.Cli.dll"
# The observer assembly and its embedded tables can change independently of Core.
GEOGRAPHY_INPUTS = ("src/MingMo.Geography/", "tools/ming_admin/20261230/", "tools/ming_admin/periods.csv")
CLI_INPUTS = ("src/MingMo.Cli/", *GEOGRAPHY_INPUTS)
# Standalone historical probes with separate input contracts. V5AuditChecks
# runs through v5_audit, People cases through the explicit matrix below.
SPECIAL = {"Feedback", "IntakeFinance", "PrivateEmployment", "PrivatePay",
           "WageLivelihood", "WorkerFoodChoice", "V5Audit"}
# Files linked into several assemblies outside their own project directory.
# Keep changed-file selection and per-project reuse keyed to the same inputs.
FIXTURE_USERS = {
    "tests/Fixtures/DirectPost.cs": ("Justice", "Handover"),
    "tests/Fixtures/CreditIntents.cs": ("Commitment", "Bequest", "Estate", "DeskCalendar",
                                       "ContractDay", "Freight", "Handover", "Justice"),
}
# Required project stems, resolved against the same tier plan as exact names.
# Overlap is intentional. Only concrete steps reach the cache and receipts.
CHECK_GROUPS = {
    "autonomy": "Apprentice Hearth DeskCalendar GrainBuyer Kitchen WageUnit LocalChoice CarrierChoice DistrictChoice DisplacedChoice FieldDecision LeaseDecision CreditResponse PersonalWork",
    "relay": "Outstation PassageEcho Rescue Escort RelayTown Network RemoteClock Post",
    "grain": "GrainBuyer GrainMandate Granary MarketDay Freight Diet Ration Kitchen",
    "settlement": "HostNotice DisplacedChoice Settlement Labour PersonalWork Worksite WageUnit RelayTown",
    "water": "WaterTurn Basin Water Canal Soil FieldArea Sowing",
    "replay": "YearAudit Calendar Timeline Archive Whole Segment",
}
PEOPLE = {
    "Core": """arrival-status-day arrival-clock arrival-shift arrival-inquiry
        employment-clock employment-capacity employment-entry employment-settle
        employment-institutions employment-care employment-career employment-docket
        employment-income employment-justice employment-custody employment-frame
        employment-world daily-arrival-verification arrival-qualification arrival-daily-docket
        arrival-status-followup daily-wage-payment daily-wage-boundaries wage-custody
        arrival-joint-presence regional-shift day-checkpoint new-game-baseline integrated""",
    "Contact": "arrival-office arrival-work arrival-authority arrival-qualification",
    "Economy": "addressed-payroll-receipt addressed-payroll-daily addressed-paid-work addressed-payroll-settlement",
    "Nature": "p21-health p14-care-work-window arrival-presence arrival-office-booking",
    "Decision": "default",
}
COMMON = ("src/MingMo.Core/", "tools/v5_workflow.py", "tools/core_identity.py",
          "tools/core_source_inventory.py")
BUILD = ("dotnet", "build", "-c", "Release")
RUN = ("dotnet", "run", "-c", "Release", "--project")


@dataclass
class Step:
    name: str
    commands: list
    inputs: tuple = ()
    required: tuple = ()


def legacy():
    yield Step("audit", [[*PY, "tools/v5_audit.py", "--base", "{base}", "--candidate", ".",
                          "--out", "{out}/audit.json"]],
               ("tools/v5_audit.py", "tests/MingMo.V5AuditChecks/"), ("audit.json",))
    yield Step("pr7-inspection", [[*BUILD, "src/MingMo.Cli"],
                                  [*PY, "tools/check_opening_migration.py", "--cli", CLI]],
               (*CLI_INPUTS, "tools/check_opening_migration.py", "tests/MingMo.Tests/fixtures/"))
    for suite, cases in PEOPLE.items():
        project = "tests/MingMo.People" + suite + "Checks"
        for case in cases.split():
            cmd = [*RUN, project]
            if case != "default":
                cmd.extend(["--", "--" + case])
            commands, required = [cmd], ()
            if case == "arrival-work":
                cmd.append("--current")
            elif case == "arrival-inquiry":
                cmd.append("{out}/native")
                required = ("native/D300-closed.mms", "native/D302-inquiries.mms")
            elif case == "addressed-payroll-settlement":
                cmd.append("{out}/payroll")
                required = ("payroll/ordinary.json",)
                commands.append([*PY, project + "/verify_operating_cutoffs.py", "{out}/payroll/ordinary.json"])
            # Several People projects link fixtures from sibling projects.
            yield Step(suite + "-" + case, commands, ("tests/MingMo.People", "tests/MingMo.Tests/"), required)


def python_steps():
    files = sorted((ROOT / "tests").glob("test_v5_*.py"))
    # Synthetic exports without a test inventory keep the discovery probe.
    for file in files or [ROOT / "tests" / "test_v5_*.py"]:
        module = file.stem.removeprefix("test_v5_")
        name = "python-v5" if module == "*" else "python-" + module.replace("_", "-")
        cmd = [*PY, "-m", "unittest", "discover", "-s", "tests", "-p", file.name, "-v"]
        inputs = ("tests/" + file.name, "tools/v5_" + module + ".py")
        # Keep dependency-sensitive checks narrow. Unknown test files keep
        # the full export as inputs until their read sets are established.
        inputs += {
            "atlas": ("tools/atlas/",),
            "terrain": (),
            "workflow": (),
            "intake": ("tools/v5_select.py",),
            "panel": ("tests/MingMo.Panel/", "tools/v5_relays.py", "tools/v5_atlas.py", "tools/atlas/"),
            "relays": ("tests/MingMo.Panel/", "tools/v5_panel.py", "tools/v5_atlas.py", "tools/atlas/"),
            "shortages": ("tools/v5_shortages.py",),
            "compound": ("tests/MingMo.Compound/", "tools/v5_panel.py", "tools/v5_atlas.py", "tools/atlas/"),
            "skills": (".agents/skills/", "AGENTS.md", "policy/agent_documents.json", "tools/"),
        }.get(module, ("",))
        yield Step(name, [cmd], inputs)


def plan(args):
    yield Step("identity", [[*PY, "tools/core_identity.py"]])
    if args.tier != "legacy":
        yield Step("clock", [[*PY, "tools/v5_clock_probe.py"]], (*CLI_INPUTS, "tools/v5_clock_probe.py"))
    if args.tier in ("v5", "extended", "full"):
        yield from python_steps()
        for path in sorted((ROOT / "tests").glob("MingMo.*Checks")):
            name = path.name[len("MingMo."):-len("Checks")]
            if name in SPECIAL or name in {"People" + k for k in PEOPLE} or not any(path.glob("*.csproj")):
                continue
            project = "tests/" + path.name
            cmd = [*RUN, project]
            if name == "Timeline" and args.tier in ("extended", "full"):
                duration = getattr(args, "timeline_days", max(2, args.days))
                if duration is not None:  # archived plans may have used the short default
                    cmd.extend(["--", str(duration)])
            inputs = (project + "/",)
            if name in ("Geography", "District"):
                inputs += GEOGRAPHY_INPUTS
            inputs += tuple(source for source, users in FIXTURE_USERS.items() if name in users)
            yield Step(name + "Checks", [cmd], inputs)
    if args.tier in ("extended", "full"):
        suffix = "-whole" if args.whole else ""
        yield Step("panel", [[*PY, "tools/v5_panel.py", "--out", "{out}/panel",
                              "--days", str(args.days), "--seeds", *map(str, args.seeds),
                              *(["--whole"] if args.whole else [])]],
                   ("tools/v5_panel.py", "tools/v5_relays.py", "tests/MingMo.Panel/", "tools/v5_atlas.py", "tools/atlas/"), (f"panel/panel-{args.days}{suffix}.json",))
    if args.tier in ("legacy", "full"):
        yield from legacy()
    if args.core:
        index = ["git", "add", "-f", "--", ".", ":(exclude)**/bin/**", ":(exclude)**/obj/**"]
        yield Step("core", [["git", "init", "-q"], index, [*PY, "tools/core_check.py", "core"]], ("",))


def group_steps(group):
    return [project + "Checks" for project in CHECK_GROUPS[group].split()]


def selected(args):
    steps = list(plan(args))
    if args.only:
        names = set(args.only)
        for group in names.intersection(CHECK_GROUPS):
            names.remove(group)
            names.update(group_steps(group))
        if "python-v5" in names and any(s.name.startswith("python-") for s in steps):
            names.remove("python-v5")
            names.update(s.name for s in steps if s.name.startswith("python-"))
        missing = names.difference(s.name for s in steps)
        if missing:
            raise ValueError("unknown steps: " + ", ".join(sorted(missing)))
        steps = [s for s in steps if s.name == "identity" or s.name in names]
    return steps


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def key(obj):
    return hashlib.sha256(json.dumps(obj, sort_keys=True, separators=(",", ":")).encode()).hexdigest()


def inventory(root, *, frozen=False, copy=None):
    """Hash exactly the bytes copied. Exclude generated outputs and VCS data."""
    files = {}
    start = root / "src/MingMo.Core" if frozen else root
    if not start.is_dir():
        raise ValueError(f"missing source: {start}")

    def visit(folder):
        for path in sorted(folder.iterdir()):
            if path.name in {".git", "bin", "obj", "__pycache__", ".venv"} or path.suffix == ".pyc":
                continue
            if path.is_symlink():
                raise ValueError(f"unsupported source symlink: {path}")
            if path.is_dir():
                visit(path)
                continue
            rel = path.relative_to(root).as_posix()
            raw = path.read_bytes()
            files[rel] = hashlib.sha256(raw).hexdigest()
            if copy:
                target = copy / rel
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(raw)

    visit(start)
    return files


def runtime(root, env, core):
    def version(*cmd):
        return subprocess.check_output(cmd, cwd=root, env=env, text=True).strip()

    info = version("dotnet", "--info").replace(str(root), "{source}")
    return dict(python=sys.version, platform=platform.platform(), machine=platform.machine(),
                sdk=version("dotnet", "--version"), dotnet_info=key(info),
                git=version("git", "--version") if core else None,
                settings=key({k: v for k, v in env.items() if k.startswith(
                    ("DOTNET_", "COMPlus_", "MSBUILD", "NUGET_", "LANG", "LC_", "TZ"))}))


def write(path, obj):
    temp = path.with_name(uuid.uuid4().hex + ".tmp")
    temp.write_text(json.dumps(obj, indent=2, ensure_ascii=False) + "\n", encoding="utf8")
    temp.replace(path)


def artifacts(folder):
    files = {}
    for path in sorted(folder.rglob("*")):
        if path.is_symlink():
            raise ValueError(f"evidence symlink: {path}")
        if path.is_file() and path != folder / "result.json":
            files[path.relative_to(folder).as_posix()] = digest(path)
    return files


def reuse(out, fingerprint, step):
    try:
        index = json.loads((out / "cache" / fingerprint).read_bytes())
        folder = out / "runs" / uuid.UUID(hex=index["id"]).hex
        result = folder / "result.json"
        raw = result.read_bytes()
        if folder.is_symlink() or hashlib.sha256(raw).hexdigest() != index["sha256"]:
            return None
        row = json.loads(raw)
        if (row["fingerprint"] == fingerprint and row["name"] == step.name and row["commands"] == step.commands
                and type(row["exit_code"]) is int and row["exit_code"] == 0
                and row["files"] == artifacts(folder) and "run.log" in row["files"]
                and all(p in row["files"] for p in step.required)):
            return folder, row
    except (KeyError, TypeError, AttributeError, ValueError, OSError):
        pass


def validate_outputs(step, folder):
    for name in step.required:
        if not (folder / name).is_file() or not (folder / name).stat().st_size:
            raise ValueError(f"missing evidence: {name}")
    if step.name == "audit":
        report = json.loads((folder / "audit.json").read_bytes())
        runs, days = report["runs"], report["days"]
        expected = {"daily-livelihood-v1", "daily-qualification-v2", "daily-employment-v3", "monthly-legacy"}
        if (report["passed"] is not True or set(runs) != expected or len(days) < 2 or days[0] != 0
                or any([s["day"] for s in run["samples"] if s["matched"] is True] != days
                       for run in runs.values())):
            raise ValueError("incomplete frozen comparison")


def execute(step, source, env, folder, fingerprint):
    folder.mkdir(mode=0o700)
    start = time.monotonic()
    with (folder / "run.log").open("xb") as log:
        code = 0
        for cmd in step.commands:
            args = [arg.replace("{out}", str(folder)).replace("{base}", str(source.parent / "base"))
                    for arg in cmd]
            if args[0] == "python":
                args[0] = sys.executable
            log.write(("$ " + shlex.join(cmd) + "\n").encode())
            log.flush()
            try:
                code = subprocess.run(args, cwd=source, env=env, stdout=log, stderr=subprocess.STDOUT).returncode
            except OSError as exc:
                log.write(str(exc).encode())
                code = 2
            if code:
                break
        if not code:
            try:
                validate_outputs(step, folder)
            except (ValueError, KeyError, TypeError, OSError) as exc:
                log.write(f"Invalid evidence: {exc}\n".encode())
                code = 1
    row = dict(name=step.name, commands=step.commands, fingerprint=fingerprint, exit_code=code,
               seconds=round(time.monotonic() - start, 3), files=artifacts(folder))
    write(folder / "result.json", row)
    return row


def run(args, steps, work, report):
    out, source = args.out, work / "source"
    env = os.environ | {"DOTNET_CLI_TELEMETRY_OPTOUT": "1", "DOTNET_NOLOGO": "1", "PYTHONOPTIMIZE": "0",
                        "PYTHONDONTWRITEBYTECODE": "1", "PYTHONNOUSERSITE": "1"}
    for name in ("PYTHONPATH", "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "MINGMO_V5_PANEL_CACHE"):
        env.pop(name, None)
    files = inventory(ROOT, copy=source)
    base = inventory(args.base, frozen=True, copy=work / "base") if args.base else None
    versions = runtime(source, env, args.core)
    report.update(source_sha256=key(files), base_sha256=key(base) if base else None, runtime=versions)
    failures = []
    pending = {}
    for step in steps:
        inputs = {p: sha for p, sha in files.items() if p.startswith(COMMON + step.inputs)
                  or p.lower().endswith((".props", ".targets", "nuget.config", "global.json"))}
        fingerprint = key([step.name, step.commands, step.required, inputs, base if step.name == "audit" else None,
                           versions if step.name == "core" else versions | {"git": None}])
        match = None if args.no_cache else reuse(out, fingerprint, step)
        reused = match is not None
        if reused:
            folder, row = match
            print("REUSE", step.name, flush=True)
        else:
            folder = out / "runs" / uuid.uuid4().hex
            print("RUN", step.name, folder / "run.log", flush=True)
            step_env = env
            if step.name == "panel" and not args.no_cache:
                # Scope raw data to one execution environment. Only the collector
                # may read or write it, never a nested test or an unrelated step.
                raw = out / "collections" / key(versions | {"git": None})
                step_env = env | {"MINGMO_V5_PANEL_CACHE": str(raw)}
            row = execute(step, source, step_env, folder, fingerprint)
        rel = folder.relative_to(out).as_posix()
        receipt = digest(folder / "result.json")
        report["steps"].append(dict(**row, reused=reused, result=rel + "/result.json",
                                    result_sha256=receipt, log=rel + "/run.log"))
        if not row["exit_code"] and step.name == "panel":
            runs = json.loads((folder / step.required[0]).read_bytes())["runs"]
            report["collections"] = dict(
                sampled=0 if reused else sum(not r["collection_reused"] for r in runs),
                rechecked=0 if reused else sum(r["collection_reused"] for r in runs),
                cached_reports=len(runs) if reused else 0)
            print("COLLECTIONS", json.dumps(report["collections"]), flush=True)
        if row["exit_code"]:
            # A failed forced rerun supersedes any older success for this input.
            (out / "cache" / fingerprint).unlink(missing_ok=True)
            failures.append(f"{step.name} exited {row['exit_code']}, see {folder / 'run.log'}")
            if not args.keep_going or step.name == "identity":
                break
            continue
        if not reused:
            pending[fingerprint] = dict(id=folder.name, sha256=receipt)
    if (selected(args) != steps or inventory(ROOT) != files or inventory(source) != files
            or runtime(source, env, args.core) != versions
            or args.base and (inventory(args.base, frozen=True) != base or inventory(work / "base", frozen=True) != base)):
        raise ValueError("source or runtime changed during verification")
    for fingerprint, index in pending.items():
        write(out / "cache" / fingerprint, index)
    for row in report["steps"]:
        if row["name"] in ("audit", "core", "pr7-inspection"):
            report[row["name"]] = "failed" if row["exit_code"] else "reused" if row["reused"] else "passed"
    if failures:
        raise ValueError("\n".join(failures))
    report["passed"] = True


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("tier", choices=("quick", "v5", "extended", "legacy", "full"))
    parser.add_argument("--plan", action="store_true", help="print only, no SDK or output required")
    parser.add_argument("--out", type=Path, help="private evidence directory outside both source trees")
    parser.add_argument("--no-cache", action="store_true", help="force fresh evidence, then update the index")
    parser.add_argument("--base", type=Path, help="frozen C export required for legacy/full")
    parser.add_argument("--core", action="store_true", help="also run expensive core_check core (legacy/full)")
    parser.add_argument("--days", type=int, help="panel and timeline length (default 731 from Jan 1627, timeline min 2)")
    parser.add_argument("--whole", action="store_true", help="enable linked regional ledgers for the panel")
    selection = parser.add_mutually_exclusive_group()
    selection.add_argument("--only", nargs="+", help="mix step names and groups without a tier receipt")
    selection.add_argument("--list-groups", action="store_true", help="list required check steps by group (v5, extended, full)")
    parser.add_argument("--keep-going", action="store_true", help="continue on independent failures after identity")
    parser.add_argument("--seeds", type=int, nargs="+", help="panel seeds (default 0)")
    args = parser.parse_args(argv)
    if args.tier not in ("legacy", "full") and (args.base or args.core):
        parser.error("--base and --core are for legacy/full")
    if args.tier not in ("extended", "full") and (args.days is not None or args.seeds or args.whole):
        parser.error("--days, --seeds and --whole are for extended/full")
    args.days = 731 if args.days is None else args.days
    args.seeds = args.seeds or [0]
    if args.days < 1 or min(args.seeds) < 0:
        parser.error("expected positive days and nonnegative seeds")
    if args.list_groups:
        args.only = list(CHECK_GROUPS)
    try:
        steps = selected(args)
    except ValueError as exc:
        parser.error(str(exc))
    if args.list_groups:
        for group in CHECK_GROUPS:
            print(group, *group_steps(group))
        return 0
    if args.plan:
        for step in steps:
            for cmd in step.commands:
                print(step.name, shlex.join(cmd))
        return 0
    if not args.out or (args.tier in ("legacy", "full") and not args.base):
        parser.error("provide --out and, for legacy/full, --base")
    args.out = args.out.resolve()
    if any(args.out.is_relative_to(root.resolve()) for root in (ROOT, args.base) if root):
        parser.error("--out must be outside the source trees")
    summary = args.out / ("subset-" + key([s.name for s in steps])[:16] + ".json" if args.only else "summary.json")
    report = {"tier": args.tier, "complete_tier": not bool(args.only), "passed": False, "audit": "not_run", "pr7-inspection": "not_run",
              "core": "not_run", "planned": [step.name for step in steps], "steps": []}
    try:
        args.out.mkdir(mode=0o700, parents=True, exist_ok=True)
        for name in ("runs", "cache", "history"):
            if (args.out / name).is_symlink():
                parser.error(f"unsafe evidence path: {args.out / name}")
            (args.out / name).mkdir(mode=0o700, exist_ok=True)
        try:
            with tempfile.TemporaryDirectory(dir=args.out) as temp:
                run(args, steps, Path(temp), report)
        except (OSError, ValueError, subprocess.CalledProcessError) as exc:
            report["error"] = str(exc)
            print(exc, file=sys.stderr)
        rows = report["steps"]
        reused = [row for row in rows if row["reused"]]
        report["metrics"] = dict(planned=len(steps), executed=len(rows)-len(reused),
                                 reused=len(reused), failed=sum(row["exit_code"] != 0 for row in rows),
                                 skipped=len(steps)-len(rows), prior_seconds=round(sum(r["seconds"] for r in reused),3))
        report["attempt"] = uuid.uuid4().hex
        write(args.out / "history" / (report["attempt"] + ".json"), report)
        write(summary, report)
        print("STEPS", json.dumps(report["metrics"]))
    except OSError as exc:
        parser.error(str(exc))
    print("PASS" if report["passed"] else "FAILED", summary)
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())

"""Suggest a local V5 subset from changed files. Examples from the source root:

  python -B tools/v5_select.py src/MingMo.Core/World.ContinuityDiet.cs
  python -B tools/v5_select.py --since HEAD
  python -B tools/v5_select.py --since main --run --out ../private

Paths are repository-relative files (including deletions). No Git is needed
for explicit paths. --since adds the net changes from REV to the current
worktree and non-ignored untracked files. No merge base is inferred.
Only --run executes the subset. This heuristic never certifies a full tier,
legacy compatibility, or checks outside the workflow's v5 plan.
"""
from __future__ import annotations

import argparse
import os
from pathlib import PurePosixPath, PureWindowsPath
import shlex
import subprocess

if __package__:
    from . import v5_workflow as workflow
else:
    import v5_workflow as workflow


# Continuity folders and World.Continuity*.cs share these domain names.
# Each row lists concrete direct and downstream probes, without transitive
# expansion (e.g. a diet edit exercises work allocation but not every trade).
NEIGHBOURS = {
    "Administration": "Administration Office Duty Labour",
    "Appointments": "Office Officeholder Duty Labour",
    "Bequest": "Bequest Estate Kin",
    "Canal": "Canal Freight Labour MarketDay ContractDay Access",
    "Compact": "Compact Post MarketDay",
    "Contracts": "ContractDay Duty Labour Justice Canal",
    "CreditTime": "CreditTime Tender ContractDay",
    "Craft": "Craft Origin Worksite Trade",
    "Diet": "Diet Nutrition Labour Worksite",
    "Duties": "Duty Office Labour",
    "Estate": "Estate Household Kin",
    "Exposure": "Exposure Outdoor Health Worksite",
    "Faculty": "Faculty Teaching Officeholder Justice Labour",
    "Foreign": "Foreign Trade Freight Network",
    "Freight": "Freight Canal MarketDay Trade SharedRoad",
    "Gardens": "Garden GardenRegion Sowing Water Diet",
    "Grain": "Freight MarketDay Granary Diet GrainMandate GrainBuyer Introduction",
    "Granary": "Granary Relief MarketDay",
    "Health": "Health Treatment Labour Age",
    "Households": "Household Vitality Diet Labour SocialDay Kin Teaching",
    "Introductions": "Introduction MarketDay Granary Post Officeholder",
    "Handover": "Handover Justice Officeholder Office Duty",
    "Justice": "Justice ContractDay Officeholder Compact Duty Handover",
    "Kin": "Kin Household Estate",
    "Labour": "Labour Diet Worksite Canal",
    "Mutual": "Mutual Household SocialDay",
    "Nutrition": "Nutrition Diet Labour Worksite",
    "Office": "Office Officeholder Duty Labour Canal",
    "Post": "Post Compact MarketDay Access Network",
    "Production": "Worksite Labour Craft Water Wear Sowing FieldArea",
    "Projects": "ProjectDay Worksite Labour",
    "Provision": "Diet Nutrition Labour Worksite",
    "Rations": "Ration Granary Diet Nutrition Household Kitchen Worksite FieldArea SocialDay Kin Teaching",
    "Relief": "Relief Granary MarketDay",
    "Resources": "Resource Craft Worksite",
    "Settlement": "Settlement Labour ProjectDay Household Whole",
    "TransitNutrition": "TransitNutrition Age Nutrition Freight Whole",
    "Soil": "Soil Water Worksite Basin",
    "Sowing": "Sowing FieldArea Garden GardenRegion Worksite Labour Water Diet",
    "Teaching": "Teaching Officeholder Labour Faculty",
    "Tender": "Tender MarketDay Trade",
    "Trade": "Trade Origin Freight MarketDay Tender Wear Access",
    "Treatment": "Treatment Health Labour",
    "Vitals": "Vital Vitality Age Household",
    "Warning": "Warning Health Water Exposure Settlement Labour Post",
    "Water": "Water FieldArea Soil Worksite Warning Reach Basin Compound",
    "Wear": "Wear Trade Worksite Household",
}
ALIASES = {"Appointment": "Appointments", "Resource": "Resources", "Vital": "Vitals"}
# Shared decisions cross the local domain boundaries above. Keep the replay
# guards for standalone World files and previously unclassified domains.
SHIFT_READERS = ("Carrier CarrierChoice PersonalWork Household Labour Worksite Diet Canal "
                 "Freight RelayTown Outstation Settlement Tender FieldArea CrewHands Escort Rescue")
ABILITY_READERS = ("Age Vital Vitality Nutrition TransitNutrition Household Kitchen Ration Diet "
                   "Labour Worksite Carrier CarrierChoice PersonalWork GrainBuyer GrainMandate "
                   "Treatment SocialDay Kin Teaching Health Introduction Faculty CrewHands Rescue")
PURCHASE_READERS = ("GrainBuyer GrainMandate Introduction MarketDay Freight Trade CreditTime "
                    "CreditResponse ContractDay Tender Relief Granary ProjectDay")
# One payer, one set of existing duties, three ways to commit new resources.
# Include the other readers even for edits outside the monthly clearing.
AUTHORITY = ("CommitmentChecks", "DispatchAuthorityChecks", "WageAuthorityChecks")
GUARDS = "World Timeline Whole Segment Archive Calendar"


def since(revision):
    def git(*args):
        return subprocess.check_output(["git", *args], cwd=workflow.ROOT)

    if git("rev-parse", "--show-prefix").strip():
        raise ValueError("expected the source root to be the Git worktree root")
    commit = git("rev-parse", "--verify", "--end-of-options", revision + "^{commit}").strip().decode()
    # Treat moves as delete + add so both domains are checked.
    tracked = git("diff", "--name-only", "--no-renames", "-z", commit, "--")
    others = git("ls-files", "--others", "--exclude-standard", "-z")
    return [os.fsdecode(raw) for raw in (tracked + others).split(b"\0") if raw]


def relative(name):
    path = PurePosixPath(name.replace("\\", "/"))
    if (not path.parts or path.is_absolute() or PureWindowsPath(name).drive
            or ".." in path.parts or "\0" in name):
        raise ValueError(f"expected repository-relative file: {name!r}")
    return path


def probes(path, available):
    def python_checks(*modules):
        steps = ["python-" + module.replace("_", "-") for module in modules]
        return steps if all(name in available for name in steps) else ["python-v5"]

    if path.as_posix() in workflow.FIXTURE_USERS:
        users = workflow.FIXTURE_USERS[path.as_posix()]
        return "shared controlled fixture", [name + "Checks" for name in users]
    if path.parts[:2] == ("tests", "MingMo.Compound") or path.as_posix() == "src/MingMo.Core/Continuity/CompoundExperiment.cs":
        return "compound pressure and receipts", ["CompoundChecks", *python_checks("compound")]
    if path.parts[0] == "tests":
        if len(path.parts) >= 3 and path.parts[1].startswith("MingMo."):
            project = path.parts[1].removeprefix("MingMo.")
            if project.endswith("Checks") and project in available:
                return "changed check project", [project]
        if path.match("tests/test_v5_*.py"):
            return "V5 test", python_checks(path.stem.removeprefix("test_v5_"))
        if path.parts[1:2] == ("MingMo.Panel",):
            return "panel", python_checks("panel", "relays")
        if path.parts[1:2] == ("observations",):
            return "observation catalog", python_checks("sources")
        if path.parts[1:2] == ("MingMo.Tests",):
            return "prior evidence", python_checks("coverage")
        return "no direct v5 project, review separately", ["identity"]

    if path.parts[:2] == (".agents", "skills") or path.as_posix() in ("AGENTS.md", "policy/agent_documents.json"):
        return "project Skills", python_checks("skills")
    if (path.parts[:2] == ("tools", "atlas") or path.as_posix() in ("tools/v5_atlas.py", "tools/v5_terrain.py") or
            path.parts[:3] == ("src", "MingMo.Core", "Spatial") or
            path.parts[:2] == ("src", "MingMo.Core") and path.stem in
            ("World.Map", "World.MapCalendar", "World.MapBookings", "World.PlaceHistory", "World.TravelCalendar", "Geography")):
        return "geographic movement and authority", [
            *python_checks("atlas", "terrain", "panel"), "AtlasChecks", "TerrainChecks", "DriverChecks",
            "NetworkChecks", "CargoMapChecks", "AccessChecks", "SharedRoadChecks", "PlaceHistoryChecks", "WholeChecks", "clock"]
    if path.as_posix() == "tools/v5_clock_probe.py":
        return "clock probe", ["clock"]
    if path.as_posix() in ("docs/V5Domains.csv", "docs/V5Coverage.csv", "tools/v5_coverage.py"):
        return "coverage inventory", python_checks("coverage", "time_scope", "clock_audit")
    if path.as_posix() in ("docs/V5TimeScope.csv", "tools/v5_time_scope.py"):
        return "time inventory", python_checks("time_scope", "clock_audit")
    if path.as_posix() == "docs/V5CurrentClock.csv":
        return "clock inventory", python_checks("clock_audit")
    if path.as_posix() == "tools/v5_calendar.py":
        return "calendar generator", ["CalendarChecks"]
    if path.as_posix() in ("tools/v5_panel.py", "tools/v5_relays.py"):
        return "panel and relay audit", python_checks("panel", "relays")
    if path.match("tools/v5_*.py"):
        return "V5 tool", python_checks(path.stem.removeprefix("v5_"))
    if path.suffix.lower() in (".md", ".rst", ".txt") or (
            path.parts[0] == "docs" and path.suffix in (".csv", ".json")):
        return "documentation", ["identity"]

    domain = None
    core_source = path.parts[:2] == ("src", "MingMo.Core") and path.suffix == ".cs"
    if core_source:
        if len(path.parts) == 5 and path.parts[2] == "Continuity":
            domain = path.parts[3]
        elif len(path.parts) == 3 and path.stem.startswith("World.Continuity"):
            domain = path.stem.removeprefix("World.Continuity")
    domain = ALIASES.get(domain, domain)
    critical = any(word in path.stem.lower() for word in ("right", "save", "archive", "checkpoint"))
    names = [name + "Checks" for name in NEIGHBOURS.get(domain, "").split()]
    if domain and domain + "Checks" in available and domain + "Checks" not in names:
        names.append(domain + "Checks")
    if core_source:
        if domain in ("Transport", "Labour", "Households") or path.stem in (
                "World.CarrierChoice", "World.Carriers", "World.WorkTime", "World.LandingShifts"):
            names.extend(name + "Checks" for name in SHIFT_READERS.split())
        if domain in ("Households", "Health", "Nutrition", "Vitals", "TransitNutrition") or path.stem in (
                "World.HouseholdCare", "World.Continuity", "World.Ability"):
            names.extend(name + "Checks" for name in ABILITY_READERS.split())
        if domain == "Authority" or path.stem in (
                "World.Commitments", "World.CommitmentClearing", "World.CreditApplications",
                "World.Authority", "World.RegionalAuthority",
                "World.ContinuityCustody", "World", "Economy", "RegionalMarkets",
                "PrivateCredit", "PublicWorks", "World.Depth", "World.WorkingCapital"):
            names.extend(name + "Checks" for name in PURCHASE_READERS.split())
            names.extend(AUTHORITY)
        elif domain in ("Grain", "Trade", "Foreign", "Contracts"):
            names.append("CommitmentChecks")
        elif domain in ("Canal", "Relief") or path.stem in (
                "World.WageAuthority", "World.DispatchAuthority", "World.PrivateEmployment",
                "World.EmploymentFood", "World.WorkerFood", "World.LandingOrders",
                "World.GrainBuyer", "World.GrainMandate", "Nonfarm"):
            names.extend(AUTHORITY)
    if domain in NEIGHBOURS and not critical:
        return f"{domain} and neighbours", list(dict.fromkeys(names))

    # Shared inputs keep the clock/archive checks as well as the crop witness.
    if path.parts[:2] == ("src", "MingMo.Core") and path.stem in (
            "World.Kitchen", "World.DailyHouseholdFood", "LandTenure", "RegionalProduction"):
        names.extend(["RationChecks", "KitchenChecks", "FieldAreaChecks", "WorksiteChecks"])
    if path.parts[:2] == ("src", "MingMo.Core") and path.stem in ("World.Kitchen", "World.DailyHouseholdFood"):
        names.extend(["SocialDayChecks", "KinChecks", "TeachingChecks"])
    if path.parts[:2] == ("src", "MingMo.Core") and path.stem in ("World.GrainBuyer", "World.GrainMandate"):
        names.extend(["GrainBuyerChecks", "IntroductionChecks", "GrainMandateChecks"])
    names.extend(["clock", *python_checks("coverage", "time_scope")])
    names.extend(name + "Checks" for name in GUARDS.split())
    return "shared or unclassified change", list(dict.fromkeys(names))


def select(files):
    plan = [step.name for step in workflow.plan(argparse.Namespace(tier="v5", core=False, only=None))]
    if "python-v5" not in plan and hasattr(workflow, "python_steps"):
        plan.append("python-v5")  # explicit --only alias for all Python tests
    selected = {"identity"}
    reasons = []
    for path in sorted(set(map(relative, files))):
        why, names = probes(path, plan)
        selected.update(names)
        reasons.append(f"{str(path)!r} ({why}) -> {', '.join(names)}")
    if "python-v5" in selected:
        selected = {name for name in selected if not name.startswith("python-")} | {"python-v5"}
    missing = selected.difference(plan)
    if missing:
        raise ValueError("missing v5 steps: " + ", ".join(sorted(missing)))
    return [name for name in plan if name in selected], reasons


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("paths", nargs="*")
    parser.add_argument("--since", metavar="REV")
    parser.add_argument("--run", action="store_true")
    parser.add_argument("--keep-going", action="store_true", help="collect independent failures")
    parser.add_argument("--out")
    args = parser.parse_args(argv)
    if not args.paths and not args.since:
        parser.error("provide file paths or --since REV")
    if args.run and not args.out:
        parser.error("--run requires --out outside the source tree")
    try:
        names, reasons = select(args.paths + (since(args.since) if args.since is not None else []))
    except (ValueError, OSError, subprocess.CalledProcessError) as exc:
        parser.error(str(exc))
    print("V5 subset only (identity always included)")
    print("\n".join(reasons) or "No changed files")
    command = ["v5", "--out", args.out or "../private", "--only", *names]
    if args.keep_going:
        command.append("--keep-going")
    print(shlex.join(["python", "-B", "tools/v5_workflow.py", *command]), flush=True)
    return workflow.main(command) if args.run else 0


if __name__ == "__main__":
    raise SystemExit(main())

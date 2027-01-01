"""Run the project's existing deterministic checks without a hosted runner."""
from __future__ import annotations

import argparse
import os
from pathlib import Path
import subprocess
import sys

CLI = "src/MingMo.Cli/bin/Release/net8.0/MingMo.Cli.dll"
TESTS = "tests/MingMo.Tests"
FIXTURE = TESTS + "/fixtures/pr7-day33.json"


def steps(tier: str, py: str) -> list[list[str]]:
    cli = ["dotnet", "build", "-c", "Release", "src/MingMo.Cli"]
    identity = [py, "tools/core_identity.py"]
    if tier == "smoke":
        return [cli, identity]
    return [
        ["dotnet", "build", "-c", "Release", TESTS],
        cli,
        [py, "tools/agent_policy.py", "lint"],
        identity,
        [py, "tools/ming_admin/check.py"],
        [py, "tools/ming_admin/centres.py"],
        ["dotnet", "run", "-c", "Release", "--project", "tests/MingMo.DistrictChecks"],
        ["dotnet", "run", "-c", "Release", "--project", "tests/MingMo.GeographyChecks"],
        # Review changed entry points and run the actual World decisions.
        [py, "tools/v6_commitments.py", "--check"],
        ["dotnet", "run", "-c", "Release", "--project", "tests/MingMo.CommitmentChecks"],
        ["dotnet", "run", "-c", "Release", "--project", "tests/MingMo.DispatchAuthorityChecks"],
        ["dotnet", "run", "-c", "Release", "--project", "tests/MingMo.WageAuthorityChecks"],
        # Ordinary meal, land and labor choices can invalidate one another
        # even when every legacy opening and monthly fixture still agrees.
        ["dotnet", "run", "-c", "Release", "--project", "tests/MingMo.FieldAreaChecks"],
        ["dotnet", "run", "-c", "Release", "--project", "tests/MingMo.WorksiteChecks",
         "--", "precision", "spare"],
        ["dotnet", "run", "-c", "Release", "--project", "tests/MingMo.HouseholdChecks",
         "--", "participation"],
        ["dotnet", "run", "-c", "Release", "--project", "tests/MingMo.GrainMandateChecks",
         "--", "presentation"],
        ["dotnet", "run", "-c", "Release", "--project", "tests/MingMo.NutritionChecks"],
        ["dotnet", "run", "-c", "Release", "--project", "tests/MingMo.CarrierChoiceChecks"],
        [py, "tools/check_opening_migration.py", "--cli", CLI],
        [py, TESTS + "/verify_cli.py", "--cli", CLI, "--legacy", FIXTURE, "--timeout", "120"],
        [py, TESTS + "/verify_reference.py", "--cli", CLI],
        [py, "-B", "-m", "unittest", "discover", "-s", TESTS, "-p", "test_world_reference_query.py", "-q"],
        [py, "-B", "-m", "unittest", "discover", "-s", "tests", "-q"],
        ["dotnet", "run", "--no-build", "-c", "Release", "--project", TESTS],
    ]


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tier", choices=("smoke", "core"))
    parser.add_argument("--plan", action="store_true", help="Print commands, run nothing.")
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    args = parser.parse_args()
    plan = steps(args.tier, "python" if args.plan else sys.executable)
    if args.plan:
        for cmd in plan:
            print(" ".join(cmd))
        return 0
    root = args.root.resolve()
    if not ((root / "src/MingMo.Cli/MingMo.Cli.csproj").is_file() and (root / "tools/core_identity.py").is_file()):
        parser.error("--root must contain the MingMo checkout")
    env = os.environ | {"DOTNET_CLI_TELEMETRY_OPTOUT": "1", "PYTHONDONTWRITEBYTECODE": "1",
                        "DOTNET_GENERATE_ASPNET_CERTIFICATE": "false"}
    print(f"CHECK {args.tier} | Python {sys.version.split()[0]} | {sys.platform}", flush=True)
    for index, cmd in enumerate(plan, 1):
        print(f"START {index}/{len(plan)}: {' '.join(cmd)}", flush=True)
        try:
            result = subprocess.run(cmd, cwd=root, env=env, check=False)
        except OSError as error:
            print(f"BLOCKED: {error}", file=sys.stderr)
            return 2
        print(f"EXIT {result.returncode}: step {index}/{len(plan)}", flush=True)
        if result.returncode:
            print(f"NOT_RUN: {len(plan) - index} later steps", flush=True)
            return result.returncode if 0 < result.returncode < 126 else 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

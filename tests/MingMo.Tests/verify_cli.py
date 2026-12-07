"""Drive the actual .NET CLI; contains no world rules or Python world imports."""
import argparse
import hashlib
import json
import os
import platform
from pathlib import Path
import re
import subprocess
import tempfile


def require(condition, message):
    if not condition:
        raise AssertionError(message)


def validate(value, day=None, seed=None):
    require(isinstance(value, dict), "CLI must output a JSON object")
    require(value.get("details") is False, "default CLI must stay in the aggregate gate")
    for key in ("day", "seed", "start_year"):
        require(type(value.get(key)) is int, "missing integral " + key)
    if day is not None:
        require(value["day"] == day, "wrong actual day")
    if seed is not None:
        require(value["seed"] == seed, "wrong actual seed")
    require(re.fullmatch(r"[0-9a-fA-F]{64}", value.get("state_sha256", "")) is not None,
            "missing full world-state fingerprint")
    require(len(value.get("regions", {})) > 7, "official macro geography must exceed seven fixtures")
    require(len(value.get("treasuries", {})) >= 3, "several independently held treasuries are required")
    for account in value["regions"].values():
        for asset in ("people", "grain", "silver"):
            require(type(account.get(asset)) is int and account[asset] >= 0, "invalid actual regional asset")
    for silver in value["treasuries"].values():
        require(type(silver) is int and silver >= 0, "invalid actual public cash")
    return value


def actual_projection(value):
    return {"regions": value["regions"], "treasuries": value["treasuries"],
            "private_holders": value.get("private_holders", {})}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cli", required=True, type=Path, help="actual compiled MingMo.Cli.dll")
    parser.add_argument("--dotnet", default="dotnet", help="installed dotnet executable")
    parser.add_argument("--legacy", type=Path, help="optional authentic earlier-edition archive to reject explicitly")
    parser.add_argument("--output", type=Path, help="optional JSON evidence path")
    parser.add_argument("--timeout", type=int, default=60)
    parser.add_argument("--raw-dir", type=Path, help="new raw stdout/stderr evidence directory")
    parser.add_argument("--corridor", nargs=2, default=("jianghuai", "shuntian"))
    args = parser.parse_args()
    require(args.cli.is_file(), "compiled .NET CLI does not exist: " + str(args.cli))
    command = [args.dotnet, str(args.cli.resolve())]
    env = dict(os.environ, OPENAI_API_KEY="", ANTHROPIC_API_KEY="",
               DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1",
               DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1")
    runs = []
    cli_sha256 = hashlib.sha256(args.cli.read_bytes()).hexdigest()
    core = args.cli.resolve().with_name("MingMo.Core.dll")
    core_sha256 = hashlib.sha256(core.read_bytes()).hexdigest() if core.is_file() else None
    if args.raw_dir:
        args.raw_dir.mkdir(parents=True, exist_ok=True)

    def run(options, *, reject=False, world_output=True):
        result = subprocess.run(command + list(options), input="", capture_output=True,
                                text=True, encoding="utf-8", env=env, timeout=args.timeout)
        record = {"arguments": list(options), "exit_code": result.returncode,
                  "stdout_sha256": hashlib.sha256(result.stdout.encode("utf-8")).hexdigest()}
        runs.append(record)
        if args.raw_dir:
            name = "run-%03d" % len(runs)
            with (args.raw_dir / (name + ".stdout")).open("x", encoding="utf-8") as stream:
                stream.write(result.stdout)
            with (args.raw_dir / (name + ".stderr")).open("x", encoding="utf-8") as stream:
                stream.write(result.stderr)
            record["raw_stdout"] = name + ".stdout"
            record["raw_stderr"] = name + ".stderr"
        if reject:
            require(result.returncode != 0, "CLI accepted unsupported/corrupt archive")
            require(bool(result.stderr.strip() or result.stdout.strip()), "archive rejection must be visible")
            return result
        require(result.returncode == 0, "CLI failed: " + result.stderr[-3000:])
        try:
            parsed = json.loads(result.stdout)
            return validate(parsed) if world_output else parsed
        except json.JSONDecodeError as error:
            raise AssertionError("CLI stdout is not standalone UTF-8 JSON: " + result.stdout[:1000]) from error

    source_opening = run(["--content-pack"], world_output=False)
    default = run([])
    require(default["details"] is False, "no-argument CLI enables details")
    reference = validate(run(["--seed", "0", "--start-year", "1640", "--day", "720", "--no-history"]), 720, 0)
    repeated = run(["--seed", "0", "--start-year", "1640", "--day", "720", "--no-history"])
    require(reference == repeated, "same opening/process inputs must produce identical actual output")
    opening = run(["--seed", "0", "--start-year", "1640", "--day", "0", "--no-history"])
    audited = run(["--seed", "0", "--start-year", "1640", "--day", "720", "--no-history", "--audit"])
    audit = audited.get("audit")
    require(isinstance(audit, dict), "independent custody checks need the actual raw audit export")
    pools = list(audit["FlowPools"].values())
    moving = [p for p in pools if p["Status"] == "in_transit"]
    def held_cash(row):
        return sum(a["silver"] for a in row["regions"].values()) + sum(row["treasuries"].values()) + sum(a["silver"] for a in row.get("private_holders", {}).values())
    require(held_cash(audited) + sum(p["Silver"] for p in moving) == held_cash(opening),
            "independent all-holder cash plus actual escrow/transit does not conserve")
    regions = list(audited["regions"].values())
    batches = list(audit["Batches"].values())
    births = sum(r["Births"] for b in batches for r in b["Regions"].values())
    deaths = sum(r["Deaths"] for b in batches for r in b["Regions"].values())
    require(sum(r["people"] for r in regions) + sum(p["People"] for p in moving) - births + deaths == sum(r["people"] for r in opening["regions"].values()),
            "independent resident/in-transit/birth/death population identity failed")
    private_ids = set(audited.get("private_holders", {}))
    private_grain = sum(p["Grain"] for p in pools if p["Status"] == "settled" and p["Destination"] in private_ids) - sum(p["Grain"] for p in pools if p["Origin"] in private_ids)
    require(sum(r["grain"] - r["produced"] + r["consumed"] for r in regions) + private_grain + sum(p["Grain"] for p in moving) == sum(r["grain"] for r in opening["regions"].values()),
            "independent public/private/transit real grain identity failed")
    ordinary = [reference]
    for seed in (1, 29):
        ordinary.append(validate(run(["--seed", str(seed), "--start-year", "1640", "--day", "720", "--no-history"]), 720, seed))
    require(len({json.dumps(actual_projection(row), sort_keys=True) for row in ordinary}) > 1,
            "seeds changed only metadata rather than actual regional state")
    with tempfile.TemporaryDirectory(prefix="mingmo-cli-acceptance-") as directory:
        slot = Path(directory) / "cross-year.save"
        validate(run(["--seed", "0", "--start-year", "1640", "--day", "359", "--no-history", "--save", str(slot)]), 359, 0)
        require(slot.is_file() and slot.stat().st_size > 0, "CLI did not write the requested real archive")
        saved_sha256 = hashlib.sha256(slot.read_bytes()).hexdigest()
        if args.raw_dir:
            with (args.raw_dir / "cross-year.save").open("xb") as stream:
                stream.write(slot.read_bytes())
        resumed = validate(run(["--load", str(slot), "--day", "720"]), 720, 0)
        require(resumed["state_sha256"] == reference["state_sha256"], "cross-process cross-year archive differs from whole run")
        require(actual_projection(resumed) == actual_projection(reference), "restored actual holders differ")
        bad = Path(directory) / "truncated.save"
        bad.write_bytes(slot.read_bytes()[:-1])
        run(["--load", str(bad), "--day", "720"], reject=True)
        require(hashlib.sha256(slot.read_bytes()).hexdigest() == saved_sha256, "failed load altered the good archive")
    closed = run(["--seed", "0", "--start-year", "1640", "--day", "720", "--no-history", "--close-corridor", *args.corridor])
    require(actual_projection(closed) != actual_projection(reference), "closed real corridor changed no actual regional or fiscal consequence")
    pressure_control = run(["--seed", "0", "--start-year", "1640", "--day", "720"])
    pressured = run(["--seed", "0", "--start-year", "1640", "--day", "720", "--historical-pressure"])
    pressure_base = ["--seed", "0", "--start-year", "1640", "--day", "390", "--historical-pressure"]
    cut_drought = ["--without-history-input", "jianghuai.drought.v1"]
    buffered = run(pressure_base + ["--opening-profile", "jianghuai_limited_water"] + cut_drought)
    buffered_pressure = run(pressure_base + ["--opening-profile", "jianghuai_limited_water"])
    require(buffered_pressure["regions"]["jianghuai"]["produced"] == buffered["regions"]["jianghuai"]["produced"],
            "release-only profile must retain the measured physical production buffer")
    shallow = run(pressure_base + ["--opening-profile", "jianghuai_shallow_storage"] + cut_drought)
    shallow_pressure = run(pressure_base + ["--opening-profile", "jianghuai_shallow_storage"])
    require(shallow_pressure["regions"]["jianghuai"]["produced"] < shallow["regions"]["jianghuai"]["produced"],
            "single drought input in shallow storage must reduce actual local harvest; other historical inputs remain enabled")
    legacy = "not_run"
    if args.legacy:
        require(args.legacy.is_file(), "authentic legacy archive not found")
        raw = args.legacy.read_bytes()
        before = hashlib.sha256(raw).hexdigest()
        inspected = run(["--inspect-legacy", str(args.legacy)], world_output=False)
        require(inspected.get("transfer_to_csharp") == "inspection_only", "legacy data must not be silently replayed as a C# world")
        require(inspected.get("source_sha256") == before, "legacy inspection lost the authentic file identity")
        original = json.loads(raw)
        require(inspected.get("schema") == original["schema"] and inspected.get("day") == original["day"], "legacy edition/day changed during inspection")
        region = original["regional_state"]
        pending = {key: row for key, row in region["transfers"].items() if row["arrived"] is None}
        require(inspected["pending_ids"] == sorted(pending), "legacy pending custody IDs were dropped or fabricated")
        expected = {asset: sum(row[asset] for row in region["accounts"].values())
                           + sum(row[asset] for row in pending.values())
                           + (region["treasury"]["silver"] if asset == "silver" else 0)
                    for asset in ("people", "grain", "silver")}
        require(inspected["regional_and_in_transit_plus_named_treasury"] == expected, "legacy inspection changed held assets")
        run(["--load", str(args.legacy), "--day", "720"], reject=True)
        require(hashlib.sha256(args.legacy.read_bytes()).hexdigest() == before, "legacy inspection/load modified the authentic archive")
        legacy = "identified_inspection_only_and_load_rejected"
    evidence = {"platform": platform.platform(), "cli": args.cli.name, "cli_sha256": cli_sha256, "core_sha256": core_sha256,
                "declared_rules_source": source_opening.get("rules_source"),
                "opening_version": source_opening.get("opening", {}).get("Version"),
                "source_mapping": "requires_release_manifest_match",
                "checks": ["independent_cash_grain_population_custody", "raw_opening_audit_and_archive_exports", "default_aggregate", "repeatability", "ordinary_seed_actual_effects",
                           "cross_process_cross_year_restore", "corrupt_archive_rejected", "closed_corridor_actual_effect", "release_only_water_buffer_retained", "single_drought_shallow_storage_actual_harvest_effect"],
                "legacy": legacy, "historical_pressure_invocation": "passed",
                "whole_state_sha256": reference["state_sha256"],
                "pressure_actual_differs": actual_projection(pressured) != actual_projection(pressure_control),
                "runs": runs}
    require(hashlib.sha256(args.cli.read_bytes()).hexdigest() == cli_sha256, "CLI binary changed during the evidence run")
    if core_sha256:
        require(hashlib.sha256(core.read_bytes()).hexdigest() == core_sha256, "Core binary changed during the evidence run")
    text = json.dumps(evidence, indent=2, ensure_ascii=False)
    if args.output:
        args.output.write_text(text + "\n", encoding="utf-8")
    print(text)


if __name__ == "__main__":
    main()

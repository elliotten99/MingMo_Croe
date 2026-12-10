"""Advance another dated opening with the locked G1 CLI and audit its real reception windows."""

import argparse
import gzip
import hashlib
import json
from pathlib import Path
import shutil
import subprocess

from trace_reception_windows import inspect


def digest(path):
    with path.open("rb") as raw:
        return hashlib.file_digest(raw, "sha256").hexdigest()


def write(path, value):
    with path.open("x", encoding="utf-8") as stream:
        json.dump(value, stream, ensure_ascii=False, indent=2)
        stream.write("\n")


def run(a):
    output = a.out
    output.mkdir(parents=True, exist_ok=False)
    args = ["--start-year", str(a.year), "--seed", str(a.seed), "--outcome-feedback",
            "--building-assets", "--cabinet-opportunities", "--repair-mode", "purchase",
            "--local-crowding-housing", "--reconfirm-expired-project", "--marginal-local-works",
            "--review-uncommitted-granary"]
    if a.production_attribution or a.earned_livelihood:
        args.append("--production-attribution" if a.production_attribution else "--earned-livelihood")
        if a.without_wage_food:
            args.append("--without-wage-food")
    elif a.without_wage_food:
        raise ValueError("--without-wage-food requires --earned-livelihood")
    elif a.private_employment:
        args.append("--private-employment")
    if a.transport_known_qualifications:
        args.append("--transport-known-qualifications")
    if a.composition is not None:
        if json.loads(a.composition.read_text())["opening_year"] != a.year:
            raise ValueError("Occupation input belongs to a different opening year")
        args += ["--population-composition", str(a.composition), "--sample-migrant-skills"]
    if a.scenario == "ordinary":
        args += ["--no-history"]
    else:
        profile = {"pressure": "jianghuai_shallow_storage", "buffer": "jianghuai_limited_water"}
        args += ["--opening-profile", profile[a.scenario], "--historical-pressure"]
    cli = [str(a.dotnet.resolve()), str(a.cli.resolve())]
    opening = json.loads(subprocess.check_output(cli + args + ["--content-pack"]))
    if opening["rules_source"] != a.rules:
        raise ValueError("Unexpected CLI source identity")
    write(output / "opening.json", opening)
    terms = args + ["--day", str(a.months * 30), "--trajectory"]
    source = output / "world.json.gz"
    save = output / "final.mms"
    with subprocess.Popen(cli + terms + ["--save", str(save)], stdout=subprocess.PIPE) as process:
        with source.open("xb") as raw, gzip.GzipFile(fileobj=raw, mode="wb", filename="", mtime=0,
                                                    compresslevel=3) as archived:
            shutil.copyfileobj(process.stdout, archived, 1024 * 1024)
        process.stdout.close()
        if process.wait() != 0:
            raise RuntimeError("Official world CLI failed")
    with gzip.open(source, "rt") as data:
        world = json.load(data)
    if (world["details"] or world["day"] != a.months * 30 or len(world["periods"]) != a.months
            or world["rules_sha"] != a.rules or world["seed"] != a.seed or world["start_year"] != a.year):
        raise ValueError("Trajectory does not match the requested macro world")
    totals = world["conservation"]
    state = world["state_sha256"]
    del world
    write(source.with_suffix(".metadata.json"), dict(args=terms, rules=a.rules, end=state,
          sha256=digest(source), save_sha256=digest(save), opening_sha256=digest(output / "opening.json"),
          composition_sha256=digest(a.composition) if a.composition else None,
          core_dll_sha256=digest(a.cli.parent / "MingMo.Core.dll"), conservation=totals))
    receipts = inspect(source, opening)
    write(output / "receipts.json", receipts)
    print(json.dumps(dict(year=a.year, seed=a.seed, scenario=a.scenario, state=state,
          windows={m: [n.get("arrivals", 0), n.get("room_surplus", 0)] for m, n in receipts["intervals"].items()})))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for field in ("dotnet", "cli", "out"):
        parser.add_argument("--" + field, type=Path, required=True)
    parser.add_argument("--composition", type=Path)
    parser.add_argument("--private-employment", action="store_true")
    parser.add_argument("--earned-livelihood", action="store_true")
    parser.add_argument("--production-attribution", action="store_true")
    parser.add_argument("--without-wage-food", action="store_true")
    parser.add_argument("--transport-known-qualifications", action="store_true")
    parser.add_argument("--year", type=int, required=True)
    parser.add_argument("--seed", type=int, required=True)
    parser.add_argument("--months", type=int, required=True)
    parser.add_argument("--rules", required=True)
    parser.add_argument("--scenario", choices=["ordinary", "pressure", "buffer"], required=True)
    run(parser.parse_args())

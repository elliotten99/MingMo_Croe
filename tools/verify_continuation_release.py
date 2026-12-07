"""Compare two actual offline releases via their public CLI and print portable evidence."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
from zipfile import ZipFile


OLD_SHA256 = "0a05ed6e5fd4f8a0f1c5c3809d2b6a14a14f78df296cf28a5bf19b4450344048"


def sha(value):
    return hashlib.sha256(value).hexdigest()


def unpack(archive, destination):
    payload = archive.read_bytes()
    destination.mkdir()
    with ZipFile(archive) as bundle:
        if bundle.testzip() is not None:
            raise ValueError("invalid release archive")
        for name in ("MingMo-World.pyz", "day33-seed1.json"):
            (destination / name).write_bytes(bundle.read(name))
    return {"bytes": len(payload), "sha256": sha(payload)}


def run_case(program, options, work, name, seed, days):
    save = work / (name + ".json")
    output = subprocess.check_output(
        [sys.executable, "-B", str(program / "MingMo-World.pyz"), *options, "--day", str(days), "--save", str(save)],
        cwd=work, env={**os.environ, "PYTHONIOENCODING": "utf-8", "PYTHONHASHSEED": str(seed)},
    )
    raw = save.read_bytes()
    state = json.loads(raw)
    canonical = json.dumps(state, ensure_ascii=False, separators=(",", ":"), sort_keys=True,
                           allow_nan=False).encode("utf-8")
    return {"bytes": len(raw), "raw_sha256": sha(raw), "normalized_sha256": sha(canonical),
            "report_sha256": sha(output), "schema": state["schema"], "day": state["day"]}, state


def verify(old, new, days):
    with tempfile.TemporaryDirectory() as temporary:
        work = Path(temporary)
        earlier, current = work / "first", work / "second"
        first = unpack(old, earlier)
        if first["sha256"] != OLD_SHA256:
            raise ValueError("expected the published PR 7 release")
        second = unpack(new, current)
        previous_save = str(earlier / "day33-seed1.json")
        new_save = str(current / "day33-seed1.json")
        cases = (
            ("old_fresh", earlier, ["--seed", "1"], 1),
            ("old_checkpoint", earlier, ["--load", previous_save], 4),
            ("new_reads_old", current, ["--load", previous_save], 4),
            ("new_fresh", current, ["--seed", "1"], 1),
            ("new_checkpoint", current, ["--load", new_save], 4),
        )
        rows = {}
        references = {}
        for name, program, options, seed in cases:
            result, state = run_case(program, options, work, name, seed, days)
            rows[name] = dict(result, python_hash_seed=seed)
            reference = references.setdefault(state["schema"], (state, result["report_sha256"]))
            if state != reference[0] or result["report_sha256"] != reference[1]:
                raise AssertionError(f"state or CLI report differed for {name}")
        if set(references) != {4, 5}:
            raise AssertionError("expected both editions")
        return {"status": "passed", "days": days, "old_archive": first, "new_archive": second,
                "cases": rows, "parsed_state_and_report_match_within_each_edition": True,
                "old_fresh_and_resumed_raw_match": rows["old_fresh"]["raw_sha256"] == rows["old_checkpoint"]["raw_sha256"],
                "new_fresh_and_resumed_raw_match": rows["new_fresh"]["raw_sha256"] == rows["new_checkpoint"]["raw_sha256"]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("old", type=Path)
    parser.add_argument("new", type=Path)
    parser.add_argument("--days", type=int, default=720)
    args = parser.parse_args()
    print(json.dumps(verify(args.old.resolve(), args.new.resolve(), args.days), sort_keys=True, indent=2))


if __name__ == "__main__":
    main()

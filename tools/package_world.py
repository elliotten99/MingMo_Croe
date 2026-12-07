"""Package the dependency-free command-line world and a mid-run checkpoint."""
import argparse
import hashlib
from io import BytesIO
import json
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo


ROOT = Path(__file__).resolve().parents[1]


def archive(entries):
    buffer = BytesIO()
    with ZipFile(buffer, "w") as stream:
        for name, data in sorted(entries.items()):
            item = ZipInfo(name, date_time=(2026, 1, 1, 0, 0, 0))
            item.compress_type = ZIP_DEFLATED
            stream.writestr(item, data)
    return buffer.getvalue()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--report", type=Path, help="attach the detailed JSON emitted by joint_evidence")
    parser.add_argument("--continuation-report", type=Path, help="attach the second-edition causal controls")
    parser.add_argument("--manifest", type=Path, help="write the final ZIP byte count and SHA-256 alongside the archive")
    parser.add_argument("--edition", type=int, choices=(1, 2), default=2)
    args = parser.parse_args()
    if args.manifest is not None and args.output.resolve() == args.manifest.resolve():
        parser.error("the manifest and the ZIP must have distinct paths")
    from mingmo_core.world import World

    modules = {p.relative_to(ROOT).as_posix(): p.read_bytes()
               for p in sorted((ROOT / "mingmo_core").glob("*.py"))}
    modules["__main__.py"] = b'import runpy\nrunpy.run_module("mingmo_core", run_name="__main__")\n'
    world = World.open_world(seed=1, edition=args.edition)
    world.advance_to(33)
    state = json.dumps(world.snapshot(), sort_keys=True, separators=(",", ":"), ensure_ascii=False).encode()
    files = {"MingMo-World.pyz": archive(modules), "day33-seed1.json": state,
             "READ-ME.md": (ROOT / "docs/WORLD_HANDOFF.md").read_bytes(),
             "domains.md": (ROOT / "docs/DOMAIN_COVERAGE.md").read_bytes()}
    for path in sorted((ROOT / "evidence/global").iterdir()):
        if path.is_file():
            files["evidence/" + path.name] = path.read_bytes()
    if args.edition == 2:
        for path in sorted((ROOT / "evidence/continuation").glob("*.log")):
            files["evidence/continuation/" + path.name] = path.read_bytes()
    if args.report is not None:
        report = args.report.read_bytes()
        json.loads(report)
        files["evidence/joint-run.json"] = report
    if args.continuation_report is not None:
        report = args.continuation_report.read_bytes()
        data = json.loads(report)
        if data.get("status") != "passed" or data.get("edition") != args.edition:
            parser.error("the continuation report must verify this edition")
        files["evidence/continuation.json"] = report
    if args.edition == 2:
        files["continuation.md"] = (ROOT / "docs/WORLD_CONTINUATION.md").read_bytes()
    payload = archive(files)
    args.output.write_bytes(payload)
    if args.manifest is not None:
        receipt = {"file": args.output.name, "bytes": len(payload),
                   "sha256": hashlib.sha256(payload).hexdigest(), "edition": args.edition,
                   "checkpoint_day": world.day, "checkpoint_seed": 1}
        args.manifest.write_text(json.dumps(receipt, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()

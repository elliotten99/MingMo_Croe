"""Package the dependency-free command-line world and a mid-run checkpoint."""
import argparse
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
    args = parser.parse_args()
    from mingmo_core.world import World

    modules = {p.relative_to(ROOT).as_posix(): p.read_bytes()
               for p in sorted((ROOT / "mingmo_core").glob("*.py"))}
    modules["__main__.py"] = b'import runpy\nrunpy.run_module("mingmo_core", run_name="__main__")\n'
    world = World.open_world(seed=1)
    world.advance_to(33)
    state = json.dumps(world.snapshot(), sort_keys=True, separators=(",", ":"), ensure_ascii=False).encode()
    files = {"MingMo-World.pyz": archive(modules), "day33-seed1.json": state,
             "READ-ME.md": (ROOT / "docs/WORLD_HANDOFF.md").read_bytes(),
             "domains.md": (ROOT / "docs/DOMAIN_COVERAGE.md").read_bytes()}
    for path in sorted((ROOT / "evidence/global").iterdir()):
        if path.is_file():
            files["evidence/" + path.name] = path.read_bytes()
    if args.report is not None:
        report = args.report.read_bytes()
        json.loads(report)
        files["evidence/joint-run.json"] = report
    args.output.write_bytes(archive(files))


if __name__ == "__main__":
    main()

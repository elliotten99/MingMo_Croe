"""Read-only preflight for a local single-parent commit and its ordered side patches.

  python -B tools/v5_intake.py --commit REV ../hooks.patch ../tests.patch

No cherry-pick, checkout, build or task-card commands. Review shared files,
resolve conflicts, then run v5_select.py on the actual merged diff.
"""
from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import subprocess
import tempfile

if __package__:
    from . import v5_select as selector
else:
    import v5_select as selector


def inspect(root, commit=None, patches=()):
    if not commit and not patches:
        raise ValueError("provide --commit REV or one or more patches")
    env = {k: v for k, v in os.environ.items() if k not in
           ("GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE")}
    env["GIT_OPTIONAL_LOCKS"] = "0"

    def git(*args, data=None, check=True):
        proc = subprocess.run(["git", *args], input=data, capture_output=True, cwd=root, env=env)
        if not check:
            return proc.returncode == 0
        if proc.returncode:
            raise ValueError(os.fsdecode(proc.stderr).strip() or "git failed")
        return proc.stdout

    if git("rev-parse", "--show-prefix").strip():
        raise ValueError("run from repository root")
    incoming = []
    if commit:
        sha = git("rev-parse", "--verify", "--end-of-options", commit+"^{commit}").decode().strip()
        parents = git("rev-list", "--parents", "-n", "1", sha).split()
        if len(parents) != 2:
            raise ValueError("a single-parent commit is required")
        incoming.append((sha, git("diff", "--binary", "--no-ext-diff", "--no-renames",
                                  "--no-textconv", sha+"^", sha, "--")))
    incoming.extend((str(p), Path(p).read_bytes()) for p in patches)
    dirty = set(git("diff", "--name-only", "--no-renames", "-z", "HEAD", "--").split(b"\0"))
    dirty.update(git("diff", "--cached", "--name-only", "--no-renames", "-z", "HEAD").split(b"\0"))
    tracked = set(git("ls-tree", "-rz", "--name-only", "HEAD").split(b"\0"))
    objects = os.fsdecode(git("rev-parse", "--path-format=absolute", "--git-path", "objects")).strip()
    rows = []
    with tempfile.TemporaryDirectory() as work:
        # Both the temporary index and any new blob objects die with this check.
        objects_out = Path(work) / "objects"
        objects_out.mkdir()
        env.update(GIT_INDEX_FILE=str(Path(work) / "index"), GIT_OBJECT_DIRECTORY=str(objects_out),
                   GIT_ALTERNATE_OBJECT_DIRECTORIES=objects)
        git("read-tree", "HEAD")
        for label, data in incoming:
            stats = git("apply", "--numstat", "-z", "-", data=data).rstrip(b"\0")
            if not stats or any(s in data for s in (b"\nrename from ", b"\ncopy from ")):
                raise ValueError("export nonempty patches using git diff --no-renames")
            for line in stats.split(b"\0"):
                raw = line.split(b"\t", 2)[2]
                path = os.fsdecode(raw)
                if (str(selector.relative(path)) != path or any(c in path for c in "*?[]")
                        or ".git" in path.lower().split("/")):
                    raise ValueError(f"unsupported patch path: {path!r}")
                apply = ("apply", "--cached", "--include="+path, "--whitespace=nowarn")
                if raw in dirty or raw not in tracked and os.path.lexists(root / path):
                    status = "dirty"
                elif git(*apply, "--check", "-", data=data, check=False):
                    git(*apply, "-", data=data)
                    status = "ready"
                elif git(*apply, "--reverse", "--check", "-", data=data, check=False):
                    status = "present"
                else:
                    status = "conflict"
                rows.append(dict(source=label, file=path, status=status))
    return rows


def main(argv=None):
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--commit")
    p.add_argument("patch", type=Path, nargs="*")
    p.add_argument("--json", action="store_true")
    args = p.parse_args(argv)
    try:
        rows = inspect(selector.workflow.ROOT, args.commit, args.patch)
        names, _ = selector.select([r["file"] for r in rows if r["status"] != "present"])
    except (ValueError, OSError) as exc:
        p.error(str(exc))
    blocked = any(r["status"] in ("dirty", "conflict") for r in rows)
    if args.json:
        print(json.dumps(dict(files=rows, checks=names, blocked=blocked), ensure_ascii=False))
    else:
        for r in rows:
            print(r["status"], repr(r["file"]), repr(r["source"]))
        print("Suggested after integration:", *names)
    return int(blocked)


if __name__ == "__main__":
    raise SystemExit(main())

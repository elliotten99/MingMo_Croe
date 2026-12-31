"""Offline repository guidance guard. A passing check is not an approval or attestation."""
from __future__ import annotations

import argparse
import json
from pathlib import Path, PurePosixPath
import re
import subprocess
import sys
from typing import Any, Literal, TypedDict
from urllib.parse import unquote, urlsplit
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
KINDS = {"bootstrap", "submission", "entry", "architecture", "workflow", "evidence",
         "historical", "mixed"}
ROLES = {"INT", "CORE", "NAT", "ECO", "LOC", "DATA", "QA"}
SHA = re.compile(r"[a-f0-9]{40}")
LOCAL_LINK = re.compile(r"!?(?<!\\)\[[^\]\n]+\]\(([^\s)]+)\)")
EFFORTS = {"none", "minimal", "low", "medium", "high", "xhigh", "max", "ultra", "persistent"}
WORKFLOW = ".github/workflows/core.yml"
EXAMPLE_SHA = "0" * 40


class ModelRoute(TypedDict):
    model: str
    effort: str
    provider: str


class BackupRoute(ModelRoute):
    condition: str


class CheckOutcome(TypedDict):
    command: str
    status: Literal["passed", "failed", "not_run"]
    exit_code: int | None
    evidence: str | None


def example(kind: str) -> dict:
    if kind == "task":
        return dict(issue=9, task="EXAMPLE-01", base=EXAMPLE_SHA, owner="replace-owner",
                    role="QA", host="isolated checkout", paths=["tests/"], depends_on=[],
                    acceptance=["python -B tools/agent_policy.py lint"],
                    integrator="replace-integrator", tier=0, reason="deterministic check",
                    planned=[], fallbacks=[], paid_api=False)
    return dict(commit=EXAMPLE_SHA, checks=[
        dict(command="python -B tools/agent_policy.py lint", status="not_run",
             exit_code=None, evidence=None)], actual_model={"status": "unverified"})

FIXTURE = "tests/MingMo.Tests/fixtures/pr7-day33.json"


def git(root: Path, *args: str) -> str:
    call = subprocess.run(["git", "-C", str(root), *args], capture_output=True, check=False)
    if call.returncode:
        raise ValueError(f"git {' '.join(args)}: {call.stderr.decode('utf-8', 'replace').strip()}")
    return call.stdout.decode("utf-8")


def require(condition: bool, message: str) -> None:
    if not condition:
        raise ValueError(message)


def nonblank(value: Any) -> bool:
    return isinstance(value, str) and bool(value.strip())


def words(value: Any) -> bool:
    return isinstance(value, list) and all(nonblank(item) for item in value)


def repository_path(value: str) -> bool:
    return bool(value) and not any(c in value for c in "\\:*?[]\0\r\n") and all(
        part not in {"", ".", ".."} for part in value.removesuffix("/").split("/"))


def protected_role(path: str) -> str | None:
    p = path.removesuffix("/")
    if p.startswith(".github/workflows/") or p == ".github/workflows":
        return "INT"
    if p in {"src", "src/MingMo.Core"}:
        return "CORE"
    if p in {"src/MingMo.Core/Contracts.cs", "src/MingMo.Core/WorldSave.cs", "src/MingMo.Core/World.cs"} or p.startswith(
            "src/MingMo.Core/World."):
        return "CORE"
    return None


def check_role(role: str, path: str) -> None:
    if role == "QA":
        require(path.removesuffix("/") not in {"src", "mingmo_core", "unity"} and
                not path.startswith(("src/", "mingmo_core/", "unity/Assets/")),
                f"{path}: QA cannot alter production code; protected world paths are CORE-owned")
    actual = protected_role(path)
    require(actual is None or actual == role, f"{path}: protected ownership is {actual or role}")


def strict_keys(row: Any, required: set[str], optional: set[str] = frozenset()) -> None:
    require(isinstance(row, dict), "expected JSON object")
    require(required <= row.keys(), f"missing fields: {', '.join(sorted(required - row.keys()))}")
    require(row.keys() <= required | optional, f"unknown fields: {', '.join(sorted(row.keys() - required - optional))}")


def route(row: Any, fallback: bool = False) -> None:
    strict_keys(row, {"model", "effort", "provider"} | ({"condition"} if fallback else set()))
    require(all(nonblank(row[key]) for key in row), "model, provider, effort and switch condition must be explicit")
    require(row["effort"] in EFFORTS, "unsupported or unspecified reasoning effort")


def validate_task(value: Any) -> None:
    strict_keys(value, {"issue", "task", "base", "owner", "role", "host", "paths", "depends_on",
                        "acceptance", "integrator", "tier", "reason", "planned", "fallbacks", "paid_api"})
    require(type(value["issue"]) is int and value["issue"] > 0, "issue must be a positive number")
    require(isinstance(value["base"], str) and value["base"] != EXAMPLE_SHA and bool(SHA.fullmatch(value["base"])),
            "base needs a full non-placeholder git SHA")
    for field in ("task", "owner", "host", "integrator", "reason"):
        require(nonblank(value[field]), f"{field} must be explicit")
    role = value["role"]
    require(isinstance(role, str) and role in ROLES, "role is not a registered owner")
    dependencies = value["depends_on"]
    require(words(dependencies) and len(dependencies) == len(set(dependencies)), "dependencies must be distinct task IDs")
    require(value["task"] not in dependencies, "task cannot depend on itself")
    require(words(value["acceptance"]) and bool(value["acceptance"]), "at least one acceptance command is required")
    paths = value["paths"]
    require(words(paths) and bool(paths) and len(paths) == len(set(paths)), "write paths must be nonempty and distinct")
    for p in paths:
        require(repository_path(p), f"{p}: expected checkout-relative path (trailing / means tree)")
        check_role(role, p)
    tier = value["tier"]
    require(type(tier) is int and 0 <= tier <= 3, "tier must be 0, 1, 2 or 3")
    require(type(value["paid_api"]) is bool, "paid_api must be Boolean")
    require(not value["paid_api"], "paid API requires separate approval; this guard cannot grant it")
    planned, backups = value["planned"], value["fallbacks"]
    require(isinstance(planned, list) and isinstance(backups, list), "planned and fallbacks must be lists")
    if tier == 0:
        require(not (planned or backups), "tier 0 is scripts/CI, no planned or fallback model")
        return
    require(len(planned) == 1, "a model task needs one explicit primary route")
    route(planned[0])
    require(bool(backups), "an explicit backup route is required")
    for back in backups:
        route(back, True)
        require(back["provider"].casefold() != planned[0]["provider"].casefold(),
                "backup must use a different provider")


def scoped_diff(root: Path, baseline: str, paths: list[str], role: str) -> None:
    require(bool(SHA.fullmatch(baseline)), "expected a full baseline SHA")
    git(root, "merge-base", "--is-ancestor", baseline, "HEAD")
    # Disable rename detection to check both the old and new paths independently.
    changes = {p for p in git(root, "diff", "--no-renames", "--name-only", "-z", baseline, "--").split("\0") if p}
    changes |= {p for p in git(root, "ls-files", "--others", "--exclude-standard", "-z").split("\0") if p}
    for p in sorted(changes):
        require(any(p.startswith(allowed) if allowed.endswith("/") else p == allowed for allowed in paths),
                f"{p}: changed outside the task write paths")
        check_role(role, p)


def validate_receipt(value: Any) -> None:
    strict_keys(value, {"commit", "checks", "actual_model"})
    require(isinstance(value["commit"], str) and value["commit"] != EXAMPLE_SHA and bool(SHA.fullmatch(value["commit"])),
            "commit needs a full non-placeholder git SHA")
    checks = value["checks"]
    require(isinstance(checks, list) and bool(checks), "at least one check outcome required")
    for check in checks:
        strict_keys(check, {"command", "status", "exit_code", "evidence"})
        state, code, evidence = check["status"], check["exit_code"], check["evidence"]
        require(nonblank(check["command"]), "check command must be explicit")
        require(state in ("passed", "failed", "not_run"), "invalid check result")
        if state == "not_run":
            require(code is None, "not_run cannot carry a process exit code")
        else:
            require(type(code) is int and ((code == 0) == (state == "passed")),
                    "pass/fail must agree with an observed exit code")
            require(nonblank(evidence), "pass/fail requires an evidence pointer")
    actual = value["actual_model"]
    strict_keys(actual, {"status"}, {"model", "provider", "effort", "host", "evidence", "switches", "usage"})
    if actual["status"] in ("no_model", "unverified"):
        require(actual.keys() == {"status"}, "do not attribute actual model/usage without a receipt")
    else:
        require(actual["status"] == "verified", "invalid actual_model status")
        require(all(nonblank(actual.get(k)) for k in ("model", "effort", "provider", "host", "evidence")),
                "verified model requires actual model, provider, effort, host and evidence")


def is_surface(p: str) -> bool:
    path = PurePosixPath(p)
    low = p.lower()
    return (path.suffix.lower() in {".md", ".markdown", ".mdc", ".rst", ".adoc", ".rules"} or
            path.name.lower() in {".cursorrules", ".windsurfrules", ".clinerules", ".goosehints",
                                  "agent", "agents", "skill", "rules", "agents.txt", "rules.txt", "skill.txt"} or
            low == WORKFLOW or low.startswith((".agents/", ".codex/", ".cursor/rules/", ".windsurf/rules/",
                                             ".clinerules/", ".github/instructions/", ".github/prompts/",
                                             ".github/agents/", "instructions/", "prompts/", "agents/", "rules/", "skills/")))


def catalog(root: Path) -> list[dict[str, str | int]]:
    docs = json.loads((root / "policy/agent_documents.json").read_text(encoding="utf-8"))
    tracked = {p for p in git(root, "ls-files", "-z").split("\0") if p}
    discovered = {p for p in tracked if is_surface(p) and p != WORKFLOW}
    require(discovered == docs.keys(),
            f"surface inventory differs: unclassified={sorted(discovered - docs.keys())}; "
            f"not tracked={sorted(docs.keys() - discovered)}")
    output = []
    for path, record in sorted(docs.items()):
        require(isinstance(record, list) and len(record) == 2 and record[0] in KINDS and nonblank(record[1]),
                f"{path}: expected valid context class and retention reason")
        body = (root / path).read_bytes()
        output.append(dict(path=path, kind=record[0], reason=record[1], bytes=len(body)))
    workflow = root / WORKFLOW
    require(WORKFLOW in tracked, "core workflow must be tracked")
    output.append(dict(path=WORKFLOW, kind="executable", reason="shared offline core_check runner and OS matrix",
                       bytes=workflow.stat().st_size))
    return output


def lint(root: Path) -> None:
    docs = catalog(root)
    for row in docs:
        rel = str(row["path"])
        path = root / rel
        if path.suffix.lower() != ".md":
            continue
        fenced = None
        for i, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
            marker = re.match(r"^\s{0,3}(`{3,}|~{3,})", line)
            if marker:
                seq = marker[1]
                if fenced is None:
                    fenced = seq
                elif seq[0] == fenced[0] and len(seq) >= len(fenced):
                    fenced = None
                continue
            if fenced:
                continue
            for loc in LOCAL_LINK.findall(line):
                url = urlsplit(loc)
                if not url.path or url.scheme or url.netloc:
                    continue
                dest = (path.parent / unquote(url.path)).resolve()
                require(dest.is_relative_to(root), f"{rel}:{i}: link leaves the checkout: {loc}")
                require(dest.is_file() or dest.is_dir(), f"{rel}:{i}: missing local link target: {loc}")
    for path in (FIXTURE, "mingmo_core/world.py", "tools/check_opening_migration.py"):
        require((root / path).is_file(), f"required migration artifact missing: {path}")
    core = root / "src/MingMo.Core/MingMo.Core.csproj"
    for name, dependencies in (("MingMo.Core", ["MingMo.People.Agency"]), ("MingMo.People.Agency", [])):
        folder = root / "src" / name
        proj = folder / (name + ".csproj")
        unity = folder / (name + ".asmdef")
        require(all(p.resolve() == p for p in (proj, unity)), "Rule projects must be local")
        tree = ET.parse(proj).getroot()
        require([n.text for n in tree.iter("TargetFramework")] == ["netstandard2.1"],
                f"{name} TFM must stay Unity-compatible")
        require([n.text for n in tree.iter("LangVersion")] == ["8.0"],
                f"{name} language version must stay Unity-compatible")
        # These two SDK projects use default source inclusion and no imports.
        # Keep both the item type and the single dependency edge closed.
        properties = {"LangVersion", "TargetFramework", "Deterministic", "DebugType",
                      "IncludeSourceRevisionInInformationalVersion", "GenerateDocumentationFile"}
        require(tree.tag == "Project" and tree.attrib == {"Sdk": "Microsoft.NET.Sdk"},
                f"{name} project SDK changed")
        refs = []
        for group in tree:
            require(group.tag in {"PropertyGroup", "ItemGroup"} and not group.attrib,
                    f"{name} unexpected project group")
            for node in group:
                if group.tag == "PropertyGroup":
                    require(node.tag in properties and not node.attrib and not len(node),
                            f"{name} unexpected project property")
                else:
                    require(node.tag == "ProjectReference" and not len(node),
                            f"{name} unsupported project dependency")
                    refs.append(node.attrib)
        require(refs == [{"Include": f"../{dep}/{dep}.csproj"} for dep in dependencies],
                f"{name} project dependency mismatch")
        asm = json.loads(unity.read_text(encoding="utf-8"))
        require(asm.get("name") == name and asm.get("noEngineReferences") is True
                and asm.get("references") == dependencies and not asm.get("precompiledReferences")
                and not asm.get("optionalUnityReferences") and asm.get("overrideReferences") is True
                and asm.get("autoReferenced") is True and not asm.get("includePlatforms")
                and not asm.get("excludePlatforms") and not asm.get("defineConstraints"),
                f"{name} Unity assembly dependency mismatch")
        require(list(folder.rglob("*.asmdef")) == [unity] and not any(folder.rglob("*.asmref")),
                f"{name} unexpected Unity assembly definition")
    linker = ET.parse(core.with_name("link.xml")).getroot()
    require(linker.tag == "linker" and len(linker) == 2 and
            all(x.tag == "assembly" and not len(x) and x.get("preserve") == "all"
                and set(x.attrib) == {"fullname", "preserve"} for x in linker)
            and {x.get("fullname") for x in linker} == {"MingMo.Core", "MingMo.People.Agency"},
            "Both rule assemblies must be preserved by the Unity linker")
    cli = root / "src/MingMo.Cli/MingMo.Cli.csproj"
    cli_project = ET.parse(cli).getroot()
    require(cli_project.findtext(".//TargetFramework") == "net8.0", "CLI target changed")
    refs = [r.get("Include", "") for r in cli_project.findall(".//ProjectReference")]
    require(any((cli.parent / path.replace("\\", "/")).resolve() == core for path in refs),
            "CLI must reference the same Core project")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=ROOT)
    subs = parser.add_subparsers(dest="action", required=True)
    table = subs.add_parser("catalog", help="print the content inventory; open only relevant entries")
    table.add_argument("--json", action="store_true")
    subs.add_parser("lint", help="guard tracked guidance coverage, relative links and build boundaries")
    sample = subs.add_parser("example", help="emit a placeholder JSON template; this is not real evidence")
    sample.add_argument("kind", choices=["task", "receipt"])
    task = subs.add_parser("check-task", help="validate a task card; does not establish platform permission")
    task.add_argument("card", type=Path)
    task.add_argument("--check-diff", action="store_true", help="include unstaged, staged, committed and untracked paths")
    receipt = subs.add_parser("check-receipt", help="validate evidence claims; does not fetch or certify evidence")
    receipt.add_argument("receipt", type=Path)
    args = parser.parse_args()
    root = args.root.resolve()
    try:
        if args.action == "catalog":
            entries = catalog(root)
            if args.json:
                print(json.dumps(entries, ensure_ascii=False, indent=2))
            else:
                print("\n".join(f"{e['kind']:10} {e['path']} ({e['bytes']} B) • {e['reason']}" for e in entries))
        elif args.action == "lint":
            lint(root)
            print("PASS: tracked guidance, local link targets, migration fixtures and project boundary")
        elif args.action == "example":
            print(json.dumps(example(args.kind), ensure_ascii=False, indent=2))
        elif args.action == "check-task":
            value = json.loads(args.card.read_text(encoding="utf-8"))
            validate_task(value)
            if args.check_diff:
                scoped_diff(root, value["base"], value["paths"], value["role"])
            print("PASS: task envelope" + (" and changed paths" if args.check_diff else ""))
        else:
            validate_receipt(json.loads(args.receipt.read_text(encoding="utf-8")))
            print("PASS: receipt envelope; claims still require independent review")
    except (ValueError, OSError, ET.ParseError) as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.stderr.reconfigure(encoding="utf-8")
    raise SystemExit(main())

"""Verify a managed-world ZIP against MSBuild, the C# source tree, and the ZIP.

Run after ``package_managed.py`` with the same ``MingMo.Core.csproj`` and SDK.
The verifier checks the artifact itself: MSBuild Compile paths must exactly
match source paths; every Unity source path must appear once with identical
bytes; the embedded identity and contents.sha256 must match. It also edits an
existing People source in a temporary copy and requires the digest to change.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import shutil
import subprocess
import tempfile
from pathlib import Path
from zipfile import BadZipFile, ZipFile

from core_source_inventory import CLI_FILES, core_source_digest, core_source_files, unity_source_entries, rule_roots


def _msbuild_sources(project: Path, core_root: Path, dotnet: str) -> set[str]:
    project = project.resolve(strict=True)
    result = subprocess.run(
        [dotnet, "msbuild", str(project), "-getItem:Compile", "-p:Configuration=Release"],
        cwd=project.parent, check=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True,
    )
    data = json.loads(result.stdout)
    items = data.get("Items", {}).get("Compile", [])
    root = core_root.resolve(strict=True)
    paths: list[str] = []
    for item in items:
        full_path = item.get("FullPath")
        if not full_path or not full_path.endswith(".cs"):
            continue
        resolved = Path(full_path).resolve(strict=True)
        try:
            paths.append(resolved.relative_to(root).as_posix())
        except ValueError as exc:
            raise ValueError("MSBuild Compile source resolves outside MingMo.Core: " + full_path) from exc
    if len(paths) != len(set(paths)):
        raise ValueError("MSBuild Compile contains duplicate source paths")
    return set(paths)


def _people_content_sensitivity(core_root: Path) -> dict[str, str]:
    source = next((path for relative, path in core_source_files(core_root)
                   if relative.startswith("People/") and relative.endswith(".cs")
                   and relative != "SourceIdentity.cs"), None)
    if source is None:
        raise ValueError("No nested People .cs source available for fingerprint sensitivity check")
    relative = source.resolve().relative_to(core_root.resolve()).as_posix()
    before = core_source_digest(core_root)
    with tempfile.TemporaryDirectory(prefix="managed-source-fingerprint-") as temp:
        copied = Path(temp) / "MingMo.Core"
        for _, folder in rule_roots(core_root):
            shutil.copytree(folder, copied.parent / folder.name, ignore=shutil.ignore_patterns("bin", "obj"))
        if core_source_digest(copied) != before:
            raise ValueError("Incomplete source copy")
        changed = copied / relative
        changed.write_bytes(changed.read_bytes() + b"\n// isolated source fingerprint check\n")
        after = core_source_digest(copied)
    if before == after:
        raise ValueError("Changing an existing nested People source did not change source identity")
    return {"file": relative, "before": before, "after": after}


def verify(package: Path, core_root: Path, project: Path | None = None,
           dotnet: str = "dotnet") -> dict[str, object]:
    expected = {name: path.read_bytes() for name, path in unity_source_entries(core_root)}
    digest = core_source_digest(core_root)
    source_names = {name.removeprefix("unity/Runtime/") for name in expected
                    if name.startswith("unity/Runtime/") and name.endswith(".cs")}
    compile_names = None
    if project is not None:
        compile_names = set()
        for prefix, folder in rule_roots(core_root):
            proj = folder / (folder.name + ".csproj") if prefix else project
            compile_names.update(prefix + name for name in _msbuild_sources(proj, folder, dotnet))
        if compile_names != source_names:
            raise ValueError(json.dumps({
                "msbuild_compile_missing_from_source_package": sorted(compile_names - source_names),
                "source_not_compiled_by_msbuild": sorted(source_names - compile_names),
            }))
    mutation = _people_content_sensitivity(core_root)
    with ZipFile(package) as archive:
        infos = archive.infolist()
        names = [item.filename for item in infos]
        if len(names) != len(set(names)):
            raise ValueError("ZIP contains duplicate entry names")
        if archive.testzip() is not None:
            raise ValueError("ZIP CRC validation failed")
        contents = set(names)
        if len(rule_roots(core_root)) == 2:
            runtime = {n for n in contents if n.startswith(("unity/", "cli/"))}
            required = set(expected) | {"unity/package.json"} | {"cli/" + name for name in CLI_FILES}
            if runtime != required:
                raise ValueError(json.dumps({"missing_source_entries": sorted(required - runtime),
                                             "unexpected_source_entries": sorted(runtime - required)}))
            evidence = json.loads(archive.read("verification.json"))
            for dep, key in (("Core", "core"), ("People.Agency", "agency")):
                payload = archive.read(f"cli/MingMo.{dep}.dll")
                if evidence[key + "_dll_sha256"] != hashlib.sha256(payload).hexdigest():
                    raise ValueError("Mismatched CLI rule assembly " + dep)
        missing = sorted(set(expected) - contents)
        runtime_source = {
            name for name in contents
            if name.startswith("unity/Runtime/")
            and name.endswith((".cs", ".asmdef", ".asmref", ".dll", "/link.xml"))
        }
        extra = sorted(runtime_source - set(expected))
        if missing or extra:
            raise ValueError(json.dumps({"missing_source_entries": missing,
                                         "unexpected_source_entries": extra}))
        byte_mismatches = [name for name, payload in expected.items()
                           if archive.read(name) != payload]
        if byte_mismatches:
            raise ValueError(json.dumps({"source_byte_mismatches": byte_mismatches}))

        identity = archive.read("unity/Runtime/SourceIdentity.cs").decode("utf-8")
        found = re.search(r'Sha256\s*=\s*"([0-9a-f]{64})"', identity)
        if found is None or found.group(1) != digest:
            raise ValueError("Packaged SourceIdentity does not match current source tree")

        manifest_lines = archive.read("contents.sha256").decode("utf-8").splitlines()
        manifest: dict[str, str] = {}
        for line in manifest_lines:
            try:
                sha, name = line.split("  ", 1)
            except ValueError as exc:
                raise ValueError("Malformed contents.sha256 line") from exc
            if name in manifest:
                raise ValueError("Duplicate contents.sha256 path: " + name)
            manifest[name] = sha
        expected_manifest_names = contents - {"contents.sha256"}
        if set(manifest) != expected_manifest_names:
            raise ValueError("contents.sha256 paths differ from ZIP entries")
        manifest_mismatches = [name for name in expected_manifest_names
                               if manifest[name] != hashlib.sha256(archive.read(name)).hexdigest()]
        if manifest_mismatches:
            raise ValueError(json.dumps({"manifest_hash_mismatches": sorted(manifest_mismatches)}))

    return {
        "package": package.name,
        "package_bytes": package.stat().st_size,
        "package_sha256": hashlib.sha256(package.read_bytes()).hexdigest(),
        "source_identity": digest,
        "source_entries_checked": len(expected),
        "source_bytes_equal": len(expected),
        "contents_manifest_entries_checked": len(manifest),
        "msbuild_compile_sources_checked": len(compile_names) if compile_names is not None else None,
        "people_existing_file_mutation": mutation,
        "status": "PASS",
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("--core", type=Path, required=True)
    parser.add_argument("--project", type=Path, required=True,
                        help="MingMo.Core.csproj used for the real MSBuild Compile item query")
    parser.add_argument("--dotnet", default="dotnet", help="dotnet executable or offline SDK path")
    args = parser.parse_args()
    try:
        print(json.dumps(verify(args.package, args.core, args.project, args.dotnet), sort_keys=True))
    except (OSError, BadZipFile, KeyError, ValueError) as exc:
        parser.error(str(exc))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

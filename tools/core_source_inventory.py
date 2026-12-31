"""Shared, bounded inventory of production C# sources in MingMo.Core."""
from __future__ import annotations

import hashlib
import xml.etree.ElementTree as ET
from pathlib import Path
from typing import Iterable


_GENERATED_DIRS = {"bin", "obj"}


def core_source_files(core_root: Path) -> list[tuple[str, Path]]:
    """Return (relative POSIX path, file path) for every production .cs source.

    Build outputs are excluded at any depth. Resolved files must remain inside
    MingMo.Core so a source symlink cannot make the identity/package escape the
    production tree. Sorting by relative path makes the manifest deterministic.
    """
    root = Path(core_root).resolve(strict=True)
    found: list[tuple[str, Path]] = []
    for path in root.rglob("*.cs"):
        relative = path.relative_to(root)
        if any(part in _GENERATED_DIRS for part in relative.parts[:-1]):
            continue
        resolved = path.resolve(strict=True)
        try:
            resolved.relative_to(root)
        except ValueError as exc:
            raise ValueError(f"C# source resolves outside MingMo.Core: {relative.as_posix()}") from exc
        if resolved.is_file():
            found.append((relative.as_posix(), path))
    return sorted(found, key=lambda item: item[0])


def core_source_digest_from_sources(sources: Iterable[tuple[str, bytes]]) -> str:
    """Hash a source snapshot using the exact relative-path identity algorithm."""
    digest = hashlib.sha256()
    for relative, content in sorted(sources, key=lambda item: item[0]):
        if relative == "SourceIdentity.cs":
            continue
        digest.update(relative.encode("utf-8") + b"\0")
        digest.update(content.replace(b"\r\n", b"\n") + b"\0")
    return digest.hexdigest()


AGENCY = "MingMo.People.Agency"
CLI_FILES = ("MingMo.Cli.dll", "MingMo.Core.dll", AGENCY + ".dll",
             "MingMo.Cli.deps.json", "MingMo.Cli.runtimeconfig.json")


def has_agency(project: bytes) -> bool:
    """Old frozen cores can have a sibling prototype that they never used."""
    refs = list(ET.fromstring(project).iter("ProjectReference"))
    if not refs:
        return False
    if len(refs) != 1 or refs[0].attrib != {"Include": f"../{AGENCY}/{AGENCY}.csproj"}:
        raise ValueError("Unexpected rule project reference")
    return True


def rule_roots(core_root: Path) -> list[tuple[str, Path]]:
    roots = [("", core_root)]
    project = core_root / "MingMo.Core.csproj"
    if project.is_file() and has_agency(project.read_bytes()):
        agency = core_root.parent / AGENCY
        if agency.is_symlink() or not (agency / (AGENCY + ".csproj")).is_file():
            raise ValueError("Missing local Agency project")
        if (core_root / AGENCY).exists():
            raise ValueError("Agency source prefix is reserved")
        roots.append((AGENCY + "/", agency))
    return roots


def rule_sources(core_root: Path) -> list[tuple[str, Path]]:
    return [(prefix + name, path) for prefix, root in rule_roots(core_root)
            for name, path in core_source_files(root)]


def core_source_digest(core_root: Path) -> str:
    """Fingerprint the complete rule source set, preserving single-core hashes."""
    return core_source_digest_from_sources(
        (relative, path.read_bytes()) for relative, path in rule_sources(core_root)
    )


def unity_source_entries(core_root: Path) -> list[tuple[str, Path]]:
    entries = [("unity/Runtime/" + name, path) for name, path in rule_sources(core_root)]
    roots = rule_roots(core_root)
    for prefix, root in roots:
        for name in (root.name + ".asmdef", "link.xml"):
            path = root / name
            if path.is_symlink():
                raise ValueError("Unity definition must be local")
            if path.is_file():
                entries.append(("unity/Runtime/" + prefix + name, path))
            elif len(roots) > 1 and (not prefix or name.endswith(".asmdef")):
                raise ValueError("Missing Unity source dependency: " + str(path))
    if len({name for name, _ in entries}) != len(entries):
        raise ValueError("Duplicate Unity package destination")
    return sorted(entries, key=lambda item: item[0])

"""Shared, bounded inventory of production C# sources in MingMo.Core."""
from __future__ import annotations

import hashlib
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


def core_source_digest(core_root: Path) -> str:
    """Hash normalized source bytes, excluding only the root generated identity."""
    return core_source_digest_from_sources(
        (relative, path.read_bytes()) for relative, path in core_source_files(core_root)
    )


def unity_source_entries(core_root: Path) -> list[tuple[str, Path]]:
    """Return collision-free package destinations preserving source hierarchy."""
    root = Path(core_root).resolve(strict=True)
    entries = [(f"unity/Runtime/{relative}", path)
               for relative, path in core_source_files(root)]
    for name in ("MingMo.Core.asmdef", "link.xml"):
        path = root / name
        if path.is_file():
            entries.append((f"unity/Runtime/{name}", path))
    destinations = [name for name, _ in entries]
    if len(destinations) != len(set(destinations)):
        raise ValueError("Duplicate Unity source package destination")
    return sorted(entries, key=lambda item: item[0])

"""Bounded source inventory regression checks; these do not run the world."""
from __future__ import annotations

import hashlib
import sys
import tempfile
import unittest
from contextlib import chdir
from pathlib import Path
from unittest.mock import patch
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools"))

from core_source_inventory import (core_source_digest, core_source_digest_from_sources,
                                   core_source_files, unity_source_entries)  # noqa: E402
from verify_managed_source_package import _msbuild_sources, verify  # noqa: E402


class CoreSourceInventoryTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temp = tempfile.TemporaryDirectory()
        self.core = Path(self.temp.name) / "MingMo.Core"
        self.core.mkdir()

    def tearDown(self) -> None:
        self.temp.cleanup()

    def write(self, relative: str, text: str) -> None:
        path = self.core / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8", newline="")

    def test_flat_tree_identity_matches_previous_algorithm(self) -> None:
        self.write("Contracts.cs", "public class Contracts {}\r\n")
        self.write("World.cs", "public class World {}\n")
        self.write("SourceIdentity.cs", "generated\n")
        old = hashlib.sha256()
        for path in sorted(self.core.glob("*.cs"), key=lambda item: item.name):
            if path.name == "SourceIdentity.cs":
                continue
            old.update(path.name.encode("utf-8") + b"\0")
            old.update(path.read_bytes().replace(b"\r\n", b"\n") + b"\0")
        self.assertEqual(core_source_digest(self.core), old.hexdigest())
        self.assertEqual(core_source_digest_from_sources(
            (name, path.read_bytes()) for name, path in core_source_files(self.core)
        ), old.hexdigest())

    def test_nested_people_sources_are_hashed_and_packaged_without_flattening(self) -> None:
        self.write("Contracts.cs", "contract")
        self.write("People/Nature/Resident.cs", "nature")
        self.write("People/Contact/Resident.cs", "contact")
        self.write("People/Livelihood/Planner.cs", "planner")
        before = core_source_digest(self.core)
        expected = {
            "People/Contact/Resident.cs",
            "People/Livelihood/Planner.cs",
            "People/Nature/Resident.cs",
        }
        files = core_source_files(self.core)
        self.assertEqual({name for name, _ in files if name.startswith("People/")}, expected)
        packaged = dict(unity_source_entries(self.core))
        expected_package = {"unity/Runtime/" + name for name in expected}
        self.assertTrue(expected_package <= packaged.keys())
        self.assertEqual(len(expected_package), len({name for name in packaged if name in expected_package}))
        before_content_change = core_source_digest(self.core)
        self.write("People/Nature/Resident.cs", "nature changed")
        self.assertNotEqual(core_source_digest(self.core), before_content_change)
        before_new_file = core_source_digest(self.core)
        self.write("People/Decisions/Decision.cs", "decision")
        self.assertNotEqual(core_source_digest(self.core), before_new_file)

    def test_agency_is_a_separate_root_only_for_linked_builds(self) -> None:
        self.write("People/A.cs", "one")
        self.write("MingMo.Core.csproj", "<Project />")
        core_only = core_source_digest(self.core)
        agency = self.core.parent / "MingMo.People.Agency"
        agency.mkdir()
        (agency / "MingMo.People.Agency.csproj").write_text("<Project />")
        (agency / "MingMo.People.Agency.asmdef").write_text("{}")
        source = agency / "A.cs"
        source.write_text("two")
        self.assertEqual(core_source_digest(self.core), core_only)
        self.write("MingMo.Core.csproj", (ROOT/"src/MingMo.Core/MingMo.Core.csproj").read_text())
        both = core_source_digest(self.core)
        self.assertNotEqual(both, core_only)
        source.write_text("changed")
        with self.assertRaisesRegex(ValueError, "Missing Unity"):
            unity_source_entries(self.core)
        self.write("MingMo.Core.asmdef", "{}")
        self.write("link.xml", "<linker/>")
        self.assertNotEqual(core_source_digest(self.core), both)
        package = dict(unity_source_entries(self.core))
        self.assertEqual(package["unity/Runtime/MingMo.People.Agency/A.cs"].resolve(strict=True),
                         source.resolve(strict=True))
        self.assertIn("unity/Runtime/MingMo.People.Agency/MingMo.People.Agency.asmdef", package)
        self.write("MingMo.People.Agency/A.cs", "duplicate")
        with self.assertRaisesRegex(ValueError, "reserved"):
            core_source_digest(self.core)

    def test_generated_bin_and_obj_sources_are_excluded(self) -> None:
        self.write("People/Nature/Resident.cs", "production")
        self.write("People/bin/Generated.cs", "binary output")
        self.write("People/Local/obj/Generated.cs", "intermediate output")
        names = {name for name, _ in core_source_files(self.core)}
        self.assertEqual(names, {"People/Nature/Resident.cs"})

    def test_external_source_symlink_is_rejected(self) -> None:
        outside = Path(self.temp.name) / "outside.cs"
        outside.write_text("outside", encoding="utf-8")
        link = self.core / "People" / "Escape.cs"
        link.parent.mkdir(parents=True, exist_ok=True)
        try:
            link.symlink_to(outside)
        except (OSError, NotImplementedError):
            self.skipTest("symlinks unavailable in this runner")
        with self.assertRaisesRegex(ValueError, "outside MingMo.Core"):
            core_source_files(self.core)

    def test_relative_project_is_resolved_before_msbuild_changes_directory(self) -> None:
        self.write("MingMo.Core.csproj", "<Project />")
        project = Path("MingMo.Core/MingMo.Core.csproj")
        with chdir(self.temp.name), patch("verify_managed_source_package.subprocess.run") as run:
            run.return_value.stdout = '{"Items":{"Compile":[]}}'
            _msbuild_sources(project, self.core, "dotnet")
            invoked = Path(run.call_args.kwargs["cwd"]) / run.call_args.args[0][2]
            self.assertEqual(invoked.resolve(), project.resolve())

    def test_release_zip_readback_detects_missing_nested_source(self) -> None:
        self.write("People/Nature/Resident.cs", "resident")
        self.write("Contracts.cs", "contracts")
        self.write("MingMo.Core.asmdef", "{}")
        self.write("link.xml", "<linker />")
        identity = core_source_digest(self.core)
        self.write("SourceIdentity.cs", (
            'namespace MingMo.Core { public static class SourceIdentity { '
            f'public const string Sha256 = "{identity}"; }}'
        ))
        entries = {name: path.read_bytes() for name, path in unity_source_entries(self.core)}
        expected_digest_lines = "".join(
            hashlib.sha256(payload).hexdigest() + "  " + name + "\n"
            for name, payload in sorted(entries.items())
        ).encode("utf-8")
        entries["contents.sha256"] = expected_digest_lines
        package = Path(self.temp.name) / "managed.zip"
        with ZipFile(package, "w") as archive:
            for name, payload in entries.items():
                archive.writestr(name, payload)
        self.assertEqual(verify(package, self.core)["status"], "PASS")

        package_without_people_source = Path(self.temp.name) / "managed-missing-people.zip"
        with ZipFile(package_without_people_source, "w") as archive:
            for name, payload in entries.items():
                if name != "unity/Runtime/People/Nature/Resident.cs":
                    archive.writestr(name, payload)
        with self.assertRaisesRegex(ValueError, "missing_source_entries"):
            verify(package_without_people_source, self.core)

        altered = dict(entries)
        target = "unity/Runtime/People/Nature/Resident.cs"
        altered[target] = altered[target] + b"\n// wrong packaged bytes\n"
        altered["contents.sha256"] = "".join(
            hashlib.sha256(payload).hexdigest() + "  " + name + "\n"
            for name, payload in sorted(altered.items())
            if name != "contents.sha256"
        ).encode("utf-8")
        package_with_wrong_people_bytes = Path(self.temp.name) / "managed-wrong-people-bytes.zip"
        with ZipFile(package_with_wrong_people_bytes, "w") as archive:
            for name, payload in altered.items():
                archive.writestr(name, payload)
        with self.assertRaisesRegex(ValueError, "source_byte_mismatches"):
            verify(package_with_wrong_people_bytes, self.core)


if __name__ == "__main__":
    unittest.main()

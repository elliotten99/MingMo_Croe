import csv
import io
import json
import sys
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path
from unittest.mock import patch

from tools import v5_clock_audit as audit


class ClockAuditTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.original = audit.scope.inventory()
        with audit.ROWS.open(encoding="utf-8", newline="") as stream:
            cls.rows = list(csv.DictReader(stream))

    def test_offline_json_keeps_review_separate_from_evidence(self):
        capture = io.StringIO()
        with patch.object(sys, "argv", ["audit", "--json"]), redirect_stdout(capture), \
                patch.object(audit.coverage, "git", side_effect=AssertionError("Git required")):
            audit.main()
        report = json.loads(capture.getvalue())
        self.assertEqual(124, len(report["rows"]))
        self.assertEqual(124, sum(report["counts"].values()))
        self.assertEqual("not supplied", report["book"])
        self.assertIn("No C# checks run", report["notice"])
        self.assertNotEqual(report["review"], report["prior"])
        for row, old in zip(report["rows"], self.original, strict=True):
            self.assertEqual(old["id"], row["id"])
            self.assertEqual(old["counterexample"], row["prior_counterexample"])
            self.assertEqual(old["clock"], row["prior_clock"])
            self.assertIn("dotnet run -c Release --project tests/MingMo.", row["rerun"])
        resume = next(row for row in report["rows"] if row["id"] == "R20.resume")
        self.assertTrue(resume["rerun"].endswith("MingMo.WorldChecks -- interruption"))

    def reject(self, rows):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "clock.csv"
            with path.open("w", encoding="utf-8", newline="") as stream:
                writer = csv.DictWriter(stream, fieldnames=audit.FIELDS.split())
                writer.writeheader()
                writer.writerows(rows)
            with patch.object(audit.scope, "inventory", return_value=self.original):
                with self.assertRaises(ValueError):
                    audit.inventory(path)

    def test_preserves_ids_processes_and_exact_design_lines(self):
        first, second, *rest = self.rows
        self.reject([second, *rest])
        self.reject([first, first, *rest])
        self.reject([second, first, *rest])
        for field in ("process", "basis"):
            self.reject([{**first, field: second[field]}, second, *rest])
        self.reject([{**first, "basis": first["basis"] + "|03:159"}, second, *rest])

    def test_rejects_blank_obligations_broken_anchors_and_unsafe_commands(self):
        first, *rest = self.rows
        for field, value in [
            *((key, " ") for key in ("timing", "actor", "gap", "probe")),
            ("clock", "passed"),
            ("source", "../Geography.cs#Create"),
            ("source", "Geography.cs#Missing"),
            ("downstream", "/Geography.cs#Create"),
            ("downstream", "World.PlaceHistory.cs#Missing"),
            ("check", "MingMo.MissingChecks"),
            ("check", "MingMo.WorldChecks unknown-case"),
            ("check", "MingMo.WorldChecks ; exit"),
        ]:
            with self.subTest(field=field, value=value):
                self.reject([{**first, field: value}, *rest])

    def test_wage_checks_select_the_intended_people_cases(self):
        by_id = {row["id"]: row for row in audit.inventory()}
        for key, case in {
            "R05.wallet": "daily-wage-payment",
            "R10.offer": "regional-shift",
            "R10.work": "employment-world",
            "R15.enforce": "employment-justice",
        }.items():
            self.assertTrue(by_id[key]["rerun"].endswith("MingMo.PeopleCoreChecks -- --" + case), key)

    def test_required_arguments_and_command_dispatch(self):
        for suffix in ("", " --world", " --factors", " --earnings"):
            with self.assertRaises(ValueError):
                audit.command(audit.coverage.local, "MingMo.PrivateEmploymentChecks" + suffix)
        audit.command(audit.coverage.local, "MingMo.PrivateEmploymentChecks --rules")
        # A quoted switch in help text does not select a case.
        def read(path):
            return b"<OutputType>Exe</OutputType>" if path.endswith(".csproj") else b'Print("--regional-shift");'

        with self.assertRaises(ValueError):
            audit.command(read, "MingMo.PeopleCoreChecks --regional-shift")

    def test_case_requires_executable_and_entry_point(self):
        for project, source in ((b"<Project/>", b'"reviews"'),
                                (b"<OutputType>Exe</OutputType>", b"")):
            with self.assertRaisesRegex(ValueError, "executable"):
                audit.command(lambda p: project if p.endswith(".csproj") else source,
                              "MingMo.WorldChecks reviews")

    def test_book_argument_cannot_fall_back_to_local_only(self):
        with tempfile.TemporaryDirectory() as temp:
            book = Path(temp)
            (book / "02-fake.md").write_text("changed", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "design source changed"):
                audit.inventory(book=book)

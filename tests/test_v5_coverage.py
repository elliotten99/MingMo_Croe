import csv
import tempfile
import unittest
from pathlib import Path

from tools import v5_coverage as coverage


class InventoryTests(unittest.TestCase):
    def test_generic_result_is_a_declaration_not_a_call(self):
        coverage.anchor(lambda _: b"    internal static List<Record> Pending(int day)", "water", "File.cs#Pending")
        for text in (b"// internal static List<Record> Pending()", b"return Pending(31);",
                     b"private int number = Pending(0);", b"public int NotPending(int value)"):
            with self.assertRaises(ValueError):
                coverage.anchor(lambda _: text, "water", "File.cs#Pending")

    def test_tuple_result_needs_a_real_method(self):
        for result in (b"(Record bid,long authorized)", b"(int, long)", b"(Record bid,\n long authorized)"):
            coverage.anchor(lambda _: b"internal static " + result + b" Decide(int day)",
                            "trade", "Buyer.cs#Decide")
        for text in (b"// internal static (Record, long) Decide()", b"return (bid, Decide());",
                     b"internal static (Record, long) result = Decide();",
                     b"internal static (Record only) Decide()", b"private (Record, long) ReDecide()"):
            with self.assertRaises(ValueError):
                coverage.anchor(lambda _: text, "trade", "Buyer.cs#Decide")

    def test_all_links_and_limits(self):
        report = coverage.inventory()
        self.assertEqual(len(report["domains"]), 11)
        self.assertEqual(len(report["rows"]), 20)
        self.assertEqual(report["default"], "daily-livelihood-v1")
        self.assertEqual({row["status"] for row in report["rows"]}, {"located"})

    def test_reject_corrupt_inventory(self):
        with coverage.ROWS.open(encoding="utf8", newline="") as stream:
            header, *rows = csv.reader(stream)
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "mutant.csv"

            def reject(records):
                with path.open("w", encoding="utf8", newline="") as stream:
                    csv.writer(stream).writerows([header, *records])
                with self.assertRaises(ValueError):
                    coverage.inventory(path)

            reject(rows[1:])
            reject(rows + rows[:1])
            reject([rows[0] + ["extra"], *rows[1:]])
            for field, value in (("domains", "F07"), ("domains", "F99"),
                                 ("gap", " "), ("first_counterexample", ""),
                                 ("owner", "?"), ("status", "verified"),
                                 ("source", "../Game.cs#Plan"),
                                 ("check", "JusticeChecks.cs#Missing")):
                with self.subTest(field=field, value=value):
                    mutant = rows[0].copy()
                    mutant[header.index(field)] = value
                    reject([mutant, *rows[1:]])

    def test_archive_and_default_are_pinned(self):
        for target in (coverage.FIXTURE, coverage.GAME):
            def read(name):
                return b"" if name == target else (coverage.ROOT / name).read_bytes()

            with self.subTest(target=target), self.assertRaises(ValueError):
                coverage.inventory(read=read)

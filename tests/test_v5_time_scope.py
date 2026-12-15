import csv
import tempfile
import unittest
from pathlib import Path

from tools import v5_time_scope as scope


class TimeScopeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.rows = scope.inventory()

    def test_references_cover_every_responsibility(self):
        self.assertEqual({r["clock"] for r in self.rows}, scope.CLOCKS)
        groups = {r["id"].split(".")[0] for r in self.rows}
        self.assertEqual(groups, {f"R{i:02}" for i in range(1, 21)})
        self.assertEqual(len(self.rows), 124)

    def test_water_transfer_still_verifies_the_original_and_current_implementations(self):
        row = next(r for r in self.rows if r["id"] == "R03.flow")
        self.assertEqual(scope.declaration(row, False), "Continuity/Water/WaterClock.cs#ValidateTrip")
        self.assertEqual(scope.declaration(row, True), "Continuity/Water/RiverReaches.cs#Pending")

    def test_nutrition_moved_without_rewriting_the_frozen_evidence(self):
        origin = next(r for r in self.rows if r["id"] == "R06.health")
        self.assertEqual("Continuity/Households/HouseholdClock.cs#Health", origin["source"])
        self.assertEqual("Continuity/Nutrition/NutritionCohorts.cs#Issue",
                         scope.declaration(origin, current=True))
        self.assertEqual(origin["source"], scope.declaration(origin, current=False))
        self.assertEqual("Missing.cs#Absent", scope.declaration(
            {**origin, "source":"Missing.cs#Absent"}, current=True))

    def test_reject_incomplete_or_untraceable_rows(self):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "scope.csv"

            def reject(rows):
                with path.open("w", encoding="utf-8", newline="") as stream:
                    writer = csv.DictWriter(stream, fieldnames=scope.FIELDS.split())
                    writer.writeheader()
                    writer.writerows(rows)
                with self.assertRaises(ValueError):
                    scope.inventory(path)

            first, *rest = self.rows
            reject(rest)
            reject([first, first, *rest[1:]])
            for field, value in (("basis", "06:7"), ("basis", "05:7|00:1"),
                                 ("process", rest[0]["process"]), ("clock", "accepted"),
                                 ("counterexample", " "), ("source", "../Game.cs#Open"),
                                 ("source", "Continuity/Water/WaterClock.cs#Absent")):
                with self.subTest(field=field, value=value):
                    reject([{**first, field: value}, *rest])

    def test_book_is_optional_but_must_be_pinned_when_supplied(self):
        with tempfile.TemporaryDirectory() as temp:
            (Path(temp) / "02-changed.md").write_text("## 05　changed", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "design source changed"):
                scope.inventory(book=Path(temp))

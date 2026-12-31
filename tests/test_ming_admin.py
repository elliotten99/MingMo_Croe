import unittest

from tools.ming_admin.check import HERE, inputs, read, validate, validate_periods


class MingAdminChecks(unittest.TestCase):
    def test_snapshot(self):
        units = validate(*inputs())
        self.assertEqual(2008, len(units))
        self.assertEqual(2, sum(r["name"] == "通州" for r in units.values()))

    def test_invalid_ancestry(self):
        for parent in ("unknown", "mingshi.dili.40.0001", "mingshi.dili.province.南京"):
            units, points = inputs()
            units[15]["parent_unit_id"] = parent
            with self.assertRaises(ValueError):
                validate(units, points)

    def test_points_are_per_unit(self):
        units, points = inputs()
        points[0]["unit_id"] = points[1]["unit_id"]
        with self.assertRaises(ValueError):
            validate(units, points)

    def test_disjoint_periods(self):
        units = validate(*inputs())
        periods = read(HERE / "periods.csv")
        dated = validate_periods(units, periods)
        self.assertEqual(1711, len(dated))
        self.assertNotIn(("mingshi.dili.45.1517", 1633), dated)
        with self.assertRaisesRegex(ValueError, "overlap"):
            validate_periods(units, periods + [periods[0]])
        for changes in ({"parent_unit_id": periods[0]["unit_id"]}, {"source_url": ""},
                        {"last_year": "1645"}, {"first_year": "1631"}):
            with self.assertRaises(ValueError):
                validate_periods(units, [dict(periods[0], **changes)] + periods[1:])

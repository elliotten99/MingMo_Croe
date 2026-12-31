import unittest

from tools.ming_admin.check import inputs, validate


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

import unittest

from tools.ming_admin import runtime
from tools.ming_admin.check import HERE, inputs, read, validate, validate_periods
from tools.ming_admin.transport import pairs, project


class MingAdminChecks(unittest.TestCase):
    def test_core_index(self):
        self.assertEqual(runtime.generate(), runtime.TARGET.read_text(encoding="utf-8"))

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

    def test_transport_requires_verified_archive(self):
        with self.assertRaisesRegex(ValueError, "Unexpected transport archive"):
            project(b"")

    def test_transport_pairs_are_positional_and_exhaustive(self):
        nodes = [dict(route_id=route, sequence=i, node_id=f"{route}/{i}", raw_label="新店")
                 for route in ("a", "b") for i in (1, 2)]
        gap = dict(route_id="a", sequence=1, left_node_id="a/1", right_node_id="a/2")
        link = dict(route_id="b", sequence=1, left_node_id="b/1", right_node_id="b/2")
        pairs(nodes, [gap], [link])
        for gaps, links in (([], [link]), ([gap], [gap, link]), ([dict(gap, right_node_id="b/1")], [link])):
            with self.assertRaises(ValueError):
                pairs(nodes, gaps, links)
        with self.assertRaisesRegex(ValueError, "Discontinuous"):
            pairs([nodes[0], dict(nodes[1], sequence=3)], [], [])
        with self.assertRaisesRegex(ValueError, "Repeated occurrence"):
            pairs([nodes[0], dict(nodes[2], node_id="a/1")], [], [])

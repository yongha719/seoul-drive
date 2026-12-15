"""Regression probes around former placeholder streets and missing kerbs."""
import json
import unittest

from shapely import LineString, Point

from corridor import GEOMETRY, OUT, streets


class LocalStreets(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.road = streets()[0]
        cls.atlas = json.loads((OUT / "Neighborhood.json").read_bytes())

    def test_do_not_cut_through_blocks(self):
        for point in (
            (98, 2260),
            (98, 2320),
            (264, 1510),
            (530, 1660),
            (408, 1843),
            (533, 1845),
        ):
            with self.subTest(at=point):
                self.assertFalse(self.road.covers(Point(point)))

        # Retain the marked northern access to Yeoksam-ro.
        self.assertTrue(self.road.covers(LineString([(423, 1653), (456, 1654)])))

    def test_real_markings_on_both_sides(self):
        for point in (
            (-37, 324.3),
            (70, 478.9),
            (47, 748.8),
            (94, 761.78),
            (145, 1356),
            (150.8, 1405),
            (20.1, 1698.79),
            (34, 2185.85),
            (45, 2196.6),
            (-88, 2387.18),
            (-115, 2394.86),
            (43, 2590.04),
            (97, 2589.6),
        ):
            with self.subTest(at=point):
                self.assertTrue(self.road.covers(Point(point)))

    def test_local_axes_follow_paint(self):
        district = json.loads((GEOMETRY / "District.json").read_bytes())

        for way, position in (
            (417750336, (-65, 321)),
            (210332891, (68, 754.44)),
            (78061509, (41, 2191.54)),
            (72465315, (-63, 2391.96)),
            (78061501, (80, 2595.57)),
        ):
            lines = []

            for edge in district["arcs"]:
                if district["roads"][edge["road"]]["id"] != way:
                    continue

                a, b = (district["points"][edge[k]] for k in ("a", "b"))
                lines.append(LineString([(a["x"], a["z"]), (b["x"], b["z"])]))

            gap = min(line.distance(Point(position)) for line in lines)

            with self.subTest(way=way):
                self.assertLess(gap, .35)


if __name__ == "__main__":
    unittest.main()

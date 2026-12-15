"""Curb parking may narrow a street. It must not close a through route."""
import unittest
from collections import Counter

import numpy as np
import shapely as sh

import kerb_parking as parking
from corridor import GEOMETRY, OUT, streets
from road_symbols import bounds
from speed_humps import footprint, line, read


class Survey(unittest.TestCase):
    def test_unclosed_rectangle(self):
        pen = sh.LineString([[0, 5.3], [.04, 3.2], [18.07, 3.3], [18, 5.45]])
        centre, tangent, length, width = parking.dimensions(pen)

        self.assertAlmostEqual(centre[0], 9, delta=.09)
        self.assertGreater(abs(tangent[0]), .99)
        self.assertAlmostEqual(width, 2.15, delta=.09)
        self.assertAlmostEqual(length, 18, delta=.08)

    def test_incomplete_marking(self):
        for points in (
            [(1, 0), (1, 28)],
            [(0, 0), (1, 0), (1, 4), (0, 4)],
            [(1, 0), (7, 0), (7, 28), (1, 28)],
        ):
            self.assertIsNone(parking.dimensions(sh.LineString(points)))


class KerbSpace(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.spaces = read(OUT, "Parking")["spaces"]
        cls.shapes = [footprint(s) for s in cls.spaces]
        cls.tree = sh.STRtree(cls.shapes)

    def test_sites(self):
        count = Counter(s["lot"] for s in self.spaces)

        self.assertEqual(7, count[26])
        self.assertEqual(6, count[64])
        self.assertEqual(21, count[69])
        self.assertEqual(10, count[78])
        self.assertGreaterEqual(count[63], 12)
        self.assertGreaterEqual(count[0], 20)
        self.assertEqual(1, sum(s["reserved"] for s in self.spaces))

    def test_usable_bays(self):
        paved = streets()[0]
        pairs = self.tree.query(self.shapes, predicate="intersects")

        self.assertEqual(len(self.spaces), pairs.shape[1])
        self.assertTrue(sh.covers(paved, self.shapes).all())

        for item in self.spaces:
            self.assertAlmostEqual(np.hypot(item["dx"], item["dz"]), 1, places=4)
            self.assertGreaterEqual(item["width"], 2.06)
            self.assertGreaterEqual(item["length"], 5.3)
            self.assertIn(item["side"], (-1, 1))

    def test_clear_routes(self):
        # Envelope includes a car's half-width, small parking deviations
        # and extra tracking error at a corner. Also cover the reverse route.
        nodes = [line(r["p"]) for r in read(OUT, "Neighborhood")["roads"]]
        loops = [line([*r["p"], r["p"][0]]) for r in read(GEOMETRY, "Blocks")["routes"]]
        entries = parking.feeders()
        paths = nodes + loops + entries
        conflicts = self.tree.query(paths, predicate="dwithin", distance=1.33)

        self.assertEqual(0, conflicts.size)

    def test_no_pedestrian_or_stencil_conflicts(self):
        shapes = [footprint(h) for h in read(GEOMETRY, "Humps")["humps"]]

        for w in read(GEOMETRY, "Road")["walks"]:
            shapes.append(line([w["a"], w["b"]]).buffer(w["width"] * .5))

        for b in read(GEOMETRY, "City")["buildings"]:
            shapes.append(sh.Polygon(line(b.get("front", b["p"])).coords))

        for item in read(GEOMETRY, "Symbols")["symbols"]:
            shapes.append(bounds(item))

        self.assertFalse(self.tree.query(shapes, predicate="intersects").size)

    def test_respect_surviving_curb_records(self):
        # The editor clips paint only. Never delete recorded stop lines to
        # make a space, or infer bus-stop parking from a generic code 15.
        road = read(GEOMETRY, "Road")
        stalls = [r for r in road["paint"] if r["id"].startswith("11-000034853") and r["k"] == 15]

        self.assertEqual(7, len(stalls))

        for p in road["paint"]:
            if p["k"] == 4:
                self.assertFalse(self.tree.query(line(p["p"]), predicate="intersects").size)


if __name__ == "__main__":
    unittest.main()

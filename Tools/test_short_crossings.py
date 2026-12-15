"""Geometry and municipal evidence for the neighbourhood crossing model."""

import csv
import json
import unittest

from seoul_data import ROOT


class SmallCrossings(unittest.TestCase):
    def setUp(self):
        path = ROOT / "Docs/LocalWalks.csv"

        with path.open(encoding="utf-8") as source:
            self.matches = list(csv.DictReader(source))

        network = json.loads((ROOT / "Docs/LocalWalks.json").read_bytes())

        self.stops = {
            walk["key"]: (route, walk)
            for route in network["routes"]
            for walk in route.get("walks", [])
        }

    def test_only_positive_evidence(self):
        accepted = [row for row in self.matches if row["outcome"] == "included"]

        self.assertGreaterEqual(len(accepted), 12)
        self.assertEqual(len(self.stops), len(accepted))

        for row in accepted:
            self.assertEqual(row["pedLights"], "N")
            self.assertIn(row["junctionLights"], ("", "무"))
            self.assertLess(float(row["residual"]), 2.6)
            self.assertGreater(float(row["nearestLight"]), 10)
            self.assertIn(int(row["key"]), self.stops)

        self.assertTrue(any(row["outcome"] == "no record" for row in self.matches))

    def test_waiting_places_and_clearance(self):
        for route, walk in self.stops.values():
            length = route["metres"]
            at = walk["station"]
            a = walk["a"]
            b = walk["b"]
            width = ((a["x"] - b["x"]) ** 2 + (a["z"] - b["z"]) ** 2) ** .5

            self.assertTrue(3 < width < 14)
            self.assertTrue(0 <= at < length)

            if route.get("stop"):
                gap = abs(at - route["stop"]["station"])

                self.assertGreater(min(gap, length - gap), 54)

            self.assertGreater(walk["line"], 1.2)
            self.assertLess(walk["line"], 9.1)


if __name__ == "__main__":
    unittest.main()

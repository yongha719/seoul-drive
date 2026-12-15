"""Regression checks on the exported district vehicle paths."""
import json
import unittest

from corridor import OUT


class TravelLanes(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        data = json.loads((OUT / "Lanes.json").read_text(encoding="utf8"))
        cls.pairs = {pair["key"]: pair for pair in data["pairs"]}
        cls.turns = data["turns"]

    def test_new_corridors_are_continuous(self):
        for name in ("eonju", "seolleung", "nonhyeon", "samseong", "gangnam", "seoun"):
            road = self.pairs[name]

            self.assertTrue(road["alongX"])
            self.assertLess(road["start"], -840)
            self.assertGreater(road["end"], 1050)

        for name in ("teheran", "yeoksam", "bongeunsa", "dogok"):
            road = self.pairs[name]

            self.assertFalse(road["alongX"])
            self.assertLess(road["start"], -370)
            self.assertGreater(road["end"], 3100)

    def test_parallel_through_lanes(self):
        import numpy as np

        for key in ("nonhyeon", "eonju", "samseong", "bongeunsa", "dogok"):
            with self.subTest(road=key):
                inner = self.pairs[key]
                middle = self.pairs[inner["curbSide"]]

                self.assertEqual(middle.get("curbSide"), key + "-3")

                outer = self.pairs[middle["curbSide"]]
                grid = np.arange(inner["start"], inner["end"] + 1, .5)

                for side in ("positive", "negative"):
                    sign = -1 if inner["alongX"] == (side == "positive") else 1
                    lanes = []

                    for pair in (inner, middle, outer):
                        coords = np.array([[v["at"], v[side]] for v in pair["sections"]])

                        self.assertEqual(pair["start"], inner["start"])
                        self.assertEqual(pair["end"], inner["end"])
                        lanes.append(sign * np.interp(grid, *coords.T))

                    lines = np.array(lanes)
                    gap = np.diff(lines, axis=0)
                    scale = np.hypot(1, np.gradient(lines, .5, axis=1))
                    spacing = gap / np.maximum(scale[:-1], scale[1:])

                    self.assertGreater(spacing.min(), 2.42, (key, side, grid[spacing.argmin() % len(grid)]))

    def test_median_bus_platforms(self):
        from shapely import Point
        from corridor import streets

        self.assertIn("gangnam-bus", self.pairs)

        routes = json.loads((OUT / "Transit.json").read_text(encoding="utf8"))
        road = self.pairs["gangnam-bus"]
        carriageway, grass, _ = streets()
        count = 0

        for stop in routes["stops"]:
            if not stop["lane"].startswith("gangnam-bus."):
                continue

            x = stop["x"]
            south = stop["lane"].endswith(".S")
            key = "positive" if south else "negative"
            sign = -1 if south else 1
            rows = road["sections"]
            a = next(row for row in reversed(rows) if row["at"] <= x)
            b = next(row for row in rows if row["at"] > x)
            z = a[key] + (x - a["at"]) * (b[key] - a[key]) / (b["at"] - a["at"])

            wheel = Point(x, z + sign * 1.34)
            self.assertTrue(carriageway.contains(wheel), stop["id"])
            # The base lane continues past the off-line boarding cell.
            # A stopping service moves across the broken white divider.
            width = 1.35

            while width < 6.3 and carriageway.contains(Point(x, z + sign * width)):
                width += .05

            waiting = Point(x, z + sign * (width + .77))
            self.assertLess(width, 5, stop["id"])
            self.assertFalse(carriageway.contains(waiting), stop["id"])
            self.assertFalse(grass.contains(waiting), stop["id"])
            count += 1

        self.assertEqual(count, 6)

    def test_turns_are_not_bound_to_list_order(self):
        paths = set()
        linked = set()

        for name, road in reversed(self.pairs.items()):
            directions = ("S", "N") if road["alongX"] else ("E", "W")
            paths.update(f"{name}.{side}" for side in directions)
            self.assertGreater(len(road["sections"]), 2)

        for movement in self.turns:
            self.assertIn(movement["incoming"], paths)
            self.assertIn(movement["outgoing"], paths)
            linked.add((movement["incoming"], movement["outgoing"]))

        self.assertIn(("gangnam-left.S", "teheran-2.E"), linked)
        self.assertIn(("teheran.W", "gangnam-bus.S"), linked)
        self.assertIn(("teheran-4.W", "gangnam-bus.N"), linked)
        self.assertIn(("teheran-4.E", "eonju-3.S"), linked)
        self.assertIn(("dogok-3.E", "nonhyeon-3.S"), linked)

    def test_cross_traffic_supplies_both_arms_of_gangnam_daero(self):
        for suffix, outlet in (("W", "S"), ("E", "N")):
            expected = [
                route for route in self.turns
                if route["site"] == 2968 and route["incoming"] == "yeoksam." + suffix
                and route["outgoing"] == "gangnam." + outlet
            ]

            self.assertEqual(len(expected), 1)

    def test_samples_have_same_handedness(self):
        for key, channel in self.pairs.items():
            station = -float("inf")

            for section in channel["sections"]:
                self.assertLess(station, section["at"], key)

                side = -1 if channel["alongX"] else 1
                gap = side * (section["positive"] - section["negative"])

                self.assertGreater(gap, 2.45, f"{key} at {station}")
                station = section["at"]


if __name__ == "__main__":
    unittest.main()

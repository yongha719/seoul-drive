"""Check the link between visible medians and the actual driving surface."""
import json
import unittest

import shapely as sh

from corridor import GEOMETRY, streets


class CrossingIslands(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.asphalt, cls.grass, _ = streets()
        cls.data = json.loads((GEOMETRY / "Road.json").read_bytes())

        sh.prepare(cls.asphalt)

    def test_seolleung_connectors(self):
        for start, end in [(1981, 2008), (2036, 2066)]:
            path = sh.LineString([(1, start), (1, end)])

            self.assertFalse(self.asphalt.intersects(path.buffer(.54)))
            self.assertFalse(self.grass.intersects(path))

            for x in [-3.1, 5]:
                lane = sh.LineString([(x, start), (x, end)])

                self.assertTrue(self.asphalt.contains(lane.buffer(1.2)))

    def test_mast_footings(self):
        points = [
            (.50, 891.3), (.88, 1451.1), (1.2, 2008), (1, 2036),
            (-1015.35, 3), (-1075, -5.41), (-428, -7.5),
            (-369, 1.75), (281, -11.2), (324, -1.9),
        ]

        for point in points:
            self.assertFalse(self.asphalt.intersects(sh.Point(point).buffer(.5)), point)

    def test_posco_crossings(self):
        # Former bus islands separated the two halves by about 25 metres.
        for station in [2719, 2766]:
            crossing = [
                walk for walk in self.data["walks"]
                if abs(walk["a"]["z"] - station) < 2
                and abs(walk["b"]["z"] - station) < 2
                and abs(walk["a"]["x"]) < 23
            ]

            self.assertEqual(len(crossing), 1)

            first, last = sorted(end["x"] for end in (crossing[0]["a"], crossing[0]["b"]))

            self.assertLess(first, -14)
            self.assertGreater(last, 16)
            self.assertTrue(self.asphalt.contains(sh.Point(1, station).buffer(3)))

        old = {"06-0000031291", "06-0000031294"}
        current = {item["id"] for item in self.data["walks"]}

        self.assertFalse(current & old)


if __name__ == "__main__":
    unittest.main()

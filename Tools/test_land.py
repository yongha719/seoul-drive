"""Reject a backdrop clipped at the old boulevard and a missing park relation."""
import json
import struct
import unittest

import numpy as np
import shapely as sh

from corridor import GEOMETRY
from region import DRIVE, RELIEF


def surfaces():
    with (GEOMETRY / "Topology.bytes").open("rb") as source:
        magic, count = struct.unpack("<4si", source.read(8))

        if magic != b"ST01":
            raise ValueError(magic)

        for _ in range(count):
            size = struct.unpack("<i", source.read(4))[0]
            yield np.fromfile(source, "<f4", 2 * size).reshape(-1, 3, 2)


def area(pieces):
    a, b, c = pieces.astype(float).transpose(1, 0, 2)
    u = b - a
    v = c - a

    return abs(u[:, 0] * v[:, 1] - u[:, 1] * v[:, 0]).sum() / 2


class LandCoverage(unittest.TestCase):
    def test_park_and_tree_cover(self):
        data = json.loads((GEOMETRY / "Parks.json").read_bytes())
        wall = sh.MultiLineString([
            [[p["x"], p["z"]] for p in row["p"]]
            for row in data["walls"]
        ])
        trees = sh.points([(p["x"], p["z"]) for p in data["trees"]])
        park = sh.box(-630, 1980, -375, 2340)

        self.assertGreater(wall.length, 1530)
        self.assertLess(wall.length, 2110)
        self.assertGreater(sh.contains(park, trees).sum(), 650)

    def test_exterior_ground(self):
        regions = list(surfaces())

        self.assertEqual(len(regions), 6)

        road, walk, green, curb, stripes, lots = regions
        expected = sh.box(*RELIEF).area
        measured = sum(area(layer) for layer in (road, walk, green, curb, lots))
        low = lots.min(axis=(0, 1))
        high = lots.max(axis=(0, 1))

        self.assertAlmostEqual(expected, measured, delta=120)
        self.assertGreater(area(green), 300000)
        self.assertTrue(np.all(low <= np.asarray(DRIVE[:2]) - 200))
        self.assertTrue(np.all(high >= np.asarray(DRIVE[2:]) + 200))
        self.assertGreater(area(stripes), 500)


if __name__ == "__main__":
    unittest.main()

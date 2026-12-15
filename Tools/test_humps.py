"""Match the road first. A painted hump must never enter the suspension solver."""
import unittest

import numpy as np
import shapely as sh
from shapely.affinity import rotate

from speed_humps import Matcher, footprint


def site(width=8, length=3.6):
    return sh.box(-width / 2, -length / 2, width / 2, length / 2)


def fit(paint, paving, crosswalks=(), kind="001", angle=0):
    def turn(shape):
        return rotate(shape, angle, origin=(0, 0))

    centre = turn(sh.LineString([(0, -25), (0, 25)]))
    matcher = Matcher(turn(paving), [centre], [turn(p) for p in crosswalks])

    return matcher.match(turn(paint), kind)


class SpeedHumps(unittest.TestCase):
    def test_survey_class(self):
        for code, rise in (("001", .1), ("002", 0)):
            row, status = fit(site(), site(9, 30), kind=code)

            self.assertEqual("accepted", status)
            self.assertEqual(rise, row["rise"])
            self.assertAlmostEqual(row["length"], 3.6, delta=.03)

        self.assertIsNone(fit(site(), site(9, 30), kind="999")[0])

    def test_skewed_page_edge(self):
        for angle in (12, 84, 127, 215):
            paving = sh.box(-2, -40, 4.5, 40)
            row, status = fit(site(), paving, angle=angle)
            expected = rotate(paving, angle, origin=(0, 0))

            self.assertEqual("accepted", status)
            self.assertGreater(row["width"], 5.4)
            self.assertLess(row["width"], 6.01)
            self.assertTrue(expected.contains(footprint(row)))

            axis = np.radians(angle)
            dot = -np.sin(axis) * row["dx"] + np.cos(axis) * row["dz"]

            self.assertAlmostEqual(1, abs(dot), places=5)

    def test_unverified_survey(self):
        paving = site(8, 30)
        crossing = sh.box(-5, -1, 5, 1)

        self.assertIsNone(fit(site(9, 11), paving)[0])
        self.assertIsNone(fit(site(), site(3, 30))[0])
        self.assertIsNone(fit(site(), paving, [crossing])[0])

    def test_do_not_bridge_a_refuge(self):
        road = site(9, 30).difference(sh.box(-1, -9, 1, 9))

        self.assertIsNone(fit(site(), road)[0])

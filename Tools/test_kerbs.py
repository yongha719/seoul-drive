"""Road-width checks at locations with clear outer stripes in the Seoul inventory."""

import unittest

import numpy as np

from corridor import NONHYEON, profiles


class StreetEdges(unittest.TestCase):
    def test_either_side_of_yeoksam(self):
        station, left, right = np.asarray(NONHYEON).T
        cuts = [
            (-390, 872.1, 892.4),
            (51, 864.4, 885.4),
            (105, 862.1, 886.2),
            (150, 863.9, 886.8),
            (235, 865.6, 886.8),
            (610, 861.7, 882.8),
        ]

        for step, lo, hi in cuts:
            with self.subTest(at=step):
                a = np.interp(step, station, left)
                b = np.interp(step, station, right)

                self.assertLess(abs(a - lo), 1.17)
                self.assertLess(abs(b - hi), 1.17)
                self.assertGreaterEqual(b - a, hi - lo - .4)

    def test_ordered_profiles(self):
        for rows, _ in profiles():
            t, a, b = np.asarray(rows).T

            self.assertGreater(np.min(np.diff(t)), 0)
            self.assertGreater(np.min(b - a), 4.9)

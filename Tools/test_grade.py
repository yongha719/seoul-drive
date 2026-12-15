"""Check the effects of constraining ground to an estimated road section."""
import unittest

import numpy as np

from terrain import roadbed


class Crossfall(unittest.TestCase):
    def setUp(self):
        self.axis = np.arange(-192, 196, 4)
        self.x, self.z = np.meshgrid(self.axis, self.axis)
        self.rows = [(-160, -12, 12), (160, -12, 12)]
        self.mask = (np.abs(self.z) < 110) & (np.abs(self.x) < 10)

    def test_keep_long_grade_reduce_bank(self):
        raw = 33 + .06 * self.z + .20 * self.x
        fitted = roadbed(raw, self.axis, self.axis, [(self.rows, False)])
        along, across = np.gradient(fitted, 4)

        self.assertGreater(along[self.mask].min(), .055)
        self.assertLess(np.abs(across[self.mask]).max(), .025)
        self.assertAlmostEqual(fitted[48, 48], 33, places=3)

    def test_hill_must_not_be_moved_onto_the_first_alley(self):
        raw = 34 + 11 * np.exp(-((self.x - 62) / 36) ** 2)
        fitted = roadbed(raw, self.axis, self.axis, [(self.rows, False)])
        along, across = np.gradient(fitted, 4)

        self.assertGreater(fitted.max() - fitted.min(), 6)
        self.assertLess(np.abs(across).max(), .151)
        self.assertLess(np.abs(across[self.mask]).max(), .03)

    def test_side_street_can_follow_a_hill_without_leaning_into_it(self):
        from street_grades import LocalGrades

        raw = 29 + self.x * .095 + self.z * .045
        road = {
            "width": 6.5,
            "p": [{"x": 0, "z": -160}, {"x": 0, "z": 160}],
        }
        profile = LocalGrades([road], self.axis, self.axis)
        fitted = profile.correct(raw, np.zeros_like(raw))
        along, across = np.gradient(fitted, 4)
        lane = self.mask & (np.abs(self.x) <= 4)

        self.assertGreater(along[lane].min(), .04)
        self.assertLess(np.abs(across[lane]).max(), .035)

    def test_rotation_equivalence(self):
        raw = 44 + .038 * self.z + .17 * self.x
        north = roadbed(raw.T, self.axis, self.axis, [(self.rows, True)])
        east = roadbed(raw, self.axis, self.axis, [(self.rows, False)])

        np.testing.assert_allclose(north.T, east, atol=1e-4)

    def test_no_seam_where_roads_cross(self):
        raw = 35 - .08 * self.z + .08 * self.x
        roads = [(self.rows, True), (self.rows, False)]
        fitted = roadbed(raw, self.axis, self.axis, roads)
        reverse = roadbed(raw, self.axis, self.axis, roads[::-1])
        area = (np.abs(self.z) < 25) & (np.abs(self.x) < 25)
        slope = np.hypot(*np.gradient(fitted, 4))

        self.assertLess(slope[area].max(), .105)
        np.testing.assert_allclose(fitted, reverse, atol=1e-5)


if __name__ == "__main__":
    unittest.main()

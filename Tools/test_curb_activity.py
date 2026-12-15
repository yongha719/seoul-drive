import json
import unittest

import numpy as np

from corridor import GEOMETRY
from curb_activity import DateCounts, offset, place_at


class SourceTests(unittest.TestCase):
    def test_duplicate_dates_do_not_create_another_stop(self):
        survey = DateCounts(np.array([
            [1, 1, 20250715],
            [2, 1, 20250715],
            [3, 1, 20250716],
            [3, 1, 20250930],
            [200, 1, 20250901],
        ]))

        self.assertEqual(survey.days((0, 0), 18), 3)
        self.assertEqual(survey.days((150, 0), 18), 0)

    def test_bay_reserves_space_for_mirrors_and_swing(self):
        self.assertAlmostEqual(offset(0), 1)
        self.assertAlmostEqual(offset(19.1), 0)
        self.assertAlmostEqual(offset(-19.1), 0)
        self.assertAlmostEqual(offset(5.5), 1)
        self.assertAlmostEqual(offset(-5.5), 1)
        self.assertLess(abs(offset(18.99) / .01), .002)

    def test_wrapped_distance_uses_real_sample_spacing(self):
        loop = np.array([[0, 0], [0, 2], [2, 2], [2, 0]], dtype=float)

        self.assertTrue(np.allclose(place_at(loop, 2, np.array([-1, 7, 15])), [[1, 0]] * 3))

    def test_tickets_do_not_enter_the_game(self):
        data = json.loads((GEOMETRY / "Blocks.json").read_bytes())
        selected = [route["stop"] for route in data["routes"] if "stop" in route]

        self.assertGreater(len(selected), 25)

        for stop in selected:
            self.assertEqual(set(stop), {"station", "inset", "weight"})
            self.assertGreater(stop["station"], 0)
            self.assertLess(stop["inset"], 2)
            self.assertGreaterEqual(stop["weight"], 0)
            self.assertLessEqual(stop["weight"], 1)


if __name__ == "__main__":
    unittest.main()

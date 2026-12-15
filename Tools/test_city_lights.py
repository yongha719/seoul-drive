"""The emissive layer repeats every sixteen floors, preserving the window frames."""
import unittest

import numpy as np
from PIL import Image

from facades import CONFIG, OUTPUT, night_windows
from light_survey import percentiles


class DistanceTests(unittest.TestCase):
    def test_omit_self_and_report_cohort_size_within_100_metres(self):
        coords = np.array([[0, 0], [15, 0], [37, 0], [200, 0]], dtype=float)
        first, second = list(percentiles(coords))

        self.assertEqual(first[:2], (1, 3))
        self.assertEqual(first[4], 15)
        self.assertEqual(second[:2], (2, 3))
        self.assertEqual(second[4], 37)


class WindowTests(unittest.TestCase):
    def test_each_tile_preserves_frames_and_has_varied_occupancy(self):
        y, x = np.mgrid[:1024, :1024]
        u = x % 32 * 4 + 2
        v = y % 64 * 4 + 2

        for index, setup in enumerate(CONFIG):
            with self.subTest(style=index):
                _, _, _, margin, base, top, mullion = setup
                surface = night_windows(index, setup)
                rgb = np.asarray(surface)
                ink = rgb.max(axis=2)
                occupied = ink.reshape(16, 64, 32, 32).max(axis=(1, 3)) > 48
                frame = (
                    (u < margin + 5) | (u > 127 - margin - 5) |
                    (v < top + 5) | (v > 255 - base - 5) |
                    (abs(u - 64) <= max(2, mullion // 2))
                )

                self.assertEqual(rgb.shape, (1024, 1024, 3))
                self.assertEqual(int(ink[frame].max()), 0)
                self.assertGreater(occupied.mean(), .16)
                self.assertLess(occupied.mean(), .83)
                self.assertGreater(len(np.unique(occupied, axis=0)), 10)
                self.assertFalse(np.array_equal(occupied[:, :8], occupied[:, 8:16]))
                self.assertGreater(int(ink.max()), 150)

    def test_asset_matches_seed(self):
        for index in [0, 7, 12, 15]:
            with Image.open(OUTPUT / f"Rooms{index}.png") as saved:
                self.assertEqual(saved.tobytes(), night_windows(index, CONFIG[index]).tobytes())


if __name__ == "__main__":
    unittest.main()

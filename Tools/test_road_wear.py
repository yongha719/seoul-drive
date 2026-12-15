import unittest

import numpy as np

import road_wear as wear


class RoadWearTest(unittest.TestCase):
    def test_decimal_months_in_the_2026_release(self):
        self.assertEqual(wear.completion('2024.1'), 202410)
        self.assertEqual(wear.completion('2024.01'), 202401)
        self.assertEqual(wear.completion('2023.11'), 202311)

        with self.assertRaises(ValueError):
            wear.completion('2026.13')

    def test_repair_history_has_a_direction(self):
        jobs = (
            wear.Work(3, '테헤란로', 1400, 2744, False, 202206),
            wear.Work(280, '테헤란로', 2021, 2744, False, 202410),
            wear.Work(527, '삼성로', 0, -744, True, 202606),
        )
        z = np.array([874, 1500, 2090, 2590, 2800])

        east = wear.latest(jobs, '테헤란로', True, z)
        west = wear.latest(jobs, '테헤란로', False, z)

        self.assertEqual(east.tolist(), [0, 202206, 202410, 202410, 0])
        self.assertFalse(west.any())

        for direction in [True, False]:
            north = wear.latest(jobs, '삼성로', direction, np.array([-800, -400]))
            self.assertEqual(north.tolist(), [0, 202606])

    def test_lane_contains_two_uneven_wheel_tracks(self):
        metres = np.linspace(390, 950, 1600)
        span = np.arange(-2, 2.01, .05)
        years = np.zeros(len(metres), dtype=int)
        film = wear.profile(metres, span[None, :], 13, years)
        mean = film.mean(axis=0)

        self.assertGreater(mean[40] - mean[24], 18)
        self.assertGreater(mean[40] - mean[56], 18)
        self.assertGreater(film[:, 56].std(), 4)
        self.assertTrue(np.all(film[:, (0, -1)] == 0))

    def test_seams_match_across_positive_and_negative_bounds(self):
        axis = np.arange(-100, 301, 10)
        stops = np.array([30.3, 147.4])
        path = wear.Track("테헤란로", False, True, axis, np.sin(axis / 19) + 7, 124, stops)

        for a in (-1, 0):
            left = wear.surface([path], [], 0, a)
            right = wear.surface([path], [], 0, a + 1)
            border = wear.MARGIN * 2

            np.testing.assert_array_equal(left[-border:, :], right[:border, :])
            self.assertGreater(np.ptp(right), 18)

    def test_mips_and_block_encoding(self):
        random = np.random.default_rng(4002)
        samples = random.uniform(54, 165, size=(96, 224)).astype(np.uint8)
        data = wear.compress(samples)
        expected = 0
        width, height = 224, 96

        while True:
            expected += ((width + 3) // 4) * ((height + 3) // 4) * 8

            if width == height == 1:
                break

            width = max(1, width // 2)
            height = max(1, height // 2)

        self.assertEqual(len(data), expected)
        recovered = wear.decode(data, 224, 96)
        difference = np.abs(recovered.astype(float) - samples)

        self.assertLessEqual(difference.max(), 23)
        self.assertLess(difference.mean(), 9)

    def test_work_entirely_on_a_neighbours_margin_skips_the_texture(self):
        samples = np.full((wear.TEXELS, wear.TEXELS), wear.NEUTRAL, dtype=np.uint8)
        samples[10:12, 380:384] = 35

        self.assertIsNone(wear.crop(samples, (28, 48, 870, 870)))

        samples[37:39, 380:384] = 66

        # One triangle in this cell extends into the neighbour.
        self.assertIsNotNone(wear.crop(samples, (28, 33, 870, 870)))

    def test_sparse_tiles_crop_on_block_boundaries(self):
        blank = np.full((wear.TEXELS, wear.TEXELS), wear.NEUTRAL, dtype=np.uint8)
        self.assertIsNone(wear.crop(blank))

        blank[56:700, 355:401] = 68
        x, z, samples = wear.crop(blank)

        self.assertEqual((x % 32, z % 32), (0, 0))
        self.assertTrue(np.all(np.array(samples.shape) % 32 == 0))
        self.assertTrue(np.all(samples[:, [0, -1]] == wear.NEUTRAL))
        self.assertLess(samples.shape[1], 180)


if __name__ == "__main__":
    unittest.main()

"""Behavioral checks for the SPaT compiler. Run from Tools with unittest."""

import unittest

import numpy as np

from signal_history import Stage
from signal_programs import (
    clean_phases,
    direction_codes,
    estimate_period,
    intervals,
    permitted_walk,
    sample_states,
)


def test_signal(period, windows, tag="WT_STSG", skip=False):
    times = np.arange(period * 11) + .37
    seconds = np.floor(times).astype(int) % period
    colors = np.zeros(len(times), dtype=int)

    for start, green, clear in windows:
        since = (seconds - start) % period
        colors[since < green] = 1
        colors[(since >= green) & (since < green + clear)] = 2

    if skip:
        mask = np.random.RandomState(902).rand(len(times)) < .32
        times = times[mask]
        colors = colors[mask]

    return Stage(tag, times, colors, np.full(times.shape, -1), np.full(times.shape, 4))


class SignalPrograms(unittest.TestCase):
    def test_observed_period_without_countdown(self):
        straight = test_signal(161, [(126, 52, 4)], skip=True)
        hour = {straight.tag: straight}

        self.assertEqual(estimate_period(hour), 161)

    def test_wrap_around_green_when_bursts_are_missing(self):
        windows = [(137, 66, 4)]
        straight = test_signal(166, windows, skip=True)

        self.assertEqual(intervals(straight, 166), windows)

    def test_two_real_openings_inside_a_period(self):
        windows = [(16, 66, 3), (120, 28, 3)]
        straight = test_signal(170, windows)
        straight.color[33::170] = 0
        straight.color[106::170] = 1

        self.assertEqual(intervals(straight, 170), windows)

    def test_arrow_can_be_on_with_same_direction_green(self):
        straight = [[(6, 34, 4)], [(44, 34, 4)], [(82, 30, 5)], [(82, 30, 5)]]
        arrow = [[(6, 34, 4)], [(42, 36, 4)], [], []]

        clean_phases(straight, arrow, 120)

        self.assertEqual(arrow[1], [(44, 34, 4)])
        self.assertEqual(straight[1], [(44, 34, 4)])

    def test_walk_green_cannot_step_into_crossing_traffic(self):
        straight = [[(19, 64, 3)], [(19, 64, 3)], [(130, 44, 5)], [(130, 53, 5)]]
        arrow = [[(87, 39, 3)], [(87, 39, 3)], [], []]
        raw = [(92, 78, 18)]
        safe = permitted_walk(2, raw, straight, arrow, 170)

        self.assertTrue(safe)
        self.assertTrue(all(start >= 129 for start, _, _ in safe))
        self.assertFalse(np.any(sample_states(safe, 170)[19:129]))

    def test_north_curve_approaches_are_kept_on_their_own_axis(self):
        self.assertEqual(direction_codes(2290), ("SW", "NE", "NW", "SE"))
        self.assertEqual(direction_codes(2984), ("WT", "ET", "NW", "SE"))
        self.assertEqual(direction_codes(7748), ("SW", "NE", "NW", "SE"))

    def test_only_use_a_real_snapshot_of_the_seocho_dawn_plan(self):
        from signal_programs import fitting_samples

        archive = np.array([[26, 580], [26, 1799.9], [26, 1800], [26, 2000]])

        self.assertEqual(len(fitting_samples(3010, 6, archive)), 2)
        self.assertEqual(len(fitting_samples(3010, 18, archive)), 4)
        self.assertEqual(len(fitting_samples(2212, 6, archive)), 4)

    def test_invalid_seolleung_extension_days_are_kept_out_of_the_fit(self):
        from signal_programs import fitting_samples

        archive = np.array([[4, 10], [10, 515], [18, 1100], [26, 900]])

        self.assertEqual(len(fitting_samples(22212, 8, archive)), 2)
        self.assertEqual(len(fitting_samples(2212, 8, archive)), 4)

    def test_oblique_road_at_posco_has_its_own_channels(self):
        self.assertEqual(direction_codes(2214), ("WT", "ET", "NW", "SE"))


if __name__ == "__main__":
    unittest.main()

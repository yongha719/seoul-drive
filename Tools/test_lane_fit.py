"""The lane chooser must keep an ordered stream through gaps in paint."""
import unittest

import numpy as np

from lane_fit import fit_group


class LaneFit(unittest.TestCase):
    def test_follow_paint_not_noisy_guess(self):
        stations = np.arange(145)
        weave = np.sin(stations / 25)
        section = np.column_stack([weave + d for d in (0, 3.2, 6.4, 9.6)])
        mids = np.column_stack([weave + 1.6, weave + 4.8])
        initial = mids - 1.63
        row_kind = np.tile([1, 6, 6, 10], (len(stations), 1))

        section[64:74, :] = np.nan
        rows = fit_group(
            initial, section, row_kind, np.full(len(stations), 9.6) + weave,
            np.full(len(stations), 1.0),
        )

        np.testing.assert_allclose(rows, mids, atol=.25)
        self.assertGreater(np.diff(rows, axis=1).min(), 3)

    def test_long_junction_does_not_snap_to_next_lane(self):
        stations = np.arange(120)
        rows = np.tile([0., 3., 6., 9.], (len(stations), 1))
        kinds = np.tile([1, 6, 6, 9], (len(stations), 1))
        guide = np.tile([1.5, 4.5], (len(stations), 1))

        rows[30:91, :] = np.nan
        guide[47:71, :] += 1.67
        result = fit_group(
            guide, rows, kinds, np.full(len(stations), 9.0),
            np.full(len(stations), 1.0),
        )

        self.assertLess(np.max(np.abs(np.diff(result, axis=0))), .17)
        self.assertLess(result[80, 0], 2.3)

    def test_median_always_beats_shorter_travel(self):
        stations = np.arange(135)
        rows = np.tile([0., 3., 6., 9.], (len(stations), 1))
        kinds = np.tile([1, 6, 6, 9], (len(stations), 1))
        guide = np.tile([.95, 4.07], (len(stations), 1))

        rows[60:79, 0] = np.linspace(0, .95, 19)
        rows[79:98, 0] = np.linspace(.95, 0, 19)
        result = fit_group(
            guide, rows, kinds, np.full(len(stations), 9.0),
            np.full(len(stations), 1.0),
        )

        self.assertGreater(np.min(result[:, 0] - rows[:, 0]), 1.02)
        self.assertGreater(np.min(result[:, 1] - result[:, 0]), 2.55)


if __name__ == "__main__":
    unittest.main()

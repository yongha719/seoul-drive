"""Complete adjacent through lanes within the surveyed carriageway.

The original guides are the two references used to reconstruct each kerb.
This pass is deliberately after that fit. It does not increase the road width
to make room for more traffic. +X runs south; +Z runs east.
"""

import numpy as np

from lane_fit import compress, fit_group, intersections, smooth, spans


# Adopt the common through width rather than a temporary flare at the
# junction. Retain independent turn pockets and the existing curb feed.
WIDE = ("nonhyeon", "eonju", "samseong", "bongeunsa", "dogok")


def sample(pair, grid, side):
    table = np.array([(row["at"], row[side]) for row in pair["sections"]])

    return np.interp(grid, *table.T)


def dividing_line(grid, paint, kinds, low, high):
    # Estimate the road's centre only from longitudinal yellow dividers
    # between the existing paths. Double lines use their common midpoint.
    eligible = (kinds == 1) & (paint > low[:, None] + .92) & (paint < high[:, None] - .92)
    signal = np.where(eligible, paint, 0).sum(axis=1)
    count = eligible.sum(axis=1)
    available = count > 0
    mid = np.interp(grid, grid[available], signal[available] / count[available])
    mid = np.clip(mid, low + 1.22, high - 1.22)

    return smooth(mid, 11)


def enforce_spacing(tracks, lo, hi, scale):
    # Preserve a longitudinally smooth minimum centre separation before
    # the metre samples are reduced to piecewise linear segments.
    gap = 2.74 * scale

    for _ in range(2):
        for i in range(1, tracks.shape[1]):
            deficit = np.maximum(0, gap + tracks[:, i - 1] - tracks[:, i])

            tracks[:, i] += .5 * deficit
            tracks[:, i - 1] -= .5 * deficit

        tracks[:, 0] = np.maximum(lo, tracks[:, 0])
        tracks[:, -1] = np.minimum(hi, tracks[:, -1])

    return tracks


def through_tracks(key, pairs, marks, kinds, grid, median, edge, scale, side, sign):
    inner = median * sign
    outer = edge * sign
    span = (outer - inner) / scale
    step = np.clip((span - .3) / 3, 2.81, 3.00) * scale
    old = sample(pairs[key], grid, side) * sign
    ref = 0.7 * (old - 2.7 * scale) + 0.3 * (outer - 7.45 * scale)
    first = smooth(np.maximum(inner + 1.42 * scale, ref), 26)

    if key == "samseong" and side == "negative":
        # North of the southbound left-turn pocket the divider moves
        # across one full lane. Keep the three outer continuous tracks.
        transition = np.clip(np.minimum(grid - 451, 752 - grid) / 35, 0, 1)
        preferred = np.maximum(first, smooth(outer - 7.29 * scale, 21))

        first += transition * (preferred - first)

    if key == "dogok" and side == "negative":
        # On the Hanti approach the widening is outside the through lanes.
        transition = np.clip(np.minimum(grid - 1790, 2028 - grid) / 40, 0, 1)

        first += transition * (inner + 1.5 * scale - first)

    guide = np.column_stack((first, first + step, first + 2 * step))
    low = inner + 1.22 * scale
    high = outer - 1.38 * scale

    if key == "samseong":
        # The two turn pockets at POSCO are independent of through traffic.
        turn = pairs["samseong-left"]
        station = grid if side == "positive" else -grid
        pocket = sample(turn, grid, side) * sign
        reach = turn["start"] if side == "positive" else -turn["end"]
        active = (station >= reach - 5) & (station < -13)
        ramp = .145 * grid

        low[active] = np.maximum(low[active], pocket[active] + 2.8 * scale[active])

        rising = np.maximum.accumulate(low + ramp) - ramp
        falling = np.maximum.accumulate((low - ramp)[::-1])[::-1] + ramp

        low = np.maximum(rising, falling)
        guide += smooth(np.maximum(0, low - first), 19)[:, None]

    result = fit_group(guide, marks * sign, kinds, outer, scale)

    if key == "dogok" and side == "negative":
        # Hyoryeong-ro drops a lane beyond the Muji-gae apartment turn.
        # The inside spline past the turn is used only to build the arc.
        keep = grid < -320
        portion = grid < -306
        narrow = fit_group(
            guide[portion, 1:], marks[portion] * sign, kinds[portion], outer[portion], scale[portion],
        )
        ramp = np.clip((-grid[portion] - 315) / 43, 0, 1)

        low[keep] -= 3.16 * scale[keep]
        result[portion, 1:] += ramp[:, None] * (narrow - result[portion, 1:])
        result[portion, 0] = np.minimum(result[portion, 0], result[portion, 1] - 2.83 * scale[portion])

    result = enforce_spacing(result, low, high, scale)

    return result * sign


def expand(pairs, paint, profiles):
    catalog = {p["key"]: p for p in pairs}
    lines = spans(paint)

    for key in WIDE:
        lane = catalog[key]
        old = catalog[key + "-2"]
        grid = np.arange(lane["start"], lane["end"] + 1)
        knots, low, high = np.array(profiles[lane["road"]]).T
        left = np.interp(grid, knots, low)
        right = np.interp(grid, knots, high)
        middle = .5 * (left + right)
        slope = np.gradient(smooth(middle, 21))
        scale = np.hypot(1., slope)
        marks, kinds = intersections(lines, lane["alongX"], grid, middle, slope)
        positive = sample(lane, grid, "positive")
        negative = sample(lane, grid, "negative")
        median = dividing_line(grid, marks, kinds, np.minimum(positive, negative), np.maximum(positive, negative))
        traces = []

        for side in ("positive", "negative"):
            sign = -1 if lane["alongX"] == (side == "positive") else 1
            edge = left if sign < 0 else right

            traces.append(through_tracks(key, catalog, marks, kinds, grid, median, edge, scale, side, sign))

        # A new through stream receives its own base traffic. Only the
        # outermost stream inherits weights for drivers from side streets.
        middle_lane = dict(
            lane,
            key=key + "-2",
            curbSide=key + "-3",
            spacing=round(1.12 * lane["spacing"]),
            reverseSpacing=round(1.12 * lane["reverseSpacing"]),
        )
        old["key"] = key + "-3"
        pairs.append(middle_lane)

        for i, p in enumerate((lane, middle_lane, old)):
            compress(p, grid, traces[0][:, i], traces[1][:, i], tolerance=.035)

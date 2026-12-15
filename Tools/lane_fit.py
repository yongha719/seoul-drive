"""Offline lane selection. All transverse coordinates increase to the driver's right.

The solver first selects a coherent bundle of lanes, then refines spacing
inside that bundle. A stripe ending at a junction is not an instruction
to cross into a different lane. Distance is in metres, sampled every metre.
"""
import numpy as np


def smooth(values, span=9):
    weights = np.hanning(2 * span + 1)
    pad = np.pad(values, span, mode="edge")

    return np.convolve(pad, weights / weights.sum(), mode="valid")


def best_track(costs):
    # Nearest-neighbour shifts make this linear in the number of stations
    # and lateral candidates. Store one byte per state for backtracking.
    count, choices = costs.shape
    predecessor = np.zeros((count, choices), dtype=np.int8)
    scores = costs[0].copy()
    lower = np.empty_like(scores)
    higher = np.empty_like(scores)
    lower[0] = higher[-1] = np.inf

    for t in range(1, count):
        lower[1:] = scores[:-1] + .42
        higher[:-1] = scores[1:] + .42
        select_low = (lower < scores) & (lower <= higher)
        select_high = (higher < scores) & (higher < lower)

        predecessor[t] = select_high.astype(np.int8) - select_low.astype(np.int8)
        scores = costs[t] + np.minimum(scores, np.minimum(lower, higher))

    answer = np.empty(count, dtype=np.int32)
    answer[-1] = np.argmin(scores)

    for t in range(count - 1, 0, -1):
        answer[t - 1] = answer[t] + predecessor[t, answer[t]]

    return answer


class Markings:
    def __init__(self, rows, kinds, inner, boundary, scale):
        signed_center = np.where((kinds == 1) & (rows <= inner[:, None] + 2.1), rows, -np.inf)
        median = np.max(signed_center, axis=1)

        self.left = median[:, None]
        self.right = boundary[:, None]
        self.scale = scale[:, None]

        # Offsetting each station into a disjoint range lets searchsorted
        # locate the bracketing pair for every candidate in one batch.
        self.base = inner[:, None]
        self.rows = np.arange(len(rows))[:, None] * 400.0
        marks = np.where(np.isfinite(rows), np.clip(rows - self.base, -99, 99), 99)

        self.packed = np.sort(
            np.pad(marks, ((0, 0), (1, 1)), constant_values=((-100, 100), (-100, 100))),
            axis=1,
        ) + self.rows
        self.packed = self.packed.ravel()

    def cost(self, positions):
        search = positions - self.base + self.rows
        index = np.searchsorted(self.packed, search)
        left = (search - self.packed[index - 1]) / self.scale
        right = (self.packed[index] - search) / self.scale
        width = left + right
        gap = np.minimum(left, right)
        paired = (width >= 2.38) & (width < 4.65)

        # Keep the body entirely clear of the yellow line and kerb even
        # where the local survey has just one edge. Aim for the midpoint.
        center = np.maximum(0, 1.25 - (positions - self.left) / self.scale)
        edge = np.maximum(0, 1.39 - (self.right - positions) / self.scale)
        stripe = np.maximum(0, 1.17 - gap)
        drift = np.where(paired, (.5 * (left - right)) ** 2, 0)

        return 85 * center ** 2 + 48 * edge ** 2 + .82 * drift + np.where(paired, 8, 1.4) * stripe ** 2


def fit_group(guide, rows, kinds, boundary, scale):
    """Return the paths through one directional carriageway, inside first."""
    count, size = guide.shape
    guide = np.column_stack([smooth(column, 15) for column in guide.T])
    paint = Markings(rows, kinds, guide[:, 0], boundary, scale)
    offsets = np.arange(-29, 30) * .14
    costs = np.zeros((count, len(offsets)))

    for column in guide.T:
        costs += paint.cost(column[:, None] + offsets) + .075 * offsets ** 2

    common = smooth(offsets[best_track(costs)], 10)
    pack = guide + common[:, None]
    tracks = []

    for i in range(size):
        shifts = np.arange(-10, 11) * .12
        values = pack[:, i, None] + shifts
        penalty = paint.cost(values) + .08 * shifts ** 2

        if tracks:
            short = 2.76 * scale[:, None] - (values - tracks[-1][:, None])
            penalty += 53 * np.maximum(0, short) ** 2

        if i + 1 < size:
            short = 2.76 * scale[:, None] - (pack[:, i + 1, None] - values)
            penalty += 4.5 * np.maximum(0, short) ** 2

        chosen = shifts[best_track(penalty)]
        tracks.append(smooth(pack[:, i] + chosen, 9))

    return np.column_stack(tracks)

def spans(paint):
    segments = []

    for line in paint:
        k = line["k"]

        if k in (4, 12, 15):
            continue

        for a, b in zip(line["p"], line["p"][1:]):
            segments.append((a["x"], a["z"], b["x"], b["z"], k))

    return np.array(segments, dtype=float)


def intersections(lines, along_x, stations, center, gradient):
    """Intersect painted segments with a bundle of transverse cuts."""
    x, z, u, v, k = lines.T

    if not along_x:
        x, z, u, v = z, x, v, u

    low = np.maximum(np.minimum(x, u), stations[0])
    high = np.minimum(np.maximum(x, u), stations[-1] + 1)
    first = np.ceil(low).astype(int)
    stop = np.ceil(high).astype(int)
    take = (first < stop) & (np.abs(u - x) > np.abs(v - z) * .76)
    count = stop[take] - first[take]
    offsets = np.repeat(np.cumsum(count) - count, count)
    positions = np.repeat(first[take], count) + np.arange(count.sum()) - offsets
    row = positions - stations[0]
    rates = np.repeat((v[take] - z[take]) / (u[take] - x[take]), count)
    values = np.repeat(z[take], count) + rates * (positions - np.repeat(x[take], count))
    same_road = np.abs(np.arctan(rates) - np.arctan(gradient[row])) < .53
    near = (np.abs(values - center[row]) < 33) & same_road
    index = row[near]
    order = index.argsort(kind="stable")
    amounts = np.bincount(index, minlength=len(stations))
    width = max(1, amounts.max())
    slot = np.arange(len(index)) - np.repeat(np.cumsum(amounts) - amounts, amounts)
    marks = np.full((len(stations), width), np.nan)
    kinds = np.zeros_like(marks, dtype=np.uint8)

    marks[index[order], slot] = values[near][order]
    kinds[index[order], slot] = np.repeat(k[take], count)[near][order]

    return marks, kinds


def compress(pair, stations, positive, negative, tolerance=.055):
    """Keep both sides on the same knots; cap error for either direction."""
    keep = {0, len(stations) - 1}
    todo = [(0, len(stations) - 1)]

    while todo:
        a, b = todo.pop()

        if b <= a + 1:
            continue

        t = (stations[a:b] - stations[a]) / (stations[b] - stations[a])
        error = np.zeros(b - a)

        for column in (positive, negative):
            sample = column[a] + (column[b] - column[a]) * t
            error = np.maximum(error, np.abs(column[a:b] - sample))

        m = error.argmax()

        if error[m] > tolerance:
            keep.add(a + m)
            todo.extend([(a, a + m), (a + m, b)])

    pair["fitted"] = True
    pair["sections"] = [
        dict(
            at=int(stations[i]),
            positive=round(float(positive[i]), 3),
            negative=round(float(negative[i]), 3),
        )
        for i in sorted(keep)
    ]


def adjust(pairs, paint, profiles, omit=None):
    lines = spans(paint)
    groups = {}

    for pair in pairs:
        name = pair["road"]

        if name in profiles and not pair.get("fitted") and not pair["key"].endswith(("-left", "-inner")):
            groups.setdefault(name, []).append(pair)

    for road, group in groups.items():
        start = min(pair["start"] for pair in group)
        end = max(pair["end"] for pair in group)
        grid = np.arange(start, end + 1)
        shape = np.array(profiles[road])
        along_x = group[0]["alongX"]
        center = np.interp(grid, shape[:, 0], shape[:, 1:].mean(axis=1))
        gradient = np.gradient(smooth(center, 21))
        scale = np.sqrt(1 + gradient ** 2)
        rows, kinds = intersections(lines, along_x, grid, center, gradient)

        if omit is not None:
            missing = omit(grid)
            rows[missing] = np.nan
            kinds[missing] = 0

        result = []

        for side in ("positive", "negative"):
            sign = -1 if along_x == (side == "positive") else 1
            edge = shape[:, 1 if sign < 0 else 2]
            boundary = np.interp(grid, shape[:, 0], edge) * sign
            guides = []

            for pair in group:
                knots = pair["sections"]
                stations = [row["at"] for row in knots]
                values = [row[side] for row in knots]
                guides.append(np.interp(grid, stations, values) * sign)

            bundle = np.column_stack(guides)
            signed = rows * sign
            is_edge = (kinds == 9) | (kinds == 10)
            outside = (signed > bundle[:, :1] + 2.5) & (signed > boundary[:, None] - 5)
            survey = np.where(is_edge & outside, signed, np.inf)

            boundary = np.minimum(boundary, np.min(survey, axis=1) + .34)
            fitted = fit_group(bundle, signed, kinds, boundary, scale)

            if side == "positive" and "mergeAt" in group[0]:
                # Finish the inner lane before the median swings across.
                # Only the receiving lane must fit in the single-lane throat.
                split = group[0]["mergeAt"] - start
                window = slice(split - 20, None)
                narrowed = fit_group(
                    bundle[window, 1:], signed[window], kinds[window],
                    boundary[window], scale[window],
                )
                weight = np.clip((grid[window] - grid[split] + 16) / 16, 0, 1)

                fitted[window, 1:] += weight[:, None] * (narrowed - fitted[window, 1:])

            result.append(fitted * sign)

        # Independent fits may converge near the end of a worn centre line.
        # Reserve the clearance between opposing streams before compression.
        sign = -1 if along_x else 1
        separation = sign * (result[0][:, 0] - result[1][:, 0])
        correction = .5 * np.maximum(0, 2.55 * scale - separation)

        result[0][:, 0] += sign * correction
        result[1][:, 0] -= sign * correction

        for i, pair in enumerate(group):
            compress(pair, grid, result[0][:, i], result[1][:, i])

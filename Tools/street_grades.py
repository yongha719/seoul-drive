"""Fit a single terrain grid through the smaller streets and their junctions."""
from itertools import pairwise

import numpy as np

from terrain import soften_corners, taper


def segment_samples(first, last, width, xs, zs):
    """Project the cells in a narrow band onto the nearest point of this link."""
    direction = last - first
    length = np.linalg.norm(direction)
    radius = width * .5 + 11
    low = np.minimum(first, last) - radius
    high = np.maximum(first, last) + radius
    ix = np.arange(np.searchsorted(xs, low[0]), np.searchsorted(xs, high[0]))
    iz = np.arange(np.searchsorted(zs, low[1]), np.searchsorted(zs, high[1]))
    x, z = np.meshgrid(ix, iz)
    x, z = x.ravel(), z.ravel()
    world = np.column_stack((xs[x], zs[z]))
    param = np.clip((world - first) @ direction / (length * length), 0, 1)
    closest = first + param[:, None] * direction
    distance = np.linalg.norm(closest - world, axis=1)
    weight = taper((radius - distance) / 5)
    keep = weight > .001
    unit = np.abs(direction) / length

    return x[keep], z[keep], closest[keep], distance[keep], weight[keep], unit


def limit_axis(field, cost, axis):
    """Symmetric uphill and downhill envelopes for spatially varying grades."""
    lower = np.minimum.accumulate(field - cost, axis=axis) + cost
    upper = np.maximum.accumulate(field + cost, axis=axis) - cost
    reverse = np.flip(field + cost, axis)
    low_back = np.flip(np.minimum.accumulate(reverse, axis=axis), axis) - cost
    reverse = np.flip(field - cost, axis)
    high_back = np.flip(np.maximum.accumulate(reverse, axis=axis), axis) + cost

    return (np.minimum(lower, low_back) + np.maximum(upper, high_back)) / 2


class LocalGrades:
    def __init__(self, roads, xs, zs):
        shape = (len(zs), len(xs))
        self.step = xs[1] - xs[0]
        self.rates = np.zeros((2, *shape))
        self.coverage = np.zeros(shape)
        entries = []

        for road in roads:
            width = road["width"]
            path = np.array([(p["x"], p["z"]) for p in road["p"]], dtype=float)

            for a, b in pairwise(path):
                if np.array_equal(a, b):
                    continue

                samples = segment_samples(a, b, width, xs, zs)
                x, z, closest, distance, weight, unit = samples
                index = z * len(xs) + x
                coordinates = (closest - (xs[0], zs[0])) / self.step
                entries.append(np.column_stack((index, coordinates, weight)))

                # Crossing links can accommodate slopes in both directions.
                # Away from the road there is room for a steeper hillside.
                w = taper((width * .5 + 6 - distance) / 4)
                self.coverage[z, x] = np.maximum(self.coverage[z, x], w)
                self.rates[:, z, x] = np.maximum(self.rates[:, z, x], unit[::-1, None] * w)

        index, x, z, self.weight = np.concatenate(entries).T
        self.index = index.astype(int)
        self.ix = np.clip(x.astype(int), 0, len(xs) - 2)
        self.iz = np.clip(z.astype(int), 0, len(zs) - 2)
        self.u = np.clip(x - self.ix, 0, 1)
        self.v = np.clip(z - self.iz, 0, 1)
        self.total = np.bincount(self.index, self.weight, minlength=shape[0] * shape[1])

    def project(self, grid):
        ix, iz = self.ix, self.iz
        a = grid[iz, ix] * (1 - self.u) + grid[iz, ix + 1] * self.u
        b = grid[iz + 1, ix] * (1 - self.u) + grid[iz + 1, ix + 1] * self.u
        samples = a * (1 - self.v) + b * self.v
        goals = np.bincount(self.index, self.weight * samples, minlength=grid.size)
        correction = (goals - self.total * grid.ravel()) / np.maximum(1, self.total)

        return grid + correction.reshape(grid.shape)

    def correct(self, surface, trunk):
        # Four relaxation passes are enough to settle the seams between links.
        # Limits are tuning parameters. Validate the final gradient separately.
        on_street = .024 + (.132 - .024) * self.rates
        limits = (on_street + .24 * (1 - self.coverage)) * (1 - trunk) + trunk * .101
        costs = [np.cumsum(rates * self.step, axis=i) for i, rates in enumerate(limits)]
        field = surface

        for iteration in range(5):
            if iteration < 4:
                field = self.project(field) * (1 - trunk) + surface * trunk

            for axis, cost in enumerate(costs):
                field = limit_axis(field, cost, axis)

        return soften_corners(field)

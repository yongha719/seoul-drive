"""Reconcile the OSM line with surveyed road edges on small streets."""
import math

import numpy as np
import shapely as sh


class Paint:
    def __init__(self, stripes):
        segments = []
        kinds = []

        for way in stripes:
            if way["k"] in (4, 12, 15):
                continue

            points = [(p["x"], p["z"]) for p in way["p"]]

            for a, b in zip(points, points[1:]):
                if math.dist(a, b) > .01:
                    segments.append((a, b))
                    kinds.append(way["k"])

        self.lines = np.array(segments)
        self.kinds = np.array(kinds)
        self.tree = sh.STRtree(sh.linestrings(self.lines))

    def cuts(self, points, axis):
        i, j = self.tree.query(sh.points(points), predicate="dwithin", distance=6)
        fwd = axis[i]
        right = fwd[:, ::-1] * (1, -1)
        a = self.lines[j, 0] - points[i]
        b = self.lines[j, 1] - points[i]
        delta = b - a
        u = np.sum(a * fwd, axis=1)
        v = np.sum(b * fwd, axis=1)
        norm = np.linalg.norm(delta, axis=1)
        valid = (u * v <= 0) & (np.abs(v - u) > .85 * norm)
        fraction = u / (u - v + 1e-10)
        side = np.sum((a + delta * fraction[:, None]) * right, axis=1)

        return i[valid], self.kinds[j[valid]], side[valid]

    def shift(self, points, axis, desired):
        i, kind, side = self.cuts(points, axis)
        right = np.full(len(points), 8.)
        left = np.full(len(points), -8.)
        centre = (kind == 1) & (np.abs(side) < 2.8)
        outer = (kind != 1) & (side >= .4)
        inner = (kind != 1) & (side <= -.4)

        np.minimum.at(right, i[outer], side[outer])
        np.maximum.at(left, i[inner], side[inner])
        np.maximum.at(left, i[centre], side[centre])

        width = right - left
        padding = np.minimum(1.43, width * .5)
        target = np.clip(desired, left + padding, right - padding)

        return np.clip(target, -1.2, 2.21)

    def intrusion_offset(self, points, axis):
        i, kind, side = self.cuts(points, axis)
        right = np.full(len(points), 99.)
        left = np.full(len(points), 99.)

        np.minimum.at(right, i[side >= 0], side[side >= 0])
        np.minimum.at(left, i[side < 0], -side[side < 0])

        width = right + left
        lane = (2.35 < width) & (width < 4.65)
        edge = np.minimum(right, left)
        near = (kind == 1) & (np.abs(side) < 1.06)
        move = np.zeros(len(points))
        close = lane & (edge < 1.035)

        move[close & (right < left)] = np.maximum(right[close & (right < left)] - 1.28, -.6)
        move[close & (right >= left)] = np.minimum(1.28 - left[close & (right >= left)], .6)
        move[i[near]] = np.clip(1.29 + side[near], .1, .85)

        return move

"""An R-tree of exact street patches for offline geometric operations.

Clip the big polygon once, using a binary split so the amount of linework
processed below each level is local. The original geometry is authoritative.
Join adjacent patches before clipping a feature which spans a seam.
"""
from math import floor

import shapely
from shapely import GeometryCollection, STRtree, box


def split(area, size=192, dimensions=(0, 1)):
    if area.is_empty or area.area == 0:
        return

    bounds = area.bounds
    axis = max(dimensions, key=lambda i: bounds[i + 2] - bounds[i])
    low = floor(bounds[axis] / size)
    high = floor((bounds[axis + 2] - 1e-7) / size)

    if low >= high:
        yield area

        return

    coordinate = ((low + high + 1) // 2) * size
    first = list(bounds)
    second = list(bounds)

    first[axis + 2] = coordinate
    second[axis] = coordinate

    for window in (first, second):
        cut = area.intersection(box(*window))

        # A boundary along the cut may also produce individual points or
        # lines. Do not keep those as extra kerbs in the neighboring patch.
        if cut.geom_type == "GeometryCollection":
            parts = shapely.get_parts(cut)
            cut = shapely.union_all(parts[shapely.area(parts) > 0])

        yield from split(cut, size, dimensions)


class SurfaceIndex:
    def __init__(self, area):
        self.parts = list(split(area))
        self.tree = STRtree(self.parts)
        shapely.prepare(self.parts)

    def distance(self, feature):
        nearest = self.tree.nearest(feature)

        if nearest is None:
            return float("inf")

        return self.parts[nearest].distance(feature)

    def intersects(self, feature):
        return any(self.parts[i].intersects(feature) for i in self.tree.query(feature))

    def difference(self, feature):
        # Use whole patches when subtracting. Pre-cutting them to the subject
        # leaves coincident edges which can become spikes after rounding.
        indices = self.tree.query(feature)

        if not len(indices):
            return feature

        patches = [self.parts[i] for i in sorted(indices)]

        return feature.difference(shapely.union_all(patches))

    def intersection(self, feature):
        indices = self.tree.query(feature)

        if not len(indices):
            return GeometryCollection()

        if len(indices) == 1:
            return self.parts[indices[0]].intersection(feature)

        neighbors = [self.parts[i] for i in sorted(indices)]
        nearby = shapely.union_all(neighbors)

        return nearby.intersection(feature)

"""Tile boundaries must disappear before a road is used for decision making."""
import unittest

import numpy as np
import shapely
from shapely import LineString, box

from make_map import crossing_ranges, subdivide
from surface_index import SurfaceIndex


class SurfaceTiling(unittest.TestCase):
    def setUp(self):
        # Both the outer ring and the courtyard cut the 192 m seams.
        block = box(-214, -244, 210, 212).difference(box(-209, 11, -153, 208))
        self.area = block.union(box(290, -71, 306, -32))
        self.index = SurfaceIndex(self.area)

    def test_clipped_lines_rejoin_on_seams(self):
        for a, b in (
            ((-300, 192), (316, 192)),
            ((-192, -200), (-192, 221)),
            ((-232, 15), (195, -221)),
            ((290, -48), (309, -48)),
        ):
            path = LineString([a, b])
            actual = self.index.intersection(path)
            expected = self.area.intersection(path)

            self.assertTrue(expected.equals(actual))
            self.assertEqual(len(shapely.get_parts(expected)), len(shapely.get_parts(actual)))

    def test_building_distance_and_area(self):
        for obj in (box(-200, 5, -166, 209), box(9, 182, 85, 224), box(420, -41, 451, -19)):
            self.assertAlmostEqual(self.index.distance(obj), self.area.distance(obj))
            self.assertAlmostEqual(self.index.intersection(obj).area, self.area.intersection(obj).area)

    def test_ground_scanlines_have_no_ghost_kerbs(self):
        begin, spacing, rows = crossing_ranges(self.area)

        for z, expected in [
            (-192, [-214, 210]),
            (-67, [-214, 210, 290, 306]),
            (0, [-214, 210]),
            (1, [-214, 210]),
            (192, [-214, -209, -153, 210]),
        ]:
            np.testing.assert_array_equal(rows[round((z - begin) / spacing)], expected)

    def test_union_area_and_tracking_grade(self):
        points = subdivide(self.area, 4).reshape(-1, 3, 2)
        triangles = shapely.polygons(points)

        self.assertLessEqual(np.ptp(points, axis=1).max(), 4.0001)
        self.assertAlmostEqual(self.area.area, shapely.area(triangles).sum(), places=3)


if __name__ == "__main__":
    unittest.main()

import unittest

import numpy as np
import shapely as sh

from corridor import GEOMETRY, streets
from speed_humps import line, read
from surface_index import SurfaceIndex
from setbacks import trim


class Clearance(unittest.TestCase):
    def test_no_discontinuity_at_page_boundary(self):
        plot = sh.box(187, .4, 206, 17)
        street = sh.box(130, -7, 230, .62)
        tiles = SurfaceIndex(street.buffer(.93))
        outline = trim(plot, tiles)

        self.assertTrue(plot.covers(outline))
        self.assertGreater(outline.area / plot.area, .89)
        self.assertGreaterEqual(outline.distance(street), .9)
        self.assertLessEqual(len(outline.exterior.coords), 6)

    def test_untouched(self):
        plot = sh.box(210, 19, 231, 36)
        tiles = SurfaceIndex(sh.box(130, -7, 230, .6))

        self.assertIsNone(trim(plot, tiles))

    def test_visible_footprints(self):
        road = streets()[0]
        city = read(GEOMETRY, "City")
        shapes = []
        retained = []

        sh.prepare(road)

        for site in city["buildings"]:
            if site["near"] > 3:
                continue

            model = site.get("front", site["p"])
            footprint = sh.Polygon(line(model).coords)
            shapes.append(footprint)

            if "front" in site:
                original = sh.Polygon(line(site["p"]).coords)

                retained.append(footprint.area / original.area)

        self.assertFalse(sh.intersects(road, shapes).any())
        self.assertTrue(sh.is_valid(shapes).all())
        self.assertGreater(len(retained), 1200)
        self.assertGreater(np.median(retained), .915)
        self.assertGreater(min(retained), .54)
        self.assertLessEqual(max(retained), 1.005)


if __name__ == "__main__":
    unittest.main()

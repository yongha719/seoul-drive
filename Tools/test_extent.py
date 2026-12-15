"""Acceptance checks on the baked street graph and its spatial indexes.

The tests only require the shipped Assets. Exact street counts can grow when
street data changes. Probe positions refer to recognizable junctions in the
four quadrants of the district.
"""
import json
import unittest

from shapely import Point

from corridor import GEOMETRY, streets
from district import contains


JUNCTIONS = (
    (-778, -7, "신논현역"),
    (-770, 885, "차병원"),
    (-763, 1318, "경복아파트"),
    (-759, 1827, "선정릉역"),
    (-743, 2718, "삼성중앙역"),
    (-481, 2994, "코엑스 서문"),
    (0, 3009, "현대백화점"),
    (-1, -325, "진흥아파트"),
    (584, -5, "우성아파트"),
    (581, -327, "서이초교"),
    (998, -10, "뱅뱅사거리"),
    (998, 867, "도곡1동주민센터"),
    (998, 1422, "강남세브란스"),
    (977, 2014, "한티역"),
    (965, 2779, "은마아파트입구"),
)


def payload(name):
    return json.loads((GEOMETRY / (name + ".json")).read_text(encoding="utf-8"))


class DistrictCoverage(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.road = streets()[0]
        cls.data = payload("District")
        cls.nodes = [Point(p["x"], p["z"]) for p in cls.data["points"]]

    def test_new_junctions_have_round_trips(self):
        self.assertGreater(len(self.data["arcs"]), 4600)
        self.assertGreater(len(self.data["roads"]), 750)

        for x, z, name in JUNCTIONS:
            with self.subTest(place=name):
                self.assertTrue(contains((x, z)))
                nearest = min(p.distance(Point(x, z)) for p in self.nodes)
                self.assertLess(nearest, 28)

    def test_enough_pavement_for_real_cross_sections(self):
        for x, z, name in JUNCTIONS:
            with self.subTest(place=name):
                self.assertTrue(self.road.contains(Point(x, z).buffer(4)))

    def test_no_route_across_median_at_teheran_84(self):
        blocked = {733859395, 2280678853}
        ids = self.data["nodeIds"]
        found = False

        for arc in self.data["arcs"]:
            self.assertNotEqual({ids[arc["a"]], ids[arc["b"]]}, blocked)

            if self.data["roads"][arc["road"]]["id"] == 78061505:
                found = True

        self.assertTrue(found, "Keep the side street connected to the eastbound lanes")

    def test_core_planting_strips_are_preserved(self):
        self.assertFalse(self.road.contains(Point(.4, 1110)))
        self.assertFalse(self.road.contains(Point(1, 2240)))
        self.assertTrue(self.road.contains(Point(8, 2200)))

    def test_unreleased_edges_are_not_routable(self):
        self.assertFalse(contains((0, 3362)))
        self.assertFalse(contains((0, -710)))


if __name__ == "__main__":
    unittest.main()

"""Keep the long-distance routing workload independent of the playable map."""

import unittest

from district import collect, is_oneway, permitted
from guide import round_trips
from metro import METRO, numbered_stops


class RegionalFootprint(unittest.TestCase):
    def test_bridge_levels_remain_excluded_from_the_flat_map(self):
        crossing = {"highway": "primary", "bridge": "yes"}

        self.assertTrue(permitted(crossing, METRO))
        self.assertFalse(permitted(crossing))
        self.assertFalse(permitted(dict(crossing, access="private"), METRO))
        self.assertFalse(permitted({"highway": "cycleway"}, METRO))

    def test_ring_road_is_one_way_unless_explicitly_marked(self):
        self.assertTrue(is_oneway({"highway": "motorway"}))
        self.assertFalse(is_oneway({"highway": "motorway", "oneway": "no"}))

    def test_outer_node_is_retained_only_by_the_experiment(self):
        way = {
            "id": 7,
            "nodes": [13, 14, 15, 16],
            "tags": {"highway": "primary", "oneway": "-1"},
            "p": [(0, 3100), (0, 3122), (0, 3150), (0, 49500)],
        }

        self.assertFalse(collect([way])[1])

        _, links, _ = collect([way], METRO)

        self.assertEqual([(e.tail, e.head) for e in links], [(14, 13), (15, 14)])

    def test_via_way_dead_ends_and_isolated_cycles_are_removed(self):
        records = [
            ("spine", [1, 2, 3]),
            ("banned", []),
            ("outbound", [0, 4]),
            ("exit", [4]),
            ("loop", [3]),
        ]

        kept = round_trips(records)

        self.assertEqual(kept, [("spine", [1]), ("outbound", [0])])

    def test_station_anchors_are_selected_by_code(self):
        items = [
            ("0222", "강남", "2호선", (1, 2)),
            ("4307", "강남", "신분당선", (11, 12)),
            ("1713", "수원", "경부선", (3, 4)),
        ]

        anchors = numbered_stops(items, ("0222", "1713"))

        self.assertEqual(anchors[0], {"name": "강남", "x": 1, "z": 2})
        self.assertEqual(anchors[-1]["name"], "수원")

        with self.assertRaises(ValueError):
            numbered_stops(items, ("0333",))

import unittest

import shapely

from waiting import crossing_capacity


class WaitingTests(unittest.TestCase):
    def setUp(self):
        self.walk = {
            "id": "footbridge",
            "a": {"x": 2.2, "z": 4},
            "b": {"x": 22.2, "z": 4},
            "width": 6.2,
        }
        self.a = {"x": 1.6, "z": 4}
        self.b = {"x": 22.9, "z": 4}

    def tracks(self, *reservations):
        index = shapely.STRtree(reservations)

        return crossing_capacity(self.walk, self.a, self.b, index)

    def test_urban_arterial_has_six_crossing_capacity(self):
        self.assertEqual(self.tracks(), 6)

    def test_narrow_strip(self):
        self.walk["width"] = 2.7

        self.assertEqual(self.tracks(), 2)

    def test_supports_single_file_when_lateral_space_is_missing(self):
        self.walk["width"] = 1.23

        self.assertEqual(self.tracks(), 1)

    def test_turning_bus_at_far_end_costs_outer_rows(self):
        bus = shapely.box(22.5, 5.35, 23.1, 7.55)

        self.assertEqual(self.tracks(bus), 4)

    def test_stop_on_skewed_approach(self):
        self.b["z"] = 5.65

        self.assertEqual(self.tracks(), 2)


class DemandTests(unittest.TestCase):
    def test_crossing_identity_survives_map_growth(self):
        from waiting import assign_sequences

        initial = [{"id": "06-0000007403"}, {"id": "new-district"}]
        expanded = [{"id": "first"}, {"id": "new-district"}, {"id": "06-0000007403"}]

        assign_sequences(initial)
        assign_sequences(expanded)

        self.assertEqual(initial[0]["sequence"], 262)
        self.assertEqual(initial[0], expanded[2])
        self.assertEqual(initial[1], expanded[1])
        self.assertNotEqual(initial[1]["sequence"], expanded[0]["sequence"])

    def test_simultaneous_diagonals_take_turns_at_the_centre(self):
        from waiting import separate_crossings

        def line(a, b, slots=2):
            return dict(
                a={"x": a[0], "z": a[1]},
                b={"x": b[0], "z": b[1]},
                capacity=slots,
                crowd=[1, 2, 2],
            )

        crossings = [
            line((0, 0), (20, 20)),
            line((20, 0), (0, 20)),
            line((0, -1), (20, -1), 6),
        ]

        separate_crossings(crossings)

        first, second, edge = crossings
        self.assertGreater(second["midpoint"] - first["midpoint"], 2.5)
        self.assertNotIn("midpoint", edge)
        self.assertGreater(edge["shift"], .5)

    def test_hour_at_a_busy_station_matters_but_never_widens_paint(self):
        from waiting import walking_demand

        entrances = [{"kind": "subway_entrance", "station": "역삼", "x": 21.3, "z": 0}]
        hours = [
            {"hour": 6, "enter": 220, "exit": 350},
            {"hour": 8, "enter": 800, "exit": 11650},
            {"hour": 18, "enter": 8000, "exit": 3600},
        ]
        demand = [{"name": "역삼", "hours": hours, "gates": 6}]
        lots = []

        for x, capacity in ((0, 6), (0, 2), (750, 6)):
            lots.append({
                "id": "ABC",
                "a": {"x": x, "z": 0},
                "b": {"x": x + 21, "z": 0},
                "capacity": capacity,
            })

        walking_demand(lots, entrances, demand)
        near, thin, distant = (refuge["crowd"] for refuge in lots)

        self.assertTrue(all(1 <= n <= 2 for n in thin))
        self.assertGreater(near[1], near[0])
        self.assertGreater(near[2], distant[2])


if __name__ == "__main__":
    unittest.main()

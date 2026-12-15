"""Acceptance checks on the public reference export, including directionality."""
import json
import unittest

from corridor import OUT


class DistrictDemand(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        data = json.loads((OUT / "Corridors.json").read_text(encoding="utf-8"))
        cls.directions = {(row["road"], row["positive"]): row for row in data["directions"]}

    def test_only_real_detectors_supply_counts(self):
        self.assertGreaterEqual(len(self.directions), 20)

        for (road, _), row in self.directions.items():
            count = road in ("강남대로", "테헤란로")

            for hour in row["hours"]:
                self.assertEqual(hour["flow"] > 0, count)
                self.assertEqual(len(hour["linkKph"]), len(row["links"]))

                for value in hour["linkKph"]:
                    self.assertGreater(value, 0)

    def test_stations_follow_the_right_links(self):
        for (road, forward), row in self.directions.items():
            stations = row["positions"]
            other = self.directions[road, not forward]

            self.assertEqual(stations, other["positions"][::-1])
            self.assertEqual(len(stations), len(row["links"]) + 1)

            for i, metres in enumerate(row["metres"]):
                along = stations[i + 1] - stations[i]

                self.assertEqual(along > 0, forward)
                self.assertLess(abs(abs(along) - metres), .10 * metres)

            if row["detector"]:
                self.assertLess(min(stations), row["detectorAt"])
                self.assertGreater(max(stations), row["detectorAt"])

    def test_evening_reversal_at_gangnam(self):
        north = self.directions["강남대로", False]
        south = self.directions["강남대로", True]
        self.assertEqual(north["detector"], "D-35")
        self.assertEqual(north["start"], "뱅뱅사거리")
        self.assertEqual(north["end"], "교보타워사거리")
        self.assertEqual([h["flow"] for h in north["hours"]], [1033, 1766, 1567])
        self.assertEqual([h["flow"] for h in south["hours"]], [826, 1469, 1873])

    def test_existing_corridor_stays_consistent(self):
        core = json.loads((OUT / "Commute.json").read_text(encoding="utf-8"))

        for positive, name in ((True, "east"), (False, "west")):
            path = self.directions["테헤란로", positive]
            actual = path["hours"]

            self.assertEqual(path["detector"], "D-42")

            for h, hour in enumerate((6, 8, 18)):
                reference = core[name]["hours"][hour]

                self.assertEqual(actual[h]["flow"], reference["flow"])
                self.assertAlmostEqual(actual[h]["kph"], reference["kph"], delta=.04)


if __name__ == "__main__":
    unittest.main()

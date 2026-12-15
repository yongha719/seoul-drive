"""Cross-check direction, stop sequence and time-of-day totals on the playable links."""
import csv
import json
import unittest

from corridor import OUT
from seoul_data import ROOT


class TransitRoutes(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        data = json.loads((OUT / "Transit.json").read_text(encoding="utf8"))
        cls.stops = {item["id"]: item for item in data["stops"]}
        cls.services = data.get("trips", [])

    def sequence(self, number, ids):
        rows = []

        for station_id in ids:
            self.assertIn(station_id, self.stops)
            for line in self.stops[station_id]["lines"]:
                if line["number"] == number:
                    rows.append(line["sequence"])

        self.assertEqual(len(rows), len(ids), number)
        self.assertEqual(rows, list(range(rows[0], rows[0] + len(rows))), number)

    def test_gangnam_transfers(self):
        self.sequence(146, [23284, 22167, 22166, 22164])
        self.sequence(740, [23284, 22167, 22168])
        self.sequence(360, [23284, 22012])
        self.sequence(341, [23283, 22009, 22007])

    def test_median_platforms(self):
        for number in (140, 400, 402, 420, 421, 440, 441, 452, 470, 741):
            self.sequence(number, [22011, 22009, 22007])
            self.sequence(number, [22008, 22010, 22012])

        self.assertEqual(self.stops[22009]["lane"], "gangnam-bus.S")
        self.assertEqual(self.stops[22010]["lane"], "gangnam-bus.N")

    def test_unique_assignments_by_trip(self):
        calls = set()
        self.assertEqual(len(self.services), 28)

        for trip in self.services:
            self.sequence(trip["number"], trip["calls"])
            self.assertEqual(self.stops[trip["calls"][0]]["lane"], trip["origin"])

            for station in trip["calls"]:
                key = (trip["number"], station)
                self.assertNotIn(key, calls)
                calls.add(key)

        self.assertEqual(len(calls), 115)

    def test_front_boards_follow_the_trip_direction(self):
        actual = {(t["number"], t["origin"]): t.get("via") for t in self.services}

        self.assertEqual(actual[146, "teheran-4.E"], "선릉역  삼성역")
        self.assertEqual(actual[360, "teheran-4.W"], "강남역  고속터미널")
        self.assertEqual(actual[341, "teheran-4.W"], "강남역  양재역")
        self.assertEqual(actual[420, "gangnam-bus.S"], "강남역  한티역")

        for (number, origin), via in actual.items():
            opposite = {"N": "S", "S": "N", "E": "W", "W": "E"}[origin[-1]]
            self.assertNotEqual(via, actual[number, origin[:-1] + opposite])

            if origin.startswith("gangnam"):
                self.assertNotIn("선릉역", via)

    def test_samples_reconcile(self):
        path = ROOT / "Docs/BusStops.csv"

        with path.open(encoding="utf-8-sig", newline="") as f:
            rows = list(csv.DictReader(f))

        expected = sum(len(stop["lines"]) for stop in self.stops.values())
        self.assertEqual(len(rows), expected * 3)

        for row in rows:
            self.assertEqual(row["monthOnDailyFiles"], row["monthOnCard"])
            if int(row["weekdayTrips"]) == 0:
                self.assertEqual(row["route"], "421")
                self.assertEqual(row["hour"], "6")
                self.assertIn(row["ars"], {"22011", "22009", "22007"})
                self.assertEqual(row["weekdayOn"], "0")

        self.assertEqual(len(rows), 345)
        self.assertEqual(sum(row["weekdayTrips"] == "0" for row in rows), 3)


if __name__ == "__main__":
    unittest.main()

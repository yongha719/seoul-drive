import csv
import json
import unittest
from pathlib import Path

from corridor import GEOMETRY
from station_demand import reconcile, station_totals


class RushHour(unittest.TestCase):
    def test_preview_cannot_silently_lose_a_trailing_zero(self):
        observed = [(1200, 1284)] * 24
        missing_digit = [(120, 1284)] + observed[1:]
        dates = {(2026, 11, i): (960, 1027 + int(i <= 6)) for i in range(1, 31)}

        reconcile(observed, dates)

        with self.assertRaisesRegex(ValueError, "totals"):
            reconcile(missing_digit, dates)

        del dates[2026, 11, 11]

        with self.assertRaisesRegex(ValueError, "date"):
            reconcile(observed, dates)

    def test_aggregate_each_direction_separately(self):
        with (Path(__file__).parents[1] / "Docs" / "StationDemand.csv").open(encoding="utf-8") as stream:
            rows = list(csv.DictReader(stream))

        self.assertEqual(len(rows), 10 * 3)

        def value(station, hour, field):
            return sum(
                int(row[field]) for row in rows
                if row["station"] == station and int(row["hour"]) == hour
            )

        self.assertEqual(value("선릉", 8, "exitMonth"), 285650 + 119235)
        self.assertEqual(value("신논현", 18, "enterMonth"), 107150)
        self.assertEqual(value("강남", 18, "enterMonth"), 320291)
        self.assertEqual(value("역삼", 6, "exitMonth"), 44750)

    def test_match_all_station_markers_without_double_counting(self):
        city = json.loads((GEOMETRY / "City.json").read_bytes())
        result = json.loads((GEOMETRY / "StationDemand.json").read_bytes())
        markers = station_totals(city)
        output = {entry["name"]: entry for entry in result["stations"]}

        self.assertEqual(len(output), 8)
        self.assertEqual({k: v["gates"] for k, v in output.items()}, markers)
        self.assertEqual(sum(markers.values()), 66)

        for entry in output.values():
            early, morning, evening = entry["hours"]

            self.assertEqual([early["hour"], morning["hour"], evening["hour"]], [6, 8, 18])
            self.assertGreater(morning["exit"], morning["enter"])
            self.assertGreater(evening["enter"], early["enter"])

        self.assertGreater(output["역삼"]["hours"][1]["exit"], 10_000)
        self.assertGreater(output["역삼"]["hours"][2]["enter"], 8_000)

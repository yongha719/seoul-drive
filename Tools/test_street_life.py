"""Check that daily street activity is supported by the exported district."""
from collections import Counter
import unittest

from shapely import LineString, Point

from audit_blocks import inspect, load
from corridor import streets


class StreetLife(unittest.TestCase):
    def test_routes_are_current_and_distributed(self):
        blocks = load("Blocks")["routes"]
        report = inspect(blocks, load("District"), streets()[0])

        self.assertGreaterEqual(report["blocks"], 35)
        self.assertGreater(report["metres"], 14500)
        self.assertGreater(report["oneWayRoads"], 12)

    def test_approaches_reach_both_sides_of_major_roads(self):
        catalog = load("Lanes")
        ways = {r["id"]: r for r in load("Neighborhood")["roads"]}
        names = {r["key"]: r for r in catalog["pairs"]}
        entries = catalog["entries"]
        usage = Counter()
        reserved = []

        for entry in entries:
            way = ways[entry["way"]]
            road, direction = entry["into"].split(".")
            pair = names[road]
            self.assertIn(direction, "SN" if pair["alongX"] else "EW")
            self.assertFalse(way["oneWay"] and entry["start"], way)

            line = way["p"] if entry["start"] else list(reversed(way["p"]))
            mouth = Point(line[0]["x"], line[0]["z"])
            back = Point(line[1]["x"], line[1]["z"])
            approach = LineString((mouth, back))

            self.assertGreaterEqual(approach.length, 17)
            reserved.append(LineString((mouth, approach.interpolate(35))))
            usage[road] += 1

        self.assertGreaterEqual(usage["teheran-4"], 11)
        self.assertGreaterEqual(len(usage), 8)
        self.assertGreaterEqual(len(entries), 32)

        for block in load("Blocks")["routes"]:
            track = LineString([(v["x"], v["z"]) for v in block["p"]])

            for mouth in reserved:
                self.assertGreater(track.distance(mouth), 5)

    def test_alighting_walks_stay_off_the_road(self):
        pavement = streets()[0]
        count = 0

        for stop in load("Lanes")["serviceAreas"]:
            if not stop["pickup"]:
                continue

            curb = stop["curb"]
            landing = stop["landing"]
            end = stop["walk"]
            path = LineString([(landing["x"], landing["z"]), (end["x"], end["z"])])

            self.assertTrue(path.buffer(.24).disjoint(pavement), stop)
            self.assertLess(path.distance(Point(curb["x"], curb["z"])), 1.5)
            self.assertGreaterEqual(path.length, 4)
            count += 1

        self.assertGreaterEqual(count, 25)

    def test_municipal_taxi_ranks(self):
        areas = load("Lanes")["serviceAreas"]
        found = {a["rank"]: a for a in areas if a.get("rank")}

        self.assertEqual(len(found), 9)
        self.assertEqual(sum(area.get("shelter", False) for area in found.values()), 7)
        self.assertTrue(all(a["pickup"] for a in found.values()))
        self.assertIs(found["23-051021"], areas[0])
        self.assertTrue(areas[0]["staged"])

        # Exit 5 and Exit 4 belong to opposite sides of Seolleung,
        # even though one of the supplied map pins lies across the road.
        west = found["23-051020"]
        east = found["23-051022"]

        self.assertEqual(west["lane"], "teheran-4.W")
        self.assertLess(west["x"], -10)
        self.assertEqual(east["lane"], "teheran-4.E")
        self.assertGreater(east["x"], 10)

        for area in found.values():
            self.assertLess(abs(area["shift"] - (area["width"] - 1.25)), .12)
            self.assertLess(abs(area["adjustment"]), 22)
            self.assertGreater(area["width"], 1.3)

    def test_kerb_access_away_from_station_queues(self):
        catalog = load("Lanes")
        stations = [Point(p["x"], p["z"]) for p in load("City")["points"] if p["kind"] == "bus_stop"]
        spots = []
        pickups = set()
        parked = set()

        for location in catalog["serviceAreas"]:
            lane = location["lane"]
            road = lane.split(".")[0]
            center = Point(location["x"], location["z"])
            kind = pickups if location["pickup"] else parked

            kind.add(road)

            if road == "teheran-4":
                continue

            for bus in stations:
                self.assertGreater(center.distance(bus), 28)

            for other, previous in spots:
                # Opposing rank locations have their own queues separated
                # by a median. Do not move one to space out invented stops.
                measured = location.get("rank") and previous.get("rank")
                reverse = road == previous["lane"].split(".")[0] and lane != previous["lane"]

                if measured and reverse:
                    self.assertGreater(center.distance(other), 24)
                else:
                    self.assertGreater(center.distance(other), 155)

            spots.append((center, location))

        self.assertGreaterEqual(len(pickups), 7)
        self.assertGreaterEqual(len(parked), 7)

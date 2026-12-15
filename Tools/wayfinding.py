"""Attach Seoul transport master stations to numbered OpenStreetMap exits."""

import csv
import json
import math

from shapely import from_wkt

from corridor import GEOMETRY, local, vec
from region import GEOGRAPHIC, inside
from seoul_data import PROJECTION, SOURCE


def station_rows(path, region=GEOGRAPHIC):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        rows = csv.reader(stream)
        next(rows)

        for row in rows:
            if not row:
                continue

            code, name, line, lon, lat = row

            if not lon or not lat or not inside(region, float(lon), float(lat)):
                continue

            location = local(PROJECTION.transform(float(lon), float(lat)))
            label = line.partition("(")[0].removesuffix("호선")

            if label == "분당선":
                label = "수인분당"
            elif label == "신분당선":
                label = "신분당"

            yield code, name.partition("(")[0], label, location


def surface_access(points, path):
    # Seoul underground-walk network, 2020. Type 1 nodes connect to
    # the surface. Only pair nearby nodes, at most once per entrance.
    candidates = []
    entrances = [point for point in points if point["kind"] == "subway_entrance"]

    for item in entrances:
        item.pop("accessId", None)
        item.pop("access", None)

    with path.open(encoding="cp949", newline="") as stream:
        for row in csv.reader(stream):
            if not row or row[0] != "NODE" or row[3] != "1" or row[17] == "1":
                continue

            station = row[15]
            node = int(row[2])
            location = local(PROJECTION.transform(*from_wkt(row[1]).coords[0]))

            for index, item in enumerate(entrances):
                if item["station"] != station:
                    continue

                distance = math.dist((item["x"], item["z"]), location)

                if distance < 23:
                    candidates.append((distance, index, node, location))

    used = set()

    for _, index, node, location in sorted(candidates):
        item = entrances[index]

        if node in used or item.get("accessId"):
            continue

        used.add(node)
        item["accessId"] = node
        item["access"] = vec(location)


def assign_exits(points, source=SOURCE):
    stations = list(station_rows(source / "metro-10229.csv"))

    for item in points:
        if item["kind"] != "subway_entrance":
            continue

        origin = item["x"], item["z"]
        distances = sorted(
            (math.dist(origin, position), name, code)
            for code, name, _, position in stations
        )
        nearest, station, _ = distances[0]
        other = next(distance for distance, name, _ in distances if name != station)

        if nearest > 230 or other - nearest < 60:
            raise ValueError(f"Review station assignment for {item['id']}: {distances[:3]}")

        # Lines at one interchange have distinct centroids. Join by name
        # within the transfer area and keep the access point unchanged.
        lines = {
            line
            for _, name, line, position in stations
            if name == station and math.dist(origin, position) < 400
        }

        item["station"] = station
        item["lines"] = sorted(lines)
        item["distance"] = round(nearest, 1)

    surface_access(points, source / "walk-21213.csv")


if __name__ == "__main__":
    import argparse
    from pathlib import Path

    parser = argparse.ArgumentParser()
    parser.add_argument("--source", type=Path, default=SOURCE)
    city_path = GEOMETRY / "City.json"
    city = json.loads(city_path.read_bytes())

    assign_exits(city["points"], parser.parse_args().source)
    city_path.write_text(json.dumps(city, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")

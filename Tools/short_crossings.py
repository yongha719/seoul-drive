"""Match surveyed neighbourhood zebras to streets where the pedestrian
and approaching cars share a single traffic controller.
"""

import csv
import json
from collections import Counter

import numpy as np
import openpyxl
import shapely as sh

from corridor import GEOMETRY, OUT, local, streets, vec
from curb_activity import sideways, unit
from seoul_data import PROJECTION, ROOT, SOURCE
from speed_humps import footprint, line, read, vector


def registers():
    borough = {}
    junction = {}

    with (SOURCE / "walk-22906.csv").open(encoding="cp949", newline="") as stream:
        for row in csv.DictReader(stream):
            if not row["경도"] or not row["위도"]:
                continue

            coordinates = PROJECTION.transform(float(row["경도"]), float(row["위도"]))
            borough[row["횡단보도관리번호"]] = row["보행등유무"], np.array(local(coordinates))

    book = openpyxl.load_workbook(SOURCE / "walk-23081.xlsx", read_only=True, data_only=True)

    try:
        for row in book.worksheets[0].iter_rows(min_row=2, values_only=True):
            if row[2] and row[7] and row[8]:
                junction[row[2]] = row[5], np.array(local(row[7:9]))
    finally:
        book.close()

    return borough, junction


def shift(borough, junction, keys):
    # Use the common keys to check the coordinates of other records.
    # Do not translate any surveyed road geometry or match by proximity.
    pairs = sorted(set(keys) & set(borough) & set(junction))
    differences = np.array([junction[k][1] - borough[k][1] for k in pairs])
    correction = np.median(differences, axis=0)
    error = np.linalg.norm(differences - correction, axis=1)

    if len(pairs) < 50 or np.median(error) >= .5:
        raise ValueError("Check the local reference frame of the crosswalk registers")

    print("Common crossing IDs", len(pairs), "median shift", correction,
          "residual p50/95/max", np.percentile(error, [50, 95, 100]).round(3))

    return correction


def light_positions(road):
    points = [m["p"][0] for m in road["markers"] if m["layer"] == "arm" and m["k"] == 7]

    points.extend(read(GEOMETRY, "Streetscape")["walkSignals"])

    return sh.STRtree([sh.Point(vector(p)) for p in points])


def obstacles():
    city = read(GEOMETRY, "City")
    barriers = [footprint(bay) for bay in read(OUT, "Parking")["spaces"]]

    for item in city["buildings"]:
        wall = item.get("front") or item["p"]

        if len(wall) >= 3:
            barriers.append(sh.Polygon([vector(p) for p in wall]).buffer(0))

    for tree in read(GEOMETRY, "Streetscape")["trees"]:
        barriers.append(sh.Point(vector(tree)).buffer(.21))

    return sh.STRtree(barriers)


def landing(paved, avoid, middle, end, out):
    # Follow the stripe from its centre. The two waiting positions need
    # their own space off the carriageway and outside a building or car.
    length = np.linalg.norm(end - middle)
    before = np.arange(0, length + 2.26, .05)
    many = middle + before[:, None] * out
    ground = sh.contains_xy(paved, many[:, 0], many[:, 1])

    if ground[0] == 0 or ground.all():
        return None

    edge = np.flatnonzero(~ground)[0]

    if abs(before[edge] - length) > 2.1 or edge < 26:
        return None

    pad = many[edge] + out * .52
    tangent = sideways(out)

    for start in (2.68, -2.68, 1.85, -1.85, 1.25, -1.25, .8, -.8):
        entry = pad + tangent * start
        strip = sh.LineString((entry, pad))

        if strip.distance(paved) < .28:
            continue

        if len(avoid.query(strip, predicate="dwithin", distance=.43)):
            continue

        return pad, start

    return None


def along(road, path, origin):
    sample = np.asarray([vector(p) for p in road["p"]])
    arc = np.linalg.norm(np.diff(np.vstack((sample, sample[0])), axis=0), axis=1)
    chain = np.concatenate(([0], np.cumsum(arc)))
    progress = np.linspace(0, road["metres"], len(chain))
    station = np.interp(origin, chain, progress) % road["metres"]

    ahead = path.interpolate((origin + 2) % path.length)
    behind = path.interpolate((origin - 2) % path.length)

    return station, unit(np.array(ahead.coords[0]) - np.array(behind.coords[0]))


def stop_distance(path, origin, width, stop_lines):
    minimum = width / 2 + .64
    best = None
    choices = stop_lines.query(path.interpolate(origin), predicate="dwithin", distance=9)

    for index in choices:
        point = path.intersection(stop_lines.geometries[index])

        if isinstance(point, sh.Point):
            distance = (origin - path.project(point)) % path.length

            if minimum - .36 <= distance <= 8.7:
                best = distance if best is None else min(best, distance)

    return max(minimum, best or 0), best is not None


def place(approach, route, path, road, key, fixed):
    paved, barriers, stops = fixed
    cut = approach.intersection(path)

    if not isinstance(cut, sh.Point):
        return "multiple paths", None

    origin = approach.project(cut)
    station, axis = along(route, approach, origin)

    if "stop" in route:
        gap = abs(route["stop"]["station"] - station)

        if min(gap, route["metres"] - gap) <= 54:
            return "loading approach", None

    a, b = np.asarray(path.coords)
    out = unit(b - a)
    middle = (a + b) * .5

    if abs(axis @ out) > .41 or path.length > 13.5:
        return "wide or angled", None

    first = landing(paved, barriers, middle, a, -out)
    last = landing(paved, barriers, middle, b, out)

    if first is None or last is None:
        return "no clear refuge", None

    left, start = first
    right, end = last
    span = np.linalg.norm(left - right)
    pad = sh.LineString((left, right))
    offset, observed = stop_distance(approach, origin, road["width"], stops)

    if not 3 < span < 14 or offset >= 9:
        return "geometry", None

    if min(sh.Point(p).distance(approach) for p in (left, right)) < 1.48:
        return "near traffic", None

    if len(barriers.query(pad, predicate="dwithin", distance=.36)):
        return "obstruction", None

    return "included", {
        "key": key,
        "station": round(float(station), 3),
        "line": round(offset, 3),
        "a": vec(left),
        "b": vec(right),
        "start": start,
        "end": end,
        "observed": observed,
    }


def compile_walks(roads, network, fixed):
    borough, junction = registers()
    records = roads["walks"]
    delta = shift(borough, junction, (w["id"] for w in records))
    lights = light_positions(roads)
    paths = [line([row["a"], row["b"]]) for row in records]
    index = sh.STRtree(paths)
    report = []

    for i, route in enumerate(network["routes"]):
        approach = line(route["p"] + route["p"][:1])
        route.pop("walks", None)

        for j in sorted(index.query(approach, predicate="intersects")):
            road = records[j]
            path = paths[j]
            ref = road["id"]
            value, point = borough.get(ref, ("", None))
            signal = junction.get(ref, ("", None))[0]
            nearest = float(lights.query_nearest(path, return_distance=True)[1].min())
            key = int(ref.split("-")[-1])
            result = "no record"
            error = None
            data = None

            if point is not None:
                error = path.centroid.distance(sh.Point(point + delta))

                if value != "N" or signal not in ("", "무") or nearest <= 10:
                    result = "lights"
                elif error >= 2.6:
                    result = "position discrepancy"
                else:
                    result, data = place(approach, route, path, road, key, fixed)

            if data:
                route.setdefault("walks", []).append(data)

            report.append([
                i, ref, key, value, signal, round(error, 3) if error is not None else "",
                round(nearest, 2), round(path.length, 2), result,
                data["station"] if data else "", data["line"] if data else "",
                data["observed"] if data else "",
            ])

    return report


def main():
    roads = read(GEOMETRY, "Road")
    network = read(GEOMETRY, "Blocks")
    paved = streets()[0]
    stops = sh.STRtree([line(mark["p"]) for mark in roads["paint"] if mark["k"] == 4])

    sh.prepare(paved)
    rows = compile_walks(roads, network, (paved, obstacles(), stops))
    print(Counter(row[8] for row in rows))

    with (ROOT / "Docs" / "LocalWalks.csv").open("w", newline="", encoding="utf-8") as stream:
        writer = csv.writer(stream, lineterminator="\n")
        writer.writerow([
            "route", "id", "key", "pedLights", "junctionLights", "residual",
            "nearestLight", "metres", "outcome", "station", "line", "observedLine",
        ])
        writer.writerows(rows)

    # Planning data only. Do not modify the current traffic network.
    plans = {
        "routes": [
            {
                "route": index,
                "metres": route["metres"],
                "walks": route["walks"],
                "stop": route.get("stop"),
            }
            for index, route in enumerate(network["routes"])
            if "walks" in route
        ]
    }

    text = json.dumps(plans, ensure_ascii=False, indent=2)
    (ROOT / "Docs/LocalWalks.json").write_text(text + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()

"""Fit A067 municipal footprints to the paved road. Heights are model assumptions."""
import csv
import json
from collections import Counter

import numpy as np
import shapely as sh

from corridor import GEOMETRY, OUT, local, streets
from region import DRIVE, FACILITIES, inside
from seoul_data import ROOT, get_reader


def vector(point):
    return point["x"], point["z"]


def axis_at(way, centre):
    at = way.project(centre)
    start = way.interpolate(max(0, at - 3))
    end = way.interpolate(at + 3)
    tangent = np.subtract(end.coords[0], start.coords[0])

    return tangent / max(.01, np.linalg.norm(tangent))


def rectangle(centre, along, depth, width):
    a = along * (.5 * depth)
    b = np.array([along[1], -along[0]]) * (.5 * width)

    return sh.Polygon([centre - a - b, centre - a + b, centre + a + b, centre + a - b])


def footprint(hump):
    return rectangle(
        np.array([hump["x"], hump["z"]]),
        np.array([hump["dx"], hump["dz"]]),
        hump["length"],
        hump["width"],
    )


def clip_sides(road, centre, along, depth, width):
    # Project every disconnected kerb/platform onto the transverse axis.
    # The retained portion must have asphalt under its full approach and exit.
    side = np.array([along[1], -along[0]])
    margin = .09
    probe = rectangle(centre, along, depth + margin * 2, width)
    outside = probe.difference(road)
    spans = []

    for part in sh.get_parts(outside):
        if part.is_empty:
            continue

        points = sh.get_coordinates(part)
        across = (points - centre) @ side

        spans.append((across.min(), across.max()))

    start = -.5 * width
    best = (start, 0)

    for left, right in sorted(spans) + [(.5 * width, .5 * width)]:
        if left - start > best[1]:
            best = (start, left - start)

        start = max(start, right)

    offset = best[0] + best[1] * .5

    return centre + side * offset, best[1] - 2 * margin


class Matcher:
    def __init__(self, road, ways, walks):
        self.road = road
        self.ways = sh.STRtree(ways)
        self.walks = sh.STRtree(walks)
        self.accepted = []

        sh.prepare(road)

    def match(self, polygon, kind):
        if kind not in ("001", "002"):
            return None, "unknown type"

        if polygon.is_empty or polygon.area < 1:
            return None, "invalid footprint"

        rect = polygon.minimum_rotated_rectangle
        centre = np.array(rect.centroid.coords[0])
        near = self.ways.nearest(rect.centroid)
        line = self.ways.geometries[near]
        tangent = axis_at(line, rect.centroid)
        sides = np.diff(sh.get_coordinates(rect)[:3], axis=0)
        lengths = np.linalg.norm(sides, axis=1)
        alignment = np.abs(sides @ tangent) / lengths
        closest = int(np.argmax(alignment))
        along = sides[closest] / lengths[closest]
        depth = lengths[closest]
        width = lengths[1 - closest]

        if alignment[closest] < .94 or line.distance(rect.centroid) > .5 * width + .4:
            return None, "unconfirmed alignment"

        if not 1.9 <= depth <= 6 or not 3 <= width <= 21 or polygon.area < .84 * rect.area:
            return None, "irregular footprint"

        if polygon.intersection(self.road).area < .6 * polygon.area:
            return None, "insufficient pavement"

        if self.walks.query(rect.buffer(.4), predicate="intersects").size:
            return None, "at crossing"

        midpoint, clear = clip_sides(self.road, centre, along, depth, width)

        if clear < max(2.7, .55 * width):
            return None, "narrow after clipping"

        result = {
            "x": round(float(midpoint[0]), 3),
            "z": round(float(midpoint[1]), 3),
            "dx": round(float(along[0]), 7),
            "dz": round(float(along[1]), 7),
            "length": round(float(depth), 3),
            "width": round(float(clear), 3),
            "rise": .1 if kind == "001" else 0,
        }
        fitted = footprint(result)

        if not self.road.contains(fitted):
            return None, "kerb conflict"

        if any(fitted.intersects(old) for old in self.accepted):
            return None, "overlap"

        self.accepted.append(fitted)

        return result, "accepted"


def read(directory, name):
    return json.loads((directory / f"{name}.json").read_bytes())


def line(points):
    return sh.LineString([vector(p) for p in points])


def main():
    asphalt, _, _ = streets()
    roads = read(OUT, "Neighborhood")["roads"]
    walks = read(GEOMETRY, "Road")["walks"]
    ways = [line(road["p"]) for road in roads]
    zebras = [
        line((w["a"], w["b"])).buffer(w["width"] * .5, cap_style="flat")
        for w in walks
    ]
    matcher = Matcher(asphalt, ways, zebras)
    features = []
    review = []

    for record in get_reader(15541).iterShapeRecords(bbox=FACILITIES):
        polygon = sh.Polygon([local(point) for point in record.shape.points]).buffer(0)
        point = polygon.centroid

        if point.is_empty or not inside(DRIVE, point.x, point.y):
            continue

        data = record.record
        kind = data.A067_KND_C

        if data.STAT_CDE != "001" or data.EVE_CDE != "001":
            continue

        fit, status = matcher.match(polygon, kind)
        row = {
            "sourceId": data.MGRNU,
            "type": kind,
            "sourceX": round(point.x, 3),
            "sourceZ": round(point.y, 3),
            "result": status,
        }

        if fit:
            near = matcher.ways.nearest(point)

            features.append(fit)
            row.update(road=roads[near]["name"], **fit)

        review.append(row)

    output = {"humps": features}
    content = json.dumps(output, ensure_ascii=False, separators=(",", ":"))

    (GEOMETRY / "Humps.json").write_text(content, encoding="utf8")

    with (ROOT / "Docs/Humps.csv").open("w", encoding="utf-8-sig", newline="") as file:
        headers = list(review[0])[:5] + ["road"] + list(features[0])
        writer = csv.DictWriter(file, fieldnames=headers)

        writer.writeheader()
        writer.writerows(review)

    print(len(review), Counter(row["result"] for row in review))
    print("Accepted", Counter(h["rise"] for h in features))


if __name__ == "__main__":
    main()

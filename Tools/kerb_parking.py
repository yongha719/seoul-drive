"""Compile parallel parking once, after street geometry and AI paths.

Seoul's A058 011 layer mixes full outlines and short divider strokes.
Detect rectangles only, never one vehicle per record. A public facility
is reconciled separately using its street, current capacity, observed
entrances and paint. Counts are upper bounds, not live occupancy.
"""
import csv
import json
import math
from collections import Counter

import numpy as np
import shapely as sh

from corridor import GEOMETRY, OUT, facility_layers, streets
from region import DRIVE
from seoul_data import ROOT
from speed_humps import axis_at, footprint, line, read, rectangle, vector
from street_life import approach


# Rows are directed as the vehicle faces. Side +1 places its right wheels
# near the kerb. Width and end stations are estimates, not cadastral edges.
def row(number, a, b, count, width=2.24, *, cuts=None, blue=-1):
    start = np.array(a)
    delta = np.subtract(b, a)
    length = np.linalg.norm(delta)
    axis = delta / length

    if cuts is None:
        cuts = np.linspace(0, length, count + 1)

    for i in range(count):
        centre = start + axis * (.5 * (cuts[i] + cuts[i + 1]))
        depth = cuts[i + 1] - cuts[i]

        yield space(
            number, centre, axis, depth, width, 1,
            reserved=i == blue, terminal=i == 0, last=i == count - 1,
        )


def space(lot, centre, axis, depth, width, side, *, reserved=False, terminal=False, last=False):
    return dict(
        lot=lot,
        x=round(float(centre[0]), 3),
        z=round(float(centre[1]), 3),
        dx=round(float(axis[0]), 7),
        dz=round(float(axis[1]), 7),
        length=round(float(depth) - .05, 3),
        width=round(float(width), 3),
        side=side,
        reserved=reserved,
        first=terminal,
        last=last,
    )


def paid(road):
    # This specific short-stall layout is visible in the June 2026 view.
    # The seven paint features are preserved as-is. The generic 015 code
    # does not make any other bus marking eligible for parking.
    measured = {p["id"]: p for p in road["paint"] if p["k"] == 15}
    border = measured["11-0000348531"]["p"]
    start = np.mean([vector(p) for p in border[-2:]], axis=0)
    end = np.mean([vector(p) for p in border[:2]], axis=0)
    axis = (end - start) / np.linalg.norm(end - start)
    cuts = [0]

    for divider in range(2, 8):
        pts = measured[f"11-000034853{divider}"]["p"]
        centre = np.mean([vector(p) for p in pts], axis=0)
        cuts.append(float((centre - start) @ axis))

    cuts.append(np.linalg.norm(end - start))

    yield from row(26, start, end, 7, width=2.31, cuts=cuts)
    yield from row(64, (53.71, 2195.79), (35.11, 2196.05), 3, width=2.16)
    yield from row(64, (34.2, 2186.81), (52.8, 2186.61), 3)
    yield from row(78, (111.6, 2601.69), (50.6, 2600.64), 10)
    # Leave the two eastern mouths and the western one-way exit open.
    yield from row(69, (-132.75, 2386.61), (-87.25, 2387.38), 7)
    yield from row(69, (-69.35, 2387.63), (-32.63, 2388.28), 6)
    yield from row(69, (-112.45, 2395.39), (-133.15, 2395.06), 3, width=2.38, blue=1)
    yield from row(69, (-69.38, 2396.11), (-100.38, 2395.59), 5)
    # Only the verified north side of Seolleung-ro 63-gil by Hanti.
    yield from row(63, (823.39, 1921.7), (823.77, 1872.7), 8)
    yield from row(63, (822.28, 1991.8), (822.94, 1941.4), 8)


def dimensions(mark):
    rect = mark.minimum_rotated_rectangle

    if rect.geom_type != "Polygon":
        return None

    arr = sh.get_coordinates(rect)
    edges = np.diff(arr[:3], axis=0)
    sizes = np.linalg.norm(edges, axis=1)
    major = np.argmax(sizes)
    length = sizes[major]
    width = sizes[1 - major]

    if not 5.36 <= length <= 55 or not 1.53 <= width <= 3.08:
        return None

    boundary = rect.boundary.buffer(.34)

    if boundary.intersection(mark).length < length + width * 1.33:
        return None

    return arr[:4].mean(axis=0), edges[major] / length, length, width


def feeders():
    roads = read(OUT, "Neighborhood")["roads"]
    lookup = {item["id"]: item for item in roads}
    paths = []

    for entry in read(OUT, "Lanes")["entries"]:
        mouth, forward, depth = approach(lookup[entry["way"]], entry["start"])
        right = np.array((forward[1], -forward[0]))
        centre = mouth + right * entry["offset"]

        paths.append(sh.LineString([centre - forward * (depth + 2.55), centre + forward * 8]))

    return paths


def routes(ways):
    paths = [line(w["p"]) for w in ways]
    circuits = read(GEOMETRY, "Blocks")["routes"]

    for circuit in circuits:
        paths.append(line([*circuit["p"], circuit["p"][0]]))

    paths.extend(feeders())

    return sh.STRtree(paths)


def obstructions(road):
    blocks = [footprint(h).buffer(.28) for h in read(GEOMETRY, "Humps")["humps"]]

    for mark in road["paint"]:
        if mark["k"] in (1, 4, 5, 17):
            blocks.append(line(mark["p"]).buffer(.34))

    for walk in road["walks"]:
        blocks.append(line((walk["a"], walk["b"])).buffer(.5 * walk["width"] + .62))

    for building in read(GEOMETRY, "City")["buildings"]:
        if building["near"] < 5:
            polygon = sh.Polygon(line(building.get("front", building["p"])).coords)
            blocks.append(polygon.buffer(.29))

    return sh.STRtree(blocks)


class Survey:
    def __init__(self, local):
        self.local = local
        self.links = sh.STRtree([line(item["p"]) for item in local])

    def marks(self):
        area = sh.box(*DRIVE)

        for mark in facility_layers()["paint"]:
            if mark["k"] != 11 or not area.covers(sh.LineString(mark["p"])):
                continue

            self.source = mark["id"]
            result, count, street = self.surveyed(mark)

            yield self.source, street, result, count

    def add(self, item):
        raise NotImplementedError

    def surveyed(self, mark):
        if not mark["active"]:
            return "retired", 0, ""

        rect = dimensions(sh.LineString(mark["p"]))

        if rect is None:
            return "partial or non-parallel", 0, ""

        centre, axis, length, width = rect
        focus = sh.Point(centre)
        index = self.links.nearest(focus)
        route = self.links.geometries[index]
        way = self.local[index]
        tangent = axis_at(route, focus)

        if abs(axis @ tangent) < .975 or route.distance(focus) > 6.3:
            return "alignment", 0, way["name"]

        if axis @ tangent < 0:
            axis = -axis

        near = route.interpolate(route.project(focus))
        offset = centre - np.array(near.coords[0])
        side = 1 if offset @ (axis[1], -axis[0]) > 0 else -1

        if side < 0 and not way["oneWay"]:
            axis = -axis
            side = 1

        count = max(1, math.floor(length / 5.7))
        depth = min(length / count, 7.55)
        width = np.clip(width, 2.08, 2.38)
        placed = 0
        causes = set()

        for i in range(count):
            station = centre + axis * (i - (count - 1) * .5) * depth
            status = self.add(space(0, station, axis, depth, width, side))

            if status == "placed":
                placed += 1
            else:
                causes.add(status)

        result = "placed" if placed else " / ".join(sorted(causes))

        return result, placed, way["name"]



class Aprons(Survey):
    """First pass. Determine only pavement extensions from OSM and A058.

    A bay has to stay adjacent to its own section, fit beside the entire
    navigation graph, and not cross the centrelines. Accepting a surface
    here does not require parking a vehicle on it in the second pass.
    """

    def __init__(self, local):
        super().__init__(local)

        self.rows = []

    def add(self, item):
        shape = footprint(item)
        key = self.links.nearest(shape.centroid)
        road = self.local[key]
        centre = self.links.geometries[key]

        if self.links.query(shape, predicate="dwithin", distance=1.38).size:
            return "passage"

        max_distance = road["width"] * .5 + 2.65
        corners = sh.points(sh.get_coordinates(shape)[:4])

        if np.max(sh.distance(corners, centre)) > max_distance:
            return "alignment"

        base = np.array([item["x"], item["z"]])
        forward = np.array([item["dx"], item["dz"]])
        right = np.array([forward[1], -forward[0]]) * item["side"]
        # Include the thin strip between the opening and the old kerb.
        extra = max(0, shape.distance(centre) - road["width"] * .5) + .32
        outline = rectangle(
            base - right * (.5 * extra), forward,
            item["length"] + 1.2, item["width"] + extra + .56,
        )
        pairs = np.round(sh.get_coordinates(outline)[:4].flatten(), 3)
        self.rows.append([self.source, road["id"], *pairs])

        return "placed"

    def write(self):
        list(self.marks())

        with (ROOT / "Tools/ParkingEdges.csv").open("w", encoding="utf-8", newline="") as data:
            writer = csv.writer(data, lineterminator="\n")
            writer.writerow(["mark", "way", "ax", "az", "bx", "bz", "cx", "cz", "dx", "dz"])
            writer.writerows(self.rows)

        print(len(self.rows), "curb aprons", len(set(r[1] for r in self.rows)), "roads")


class Sites(Survey):
    def __init__(self, road, local):
        super().__init__(local)
        self.paving = streets()[0]
        self.paths = routes(local)
        self.objects = obstructions(road)
        self.spaces = []
        self.shapes = []

        sh.prepare(self.paving)

    def add(self, item):
        shape = footprint(item)

        if not self.paving.covers(shape):
            return "kerb"

        if self.paths.query(shape, predicate="dwithin", distance=1.38).size:
            return "passage"

        if self.objects.query(shape, predicate="intersects").size:
            return "obstacle"

        if any(shape.intersects(other) for other in self.shapes):
            return "duplicate"

        self.spaces.append(item)
        self.shapes.append(shape)

        return "placed"


def main():
    road = read(GEOMETRY, "Road")
    sites = Sites(road, read(OUT, "Neighborhood")["roads"])

    for s in paid(road):
        reason = sites.add(s)

        if reason != "placed":
            raise ValueError(f"Check public bay {s} ({reason})")

    records = list(sites.marks())

    with (ROOT / "Docs/ParkingSurvey.csv").open("w", encoding="utf-8-sig", newline="") as data:
        writer = csv.writer(data, lineterminator="\n")

        writer.writerow(["source", "street", "result", "spaces"])
        writer.writerows(records)

    lots = [
        dict(code=26, name="테헤란로26길"),
        dict(code=64, name="테헤란로64길"),
        dict(code=69, name="테헤란로69길"),
        dict(code=78, name="테헤란로78길"),
        dict(code=63, name="한티역"),
    ]
    content = json.dumps(dict(lots=lots, spaces=sites.spaces), separators=(",", ":"), ensure_ascii=False)
    (OUT / "Parking.json").write_text(content, encoding="utf-8")

    print("Variable markings", len(records), Counter(r[2] for r in records))
    print("Spaces", len(sites.spaces), Counter(s["lot"] for s in sites.spaces))


if __name__ == "__main__":
    import argparse

    parser = argparse.ArgumentParser()
    parser.add_argument("--aprons", action="store_true", help="Run after neighborhood.py and before make_map.py")

    if parser.parse_args().aprons:
        Aprons(read(OUT, "Neighborhood")["roads"]).write()
    else:
        main()

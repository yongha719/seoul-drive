"""Locate the unsignalled feeder and kerb activity in the current district.

These are plausible scenarios, not a claim that taxis, queues or right turns
were observed at every selected kerb. Derive geometry from the lane survey,
usable street area and the connected (directed) local street graph.
"""
import json
from math import dist

import numpy as np
from shapely import LineString, Point, Polygon, STRtree, contains_xy, prepare

from block_lanes import Paint
from corridor import GEOMETRY, OUT, vec
from site_plan import PLAN
from taxi_ranks import fit_ranks


# Previously checked by driving the short Teheran-ro scenario. Retain the
# locations when extending the coverage. Offsets are in the driver's frame.
MAIN_ROADS = {
    1581960155, 210332892, 130065883, 78061509, 417920154, 78061501,
    417750348, 210332898, 72465248, 72465246, 417734691,
}
REVIEWED_OFFSETS = {417750348: .27, 210332898: -.29}
OUTER_PAIRS = {
    "nonhyeon-3", "gangnam-3", "samseong-3", "eonju-3", "seolleung-2",
    "yeoksam-2", "bongeunsa-3", "dogok-3", "seoun-2",
}


def point(location):
    return np.array((location["x"], location["z"]))


def approach(road, start, length=35):
    points = road["p"]
    mouth = point(points[0] if start else points[-1])
    end = point(points[1] if start else points[-2])
    forward = mouth - end
    magnitude = np.linalg.norm(forward)
    forward = forward / max(.001, magnitude)

    return mouth, forward, min(magnitude, length)


def feeder_area(entries, roads):
    lookup = {way["id"]: way for way in roads}

    for entry in entries:
        road = lookup[entry["way"]]
        mouth, forward, depth = approach(road, entry["start"])

        yield LineString((mouth, mouth - forward * depth)).buffer(9.5)


def main_approach(road):
    start = abs(road["p"][0]["x"]) < abs(road["p"][-1]["x"])
    mouth, forward, depth = approach(road, start)
    name = "teheran-4.E" if mouth[0] > 0 else "teheran-4.W"
    offset = REVIEWED_OFFSETS.get(road["id"], 0 if road["oneWay"] else road["width"] * .2)

    if depth < 17 or road["oneWay"] and start:
        raise ValueError(f"Recheck direction or length of {road['id']}")

    return dict(way=road["id"], start=start, into=name, offset=round(offset, 3))


class Lane:
    def __init__(self, pair, forward):
        self.pair = pair
        self.along_x = pair["alongX"]
        self.end = pair.get("mergeAt", pair["end"]) if forward else pair["end"]
        self.start = pair["start"]
        sides = "SN" if self.along_x else "EW"
        self.name = pair["key"] + "." + sides[0 if forward else 1]
        sign = 1 if forward else -1
        self.axis = np.array((sign, 0.) if self.along_x else (0., sign))
        self.right = np.array((self.axis[1], -self.axis[0]))
        key = "positive" if forward else "negative"
        self.stations = [row["at"] for row in pair["sections"]]
        self.offsets = [row[key] for row in pair["sections"]]

    def at(self, station):
        offset = np.interp(station, self.stations, self.offsets)

        if self.along_x:
            return np.array([station, offset])

        return np.array([offset, station])

    def space(self, pavement, at, span):
        checks = np.array([self.at(at + s) for s in span])
        steps = np.arange(1, 7.1, .1)
        rays = checks[:, None, :] + self.right * steps[None, :, None]
        road = contains_xy(pavement, rays[:, :, 0], rays[:, :, 1])

        return np.min(np.where(road, 8, steps), axis=1)


def valid_offset(road, mouth, forward, depth, stripes, pavement):
    right = np.array([forward[1], -forward[0]])
    stations = np.arange(5, depth + 1)
    samples = mouth - stations[:, None] * forward
    axis = np.broadcast_to(forward, samples.shape)
    nominal = .05 if road["oneWay"] else 1.4
    fitted = stripes.shift(samples, axis, np.full(len(samples), nominal))
    offset = np.median(fitted)
    line = samples + right * offset
    i, kind, side = stripes.cuts(line, axis)

    if np.any((kind == 1) & (side > -1.05) & (side < 1.55)):
        return None

    for edge in (-1.1, 1.1):
        if not contains_xy(pavement, *(line + edge * right).T).all():
            return None

    return round(float(offset), 3)


def placement(road, start, lanes, junctions, stripes, pavement):
    mouth, forward, depth = approach(road, start)

    if depth < 26 or junctions.query(Point(mouth), predicate="dwithin", distance=47).size:
        return

    right = np.array([forward[1], -forward[0]])

    for lane in lanes:
        at = mouth[0] if lane.along_x else mouth[1]

        if at < lane.start + 125 or at > lane.end - 125:
            continue

        if np.dot(right, lane.axis) < .93 or dist(mouth, lane.at(at)) > 10:
            continue

        setback = np.dot(mouth - lane.at(at), lane.right)
        widths = lane.space(pavement, at, (-17, -10, 10, 17))

        if setback > 3 or setback < -9.9 or widths.min() < 1.3 or widths.max() > 4.95:
            continue

        offset = valid_offset(road, mouth, forward, depth, stripes, pavement)

        if offset is None:
            continue

        entry = dict(way=road["id"], start=start, into=lane.name, offset=offset)
        score = widths.max() + widths.std() + abs(setback) * .3

        yield round(score, 3), entry, mouth


def permitted_exits():
    data = json.loads((GEOMETRY / "District.json").read_text(encoding="utf8"))
    points = [point(p) for p in data["points"]]
    ways = data["roads"]
    arcs = data["arcs"]
    turns = set()

    for edge in arcs:
        source = ways[edge["road"]]

        if source["major"]:
            continue

        for index in edge["next"]:
            other = arcs[index]

            if not ways[other["road"]]["major"]:
                continue

            origin = points[other["a"]]
            x, z = points[other["b"]] - origin

            if abs(x) > abs(z):
                direction = "S" if x > 0 else "N"
            else:
                direction = "E" if z > 0 else "W"

            turns.add((source["id"], *np.round(origin, 1), direction))

    return turns


def choose_entries(pairs, paint, pavement):
    roads = json.loads((OUT / "Neighborhood.json").read_text(encoding="utf8"))["roads"]
    stations = [Point(site["centerX"], site["centerZ"]) for site in PLAN.values()]
    junctions = STRtree(stations)
    stripes = Paint(paint)
    lanes = [Lane(p, direction) for p in pairs if p["key"] in OUTER_PAIRS
             for direction in (True, False)]
    turns = permitted_exits()
    entries = []
    selected = []
    possible = []

    prepare(pavement)

    for road in roads:
        if road["id"] in MAIN_ROADS:
            entry = main_approach(road)
            mouth = point(road["p"][0 if entry["start"] else -1])

            if (road["id"], *mouth.round(1), entry["into"][-1]) not in turns:
                raise ValueError(f"Recheck connection of {road['id']}")

            entries.append(entry)

            continue

        for start in (False, True):
            if not start or not road["oneWay"]:
                possible.extend(placement(road, start, lanes, junctions, stripes, pavement))

    for score, entry, mouth in sorted(possible, key=lambda candidate: candidate[0]):
        if (entry["way"], *mouth.round(1), entry["into"][-1]) not in turns:
            continue

        if any(dist(spot, mouth) < 144 for spot in selected):
            continue

        selected.append(mouth)
        entries.append(entry)

    return entries

def kerb_candidates(lane, exclusions, pavement):
    # A straight approach allows the driver to slow and ease into the kerb.
    # Score the entire transition rather than just the final stopping point.
    target = 2.35
    forward = lane.axis.sum()
    span = (-20, -13, -8, -4, 0, 3, 6, 11, 15)

    for at in range(round(lane.start) + 165, round(lane.end) - 150, 8):
        center = lane.at(at)
        check = Point(center)

        if any(tree.query(check, predicate="dwithin", distance=radius).size
               for tree, radius in exclusions):
            continue

        samples = [delta * forward for delta in span]
        widths = lane.space(pavement, at, samples)
        inside = widths[3:6]

        if widths.min() < 1.4 or widths.max() > 3.9 or np.ptp(inside) > .35:
            continue

        width = widths[4]
        approach = np.clip((np.array(span) + 22) / 21.7, 0, 1)
        leaving = np.clip(1 - np.array(span) / 15, 0, 1)
        ramp = np.minimum(approach, leaving)
        shift = max(0, width - 1.2) * ramp ** 2 * (3 - 2 * ramp)

        if np.min(widths - shift) < 1.02:
            continue

        apron = center + lane.right * (width + 1.03)

        if any(pavement.contains(Point(apron + lane.axis * x)) for x in (-3, 0, 3)):
            continue

        score = widths.std() + .19 * abs(width - target)
        yield round(score, 4), at, center


def pedestrian_route(lane, center, pavement, buildings):
    # Exit through the rear passenger door. Head back along the footway,
    # clear of the roof and bench placed on the forward side of the stop.
    steps = np.arange(0, 9, .05)
    rays = center + lane.right * steps[:, None]
    inside = contains_xy(pavement, rays[:, 0], rays[:, 1])
    width = steps[np.argmin(inside)]
    curb = center + lane.right * width
    landing = curb + lane.right * .84 - lane.axis * .92

    for length in (19, 16, 13, 10, 7, 5, 4):
        for depth in (1.12, .44, 2.4, 3.9, 0):
            end = landing - lane.axis * length + lane.right * depth
            route = LineString((landing, end)).buffer(.38, quad_segs=3)

            if pavement.intersects(route):
                continue

            if buildings.query(route, predicate="intersects").size:
                continue

            return dict(curb=vec(curb), landing=vec(landing), walk=vec(end))

    raise ValueError(f"Check the passenger route beside {lane.name} at {center}")


def service_areas(pairs, road, entries, pavement):
    city = json.loads((GEOMETRY / "City.json").read_text(encoding="utf8"))
    ways = json.loads((OUT / "Neighborhood.json").read_text(encoding="utf8"))["roads"]
    stops = [Point(p["x"], p["z"]) for p in city["points"]]
    buildings = STRtree([
        Polygon([point(v) for v in item["p"]]) for item in city["buildings"]
        if item["near"] < 15
    ])
    walking = [LineString([point(z["a"]), point(z["b"])]) for z in road["walks"]]
    nodes = [Point(site["centerX"], site["centerZ"]) for site in PLAN.values()]
    exclusions = (
        (STRtree(nodes), 78),
        (STRtree(stops), 32),
        (STRtree(walking), 21),
        (STRtree(list(feeder_area(entries, ways))), 58),
    )
    result = []
    selected = []
    main = next(p for p in pairs if p["key"] == "teheran-4")
    directions = [Lane(pair, side) for pair in pairs for side in (True, False)]
    bus = [Point(p["x"], p["z"]) for p in city["points"] if p["kind"] == "bus_stop"]
    rank_limits = (
        (exclusions[0][0], 22),
        (STRtree(bus), 28.5),
        (exclusions[2][0], 19),
        (exclusions[3][0], 36),
    )
    ranks = {
        key: (lane, station, info)
        for key, lane, station, info in fit_ranks(
            {lane.name: lane for lane in directions}, pavement, rank_limits
        )
    }

    def add(lane, at, pickup, staged=False, **extra):
        center = lane.at(at)
        x, z = center.round(3).tolist()

        if pickup:
            extra.update(pedestrian_route(lane, center, pavement, buildings))

        selected.append(center)
        result.append(dict(
            lane=lane.name, at=at, pickup=pickup, staged=staged, x=x, z=z, **extra
        ))

    def add_rank(key, staged=False):
        lane, station, info = ranks.pop(key)

        add(lane, station, True, staged, **info)

    # These sites were hand checked in both directions. The two drive
    # exercises start with a taxi about to stop. Free drive can vary them.
    for east, taxi, stations in (
        (True, True, ("23-051021", 650, 1070, 1620, "23-051022", 2259, 2622)),
        (False, True, (2475, 2317, "23-051020", "23-051019", 449, 252)),
        (True, False, (423, 1236, 1787, 2328)),
        (False, False, (2509, 1628, 1055, 556)),
    ):
        direction = Lane(main, east)

        for i, station in enumerate(stations):
            if isinstance(station, str):
                add_rank(station, staged=i == 0)
            else:
                add(direction, station, taxi, staged=taxi and i == 0)

    for key in list(ranks):
        add_rank(key)

    for pair in pairs:
        if pair["key"] not in OUTER_PAIRS:
            continue

        for forward in (True, False):
            lane = Lane(pair, forward)
            candidates = sorted(kerb_candidates(lane, exclusions, pavement))
            count = 0

            for score, at, center in candidates:
                if any(dist(q, center) < 195 for q in selected):
                    continue

                add(lane, at, pickup=(count % 2 == 0) == forward)
                count += 1

                if count >= 2:
                    break

    return result

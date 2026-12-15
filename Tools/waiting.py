"""Separate a painted crosswalk from its off-road waiting positions."""
import csv
from pathlib import Path
from zlib import crc32

import numpy as np
import shapely


def xy(point):
    return np.array([point["x"], point["z"]])


def vec(value):
    return dict(x=round(float(value[0]), 3), z=round(float(value[1]), 3))


def offsets(movement, widening):
    road, direction = movement["incoming"].split(".")
    steps = []

    if road == "teheran-4":
        for outer in widening:
            if outer["site"] == movement["site"] and "EW"[outer["side"]] == direction:
                steps.append((outer["at"], -outer["width"]))

    if "branchWidth" in movement:
        steps.append((movement["branchAt"], movement["branchWidth"]))

    return steps


def bend(move, roads, site, steps):
    origin = np.array([site["centerX"], site["centerZ"]])
    incoming = move["incoming"]
    outgoing = move["outgoing"]

    def at(leg, near, distance):
        name, side = leg.split(".")
        pair = roads[name]
        axis = 0 if pair["alongX"] else 1
        positive = side in ("E", "S")
        key = "positive" if positive else "negative"
        rows = pair["sections"]
        station = near[axis] + (distance if positive else -distance)
        across = np.interp(station, [r["at"] for r in rows], [r[key] for r in rows])

        if leg == incoming and steps:
            sign = 1 if positive == pair["alongX"] else -1

            for start, width in steps:
                t = np.clip((station - start) * (1 if positive else -1) / 36, 0, 1)

                across += sign * width * t ** 2 * (3 - 2 * t)

        return np.array([station, across]) if axis == 0 else np.array([across, station])

    for _ in range(3):
        origin = at(outgoing, origin, 0)
        origin = at(incoming, origin, 0)

    r = move["radius"]
    s = move["exitRadius"] or r
    a = at(incoming, origin, -r)
    d = at(outgoing, origin, s)
    before = at(incoming, a, 1) - at(incoming, a, -1)
    after = at(outgoing, d, 1) - at(outgoing, d, -1)
    b = a + before / np.linalg.norm(before) * (.552285 * r)
    c = d - after / np.linalg.norm(after) * (.552285 * s)
    t = np.linspace(0, 1, 25)[:, None]
    u = 1 - t
    points = u ** 3 * a + 3 * u * u * t * b + 3 * u * t * t * c + t ** 3 * d

    return shapely.LineString(points)


def drive_space(pairs, movements, sites, widening):
    reservations = []

    for pair in pairs:
        section = pair["sections"]
        stations = np.array([row["at"] for row in section])

        for side in ("positive", "negative"):
            first = pair["start"]
            last = pair["end"]
            width = 2.1

            if side == "positive":
                first += pair.get("entryOffset", 0)
                last = pair.get("mergeAt", last)

            if pair.get("bus"):
                # Some bus stops have their own pull-in pocket. Keep a
                # little extra clearance on the approach to a crossing.
                width = 2.66

            values = [row[side] for row in section]
            knots = np.r_[first, stations[(first < stations) & (stations < last)], last]
            coords = np.column_stack([knots, np.interp(knots, stations, values)])

            if not pair["alongX"]:
                coords = coords[:, ::-1]

            line = shapely.LineString(coords)
            reservations.append(line.buffer(width, quad_segs=4))

    roads = {pair["key"]: pair for pair in pairs}

    for movement in movements:
        steps = offsets(movement, widening)
        curve = bend(movement, roads, sites[movement["site"]], steps)

        reservations.append(curve.buffer(2.62, quad_segs=4))

        if not steps:
            continue

        name, direction = movement["incoming"].split(".")
        pair = roads[name]
        axis = 0 if pair["alongX"] else 1
        sign = 1 if direction in ("E", "S") else -1
        step = 1 if axis == 0 else -1
        start = steps[0][0]
        end = curve.coords[0][axis]
        knots = np.arange(start, end + 2 * sign, 2 * sign)
        values = pair["sections"]
        key = "positive" if sign == 1 else "negative"
        lane = np.interp(knots, [v["at"] for v in values], [v[key] for v in values])
        for opening, width in steps:
            blend = np.clip(sign * (knots - opening) / 36, 0, 1)

            lane += step * sign * width * blend ** 2 * (3 - 2 * blend)
            points = np.column_stack((knots, lane) if axis == 0 else (lane, knots))
            reservations.append(shapely.LineString(points).buffer(2.1, quad_segs=4))

    return shapely.STRtree(reservations)


def find_refuge(point, opposite, index, pavement):
    direction = point - opposite
    direction /= np.linalg.norm(direction)
    right = np.array([direction[1], -direction[0]])

    # Search beyond the stripe first, then a little along the kerb. The
    # preview offsets cover all three side-by-side character positions.
    t, w = np.meshgrid(np.arange(.72, 6.82, .3), [0, -.48, .48, -.96, .96, -1.44, 1.44])
    positions = point + t.reshape(-1, 1) * direction + w.reshape(-1, 1) * right
    edge = np.linspace(-.83, .83, 5)
    samples = positions[:, None, :] + edge[None, :, None] * right
    hits, _ = index.query(shapely.points(samples.reshape(-1, 2)), predicate="intersects")
    costs = t.ravel() + np.abs(w.ravel()) * 2.2
    on_road = shapely.contains_xy(pavement, positions[:, 0], positions[:, 1])

    costs += on_road * 1.85
    costs[np.unique(hits // len(edge))] += 50

    choice = int(np.argmin(costs))

    return vec(positions[choice]), bool(costs[choice] < 50)


def crossing_capacity(walk, first, last, index):
    """Keep each person's track within the paint and both ends outside car envelopes."""
    a = xy(walk["a"])
    b = xy(walk["b"])
    start = xy(first)
    end = xy(last)
    across = (b - a) / np.linalg.norm(b - a)
    normal = np.array([across[1], -across[0]])
    route = (end - start) / np.linalg.norm(end - start)
    right = np.array([route[1], -route[0]])
    deviation = max(abs((start - a) @ normal), abs((end - b) @ normal))
    remaining = walk["width"] * .5 - deviation - .33

    for count in (6, 4, 2):
        outer = (count - 1) * .425

        if outer > remaining:
            continue

        offsets = np.linspace(-outer, outer, count)[:, None] * right
        waits = shapely.points(np.vstack([start + offsets, end + offsets]))
        hits, _ = index.query(waits, predicate="intersects")

        if not len(hits):
            return count

    return 1


def refuges(pairs, walks, pavement, movements, sites, widening):
    index = drive_space(pairs, movements, sites, widening)
    output = []

    shapely.prepare(pavement)

    for walk in walks:
        a = xy(walk["a"])
        b = xy(walk["b"])

        if np.linalg.norm(a - b) < 8:
            continue

        first, start_clear = find_refuge(a, b, index, pavement)
        last, end_clear = find_refuge(b, a, index, pavement)

        if start_clear and end_clear:
            count = crossing_capacity(walk, first, last, index)

            output.append(dict(id=walk["id"], a=first, b=last, capacity=count))

    return output

def assign_sequences(refuges):
    # Preserve the validated phase and walking side of the first 277
    # crossings. Future sections use their municipal ID instead of file order.
    with Path(__file__).with_name("CrossingSequences.csv").open(encoding="utf-8") as file:
        verified = {row["id"]: int(row["sequence"]) for row in csv.DictReader(file)}

    for row in refuges:
        key = row["id"]
        row["sequence"] = verified.get(key, 1024 + crc32(key.encode("utf-8")) % 32768)


def walking_demand(refuges, entrances, demand):
    """Use turnstile counts as a local intensity proxy, never as crossing counts."""
    rates = {}

    for row in demand:
        if [hour["hour"] for hour in row["hours"]] != [6, 8, 18]:
            raise ValueError("Expected the three station profiles in clock order")

        totals = [slot["enter"] + slot["exit"] for slot in row["hours"]]

        rates[row["name"]] = np.array(totals) / row["gates"]

    gates = [gate for gate in entrances if gate["kind"] == "subway_entrance"]
    positions = np.array([xy(gate) for gate in gates])

    for zone in refuges:
        a = xy(zone["a"])
        b = xy(zone["b"])
        at_a = np.linalg.norm(positions - a, axis=1)
        at_b = np.linalg.norm(positions - b, axis=1)
        distances = np.minimum(at_a, at_b)
        nearest = int(np.argmin(distances))
        activity = rates[gates[nearest]["station"]]
        pull = max(0., 1. - distances[nearest] / 275.) ** 2
        pressure = np.sqrt(activity / 1360.) * pull
        arterial = min(1., np.linalg.norm(a - b) / 28.)
        jitter = crc32(zone["id"].encode("utf-8")) / 4294967296

        # Stable variation at smaller crossings. The other side of the
        # same street need not receive an identical wave.
        base = np.array([.88, 1.74, 1.98]) * (.7 + .58 * arterial)
        size = np.floor(base + pressure * 4.8 + jitter).astype(int)

        zone["crowd"] = np.clip(size, 1, zone["capacity"]).tolist()

def separate_crossings(refuges):
    """Reserve different centre times on intersecting diagonals.

    At a common corner, move the queue on the wider strip away from the
    other stripe. Choose only from lateral tracks checked at both ends.
    """
    paths = [
        shapely.LineString([xy(row["a"]), xy(row["b"])])
        for row in refuges
    ]
    index = shapely.STRtree(paths)
    radii = [.425 * (max(row["crowd"]) - 1) for row in refuges]
    neighbors = [[] for _ in paths]

    for i, path in enumerate(paths):
        for j in sorted(index.query(path, predicate="dwithin", distance=5.1)):
            if i >= j:
                continue

            other = paths[j]

            if path.crosses(other):
                point = path.intersection(other)
                here = path.project(point, normalized=True)
                there = other.project(point, normalized=True)

                if .24 < here < .76 and .24 < there < .76:
                    # Each person still starts in green. The later wave
                    # leaves the centre to the first diagonal for a few steps.
                    first = max(path.length, other.length) * .5 / 1.18 + .69

                    refuges[i]["midpoint"] = round(first, 3)
                    refuges[j]["midpoint"] = round(first + 3.45, 3)
                    continue

            neighbors[i].append(j)
            neighbors[j].append(i)

    for i, row in enumerate(refuges):
        margin = row["capacity"] - max(row["crowd"])

        if not neighbors[i] or margin < 2:
            continue

        def clearance(line):
            return min(line.distance(paths[j]) - radii[i] - radii[j] for j in neighbors[i])

        if clearance(paths[i]) >= .84:
            continue

        axis = xy(row["b"]) - xy(row["a"])
        right = np.array([axis[1], -axis[0]]) / np.linalg.norm(axis)
        best = clearance(paths[i])
        original = np.array(paths[i].coords)

        for step in range(1, margin // 2 + 1):
            for shift in (.85 * step, -.85 * step):
                moved = shapely.LineString(original + shift * right)
                distance = clearance(moved)

                if distance > best + .05:
                    row["shift"] = round(shift, 3)
                    paths[i] = moved
                    best = distance

            if best >= .84:
                break

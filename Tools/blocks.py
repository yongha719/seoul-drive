"""Find legal local drives that stay clear of the arterial traffic model."""
from collections import defaultdict
from functools import lru_cache
from heapq import heappop, heappush
import json
from math import ceil

import numpy as np
from shapely import LineString, Point, STRtree, contains_xy, line_interpolate_point, get_coordinates
from shapely import prepare, union_all

from audit_blocks import inspect, load
from block_lanes import Paint
from corridor import GEOMETRY, JINSEON, corridor, profiles, streets, vec
from street_life import feeder_area


def reserved():
    # Keep the arterial routes, turn sweeps and feeder approaches separate
    # from the local circuits until their junction controllers can be shared.
    roads = load("Neighborhood")["roads"]
    entries = load("Lanes")["entries"]
    main = [corridor(rows, across) for rows, across in profiles()]

    main.append(corridor(JINSEON))

    return union_all([union_all(main).buffer(5), *feeder_area(entries, roads)])


def cycle(start, links, allowed, first):
    pending = [(allowed[start] + allowed[first], [start, first])]
    visited = set()

    while pending:
        cost, path = heappop(pending)
        i = path[-1]

        if cost > 1700:
            break

        if i in visited:
            continue

        visited.add(i)

        if start in links[i]["next"]:
            return path

        for option in links[i]["next"]:
            if option in allowed and option not in visited:
                heappush(pending, (cost + allowed[option], path + [option]))


def search(data):
    points = [(p["x"], p["z"]) for p in data["points"]]
    links = data["arcs"]
    exclude = reserved()
    allowed = {}
    found = {}

    prepare(exclude)

    for i, link in enumerate(links):
        road = data["roads"][link["road"]]
        edge = LineString([points[link["a"]], points[link["b"]]])

        if not road["major"] and not exclude.intersects(edge):
            allowed[i] = edge.length

    for start in allowed:
        for first in links[start]["next"]:
            if first not in allowed:
                continue

            route = cycle(start, links, allowed, first)

            if not route:
                continue

            key = tuple(sorted(route))

            if key in found:
                continue

            line = LineString([points[links[i]["a"]] for i in route + route[:1]])

            if line.is_simple and line.length > 115:
                found[key] = route, line

    return sorted(found.values(), key=lambda pair: -pair[1].length)


def smooth(values, sigma, spacing):
    radius = ceil(3 * sigma / spacing)
    padded = np.pad(values, ((radius, radius), (0, 0)), mode="wrap")
    weights = np.exp(-.5 * (np.arange(-radius, radius + 1) * spacing / sigma) ** 2)
    weights /= weights.sum()

    return np.column_stack([np.convolve(v, weights, "valid") for v in padded.T])


def direction_at(points, offset):
    axis = np.roll(points, -offset, axis=0) - np.roll(points, offset, axis=0)

    return axis / np.linalg.norm(axis, axis=1, keepdims=True)


def driving_line(data, route, line, paved, paint):
    spacing = .4
    metres = np.arange(0, line.length, spacing)
    points = get_coordinates(line_interpolate_point(line, metres))
    lengths = np.linalg.norm(np.diff(line.coords, axis=0), axis=1)
    arc = np.searchsorted(np.cumsum(lengths), metres)
    roads = [data["roads"][data["arcs"][i]["road"]] for i in route]
    offsets = np.array([.18 if road["oneWay"] else 1.36 for road in roads])
    axis = direction_at(points, 3)
    shift = axis[:, ::-1] * (1, -1) * paint.shift(points, axis, offsets[arc])[:, None]

    for sigma in (3.65, 3.25, 4.1, 4.6):
        track = smooth(points + shift, sigma, spacing)
        for _ in range(6):
            spline = LineString([*track, track[0]])
            n = ceil(spline.length)
            distance = spline.length / n
            path = get_coordinates(line_interpolate_point(spline, np.arange(n) * distance))
            forward = direction_at(path, 2)
            right = forward[:, ::-1] * (1, -1)
            delta = np.roll(forward, -1, axis=0) - forward
            curvature = np.linalg.norm(delta, axis=1) / distance

            if curvature.max() > .235 or not spline.is_simple:
                break

            move = paint.intrusion_offset(path, forward)

            if np.any(move):
                weights = smooth((move != 0)[:, None].astype(float), 2.9, distance)
                delta = smooth(move[:, None] * right, 2.9, distance)
                track = path + delta / np.maximum(.28, weights)

                continue

            if spline.hausdorff_distance(line) > 5.9:
                break

            if all(contains_xy(paved, *(path + a * forward + b * right).T).all()
                   for a in (-2.4, 0, 2.4) for b in (-1.04, 1.04)):
                return spline, path

            break


def choose(circuits, lines):
    """Allocate whole non-intersecting drives independently in each neighbourhood."""
    tree = STRtree(lines)
    conflicts = []

    for i, line in enumerate(lines):
        close = tree.query(line, predicate="dwithin", distance=7.5)

        conflicts.append(frozenset(map(int, close)) - {i})

    @lru_cache(maxsize=6400)
    def select(available):
        if not available:
            return 0, ()

        start = min(available)
        pending = [start]
        group = {start}

        while pending:
            i = pending.pop()
            neighbours = (conflicts[i] & available) - group

            group.update(neighbours)
            pending.extend(neighbours)

        if len(group) < len(available):
            a, first = select(frozenset(group))
            b, last = select(available - group)

            return a + b, first + last

        # Limit the branching search to small connected groups. Large groups
        # get a greedy pass so a dense district cannot stall a regional bake.
        if len(available) > 24:
            def value(i):
                blocked = len(conflicts[i] & available)

                return circuits[i]["metres"] / (blocked + 1), -i

            remaining = set(available)
            chosen = []

            while remaining:
                i = max(remaining, key=value)
                remaining.difference_update(conflicts[i])
                remaining.remove(i)
                chosen.append(i)

            return sum(circuits[i]["metres"] for i in chosen), tuple(chosen)

        i = max(available, key=lambda n: (len(conflicts[n] & available), -n))
        remaining = available - {i}
        included, current = select(remaining - conflicts[i])
        excluded, other = select(remaining)
        included += circuits[i]["metres"]

        if included > excluded:
            return included, current + (i,)

        return excluded, other

    _, chosen = select(frozenset(range(len(lines))))

    return [circuits[i] for i in sorted(chosen)]


def bake():
    data = load("District")
    paved = streets()[0]
    paint = Paint(load("Road")["paint"])
    circuits = []
    lines = []
    neighbours = defaultdict(set)

    for link in data["arcs"]:
        neighbours[link["a"]].add(link["b"])
        neighbours[link["b"]].add(link["a"])

    prepare(paved)

    for route, original in search(data):
        baked = driving_line(data, route, original, paved, paint)

        if baked is None:
            continue

        line, path = baked

        lines.append(line)
        junctions = []

        for i in route:
            node = data["arcs"][i]["a"]

            if len(neighbours[node]) >= 3:
                pos = data["points"][node]
                at = line.project(Point(pos["x"], pos["z"]))
                junctions.append(round(at, 2))

        circuits.append({
            "arcs": route,
            "junctions": junctions,
            "p": [vec(p) for p in path],
            "metres": round(line.length, 3),
        })

    circuits = choose(circuits, lines)

    print(inspect(circuits, data, paved))

    text = json.dumps({"routes": circuits}, ensure_ascii=False, separators=(",", ":"))
    (GEOMETRY / "Blocks.json").write_text(text + "\n", encoding="utf-8")


if __name__ == "__main__":
    bake()

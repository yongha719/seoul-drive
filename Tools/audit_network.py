"""Inspect the shipped directed graph, not just the intermediate source ways."""
from collections import defaultdict, deque
import json
from pathlib import Path

from shapely import LineString, union_all

import corridor


ROOT = Path(__file__).resolve().parents[1]


def flood(graph):
    found = {0}
    todo = deque([0])

    while todo:
        i = todo.popleft()

        for other in graph[i]:
            if other not in found:
                todo.append(other)
                found.add(other)

    return found


def inspect(data):
    links = data["arcs"]
    nodes = data["points"]
    roads = data["roads"]
    ahead = defaultdict(list)
    back = defaultdict(list)
    physical = {}
    active = set()
    active_bans = 0

    for i, arc in enumerate(links):
        road = roads[arc["road"]]
        source, end = arc["a"], arc["b"]
        coords = [(nodes[n]["x"], nodes[n]["z"]) for n in (source, end)]
        line = LineString(coords)
        assert line.length >= .04 and arc["next"], (i, road["name"])
        physical[(min(source, end), max(source, end))] = line, road["major"]
        active.add((road["id"], source, end))

        for j in arc["next"]:
            other = links[j]
            assert end == other["a"], "Discontinuous turn"
            assert source != other["b"], "Illegal immediate reversal"
            ahead[i].append(j)
            back[j].append(i)

    for i, a, b in active:
        road = next(entry for entry in roads if entry["id"] == i)

        if road["oneWay"]:
            assert (i, b, a) not in active, f"One-way road reversed {i}"

    assert len(flood(ahead)) == len(links), "Unreachable road"
    assert len(flood(back)) == len(links), "No path back to Gangnam"

    # Hand-checked OSM turn restrictions at Yeoksam and Seolleung. Following
    # either short connecting way must not create a prohibited U-turn.
    def check(i, seen):
        nonlocal active_bans
        way = roads[links[i]["road"]]["id"]

        if way != seen[0]:
            return

        if len(seen) == 1:
            raise AssertionError(f"Prohibited turn to {way}")

        active_bans += 1

        for other in ahead[i]:
            target = roads[links[other]["road"]]["id"]

            if target == way:
                check(other, seen)
            else:
                check(other, seen[1:])

    for sequence in [
        (919983795, 919983792, 919983793),
        (921219577, 627582868, 921219576),
        (443035107, 443035113),
        (802770127, 210332890),
    ]:
        before = active_bans

        for index in range(len(links)):
            check(index, sequence)

        assert active_bans > before, "Missing test road"

    surface, _, _ = corridor.streets()
    centre = surface.buffer(-1.3)
    lines = union_all([line for line, _ in physical.values()])
    local = union_all([line for line, major in physical.values() if not major])
    outside = lines.difference(centre)
    assert outside.length < .02, f"Network crosses a kerb for {outside.length:.2f} m"

    # Rebuild without the local ways. Exclude approaches already overlapping
    # the wide arterial pavement when reporting the additional length.
    original = corridor.local_roads

    try:
        corridor.local_roads = lambda: union_all([])
        trunk, _, _ = corridor.streets()
    finally:
        corridor.local_roads = original

    return {
        "roads": len(roads),
        "points": len(nodes),
        "directed": len(links),
        "segments": len(physical),
        "networkMetres": round(lines.length, 2),
        "localMetres": round(local.length, 2),
        "outsideTrunkMetres": round(local.difference(trunk).length, 2),
        "disconnectedMetres": round(outside.length, 2),
        "areaM2": round(surface.area),
    }


def main():
    filename = corridor.GEOMETRY / "District.json"

    if not filename.is_file():
        raise AssertionError("A connected route graph is missing from the player data")

    report = inspect(json.loads(filename.read_text(encoding="utf8")))
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    main()

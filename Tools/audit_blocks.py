"""Validate the simulated neighbourhood traffic against the exported map."""
import json

import numpy as np
from shapely import LineString, contains_xy, prepare

from corridor import GEOMETRY, OUT, streets


def load(name):
    folder = GEOMETRY if name in {"Blocks", "City", "District", "Road", "Walkways"} else OUT

    return json_reader(folder / (name + ".json"))


def json_reader(path):
    return json.loads(path.read_text(encoding="utf-8"))


def inspect(blocks, district, asphalt):
    links = district["arcs"]
    roads = district["roads"]
    nodes = [(v["x"], v["z"]) for v in district["points"]]
    recent = []
    distance = 0
    normal = set()
    one_way = set()
    worst_radius = 1e6

    prepare(asphalt)

    for block in blocks:
        route = block["arcs"]

        for i, j in zip(route, route[1:] + route[:1]):
            assert j in links[i]["next"], f"Illegal local turn at {i}"
            road = roads[links[i]["road"]]
            assert not road["major"]
            sample = one_way if road["oneWay"] else normal
            sample.add(road["id"])

        path = np.array([(v["x"], v["z"]) for v in block["p"]])
        line = LineString([*path, path[0]])
        original = LineString([nodes[links[i]["a"]] for i in route + route[:1]])

        assert line.is_simple
        assert line.hausdorff_distance(original) < 6
        assert all(line.distance(other) >= 7 for other in recent)
        recent.append(line)
        distance += line.length
        delta = np.roll(path, -1, axis=0) - path
        spacing = np.linalg.norm(delta, axis=1)
        assert spacing.max() < 1.05 and spacing.min() > .8

        vector = np.roll(path, -2, axis=0) - np.roll(path, 2, axis=0)
        direction = vector / np.linalg.norm(vector, axis=1, keepdims=True)
        across = direction[:, ::-1] * (1, -1)
        delta_heading = np.roll(direction, -1, axis=0) - direction
        curvature = np.linalg.norm(delta_heading, axis=1) / spacing

        worst_radius = min(worst_radius, 1 / curvature.max())

        for step in (-2.37, 0, 2.37):
            for side in (-1.02, 1.02):
                corners = path + step * direction + side * across

                assert contains_xy(asphalt, *corners.T).all(), "Kerb clips the body"

    assert len(blocks) >= 15 and distance > 6000, "No usable neighbourhood traffic coverage"
    assert len(one_way) > 0, "One-way traffic not tested"
    assert worst_radius > 4, "Implausibly tight path"

    return {
        "blocks": len(blocks),
        "metres": round(distance),
        "twoWayRoads": len(normal),
        "oneWayRoads": len(one_way),
        "tightestRadius": round(worst_radius, 1),
    }


if __name__ == "__main__":
    target = GEOMETRY / "Blocks.json"
    blocks = json_reader(target)["routes"] if target.exists() else []

    print(inspect(blocks, load("District"), streets()[0]))

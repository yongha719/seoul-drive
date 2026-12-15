"""Build local streets and routing at the same time from connected OSM ways."""
from collections import defaultdict
from itertools import groupby
import json
from operator import itemgetter

from shapely import LineString

from corridor import OUT, vec
from district import MAJOR, is_oneway, name_of, extract, topology
from guide import bake


def width_of(tags):
    if tags["highway"] == "primary_link":
        return 5.1

    if tags["highway"] == "tertiary":
        return 9.4

    if is_oneway(tags) or tags["highway"] == "service":
        return 5.6

    return 7.1


def connected_runs(edges):
    # Some OSM ways cross the boundary and later return. Keep each run separately.
    by_way = defaultdict(set)

    for edge in edges:
        by_way[edge.way].add(edge.index)

    for osm_id, indexes in sorted(by_way.items()):
        for _, chunk in groupby(enumerate(sorted(indexes)), lambda pair: pair[1] - pair[0]):
            parts = list(map(itemgetter(1), chunk))

            yield osm_id, parts[0], parts[-1] + 2


def export(ways, relations):
    nodes, directed, records, following = topology(ways, relations)
    sections = []
    ramps = []
    metres = 0

    for number, first, end in connected_runs(directed):
        way = records[number]
        tags = way["tags"]
        ramp = tags["highway"] == "primary_link"

        if tags["highway"] in MAJOR and not ramp:
            continue

        points = [nodes[key] for key in way["nodes"][first:end]]

        if tags.get("oneway") == "-1":
            points = points[::-1]

        part = LineString(points).simplify(.24)
        destination = ramps if ramp else sections
        destination.append({
            "id": number,
            "name": "연결도로" if ramp else name_of(tags),
            "oneWay": is_oneway(tags),
            "width": width_of(tags),
            "p": [vec(p) for p in part.coords],
        })

        if not ramp:
            metres += part.length

    target = OUT / "Neighborhood.json"
    data = {"roads": sections, "ramps": ramps, "sourceMetres": round(metres)}

    target.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(len(sections), "local sections", round(metres), "m before overlap removal", len(ramps), "ramps")

    bake((nodes, directed, records, following), relations)


if __name__ == "__main__":
    export(*extract())

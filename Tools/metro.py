"""Offline regional graph for the routing benchmark. Does not change the player."""

import json

from district import Coverage, MAJOR, extract, topology
from guide import bake
from seoul_data import ROOT, SOURCE
from wayfinding import station_rows


# Local axes rotated along Teheran-ro. The broad geographic envelope below
# is only a PBF prefilter. Membership is tested in projected metres.
METRO = Coverage(
    bounds=(-36000, -42000, 42000, 42000),
    geographic=(126.20, 36.77, 127.87, 38.15),
    major=frozenset(MAJOR | {
        "trunk", "motorway", "trunk_link", "motorway_link", "secondary_link", "tertiary_link",
    }),
    allow_levels=True,
)
OUT = ROOT / "Artifacts" / "Metro"
STOPS = (
    "0222", "1024", "0151", "0239", "4102", "0216", "1501", "1713",
    "1906", "1275", "1862", "1319", "1750", "2565", "3120", "1812",
)


def numbered_stops(items, codes):
    lookup = {code: (name, point) for code, name, _, point in items}
    result = []

    for code in codes:
        if code not in lookup:
            raise ValueError(f"Missing metro anchor {code}")

        name, point = lookup[code]
        result.append({"name": name, "x": point[0], "z": point[1]})

    return result


def main():
    OUT.mkdir(exist_ok=True, parents=True)
    stations = station_rows(SOURCE / "metro-10229.csv", METRO.geographic)
    anchors = numbered_stops(stations, STOPS)
    body = json.dumps(anchors, ensure_ascii=False, indent=2)

    (OUT / "stops.json").write_text(body + "\n", encoding="utf8")
    ways, relations = extract(area=METRO)

    print(f"Candidates {len(ways):,} ways, {len(relations):,} relations")
    graph = topology(ways, relations, METRO)
    data = bake(graph, relations, OUT / "Metro.json", "metro-study", METRO.major)

    print("Empty exits", sum(not arc["next"] for arc in data["arcs"]))


if __name__ == "__main__":
    main()

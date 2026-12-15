"""Bake the directed transitions used by the free-drive map."""
from collections import defaultdict, deque
import json

from corridor import ANGLE, GEOMETRY, ORIGIN, vec
from district import is_oneway, name_of, MAJOR, SPINE


def transitions(directed, choices, relations):
    # A via-way turn ban needs the *incoming* street as context at its other end.
    # Split only those short arcs. A different approach can still continue.
    restrictions = defaultdict(list)

    for relation in relations:
        rule = relation["tags"]["restriction"]
        members = {role: (kind, number) for kind, number, role in relation["members"] if role}

        if set(members) != {"from", "via", "to"} or members["via"][0] != "w":
            continue

        source = members["from"][1]
        via = members["via"][1]
        target = members["to"][1]
        restrictions[(source, via)].append((target, rule.startswith("only_")))

    first = next(edge for edge in directed if edge.way == SPINE)
    pending = deque([(first, 0)])
    indices = {(first, 0): 0}
    result = []

    while pending:
        edge, prior = pending.popleft()
        rules = restrictions.get((prior, edge.way), [])
        following = []

        for option in choices[edge]:
            changing = option.way != edge.way

            if changing and any((option.way == to) != only for to, only in rules):
                continue

            context = prior

            if changing:
                context = edge.way if (edge.way, option.way) in restrictions else 0

            key = option, context

            if key not in indices:
                indices[key] = len(indices)
                pending.append(key)

            following.append(indices[key])

        result.append((edge, following))

    return round_trips(result)


def round_trips(records):
    """All records were reached from arc zero. Retain the reverse-reachable set.

    A via-way restriction can split one arrival into several contexts. Some
    contexts no longer have a legal way back, even inside an earlier SCC.
    Keep the original order to preserve deterministic tie breaks.
    """
    incoming = [[] for _ in records]

    for index, (_, options) in enumerate(records):
        for other in options:
            incoming[other].append(index)

    live = bytearray(len(records))
    pending = deque([0])
    live[0] = 1

    while pending:
        for previous in incoming[pending.popleft()]:
            if not live[previous]:
                live[previous] = 1
                pending.append(previous)

    if all(live):
        return records

    keep = [i for i in range(len(records)) if live[i]]
    remap = [-1] * len(records)

    for new, old in enumerate(keep):
        remap[old] = new

    retained = []

    for index in keep:
        edge, exits = records[index]
        next_ids = [remap[j] for j in exits if live[j]]

        if not next_ids:
            raise ValueError("No round trip after applying via-way restrictions")

        retained.append((edge, next_ids))

    return retained


def bake(graph, relations, output=GEOMETRY / "District.json", nameplate="gangnam-teheran", main_roads=MAJOR):
    nodes, directed, records, choices = graph
    points = {}
    roads = {}
    arcs = []

    for edge, following in transitions(directed, choices, relations):
        road = roads.setdefault(edge.way, len(roads))
        a = points.setdefault(edge.tail, len(points))
        b = points.setdefault(edge.head, len(points))
        arcs.append({"road": road, "a": a, "b": b, "next": following})

    names = []

    for number in roads:
        tags = records[number]["tags"]
        major = tags["highway"] in main_roads
        name = "연결도로" if tags["highway"] == "primary_link" else name_of(tags)
        names.append({
            "id": number,
            "major": major,
            "oneWay": is_oneway(tags),
            "name": name,
        })

    data = {
        "version": 1,
        "id": nameplate,
        "epsg": 5186,
        "easting": ORIGIN[0],
        "northing": ORIGIN[1],
        "rotation": ANGLE,
        "roads": names,
        "points": [vec(nodes[key]) for key in points],
        "nodeIds": list(points),
        "arcs": arcs,
    }

    text = json.dumps(data, ensure_ascii=False, separators=(",", ":"))
    output.write_text(text + "\n", encoding="utf8")

    print(len(roads), "OSM ways,", len(points), "points,", len(arcs), "directed links")

    return data

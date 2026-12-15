"""Extract a driveable district as directed links. The neighbouring graph can grow
independently of the geometric detail used for each street.

This tool expects a Geofabrik South Korea OpenStreetMap PBF. All lengths in this
file are metres in the district's rotated EPSG:5186 frame.
"""
from collections import defaultdict, deque
from dataclasses import dataclass
from itertools import pairwise
from math import dist

import osmium

from corridor import OUT, local, vec
from seoul_data import PROJECTION, SOURCE
from region import CENTRELINES, CLOSED_EDGES, DRIVE, GEOGRAPHIC, SPINE, inside


SOURCE_PATH = SOURCE / "korea.osm.pbf"
MINOR = {"residential", "service", "unclassified", "living_street", "tertiary"}
MAJOR = {"primary", "primary_link", "secondary"}
BANNED = {"no", "private", "agricultural", "delivery", "customers", "emergency"}


@dataclass(frozen=True)
class Coverage:
    bounds: tuple = DRIVE
    geographic: tuple = GEOGRAPHIC
    major: frozenset = frozenset(MAJOR)
    allow_levels: bool = False


DISTRICT = Coverage()


def permitted(tags, area=DISTRICT):
    road = tags.get("highway")

    if road not in MINOR and road not in area.major:
        return False

    if tags.get("area") == "yes" or tags.get("service") in ("parking_aisle", "driveway"):
        return False

    if not area.allow_levels and (tags.get("tunnel") == "yes" or tags.get("bridge") == "yes"):
        return False

    for key in ("access", "vehicle", "motor_vehicle", "motorcar"):
        if tags.get(key) in BANNED:
            return False

    return True


def contains(point, area=DISTRICT):
    return inside(area.bounds, *point)


def extract(source=SOURCE_PATH, area=DISTRICT):
    ways = []
    stream = (
        osmium.FileProcessor(str(source))
        .with_locations()
        .with_filter(osmium.filter.EntityFilter(osmium.osm.WAY))
        .with_filter(osmium.filter.KeyFilter("highway"))
    )

    for way in stream:
        if len(way.nodes) < 2:
            continue

        first = way.nodes[0]

        if not first.location.valid():
            continue

        if not inside(area.geographic, first.lon, first.lat):
            continue

        if not permitted(way.tags, area) or not all(n.location.valid() for n in way.nodes):
            continue

        points = [local(PROJECTION.transform(n.lon, n.lat)) for n in way.nodes]

        if any(contains(point, area) for point in points):
            ways.append({
                "id": way.id,
                "tags": dict(way.tags),
                "nodes": [node.ref for node in way.nodes],
                "p": points,
            })

    ids = {way["id"] for way in ways}
    relations = []
    stream = (
        osmium.FileProcessor(str(source), osmium.osm.RELATION)
        .with_filter(osmium.filter.KeyFilter("restriction"))
    )

    for relation in stream:
        if any(member.type == "w" and member.ref in ids for member in relation.members):
            relations.append({
                "id": relation.id,
                "tags": dict(relation.tags),
                "members": [(m.type, m.ref, m.role) for m in relation.members],
            })

    return ways, relations


@dataclass(frozen=True, slots=True)
class Edge:
    way: int
    tail: int
    head: int
    index: int

    def back(self):
        return Edge(self.way, self.head, self.tail, self.index)


def name_of(tags):
    return tags.get("name:ko") or tags.get("name") or "이면도로"


def is_oneway(tags):
    value = tags.get("oneway")

    if value is not None:
        return value in ("yes", "1", "true", "-1")

    return tags.get("highway") == "motorway" or tags.get("junction") == "roundabout"


def collect(ways, area=DISTRICT):
    nodes = {}
    links = []
    records = {}

    for way in ways:
        if not permitted(way["tags"], area):
            continue

        tags = way["tags"]
        node_ids = way["nodes"]

        if tags.get("highway") == "service" and name_of(tags) == "이면도로" and way["id"] != 914413362:
            continue

        records[way["id"]] = way
        nodes.update(zip(node_ids, way["p"]))

        for i, (a, b) in enumerate(pairwise(node_ids)):
            if not contains(nodes[a], area) or not contains(nodes[b], area) or dist(nodes[a], nodes[b]) < .05:
                continue

            if frozenset((a, b)) in CLOSED_EDGES:
                continue

            direction = Edge(way["id"], a, b, i)

            if tags.get("oneway") == "-1":
                direction = direction.back()

            links.append(direction)

            if not is_oneway(tags):
                links.append(direction.back())

    return nodes, links, records


def constraints(relations):
    bans = defaultdict(list)

    for relation in relations:
        rule = relation["tags"]["restriction"]
        members = {role: (kind, number) for kind, number, role in relation["members"] if role}

        if set(members) != {"from", "via", "to"} or members["via"][0] != "n":
            continue

        source = members["from"][1]
        via = members["via"][1]
        target = members["to"][1]

        if rule == "no_u_turn" and target == source:
            continue

        bans[(source, via)].append((target, rule.startswith("only_")))

    return bans


def reachable(origin, neighbors):
    known = {origin}
    queue = deque([origin])

    while queue:
        key = queue.popleft()

        for destination in neighbors[key]:
            if destination not in known:
                queue.append(destination)
                known.add(destination)

    return known


def connected(links, constraints_by_node):
    # A state is an arriving directed edge. Keeping only node connectivity would
    # let a route reverse in a dead end or make a prohibited turn.
    start = next(edge for edge in links if edge.way == SPINE)
    entries = defaultdict(list)
    forward = defaultdict(list)
    reverse = defaultdict(list)

    for edge in links:
        entries[edge.tail].append(edge)

    for edge in links:
        rules = constraints_by_node.get((edge.way, edge.head), [])

        for following in entries[edge.head]:
            if following.head == edge.tail:
                continue

            if any((following.way == other) != only for other, only in rules):
                continue

            forward[edge].append(following)
            reverse[following].append(edge)

    live = reachable(start, forward) & reachable(start, reverse)
    kept = [edge for edge in links if edge in live]
    transfers = {edge: [other for other in forward[edge] if other in live] for edge in kept}

    if len(live) < 2 or not all(transfers.values()):
        raise ValueError("The arterial spine has no viable round trip")

    return kept, transfers


def align_road_centres(nodes, records):
    for way, (axis, positions) in CENTRELINES.items():
        if way not in records:
            continue

        for key in records[way]["nodes"]:
            station = nodes[key][axis]

            for (a, start), (b, end) in pairwise(positions):
                if a <= station <= b:
                    value = start + (end - start) * (station - a) / (b - a)
                    nodes[key] = (station, value) if axis == 0 else (value, station)

                    break


def topology(ways, relations, area=DISTRICT):
    nodes, all_links, records = collect(ways, area)
    align_road_centres(nodes, records)
    rules = constraints(relations)
    live, transfers = connected(all_links, rules)

    return nodes, live, records, transfers

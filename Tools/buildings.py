"""Extract just the Teheran-ro neighbourhood from the Geofabrik OpenStreetMap snapshot."""
import json
import re
from collections import Counter

import osmium
from shapely import Point, Polygon

from building_register import attach
from corridor import GEOMETRY, local, streets, vec
from region import GEOGRAPHIC, inside
from seoul_data import PROJECTION, SOURCE
from surface_index import SurfaceIndex
from tenants import attach as attach_trades
from wayfinding import assign_exits
from setbacks import facades


RAW = SOURCE / "korea.osm.pbf"


def in_district(lon, lat):
    return inside(GEOGRAPHIC, lon, lat)


def numeric(value):
    result = re.search(r"\d+(?:\.\d+)?", value or "")

    return float(result[0]) if result else 0


def parse_building(way, street):
    first = way.nodes[0]

    if not first.location.valid() or not in_district(first.lon, first.lat):
        return None

    vertices = [local(PROJECTION.transform(v.lon, v.lat)) for v in way.nodes if v.location.valid()]

    if len(vertices) < 4:
        return None

    poly = Polygon(vertices).buffer(0).simplify(.37, preserve_topology=True)

    if poly.geom_type != "Polygon" or poly.area < 26:
        return None

    distance = street.distance(poly)

    if distance > 325:
        return None

    if distance == 0 and street.intersection(poly).area > .08 * poly.area:
        return None

    tags = way.tags
    levels = numeric(tags.get("building:levels"))
    height = numeric(tags.get("height")) or numeric(tags.get("building:height"))
    name = tags.get("name:ko") or tags.get("name") or ""

    return {
        "id": way.id,
        "name": name,
        "use": tags.get("building", ""),
        "levels": levels,
        "height": height,
        "p": [vec(p) for p in list(poly.exterior.coords)[:-1]],
        "near": round(distance, 1),
        "area": round(poly.area),
    }


def read_footprints(street):
    buildings = []
    index = SurfaceIndex(street)
    ways = (
        osmium.FileProcessor(str(RAW))
        .with_locations()
        .with_filter(osmium.filter.EntityFilter(osmium.osm.WAY))
        .with_filter(osmium.filter.KeyFilter("building"))
    )

    for way in ways:
        if len(way.nodes) < 4 or not way.is_closed() or way.tags["building"] in ("no", "roof"):
            continue

        feature = parse_building(way, index)

        if feature:
            buildings.append(feature)

    return buildings


def read_landmarks(street):
    markers = []
    index = SurfaceIndex(street)
    nodes = (
        osmium.FileProcessor(str(RAW), osmium.osm.NODE)
        .with_filter(osmium.filter.KeyFilter("highway", "railway", "natural"))
    )

    for node in nodes:
        if not in_district(node.lon, node.lat):
            continue

        kind = node.tags.get("railway") or node.tags.get("highway") or node.tags.get("natural")

        if kind not in ("subway_entrance", "bus_stop", "tree"):
            continue

        pos = local(PROJECTION.transform(node.lon, node.lat))

        if index.distance(Point(pos)) > 16:
            continue

        markers.append({
            "id": node.id,
            "name": node.tags.get("name") or node.tags.get("ref") or "",
            "kind": kind,
            **vec(pos),
        })

    return markers


def main():
    street, _, _ = streets()
    buildings = read_footprints(street)
    attach(buildings)
    attach_trades(buildings)
    facades(buildings, street)
    markers = read_landmarks(street)
    assign_exits(markers)
    payload = {"buildings": buildings, "points": markers}
    path = GEOMETRY / "City.json"

    path.write_text(json.dumps(payload, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    print("Buildings", len(buildings), "POI", Counter(o["kind"] for o in markers))

    for near in (18, 60, 325):
        items = [b for b in buildings if b["near"] < near]
        known = [b for b in items if b["height"] or b["levels"]]

        print("Distance", near, "total", len(items), "with height or storeys", len(known))


if __name__ == "__main__":
    main()

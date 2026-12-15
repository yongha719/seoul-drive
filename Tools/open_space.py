"""Street-level green spaces and the perimeter of Seonjeongneung.

Area relations may have multiple outer rings and holes. Export only derived
district geometry, no OSM address, access or other unrelated tags.
"""
import json

import numpy as np
import osmium
import shapely as sh

from corridor import GEOMETRY, local, streets, vec
from region import GEOGRAPHIC, RELIEF, inside
from seoul_data import PROJECTION, SOURCE


ROYAL_TOMBS = 5493161
DATA = GEOMETRY / "Parks.json"
OUTER = sh.box(*RELIEF)


def vertices(nodes):
    return [local(PROJECTION.transform(v.lon, v.lat)) for v in nodes]


def landplots(path):
    features = (
        osmium.FileProcessor(str(path))
        .with_areas()
        .with_filter(osmium.filter.EntityFilter(osmium.osm.AREA))
        .with_filter(osmium.filter.KeyFilter("leisure", "natural", "landuse"))
    )

    for area in features:
        tags = area.tags
        forest = tags.get("natural") == "wood" or tags.get("landuse") == "forest"
        public = tags.get("leisure") in {"park", "garden"}
        lawn = tags.get("natural") == "grassland" or tags.get("landuse") == "grass"

        if not (public or forest or lawn):
            continue

        for outer in area.outer_rings():
            first = outer[0]

            if not inside(GEOGRAPHIC, first.lon, first.lat):
                continue

            shell = vertices(outer)

            if not any(inside(RELIEF, *pair) for pair in shell):
                continue

            holes = [vertices(ring) for ring in area.inner_rings(outer)]
            shape = sh.Polygon(shell, holes).buffer(0).intersection(OUTER)

            if shape.area > 20:
                key = -area.orig_id() if area.from_way() else area.orig_id()

                yield key, shape, forest, lawn


def courtyards():
    buildings = json.loads((GEOMETRY / "City.json").read_bytes())["buildings"]

    return [
        sh.Polygon([(v["x"], v["z"]) for v in b["p"]]).buffer(0)
        for b in buildings
    ]


def grove(green, woods, lawn, houses):
    # The woodland boundary is observed. The individual tree locations
    # inside it are a seeded stand, not surveyed Seoul street trees.
    seed = np.random.default_rng(5493166)
    pitch = 8.6
    low, bottom, high, top = RELIEF
    x, z = np.mgrid[low:high:pitch, bottom:top:pitch]
    points = np.column_stack((x.ravel(), z.ravel()))
    points += seed.uniform(-2.74, 2.74, points.shape)
    cover = green.buffer(-2.5).difference(lawn)

    sh.prepare(cover)
    sh.prepare(woods)

    points = points[sh.contains_xy(cover, *points.T)]
    wooded = sh.contains_xy(woods, *points.T)
    points = points[wooded | (seed.random(len(wooded)) < .44)]
    nearby = sh.STRtree(houses).query(sh.points(points), predicate="dwithin", distance=2.1)
    clear = np.ones(len(points), dtype=bool)

    clear[nearby[0]] = False

    for x, z in points[clear]:
        kind = int(seed.choice([0, 2, 3, 4], p=[.24, .27, .27, .22]))
        height = round(float(seed.uniform(.81, 1.42)), 3)

        yield {**vec((x, z)), "type": kind, "scale": height}

def perimeter(royal, road):
    # The OSM service way 682451602 and footpath 468698512 meet the site
    # boundary at these two entrances. Leave both open. Where the estimated
    # pavement is wider, step the enclosure back behind the public footpath.
    entrances = sh.union_all([
        sh.Point(-315.42, 2000.43).buffer(8.4),
        sh.Point(-151.31, 2368.10).buffer(3.7),
    ])
    shape = royal.difference(road.buffer(5.28, quad_segs=3))
    boundary = shape.boundary.intersection(royal.boundary.buffer(14))
    lines = sh.line_merge(boundary.difference(entrances))

    for line in sh.get_parts(lines):
        if line.length >= 3:
            path = line.simplify(.17).segmentize(2.8)

            yield {"p": [vec(point) for point in path.coords]}


def read_green():
    payload = json.loads(DATA.read_bytes())

    return sh.from_geojson(json.dumps(payload["grass"]))


def main():
    sites = list(landplots(SOURCE / "korea.osm.pbf"))
    grass = sh.union_all([p for _, p, _, _ in sites])
    wood = sh.union_all([p for _, p, forest, _ in sites if forest])
    lawn = sh.union_all([p for _, p, _, open_area in sites if open_area])
    royal = next(p for key, p, _, _ in sites if key == ROYAL_TOMBS)
    source, medians, _ = streets()
    paved = source.union(medians).intersection(grass.envelope.buffer(24))
    clear = paved.buffer(5.28, quad_segs=3)
    green = grass.difference(clear)
    belt = list(perimeter(royal, paved.intersection(royal.envelope.buffer(26))))
    trees = list(grove(green, wood, lawn, courtyards()))
    payload = {
        "grass": json.loads(sh.to_geojson(green)),
        "walls": belt,
        "trees": trees,
    }

    DATA.write_text(json.dumps(payload, separators=(",", ":")), encoding="utf-8")
    print("Green spaces", len(sites), "metres²", round(green.area), "trees", len(trees))
    print("Royal tombs", round(royal.area), "m²", "perimeter sections", len(belt))


if __name__ == "__main__":
    main()

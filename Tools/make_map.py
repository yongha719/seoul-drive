"""Bake geometry, layers and a compact off-road test for the standalone Unity player."""
import json
import math
import struct
from pathlib import Path

import numpy as np
import shapely
from shapely import LineString, Point, Polygon, box
from shapely.affinity import rotate

from corridor import (
    ANGLE, GEOMETRY, OUT, ROOT, elevation, facility_layers, height_samples, local,
    perpendicular_stripes, profiles, streets, vec,
)
from crossing_islands import LINKS, through_crossings
from terrain import extend, roadbed
from street_grades import LocalGrades
from open_space import read_green
from region import HEIGHT_GRID, RELIEF
from surface_index import split, SurfaceIndex


def features_in(geometry, cls):
    if isinstance(geometry, cls) and not geometry.is_empty:
        yield geometry
    elif hasattr(geometry, "geoms"):
        for item in geometry.geoms:
            yield from features_in(item, cls)


def interpolate(query, samples):
    # Monotone cubic Hermite. Keep local extrema at the surveyed height.
    distances, values = np.array(samples, dtype=float).T
    slopes = np.diff(values) / np.diff(distances)
    tangent = np.zeros_like(values)
    tangent[0] = slopes[0]
    tangent[-1] = slopes[-1]

    for i in range(1, len(values) - 1):
        left, right = slopes[i - 1:i + 1]

        if left * right > 0:
            tangent[i] = 2 * left * right / (left + right)

    i = np.clip(np.searchsorted(distances, query) - 1, 0, len(distances) - 2)
    length = distances[i + 1] - distances[i]
    u = np.clip((query - distances[i]) / length, 0, 1)
    slope_in = u * (1 - u) ** 2
    slope_out = (u - 1) * u ** 2
    mix = u * u * (3 - 2 * u)

    return (
        values[i] * (1 - mix)
        + values[i + 1] * mix
        + length * (tangent[i] * slope_in + tangent[i + 1] * slope_out)
    )


def blend(value):
    value = np.clip(value, 0, 1)

    return value * value * (3 - 2 * value)


def topography(samples, x, z):
    tracks = {k: [(p["d"], p["h"]) for p in v] for k, v in samples.items()}
    main = tracks["main"]
    west = [(0, interpolate(1430, main)), *tracks["west"]]
    east = [(0, interpolate(2019, main)), *tracks["east"], (471, 23.6)]
    south = [*tracks["south"], (2019, 23.6)]
    cross = blend((z - 1447) / (2002 - 1447))
    across = blend((x - 18) / (472 - 18))

    # Fit all four streets. The correction vanishes at both ends of either connector.
    base = (1 - across) * interpolate(z, main) + across * interpolate(z, south)
    west_delta = interpolate(x, west) - ((1 - across) * west[0][1] + across * west[-1][1])
    east_delta = interpolate(x, east) - ((1 - across) * east[0][1] + across * east[-1][1])
    attenuation = blend((z - 1060) / 345) * (1 - blend((z - 2040) / 360))

    return interpolate(z, main) + attenuation * (
        base - interpolate(z, main) + (1 - cross) * west_delta + cross * east_delta
    )


def restricted_paint(layers, asphalt, primary):
    paint = []
    near = SurfaceIndex(asphalt.buffer(.5))

    for feature in layers["paint"]:
        kind = feature["k"]

        if kind in (0, 2, 11, 13, 14, 16, 18) or len(feature["p"]) < 2:
            continue

        path = LineString(feature["p"])

        if not near.intersects(path) or primary.distance(path) > 86:
            continue

        for piece in features_in(near.intersection(path), LineString):
            if piece.length < .6:
                continue

            paint.append({**feature, "p": [vec(p) for p in piece.coords]})

    return paint


def markers(layers, asphalt, primary):
    points = []

    for layer in ("text", "arrow", "diamond", "arm", "junction", "sign"):
        for feature in layers[layer]:
            xz = feature["p"][0]
            pos = Point(xz)

            if primary.distance(pos) > 56:
                continue

            if layer in ("text", "arrow", "diamond") and asphalt.distance(pos) > .4:
                continue

            if layer == "arm" and feature["k"] not in (2, 3, 7, 22):
                continue

            if layer in ("arm", "sign") and asphalt.distance(pos) > 6:
                continue

            if layer == "text" and (not feature["name"] or len(feature["name"]) > 7):
                continue

            points.append({
                **feature,
                "layer": layer,
                "angle": round((math.degrees(ANGLE) - feature.get("d", 0)) % 360, 2),
                "p": [vec(p) for p in feature["p"]],
            })

    return points


def bake_bands(layers, asphalt):
    shapes = []
    walks = []

    for feature in through_crossings(layers["crosswalk"]):
        polygon = Polygon(feature["p"]).buffer(0)

        if polygon.area < 4 or not asphalt.intersects(polygon):
            continue

        clipped = asphalt.intersection(polygon)

        if clipped.area < polygon.area * .5:
            continue

        for poly in features_in(clipped, Polygon):
            if poly.area < 9:
                continue

            if feature["id"] in ("06-0000031290", "06-0000031293"):
                left, low, right, high = poly.bounds
                middle = .5 * (low + high)
                forward = box(left, low, right, middle - .14)
                reverse = box(left, middle + .14, right, high)

                shapes.extend(perpendicular_stripes(poly.intersection(forward)))
                shapes.extend(perpendicular_stripes(poly.intersection(reverse)))
            else:
                shapes.extend(perpendicular_stripes(poly))

            rect = list(poly.minimum_rotated_rectangle.exterior.coords)
            a, b, c, d = np.array(rect[:4])
            first, last = (a + d) / 2, (b + c) / 2

            if np.linalg.norm(b - a) < np.linalg.norm(c - b):
                first, last = (a + b) / 2, (d + c) / 2

            width = min(np.linalg.norm(b - a), np.linalg.norm(c - b))

            walks.append({
                "a": vec(first),
                "b": vec(last),
                "id": feature["id"],
                "width": round(float(width), 3),
            })

    return shapes, walks


def triangles(areas):
    if not len(areas):
        return np.empty((0, 2), np.float32)

    pieces = shapely.get_parts(shapely.constrained_delaunay_triangles(areas))
    pieces = pieces[shapely.area(pieces) > .00004]
    oriented = shapely.orient_polygons(pieces, exterior_cw=True)

    return shapely.get_coordinates(oriented).reshape(-1, 4, 2)[:, :3, :].reshape(-1, 2).astype("<f4")


def subdivide(polygon, grid):
    groups = []

    for patch in split(polygon, 192):
        if grid > 4:
            # Keep the same four-metre vertices as the pavement along every
            # boundary. Coarser triangles in courtyards can then meet a steep
            # footway without leaving a gap on the hillside.
            fragments = shapely.get_parts(grid_cuts(patch, 4))
            patch = shapely.coverage_union_all(fragments[shapely.area(fragments) > 0])

        groups.append(triangles(grid_cuts(patch, grid)))

    return np.concatenate(groups) if groups else np.empty((0, 2), dtype="<f4")


def grid_cuts(polygon, grid):
    # Subdivide to follow the hills, including the crests at Yeoksam and Gaenari.
    x0, z0, x1, z1 = polygon.bounds
    x, z = np.meshgrid(
        np.arange(math.floor(x0 / grid) * grid, x1, grid),
        np.arange(math.floor(z0 / grid) * grid, z1, grid),
    )
    cells = shapely.box(x.ravel(), z.ravel(), x.ravel() + grid, z.ravel() + grid)
    shapely.prepare(polygon)
    cells = cells[shapely.intersects(polygon, cells)]
    interior = shapely.contains(polygon, cells)
    cells[~interior] = shapely.intersection(cells[~interior], polygon)

    return cells


def crossing_ranges(geometry, step=.25):
    x0, z0, x1, z1 = geometry.bounds
    begin = math.floor(z0)
    levels = np.arange(begin, z1 + step, step)
    endpoints = np.array([
        [[x0 - 1, z], [x1 + 1, z]]
        for z in levels
    ])
    # Change the clipping polygon every 48 m. Every line still spans all
    # carriageways so there are no artificial boundaries on the player axis.
    lines = shapely.linestrings(endpoints)
    segments = np.full(len(levels), shapely.LineString(), dtype=object)

    for strip in split(geometry, size=48, dimensions=(1,)):
        lower, upper = strip.bounds[1::2]
        selected = (levels >= lower) & (levels < upper)
        segments[selected] = shapely.intersection(lines[selected], strip)
    intervals = []

    for segment in segments:
        limits = []

        for part in features_in(segment, LineString):
            limits.extend([part.bounds[0], part.bounds[2]])

        intervals.append(np.array(sorted(limits), dtype="<f4"))

    return begin, step, intervals


def height_grid(samples):
    x0, z0, x1, z1 = HEIGHT_GRID
    xs = np.arange(x0, x1 + 1, 4)
    zs = np.arange(z0, z1 + 1, 4)
    values = topography(samples, xs[None, :], zs[:, None])
    values = extend(values, height_samples(), xs, zs, blend)
    roads = json.loads((OUT / "Neighborhood.json").read_text(encoding="utf-8"))["roads"]
    local_grades = LocalGrades(roads, xs, zs)
    values = roadbed(values, xs, zs, profiles(), local_grades)

    return xs, zs, values.astype("<f4")


def save_surface(road, median, bands, samples):
    edges = road.buffer(.29, quad_segs=3).difference(road)
    grass = median.buffer(-.29, quad_segs=3)
    green = read_green()
    perimeter = road.buffer(14, quad_segs=4)
    paving = perimeter.difference(road.buffer(.29, quad_segs=3)).difference(grass).difference(green)
    lots = box(*RELIEF).difference(perimeter).difference(green)
    regions = [
        subdivide(road, 4),
        subdivide(paving, 4),
        np.concatenate((subdivide(grass, 4), subdivide(green, 8))),
        subdivide(edges, 4),
        triangles(bands),
        subdivide(lots, 16),
    ]
    xs, zs, heights = height_grid(samples)
    begin, step, limits = crossing_ranges(road)
    boundary = [np.array(path.coords, dtype="<f4") for path in shapely.get_parts(road.boundary)]

    GEOMETRY.mkdir(parents=True, exist_ok=True)

    with (GEOMETRY / "Ground.bytes").open("wb") as stream:
        stream.write(b"SD03")
        stream.write(struct.pack("<5i", xs[0], zs[0], 4, len(xs), len(zs)))
        stream.write(heights.tobytes())
        stream.write(struct.pack("<ifi", begin, step, len(limits)))

        for row in limits:
            stream.write(struct.pack("<i", len(row)))
            stream.write(row.tobytes())

    with (GEOMETRY / "Topology.bytes").open("wb") as stream:
        stream.write(b"ST01")

        for groups in (regions, boundary):
            stream.write(struct.pack("<i", len(groups)))

            for group in groups:
                stream.write(struct.pack("<i", len(group)))
                stream.write(group.tobytes())

    print("Surfaces", [len(v) // 3 for v in regions], "curb paths", len(boundary))


def main():
    OUT.mkdir(exist_ok=True, parents=True)

    layers = facility_layers()
    asphalt, median, primary = streets()
    samples = elevation()
    trunk = SurfaceIndex(primary)
    paved = SurfaceIndex(asphalt)
    paint = restricted_paint(layers, asphalt, trunk)
    objects = markers(layers, paved, trunk)
    bands, walks = bake_bands(layers, paved)
    islands = []

    for zone in layers["island"]:
        poly = paved.intersection(Polygon(zone["p"]).buffer(0))

        for piece in features_in(poly, Polygon):
            if piece.area > 4:
                islands.append({"p": [vec(p) for p in piece.exterior.coords]})

    payload = {
        "paint": paint,
        "markers": objects,
        "walks": walks,
        "islands": islands,
        "pavedMedians": [
            {"first": rows[0][0], "last": rows[-1][0]}
            for rows in LINKS
        ],
    }

    GEOMETRY.mkdir(exist_ok=True, parents=True)
    (GEOMETRY / "Road.json").write_text(
        json.dumps(payload, ensure_ascii=False, separators=(",", ":")),
        encoding="utf-8",
    )
    (ROOT / "Docs/Elevation.json").write_text(json.dumps(samples, indent=2), encoding="utf-8")

    print("Facilities", {k: len(v) for k, v in payload.items()})
    save_surface(asphalt, median, bands, samples)


if __name__ == "__main__":
    main()

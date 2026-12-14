"""Bake geometry, layers and a compact off-road test for the standalone Unity player."""
import json
import math
import struct
from pathlib import Path

import numpy as np
import shapely
from shapely import LineString, Point, Polygon, box
from shapely.affinity import rotate

from corridor import ANGLE, OUT, ROOT, elevation, facility_layers, local, perpendicular_stripes, streets, vec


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
    near = asphalt.buffer(.5)
    shapely.prepare(near)

    for feature in layers["paint"]:
        kind = feature["k"]

        if kind in (0, 2, 11, 13, 14, 16, 18) or len(feature["p"]) < 2:
            continue

        path = LineString(feature["p"])

        if not near.intersects(path) or path.distance(primary) > 86:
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

            if pos.distance(primary) > 56:
                continue

            if layer in ("text", "arrow", "diamond") and pos.distance(asphalt) > .4:
                continue

            if layer == "arm" and feature["k"] not in (2, 3, 7, 22):
                continue

            if layer in ("arm", "sign") and pos.distance(asphalt) > 6:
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

    for feature in layers["crosswalk"]:
        polygon = Polygon(feature["p"]).buffer(0)

        if polygon.area < 4 or not asphalt.intersects(polygon):
            continue

        clipped = asphalt.intersection(polygon)

        if clipped.area < polygon.area * .5:
            continue

        for poly in features_in(clipped, Polygon):
            if poly.area < 9:
                continue

            shapes.extend(perpendicular_stripes(poly))

            rect = list(poly.minimum_rotated_rectangle.exterior.coords)
            a, b, c, d = np.array(rect[:4])
            first, last = (a + d) / 2, (b + c) / 2

            if np.linalg.norm(b - a) < np.linalg.norm(c - b):
                first, last = (a + b) / 2, (d + c) / 2

            walks.append({"a": vec(first), "b": vec(last), "id": feature["id"]})

    return shapes, walks


def triangles(areas):
    if not len(areas):
        return np.empty((0, 2), np.float32)

    pieces = shapely.get_parts(shapely.constrained_delaunay_triangles(areas))
    pieces = pieces[shapely.area(pieces) > .00004]
    oriented = shapely.orient_polygons(pieces, exterior_cw=True)

    return shapely.get_coordinates(oriented).reshape(-1, 4, 2)[:, :3, :].reshape(-1, 2).astype("<f4")


def subdivide(polygon, grid):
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

    return triangles(cells)


def crossing_ranges(geometry, step=.25):
    x0, z0, x1, z1 = geometry.bounds
    begin = math.floor(z0)
    levels = np.arange(begin, z1 + step, step)
    endpoints = np.array([
        [[x0 - 1, z], [x1 + 1, z]]
        for z in levels
    ])
    segments = shapely.intersection(shapely.linestrings(endpoints), geometry)
    intervals = []

    for segment in segments:
        limits = []

        for part in features_in(segment, LineString):
            limits.extend([part.bounds[0], part.bounds[2]])

        intervals.append(np.array(sorted(limits), dtype="<f4"))

    return begin, step, intervals


def height_grid(samples):
    xs = np.arange(-400, 961, 4)
    zs = np.arange(-480, 3801, 4)
    values = topography(samples, xs[None, :], zs[:, None])

    return xs, zs, values.astype("<f4")


def save_surface(road, median, bands, samples):
    edges = road.buffer(.29, quad_segs=3).difference(road)
    grass = median.buffer(-.29, quad_segs=3)
    paving = road.buffer(14, quad_segs=4).difference(road.buffer(.29, quad_segs=3)).difference(grass)
    regions = [
        subdivide(road, 4),
        subdivide(paving, 4),
        subdivide(grass, 4),
        subdivide(edges, 4),
        triangles(bands),
    ]
    xs, zs, heights = height_grid(samples)
    begin, step, limits = crossing_ranges(road)
    boundary = [np.array(path.coords, dtype="<f4") for path in shapely.get_parts(road.boundary)]

    with (OUT / "Ground.bytes").open("wb") as stream:
        stream.write(b"SD02")
        stream.write(struct.pack("<5i", xs[0], zs[0], 4, len(xs), len(zs)))
        stream.write(heights.tobytes())
        stream.write(struct.pack("<ifi", begin, step, len(limits)))

        for row in limits:
            stream.write(struct.pack("<i", len(row)))
            stream.write(row.tobytes())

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
    paint = restricted_paint(layers, asphalt, primary)
    objects = markers(layers, asphalt, primary)
    bands, walks = bake_bands(layers, asphalt)
    islands = []

    for zone in layers["island"]:
        poly = Polygon(zone["p"]).buffer(0).intersection(asphalt)

        for piece in features_in(poly, Polygon):
            if piece.area > 4:
                islands.append({"p": [vec(p) for p in piece.exterior.coords]})

    payload = {
        "paint": paint,
        "markers": objects,
        "walks": walks,
        "islands": islands,
    }

    (OUT / "Road.json").write_text(
        json.dumps(payload, ensure_ascii=False, separators=(",", ":")),
        encoding="utf-8",
    )
    (ROOT / "Docs/Elevation.json").write_text(json.dumps(samples, indent=2), encoding="utf-8")

    print("Facilities", {k: len(v) for k, v in payload.items()})
    save_surface(asphalt, median, bands, samples)


if __name__ == "__main__":
    main()

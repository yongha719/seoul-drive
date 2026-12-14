"""All exported coordinates are metres. +Z follows Teheran-ro, +X points to its right."""
import io
import json
import math
import zipfile

import numpy as np
import shapefile
from pyproj import Transformer
from shapely import LineString, Point, Polygon, box, union_all

from seoul_data import ROOT, SOURCE

OUT = ROOT / "Assets/Resources/Route"
ORIGIN = (202447.37, 544280.35)
SEOLLEUNG = (204330.78, 545007.44)
ANGLE = math.atan2(SEOLLEUNG[1] - ORIGIN[1], SEOLLEUNG[0] - ORIGIN[0])
COS, SIN = math.cos(ANGLE), math.sin(ANGLE)


def local(pair):
    dx = pair[0] - ORIGIN[0]
    dy = pair[1] - ORIGIN[1]

    return (round(dx * SIN - dy * COS, 3), round(dx * COS + dy * SIN, 3))


def vec(pair):
    return {"x": round(pair[0], 3), "z": round(pair[1], 3)}


def facility_layers():
    layers = json.loads((SOURCE / "teheran-facilities.json").read_text(encoding="utf-8"))

    for features in layers.values():
        for feature in features:
            feature["p"] = [local(pair) for pair in feature["p"]]

    return layers


def height_samples():
    # Both releases carry the CRS in a .prj. Keep newer points first when the survey overlaps.
    samples = []

    for release in (2, 1):
        archive = zipfile.ZipFile(SOURCE / f"terrain-{release}.zip")
        stem = next(n[:-3] for n in archive.namelist() if n.endswith("N3P_F002.shp"))
        convert = Transformer.from_crs(archive.read(stem + "prj").decode(), 5186, always_xy=True)
        pieces = {ext: io.BytesIO(archive.read(stem + ext)) for ext in ("shp", "dbf", "shx")}
        points = shapefile.Reader(**pieces, encoding="cp949", encodingErrors="replace")

        for feature in points.iterShapeRecords(bbox=(201300, 443200, 206200, 446300)):
            x, z = local(convert.transform(*feature.shape.points[0]))
            height = round(feature.record["HEIGHT"], 3)

            if -500 < z < 3800 and -250 < x < 750:
                samples.append((x, z, height, release))

    return samples


def profile(samples, region, axis, nearby=37):
    chosen = []

    for sample in samples:
        if not region(*sample[:2]):
            continue

        distance = sample[axis]

        if all(abs(distance - other[axis]) > nearby for other in chosen):
            chosen.append(sample)

    chosen.sort(key=lambda point: point[axis])

    return [{"d": p[axis], "h": p[2]} for p in chosen]


def elevation():
    samples = height_samples()

    return {
        "main": profile(samples, lambda x, z: abs(x) < 16, 1),
        "west": profile(samples, lambda x, z: abs(z - 1430) < 12 and 25 < x < 510, 0),
        "east": profile(samples, lambda x, z: abs(z - 2019) < 12 and 25 < x < 450, 0),
        "south": profile(samples, lambda x, z: abs(x - 478) < 16 and 1300 < z < 1970, 1),
    }


# Left and right curb positions sampled from edge/parking paint and junction approaches.
# These are editorial estimates, not an official curb survey.
MAIN = [
    (-370, -16.8, 17), (-35, -16.5, 16), (49, -16.5, 16.9),
    (105, -16.4, 16.8), (170, -16.4, 16.7), (274, -16.2, 16.5),
    (414, -16.1, 16.6), (666, -16.0, 16.9), (704, -16.2, 19.1),
    (766, -18.3, 21.1), (796, -19.9, 22.2), (850, -19.6, 22.2),
    (923, -19.8, 20.5), (960, -19.4, 19.4), (1010, -16.1, 16.6),
    (1150, -16.0, 17.1), (1253, -15.9, 17.3), (1303, -19.5, 20.3),
    (1405, -19.6, 20.9), (1499, -19.7, 20.9), (1552, -19.2, 17.6),
    (1668, -15.2, 17.3), (1810, -15.1, 17.3), (1866, -19.7, 21.0),
    (2001, -19.9, 21.9), (2110, -19.9, 22.2), (2170, -19.1, 17.5),
    (2222, -15.5, 17.3), (2393, -15.3, 17.6), (2452, -15.1, 20.3),
    (2510, -15.2, 20.5), (2605, -15.1, 17.9), (2838, -15.6, 18.2),
    (2950, -16.1, 20.9), (3180, -16.1, 18.0),
]
SEOLLEUNG_RO = [
    (-225, 2006, 2032), (-50, 2005, 2031), (14, 2009, 2028),
    (53, 2012, 2028), (115, 2011.8, 2027.8), (196, 2010.9, 2027.7),
    (292, 2010.4, 2027.6), (420, 2009, 2026.5), (471, 2008.8, 2027),
    (515, 2005, 2026), (683, 2004, 2027),
]
EONJU = [
    (-210, 1414, 1445), (-44, 1411, 1447), (25, 1416, 1444.5),
    (78, 1417.2, 1444), (155, 1416.8, 1443), (257, 1416, 1442),
    (349, 1414.5, 1441.8), (425, 1410, 1444.5), (486, 1408, 1445),
    (537, 1407, 1446), (682, 1408, 1443),
]
YEOKSAM_RO = [
    (1180, 523.2, 538.5), (1250, 510.3, 525.0), (1310, 498.9, 513.5),
    (1330, 495.0, 509.8), (1356, 487.8, 505.1), (1390, 483.8, 498.8),
    (1430, 473, 495), (1515, 472.2, 492.2), (1605, 470.4, 490.1),
    (1664, 468.8, 489.7), (1733, 467.5, 488.8), (1811, 467.4, 487),
    (1860, 466.2, 486.2), (1903, 466.3, 483.9), (1950, 465.5, 482.8),
    (2017, 462, 482.3), (2240, 453, 477),
]
JINSEON = [
    (1914, 182.0, 191.6), (2001, 182.5, 192.0),
    (2050, 180.5, 190.3), (2150, 178.8, 190.5),
]
MEDIANS = [
    (103, 298, -2.17, 2.22), (349, 389, -1.79, 2.12),
    (427, 504, -1.72, 2.24), (559, 590, -1.93, 2.12),
    (605, 680, -1.86, 2.20), (696, 782, -1.58, 2.28),
    (827, 852, -1.53, 2.42), (900, 936, -1.70, 2.19),
    (1025, 1159, -1.65, 2.35), (1171, 1308, -1.53, 2.48),
    (1369, 1402, -1.51, 2.62), (1461, 1473, -1.03, 2.43),
    (1538, 1664, -1.13, 2.66), (1720, 1919, -1.02, 2.95),
    (1955, 1979, -0.89, 2.79), (2067, 2083, -1.01, 2.89),
    (2125, 2378, -1.06, 2.99), (2393, 2616, -0.94, 3.04),
    (2664, 2696, -0.86, 3.01), (2793, 2824, -0.85, 3.02),
    (2872, 2980, -0.94, 3.10), (3028, 3180, -0.73, 2.86),
]


def corridor(rows, horizontal=False):
    left = [(lo, d) for d, lo, hi in rows]
    right = [(hi, d) for d, lo, hi in rows]
    points = left + right[::-1]

    if horizontal:
        points = [(z, x) for x, z in points]

    return Polygon(points)


def streets():
    primary = union_all([
        corridor(MAIN),
        corridor(SEOLLEUNG_RO, True),
        corridor(EONJU, True),
        corridor(YEOKSAM_RO),
    ])
    # Partial side streets give a view down the crossroad and space for cross traffic.
    roads = [
        primary,
        box(-260, -24, 250, 16),
        box(-115, 312, 125, 330),
        box(-115, 477, 105, 490),
        box(-230, 856, 245, 895),
        box(-115, 1144, 100, 1156),
        box(-105, 1697, 121, 1709),
        box(-108, 2390, 114, 2405),
        box(-218, 2716, 230, 2764),
        box(90, 2242, 105, 2450),
        corridor(JINSEON),
        box(136, 1370, 150, 1532),
        box(254, 1330, 267, 1557),
        box(335, 793, 348, 995),
        box(370, 1653, 575, 1667),
        box(354, 1836, 581, 1851),
    ]
    medians = union_all([
        box(a, start, b, end).buffer(-1.35).buffer(1.35, quad_segs=5)
        for start, end, a, b in MEDIANS
    ])
    street = union_all(roads).buffer(6.2, quad_segs=6).buffer(-6.2, quad_segs=6)
    asphalt = street.difference(medians).simplify(0.02)

    return asphalt, medians, primary


def perpendicular_stripes(polygon, gap=0.82):
    rect = list(polygon.minimum_rotated_rectangle.exterior.coords)
    axes = np.diff(np.array(rect[:3]), axis=0)
    lengths = np.linalg.norm(axes, axis=1)
    index = int(np.argmax(lengths))
    long_axis = axes[index] / lengths[index]
    short_axis = axes[1 - index] / lengths[1 - index]
    midpoint = (np.array(rect[0]) + np.array(rect[2])) * .5
    half_length = lengths[index] * .5
    side = short_axis * lengths[1 - index]

    for offset in np.arange(-half_length + gap * .45, half_length, gap):
        start = midpoint + long_axis * offset
        band = LineString([start - side, start + side]).buffer(gap * .253, cap_style="flat")

        yield polygon.intersection(band)


def in_view(geom, primary, margin):
    return geom.distance(primary) < margin and geom.bounds[1] > -300 and geom.bounds[3] < 3130

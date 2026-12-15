"""All exported coordinates are metres. +Z follows Teheran-ro, +X points to its right."""
import csv
import io
import json
import math
import zipfile

import numpy as np
import shapefile
from pyproj import Transformer
from shapely import LineString, Point, Polygon, box, union_all

from seoul_data import ROOT, SOURCE
from crossing_islands import paved_links
from side_streets import SECTIONS
from region import HEIGHT_SOURCE, RELIEF, inside
from outer_streets import BONGEUNSA, COEX, DOGOK, GANGNAM, SEOUN, TEHERAN_8

OUT = ROOT / "Assets/Resources/Route"
GEOMETRY = ROOT / "Assets/Editor/GeometrySource"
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
    layers = json.loads((SOURCE / "central-facilities.json").read_text(encoding="utf-8"))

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

        for feature in points.iterShapeRecords(bbox=HEIGHT_SOURCE):
            x, z = local(convert.transform(*feature.shape.points[0]))
            height = round(feature.record["HEIGHT"], 3)

            if inside(RELIEF, x, z):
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
    (-550, -14.1, 15.6), (-377, -14.5, 15.3), (-296, -16.2, 16),
    (-218, -16.8, 19), (-139, -16.8, 19), (-35, -16.5, 16), (49, -16.5, 16.9),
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
    (2950, -16.1, 20.9), (2985, -21.7, 21.1), (3089, -25.1, 20.8),
    (3240, -25.8, 21.6),
]
SEOLLEUNG_RO = [
    (-955, 1813, 1847), (-761, 1813, 1841), (-684, 1810.2, 1831.3),
    (-630, 1810, 1830.9), (-594, 1810.9, 1833.7), (-562, 1817, 1840.6),
    (-532, 1830.5, 1850.8), (-501, 1844.1, 1864.7), (-446, 1876, 1898.2),
    (-375, 1918.3, 1940.8), (-314, 1955, 1979.2), (-265, 1984.4, 2006),
    (-230, 1999.2, 2021.8), (-191, 2008, 2030), (-50, 2005, 2031), (14, 2009, 2028),
    (53, 2012, 2028), (115, 2011.8, 2027.8), (196, 2010.9, 2027.7),
    (292, 2010.4, 2027.6), (420, 2009, 2026.5), (471, 2008.8, 2027),
    (515, 2005, 2026), (683, 2004, 2027), (757, 2004.3, 2025.2),
    (895, 2003.6, 2026), (988, 2001, 2026), (1152, 1997.5, 2031.1),
]
EONJU = [
    (-1061, 1216.4, 1248), (-918, 1252.8, 1290.4), (-797, 1293.9, 1330.8),
    (-708, 1320.6, 1354.5), (-623, 1346.2, 1380.1), (-514, 1378.3, 1410.9),
    (-450, 1398.4, 1433.5), (-395, 1413.1, 1447.1), (-355, 1419, 1452.3),
    (-273, 1419.1, 1450.9), (-210, 1414, 1448), (-44, 1411, 1447), (25, 1416, 1444.5),
    (78, 1417.2, 1444), (155, 1416.8, 1443), (257, 1416, 1442),
    (349, 1414.5, 1441.8), (425, 1410, 1444.5), (486, 1408, 1445),
    (537, 1407, 1446), (682, 1408, 1443), (768, 1407.2, 1440.2),
    (896, 1405.7, 1438.7), (1004, 1400.3, 1438.6), (1179, 1403.7, 1435.4),
]
YEOKSAM_RO = [
    (-518, 575.3, 591.3), (-346, 575.5, 593.8), (-268, 575.9, 594.5),
    (-144, 576.3, 593.5), (-44, 575.3, 594.1), (28, 576.8, 594.7),
    (126, 578.6, 594.1), (261, 579.2, 594.5), (325, 579, 595.4),
    (469, 580.1, 595.1), (592, 580.7, 595.8), (716, 580.6, 596.8), (770, 580.4, 597.0), (829, 580.3, 597.4),
    (872, 578.8, 597.9), (950, 566.3, 582.1),
    (1014, 553.1, 568.7), (1150, 528.4, 543.7),
    (1180, 523.2, 538.5), (1250, 510.3, 525.0), (1310, 498.9, 513.5),
    (1330, 495.0, 509.8), (1356, 487.8, 505.1), (1390, 483.8, 498.8),
    (1430, 473, 495), (1515, 472.2, 492.2), (1605, 470.4, 490.1),
    (1664, 468.8, 489.7), (1733, 467.5, 488.8), (1811, 467.4, 487),
    (1860, 466.2, 486.2), (1903, 466.3, 483.9), (1950, 465.5, 482.8),
    (2017, 462, 482.3), (2240, 453, 477),
    (2300, 454.8, 474.6), (2437, 451.4, 471.2), (2502, 451.8, 470.5),
    (2621, 448.5, 467.8), (2701, 446.3, 466.6), (2835, 441.8, 466.5),
    (2891, 444.3, 461.6), (3018, 442.4, 459.4), (3180, 439.2, 455.4),
]
NONHYEON = [
    (-1055, 878.1, 900.6), (-821, 873.8, 898.5), (-694, 873.9, 897.6),
    (-567, 872.8, 895.4), (-388, 870.7, 893.6), (-266, 868.7, 892.4),
    (-161, 866.2, 891.1), (-83, 859.5, 893.7), (0, 856.0, 895), (140, 856.0, 895),
    (235, 858.1, 890), (335, 859.2, 887.5), (460, 858.3, 886.2),
    (545, 856.8, 886.2), (625, 857.4, 886.2), (753, 857.8, 884.1), (891, 857, 882.4),
    (975, 855.3, 881), (1183, 853.6, 878.2),
]
SAMSUNG = [
    (-1028, 2695.3, 2719.7), (-882, 2701.6, 2725), (-790, 2703.8, 2728.5),
    (-707, 2707.2, 2732.6), (-582, 2712.8, 2736), (-474, 2715.3, 2739.5),
    (-301, 2721.9, 2745.9), (-191, 2723.7, 2750.8), (-96, 2723, 2757.6), (0, 2716, 2764), (160, 2723, 2770),
    (251, 2732, 2770), (375, 2739, 2776), (454, 2738, 2782),
    (620, 2745, 2785), (709, 2756.9, 2781.4),
    (848, 2761.9, 2785.9), (962, 2764.2, 2792.9), (1160, 2771, 2799),
]
JINSEON = [
    (1914, 182.0, 191.6), (2001, 182.5, 192.0),
    (2050, 180.5, 190.3), (2150, 178.8, 190.5),
]
MEDIANS = [
    (103, 298, -2.17, 2.22), (349, 389, -1.79, 2.12),
    (427, 504, -1.72, 2.24), (559, 590, -1.93, 2.12),
    (605, 680, -1.86, 2.20), (696, 782, -1.58, 2.28),
    (827, 852, -1.53, 2.42), (900, 932.4, -1.70, 2.19),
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


def local_roads():
    atlas = json.loads((OUT / "Neighborhood.json").read_text(encoding="utf-8"))
    sections = []

    for entry in atlas["roads"] + atlas.get("ramps", []):
        points = [(p["x"], p["z"]) for p in entry["p"]]
        line = LineString(points)
        sections.append(line.buffer(entry["width"] / 2, quad_segs=6))

    with (ROOT / "Tools/ParkingEdges.csv").open(encoding="utf-8", newline="") as source:
        for row in csv.DictReader(source):
            corners = [(float(row[k + "x"]), float(row[k + "z"])) for k in "abcd"]
            sections.append(Polygon(corners))

    return union_all(sections)


def profiles():
    return (
        (MAIN, False),
        (BONGEUNSA, False),
        (DOGOK, False),
        (GANGNAM, True),
        (SEOUN, True),
        (TEHERAN_8, True),
        (COEX, True),
        (SEOLLEUNG_RO, True),
        (EONJU, True),
        (YEOKSAM_RO, False),
        (NONHYEON, True),
        (SAMSUNG, True),
    )


# Keep the hand-drawn profiles as a reproducible prior for kerb_fit.
# Only load a correction for streets represented in the survey.
ARTERIALS = {
    "테헤란로": MAIN,
    "봉은사로": BONGEUNSA,
    "도곡로": DOGOK,
    "강남대로": GANGNAM,
    "서운로": SEOUN,
    "테헤란로8길": TEHERAN_8,
    "테헤란로87길": COEX,
    "선릉로": SEOLLEUNG_RO,
    "언주로": EONJU,
    "역삼로": YEOKSAM_RO,
    "논현로": NONHYEON,
    "삼성로": SAMSUNG,
}
BASELINES = {name: tuple(rows) for name, rows in ARTERIALS.items()}
KERBS = ROOT / "Tools/KerbSections.csv"


def read_kerbs(path):
    surveyed = {}

    with path.open(encoding="utf-8", newline="") as stream:
        for row in csv.DictReader(stream):
            records = surveyed.setdefault(row["road"], [])
            records.append((int(row["at"]), float(row["low"]), float(row["high"])))

    for road, rows in surveyed.items():
        first = BASELINES[road][0][0]
        last = BASELINES[road][-1][0]

        if not rows or rows[0][0] != first or rows[-1][0] != last:
            raise ValueError(f"Missing endpoints for {road}")

        ARTERIALS[road][:] = rows


if KERBS.exists():
    read_kerbs(KERBS)


# The raised islands sit between the kerb marks (7) and the rows of
# stopping cells (15). Keep the platforms paved, separate from the grass
# on the Teheran-ro median. Tips and gaps between marks are interpolated.
BUS_PLATFORMS = (
    ((-508, -9.24, -5.12), (-494, -9.72, -5.49), (-456, -9.93, -5.64), (-435, -9.72, -5.34)),
    ((-355, .14, 3.1), (-330, .02, 3.23), (-290, -.21, 3.52)),
    ((191, -13.23, -8.85), (271, -13.47, -8.51)),
    ((335, -3.71, -.92), (343, -3.5, -.99), (404, -3.65, -1.48)),
    ((679, -13.85, -10.64), (706, -14.0, -11.74), (743, -14.24, -11.69), (767, -14.4, -12.15)),
    ((779, -5.06, -2.44), (817, -5.38, -2.7), (863, -5.7, -3.0)),
)


def streets():
    primary = union_all([corridor(rows, across) for rows, across in profiles()])
    primary = primary.union(local_roads())

    approaches = [corridor(rows, axis == "X") for _, axis, rows in SECTIONS]
    roads = [primary, corridor(JINSEON), *approaches]
    medians = union_all([
        box(a, start, b, end).buffer(-1.35).buffer(1.35, quad_segs=5)
        for start, end, a, b in MEDIANS
    ])
    street = union_all(roads).buffer(6.2, quad_segs=6).buffer(-6.2, quad_segs=6)
    platforms = union_all([
        corridor(rows, True).buffer(-.78).buffer(.78, quad_segs=4)
        for rows in BUS_PLATFORMS
    ])
    platforms = platforms.union(paved_links(corridor))
    asphalt = street.difference(medians).difference(platforms).simplify(0.02)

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

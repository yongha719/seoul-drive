"""Build independent, bottom-up RGBA tiles for the dashboard and planning map.

The same directed links used for route finding control which streets are
highlighted. A tile can be read with two seeks regardless of district size.
"""
from collections import defaultdict
import hashlib
import json
import math
import struct
import zlib

import osmium
from PIL import Image, ImageDraw

from buildings import PROJECTION, RAW, in_district
from corridor import GEOMETRY, OUT, local
from region import DRIVE

TILE = 256
SCALES = (2.5, 1.25, .625, .3125)
PADDING = 235
WATERMARK = "#101e2b"
SAMPLE = 2
FILTER = 5


def cell(point, scale):
    size = TILE * scale

    return math.floor(point[0] / size), math.floor(point[1] / size)


def dimensions(bounds, scale):
    left, bottom, right, top = bounds
    x, y = cell((left - PADDING, bottom - PADDING), scale)
    u, v = cell((right + PADDING, top + PADDING), scale)

    return x, y, u - x + 1, v - y + 1


def road_links(atlas):
    seen = set()

    for link in atlas["arcs"]:
        road, a, b = link["road"], link["a"], link["b"]
        key = road, min(a, b), max(a, b)

        if key in seen:
            continue

        seen.add(key)

        # Keep the permitted direction, including OSM oneway=-1.
        yield road, a, b


def ring(points):
    return [(p["x"], p["z"]) for p in points]


class Scene:
    def __init__(self):
        self.shapes = []
        self.bins = defaultdict(list)

    def add(self, layer, points, colour, width=0, arrow=False):
        xs, ys = zip(*points)
        index = len(self.shapes)
        self.shapes.append((layer, points, colour, width, arrow))

        for level in SCALES:
            margin = FILTER * level + max(width, 7 * level)
            x0, y0 = cell((min(xs) - margin, min(ys) - margin), level)
            x1, y1 = cell((max(xs) + margin, max(ys) + margin), level)

            for y in range(y0, y1 + 1):
                for x in range(x0, x1 + 1):
                    self.bins[level, x, y].append(index)

    def park(self, rings):
        self.add(0, rings[0], "#164136")

        for hole in rings[1:]:
            self.add(1, hole, WATERMARK)

    def road(self, start, end, width, major, one_way):
        points = start, end
        layer = 6 if major else 4
        colour = "#42bfb2" if major else "#92afba"

        self.add(layer, points, colour, width, one_way)

    def render(self, x, y, scale, columns=1):
        unit = SAMPLE / scale
        offset_x = (FILTER - x * TILE) * SAMPLE
        offset_y = (FILTER - y * TILE) * SAMPLE
        size = TILE * columns + 2 * FILTER, TILE + 2 * FILTER
        canvas = Image.new("RGB", (size[0] * SAMPLE, size[1] * SAMPLE), WATERMARK)
        brush = ImageDraw.Draw(canvas)
        selected = set()
        paths = []

        for column in range(columns):
            selected.update(self.bins.get((scale, x + column, y), ()))

        # Quantize before subtracting the tile origin so adjacent tiles have
        # exactly the same end points and antialiasing along their shared edge.
        for index in sorted(selected):
            layer, points, colour, metres, arrow = self.shapes[index]
            coords = [(round(px * unit) + offset_x, round(py * unit) + offset_y) for px, py in points]

            if metres == 0:
                paths.append((layer, coords, colour, 0))
                continue

            if layer == 3:
                paths.append((layer, coords, colour, max(1, round(metres * unit))))
                continue

            minimum = 4.6 if layer == 6 else 2.1
            width = round(max(metres * unit, minimum * SAMPLE))
            paths.append((layer - 1, coords, "#0c1a25", width + 2 * SAMPLE))
            paths.append((layer, coords, colour, width))

            if arrow:
                self.arrows(paths, coords, scale, layer == 6)

        for layer, coords, colour, width in sorted(paths, key=lambda item: item[0]):
            if width == 0:
                brush.polygon(coords, colour)

                continue

            brush.line(coords, colour, width=width, joint="curve")

            if 3 < layer < 7:
                radius = (width - 1) // 2

                for u, v in coords:
                    brush.ellipse((u - radius, v - radius, u + radius, v + radius), colour)

        image = canvas.resize(size, Image.Resampling.LANCZOS)
        region = FILTER, FILTER, size[0] - FILTER, size[1] - FILTER

        return image.crop(region).convert("RGBA")

    @staticmethod
    def arrows(paths, coords, scale, major):
        if scale > 1.25 or (major and scale > .625):
            return

        a, b = coords
        length = math.dist(a, b)

        if length < 30 * SAMPLE:
            return

        dx = (b[0] - a[0]) / length
        dy = (b[1] - a[1]) / length
        count = max(1, round(length / (108 * SAMPLE)))
        distance = 6 * SAMPLE if scale >= .625 else 8 * SAMPLE

        for i in range(count):
            fraction = (i + .5) / count
            x = round(a[0] + fraction * (b[0] - a[0]))
            y = round(a[1] + fraction * (b[1] - a[1]))
            p = round(distance * dx)
            q = round(distance * dy)
            chevron = [(x - p + q, y - q - p), (x + p, y + q), (x - p - q, y - q + p)]

            paths.append((7, chevron, "#233642", 6 * SAMPLE))
            paths.append((8, chevron, "#ffdd8e", 3 * SAMPLE))


def background(scene):
    city = json.loads((GEOMETRY / "City.json").read_bytes())
    parks = json.loads((GEOMETRY / "Parks.json").read_bytes())

    for pieces in parks["grass"]["coordinates"]:
        scene.park(pieces)

    for block in city["buildings"]:
        colour = "#243b50" if block["area"] > 1000 else "#1c3042"
        scene.add(2, ring(block["p"]), colour)

    ways = (
        osmium.FileProcessor(str(RAW))
        .with_locations()
        .with_filter(osmium.filter.EntityFilter(osmium.osm.WAY))
        .with_filter(osmium.filter.KeyFilter("highway"))
    )

    for way in ways:
        if len(way.nodes) < 2:
            continue

        first = way.nodes[0]

        if not first.location.valid() or not in_district(first.lon, first.lat):
            continue

        road = way.tags.get("highway")
        major = road in ("primary", "secondary", "trunk", "motorway", "tertiary")

        if not major and road not in ("residential", "service", "unclassified", "living_street"):
            continue

        line = [local(PROJECTION.transform(n.lon, n.lat)) for n in way.nodes if n.location.valid()]

        if len(line) > 1:
            scene.add(3, line, "#344b5e" if major else "#263b4e", 10 if major else 4)


def foreground(scene, atlas):
    local_roads = json.loads((OUT / "Neighborhood.json").read_bytes())
    widths = {p["id"]: p["width"] for p in local_roads["roads"]}
    points = ring(atlas["points"])

    for index, a, b in road_links(atlas):
        street = atlas["roads"][index]
        width = widths.get(street["id"], 11 if street["name"] != "연결도로" else 6.4)

        scene.road(points[a], points[b], width, street["major"], street["oneWay"])


def write_book(file, scene, digest):
    file.write(struct.pack("<4sii4f", b"SDA1", TILE, len(SCALES), *DRIVE))
    file.write(digest)
    table = file.tell() + len(SCALES) * 28
    cells = []

    for scale in SCALES:
        x, y, width, height = dimensions(DRIVE, scale)

        file.write(struct.pack("<f4iq", scale, x, y, width, height, table))
        table += width * height * 16

        for v in range(y, y + height):
            for u in range(x, x + width):
                cells.append((u, v, scale))

    directory = file.tell()
    file.seek(table)
    offsets = []

    for x, y, scale in cells:
        image = scene.render(x, y, scale)
        codec = zlib.compressobj(level=5, wbits=-15)
        blob = codec.compress(image.tobytes()) + codec.flush()
        offsets.append((file.tell(), len(blob), zlib.crc32(blob)))

        file.write(blob)

    file.seek(directory)

    for record in offsets:
        file.write(struct.pack("<qII", *record))

    print(len(offsets), "chart tiles in", len(SCALES), "levels")


def main():
    source = (GEOMETRY / "District.json").read_bytes()
    scene = Scene()

    background(scene)
    foreground(scene, json.loads(source))

    target = GEOMETRY / "Chart.bytes"

    with target.with_suffix(".part").open("wb") as stream:
        write_book(stream, scene, hashlib.sha256(source).digest())

    target.with_suffix(".part").replace(target)
    print("Chart bytes", target.stat().st_size)


if __name__ == "__main__":
    main()

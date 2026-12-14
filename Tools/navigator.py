"""Bake a map texture with a 1 metre grid for the in-car navigation screen."""
import json

from PIL import Image, ImageDraw
import osmium

from buildings import PROJECTION, RAW, in_district
from corridor import OUT, local, streets

LEFT = -768
TOP = 3520
SIZE = (2048, 4096)


def xy(point):
    return round(point[0] - LEFT), round(TOP - point[1])


def neighborhood(draw):
    city = json.loads((OUT / "City.json").read_text(encoding="utf-8"))

    for block in city["buildings"]:
        ring = [xy((p["x"], p["z"])) for p in block["p"]]
        draw.polygon(ring, "#22374b" if block["area"] > 1000 else "#1c3040")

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

        coords = [xy(local(PROJECTION.transform(n.lon, n.lat))) for n in way.nodes if n.location.valid()]

        if len(coords) > 1:
            draw.line(coords, fill="#50647c" if major else "#2d4357", width=9 if major else 4)


def main():
    image = Image.new("RGB", SIZE, "#142331")
    draw = ImageDraw.Draw(image)
    road, median, _ = streets()

    neighborhood(draw)

    for shape, color in ((road, "#546779"), (median, "#236054")):
        for part in getattr(shape, "geoms", [shape]):
            draw.polygon([xy(p) for p in part.exterior.coords], color)

            for hole in part.interiors:
                draw.polygon([xy(p) for p in hole.coords], "#192d3b")

    for name, route in (
        ("Main", [(0, 100), (0, 2670)]),
        ("Circuit", [(9, 2015), (468, 2015), (480, 1432), (9, 1432), (9, 2015)]),
    ):
        chart = image.copy()
        brush = ImageDraw.Draw(chart)
        points = [xy(p) for p in route]

        brush.line(points, fill="#117a87", width=17, joint="curve")
        brush.line(points, fill="#48e4d4", width=7, joint="curve")

        for node in [321, 875, 1430, 2019, 2385]:
            x, y = xy((0, node))

            brush.ellipse([x - 8, y - 8, x + 8, y + 8], "#e3e7c0")

        chart.save(OUT / f"{name}.png")


if __name__ == "__main__":
    main()

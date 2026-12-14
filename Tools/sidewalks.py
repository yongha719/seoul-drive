"""Local walking paths outside the kerbs excluding building fronts and subway stairs."""
import json
import math

from shapely import LineString, Point, Polygon, get_parts, union_all
from shapely.ops import linemerge

from corridor import OUT, streets, vec


def pedestrian_space(city):
    blocks = []

    for building in city["buildings"]:
        if building["near"] > 11:
            continue

        polygon = Polygon([(point["x"], point["z"]) for point in building["p"]])
        blocks.append(polygon.buffer(1.3, quad_segs=2))

    for transit in city["points"]:
        radius = 9.2 if transit["kind"] == "subway_entrance" else 5
        blocks.append(Point(transit["x"], transit["z"]).buffer(radius))

    return union_all(blocks)


def main():
    street, median, district = streets()
    city = json.loads((OUT / "City.json").read_text(encoding="utf-8"))
    edge = street.union(median).buffer(3.9, quad_segs=8).boundary
    pavement = edge.intersection(district.buffer(39))
    route = pavement.difference(pedestrian_space(city))
    paths = []
    total = 0

    for part in get_parts(linemerge(route)):
        if not isinstance(part, LineString) or part.length < 18:
            continue

        steps = math.ceil(part.length / 1.45)
        pitch = part.length / steps
        samples = [vec(part.interpolate(i * pitch).coords[0]) for i in range(steps + 1)]

        paths.append({"p": samples, "step": round(pitch, 5)})
        total += part.length

    destination = OUT / "Walkways.json"
    destination.write_text(json.dumps({"paths": paths}, separators=(",", ":")), encoding="utf-8")
    print(len(paths), "sidewalks", round(total), "m")


if __name__ == "__main__":
    main()

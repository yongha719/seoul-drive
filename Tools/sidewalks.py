"""Local walking paths outside the kerbs excluding building fronts and subway stairs."""
import json
import math

from shapely import LineString, Point, Polygon, get_parts, union_all
from shapely.ops import linemerge

from corridor import GEOMETRY, OUT, streets, vec


def pedestrian_space(city):
    blocks = []

    for building in city["buildings"]:
        if building["near"] > 11:
            continue

        walls = building.get("front", building["p"])
        polygon = Polygon([(point["x"], point["z"]) for point in walls])
        blocks.append(polygon.buffer(1.3, quad_segs=2))

    for transit in city["points"]:
        subway = transit["kind"] == "subway_entrance"
        radius = 9.2 if subway else 5

        blocks.append(Point(transit["x"], transit["z"]).buffer(radius))

        if subway and "access" in transit:
            access = transit["access"]

            blocks.append(Point(access["x"], access["z"]).buffer(radius))

    # Keep the wandering pedestrians clear of doors and waiting groups.
    # The stop and taxi simulations supply their own moving passengers.
    transit = json.loads((OUT / "Transit.json").read_bytes())
    lanes = json.loads((OUT / "Lanes.json").read_bytes())

    for stop in transit["stops"]:
        blocks.append(Point(stop["x"], stop["z"]).buffer(15))

    for service in lanes["serviceAreas"]:
        if service["pickup"]:
            first = service["landing"]
            last = service["walk"]
            path = LineString(((first["x"], first["z"]), (last["x"], last["z"])))

            blocks.append(Point(first["x"], first["z"]).buffer(6.5))
            blocks.append(path.buffer(1.12))

    return union_all(blocks)


def main():
    street, median, district = streets()
    city = json.loads((GEOMETRY / "City.json").read_text(encoding="utf-8"))
    edge = street.union(median).buffer(3.9, quad_segs=8).boundary
    pavement = edge.intersection(district.buffer(39))
    route = pavement.difference(pedestrian_space(city))
    paths = []
    total = 0

    for part in get_parts(linemerge(route)):
        # Match the runtime minimum for a surviving station-side fragment.
        if not isinstance(part, LineString) or part.length < 12:
            continue

        steps = math.ceil(part.length / 1.45)
        pitch = part.length / steps
        samples = [vec(part.interpolate(i * pitch).coords[0]) for i in range(steps + 1)]

        paths.append({"p": samples, "step": round(pitch, 5)})
        total += part.length

    destination = GEOMETRY / "Walkways.json"
    destination.write_text(json.dumps({"paths": paths}, separators=(",", ":")), encoding="utf-8")
    print(len(paths), "sidewalks", round(total), "m")


if __name__ == "__main__":
    main()

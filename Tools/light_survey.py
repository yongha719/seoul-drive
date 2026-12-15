"""Compare public lighting coverage and spacing without copying fixture locations."""
import csv
import json

import numpy as np
from shapely import Point, STRtree

from corridor import local
from region import DRIVE, inside
from seoul_data import ROOT, SOURCE, PROJECTION


def city_coverage():
    count = 0
    valid = 0
    area = 0

    with (SOURCE / "lamps-22205.csv").open(encoding="cp949") as stream:
        for row in csv.DictReader(stream):
            count += 1

            if not row["경도"] or not row["위도"]:
                continue

            point = PROJECTION.transform(float(row["경도"]), float(row["위도"]))
            valid += 1
            area += inside(DRIVE, *local(point))

    print(f"Seoul street lights in playable bounds {area} of {valid} valid in {count} rows")


def other_district():
    sample = set()
    gangnam = 0
    total = 0

    for page in range(1, 6):
        data = json.loads((SOURCE / f"lights-{page}.json").read_bytes())

        for row in data:
            total += 1

            if "강남구" in row["INSTITUTION_NM"]:
                gangnam += 1

            if row["INSTITUTION_NM"] != "서울특별시 송파구청":
                continue

            if not row["LONGITUDE"] or not row["LATITUDE"]:
                continue

            x, y = PROJECTION.transform(float(row["LONGITUDE"]), float(row["LATITUDE"]))

            # Collapse records for the same pole. Only a spacing distribution
            # will be used, never a position or address from Songpa.
            sample.add((round(x), round(y)))

    print(f"Gangnam providers in the downloaded standard {gangnam} of {total} rows")

    return np.array(sorted(sample), dtype=float)


def percentiles(points):
    tree = STRtree([Point(location) for location in points])
    distances = [[], []]

    for index, point in enumerate(points):
        nearby = tree.query(Point(point), predicate="dwithin", distance=100)
        others = points[nearby[nearby != index]]
        steps = np.sort(np.linalg.norm(others - point, axis=1))

        for i in range(min(len(distances), len(steps))):
            distances[i].append(steps[i])

    for i, values in enumerate(distances, start=1):
        if values:
            result = np.percentile(values, [5, 25, 50, 75, 95])

            yield i, len(values), *np.round(result, 1)


def main():
    city_coverage()
    sample = other_district()
    placed = np.loadtxt(ROOT / "Artifacts" / "AlleyLights.csv", delimiter=",", usecols=(0, 1))
    output = ROOT / "Docs" / "LightingSurvey.csv"

    with output.open("w", encoding="utf-8", newline="") as stream:
        writer = csv.writer(stream, lineterminator="\n")

        writer.writerow(["area", "sites", "neighbour", "pairs", "p05_m", "p25_m", "p50_m", "p75_m", "p95_m"])

        for label, points in [("Songpa_20261030", sample), ("Simulated", placed)]:
            for stats in percentiles(points):
                writer.writerow([label, len(points), *stats])


if __name__ == "__main__":
    main()

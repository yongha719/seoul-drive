"""Cross-validate off-profile heights and measure slope along the routed roads."""
from collections import defaultdict
import csv
import json

import numpy as np
import shapely

from corridor import GEOMETRY, OUT, ROOT, height_samples, profiles, streets
from make_map import blend, topography
from region import HEIGHT_GRID
from street_grades import LocalGrades
from terrain import extend, landmarks, roadbed


def sample(grid, points):
    column, row = (points.T - np.array(HEIGHT_GRID[:2])[:, None]) / 4
    x, z = column.astype(int), row.astype(int)
    u, v = column - x, row - z
    a = grid[z, x] * (1 - u) + grid[z, x + 1] * u
    b = grid[z + 1, x] * (1 - u) + grid[z + 1, x + 1] * u

    return a * (1 - v) + b * v


def cross_validate(measurements, xs, zs, initial, local_grades):
    anchors = landmarks(measurements)
    x, z, true = anchors.T
    road = streets()[0]
    near = shapely.contains_xy(road.buffer(10), x, z)
    # The four independent profiles remain fixed. Do not count sites used
    # by them in either the evaluation or its fitting subset statistics.
    fixed = (
        (np.abs(x) <= 42)
        | ((x >= 0) & (x <= 540) & (np.abs(z - 1430) <= 25))
        | ((x >= 0) & (x <= 485) & (np.abs(z - 2019) <= 25))
        | ((np.abs(x - 478) <= 32) & (z >= 1250) & (z <= 2020))
    )
    eligible = near & ~fixed
    folds = np.random.default_rng(432).permutation(len(anchors)) % 5
    errors = np.zeros((3, len(anchors)))

    for fold in range(5):
        train = [(*point, 1) for point in anchors[folds != fold]]
        keep = eligible & (folds == fold)
        interpolated = extend(initial, train, xs, zs, blend)
        fitted = roadbed(interpolated, xs, zs, profiles(), local_grades)

        for i, grid in enumerate((initial, interpolated, fitted)):
            estimate = sample(grid, anchors[keep, :2])
            errors[i, keep] = np.abs(estimate - true[keep])

        print(f"Fold {fold + 1} held out {sum(keep)} road-adjacent samples", flush=True)

    for label, row in zip(("four profiles", "interpolated", "roadbed"), errors):
        error = row[eligible]

        print(f"{label} n={sum(eligible)} MAE={error.mean():.3f} m",
              "p50/90/99", np.round(np.percentile(error, [50, 90, 99]), 3))


def directed_samples(data):
    coords = np.array([(p["x"], p["z"]) for p in data["points"]])
    roads = defaultdict(list)
    seen = set()

    for arc in data["arcs"]:
        edge = tuple(sorted((arc["a"], arc["b"])))

        if edge in seen:
            continue

        seen.add(edge)
        road = data["roads"][arc["road"]]
        name = road["name"] if road["major"] else "local"
        a, b = coords[list(edge)]
        length = np.linalg.norm(b - a)
        unit = (b - a) / length
        count = max(1, int(np.ceil(length / 4)))
        fraction = (np.arange(count) + .5) / count
        points = a + fraction[:, None] * (b - a)
        roads[name].append(np.column_stack((points, np.tile(unit, (count, 1)))))

    return roads


def slopes(raw, final):
    data = json.loads((GEOMETRY / "District.json").read_text(encoding="utf-8"))
    measurements = []

    for name, samples in directed_samples(data).items():
        x, z, dx, dz = np.concatenate(samples).T
        points = np.column_stack((x, z))
        forward = np.column_stack((dx, dz))
        right = np.column_stack((dz, -dx))
        row = {"street": name, "samples": len(points)}

        for field, grid in (("raw", raw), ("fitted", final)):
            for side, unit in (("grade", forward), ("crossfall", right)):
                rise = sample(grid, points + unit * 2) - sample(grid, points - unit * 2)
                grades = np.abs(rise) * 25

                for percentile in (50, 95, 99, 100):
                    value = np.percentile(grades, percentile)
                    row[f"{field}_{side}_p{percentile}"] = round(float(value), 3)

        measurements.append(row)

    with (ROOT / "Docs/Gradients.csv").open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=measurements[0].keys(), lineterminator="\n")
        writer.writeheader()
        writer.writerows(sorted(measurements, key=lambda row: row["street"]))


def main():
    x0, z0, x1, z1 = HEIGHT_GRID
    xs = np.arange(x0, x1 + 1, 4)
    zs = np.arange(z0, z1 + 1, 4)
    longitudinal = json.loads((ROOT / "Docs/Elevation.json").read_text(encoding="utf-8"))
    roads = json.loads((OUT / "Neighborhood.json").read_text(encoding="utf-8"))["roads"]
    samples = height_samples()
    initial = topography(longitudinal, xs[None, :], zs[:, None])
    local_grades = LocalGrades(roads, xs, zs)
    raw = extend(initial, samples, xs, zs, blend)
    fitted = roadbed(raw, xs, zs, profiles(), local_grades)

    slopes(raw, fitted)
    cross_validate(samples, xs, zs, initial, local_grades)


if __name__ == "__main__":
    main()

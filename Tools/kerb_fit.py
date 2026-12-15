"""Reconstruct kerbs from Seoul's outer markings, keeping traffic inside the road.

This is an offline authoring step. Re-running it uses the original survey
envelope, independently of any corrected KerbSections.csv already present.
"""

import csv

import numpy as np

from corridor import ARTERIALS, BASELINES, KERBS, ROOT, facility_layers, profiles, vec
from lane_fit import adjust, compress, intersections, smooth, spans
from lanes import corridors


def roads():
    for rows, along_x in profiles():
        name = next(label for label, data in ARTERIALS.items() if data is rows)

        yield name, along_x, np.array(BASELINES[name], dtype=float).T


def paint_source():
    paint = []

    for feature in facility_layers()["paint"]:
        if feature["k"] in (0, 2, 11, 13, 14, 16, 18):
            continue

        paint.append({"p": [vec(p) for p in feature["p"]], "k": feature["k"]})

    return paint


def lane_clearance(pairs, name, along_x, side, stations, scale):
    forward = (side < 0) == along_x
    direction = "positive" if forward else "negative"
    bound = np.full(len(stations), -np.inf)

    for lane in pairs:
        if lane["road"] != name:
            continue

        samples = lane["sections"]
        line = np.interp(stations, [r["at"] for r in samples], [r[direction] for r in samples])
        begin = lane["start"] + (lane.get("entryOffset", 0) if forward else 0)
        end = lane.get("mergeAt", lane["end"]) if forward else lane["end"]
        margin = 1.74 if lane.get("bus") else 1.43
        # Avoid a vertical step where an extra approach lane begins.
        beyond = np.maximum(0, np.maximum(begin - stations, stations - end))

        bound = np.maximum(bound, side * line + margin * scale - beyond * .18)

    return bound


def observed(ordinates, kinds, base, center, scale):
    # Seoul parking restriction and envelope marks are useful constraints
    # on the road edge. Missing marks at an alley do not close the alley.
    survey = (kinds == 9) | (kinds == 10)
    near_center = ordinates - center[:, None]
    outside = near_center > (base - center)[:, None] * .39
    error = ordinates - base[:, None]
    credible = survey & outside & (error < 2.9) & (error > -11)
    loss = np.where(credible, np.abs(error), np.inf)
    index = np.argmin(loss, axis=1)
    rows = np.arange(len(base))

    return np.where(
        credible[rows, index],
        ordinates[rows, index] + scale * .32,
        np.nan,
    )


def edge(base, samples, minimum, mask):
    position = np.arange(len(base))
    present = np.isfinite(samples) & mask

    if present.sum() < 8:
        return base.copy()

    # Interpolate the correction in short gaps. Drift back to the prior
    # over larger unmeasured stretches, preserving its local curvature.
    change = samples[present] - base[present]
    stations = position[present]
    index = np.searchsorted(stations, position)
    before = np.maximum(index - 1, 0)
    after = np.minimum(index, len(stations) - 1)
    nearest = np.minimum(abs(position - stations[before]), abs(position - stations[after]))
    confidence = np.clip(1 - (nearest - 24) / 48, 0, 1)
    target = np.interp(position, stations, change) * confidence
    windows = np.lib.stride_tricks.sliding_window_view(np.pad(target, 4, mode="edge"), 9)
    target = np.median(windows, axis=1)

    # Discard narrow inward spikes. The 1 m step and slope limit preserve
    # a gradual transition past widening lanes and recessed stopping bays.
    target = np.clip(target, -10, .48)
    target = np.maximum(target, np.minimum(0, minimum - base))
    ramp = .215 * position

    rising = np.maximum.accumulate(target + ramp) - ramp
    falling = np.maximum.accumulate((target - ramp)[::-1])[::-1] + ramp
    change = smooth(np.maximum(rising, falling), span=6)

    return base + np.maximum(change, np.minimum(0, minimum - base))


def holdout(grid):
    return grid % 47 < 8


def fit_road(name, along_x, profile, paint, pairs, training):
    knots, low, high = profile
    grid = np.arange(int(knots[0]), int(knots[-1]) + 1)
    center = np.interp(grid, knots, (low + high) * .5)
    slope = np.gradient(smooth(center, span=23))
    scale = np.sqrt(1 + slope * slope)
    ordinates, kinds = intersections(paint, along_x, grid, center, slope)
    edges = []
    audit = []
    held_out = holdout(grid)

    for side, prior in ((-1, low), (1, high)):
        base = np.interp(grid, knots, prior) * side
        samples = observed(ordinates * side, kinds, base, center * side, scale)
        bound = lane_clearance(pairs, name, along_x, side, grid, scale)
        training_bound = lane_clearance(training, name, along_x, side, grid, scale)
        validation = edge(base, samples, training_bound, ~held_out)
        fitted = edge(base, samples, bound, np.ones(len(base), dtype=bool))

        # Pin the trunk's surveyed bus bays, drawn medians and stops.
        if name == "테헤란로":
            weight = np.clip((-grid - 22) / 36, 0, 1)
            fitted = base + (fitted - base) * weight
            validation = base + (validation - base) * weight

        known = np.isfinite(samples)
        test = known & held_out
        baseline = np.abs((base - samples) / scale)
        residual = np.abs((fitted - samples) / scale)
        unseen = np.abs((validation - samples) / scale)
        counts = [
            name, "low" if side < 0 else "high",
            len(grid), int(known.sum()), int(test.sum()),
            *[round(float(np.mean(v)), 3) if v.size else ""
              for v in (baseline[test], unseen[test], baseline[known], residual[known])],
        ]

        audit.append(counts)
        edges.append(fitted * side)

    knots = {}

    compress(knots, grid, edges[0], edges[1], tolerance=.06)

    return knots["sections"], audit


def main():
    source = paint_source()
    paint = spans(source)
    pairs = corridors()
    training = corridors()
    approach_roads = {name: rows for name, rows in BASELINES.items() if name != "테헤란로"}

    adjust(pairs, source, approach_roads)
    adjust(training, source, approach_roads, omit=holdout)

    outputs = []
    audits = []

    for name, along_x, profile in roads():
        sections, measurements = fit_road(name, along_x, profile, paint, pairs, training)
        audits.extend(measurements)
        outputs.extend((name, s["at"], s["positive"], s["negative"]) for s in sections)

    with KERBS.open("w", newline="", encoding="utf-8") as stream:
        writer = csv.writer(stream, lineterminator="\n")
        writer.writerow(("road", "at", "low", "high"))
        writer.writerows(outputs)

    with (ROOT / "Docs/KerbFit.csv").open("w", newline="", encoding="utf-8-sig") as stream:
        writer = csv.writer(stream, lineterminator="\n")
        writer.writerow([
            "road", "side", "metres", "surveySamples", "heldOut",
            "heldOutPriorMetres", "heldOutEstimateMetres",
            "allPriorMetres", "allEstimateMetres",
        ])
        writer.writerows(audits)

    print(f"{len(outputs)} cross sections. {sum(m[3] for m in audits)} measured outer cuts.")


if __name__ == "__main__":
    main()

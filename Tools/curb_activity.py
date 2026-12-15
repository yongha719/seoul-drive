"""Use counts of distinct dates as a weak prior for repeated curbside activity.

A ticket identifies neither a vehicle class nor a stop duration. Avoid
street addresses in the output. The final quarter is a held-out period.
"""
import csv
import json

import numpy as np
import shapely as sh

from corridor import COS, GEOMETRY, ORIGIN, OUT, SIN, streets
from region import DRIVE
from seoul_data import PROJECTION, ROOT, SOURCE


def observations(path):
    result = []

    with path.open(encoding="utf-8-sig", newline="") as stream:
        rows = csv.reader(stream)
        names = next(rows)
        day = names.index("단속일")
        east = names.index("경도")
        north = names.index("위도")

        for row in rows:
            if not row:
                continue

            try:
                lon = float(row[east])
                lat = float(row[north])
                date = int(row[day])
            except (ValueError, IndexError):
                continue

            # Filter before projecting. No address, plate or exact time is kept.
            if 126.98 < lon < 127.12 and 37.45 < lat < 37.56 and 20250101 <= date <= 20251231:
                result.append((lon, lat, date))

    if not result:
        raise ValueError(f"Check service area or column names in {path.name}")

    lon, lat, dates = np.asarray(result).T
    u, v = PROJECTION.transform(lon, lat)
    dx = u - ORIGIN[0]
    dy = v - ORIGIN[1]
    x = dx * SIN - dy * COS
    z = dx * COS + dy * SIN
    left, low, right, high = DRIVE
    keep = (x >= left) & (x < right) & (z >= low) & (z < high)

    return np.column_stack((x[keep], z[keep], dates[keep]))


class DateCounts:
    def __init__(self, values):
        self.index = sh.STRtree(sh.points(values[:, :2]))
        self.date = values[:, 2].astype(int)

    def days(self, position, radius):
        rows = self.index.query(sh.Point(position), predicate="dwithin", distance=radius)

        return len(np.unique(self.date[rows]))


def offset(distance):
    # Match LoadingBay.Profile. Two flat ends avoid a jump in wheel
    # angle. Leave enough room beside both ends of the stopped van.
    u = np.clip((19 - np.abs(distance)) / 13, 0, 1)

    return u * u * u * (10 - 15 * u + 6 * u * u)


def place_at(points, step, distance):
    coordinate = np.remainder(distance / step, len(points))
    left = np.floor(coordinate).astype(int) % len(points)
    delta = points[(left + 1) % len(points)] - points[left]

    return points[left] + delta * np.remainder(coordinate, 1)[..., None]


def unit(axis):
    return axis / np.maximum(.0001, np.linalg.norm(axis, axis=-1, keepdims=True))


def sideways(axis):
    return axis[..., ::-1] * np.array([1, -1])


def sample(way, step, station, shift):
    centre = place_at(way, step, station)
    forward = unit(place_at(way, step, station + 2) - place_at(way, step, station - 2))

    return centre + sideways(forward) * shift[..., None]


def clear(mask, points):
    return sh.contains_xy(mask, points[..., 0], points[..., 1])


def straight_parts(way, step, route, axis):
    possible = np.ones(len(way), dtype=bool)
    at = np.arange(len(way)) * step
    half = route["metres"] / 2

    for junction in route["junctions"]:
        distance = (at - junction + half) % route["metres"] - half
        possible &= np.abs(distance) > 18

    for test in [-19, -14, -9, -4, 4, 9, 14, 19]:
        possible &= np.sum(axis * np.roll(axis, test, axis=0), axis=1) > .979

    return np.flatnonzero(possible)


def usable_edge(road, position, forward):
    right = sideways(forward)
    gaps = np.arange(.9, 3.9, .095)
    samples = position[:, None, :] + right[:, None, :] * gaps[None, :, None]
    span = forward[:, None, :] * 2.75
    available = clear(road, samples) & clear(road, samples - span) & clear(road, samples + span)
    index = np.argmax(~available, axis=1)

    return np.where(index == 0, 4, gaps[index]) - 1.33


def collision_points(way, step, centres, shift, delivery):
    distance = np.arange(-19.5, 19.51, .5)
    along = centres[:, None] + distance[None, :]

    def path(change):
        relative = distance + change

        if delivery:
            relative = np.where(relative > 1, relative + 5, relative)

        scale = shift[:, None] * offset(relative)[None, :]

        return sample(way, step, along + change, scale)

    point = path(0)
    lower = path(-.5)
    upper = path(.5)
    forward = unit(upper - lower)
    turn = np.linalg.norm(unit(upper - point) - unit(point - lower), axis=2) / .5

    return point, forward, turn


def sweep_clear(road, features, way, step, centres, shift, delivery):
    point, axis, turn = collision_points(way, step, centres, shift, delivery)
    side = sideways(axis)
    valid = (turn.max(axis=1) < .166)

    for s in (-1, 1):
        edge = point + side * (1.025 * s)

        for z in (-2.48, 0, 2.48):
            valid &= clear(road, edge + axis * z).all(axis=1)

    if np.any(valid):
        # Keep the complete detour away from centre lines, crossings,
        # feeder lanes and paid parking. The extension covers the bumpers.
        traces = np.concatenate((
            point[:, :1] - axis[:, :1] * 2.45,
            point,
            point[:, -1:] + axis[:, -1:] * 2.45,
        ), axis=1)
        blocked, _ = features.query(sh.linestrings(traces), predicate="dwithin", distance=1.15)
        valid[blocked] = False

    return valid


def barriers():
    from kerb_parking import feeders
    from speed_humps import footprint, line, read

    survey = read(GEOMETRY, "Road")
    avoid = [line(mark["p"]) for mark in survey["paint"] if mark["k"] in (1, 4, 5, 17)]

    for walk in survey["walks"]:
        shape = line([walk["a"], walk["b"]])

        avoid.append(shape.buffer(walk["width"] * .5 + 1))

    for hump in read(GEOMETRY, "Humps")["humps"]:
        avoid.append(footprint(hump).buffer(.5))

    for bay in read(OUT, "Parking")["spaces"]:
        avoid.append(footprint(bay).buffer(.46))

    avoid.extend(entrance.buffer(1.24) for entrance in feeders())

    return sh.STRtree(avoid)


def sites(route, pavement, avoid):
    way = np.asarray([(v["x"], v["z"]) for v in route["p"]])
    step = route["metres"] / len(way)
    at = np.arange(len(way)) * step
    axis = unit(place_at(way, step, at + 2) - place_at(way, step, at - 2))
    use = straight_parts(way, step, route, axis)

    if not len(use):
        return []

    centres = at[use]
    inset = usable_edge(pavement, way[use], axis[use])
    candidate = (inset > .18) & (inset < 1.96) & (centres > .01)

    if not np.any(candidate):
        return []

    centres = centres[candidate]
    inset = inset[candidate]
    stopped = sample(way, step, centres, inset)
    valid = sweep_clear(pavement, avoid, way, step, centres, inset - 2.8, False)
    valid &= sweep_clear(pavement, avoid, way, step, centres, inset, True)

    return [(float(at), float(width), point) for at, width, point in zip(
        centres[valid], inset[valid], stopped[valid]
    )]


def rank(options, dates):
    choices = []

    for station, inset, location in options:
        days = dates.days(location, 18)

        if days >= 5:
            # Prefer the larger pull-in where several points represent
            # the same frontage and have equal evidence of activity.
            choices.append((days, inset, station, location))

    if not choices:
        return None

    return max(choices, key=lambda c: (c[0], c[1], -c[2]))


def street_name(district, route, location):
    nearest = float("inf")
    label = ""

    for key in route["arcs"]:
        arc = district["arcs"][key]
        name = district["roads"][arc["road"]]["name"]
        a = district["points"][arc["a"]]
        b = district["points"][arc["b"]]
        road = sh.LineString([(a["x"], a["z"]), (b["x"], b["z"])])
        distance = road.distance(sh.Point(location))

        if distance < nearest:
            label = name
            nearest = distance

    return label


def evaluate(held, winner, options):
    location = winner[-1]
    days = held.days(location, 25)
    controls = []

    # Compare with all feasible positions on the same loop outside the
    # selected 25 m neighbourhood, leaving both sample circles disjoint.
    for _, _, other in options:
        if np.linalg.norm(other - location) > 50:
            controls.append(held.days(other, 25))

    average = round(float(np.mean(controls)), 3) if controls else ""

    return days, len(controls), average


def compile_sites(network, district, pavement, avoid, fit, held):
    report = []

    for index, route in enumerate(network["routes"]):
        route.pop("stop", None)
        options = sites(route, pavement, avoid)
        winner = rank(options, fit)

        if winner is None:
            continue

        days, inset, station, location = winner
        weight = min(1, float(np.sqrt(days / 40)))

        route["stop"] = {
            "station": round(station, 3),
            "inset": round(inset, 3),
            "weight": round(weight, 3),
        }

        name = street_name(district, route, location)
        validation = evaluate(held, winner, options)
        report.append([
            index, name, len(options), round(station, 1), round(inset, 3),
            days, round(weight, 3), *validation,
        ])

    return report


def main():
    from speed_humps import read

    quarters = [observations(SOURCE / f"stand-2025q{i}.csv") for i in range(1, 5)]
    dates = DateCounts(np.vstack(quarters[:3]))
    held = DateCounts(quarters[3])
    network = read(GEOMETRY, "Blocks")
    district = read(GEOMETRY, "District")
    pavement = streets()[0]

    sh.prepare(pavement)
    report = compile_sites(network, district, pavement, barriers(), dates, held)

    with (ROOT / "Docs" / "CurbActivity.csv").open("w", encoding="utf-8", newline="") as stream:
        writer = csv.writer(stream, lineterminator="\n")

        writer.writerow([
            "route", "street", "candidates", "metres", "offset", "q1to3_days18m", "weight",
            "q4_days25m", "controls", "q4_mean_other25m",
        ])
        writer.writerows(report)

    body = json.dumps(network, ensure_ascii=False, separators=(",", ":"))

    (GEOMETRY / "Blocks.json").write_text(body + "\n", encoding="utf-8")
    print("Quarterly points", [len(q) for q in quarters])
    print("Matched local circuits", len(report), "of", len(network["routes"]))


if __name__ == "__main__":
    main()

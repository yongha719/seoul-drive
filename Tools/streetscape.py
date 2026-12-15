"""Bake a small district subset of Seoul's roadside inventories for the editor."""

import argparse
import csv
import json
import math
from pathlib import Path

import openpyxl

from corridor import GEOMETRY, local, vec
from region import GEOGRAPHIC, inside
from seoul_data import PROJECTION, SOURCE


# Covers the playable roads plus the visible length of each approach.
EXTENT = (-1020, -520, 1170, 3190)


def crown(species):
    if species == "양버즘나무":
        return 0

    if species.startswith("은행나무"):
        return 1

    if species in {"느티나무", "회화나무", "칠엽수"}:
        return 2

    if species in {"메타세쿼이아", "선주목"}:
        return 3

    return 4


def plantations(source):
    trees = []
    empty = 0

    with (source / "trees-22904.csv").open(encoding="cp949", newline="") as stream:
        rows = csv.reader(stream)
        next(rows)

        for row in rows:
            if not row or not row[5] or not row[6]:
                continue

            lon, lat = float(row[5]), float(row[6])

            if not inside(GEOGRAPHIC, lon, lat):
                continue

            point = local(PROJECTION.transform(lon, lat))

            if not inside(EXTENT, *point):
                continue

            if row[2] == "공분":
                empty += 1

                continue

            trees.append({**vec(point), "type": crown(row[2])})

    return trees, empty


def walk_signals(source):
    road = json.loads((GEOMETRY / "Road.json").read_bytes())
    signals = []
    positions = [
        (sign["p"][0]["x"], sign["p"][0]["z"])
        for sign in road["markers"]
        if sign["layer"] == "arm" and sign["k"] == 7
    ]
    crossing_ends = [
        (walk[key]["x"], walk[key]["z"])
        for walk in road["walks"]
        for key in ("a", "b")
    ]
    book = openpyxl.load_workbook(source / "ped-lights-22355.xlsx", read_only=True, data_only=True)

    try:
        for _, kind, x, y, _ in book.worksheets[0].iter_rows(min_row=2, values_only=True):
            if kind != "보행등" or not x or not y:
                continue

            point = local((x, y))

            if not inside(EXTENT, *point):
                continue

            separation = min(math.dist(point, location) for location in positions)
            offset = min(math.dist(point, end) for end in crossing_ends)

            if separation < 4 or offset >= 6.95:
                continue

            positions.append(point)
            signals.append({**vec(point), "separation": round(separation, 2), "endpoint": round(offset, 2)})
    finally:
        book.close()

    return signals


def rentals(source):
    result = []
    book = openpyxl.load_workbook(source / "bikes-13252.xlsx", read_only=True, data_only=True)

    try:
        for row in book.worksheets[0].iter_rows(min_row=6, values_only=True):
            if not row[0] or not row[4] or not row[5]:
                continue

            lon, lat = float(row[5]), float(row[4])

            if not inside(GEOGRAPHIC, lon, lat):
                continue

            position = local(PROJECTION.transform(lon, lat))

            if not inside(EXTENT, *position):
                continue

            capacity = int(row[7] or 0) + int(row[8] or 0)

            if capacity > 0:
                result.append({"id": int(row[0]), "capacity": capacity, **vec(position)})
    finally:
        book.close()

    return result


def main(source):
    trees, empty = plantations(source)
    signals = walk_signals(source)
    racks = rentals(source)
    data = {"trees": trees, "empty": empty, "walkSignals": signals, "rentals": racks}
    path = GEOMETRY / "Streetscape.json"

    path.write_text(json.dumps(data, separators=(",", ":")), encoding="utf-8")
    print(f"Rentals {len(racks)}, spaces {sum(r['capacity'] for r in racks)}")
    print(f"Trees {len(trees)}, vacant {empty}, additional pedestrian head candidates {len(signals)}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--source", type=Path, default=SOURCE)
    main(parser.parse_args().source)

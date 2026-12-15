"""Attach storeys and heights to OSM footprints using Seoul's public building register.

The UPIS extracts are only a spatial lookup for the lot number and gross
floor area. No address, registry serial, city geometry or individual name is
written to the game or the derived OSM-keyed table.
"""
from argparse import ArgumentParser
from collections import defaultdict
from functools import lru_cache
import csv
import json
from pathlib import Path

import numpy as np
import shapely as sh
from shapely import Polygon, STRtree
from shapely.affinity import translate

from corridor import local
from seoul_data import PROJECTION, SOURCE


REGISTER = Path(__file__).resolve().parents[1] / "Docs/BuildingRegister.csv"
DISTRICTS = {
    "역삼동": "1168010100",
    "삼성동": "1168010500",
    "대치동": "1168010600",
    "논현동": "1168010800",
    "도곡동": "1168011800",
    "서초동": "1165010800",
    "반포동": "1165010700",
}

CATEGORIES = {
    "업무시설": "office",
    "단독주택": "house",
    "공동주택": "apartments",
    "제1종근린생활시설": "commercial",
    "제2종근린생활시설": "commercial",
    "판매시설": "retail",
    "숙박시설": "hotel",
    "위락시설": "commercial",
    "의료시설": "hospital",
    "노유자시설": "civic",
    "종교시설": "church",
    "교육연구시설": "school",
    "자동차관련시설": "garage",
    "공장": "industrial",
    "창고시설": "warehouse",
}


def entries(folder):
    rows = defaultdict(list)

    for name in ("gangnam", "seocho"):
        path = folder / f"title-{name}.csv"

        with path.open(encoding="cp949", errors="replace", newline="") as source:
            for row in csv.DictReader(source):
                dong = DISTRICTS.get(row["법정동코드명"])

                if dong is None or row["주부속구분코드명"] != "주건축물" or row["대지구분코드명"] != "대지":
                    continue

                lot = dong + "1" + row["주지번"].zfill(4) + row["부지번"].zfill(4)
                area = float(row["연면적"] or 0)
                year = int(row["사용승인일자"][:4] or 0)
                level = int(row["지상층수"] or 0)
                height = float(row["높이"] or 0)
                kind = CATEGORIES.get(row["주용도코드명"], "yes")

                if not 1 <= level <= 80 or not 1880 <= year <= 2026 or area <= 0:
                    continue

                if not 2.1 <= height / level <= 8:
                    height = 0

                rows[lot].append((area, level, year, height, kind))

    return rows


def records(folder):
    shapes = {}

    for part in range(4):
        path = folder / f"urban-{part}.json"
        data = json.loads(path.read_text(encoding="utf-8"))

        if data["spatialReference"]["wkid"] != 4326 or data.get("exceededTransferLimit"):
            raise ValueError(f"Invalid or incomplete spatial lookup in {path.name}")

        for record in data["features"]:
            info = record["attributes"]
            key = info["OBJECTID"]
            rings = record.get("geometry", {}).get("rings", [])

            if not rings or key in shapes:
                continue

            polygons = (
                Polygon([local(PROJECTION.transform(x, z)) for x, z in ring]).buffer(0)
                for ring in rings
            )
            largest = max(polygons, key=lambda p: p.area)

            if largest.area > 15 and largest.geom_type == "Polygon":
                shapes[key] = info, largest

    return list(shapes.values())


def pairs(left, right):
    i, j = STRtree(right).query(left)
    overlap = sh.area(sh.intersection(left[i], right[j]))
    union = sh.area(left[i]) + sh.area(right[j]) - overlap
    match = overlap / union

    return sorted(
        [(score, int(a), int(b)) for score, a, b in zip(match, i, j) if score > .05],
        reverse=True,
    )


def align(outlines, references):
    # Estimate the shift only for matching. Neither the player roads nor the
    # footprints move. Local medians avoid letting a converted datum or an
    # isolated shifted block pull the entire neighbourhood to one side.
    anchors = [(i, j) for v, i, j in pairs(outlines, references) if v > .6]
    points = np.array([references[j].centroid.coords[0] for _, j in anchors])
    targets = np.array([outlines[i].centroid.coords[0] for i, _ in anchors])
    offsets = targets - points
    typical = np.median(offsets, axis=0)
    spacing = 90

    @lru_cache(maxsize=None)
    def offset(x, z):
        position = np.array((x, z)) * spacing
        nearby = offsets[np.sum((points - position) ** 2, axis=1) < 185 ** 2]

        if len(nearby) < 10:
            return typical

        return np.clip(np.median(nearby, axis=0), -3, 3)

    shifted = []

    for poly in references:
        x, z = poly.centroid.coords[0]
        delta = offset(round(x / spacing), round(z / spacing))

        shifted.append(translate(poly, *delta))

    print("Matching offsets only", len(anchors), "anchors, median", np.round(typical, 2))

    return np.array(shifted)


def correspondence(outlines, references):
    left = defaultdict(list)
    right = defaultdict(list)

    for value, a, b in pairs(outlines, align(outlines, references)):
        left[a].append((value, b))
        right[b].append((value, a))

    for a, options in left.items():
        score, b = options[0]
        others = right[b]

        if score < .54 or others[0][1] != a:
            continue

        if len(others) > 1 and score - others[1][0] < .25:
            continue

        if len(options) > 1 and score - options[1][0] < .25:
            continue

        yield a, b, score


def export(city, raw, destination):
    source = records(raw)
    register = entries(raw)
    outlines = np.array([Polygon([(v["x"], v["z"]) for v in item["p"]]) for item in city])
    polygons = np.array([p for _, p in source])
    selected = {}
    uses = defaultdict(list)
    found = list(correspondence(outlines, polygons))

    for a, b, score in found:
        item = city[a]
        lot, _ = source[b]
        area = float(lot["DBYUNMYUN"] or 0)
        year = (lot["SAYONG_YEA"] or "").strip()
        floors = (lot["DBJSFLOOR"] or "").strip()
        matches = []

        for entry in register[lot["ADDRESS"]]:
            total, level, built, height, category = entry

            if abs(total - area) > max(.5, area * .001):
                continue

            if floors.isdigit() and int(floors) > 0 and int(floors) != level:
                continue

            if year.isdigit() and int(year) != built:
                continue

            if item["levels"] and abs(item["levels"] - level) > 2:
                continue

            if item["height"] and height and abs(item["height"] - height) > max(6, .2 * height):
                continue

            matches.append(entry)

        if len(matches) != 1:
            continue

        total, level, built, height, category = matches[0]
        key = lot["ADDRESS"], total, level, built
        uses[key].append(a)
        selected[a] = key, (item["id"], level, height, category, built, round(score, 3))

    rows = [row for key, row in selected.values() if len(uses[key]) == 1]

    with destination.open("w", encoding="utf-8", newline="") as table:
        writer = csv.writer(table, lineterminator="\n")
        writer.writerow(["way", "storeys", "metres", "category", "built", "overlap"])
        writer.writerows(sorted(rows))

    print(len(found), "spatial matches,", len(rows), "register records,", sum(r[2] > 0 for r in rows), "heights")


def attach(buildings):
    with REGISTER.open(encoding="utf-8", newline="") as table:
        facts = {int(entry["way"]): entry for entry in csv.DictReader(table)}

    for item in buildings:
        record = facts.get(item["id"])

        if record is None:
            continue

        item["levels"] = int(record["storeys"])
        item["height"] = float(record["metres"]) or item["height"]
        item["use"] = record["category"]
        item["built"] = int(record["built"])


if __name__ == "__main__":
    parser = ArgumentParser()
    parser.add_argument("--source", type=Path, default=SOURCE)
    parser.add_argument("--osm-only", type=Path, help="Optional local cache before attaching register rows")
    options = parser.parse_args()

    if options.osm_only:
        original = json.loads(options.osm_only.read_text(encoding="utf-8"))["buildings"]

        if any("built" in item for item in original):
            parser.error("Regenerate the OSM cache without attaching register attributes")
    else:
        from buildings import read_footprints
        from corridor import streets

        street, _, _ = streets()
        original = read_footprints(street)

    export(original, options.source, REGISTER)

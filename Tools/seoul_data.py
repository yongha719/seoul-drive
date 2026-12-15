"""Read Seoul traffic-facility layers in EPSG:5186, retaining municipal feature IDs."""
import csv
import io
import json
import re
import zipfile
from collections import defaultdict
from pathlib import Path

import shapefile
from pyproj import Transformer

from region import FACILITIES

ROOT = Path(__file__).resolve().parent.parent
SOURCE = ROOT / "SourceData"
PROJECTION = Transformer.from_crs("EPSG:4326", "EPSG:5186", always_xy=True)
LAYERS = {
    15537: ("paint", "A058_KND_C"),
    15536: ("arrow", "A055_KND_C"),
    15554: ("crosswalk", "A004_KND_C"),
    15534: ("junction", "A008_KND_C"),
    15535: ("text", "A054_KND_C"),
    15533: ("island", "A005_KND_C"),
    15540: ("sign", "MRK_NUM"),
    15542: ("diamond", "A068_KND_C"),
}
AREAS = {
    "yeouido": (126.9278, 37.5240, 1730, 1400),
    "sangam": (126.8910, 37.5784, 1400, 1250),
    "teheran": (127.0472, 37.5034, 2110, 1320),
    "sejong": (126.9773, 37.5695, 1000, 1230),
    "jamsil": (127.1000, 37.5122, 1820, 1350),
    "magok": (126.8309, 37.5642, 1450, 1200),
}


def get_reader(number):
    archive = zipfile.ZipFile(SOURCE / f"{number}.zip")

    if number in (15535, 15554):
        prefix = "A004" if number == 15554 else "A054"
        name = next(n for n in archive.namelist() if n.startswith(prefix) and n.endswith(".zip"))
        archive = zipfile.ZipFile(io.BytesIO(archive.read(name)))

    pieces = {
        name[-3:]: io.BytesIO(archive.read(name))
        for name in archive.namelist()
        if name.endswith((".dbf", ".shp", ".shx"))
    }

    return shapefile.Reader(**pieces, encoding="cp949", encodingErrors="replace")


def read_active_paint():
    with (SOURCE / "15537.csv").open(encoding="cp949", errors="replace", newline="") as f:
        rows = csv.reader(f)
        next(rows)

        return {r[1]: (r[2], r[18], r[20]) for r in rows if len(r) >= 21 and r[8] == "002"}


def select_features(number, bounds):
    kind, field = LAYERS[number]
    active = read_active_paint() if kind == "paint" else {}
    reader = get_reader(number)

    for record in reader.iterShapeRecords(bbox=bounds):
        attr = record.record.as_dict()

        if attr.get("VIEW_CDE") == "001" or attr.get("EVE_CDE", "001") not in ("001", ""):
            continue

        code = str(attr[field] or "0").strip()
        points = [[round(x, 3), round(y, 3)] for x, y in record.shape.points]

        if not points:
            continue

        feature = {
            "id": attr["MGRNU"],
            "k": int(code) if code.isdigit() else 0,
            "p": points,
        }

        if kind == "paint":
            match = active.get(attr["MGRNU"])
            feature["sub"] = int(attr["A058_KND2_"] or 0)
            feature["active"] = bool(match and match[0] == code and match[1] == attr["A058_KND2_"])

        if kind in ("text", "arrow", "diamond"):
            feature["d"] = attr["DRN"] or 0
            feature["length"] = attr.get("LENX") or 0

        if kind in ("text", "junction", "sign"):
            feature["name"] = attr.get("CTT") or attr.get("CSS_NAM") or attr.get("RMK") or ""

        yield feature


def signal_arms():
    with (SOURCE / "15546.csv").open(encoding="cp949", errors="replace", newline="") as f:
        rows = csv.reader(f)
        next(rows)

        for row in rows:
            if len(row) < 26 or row[13] != "002" or row[4] != "001":
                continue

            match = re.search(r"ORDINATE_ARRAY\(([^)]+)\)", row[22])

            if not match:
                continue

            xy = [round(float(v), 3) for v in match[1].split(",")]

            if len(xy) < 4:
                continue

            yield {
                "id": row[0],
                "p": [xy[:2], xy[-2:]],
                "k": int(row[5] or 0),
                "back": int(row[6] or 0),
                "d": float(row[23] or 0),
                "count": int(row[24] or 0),
                "reverse": int(row[25] or 0),
            }


def cache_regions(names):
    regions = {}

    for name in names:
        if name == "central":
            regions[name] = FACILITIES

            continue

        lon, lat, dx, dy = AREAS[name]
        x, y = PROJECTION.transform(lon, lat)
        regions[name] = (x - dx, y - dy, x + dx, y + dy)

    output = {name: defaultdict(list) for name in regions}
    bounds = (
        min(b[0] for b in regions.values()),
        min(b[1] for b in regions.values()),
        max(b[2] for b in regions.values()),
        max(b[3] for b in regions.values()),
    )

    for number, (layer, _) in [*LAYERS.items(), (15546, ("arm", None))]:
        features = signal_arms() if layer == "arm" else select_features(number, bounds)

        for feature in features:
            x, y = feature["p"][0]

            for name, (x0, y0, x1, y1) in regions.items():
                if x0 < x < x1 and y0 < y < y1:
                    output[name][layer].append(feature)

        print(layer, [len(output[name][layer]) for name in names], flush=True)

    for name, layers in output.items():
        path = SOURCE / f"{name}-facilities.json"
        path.write_text(json.dumps(layers, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")


if __name__ == "__main__":
    import sys

    cache_regions(sys.argv[1:] or ["central"])

"""Check map coverage, provenance and continuity with the source footprints."""
from collections import Counter
from pathlib import Path
import csv
import json

from corridor import GEOMETRY


ROOT = Path(__file__).resolve().parents[1]
REGISTER = ROOT / "Docs/BuildingRegister.csv"


def inspect(city, reference=None):
    buildings = city["buildings"]
    by_id = {b["id"]: b for b in buildings}
    known = [b for b in buildings if b["height"] or b["levels"]]
    measured = [b for b in buildings if b["height"]]
    print(len(buildings), "footprints,", len(known), "with storeys or height,", len(measured), "heights")

    assert len(by_id) == len(buildings)
    assert len(known) > 2900, "Too many buildings still use random storeys"
    assert abs(by_id[117823787]["height"] - 202.65) < .01, "Gangnam Finance Center"
    assert by_id[117823787]["levels"] == 45

    if reference is not None:
        old = {b["id"]: b["p"] for b in reference["buildings"]}
        assert {i: b["p"] for i, b in by_id.items()} == old

    seen = set()
    kinds = Counter()

    with REGISTER.open(encoding="utf-8", newline="") as table:
        reader = csv.DictReader(table)

        assert reader.fieldnames == ["way", "storeys", "metres", "category", "built", "overlap"]

        for row in reader:
            key = int(row["way"])
            floors = int(row["storeys"])
            height = float(row["metres"])
            b = by_id[key]

            assert key not in seen
            assert 1 <= floors <= 80 and b["levels"] == floors
            assert float(row["overlap"]) >= .54

            if height > 0:
                assert 2.1 <= height / floors <= 8 and height == b["height"]

            assert row["category"] == b["use"] and row["category"].isascii()
            assert b["built"] == int(row["built"])
            seen.add(key)
            kinds[b["use"]] += 1

    print(len(seen), "linked register rows", kinds.most_common(8))

    for distance in (25, 60, 325):
        subset = [b for b in buildings if b["near"] < distance]
        marked = sum(b["id"] in seen for b in subset)
        supported = sum(bool(b["levels"] or b["height"]) for b in subset)
        print(distance, "m:", len(subset), "total", marked, "linked", supported, "known")


if __name__ == "__main__":
    inspect(json.loads((GEOMETRY / "City.json").read_text(encoding="utf-8")))

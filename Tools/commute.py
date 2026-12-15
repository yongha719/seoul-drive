"""Convert two public TOPIS November workbooks to a small weekday reference table."""
from argparse import ArgumentParser
from hashlib import sha256
import json
from pathlib import Path
from statistics import mean

from openpyxl import load_workbook


ROOT = Path(__file__).resolve().parents[1]
EAST = (1220023400, 1220024100, 1220025300, 1220026100, 1220026900)
WEST = (1220023300, 1220024000, 1220025200, 1220026000, 1220026800)
DIGESTS = {
    "speed": "b722bb8484b173934d645c6e841d9d297ce86d1c3429eeb5b53e0baf5f55e918",
    "volume": "4d31587ba43f928141ab3fcd46ce102aaae216673f37f834db85adbfa89b295c",
}


def sheet(path, kind, road_codes=EAST + WEST, sites=("D-42",)):
    digest = sha256(path.read_bytes()).hexdigest()

    if digest != DIGESTS[kind]:
        raise ValueError(f"Unexpected {kind} workbook. Check the TOPIS release and hour columns.")

    book = load_workbook(path, read_only=True, data_only=True)
    source = book.active if kind == "speed" else book.worksheets[1]
    rows = iter(source.values)
    header = next(rows)

    if kind == "speed":
        assert header[12:36] == tuple(f"~{h:02}시" for h in range(1, 25))
    else:
        assert header[7:31] == tuple(f"{h}시" for h in range(24))

    for row in rows:
        if kind == "volume" and row[4] in sites and row[2] == "평일":
            yield row
        elif kind == "speed" and row[3] in road_codes and row[1] in ("월", "화", "수", "목", "금"):
            yield row

    book.close()


def read_side(volume, speeds, direction, links):
    flow = [row for row in volume if row[5] == direction]
    days = sorted(row[0] for row in flow)
    pieces = [[row for row in speeds if row[3] == link] for link in links]

    assert len(set(days)) == len(days) == 21
    assert all(sorted(row[0] for row in part) == days for part in pieces)
    assert all(row[2] == "테헤란로" for part in pieces for row in part)
    assert all(row[6].startswith("선릉역") == (direction == "유입") for row in flow)

    lengths = [part[0][7] for part in pieces]
    hours = []

    for h in range(24):
        # "18시" for volume and "~19시" for speed both identify 18:00–19:00 KST.
        counts = [row[7 + h] for row in flow]
        values = [mean(row[12 + h] for row in part) for part in pieces]
        assert min(values) > 0 and min(counts) > 0

        time = sum(length / speed * 3.6 for length, speed in zip(lengths, values))
        hours.append({
            "flow": round(mean(counts)),
            "low": min(counts),
            "high": max(counts),
            "linkKph": [round(value, 2) for value in values],
            "seconds": round(time),
            "kph": round(sum(lengths) * 3.6 / time, 2),
        })

    return {"links": links, "metres": lengths, "hours": hours}


def main():
    parser = ArgumentParser()
    parser.add_argument("folder", type=Path, nargs="?", default=ROOT / "SourceData")
    paths = parser.parse_args().folder
    speed_rows = list(sheet(paths / "speed-202611.xlsx", "speed"))
    count_rows = list(sheet(paths / "volume-202611.xlsx", "volume"))
    data = {
        "period": "2026-11",
        "weekdaySamples": 21,
        "site": "D-42",
        "east": read_side(count_rows, speed_rows, "유입", EAST),
        "west": read_side(count_rows, speed_rows, "유출", WEST),
    }
    target = ROOT / "Assets/Resources/Route/Commute.json"
    target.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")

    for side in ("east", "west"):
        for h in (6, 8, 18):
            print(side, h, data[side]["hours"][h])


if __name__ == "__main__":
    main()

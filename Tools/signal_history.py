"""Stream Seoul T-Data SPaT archives and extract only the covered intersections.

Fields and credit are described in Docs/Sources.md. No network access or API
key is needed during a drive. Raw uncompressed days exceed 16 GiB.
"""

import csv
from collections import defaultdict
from dataclasses import dataclass
from pathlib import Path
from hashlib import sha256
from zipfile import ZipFile

import numpy as np

from corridor import local
from seoul_data import PROJECTION
from site_plan import PLAN

SITES = tuple(PLAN)
DAYS = ("20261104", "20261110", "20261118", "20261126")
HOURS = (6, 8, 18)
STATES = {
    b"stop-And-Remain": 0,
    b"protected-Movement-Allowed": 1,
    b"protected-clearance": 2,
    b"permissive-clearance": 2,
    b"permissive-Movement-Allowed": 3,
}
MOVEMENTS = ("STSG", "LTSG", "PDSG")
DIRECTIONS = ("WT", "ET", "NT", "ST", "NE", "SE", "SW", "NW")
TAG = tuple(f"{side}_{kind}" for side in DIRECTIONS for kind in MOVEMENTS)


def coordinates(source: Path):
    nodes = {}

    with (source / "cits-nodes.csv").open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream):
            key = int(row["ITST_ID"])

            if key not in SITES:
                continue

            longitude = float(row["MAP_CTPT_INT_LOT"])
            latitude = float(row["MAP_CTPT_INT_LAT"])
            x, z = local(PROJECTION.transform(longitude, latitude))
            nodes[key] = dict(name=row["ITST_NM"], x=x, z=z)

    if set(nodes) != set(SITES):
        raise ValueError("Missing intersections in the C-ITS map")

    return nodes


def slice_name(day):
    signature = ",".join(str(v) for v in (*sorted(SITES), *HOURS))
    version = sha256(signature.encode()).hexdigest()[:12]

    return f"teheran-spat-{day}-{version}.csv"


def junction_slice(source: Path, day: str, cache: Path):
    """Filter by exact ITST_ID. Keep the small slice under the ignored data root."""
    target = cache / slice_name(day)

    if target.exists() and target.stat().st_size > 3000:
        return target

    cache.mkdir(exist_ok=True, parents=True)
    temp = target.with_suffix(".part")
    archive = source / f"signalPhaseTimeFusion_{day}.zip"
    wanted = {str(value).encode() for value in SITES}

    with ZipFile(archive) as files, temp.open("wb") as output:
        with files.open("signalPhaseTimeFusion.csv") as stream:
            header = next(stream)

            if header.split(b",")[8] != b"ITST_ID":
                raise ValueError(f"Unexpected file layout in {archive.name}")

            output.write(header)

            for line in stream:
                if line.split(b",", 9)[8] in wanted:
                    output.write(line)

    temp.replace(target)

    return target


def read_day(source: Path, day: str, cache: Path):
    target = junction_slice(source, day, cache)
    result = defaultdict(list)
    skipped = 0
    year, month, date = int(day[:4]), int(day[4:6]), int(day[6:])

    with target.open("rb") as f:
        header = next(f).decode("utf-8-sig").strip().split(",")
        keys = [
            (header.index(f"{tag}_STAT_NM"), header.index(f"{tag}_RMDR_CS"))
            for tag in TAG
        ]

        for line in f:
            row = line.split(b",")
            hour = int(row[5])

            if hour not in HOURS:
                continue

            if len(row) != len(header) or tuple(map(int, row[2:5])) != (year, month, date):
                raise ValueError(f"Unexpected signal row in {target.name}")

            # TRSM_TM is the local hhmmss, TRSM_MS the subsecond part.
            # Countdowns are in tenths of seconds, despite the field suffix.
            clock = int(row[6])
            second = clock // 100 % 100 * 60 + clock % 100 + int(row[7]) * .001

            timestamp = (int(row[1]) * .001 + 9 * 3600) % 86400
            skew = abs(timestamp - hour * 3600 - second)

            if clock // 10000 != hour or not 0 <= second < 3600 or skew > 1.5:
                skipped += 1

                continue

            key = int(row[8])
            item = [int(day[-2:]), second]

            for status, remaining in keys:
                amount = int(row[remaining]) if row[remaining] else 0
                value = STATES.get(row[status], -1)

                item.append(value)
                item.append(amount * .1 if 0 < amount < 3000 else -1)

            result[key, hour].append(item)

    if skipped:
        print(f"{day} excluded {skipped} inconsistent timestamps")

    return {key: np.array(values, dtype=np.float64) for key, values in result.items()}


def observations(source: Path, cache: Path, days=DAYS):
    tables = defaultdict(list)

    for day in days:
        for key, values in read_day(source, day, cache).items():
            tables[key].append(values)

    return {key: np.concatenate(parts) for key, parts in tables.items()}


@dataclass
class Stage:
    tag: str
    time: np.ndarray
    color: np.ndarray
    remain: np.ndarray
    date: np.ndarray

    def events(self, state):
        valid = (self.color == state) & (self.remain > 0)

        return self.time[valid] + self.remain[valid]


def channels(table):
    for i, tag in enumerate(TAG):
        colors = table[:, 2 + 2 * i]
        active = colors >= 0

        if np.any(active):
            yield tag, Stage(
                tag,
                table[active, 1],
                colors[active],
                table[active, 3 + 2 * i],
                table[active, 0],
            )

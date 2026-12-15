"""Project the Seoul OA-22228 rank survey onto usable curb lanes.

The sheet's Poi_X/Poi_Y are location hints, sometimes on the opposite side.
Use the road address and station exit to choose a direction. Only the position
along that road comes from the pin. Keep the source and the correction distinct.
"""
from pathlib import Path

import numpy as np
from shapely import Point, contains_xy

from corridor import local
from seoul_data import PROJECTION, SOURCE


# Extract of 택시승차대 목록_20261110.xlsx. Columns are management number,
# longitude, latitude, lane from the address and whether there is a shelter.
RANKS = (
    ("22-011605P", 127.02617, 37.50045, "gangnam-3.S", False),  # 강남대로65길 1
    ("22-010201", 127.03082, 37.49087, "gangnam-3.S", True),   # 강남대로 311
    ("23-051623P", 127.02607, 37.50159, "gangnam-3.N", False),  # 강남대로 438
    ("23-051021", 127.03057, 37.49882, "teheran-4.E", True),   # 테헤란로 116
    ("23-051019", 127.04141, 37.50233, "teheran-4.W", True),   # 테헤란로 231
    ("23-051020", 127.04776, 37.50374, "teheran-4.W", True),   # 327, 선릉역 5번 출구
    ("23-051022", 127.04807, 37.50408, "teheran-4.E", True),   # 332, 선릉역 4번 출구
    ("23-060224", 127.04885, 37.49484, "dogok-3.E", True),     # 도곡로 320
    ("23-041016", 127.05524, 37.49695, "dogok-3.E", True),     # 도곡로 408
)


def verify(source):
    import openpyxl

    book = openpyxl.load_workbook(source, data_only=True, read_only=True)
    records = {row[1]: row for row in list(book.active.values)[2:]}

    book.close()

    for key, lon, lat, lane, shelter in RANKS:
        row = records[key]
        actual = (float(row[7]), float(row[8]), row[4] == "쉘터형")

        if actual != (lon, lat, shelter):
            raise ValueError(f"Review rank {key} on {lane}: {actual}")

    print(f"Matched {len(RANKS)} out of {len(records)} Seoul taxi ranks")


def curb_space(lane, pavement, station):
    # Look beyond the parallel lane for full-depth station lay-bys.
    along = np.arange(-33, 30)
    outward = np.arange(0, 9, .05)
    centers = np.array([lane.at(station + x * lane.axis.sum()) for x in along])
    probes = centers[:, None, :] + lane.right * outward[None, :, None]
    road = contains_xy(pavement, probes[:, :, 0], probes[:, :, 1])
    widths = np.min(np.where(road, 10, outward), axis=1)
    stop = widths[np.abs(along) < 4]
    width = widths[33]

    if width < 1.38 or width > 8 or np.ptp(stop) > .42:
        return None

    shift = width - 1.25
    arriving = max(22, shift * 5.3)
    leaving = max(15, shift * 4.4)
    factor = np.minimum(1 + along / arriving, 1 - along / leaving)
    factor = np.clip(factor, 0, 1)
    edge = widths - shift * factor ** 2 * (3 - 2 * factor)
    swept = edge[(along > -arriving - 1) & (along < leaving + 1)]

    if swept.min() < 1.04:
        return None

    waiting = lane.at(station) + lane.right * (width + .84)

    if any(pavement.contains(Point(waiting + lane.axis * d)) for d in (-2.2, 0, 2.2)):
        return None

    return dict(width=round(float(width), 2), shift=round(float(shift), 2))


def fit_ranks(lanes, pavement, exclusions):
    for key, lon, lat, name, shelter in RANKS:
        pin = local(PROJECTION.transform(lon, lat))
        lane = lanes[name]
        source = pin[0 if lane.along_x else 1]

        for delta in sorted(range(-21, 22), key=abs):
            station = round(source) + delta
            p = Point(lane.at(station))

            if any(tree.query(p, predicate="dwithin", distance=radius).size
                   for tree, radius in exclusions):
                continue

            space = curb_space(lane, pavement, station)

            if space is None:
                continue

            yield key, lane, station, dict(
                rank=key,
                shelter=shelter,
                adjustment=round(float(station - source), 3),
                **space,
            )

            break
        else:
            raise ValueError(f"No clear kerb close to {key} on {name}")


if __name__ == "__main__":
    import sys

    verify(Path(sys.argv[1]) if len(sys.argv) > 1 else SOURCE / "taxi-22228.xlsx")

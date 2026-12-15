"""Convert weekday TOPIS speed links in chain order. +Z east, +X south.

The code list also resolves duplicate start/end names at Seocho intersections.
Use full approach chains only between the listed points. Do not extrapolate
detector counts to roads without counters.
"""
import argparse
from collections import defaultdict
import csv
from itertools import pairwise
import json
from pathlib import Path
from statistics import mean

from commute import EAST, WEST, sheet
from corridor import OUT
from seoul_data import ROOT, SOURCE
from signal_history import HOURS
from site_plan import PLAN


LINKS = {
    "테헤란로": (EAST, WEST[::-1]),
    "강남대로": (
        (1220025000, 1220021000, 1220016200),
        (1220016300, 1220021100, 1220025100),
    ),
    "논현로": (
        (1220026200, 1220022900, 1220019800),
        (1220019900, 1220023000, 1220026300),
    ),
    "선릉로": (
        (1220027600, 1220025800, 1220023100),
        (1220023200, 1220025900, 1220027700),
    ),
    "삼성로": (
        (1220029200, 1220026600, 1220024800),
        (1220024900, 1220026700, 1220029300),
    ),
    "언주로": (
        (1220027400, 1220024600, 1220021400),
        (1220021500, 1220024700, 1220027500),
    ),
    "봉은사로": (
        (1220027300, 1220028300, 1220029100, 1220030100),
        (1220030000, 1220029000, 1220028200, 1220027200),
    ),
    "도곡로": (
        (1220015500, 1220016700, 1220019100, 1220020900, 1220022600),
        (1220022500, 1220020800, 1220019000, 1220016600, 1220015400),
    ),
    "역삼로": (
        (1220019500, 1220020700, 1220022300, 1220023900, 1220025500),
        (1220025400, 1220023800, 1220022200, 1220020600, 1220019400),
    ),
    "서운로": (
        (1210023000, 1210020800, 1210018600),
        (1210018700, 1210020900, 1210023100),
    ),
    "서초대로": ((1210022300,), (1210022200,)),
    "사임당로": ((1210020100,), (1210020000,)),
    "효령로": ((1210018300,), (1210018200,)),
}
# Match the two directed TOPIS chains to physical junctions. The guide
# names follow uninterrupted lanes. Street names change at Gangnam-daero.
STATIONS = {
    "테헤란로": ("테헤란로", "centerZ", (2978, 2207, 2217, 2219, 2212, 2214)),
    "강남대로": ("강남대로", "centerX", (1424, 2978, 2968, 3984)),
    "논현로": ("논현로", "centerX", (3211, 2217, 3049, 3019)),
    "선릉로": ("선릉로", "centerX", (3199, 2212, 3009, 3021)),
    "삼성로": ("삼성로", "centerX", (3002, 2214, 3048, 3022)),
    "언주로": ("언주로", "centerX", (2984, 2219, 2967, 2946)),
    "봉은사로": ("봉은사로", "centerZ", (1424, 3211, 2984, 3199, 3002)),
    "도곡로": ("도곡로", "centerZ", (3984, 3013, 3019, 2946, 3021, 3022)),
    "역삼로": ("역삼로", "centerZ", (2968, 3007, 3049, 2967, 3009, 3048)),
    "서운로": ("서운로", "centerX", (3305, 3054, 3006, 3980)),
    "서초대로": ("테헤란로", "centerZ", (3054, 2978)),
    "사임당로": ("역삼로", "centerZ", (3006, 2968)),
    "효령로": ("도곡로", "centerZ", (3980, 3984)),
}
DETECTOR_POSITION = {
    ("D-42", True): 2317.3834,
    ("D-42", False): 2317.3834,
    ("D-35", True): 671.63,
    ("D-35", False): 865.39,
}
DETECTORS = {
    "테헤란로": ("D-42", "유입", "유출"),
    "강남대로": ("D-35", "유출", "유입"),
}


def average_speed(segments, hour):
    dates = sorted(row[0] for row in segments[0])
    lengths = [part[0][7] for part in segments]
    means = [mean(row[12 + hour] for row in part) for part in segments]

    if min(means) <= 0 or len(set(dates)) != 21:
        raise ValueError("Incomplete weekday sample")

    if not all(sorted(row[0] for row in part) == dates for part in segments):
        raise ValueError("Dates do not match between adjacent links")

    elapsed = sum(metres * 3.6 / kph for metres, kph in zip(lengths, means))

    return dict(
        hour=hour,
        linkKph=[round(speed, 2) for speed in means],
        seconds=round(elapsed),
        kph=round(sum(lengths) * 3.6 / elapsed, 2),
        flow=0,
    )


def compile_direction(name, positive, links, by_link, counts):
    parts = [by_link[link] for link in links]

    for part in parts:
        if not part or not all(row[2] == name for row in part):
            raise ValueError(f"Check road and link IDs for {name}")

    for first, last in pairwise(parts):
        if first[0][5] != last[0][4]:
            raise ValueError(f"Discontinuous {name} chain between {first[0][3]} and {last[0][3]}")

    hours = [average_speed(parts, hour) for hour in HOURS]
    site = ""

    if name in DETECTORS:
        site, forward, backward = DETECTORS[name]
        selected = counts[site, forward if positive else backward]

        if len(selected) != 21 or len(set(row[0] for row in selected)) != 21:
            raise ValueError(f"Missing {site} count row")

        for item in hours:
            values = [row[7 + item["hour"]] for row in selected]
            item.update(flow=round(mean(values)), low=min(values), high=max(values))

    guide, axis, nodes = STATIONS[name]
    stations = [PLAN[node][axis] for node in nodes]

    return dict(
        road=name,
        guide=guide,
        alongX=axis == "centerX",
        positions=stations if positive else stations[::-1],
        detectorAt=DETECTOR_POSITION.get((site, positive), 0),
        positive=positive,
        start=parts[0][0][4],
        end=parts[-1][0][5],
        detector=site,
        links=links,
        metres=[part[0][7] for part in parts],
        lanes=[part[0][8] for part in parts],
        hours=hours,
    )


def export(speed_rows, volume_rows):
    by_link = defaultdict(list)
    counts = defaultdict(list)
    directions = []
    table = []

    for row in speed_rows:
        by_link[row[3]].append(row)

    for row in volume_rows:
        counts[row[4], row[5]].append(row)

    for name, pair in LINKS.items():
        for forward, links in zip((True, False), pair):
            direction = compile_direction(name, forward, links, by_link, counts)
            directions.append(direction)

            for hour in direction["hours"]:
                table.append(dict(
                    road=name,
                    start=direction["start"],
                    end=direction["end"],
                    hour=hour["hour"],
                    metres=sum(direction["metres"]),
                    kph=hour["kph"],
                    seconds=hour["seconds"],
                    detector=direction["detector"],
                    vehiclesPerHour=hour["flow"] or "",
                    min=hour.get("low", ""),
                    max=hour.get("high", ""),
                    linkIds=" ".join(map(str, links)),
                ))

    data = dict(period="2026-11", weekdays=21, directions=directions)
    text = json.dumps(data, ensure_ascii=False, separators=(",", ":"))

    (OUT / "Corridors.json").write_text(text + "\n", encoding="utf-8")

    with (ROOT / "Docs/Corridors.csv").open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=table[0].keys(), lineterminator="\n")
        writer.writeheader()
        writer.writerows(table)

    print(len(by_link), "directional links and", len(counts), "detector directions")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--source", type=Path, default=SOURCE)
    source = parser.parse_args().source
    roads = {link for pair in LINKS.values() for chain in pair for link in chain}
    sites = {site for site, _, _ in DETECTORS.values()}
    speeds = sheet(source / "speed-202611.xlsx", "speed", road_codes=roads)
    volumes = sheet(source / "volume-202611.xlsx", "volume", sites=sites)

    export(speeds, volumes)

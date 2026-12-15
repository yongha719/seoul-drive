"""Compile local surveyed lane cross-sections and explicit movements to district paths."""
import csv
import json
from collections import defaultdict
from pathlib import Path

from corridor import (
    BONGEUNSA, DOGOK, EONJU, GANGNAM, GEOMETRY, NONHYEON, OUT, SAMSUNG, SEOLLEUNG_RO,
    SEOUN, TEHERAN_8, YEOKSAM_RO, streets,
)
from avenues import compile_avenues
from lane_fit import adjust
from lane_expansion import expand
from site_plan import PLAN
from waiting import assign_sequences, refuges, separate_crossings, walking_demand
from street_life import choose_entries, service_areas


def sections():
    path = Path(__file__).with_name("LaneSections.csv")
    groups = defaultdict(list)

    with path.open(encoding="utf8", newline="") as source:
        for row in csv.DictReader(source):
            name = row.pop("key")
            sample = {key: float(value) for key, value in row.items()}
            samples = groups[name]

            if samples and samples[-1]["at"] >= sample["at"]:
                raise ValueError(f"Check lane order {name}, {sample['at']}")

            samples.append(sample)

    return groups


def corridors():
    samples = sections()
    data = []

    def cross(key, road, origin, start, end, speed, south, north, **options):
        data.append(dict(
            key=key, road=road, alongX=True,
            baseline=origin, start=start, end=end, speed=speed,
            spacing=south, reverseSpacing=north, sections=samples.pop(key),
            **options,
        ))

    def arterial(key, road, origin, start, end, speed, east, west, **options):
        data.append(dict(
            key=key, road=road, alongX=False,
            baseline=origin, start=start, end=end, speed=speed,
            spacing=east, reverseSpacing=west, sections=samples.pop(key),
            **options,
        ))

    # Positive X is south. Positive Z is east. All stations are metres in
    # the common district coordinate system, including signed offsets.
    for i, name in enumerate(("teheran", "teheran-2", "teheran-3", "teheran-4")):
        arterial(
            name, "테헤란로", 0, -505, 3189, 13.95, 0, 0,
            rank=i + 1, bus=i == 3, entryOffset=288 if i == 3 else 0,
        )

    cross("gukgiwon", "테헤란로8길", 321, -103, 1070, 9, 78, 82)
    cross("nonhyeon", "논현로", 875, -1000, 1150, 13.85, 67, 73)
    cross("nonhyeon-2", "논현로", 875, -1000, 1150, 13.35, 89, 97, localFeed=True)
    cross("samseong", "삼성로", 2741, -980, 1130, 13.35, 80, 83)
    cross("eonju", "언주로", 1429, -1010, 1150, 13.85, 91, 81)
    cross("seolleung", "선릉로", 2019, -890, 1120, 12.6, 106, 101)
    arterial("yeoksam", "역삼로", 484, -498, 3155, 12.6, 105, 115)
    cross("eonju-2", "언주로", 1429, -1010, 1150, 13.85, 91, 81, localFeed=True)
    cross("seolleung-2", "선릉로", 2019, -890, 1120, 12.6, 106, 101, localFeed=True)
    arterial("yeoksam-2", "역삼로", 484, -498, 3155, 12.6, 105, 115)
    arterial("jinseon", "진선여고", 189, 1925, 2120, 8.7, 70, 79)
    cross("gangnam", "강남대로", -5, -1010, 1168, 13.85, 65, 61)
    cross("gangnam-2", "강남대로", -5, -1010, 1168, 13.35, 66, 69)
    cross("gangnam-left", "강남대로", -5, -164, 126, 9, 86, 90, eastFeed=.115)
    cross("samseong-left", "삼성로", 2741, -151, 129, 9, 88, 76, westFeed=.23)
    cross("gangnam-inner", "강남대로", -5, -164, 126, 9, 86, 90, eastFeed=.105)
    cross(
        "samseong-2", "삼성로", 2741, -980, 1130, 12.6, 74, 69,
        northRight=.112, southRight=.035,
    )
    cross(
        "gangnam-3", "강남대로", -5, -1010, 1168, 13.35, 72, 74,
        northRight=.02, southRight=.085,
    )
    arterial("bongeunsa", "봉은사로", -762, -525, 3137, 13.85, 81, 79)
    arterial("bongeunsa-2", "봉은사로", -762, -525, 3137, 13.35, 91, 96)
    arterial("dogok", "도곡로", 993, -500, 3140, 13.85, 92, 88)
    arterial("dogok-2", "도곡로", 993, -500, 3140, 13.35, 102, 99)
    cross(
        "seoun", "서운로", -325, -946, 1104, 9, 145, 134,
        mergeAt=852, mergeInto="seoun-2.S",
    )
    cross("seoun-2", "서운로", -325, -946, 1104, 8, 159, 152)

    cross(
        "gangnam-bus", "강남대로", -5, -1010, 1168, 11.6, 0, 0,
        bus=True, median=True, fitted=True,
    )

    # Adjacent lanes share station (including direction). A named link
    # survives catalogue reorderings and excludes dedicated turns and BRT.
    curb = {
        "nonhyeon": "nonhyeon-2",
        "eonju": "eonju-2",
        "seolleung": "seolleung-2",
        "samseong": "samseong-2",
        "gangnam": "gangnam-2",
        "gangnam-2": "gangnam-3",
        "bongeunsa": "bongeunsa-2",
        "yeoksam": "yeoksam-2",
        "dogok": "dogok-2",
    }

    for lane in data:
        if lane["key"] in curb:
            lane["curbSide"] = curb[lane["key"]]

    # Keep both surveyed endpoints for the T-junction study.
    samples.pop("coex")

    if samples:
        raise ValueError(f"Unreferenced sections {list(samples)}")

    return data


def widened_approaches():
    # C-ITS lane connections and the measured edge and divider lines.
    # Open the outer stream after the westbound bus boarding area.
    return [
        dict(site=2217, side=0, at=742, width=3.19),
        dict(site=2219, side=0, at=1263, width=3.56),
        dict(site=2219, side=1, at=1535, width=3.65),
        dict(site=2212, side=0, at=1852, width=3.54),
        dict(site=2212, side=1, at=2117, width=4.04),
    ]


def median_turns(road):
    # The two 311 and 216 signs at Yeoksam face opposite ways. Match
    # the west-side bay to the U-turn arrows and the walk restriction.
    signs = {m["id"]: m for m in road["markers"]}
    sign = signs["04-0000243690"]
    arrow = signs["05-0000136283"]

    if sign["k"] != 311 or sign["name"] != "보행신호시" or arrow["k"] != 10:
        raise ValueError("Recheck Yeoksam's U-turn pocket against the current survey")

    return [
        dict(
            site=2217, incoming="teheran.E", outgoing="teheran-4.W",
            at=809, width=3.16, share=.138, sign=sign["id"], walkOnly=True,
        ),
    ]


def turns():
    moves = []

    def connect(
        site, incoming, outgoing, radius, exclusive=False, exit_radius=0, branch=None, *, terminal=False,
    ):
        source = "EWSN".index(incoming[-1])

        if not any(bar["axis"] == source for bar in PLAN[site]["stops"]):
            raise ValueError(f"No approach {incoming} at {site}")

        movement = dict(
            site=site, incoming=incoming, outgoing=outgoing,
            radius=radius, exitRadius=exit_radius, exclusive=exclusive,
        )

        if terminal:
            if not exclusive or branch:
                raise ValueError("A terminal through lane needs its own dedicated turn")

            movement["terminal"] = True

        if branch:
            movement["branchAt"], movement["branchWidth"] = branch

        moves.append(movement)

    def right_turns(site, east, south, radii=(10, 10, 10, 10)):
        connect(site, east + ".E", south + ".S", radii[0])
        connect(site, south + ".S", east + ".W", radii[1])
        connect(site, east + ".W", south + ".N", radii[2])
        connect(site, south + ".N", east + ".E", radii[3])

    # Match only observed arrows on protected approaches. Additional
    # receiving lanes use a separate curve to prevent side-by-side contact.
    connect(2978, "teheran.E", "gangnam.N", 26, True)
    connect(2978, "teheran.W", "gangnam.S", 26, True, 28, (100, 3.03))
    connect(2978, "teheran-4.W", "gangnam-3.N", 5.5, exit_radius=11)
    connect(2978, "teheran-4.E", "gangnam-3.S", 5.1, exit_radius=10)
    # Bus services 341 / 360 have to reach the middle of the avenue.
    # Radius and exit tangent are estimates constrained by the stop line,
    # kerb and the swept body of a 10.66 m coach.
    connect(2978, "teheran.W", "gangnam-bus.S", 19.5, exit_radius=18, branch=(100, 3.03))
    connect(2978, "teheran-4.W", "gangnam-bus.N", 19, exit_radius=20)
    connect(2978, "gangnam-left.S", "teheran-2.E", 23, True, 29)
    connect(2978, "gangnam-left.N", "teheran-2.W", 22, True, 33)
    connect(2978, "gangnam-inner.S", "teheran.E", 19, True, 28)
    connect(2978, "gangnam-inner.N", "teheran.W", 19, True, 28)
    connect(2978, "gangnam-3.S", "teheran-4.W", 7, False, 9)
    connect(2978, "gangnam-3.N", "teheran-4.E", 5.1, False, 8)
    # At Yeoksam only the west approach has a separate protected left.
    connect(2217, "teheran.E", "nonhyeon.N", 22, True)
    connect(2214, "teheran.E", "samseong.N", 23, True)
    connect(2214, "teheran.W", "samseong.S", 23, True)
    connect(2214, "samseong-left.S", "teheran-2.E", 29, True, 29)
    connect(2214, "samseong-left.N", "teheran-2.W", 29, True, 29)
    connect(2214, "samseong-left.S", "teheran.E", 26, True, 29, (-84, 3))
    connect(2214, "samseong-left.N", "teheran.W", 26, True, 29, (104, 3.43))

    # These left-only lanes peel off from the innermost through lane.
    # They continue along the outside of the bus islands. In particular
    # the split south of Woosung precedes the Shinhan Bank crossing.
    connect(1424, "gangnam.S", "bongeunsa.E", 26, True, 32, (-963, 3.05))
    connect(1424, "gangnam.N", "bongeunsa.W", 27, True, 32, (-566, 3.08))
    connect(2968, "yeoksam.E", "gangnam.N", 28, exit_radius=31)
    connect(2968, "yeoksam.W", "gangnam.S", 29, exit_radius=32)
    connect(2968, "gangnam.S", "yeoksam.E", 22, True, 26, (137, 3.03))
    connect(2968, "gangnam.N", "yeoksam.W", 23, True, 27, (934, 3.05))
    connect(3984, "gangnam.S", "dogok.E", 24, True, 32, (621, 3.04))
    connect(3984, "gangnam.N", "dogok.W", 25, True, 32, (1150, 3.10))

    right_turns(2214, "teheran-4", "samseong-3", (10, 11, 12, 12))
    right_turns(2207, "teheran-4", "gukgiwon", (8.5, 9, 9, 9))
    # Yeoksam from Gangnam. Lane 1 in C-ITS is the rightmost,
    # outside the four through lanes. Negative width moves to the curb.
    connect(2217, "teheran-4.E", "nonhyeon-3.S", 11.5, True, branch=(795, -2.81))
    connect(2217, "nonhyeon-3.S", "teheran-4.W", 11)
    connect(2217, "teheran-4.W", "nonhyeon-3.N", 10)
    connect(2217, "nonhyeon-3.N", "teheran-4.E", 11.5)

    for site, road, curb, radius in (
        (2219, "eonju", "eonju-3", 24.5),
        (2212, "seolleung", "seolleung-2", 18.5),
    ):
        right_turns(site, "teheran-4", curb, (9.5, 10.6, 9.5, 10.6))
        connect(site, "teheran.E", road + ".N", radius, True)
        connect(site, "teheran.W", road + ".S", radius, True)

    right_turns(2967, "yeoksam-2", "eonju-3", (8.5, 8.65, 10.4, 10.4))
    right_turns(3009, "yeoksam-2", "seolleung-2", (10.4,) * 4)

    # At Jinheung the westbound fourth lane only turns right. There
    # are three through lanes in each direction beyond the junction.
    connect(3054, "teheran-3.E", "seoun-2.S", 10)
    connect(3054, "seoun-2.S", "teheran-3.W", 10)
    connect(3054, "teheran-4.W", "seoun-2.N", 12.9, True, 13.0, terminal=True)
    connect(3054, "seoun-2.N", "teheran-3.E", 10)

    for road, north, center, south in (
        ("seoun-2", 3305, 3006, 3980),
        ("gangnam-3", 1424, 2968, 3984),
        ("nonhyeon-3", 3211, 3049, 3019),
        ("eonju-3", 2984, 2967, 2946),
        ("seolleung-2", 3199, 3009, 3021),
        ("samseong-3", 3002, 3048, 3022),
    ):
        north_radii = (10, 10, 9, 10) if north == 3305 else (10,) * 4

        right_turns(north, "bongeunsa-3", road, north_radii)

        if center not in (2967, 3009):
            right_turns(center, "yeoksam-2", road)

        # Narrow eastern and western corner returns at Bangbang.
        radii = (8.15, 8.3, 10, 10) if south == 3984 else (10,) * 4

        if south == 3022:
            radii = (10, 9.25, 10, 10)

        right_turns(south, "dogok-3", road, radii)

    connect(3980, "dogok.E", "seoun.N", 16, exit_radius=18)
    connect(3980, "dogok.W", "seoun-2.S", 15, True, 16, terminal=True)

    right_turns(3007, "yeoksam-2", "gukgiwon", (8,) * 4)
    right_turns(3013, "dogok-3", "gukgiwon", (8,) * 4)
    right_turns(3011, "jinseon", "seolleung-2", (7,) * 4)

    return moves


def main():
    pairs = corridors()
    profiles = {
        "봉은사로": BONGEUNSA,
        "도곡로": DOGOK,
        "역삼로": YEOKSAM_RO,
        "언주로": EONJU,
        "삼성로": SAMSUNG,
        "강남대로": GANGNAM,
        "논현로": NONHYEON,
        "선릉로": SEOLLEUNG_RO,
        "서운로": SEOUN,
        "테헤란로8길": TEHERAN_8,
    }
    road = json.loads((GEOMETRY / "Road.json").read_text(encoding="utf8"))
    pavement, _, _ = streets()

    adjust(pairs, road["paint"], profiles)
    expand(pairs, road["paint"], profiles)

    movements = turns()
    widening = widened_approaches()
    waiting = refuges(pairs, road["walks"], pavement, movements, PLAN, widening)
    city = json.loads((GEOMETRY / "City.json").read_text(encoding="utf8"))
    demand = json.loads((GEOMETRY / "StationDemand.json").read_text(encoding="utf8"))

    assign_sequences(waiting)
    walking_demand(waiting, city["points"], demand["stations"])
    separate_crossings(waiting)

    avenues = compile_avenues(pairs, sections()["coex"])
    entries = choose_entries(pairs, road["paint"], pavement)
    services = service_areas(pairs, road, entries, pavement)
    data = dict(
        pairs=pairs, turns=movements, widening=widening,
        reversals=median_turns(road), refuges=waiting,
        avenues=avenues, entries=entries, serviceAreas=services,
    )
    path = OUT / "Lanes.json"
    path.write_text(json.dumps(data, separators=(",", ":"), ensure_ascii=False), encoding="utf8")
    counts = [len(pair["sections"]) for pair in data["pairs"]]

    print(f"{len(counts)} lane pairs, {sum(counts)} sections, {len(data['turns'])} turns, {len(waiting)} refuges, {len(entries)} alley entries")


if __name__ == "__main__":
    main()

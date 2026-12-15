"""Reconstruct representative weekday signal programs from timestamped Seoul SPaT.

The controller does not publish the complete timing plan. A fixed program here is
a fit to samples, including changes to make the simulated paths nonconflicting.
Run test_signal_programs.py, then this file with --source SourceData.
"""

import argparse
import csv
import json
from collections import defaultdict
from pathlib import Path

import numpy as np

from corridor import OUT
from seoul_data import ROOT, SOURCE
from site_plan import PLAN
from signal_history import HOURS, SITES, channels, coordinates, observations

# Local approach order is +Z, -Z, +X, -X, i.e. entering from west, east,
# north, south. Use the actual C-ITS approach for skewed intersections.
GROUPS = {"NT": 10, "ET": 20, "ST": 30, "WT": 40, "NE": 50, "SE": 60, "SW": 70, "NW": 80}
AXES = ("eastbound", "westbound", "southbound", "northbound")


def direction_codes(site):
    if site in (2214, 23048, 3049, 2984, 3021, 2661):
        return "WT", "ET", "NW", "SE"

    if site == 3048:
        return "WT", "ET", "NW", "ST"

    if site == 2967:
        return "SW", "ET", "NT", "ST"

    if site == 2216:
        return "SW", "NE", "NT", "ST"

    if site in (2996, 22996, 2981, 22287, 4911, 22661, 2290, 7748):
        return "SW", "NE", "NW", "SE"

    return "WT", "ET", "NT", "ST"


def connections(source):
    groups = defaultdict(set)
    lanes = set()

    with (source / "cits-lanes.csv").open(encoding="utf-8-sig", newline="") as f:
        for row in csv.DictReader(f):
            key = int(row["ITST_ID"])

            if key in SITES:
                lanes.add((key, int(float(row["LANE_ID"]))))

    with (source / "cits-map.csv").open(encoding="utf-8-sig", newline="") as f:
        for row in csv.DictReader(f):
            key = int(row["ITST_ID"])

            if key not in SITES:
                continue

            lane = int(float(row["LANE_ID"]))
            signal = int(row["SIGNLGROUP_CD"])
            maneuver = row["SIGNL_PERM_MUVR_NM"]

            if (key, lane) not in lanes:
                raise ValueError(f"Unmatched lane {key}/{lane}")

            groups[key, signal, maneuver].add(lane)

    return groups


def estimate_period(hour):
    """Find repeat length from signal status, even when countdowns are unavailable.

    Compare agreement of repeated observations at the same second. Count only
    distinct pairs so that longer sparse candidates do not get free votes.
    """
    candidates = np.arange(55, 241)
    scores = np.zeros(len(candidates))
    count = 0

    for name, movement in hour.items():
        if not name.endswith("_STSG") or not np.any(movement.color == 1):
            continue

        second = np.floor(movement.time).astype(int)
        colors = movement.color.astype(int)
        count += 1

        for index, period in enumerate(candidates):
            keys = (second % period) * 4 + colors
            tally = np.bincount(keys, minlength=period * 4).reshape((-1, 4))
            total = tally.sum(axis=1)
            pairs = np.sum(total * (total - 1))
            agreements = np.sum(tally * (tally - 1))
            scores[index] += agreements / max(1, pairs)

    if not count or scores.max() / count < .75:
        raise ValueError("No consistent cycle in the straight movement samples")

    # Choose the fundamental when a multiple fits equally well.
    best = np.flatnonzero(scores >= scores.max() - .002 * count)

    return int(candidates[best[0]])


def runs(mask):
    if np.all(mask):
        return [(0, len(mask))]

    starts = np.flatnonzero(mask & ~np.roll(mask, 1))
    ends = np.flatnonzero(~mask & np.roll(mask, 1))
    result = []

    for start in starts:
        length = int(np.min((ends - start) % len(mask)))
        result.append((int(start), length))

    return result


def sample_states(windows, period):
    color = np.zeros(period, dtype=np.int8)

    for start, green, clear in windows:
        since = (np.arange(period) - start) % period
        color[since < green] = 1
        color[(since >= green) & (since < green + clear)] = 2

    return color


def status(movement, period):
    second = movement.time.astype(int) % period
    tally = np.zeros((period, 4))

    np.add.at(tally, (second, movement.color.astype(int)), 1)
    tally += .34 * (np.roll(tally, 1, axis=0) + np.roll(tally, -1, axis=0))

    for _ in range(period // 2):
        missing = tally.sum(axis=1) == 0

        if not missing.any():
            break

        neighbors = np.roll(tally, 1, axis=0) + np.roll(tally, -1, axis=0)
        tally[missing] = neighbors[missing] * .5

    return np.argmax(tally, axis=1)


def boundary(movement, period, state, near, tolerance=3.2):
    """Use agreeing countdown endpoints to refine noisy transmission seconds."""
    end = movement.events(state)
    error = (end - near + period / 2) % period - period / 2
    close = error[np.abs(error) <= tolerance]

    if len(close) < 3:
        return near

    return int(round(near + np.median(close)))


def intervals(movement, period):
    if movement is None:
        return []

    signals = status(movement, period)
    walking = movement.tag.endswith("_PDSG")
    mask = signals == 1

    if walking:
        mask |= signals == 3

    # Isolated switches can appear when an adaptive signal shortens a phase.
    for start, duration in runs(~mask):
        if duration <= 3:
            mask[np.arange(start, start + duration) % period] = True

    result = []

    for at, duration in runs(mask):
        if duration < 6 or duration == period:
            continue

        start = boundary(movement, period, 0, at)
        end = boundary(movement, period, 1, at + duration)

        if walking:
            # Pedestrian countdowns include the flashing clearance. Keep its
            # observed start inside this specific window, not across all walks.
            seconds = np.arange(start, end)
            flash = np.flatnonzero(signals[seconds % period] == 3)
            green = int(flash[0]) if len(flash) else round(.45 * len(seconds))
            green = max(3, min(len(seconds) - 2, green))
            tail = end - start - green
        else:
            green = end - start
            tail = 0

            while tail < 6 and signals[(at + duration + tail) % period] == 2:
                tail += 1

            change = boundary(movement, period, 2, end + (tail or 4))
            tail = max(3, min(5, change - end))

        if green >= 3:
            result.append((start % period, green, tail))

    return sorted(result)


def after_clearance(windows, conflicting, period):
    """Trim only the occupied ends of a window and preserve the amber interval."""
    result = []

    for start, green, amber in windows:
        slots = np.arange(green + amber)
        blocked = conflicting[(start + slots) % period]
        first = 0
        last = len(blocked)

        while first < last and blocked[first]:
            first += 1

        while last > first and blocked[last - 1]:
            last -= 1

        if np.any(blocked[first:last]) or last - first < amber + 4:
            raise ValueError(f"Conflicting signal program at {start} {green} {amber}")

        result.append(((start + first) % period, last - first - amber, amber))

    return result


def clean_phases(straight, arrow, period):
    road = np.logical_or(*(sample_states(path, period) for path in straight[:2]))

    for i in (2, 3):
        straight[i] = after_clearance(straight[i], road, period)

    # Right-hand traffic. A left arrow can accompany its own green, but
    # cannot send a car into an oncoming through or perpendicular movement.
    for i in range(4):
        conflict = np.zeros(period, dtype=bool)

        for j in range(4):
            if j != i:
                conflict |= sample_states(straight[j], period) != 0

            if j // 2 != i // 2 and j < i:
                conflict |= sample_states(arrow[j], period) != 0

        arrow[i] = after_clearance(arrow[i], conflict, period)


def permitted_walk(index, candidates, straight, arrow, period):
    blocked = np.zeros(period, dtype=bool)

    for j in range(4):
        if j // 2 != index // 2:
            blocked |= sample_states(straight[j], period) != 0

        # One approach crosses this zebra on entry, another crosses on
        # the left turn exit. The other two turn entirely on the far side.
        turn_conflict = ((3, 1), (2, 0), (0, 3), (1, 2))

        if j in turn_conflict[index]:
            blocked |= sample_states(arrow[j], period) != 0

    result = []

    for start, green, flash in candidates:
        slots = np.arange(start, start + green + flash)
        valid = ~blocked[slots % period]
        segments = runs(np.r_[valid, False])

        for first, length in segments:
            if length < 9:
                continue

            steady = max(4, min(green - first, length - 3, round(.62 * length)))
            result.append(((start + first) % period, steady, length - steady))

    return sorted(result)


def pedestrian_channel(site, index):
    # For a single zebra the reported group can follow the arterial rather
    # than the walking direction. Match to the endpoints in Road.walks.
    remap = {
        (23049, 3): "ET",
        (33009, 3): "ET",
        (23009, 3): "ET",
        (23048, 1): "NE",
    }

    return remap.get((site, index), direction_codes(site)[index])


def fitting_samples(site, hour, table):
    # Two distinct plans occur in the 06:00 hour in southern Seocho. Model
    # the early departure. Score the resulting plan against full held-out hours.
    if site in (20109, 23010, 3010, 1207, 369, 3980, 3983) and hour == 6:
        return table[table[:, 1] < 1800]

    if site == 22212:
        # Later archives for this pole report only stationary red on all
        # channels for the full observation, including pedestrian signals.
        return table[np.isin(table[:, 0], [4, 10])]

    return table


def fitted_program(site, observations, measured):
    hour = dict(channels(observations))
    period = estimate_period(hour)
    sides = direction_codes(site)
    straight = [intervals(hour.get(side + "_STSG"), period) for side in sides]
    arrow = [intervals(hour.get(side + "_LTSG"), period) for side in sides]

    if site == 3305:
        # The west arrow overlaps both perpendicular through signals. Omit
        # that channel until its lane geometry can be positively identified.
        arrow[0] = []

    clean_phases(straight, arrow, period)

    walks = []
    walk_sources = []

    for index in range(4):
        key = pedestrian_channel(site, index) + "_PDSG"
        sampled = intervals(hour.get(key), period)
        safe = permitted_walk(index, sampled, straight, arrow, period)
        source = key if measured and safe else ""

        if not safe and straight[index]:
            # A zebra without a usable SPaT field can still be present on the
            # side street. Open it in the parallel through phase only.
            aligned = [
                ((at + 2) % period, max(5, duration // 3), duration - 3 - max(5, duration // 3))
                for at, duration, _ in straight[index] if duration >= 14
            ]
            safe = permitted_walk(index, aligned, straight, arrow, period)

        walks.append(safe)
        walk_sources.append(source)

    return period, straight, arrow, walks, walk_sources


def as_json(windows):
    return [dict(at=at, green=green, clear=clear) for at, green, clear in windows]


def describe(windows):
    return " ".join(f"{at}+{green}+{clear}" for at, green, clear in windows)


def score(movement, windows, period):
    if movement is None:
        return 0, 0

    reference = sample_states(windows, period)
    observed = movement.color
    elapsed = movement.time.astype(int) % period

    if movement.tag.endswith("_PDSG"):
        observed = np.where(observed == 3, 2, observed)

    correct = int(np.sum(observed == reference[elapsed]))

    return correct, len(observed)


def build(tables, nodes, groups):
    profiles = []
    rows = []
    totals = defaultdict(lambda: [0, 0])

    for site in SITES:
        node = nodes[site]
        profile = dict(id=site, x=node["x"], z=node["z"], **PLAN[site], days=[])
        profiles.append(profile)

        for hour in HOURS:
            source = site
            table = fitting_samples(site, hour, tables[site, hour])
            period, straight, arrow, walks, walk_sources = fitted_program(site, table, True)
            history = dict(channels(table))
            data = dict(hour=hour, seconds=period, source=source, approaches=[])

            profile["days"].append(data)

            for i, side in enumerate(direction_codes(site)):
                lanes = GROUPS[side]
                left = len(groups[site, lanes, "maneuverLeftAllowed"])
                thru = len(groups[site, lanes, "maneuverStraightAllowed"])
                approach = dict(
                    straight=as_json(straight[i]),
                    turn=as_json(arrow[i]),
                    walk=as_json(walks[i]),
                    leftLanes=left,
                    throughLanes=thru,
                )
                data["approaches"].append(approach)

                if not (straight[i] or arrow[i] or walks[i]):
                    continue

                row = dict(
                    id=site,
                    name=node["name"],
                    x=node["x"],
                    z=node["z"],
                    hour=hour,
                    seconds=period,
                    source=source,
                    observedDays=len(set(table[:, 0])),
                    observedPackets=len(table),
                    excludedPackets=len(tables[site, hour]) - len(table),
                    approach=AXES[i],
                    group=side,
                    throughLanes=thru,
                    leftLanes=left,
                    through=describe(straight[i]),
                    arrow=describe(arrow[i]),
                    walk=describe(walks[i]),
                    walkChannel=walk_sources[i],
                )
                rows.append(row)

                for name, tag, windows in (
                    ("through", side + "_STSG", straight[i]),
                    ("arrow", side + "_LTSG", arrow[i]),
                    ("walk", walk_sources[i], walks[i]),
                ):
                    signal = history.get(tag) if windows else None
                    hits, count = score(signal, windows, period)
                    row[f"{name}Samples"] = count
                    row[f"{name}Matches"] = hits
                    totals[name][0] += hits
                    totals[name][1] += count

    for name, (hits, count) in totals.items():
        print(f"{name} agreement with fitting samples {hits}/{count} ({100 * hits / count:.2f}%)")

    return dict(sites=profiles), rows


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--source", type=Path, default=SOURCE)
    args = parser.parse_args()
    source = args.source
    nodes = coordinates(source)
    tables = observations(source, source)
    result, rows = build(tables, nodes, connections(source))

    with (ROOT / "Docs/Signals.csv").open("w", encoding="utf-8-sig", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(rows[0]), lineterminator="\n")

        writer.writeheader()
        writer.writerows(rows)

    with (OUT / "Signals.json").open("w", encoding="utf-8", newline="") as f:
        # One record per junction to keep changes local and reviewable.
        lines = [json.dumps(item, separators=(",", ":")) for item in result["sites"]]
        f.write('{"sites":[\n' + ",\n".join(lines) + "\n]}\n")

    print(f"{sum(len(data) for data in tables.values())} packets across {len(tables)} observed site-hours")


if __name__ == "__main__":
    main()

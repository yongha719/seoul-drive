"""Check observations against the exported TOPIS directions and compute errors."""

from argparse import ArgumentParser
from collections import defaultdict
import csv
import json
from math import isclose
from pathlib import Path
from statistics import mean

from flow_report import HOURS, ROOT


def reference_links():
    source = ROOT / "Assets/Resources/Route/Corridors.json"
    data = json.loads(source.read_text(encoding="utf8"))
    links = {}

    for road in data["directions"]:
        sign = 1 if road["positive"] else -1
        position = road["detectorAt"]

        for i, code in enumerate(road["links"]):
            a, b = road["positions"][i:i + 2]
            hit = road["detector"] and (position - a) * sign >= 0 and (b - position) * sign > 0

            for sample in road["hours"]:
                key = sample["hour"], code

                if key in links:
                    raise ValueError(f"Non-unique link {key}")

                links[key] = dict(
                    hour=sample["hour"],
                    link=code,
                    road=road["road"],
                    sign=sign,
                    metres=road["metres"][i],
                    kph=sample["linkKph"][i],
                    detector=road["detector"] if hit else "",
                    target=sample["flow"] if hit else 0,
                )

    return links


def verify(row, ref):
    entries = int(row["entries"])
    exits = int(row["exits"])
    elapsed = float(row["travelSeconds"])

    if int(row["seconds"]) < 900 or not 0 < exits <= entries or not elapsed > 0:
        raise ValueError(f"Insufficient observation for {ref}")

    observed = ref["metres"] * 3.6 * exits / elapsed

    if not isclose(observed, float(row["travelKph"]), abs_tol=.006):
        raise ValueError(f"Link speed does not match the trip durations at {ref}")

    if not (
        row["road"] == ref["road"]
        and int(row["sign"]) == ref["sign"]
        and int(row["metres"]) == ref["metres"]
        and float(row["targetKph"]) == ref["kph"]
        and row["detector"] == ref["detector"]
        and int(row["targetPerHour"]) == ref["target"]
    ):
        raise ValueError(f"Unexpected reference at {ref}")

    measured = float(row["observedPerHour"])
    coaches = float(row["coachPerHour"])

    if not 0 <= coaches <= measured or (measured > 0) != bool(ref["detector"]):
        raise ValueError(f"Inconsistent counts at {ref}")


def gather(rows, reference):
    observations = defaultdict(list)
    seen = set()
    seeds = set()

    for row in rows:
        key = HOURS[row["density"]], int(row["link"])
        unique = key, int(row["seed"])

        if unique in seen or key not in reference:
            raise ValueError(f"Duplicate or unknown trial {unique}")

        verify(row, reference[key])
        seen.add(unique)
        seeds.add(unique[1])
        observations[key].append(row)

    if len(seeds) < 3 or len(seen) != len(reference) * len(seeds):
        raise ValueError("Need all links for each density and at least three seeds")

    return observations


def compare(rows):
    reference = reference_links()
    observations = gather(rows, reference)
    corridors = defaultdict(list)
    links = []
    speeds = []
    counts = []
    completed = 0
    entered = 0

    for key, ref in reference.items():
        record = observations[key]
        exits = sum(int(row["exits"]) for row in record)
        elapsed = sum(float(row["travelSeconds"]) for row in record)
        distance = ref["metres"]
        kph = 3.6 * distance * exits / elapsed
        address = dict(hour=ref["hour"], road=ref["road"], sign=ref["sign"])
        sample = dict(**address, target=ref["kph"], actual=kph, link=ref["link"], metres=distance)

        links.append(sample)
        corridors[ref["road"], ref["sign"], ref["hour"]].append(sample)
        completed += exits
        entered += sum(int(row["entries"]) for row in record)

        if not ref["detector"]:
            continue

        seconds = sum(int(row["seconds"]) for row in record)
        rates = [float(row["observedPerHour"]) for row in record]

        def weighted(field):
            return sum(float(row[field]) * int(row["seconds"]) for row in record) / seconds

        observed = weighted("observedPerHour")
        target = ref["target"]
        counts.append(dict(
            **address,
            detector=ref["detector"],
            target=target,
            actual=observed,
            min=min(rates),
            max=max(rates),
            coaches=weighted("coachPerHour"),
            error=100 * (observed / target - 1),
        ))

    for (road, sign, hour), chain in corridors.items():
        distance = sum(link["metres"] for link in chain)

        def pace(field):
            return distance / sum(link["metres"] / link[field] for link in chain)

        speeds.append(dict(road=road, sign=sign, hour=hour, target=pace("target"), actual=pace("actual")))

    def error(records):
        return mean(abs(item["target"] - item["actual"]) for item in records)

    return dict(
        samples=len(rows),
        entered=entered,
        finished=completed,
        linkMae=error(links),
        corridorMae=error(speeds),
        countMape=mean(abs(item["error"]) for item in counts),
        counts=counts,
        corridors=speeds,
        links=links,
    )


def load(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        return compare(list(csv.DictReader(stream)))


def main():
    cli = ArgumentParser(description=__doc__)

    cli.add_argument("file", type=Path)
    cli.add_argument("--json", type=Path)
    args = cli.parse_args()
    result = load(args.file)

    print(
        f"Count MAPE {result['countMape']:.2f}%, "
        f"directional corridor MAE {result['corridorMae']:.2f} km/h, "
        f"link MAE {result['linkMae']:.2f} km/h"
    )

    for count in result["counts"]:
        print(
            f"{count['detector']} {count['hour']:02d} {count['sign']:+d} "
            f"{count['target']} vs {count['actual']:.1f}, {count['error']:+.1f}%"
        )

    if args.json:
        args.json.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf8")


if __name__ == "__main__":
    main()

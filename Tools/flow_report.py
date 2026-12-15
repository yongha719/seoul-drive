"""Compare the actual D-42 passage counter and five link estimates to TOPIS."""
from argparse import ArgumentParser
import csv
import json
from pathlib import Path
from statistics import mean


ROOT = Path(__file__).resolve().parents[1]
HOURS = {"Light": 6, "Normal": 8, "Busy": 18}
SECTIONS = ("gangnam", "gukgiwon", "yeoksam", "centerfield", "seolleung")


def travel_summary(sample, distances):
    observed_lengths = (326, 554, 555, 589, 722)
    finished = [0] * len(SECTIONS)
    elapsed = [0.0] * len(SECTIONS)
    entered = 0
    keys = set()

    for row in sample:
        link = int(row["link"])
        key = (row["seed"], link)
        total = int(row["entered"])
        completed = int(row["finished"])
        seconds = float(row["travelSeconds"])

        if not 0 <= link < len(SECTIONS) or key in keys:
            raise ValueError(f"Unexpected or duplicate section {key}")

        if not 0 < completed <= total or not seconds > 0:
            raise ValueError(f"Invalid sample size or time at {key}")

        kph = observed_lengths[link] * 3.6 * completed / seconds

        if abs(kph - float(row["kph"])) > .002:
            raise ValueError(f"Recomputed speed does not agree at {key}")

        keys.add(key)
        entered += total
        finished[link] += completed
        elapsed[link] += seconds

    if not keys or len(keys) != len(SECTIONS) * len({seed for seed, link in keys}):
        raise ValueError("A journey trial is missing sections")

    # Sum travel times to preserve the weight of each observed passage.
    link_speeds = [
        length * 3.6 * n / seconds
        for length, n, seconds in zip(observed_lengths, finished, elapsed)
    ]
    travel_time = sum(3.6 * length / kph for length, kph in zip(distances, link_speeds))

    return {
        "entered": entered,
        "finished": sum(finished),
        "kph": round(3.6 * sum(distances) / travel_time, 2),
        "link_kph": [round(kph, 2) for kph in link_speeds],
    }


def summary(report, reference):
    with report.open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream))

    keys = set()

    for entry in rows:
        key = entry["seed"], entry["density"], entry["direction"]

        if key in keys or int(entry["seconds"]) < 900:
            raise ValueError(f"Expected independent 15-minute trials, got {key}")

        keys.add(key)

        hourly = 3600 * int(entry["hits"]) / int(entry["seconds"])

        if abs(hourly - float(entry["hourly"])) > .06:
            raise ValueError(f"Unexpected D-42 conversion for {key}")

    if len(rows) < 18 or len(rows) != 6 * len({key[0] for key in keys}):
        raise ValueError("Supply all three densities and both directions for each seed")

    timings = report.with_name(report.stem + "-travel.csv")
    passages = []

    if timings.exists():
        with timings.open(encoding="utf-8-sig", newline="") as stream:
            passages = list(csv.DictReader(stream))

        trials = {(r["seed"], r["density"], r["direction"]) for r in passages}

        if keys != trials:
            raise ValueError("Passage times and detector counts must describe the same trials")

    for label, hour in HOURS.items():
        for direction in ("east", "west"):
            sample = [r for r in rows if (r["density"], r["direction"]) == (label, direction)]
            side = reference[direction]
            actual = side["hours"][hour]
            distances = side["metres"]

            completed = [r for r in passages if (r["density"], r["direction"]) == (label, direction)]
            travel = travel_summary(completed, distances) if passages else None

            def average(key):
                return mean(float(r[key]) for r in sample)

            # Same length-weighted harmonic aggregation as Tools/commute.py.
            kph = [average(name) for name in SECTIONS]
            seconds = sum(3.6 * length / speed for length, speed in zip(distances, kph))
            speed = 3.6 * sum(distances) / seconds
            count = average("hourly")
            flow_error = 100 * (count / actual["flow"] - 1)
            speed_error = speed - actual["kph"]

            yield {
                "density": label,
                "hour": hour,
                "direction": direction,
                "sample_count": len(sample),
                "passages": travel,
                "target_flow": actual["flow"],
                "hourly": round(count, 1),
                "error_percent": round(flow_error, 2),
                "target_kph": actual["kph"],
                "kph": round(speed, 2),
                "error_kph": round(speed_error, 2),
                "target_seconds": actual["seconds"],
                "seconds": round(seconds),
                "stopped_percent": round(average("stoppedPercent"), 2),
                "link_kph": [round(s, 2) for s in kph],
                "link_errors": [round(v - want, 2) for v, want in zip(kph, actual["linkKph"])],
            }


def compare(path, ref):
    rows = list(summary(path, ref))
    counts = mean(abs(v["error_percent"]) for v in rows)
    speed = mean(abs(v["error_kph"]) for v in rows)
    error = mean(abs(n) for v in rows for n in v["link_errors"])

    print(f"{path.name}: flow MAPE {counts:.2f}%, speed MAE {speed:.2f} km/h, links MAE {error:.2f} km/h")

    for v in rows:
        print(
            f"{v['hour']:02d} {v['direction']}  {v['hourly']:.1f} ({v['error_percent']:+.1f}%)  "
            f"{v['kph']:.2f} ({v['error_kph']:+.2f})  {v['seconds']} s"
        )

    if rows and rows[0]["passages"]:
        timing = mean(abs(v["passages"]["kph"] - v["target_kph"]) for v in rows)
        completed = sum(v["passages"]["finished"] for v in rows)
        entered = sum(v["passages"]["entered"] for v in rows)
        kph = ", ".join(str(v["passages"]["kph"]) for v in rows)

        print(f"  Complete passenger-car links {completed}/{entered}, MAE {timing:.2f} km/h, speeds {kph}")

    return rows


if __name__ == "__main__":
    parser = ArgumentParser()
    parser.add_argument("paths", nargs="*", type=Path)
    parser.add_argument("--save", type=Path)
    args = parser.parse_args()
    source = ROOT / "Assets/Resources/Route/Commute.json"
    reference = json.loads(source.read_text(encoding="utf8"))
    reports = args.paths or [ROOT / f"Docs/Flow-v{v}.csv" for v in (1, 2)]
    result = {report.stem: compare(report, reference) for report in reports}

    if args.save:
        args.save.write_text(json.dumps(result, indent=2) + "\n", encoding="utf8")

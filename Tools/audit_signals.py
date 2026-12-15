"""Compare the shipping profiles to other days, without refitting the clock."""

import argparse
import csv
import json
from collections import defaultdict
from pathlib import Path

from corridor import OUT
from seoul_data import ROOT, SOURCE
from signal_history import DAYS, HOURS, channels, observations
from signal_programs import direction_codes, score

HELD_OUT = ("20261120", "20261123")


def evaluate(source, dates):
    if any(day in DAYS for day in dates):
        raise ValueError("Do not use fitting dates for this audit")

    schedule = json.loads((OUT / "Signals.json").read_text(encoding="utf-8"))
    tables = observations(source, source, dates)
    result = []
    micros = defaultdict(lambda: [0, 0])

    for site in schedule["sites"]:
        key = site["id"]

        for program in site["days"]:
            selected = program["hour"]
            period = program["seconds"]

            if (key, selected) not in tables or program["source"] != key:
                continue

            table = tables[key, selected]
            data = dict(channels(table))
            row = dict(id=key, hour=selected, packets=len(table))

            for name, field in (("straight", "STSG"), ("turn", "LTSG")):
                hits = 0
                count = 0

                for side, entry in zip(direction_codes(key), program["approaches"]):
                    windows = [(w["at"], w["green"], w["clear"]) for w in entry[name]]

                    if not windows:
                        continue

                    correct, n = score(data.get(f"{side}_{field}"), windows, period)
                    hits += correct
                    count += n

                row[name + "Matches"] = hits
                row[name + "Samples"] = count
                micros[selected, name][0] += hits
                micros[selected, name][1] += count
                micros[0, name][0] += hits
                micros[0, name][1] += count

            result.append(row)

    print(f"Observed {len(result)} site-hours across {sum(row['packets'] for row in result)} usable packets")

    for hour in (*HOURS, 0):
        for name in ("straight", "turn"):
            hits, count = micros[hour, name]
            print(f"{hour or 'all'} {name} {hits}/{count} {100 * hits / max(1, count):.2f}%")

    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser()

    parser.add_argument("--source", type=Path, default=SOURCE)
    rows = evaluate(parser.parse_args().source, HELD_OUT)

    with (ROOT / "Docs/SignalValidation.csv").open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=list(rows[0]), lineterminator="\n")

        writer.writeheader()
        writer.writerows(rows)

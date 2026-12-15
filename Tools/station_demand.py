"""Match November station hours against daily cards before baking passenger flows."""

import csv
import json
from collections import Counter, defaultdict
from datetime import date
from pathlib import Path

from corridor import GEOMETRY
from seoul_data import SOURCE


MONTH = "202611"
HOURS = (6, 8, 18)
DAYS = {(2026, 11, n) for n in range(1, 31)}
WEEKDAYS = {key for key in DAYS if date(*key).weekday() < 5}
REPORT = Path(__file__).resolve().parents[1] / "Docs" / "StationDemand.csv"


def station_totals(city):
    return Counter(item["station"] for item in city["points"] if item["kind"] == "subway_entrance")


def daily_totals(source, names):
    dates = defaultdict(dict)

    with (source / f"station-day-{MONTH}.csv").open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream):
            station = row["역명"].partition("(")[0]

            if station not in names:
                continue

            key = station, row["노선명"]
            text = row["사용일자"]
            day = (int(text[:4]), int(text[4:6]), int(text[6:]))

            if day in dates[key]:
                raise ValueError(f"Duplicate station date for {key} on {day}")

            dates[key][day] = int(row["승차총승객수"]), int(row["하차총승객수"])

    return dates


def reconcile(profile, dates):
    if dates.keys() != DAYS:
        raise ValueError("Incomplete station date coverage")

    if len(profile) != 24:
        raise ValueError("Missing station hours")

    for side in (0, 1):
        hourly = sum(item[side] for item in profile)
        daily = sum(count[side] for count in dates.values())

        if hourly != daily:
            raise ValueError(f"Hourly and daily totals differ on side {side}: {hourly} vs {daily}")


def estimate(profile, dates, hour):
    # The monthly hourly profile includes weekends. Scale by the share of
    # card activity observed on weekdays, separately for entries and exits.
    values = {}

    for side, direction in enumerate(("enter", "exit")):
        total = sum(count[side] for count in dates.values())
        weekdays = sum(dates[day][side] for day in WEEKDAYS)
        window = profile[hour][side]

        values[direction + "Month"] = window
        values[direction + "All"] = total
        values[direction + "Weekdays"] = weekdays
        values[direction + "PerHour"] = round(window * weekdays / (total * len(WEEKDAYS)), 2)

    return values


def load(source, names):
    daily = daily_totals(source, names)
    verified = set()
    rows = []

    # OA-12252's official CSV preserves terminal zeros lost in the preview.
    with (source / f"ridership-{MONTH}.csv").open(encoding="cp949", newline="") as stream:
        for row in csv.DictReader(stream):
            station = row["지하철역"].partition("(")[0]

            if row["사용월"] != MONTH or station not in names:
                continue

            key = station, row["호선명"]

            if key in verified:
                raise ValueError(f"Duplicate station on one line {key}")

            profile = []

            for hour in range(24):
                label = f"{hour:02d}시-{hour + 1:02d}시"
                profile.append((
                    int(row[f"{label} 승차인원"] or 0),
                    int(row[f"{label} 하차인원"] or 0),
                ))

            reconcile(profile, daily[key])
            verified.add(key)

            for hour in HOURS:
                values = estimate(profile, daily[key], hour)
                rows.append(dict(station=station, line=key[1], hour=hour, **values))

    if verified != daily.keys() or {key[0] for key in verified} != names.keys():
        raise ValueError("Some station lines were not verified against both tables")

    return rows


def main(source=SOURCE):
    city = json.loads((GEOMETRY / "City.json").read_bytes())
    names = station_totals(city)
    rows = load(source, names)
    stations = []

    with REPORT.open("w", newline="", encoding="utf-8") as stream:
        writer = csv.DictWriter(stream, fieldnames=rows[0].keys(), lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)

    for name, gates in sorted(names.items()):
        hours = []

        for hour in HOURS:
            records = [item for item in rows if item["station"] == name and item["hour"] == hour]
            entries = sum(item["enterPerHour"] for item in records)
            exits = sum(item["exitPerHour"] for item in records)

            hours.append(dict(hour=hour, enter=round(entries, 2), exit=round(exits, 2)))

        stations.append(dict(name=name, gates=gates, hours=hours))

    data = dict(period=MONTH, stations=stations)
    output = GEOMETRY / "StationDemand.json"

    output.write_text(json.dumps(data, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    print(len(rows) // len(HOURS), "line-stations verified across", len(DAYS), "dates")
    print(len(names), "stations with", sum(names.values()), "numbered exits")


if __name__ == "__main__":
    main()

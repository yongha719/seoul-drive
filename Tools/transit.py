"""Join Seoul's route order, individual stop visits and card transactions."""

import argparse
import csv
import io
import json
import zipfile
from collections import Counter, defaultdict
from datetime import date
from pathlib import Path

import openpyxl

from corridor import OUT, local
from seoul_data import PROJECTION, ROOT, SOURCE

MONTH = "202611"
WEEKS = (261109, 261116, 261123, 261130, 261207, 261214)
HOURS = (6, 8, 18)
TEHERAN = (146, 341, 360, 740)
GANGNAM = (140, 400, 402, 420, 421, 440, 441, 452, 470, 741)

# Each approach is a separate platform. Retain only the services whose
# playable itinerary actually uses this stop in the modelled direction.
PLATFORMS = {
    22011: ("gangnam-bus.S", GANGNAM),
    22009: ("gangnam-bus.S", GANGNAM + (341,)),
    22007: ("gangnam-bus.S", GANGNAM + (341,)),
    22008: ("gangnam-bus.N", GANGNAM),
    22010: ("gangnam-bus.N", GANGNAM),
    22012: ("gangnam-bus.N", GANGNAM + (360,)),
    22167: ("teheran-4.W", (146, 740)),
    22168: ("teheran-3.W", (740,)),
    22166: ("seoun-2.N", (146,)),
    22164: ("seoun-2.N", (146,)),
}


# Two representative stops in service order. The board can name a
# downstream landmark outside the current driving district.
BOARDS = {
    (146, "E"): ((23259, "선릉역"), (23251, "삼성역")),
    (146, "W"): ((23218, "선릉역"), (22167, "강남역")),
    (341, "E"): ((23251, "삼성역"), (24146, "잠실역")),
    (341, "W"): ((22009, "강남역"), (22003, "양재역")),
    (360, "E"): ((23259, "선릉역"), (24146, "잠실역")),
    (360, "W"): ((22012, "강남역"), (22019, "고속터미널")),
    (740, "E"): ((23259, "선릉역"), (23201, "삼성역")),
    (740, "W"): ((22167, "강남역"), (22170, "교대역")),
}
NORTH = {
    400: (3196, "한강진역"),
    420: (2203, "장충동"),
    421: (3285, "한남역"),
    440: (23125, "도산공원"),
    452: (22019, "고속터미널"),
    470: (1014, "종로2가"),
    741: (1014, "종로2가"),
}
SOUTH = {
    400: (22342, "양재역"),
    402: (23323, "매봉역"),
    420: (23331, "한티역"),
}

for service in GANGNAM:
    BOARDS[service, "N"] = ((22012, "강남역"), NORTH.get(service, (22016, "신사역")))
    BOARDS[service, "S"] = ((22009, "강남역"), SOUTH.get(service, (22003, "양재역")))


def front_board(trip, timetable):
    number = trip["number"]
    direction = trip["origin"][-1]
    stops = BOARDS[number, direction]
    previous = timetable[number, trip["calls"][0]][0] - 1

    for station, label in stops:
        sequence, title = timetable[number, station]

        if label not in title or sequence <= previous:
            raise ValueError(f"Line {number} {direction} does not call at {label} in this order")

        previous = sequence

    return "  ".join(label for _, label in stops)


def sheet(path):
    book = openpyxl.load_workbook(path, read_only=True, data_only=True)

    try:
        rows = book.active.values
        next(rows)

        yield from rows
    finally:
        book.close()


def route_nodes(source):
    stops = {}
    services = {}
    permitted = {}
    names = {}
    timetable = {}
    lines = {str(line) for line in TEHERAN + GANGNAM}

    for node, ars, title, lon, lat, _ in sheet(source / f"bus-stops-{MONTH}.xlsx"):
        names[str(node)] = title
        x, z = local(PROJECTION.transform(lon, lat))

        if int(ars) in PLATFORMS:
            lane, routes = PLATFORMS[int(ars)]
        elif abs(x) <= 45 and 75 <= z <= 2690:
            lane = "teheran-4.E" if x > 0 else "teheran-4.W"
            routes = TEHERAN
        else:
            continue

        stops[str(node)] = dict(id=int(ars), name=title, lane=lane, x=x, z=z, lines=[])
        permitted[str(node)] = {str(number) for number in routes}

    for code, route, order, node, ars, *_ in sheet(source / f"bus-routes-{MONTH}.xlsx"):
        node = str(node)

        if route in lines and node in names:
            timetable[int(route), int(ars)] = int(order), names[node]

        if node not in stops or route not in permitted[node]:
            continue

        assert int(ars) == stops[node]["id"]
        services[str(code), node] = (int(route), int(order))

    selected = {node for _, node in services}
    assert len(services) == 115 and len(selected) == 22, "Check the route changes"

    return {key: stops[key] for key in sorted(selected)}, services, timetable


def time_series(source, file_type, nodes):
    visits = Counter()
    workdays = Counter()
    dates = set()
    rows_seen = set()

    for version in WEEKS:
        path = source / f"bus-{file_type}-{version}.zip"

        with zipfile.ZipFile(path) as archive:
            name = next(item for item in archive.namelist() if item.lower().endswith(".csv"))

            with archive.open(name) as data:
                reader = csv.reader(io.TextIOWrapper(data, encoding="cp949", newline=""))
                columns = next(reader)

                for hour in HOURS:
                    assert columns[4 + hour].endswith(f"{hour:02d}시")

                for row in reader:
                    day, route, node = row[:3]

                    if not day.startswith(MONTH) or node not in nodes:
                        continue

                    stamp = (day, route, node, row[28])
                    assert stamp not in rows_seen, stamp
                    rows_seen.add(stamp)
                    dates.add(day)
                    weekday = date.fromisoformat(day).weekday() < 5

                    for hour in HOURS:
                        key = route, node, hour
                        value = int(row[4 + hour] or 0)

                        visits[key] += value

                        if weekday:
                            workdays[key] += value

    assert len(dates) == 30
    assert sum(date.fromisoformat(day).weekday() < 5 for day in dates) == 21

    return visits, workdays


def passenger_totals(source, services):
    monthly = defaultdict(Counter)
    routes = {(str(value[0]), node): code for (code, node), value in services.items()}
    path = source / f"bus-passengers-{MONTH}.csv"

    with path.open(encoding="cp949", newline="") as file:
        reader = csv.reader(file)
        header = next(reader)

        for hour in HOURS:
            assert header[6 + hour * 2].endswith("시승차총승객수")
            assert header[7 + hour * 2].endswith("시하차총승객수")

        for row in reader:
            month, number, _, node = row[:4]

            if (number, node) not in routes or month != MONTH:
                continue

            code = routes[number, node]

            for hour in HOURS:
                group = monthly[code, node, hour]

                group["on"] += int(row[6 + 2 * hour] or 0)
                group["off"] += int(row[7 + 2 * hour] or 0)

    return monthly


# An itinerary starts when a service enters the simulated district. At
# the last served kerb before a junction, the driver starts looking for a
# gap to reach the assigned approach. Approach choices are inferred, while
# the sequence of stops and all sample counts come from the releases.
WESTBOUND = {
    146: (22167, 3054, "teheran-4.W", "seoun-2.N"),
    341: (23283, 2978, "teheran.W", "gangnam-bus.S"),
    360: (23284, 2978, "teheran-4.W", "gangnam-bus.N"),
    740: (22167, 3054, "teheran-3.W", "teheran-3.W"),
}


def itineraries(stops):
    legs = defaultdict(list)

    for stop in stops:
        for service in stop["lines"]:
            number = service["number"]
            origin = stop["lane"]

            if number in TEHERAN and origin != "teheran-4.E":
                origin = "teheran-4.W"

            legs[number, origin].append((service["sequence"], stop["id"]))

    for (number, origin), visits in sorted(legs.items()):
        order, ids = zip(*sorted(visits))
        assert order == tuple(range(order[0], order[0] + len(ids))), (number, origin, order)

        trip = dict(number=number, origin=origin, calls=ids)

        if origin == "teheran-4.W":
            after, site, incoming, outgoing = WESTBOUND[number]
            assert after in ids
            trip.update(after=after, site=site, incoming=incoming, outgoing=outgoing)

        yield trip


def build(source):
    stops, services, timetable = route_nodes(source)
    trips, weekday_trips = time_series(source, "service", stops)
    riders, weekday_riders = time_series(source, "entries", stops)
    cards = passenger_totals(source, services)
    summary = []

    for (code, node), (number, order) in sorted(services.items()):
        stop = stops[node]
        line = dict(number=number, sequence=order, hours=[])

        for hour in HOURS:
            key = code, node, hour
            board = weekday_riders[key]
            buses = weekday_trips[key]
            alight = cards[key]["off"]

            assert trips[key] >= buses and (buses or board == 0), (key, number, stop)
            assert trips[key] or not (riders[key] or alight), (key, number, stop)
            assert riders[key] == cards[key]["on"], (key, riders[key], cards[key]["on"])
            line["hours"].append(dict(
                hour=hour,
                buses=buses,
                board=board,
                monthBuses=trips[key],
                alight=alight,
            ))
            summary.append((
                stop["id"], stop["name"], number, order, hour, buses, board,
                trips[key], riders[key], cards[key]["on"], alight,
            ))

        stop["lines"].append(line)

    result = dict(
        period=MONTH,
        weekdays=21,
        days=30,
        trips=list(itineraries(stops.values())),
        stops=sorted(stops.values(), key=lambda item: item["z"]),
    )
    for trip in result["trips"]:
        trip["via"] = front_board(trip, timetable)

    output = OUT / "Transit.json"
    output.write_text(json.dumps(result, ensure_ascii=False, separators=(",", ":")) + "\n", encoding="utf-8")

    with (ROOT / "Docs/BusStops.csv").open("w", newline="", encoding="utf-8-sig") as report:
        writer = csv.writer(report, lineterminator="\n")

        writer.writerow((
            "ars", "name", "route", "sequence", "hour", "weekdayTrips", "weekdayOn",
            "monthTrips", "monthOnDailyFiles", "monthOnCard", "monthOffCard",
        ))
        writer.writerows(sorted(summary))

    for stop in result["stops"]:
        values = []

        for i in range(len(HOURS)):
            records = [line["hours"][i] for line in stop["lines"]]
            buses = sum(item["buses"] for item in records)
            riders = sum(item["board"] for item in records)

            values.append(f"{buses / 21:.1f} buses, {riders / 21:.1f} riders ({riders / buses:.2f} each)")

        print(stop["id"], stop["name"], *values, sep=" | ")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", default=SOURCE, type=Path)

    build(parser.parse_args().source)

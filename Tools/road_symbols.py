"""Place surveyed stencils on the finished carriageway, without shifting lane geometry."""

import csv
import json
import math
from collections import Counter, defaultdict

import numpy as np
import shapely as sh

from corridor import GEOMETRY, OUT, streets
from seoul_data import ROOT
from speed_humps import footprint, line, read, rectangle, vector

# Yeoksam west approach. The newer lane connections give the full left
# and right movements. Keep the original marks and report each override.
YEOKSAM = {
    "05-0000092879": 5,
    "05-0000089851": 5,
    "05-0000152174": 5,
    "05-0000213046": 5,
    "05-0000192238": 6,
}
CODES = set(range(1, 22))
ONE_WAY = {"일방통행", "일방", "통행", "진입금지", "진입", "금지"}
AGAINST = {"진입금지", "진입", "금지"}
SCHOOL = {"어린이", "어 린 이", "보호구역", "학교앞", "유치원앞", "노인", "노 인"}


def axis(angle):
    rad = math.radians(angle)

    return np.array([math.sin(rad), math.cos(rad)])


def bounds(symbol):
    position = np.array([symbol["x"], symbol["z"]])

    return rectangle(
        position, axis(symbol["angle"]),
        symbol["length"] + .18, symbol["width"] + .08,
    )


def paint_clearance(road, humps, spaces=()):
    """Intervals along paint records, in metres. Keep survey and dash phase intact."""
    masks = [footprint(item).buffer(.28, join_style="mitre") for item in humps]

    for crossing in road["walks"]:
        axis = line([crossing["a"], crossing["b"]])
        area = axis.buffer(.5 * crossing["width"], cap_style="flat")

        masks.append(area.buffer(.28, join_style="mitre"))

    first_space = len(masks)
    masks.extend(footprint(item).buffer(.23, join_style="mitre") for item in spaces)
    tree = sh.STRtree(masks)
    cuts = []

    for index, record in enumerate(road["paint"]):
        points = record["p"]

        if record["k"] == 4 or len(points) < 2:
            continue

        if not tree.query(line(points), predicate="intersects").size:
            continue

        # A divider may visit the same crossing twice, including at a hairpin.
        # Project onto each segment independently to preserve its arc length.
        intervals = []
        travelled = 0

        for a, b in zip(points, points[1:]):
            part = line((a, b))
            length = part.length

            if length < .004:
                continue

            for hit in tree.query(part):
                # A newer bay can supersede a kerb stripe. Leave the actual
                # lane geometry and the measured 26-gil partitions intact.
                if hit >= first_space and record["k"] not in (9, 10):
                    continue

                inside = part.intersection(masks[hit])

                if inside.length <= 0:
                    continue

                start = part.project(sh.Point(inside.coords[0]))
                end = part.project(sh.Point(inside.coords[-1]))

                intervals.append((travelled + min(start, end), travelled + max(start, end)))

            travelled += length

        for first, last in sorted(intervals):
            first, last = round(first, 4), round(last, 4)

            if last <= first:
                continue

            if cuts and cuts[-1]["index"] == index and first <= cuts[-1]["last"] + .05:
                cuts[-1]["last"] = max(cuts[-1]["last"], last)
            else:
                cuts.append(dict(index=index, id=record["id"], first=first, last=last))

    return cuts


def obstacles(road, humps):
    blocks = [footprint(h).buffer(.14) for h in humps]

    for crosswalk in road["walks"]:
        segment = line([crosswalk["a"], crosswalk["b"]])
        blocks.append(segment.buffer(.5 * crosswalk["width"] + .16, cap_style="square"))

    for paint in road["paint"]:
        if len(paint["p"]) < 2 or paint["k"] in (12, 15):
            continue

        if paint["k"] == 4:
            margin = .33
        elif paint["k"] in (1, 5, 17) and paint["sub"] > 2:
            margin = .24
        else:
            margin = .103

        blocks.append(line(paint["p"]).buffer(margin, quad_segs=2))

    for zone in road["islands"]:
        if len(zone["p"]) >= 3:
            shape = sh.Polygon([vector(p) for p in zone["p"]])
            blocks.append(shape.buffer(.12, quad_segs=2))

    return blocks


class References:
    """Project numeric and one-way stencils onto the same segments as StreetIndex."""

    def __init__(self, area, avenues):
        self.parts = []

        for key in ("roads", "ramps"):
            for road in area[key]:
                points = [np.array(vector(p)) for p in road["p"]]

                for a, b in zip(points, points[1:]):
                    self.add(
                        a, b, .5 * road["width"] + 3, road["name"], 30,
                        True, road["oneWay"], key == "ramps",
                    )

        for avenue in avenues:
            rows = avenue["sections"]

            def pos(section):
                pair = [section["at"], section["median"]]

                return np.array(pair if avenue["alongX"] else pair[::-1])

            def width(section):
                return max(section["median"] - section["low"], section["high"] - section["median"])

            for a, b in zip(rows, rows[1:]):
                rule = next(r for r in reversed(avenue["rules"]) if a["at"] >= r["start"])

                self.add(
                    pos(a), pos(b), max(width(a), width(b)) + .8,
                    rule["name"], rule["limit"], avenue["local"], False, False,
                )

        self.index = sh.STRtree([
            sh.LineString([a, a + size * direction]).buffer(radius)
            for a, size, direction, radius, *_ in self.parts
        ])

    def add(self, a, b, radius, name, limit, local, one_way, ramp):
        length = np.linalg.norm(b - a)

        if length > .001:
            self.parts.append((a, length, (b - a) / length, radius, name, limit, local, one_way, ramp))

    def match(self, point, heading):
        best = math.inf
        label = ""
        local_road = True
        one_way = False
        limit = 30
        alignment = 0

        for slot in sorted(self.index.query(sh.Point(point))):
            a, length, forward, width, name, speed, local, single, ramp = self.parts[slot]
            delta = point - a
            t = max(0, min(length, delta @ forward))
            distance = np.linalg.norm(delta - forward * t)

            if distance > width:
                continue

            cosine = forward @ heading
            score = distance / width + 2.45 * (1 - abs(cosine)) + (.88 if ramp else 0)
            surveyed = not local and local_road and not one_way and label == name and abs(cosine) > .88

            if score >= best and not surveyed:
                continue

            best = min(best, score)
            label = name
            local_road = local
            limit = speed
            one_way = single
            alignment = cosine

        return limit, one_way, alignment

    def agrees(self, symbol):
        label = symbol["name"]

        if label not in ONE_WAY and not label.isdecimal():
            return True

        point = np.array([symbol["x"], symbol["z"]])
        speed, one_way, direction = self.match(point, axis(symbol["angle"]))

        if label.isdecimal():
            return int(label) == speed

        sign = -1 if label in AGAINST else 1

        return one_way and direction * sign > .7


def stencil_size(mark, k, school):
    if mark["layer"] == "text":
        label = mark["name"]

        if label.isdecimal():
            if school:
                return 2.04, 2.95

            return 1.92, 3.75 if mark.get("length") == 5 else 2.76

        if len(label) == 1:
            return 1.33, 2.3

        return 2.14, 2.33

    if mark["layer"] == "diamond":
        return 1.47, 4.12

    if k == 19:
        return .91, 1.72

    if k == 21:
        return 1.72, 2.4

    if k in (7, 2):
        return .97, 5.0

    if k in (13, 14, 3):
        return 2.31, 5.0

    if k in (11, 15, 16, 17, 18):
        return 1.93, 6.7

    return 1.76, 5.0


def prepare(records):
    schools = sh.STRtree([
        sh.Point(vector(mark["p"][0])) for mark in records
        if mark["layer"] == "text" and mark["name"] in SCHOOL
    ])
    seen = set()
    result = {}
    notes = []

    for mark in records:
        layer = mark["layer"]
        key = mark["id"]

        if layer not in ("text", "arrow", "diamond"):
            continue

        if key in seen:
            notes.append(note(mark, "duplicate"))
            continue

        seen.add(key)

        k = YEOKSAM.get(key, mark["k"])
        label = mark.get("name", "").strip()

        if layer == "arrow" and k not in CODES:
            notes.append(note(mark, "unmodelled"))
            continue

        if layer == "text" and (not label or len(label) > 5 or label in ("우회전금지", "좌회전금지")):
            notes.append(note(mark, "unverified-text"))
            continue

        x, z = vector(mark["p"][0])
        school = False

        if label == "30":
            nearby = schools.query(sh.Point(x, z), predicate="dwithin", distance=40)
            school = len(nearby) > 0

        width, length = stencil_size(mark, k, school)
        result[key] = dict(
            id=key, layer=layer, k=k, name=label, x=x, z=z,
            angle=mark["angle"], width=width, length=length, school=school,
        )

    return result, notes


def note(source, reason, placed=None):
    x, z = vector(source["p"][0])
    changes = dict(
        id=source["id"], layer=source["layer"], k=source["k"],
        name=source.get("name", ""), reason=reason, x=x, z=z,
    )

    if placed:
        changes.update(
            code=placed["k"], placedX=placed["x"], placedZ=placed["z"],
            metres=round(math.hypot(placed["x"] - x, placed["z"] - z), 3),
            width=placed["width"], length=placed["length"],
        )

    return changes

def point_of(item):
    return np.array([item["x"], item["z"]])


def pairs(symbols):
    labels = [s for s in symbols.values() if s["layer"] == "text" and s["name"] not in AGAINST]
    near = sh.STRtree([sh.Point(point_of(label)) for label in labels])
    candidates = []

    for item in symbols.values():
        if item["layer"] != "arrow":
            continue

        origin = point_of(item)
        forward = axis(item["angle"])
        right = np.array([forward[1], -forward[0]])

        for i in near.query(sh.Point(origin), predicate="dwithin", distance=2.5):
            label = labels[i]
            delta = point_of(label) - origin
            side = abs(delta @ right)
            along = abs(delta @ forward)

            if side < .92 and along < 2.2 and forward @ axis(label["angle"]) > .93:
                candidates.append((side + along, item["id"], label["id"]))

    matched = {}
    used = set()

    for _, arrow, label in sorted(candidates):
        if arrow not in matched and label not in used:
            matched[arrow] = label
            used.add(label)

    return matched


class Reservations:
    def __init__(self, pavement, blocks):
        self.surface = pavement
        self.index = sh.STRtree(blocks)
        self.grid = defaultdict(list)

        sh.prepare(self.surface)

    @staticmethod
    def cells(shape):
        x, z, right, top = shape.bounds

        for i in range(math.floor(x / 8), math.floor(right / 8) + 1):
            for j in range(math.floor(z / 8), math.floor(top / 8) + 1):
                yield i, j

    def reserve(self, item):
        shape = bounds(item)

        for key in self.cells(shape):
            self.grid[key].append(shape)

    def clear(self, shape):
        if self.index.query(shape, predicate="intersects").size:
            return False

        for key in self.cells(shape):
            for previous in self.grid.get(key, ()):
                if previous.intersects(shape):
                    return False

        return self.surface.covers(shape)


def attempts():
    values = []

    for scale in (1., .9, .8):
        for width in (0., .22, -.22, .42, -.42):
            for step in range(14):
                for sign in ((1, -1) if step else (1,)):
                    along = .36 * step * sign
                    cost = abs(along) + 3.75 * abs(width) + 10 * (1 - scale)

                    values.append((cost, along, width, scale))

    return sorted(values, key=lambda row: row[0])


ATTEMPTS = attempts()


def shifted(item, point, angle, scale):
    return dict(
        item, angle=angle,
        x=round(float(point[0]), 3), z=round(float(point[1]), 3),
        width=round(item["width"] * scale, 3), length=round(item["length"] * scale, 3),
    )


def fit(item, other, storage):
    point = point_of(item)
    forward = axis(item["angle"])
    right = np.array([forward[1], -forward[0]])

    for _, along, lateral, scale in ATTEMPTS:
        origin = point + forward * along + right * lateral

        if other is None:
            first = shifted(item, origin, item["angle"], scale)

            if storage.clear(bounds(first)):
                return [first]

            continue

        # A road name at the same surveyed point belongs on the near
        # side of the arrow. Translate both pieces as a single assembly.
        head = origin + forward * (item["length"] * scale * .5 + .16)
        tail = origin - forward * (other["length"] * scale * .5 + .16)
        first = shifted(item, head, item["angle"], scale)
        last = shifted(other, tail, item["angle"], scale)

        if max(np.linalg.norm(head - point), np.linalg.norm(tail - point_of(other))) > 5.4:
            continue

        if storage.clear(bounds(first)) and storage.clear(bounds(last)):
            return [first, last]

    return []


def place(records, surface, blocks, reference=None):
    symbols, notes = prepare(records)
    source = {m["id"]: m for m in reversed(records)}
    reserved = Reservations(surface, blocks)
    pending = []
    output = []

    if reference:
        for key in list(symbols):
            if not reference.agrees(symbols[key]):
                notes.append(note(source[key], "direction-or-limit"))
                del symbols[key]

    linked = pairs(symbols)
    below = set(linked.values())

    def priority(item):
        key = item["id"]
        rank = 0 if key in linked else 1 if item["layer"] == "arrow" else 2

        if item["layer"] == "diamond":
            rank = 3

        return rank, key

    def commit(result, paired):
        for placed in result:
            origin = source[placed["id"]]
            label = origin["id"]

            if reference and not reference.agrees(placed):
                notes.append(note(origin, "boundary"))
                continue

            reserved.reserve(placed)
            output.append(placed)

            if placed["k"] != origin["k"]:
                reason = "lane-connection"
            elif paired:
                reason = "label-and-arrow"
            elif vector(origin["p"][0]) != (placed["x"], placed["z"]):
                reason = "move"
            elif placed["width"] != symbols[label]["width"]:
                reason = "scale"
            else:
                continue

            notes.append(note(origin, reason, placed))

    for item in sorted(symbols.values(), key=priority):
        key = item["id"]

        if key in below:
            continue

        other = symbols.get(linked.get(key))
        result = fit(item, other, reserved)

        if not result and other:
            pending.append(other)
            result = fit(item, None, reserved)

        if result:
            commit(result, len(result) == 2)
        else:
            notes.append(note(source[key], "clearance"))

    for item in pending:
        result = fit(item, None, reserved)

        if result:
            commit(result, False)
        else:
            notes.append(note(source[item["id"]], "clearance"))

    return output, notes


def main():
    road = read(GEOMETRY, "Road")
    humps = read(GEOMETRY, "Humps")["humps"]
    reference = References(read(OUT, "Neighborhood"), read(OUT, "Lanes")["avenues"])
    pavement, _, _ = streets()
    spaces = read(OUT, "Parking")["spaces"]
    blocks = obstacles(road, humps)
    blocks.extend(footprint(item).buffer(.13) for item in spaces)
    symbols, changes = place(road["markers"], pavement, blocks, reference)
    shapes = [bounds(item) for item in symbols]
    overlaps = sh.STRtree(shapes).query(shapes, predicate="intersects")
    collisions = sh.STRtree(blocks).query(shapes, predicate="intersects")

    if overlaps.shape[1] != len(symbols) or collisions.size or not sh.covers(pavement, shapes).all():
        raise ValueError("A stencil overlaps another feature or extends off the road")

    cuts = paint_clearance(road, humps, spaces)
    payload = json.dumps(dict(symbols=symbols, cuts=cuts), separators=(",", ":"), ensure_ascii=False)
    (GEOMETRY / "Symbols.json").write_text(payload, encoding="utf8")
    fields = ("id", "layer", "k", "name", "reason", "x", "z", "code", "placedX", "placedZ", "metres", "width", "length")

    with (ROOT / "Docs/SymbolChanges.csv").open("w", encoding="utf-8-sig", newline="") as out:
        writer = csv.DictWriter(out, fieldnames=fields)

        writer.writeheader()
        writer.writerows(changes)

    print("Trimmed", len(cuts), "intervals", round(sum(x["last"] - x["first"] for x in cuts), 1), "m")
    print("Placed", len(symbols), Counter(s["layer"] for s in symbols))
    print("Changes", Counter(row["reason"] for row in changes))
    print("Outlines", sum(s["school"] for s in symbols))


if __name__ == "__main__":
    main()

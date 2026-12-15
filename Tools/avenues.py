"""Street names, divider positions and driving references in district metres."""

import numpy as np

from corridor import (
    BONGEUNSA, COEX, DOGOK, EONJU, GANGNAM, MAIN, NONHYEON,
    SAMSUNG, SEOLLEUNG_RO, SEOUN, TEHERAN_8, YEOKSAM_RO,
)

# A new label starts on the far side of the coordinate, measured east
# (+Z) or south (+X). Use the lower reference where the 30 km/h signs
# and school stencils cluster. The precise limits of a zone are estimates.
LABELS = {
    "teheran": (MAIN, [
        (None, "서초대로", 50),
        (-5, "테헤란로", 50),
    ]),
    "bongeunsa": (BONGEUNSA, [
        (None, "사평대로", 50),
        (-1.9, "봉은사로", 50),
    ]),
    "dogok": (DOGOK, [
        (None, "효령로", 50),
        (-8.4, "도곡로", 50),
    ]),
    "yeoksam": (YEOKSAM_RO, [
        (None, "사임당로", 30),
        (-200, "사임당로", 50),
        (-7.9, "역삼로", 50),
        (1470, "역삼로", 30),
        (2020, "역삼로", 50),
    ]),
    "gangnam-bus": (GANGNAM, [(None, "강남대로", 50)]),
    "nonhyeon": (NONHYEON, [(None, "논현로", 50)]),
    "eonju": (EONJU, [(None, "언주로", 50)]),
    "seolleung": (SEOLLEUNG_RO, [(None, "선릉로", 50)]),
    "samseong": (SAMSUNG, [(None, "삼성로", 50)]),
    "seoun": (SEOUN, [
        (None, "주흥길", 30),
        (-775, "서운로", 30),
    ]),
    "gukgiwon": (TEHERAN_8, [
        (None, "테헤란로7길", 30),
        (0, "테헤란로8길", 30),
    ]),
    "coex": (COEX, [
        (None, "봉은사로86길", 50),
        (-452, "테헤란로87길", 50),
    ]),
}


def controls(profile, labels, sections):
    edges, low, high = np.array(profile).T
    changes = [row[0] if row[0] is not None else edges[0] for row in labels]
    split = np.unique(np.r_[edges, changes, np.arange(edges[0], edges[-1], 14)])
    left = np.interp(split, edges, low)
    right = np.interp(split, edges, high)
    at = [row["at"] for row in sections]
    medians = [(row["positive"] + row["negative"]) / 2 for row in sections]
    center = np.interp(split, at, medians)
    middle = (left + right) / 2
    outside = (split < at[0]) | (split > at[-1])

    center[outside] = middle[outside]
    center = np.clip(center, left + 2, right - 2)
    rows = []

    for station, lo, hi, axis in zip(split, left, right, center):
        rows.append(dict(
            at=round(float(station), 2),
            median=round(float(axis), 2),
            low=round(float(lo), 2),
            high=round(float(hi), 2),
        ))

    programs = []

    for start, (_, name, limit) in zip(changes, labels):
        programs.append(dict(start=float(start), name=name, limit=limit))

    return rows, programs


def compile_avenues(pairs, coex):
    by_key = {pair["key"]: pair for pair in pairs}
    result = []

    for key, (profile, labels) in LABELS.items():
        if key == "coex":
            name = "테헤란로87길"
            along_x = True
            sections = coex
        else:
            pair = by_key[key]
            name = pair["road"]
            along_x = pair["alongX"]
            sections = pair["sections"]

        geometry, rules = controls(profile, labels, sections)
        result.append(dict(
            guide=name,
            alongX=along_x,
            local=key == "gukgiwon",
            sections=geometry,
            rules=rules,
        ))

    return result

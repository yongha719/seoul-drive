"""Paved median links and documented survey corrections in corridor metres."""
from shapely import box, union_all


# Pairs of crossing endpoints and arm bases constrain the profile. Round
# the tips and taper them inside observed centre markings. Keep the
# turning envelope clear on the southwest corner of the two station links.
LINKS = (
    ((889.6, -1.15, 1.66), (897, -1.24, 1.72), (902.3, -1.31, 1.71)),
    ((1449.4, -.48, 2.04), (1453, -.94, 2.19), (1463.3, -.97, 2.22)),
    ((1976.8, -.76, 2.56), (1999, -.75, 2.45), (2006, -.72, 2.07), (2009.72, -.65, 1.56)),
    ((2034, .24, 2.59), (2039, -.47, 2.58), (2046, -.75, 2.59), (2069, -.74, 2.61)),
    ((2977.1, -.61, 2.86), (2987, -.42, 2.94), (2996, -.27, 2.91)),
)

# Small pads at either end of a median bus crossing on Gangnam-daero.
# These are separate from the six long boarding platforms. Leaving the
# openings between them avoids making a step across the zebra itself.
NOSES = (
    ((-1080.2, -6.62, -4.26), (-1074, -6.55, -4.23)),
    ((-1016.7, 1.61, 4.23), (-1013.31, 1.52, 4.31)),
    ((-428.94, -9.51, -5.72), (-425.72, -9.5, -5.82)),
    ((-371.34, .14, 2.74), (-366.48, .1, 2.84)),
    ((279.65, -12.51, -10.23), (283.54, -12.47, -10.51)),
    ((321.2, -3.45, -.83), (326.45, -3.51, -.78)),
)


def paved_links(corridor):
    profiles = [corridor(rows) for rows in LINKS]

    profiles.extend(corridor(rows, True) for rows in NOSES)

    return union_all([
        outline.buffer(-.88).buffer(.88, quad_segs=5)
        for outline in profiles
    ])


def through_crossings(records):
    # June 2026 street-level comparison at POSCO. The stop bars and
    # the two near-side strips agree with the intersection in service.
    # Preserve their identifiers and replace the staggered far halves.
    replacements = {
        "06-0000031293": (-15.62, 2719.12, 20.41),
        "06-0000031290": (-15.65, 2766.43, 18.62),
    }
    retired = {"06-0000031294", "06-0000031291"}

    for record in records:
        key = record["id"]

        if key in retired:
            continue

        if key not in replacements:
            yield record
            continue

        start, z, end = replacements[key]

        # Two walking directions with a narrow gap between their stripes.
        outline = box(start, z - 4.2, end, z + 4.2)

        yield {**record, "p": list(outline.exterior.coords)}

"""Keep wall faces off the driveable surface without moving survey records."""

import numpy as np
import shapely as sh

from corridor import vec
from surface_index import SurfaceIndex


def trim(plot, boundary):
    if not boundary.intersects(plot):
        return None

    cut = boundary.difference(plot)
    pieces = [p for p in sh.get_parts(cut) if p.geom_type == "Polygon" and p.area > 0]

    if not pieces:
        raise ValueError("A building was entirely inside the street")

    largest = max(pieces, key=lambda p: p.area)
    clean = largest.simplify(.145)
    same = clean.exterior.is_ccw == plot.exterior.is_ccw

    if not same:
        clean = clean.reverse()

    return clean


def facades(sites, paving):
    street = SurfaceIndex(paving.buffer(.94, quad_segs=4))
    retained = []

    for site in sites:
        site.pop("front", None)

        if site["near"] > 1:
            continue

        plot = sh.Polygon([(p["x"], p["z"]) for p in site["p"]])
        outside = trim(plot, street)

        if outside is None:
            continue

        retained.append(outside.area / plot.area)
        site["front"] = [vec(p) for p in list(outside.exterior.coords)[:-1]]

    if retained:
        print("Adjusted outlines", len(retained), "min/median ratio", np.quantile(retained, [0, .5]))

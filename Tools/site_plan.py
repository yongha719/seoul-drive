"""Local stop-bar and approach assignments for the traffic signal compiler."""
from csv import DictReader
from pathlib import Path


def read_sites():
    path = Path(__file__).with_name("SignalSites.csv")
    sites = {}

    with path.open(encoding="utf-8-sig", newline="") as f:
        for row in DictReader(f):
            key = int(row["id"])
            site = sites.setdefault(key, dict(
                name=row["name"],
                centerX=float(row["x"]),
                centerZ=float(row["z"]),
                full=row["full"] == "1",
                stops=[],
            ))
            axis = "EWSN".index(row["approach"])

            if any(gate["axis"] == axis for gate in site["stops"]):
                raise ValueError(f"Duplicate stop bar {key}/{axis}")

            site["stops"].append(dict(
                axis=axis,
                x=float(row["stopX"]),
                z=float(row["stopZ"]),
                width=float(row["width"]),
                line=row["mark"],
            ))

            if row["busMark"]:
                site["stops"][-1]["busMark"] = row["busMark"]

    return sites


PLAN = read_sites()

"""Collect actual simulation results and reject stale or unsuccessful reports."""
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
REPORTS = ROOT / "Artifacts"


def read(path):
    return path.read_text(encoding="utf-8-sig").splitlines()


def require(value, label):
    if not value:
        raise ValueError(label)


def completed(task):
    lines = read(REPORTS / f"{task}.log")

    require(any("Exiting batchmode successfully" in line for line in lines), f"{task} did not finish")
    return [line for line in lines if line.startswith("Seoul Drive ")]


def check_age(path, sources):
    for source in sources:
        require(path.stat().st_mtime >= source.stat().st_mtime, f"Rerun {path.name} after editing {source.name}")


def main():
    scripts = ROOT / "Assets/Scripts"
    simulation = [*scripts.glob("Driving/*.cs"), *scripts.glob("Map/*.cs")]
    gate = ROOT / "Assets/Editor/GeometrySource/Road.json"
    surface = ROOT / "Assets/Editor/GeometrySource/Ground.bytes"
    sources = [*simulation, gate, surface]

    for task in ("Test", "TrafficTest", "DensityTest", "RouteTest", "MixedTest", "Build"):
        completed(task)
        check_age(REPORTS / f"{task}.log", sources)

    core = read(REPORTS / "tests.txt")
    scores = re.search(r"(\d+)/(\d+) checks passed", core[-1])

    require(scores and scores[1] == scores[2], "The core checks failed")

    traffic = []
    signals = 0

    for name in ("traffic", "Light", "Busy"):
        for seed in (3157, 7213, 1151, 4083, 9314):
            path = REPORTS / f"{name}-{seed}.txt"

            check_age(path, sources)
            line = read(path)[-1]

            require(", 0 contacts, 0 walkers, 0 kerbs," in line and ", 0 red," in line, line)

            signals += int(re.search(r"(\d+) signal crossings", line)[1])
            traffic.append(line)

    routes = [line.strip() for line in completed("RouteTest") if line.startswith("Seoul Drive route ")]
    mixed = [line.strip() for line in completed("MixedTest") if line.startswith("Seoul Drive route ")]

    require(len(routes) == 9 and len(mixed) == 9, "Missing route results")

    for line in routes + mixed:
        require("Finished" in line and "red 0," in line, line)

    for line in mixed:
        require("avoided True, skipped False" in line, line)

    player = REPORTS / "Player.log"
    check_age(player, [*scripts.rglob("*.cs"), ROOT / "Build/SeoulDrive.exe"])
    messages = [line for line in read(player) if line.startswith("Seoul Drive") and " captured " not in line]

    require(any("checks complete" in line for line in messages), "Run CheckPlayer.ps1")

    summary = {
        "checks": core,
        "trips": routes,
        "mixed": mixed,
        "traffic": traffic,
        "signalCrossings": signals,
        "windowsPlayer": messages,
    }
    export = REPORTS / "full-results.json"

    export.write_text(json.dumps(summary, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"{scores[1]} checks, {len(routes)} routes, {len(mixed)} mixed runs, {signals} signal crossings")


if __name__ == "__main__":
    main()

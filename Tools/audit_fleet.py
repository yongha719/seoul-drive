"""Measure bumper and lamp gaps against the triangulated Blender body."""
from collections import defaultdict
from pathlib import Path
import sys

from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, str(Path(__file__).resolve().parent))
from fleet import Car
from street_cars import Cross, Courier, Liftback


class Gauge:
    def nose(self):
        pass

    def tail(self):
        pass

    def check(self):
        self.skin()
        shell = []

        for face, material in zip(self.body.faces, self.body.colors):
            if material not in ("Paint", "Vinyl"):
                continue

            if all(abs(self.body.points[i].y) > self.half - .75 for i in face):
                shell.append(face)

        self.tree = BVHTree.FromPolygons(self.body.points, shell, all_triangles=False)
        self.distances = defaultdict(list)

        super().nose()
        super().tail()

        return self.distances

    def band(self, s, x1, x2, low, high, color, offset, component=None, resolution=12):
        part = component or self.body
        first = len(part.faces)
        super().band(s, x1, x2, low, high, color, offset, component, resolution)

        for face in part.faces[first:]:
            points = [part.points[i] + part.pivot for i in face]
            start = points[0]
            normal = (points[1] - start).cross(points[2] - start).normalized()

            if abs(normal.z) > .91:
                continue

            sample = sum(points, Vector()) / len(points)
            nearest, exterior, _, distance = self.tree.find_nearest(sample)

            if (sample - nearest).dot(exterior) < 0:
                distance *= -1

            name = "front" if s > 0 else "rear"
            self.distances[name, color].append((distance, sample))


def main():
    failed = 0

    for model, suv in [(Car, False), (Car, True), (Liftback, False), (Cross, True), (Courier, True)]:
        class Prototype(Gauge, model):
            pass

        for detail in (True, False):
            samples = Prototype(suv, detail).check()
            combined = [v for values in samples.values() for v, _ in values]
            penetrating = sum(v < -.002 for v in combined)

            print(
                f"{model.__name__} SUV {suv} detail {detail} surfaces {len(combined)} "
                f"penetrating {penetrating}, range {min(combined)*1000:.1f}..{max(combined)*1000:.1f} mm"
            )

            for (name, color), points in samples.items():
                depth, point = min(points, key=lambda x: x[0])

                if depth < -.002:
                    print(name, color, f"{depth*1000:.1f} mm at", point)

            failed += penetrating

    assert failed == 0, f"{failed} trim faces intersect the body by more than 2 mm"


if __name__ == "__main__":
    main()

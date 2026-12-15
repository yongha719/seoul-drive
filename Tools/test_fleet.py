"""Check what Unity receives after exporting the Blender scene."""

import struct
import unittest
from pathlib import Path

import numpy as np


FLEET = Path(__file__).resolve().parents[1] / "Assets/Resources/Models/Fleet.bytes"


def read_fleet(stream):
    def label():
        return stream.read(stream.read(1)[0]).decode("ascii")

    def count():
        return int.from_bytes(stream.read(4), "little")

    if stream.read(4) != b"SFV3":
        raise ValueError("Unknown vehicle format")

    colors = count()

    for _ in range(colors):
        label()
        stream.read(12)

    models = {}
    vertex = np.dtype([("coords", "<f4", 3), ("normal", "<f4", 3), ("material", "u1")])

    for _ in range(count()):
        name = label()
        pieces = {}

        for _ in range(count()):
            part = label()
            origin = struct.unpack("<3f", stream.read(12))
            size = count()
            data = np.frombuffer(stream.read(vertex.itemsize * size), dtype=vertex)
            faces = {}

            if not np.isfinite(data["coords"]).all() or data["material"].max() >= colors:
                raise ValueError((name, part))

            for _ in range(count()):
                material = stream.read(1)[0]
                n = count()
                indices = np.frombuffer(stream.read(n * 2), dtype="<u2")

                if indices.max() >= size or n % 3:
                    raise ValueError((name, part, material))

                faces[material] = n // 3

            pieces[part] = (origin, data["coords"] + origin, faces)

        models[name] = pieces

    if stream.read():
        raise ValueError("Unexpected bytes")

    return models


class VehicleProfiles(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        with FLEET.open("rb") as stream:
            cls.groups = read_fleet(stream)

    def test_choices_and_motion(self):
        for label in ("Sedan", "Suv", "Liftback", "Cross", "Courier", "Coach"):
            with self.subTest(shape=label):
                close = self.groups[label]
                far = self.groups[label + "Far"]

                self.assertTrue({"RimR", "RimL"} <= close.keys())

                for group in (close, far):
                    self.assertTrue({"Stop", "Right", "Left"} <= group.keys())

                    for key, channel in (("Stop", 4), ("Right", 5), ("Left", 5)):
                        self.assertGreater(group[key][2][channel], 0)

                near_cost = sum(sum(faces.values()) for _, _, faces in close.values())
                far_cost = sum(sum(faces.values()) for _, _, faces in far.values())

                self.assertLess(far_cost, near_cost * .48)

        self.assertIn("RearDoor", self.groups["Sedan"])
        self.assertIn("Cap", self.groups["Taxi"])

    def test_courier_cargo_doors(self):
        close = self.groups["Courier"]
        far = self.groups["CourierFar"]

        self.assertIn("LoadSpace", close)
        self.assertNotIn("LoadSpace", far)

        for part, sign in (("CargoL", -1), ("CargoR", 1)):
            pivot, points, faces = close[part]

            self.assertGreater(pivot[0] * sign, .51)
            self.assertLess(pivot[2], -2.37)
            self.assertGreater(faces[0], 0)
            self.assertNotIn(part, far)

            # Opening through the rear must leave the number plate fixed
            # and stay inside the swept width reserved by the traffic model.
            self.assertGreater(points[:, 1].min(), .612)

            for angle in np.linspace(0, -sign * np.deg2rad(103), 24):
                x, _, z = (points - pivot).T
                side = pivot[0] + x * np.cos(angle) + z * np.sin(angle)
                back = pivot[2] - x * np.sin(angle) + z * np.cos(angle)

                self.assertLess(abs(side).max(), .84)
                self.assertGreater(back.min(), -3.02)

        x, y, z = close["Shell"][1].T
        aperture = (abs(x) < .49) & (.75 < y) & (y < 1.64)

        self.assertFalse(np.any(aperture & (z < -2.35)))

    def test_delivery_bike(self):
        self.assertIn("Scooter", self.groups.keys())
        self.assertIn("ScooterFar", self.groups.keys())
        costs = []

        for label in ("Scooter", "ScooterFar"):
            group = self.groups[label]
            pieces = np.concatenate([points for _, points, _ in group.values()])
            required = {
                "RimL", "Shell", "Boot", "Thigh", "Shin", "Helmet",
                "Stop", "Right", "Left",
            }

            self.assertEqual(group.keys(), required)
            self.assertLess(abs(pieces[:, 0]).max(), .465)
            self.assertLess(abs(pieces[:, 2]).max(), 1.086)
            self.assertAlmostEqual(pieces[:, 1].min(), 0, delta=.003)
            self.assertGreater(pieces[:, 1].max(), 1.69)
            self.assertLess(pieces[:, 1].max(), 1.89)
            self.assertAlmostEqual(group["RimL"][0][2], .71, places=4)
            self.assertAlmostEqual(group["RimL"][0][0], 0, places=4)

            for key, channel in (("Stop", 4), ("Right", 5), ("Left", 5)):
                self.assertGreater(group[key][2][channel], 0)

            hip, knee, ankle = [
                np.asarray(group[name][0]) for name in ("Thigh", "Shin", "Boot")
            ]
            leg = np.linalg.norm(knee - hip) + np.linalg.norm(ankle - knee)
            sole = ankle[1] - group["Boot"][1][:, 1].min()
            planted = np.array([-.342, sole, -.107])

            self.assertAlmostEqual(sole, .086, delta=.002)
            self.assertGreater(leg, np.linalg.norm(planted - hip) + .005)

            cost = sum(sum(faces.values()) for _, _, faces in group.values())
            costs.append(cost + sum(group["RimL"][2].values()))

        self.assertLess(costs[0], 47000)
        self.assertLess(costs[1], 6000)

    def test_traffic_envelopes_and_lod_agree(self):
        sizes = {
            "Sedan": (2.34, 1.41, .335),
            "Liftback": (2.34, 1.41, .335),
            "Suv": (2.38, 1.445, .365),
            "Cross": (2.38, 1.445, .365),
            "Courier": (2.38, 1.445, .365),
        }
        heights = {}

        for name, (half, axle, radius) in sizes.items():
            near = self.groups[name]
            detail = near["Shell"][1]
            far = self.groups[name + "Far"]["Shell"][1]
            heights[name] = detail[:, 1].max()

            for points in (detail, far):
                self.assertLess(abs(points[:, 2]).max(), half + .12, name)
                self.assertLess(abs(points[:, 0]).max(), 1.13, name)
                self.assertGreater(abs(points[:, 2]).max(), half - .04, name)
                self.assertLess(abs(heights[name] - points[:, 1].max()), .14, name)

            for rim in ("RimR", "RimL"):
                origin = near[rim][0]

                self.assertAlmostEqual(origin[2], axle, places=4)
                self.assertAlmostEqual(origin[1], radius, places=4)

        self.assertGreater(heights["Courier"], heights["Suv"] + .16)
        self.assertGreater(heights["Suv"], heights["Cross"] + .03)

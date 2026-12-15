"""The same dressed, weighted commuter must survive both levels of detail."""
import struct
import unittest
from pathlib import Path

import numpy as np
from PIL import Image


ROOT = Path(__file__).resolve().parents[1]
MODELS = ROOT / "Assets/Resources/Models"
POINT = np.dtype([
    ("position", "<i2", 3),
    ("normal", "<i2", 3),
    ("uv", "<u2", 2),
    ("bone", "u1", 4),
    ("weight", "u1", 4),
])


class People(unittest.TestCase):
    def test_commuter_atlas(self):
        with Image.open(MODELS / "StreetLife.png") as image:
            self.assertEqual(image.size, (4096, 4096))
            self.assertEqual(image.mode, "RGBA")
            self.assertEqual(image.getextrema()[-1], (0, 255))

        self.assertTrue((ROOT / "Models/StreetLife.blend").is_file())

    def test_near_and_far_share_the_same_joint_anchors(self):
        with (MODELS / "People.bytes").open("rb") as stream:
            header, count, bones, levels = struct.unpack("<4s3i", stream.read(16))
            self.assertEqual((header, count, bones, levels), (b"SFP1", 12, 16, 2))

            for style in range(count):
                with self.subTest(style=style):
                    controls = np.frombuffer(stream.read(12 * bones), "<f4").reshape(-1, 3)
                    self.assertLess(controls[4, 0], 0)
                    self.assertGreater(controls[10, 0], 0)

                    for hip in (4, 10):
                        segments = np.linalg.norm(np.diff(controls[hip:hip+3], axis=0), axis=1)
                        self.assertTrue(np.all((segments > .31) & (segments < .55)))
                        self.assertTrue(.045 < controls[hip + 2, 1] < .15)

                    near = self.read_mesh(stream, 4500, 22500)
                    far = self.read_mesh(stream, 400, 2400)

                    self.assertLess(np.max(np.abs(near - far)), .07)

            self.assertEqual(stream.read(1), b"")

    def read_mesh(self, stream, minimum, maximum):
        count, triangles = struct.unpack("<2i", stream.read(8))

        self.assertTrue(minimum < triangles <= maximum, triangles)
        self.assertLess(count, 65536)

        vertices = np.frombuffer(stream.read(count * POINT.itemsize), POINT)
        faces = np.frombuffer(stream.read(triangles * 6), "<u2").reshape(-1, 3)
        normals = vertices["normal"] / 32767
        points = vertices["position"] / 12000

        self.assertEqual(len(points), count)
        self.assertLess(faces.max(), count)
        self.assertTrue(np.all(vertices["bone"] < 16))
        self.assertTrue(np.all(vertices["weight"].sum(1) == 255))
        self.assertTrue(np.allclose(np.linalg.norm(normals, axis=1), 1, atol=.0001))
        self.assertLess(abs(points[:, 1].min()), .024)
        self.assertTrue(1.51 < points[:, 1].max() < 1.93)

        a, b, c = points[faces].transpose(1, 0, 2)
        outward = normals[faces].sum(1)
        winding = (np.cross(b - a, c - a) * outward).sum(1)

        self.assertGreater(np.mean(winding < 0), .85)

        return np.stack([points.min(0), points.max(0)])


if __name__ == "__main__":
    unittest.main()

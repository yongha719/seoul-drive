import hashlib
import json
import math
import struct
import unittest
import zlib

from corridor import GEOMETRY
import navigator as maps
from region import DRIVE


class StreetChartTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.source = (GEOMETRY / "District.json").read_bytes()
        cls.atlas = json.loads(cls.source)
        cls.points = [(p["x"], p["z"]) for p in cls.atlas["points"]]

    def test_map_encloses_all_routable_nodes_and_extreme_intersections(self):
        for point in [*self.points, (-926, -8), (1071, 3), (-851, 2710), (998, 2776)]:
            for scale in maps.SCALES:
                x, y, width, height = maps.dimensions(DRIVE, scale)
                u, v = maps.cell(point, scale)

                self.assertTrue(x <= u < x + width)
                self.assertTrue(y <= v < y + height)

    def test_routable_lines_use_directed_pairs_including_outer_avenues(self):
        edges = list(maps.road_links(self.atlas))
        drawn = {(r, min(a, b), max(a, b)) for r, a, b in edges}
        expected = {
            (a["road"], min(a["a"], a["b"]), max(a["a"], a["b"]))
            for a in self.atlas["arcs"]
        }
        allowed = {(a["road"], a["a"], a["b"]) for a in self.atlas["arcs"]}

        self.assertEqual(drawn, expected)
        self.assertEqual(len(edges), len(drawn))
        self.assertTrue(set(edges).issubset(allowed))
        self.assertGreater(sum(self.points[a][0] < -768 for _, a, b in edges), 50)

    def test_independent_tiles_match_a_single_render_at_negative_boundary(self):
        scene = maps.Scene()
        scene.road((-114, -755), (76, -486), 8, False, True)
        scene.road((-25, -718), (46, -522), 12, True, True)
        scene.park([[(-120, -740), (-30, -514), (110, -676)]])

        for scale in maps.SCALES:
            y = math.floor(-640 / (scale * maps.TILE))
            whole = scene.render(-1, y, scale, 2)

            for x in (-1, 0):
                left = (x + 1) * maps.TILE
                expected = whole.crop((left, 0, left + maps.TILE, maps.TILE))

                self.assertEqual(expected.tobytes(), scene.render(x, y, scale).tobytes())

    def test_baked_levels_match_source_and_decompress_every_page(self):
        with (GEOMETRY / "Chart.bytes").open("rb") as stream:
            self.assertEqual(stream.read(4), b"SDA1")
            size, count = struct.unpack("<ii", stream.read(8))

            self.assertEqual(size, maps.TILE)
            self.assertEqual(count, len(maps.SCALES))
            self.assertEqual(struct.unpack("<4f", stream.read(16)), DRIVE)
            self.assertEqual(stream.read(32), hashlib.sha256(self.source).digest())

            tables = [struct.unpack("<f4iq", stream.read(28)) for _ in range(count)]
            records = []

            for index, (scale, x, y, width, height, offset) in enumerate(tables):
                self.assertEqual(scale, maps.SCALES[index])
                self.assertEqual((x, y, width, height), maps.dimensions(DRIVE, scale))
                self.assertEqual(stream.tell(), offset)

                for _ in range(width * height):
                    records.append(struct.unpack("<qII", stream.read(16)))

            for offset, length, checksum in records:
                self.assertEqual(stream.tell(), offset)

                blob = stream.read(length)

                self.assertEqual(zlib.crc32(blob), checksum)
                self.assertEqual(len(zlib.decompress(blob, -15)), size * size * 4)

            self.assertFalse(stream.read(1))

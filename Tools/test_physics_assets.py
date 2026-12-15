"""Do not include the editor-wide source map in build-time Resources."""
import json
import struct
import unittest

from corridor import OUT, ROOT


class ScalableAssets(unittest.TestCase):
    def test_ground_source_lives_with_editor_geometry(self):
        path = ROOT / "Assets/Editor/GeometrySource/Ground.bytes"

        self.assertFalse((OUT / "Ground.bytes").exists(), "Full terrain would ship twice")
        self.assertTrue(path.is_file())

        with path.open("rb") as stream:
            magic, x, z, step, width, rows = struct.unpack("<4s5i", stream.read(24))

        self.assertEqual(magic, b"SD03")
        self.assertLess(x, 0)
        self.assertLess(z, 0)
        self.assertGreater((width - 1) * step, 2600)
        self.assertGreater((rows - 1) * step, 4200)

    def test_unbaked_buildings_stay_out_of_player(self):
        source = ROOT / "Assets/Editor/GeometrySource/City.json"

        self.assertFalse((OUT / "City.json").exists(), "Do not package editor-only footprints")
        self.assertTrue(source.is_file())

    def test_navigation_source_is_not_in_the_player(self):
        path = ROOT / "Assets/Editor/GeometrySource/District.json"

        self.assertFalse((OUT / "District.json").exists())
        self.assertTrue(path.is_file())

    def test_cabin_directions_can_display_every_road(self):
        source = ROOT / "Assets/Editor/GeometrySource/District.json"
        font = OUT.parent / "Type/Atlas.json"
        shapes = json.loads(font.read_text(encoding="utf-8"))["chars"]
        streets = json.loads(source.read_text(encoding="utf-8"))["roads"]

        for street in streets:
            self.assertFalse(set(street["name"]) - set(shapes), street["name"])

    def test_walkers_use_roadbed_pages(self):
        paths = ROOT / "Assets/Editor/GeometrySource/Walkways.json"

        self.assertFalse((OUT / "Walkways.json").exists())
        self.assertTrue(paths.is_file())

    def test_survey_markers_are_for_the_editor_only(self):
        path = ROOT / "Assets/Editor/GeometrySource/Road.json"

        self.assertFalse((OUT / "Road.json").exists())
        self.assertTrue(path.is_file())

    def test_local_traffic_lines_are_paged(self):
        path = ROOT / "Assets/Editor/GeometrySource/Blocks.json"

        self.assertFalse((OUT / "Blocks.json").exists())
        self.assertTrue(path.is_file())

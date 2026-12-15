import collections
import json
import unittest

from corridor import GEOMETRY, OUT


class SubwayEntrances(unittest.TestCase):
    def test_roadway_conflicts_have_an_independent_access_point(self):
        data = json.loads((GEOMETRY / "City.json").read_bytes())
        match = {
            (p["station"], p["name"]): p.get("accessId")
            for p in data["points"]
            if p["kind"] == "subway_entrance"
        }

        self.assertEqual(match["강남", "2"], 104264)
        self.assertEqual([match["한티", str(i)] for i in range(1, 5)], [15270, 15269, 204823, 204822])

        access = [value for value in match.values() if value]

        self.assertEqual(len(access), len(set(access)))

    def test_numbered_exits(self):
        data = json.loads((GEOMETRY / "City.json").read_bytes())
        atlas = json.loads((OUT.parent / "Type/Atlas.json").read_bytes())
        exits = collections.defaultdict(list)
        interchange = {
            "강남": (12, ["2", "신분당"]),
            "역삼": (8, ["2"]),
            "선릉": (10, ["2", "수인분당"]),
            "한티": (8, ["수인분당"]),
            "신논현": (9, ["9", "신분당"]),
            "언주": (8, ["9"]),
            "선정릉": (4, ["9", "수인분당"]),
            "삼성중앙": (7, ["9"]),
        }

        for item in data["points"]:
            if item["kind"] != "subway_entrance":
                self.assertNotIn("station", item)

                continue

            name = item.get("station")
            self.assertIn(name, interchange)
            self.assertEqual(item["lines"], interchange[name][1])
            self.assertLess(item["distance"], 200)
            exits[name].append(int(item["name"]))

            for label in [name, *item["lines"]]:
                self.assertFalse(set(label) - set(atlas["chars"]))

        for name, (count, _) in interchange.items():
            self.assertEqual(sorted(exits[name]), list(range(1, count + 1)))

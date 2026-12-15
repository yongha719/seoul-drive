import collections
import json
import unittest

from corridor import GEOMETRY


class StreetSurvey(unittest.TestCase):
    def test_bicycle_rentals(self):
        survey = json.loads((GEOMETRY / "Streetscape.json").read_bytes())
        ranks = {r["id"]: r for r in survey["rentals"]}
        tower = ranks[2369]

        self.assertEqual(len(ranks), 55)
        self.assertEqual(sum(r["capacity"] for r in ranks.values()), 574)
        self.assertEqual(tower["capacity"], 20)
        self.assertAlmostEqual(tower["x"], 30.19, places=1)
        self.assertAlmostEqual(tower["z"], 2376.06, places=1)
        self.assertGreater(min(r["capacity"] for r in ranks.values()), 0)

    def test_seoul_inventory(self):
        survey = json.loads((GEOMETRY / "Streetscape.json").read_bytes())
        trees = survey["trees"]
        extra = survey["walkSignals"]
        empty = survey["empty"]

        self.assertEqual(len(trees) + empty, 6078)
        self.assertEqual(empty, 278)
        self.assertEqual(len(set((p["x"], p["z"]) for p in trees)), len(trees))
        self.assertEqual(set(p["type"] for p in trees), set(range(5)))

        median = collections.Counter(p["type"] for p in trees if 60 < p["z"] < 3000 and abs(p["x"]) < 2.5)

        self.assertGreater(median[0], 75)
        self.assertGreater(len(extra), 10)

        for signal in extra:
            self.assertGreaterEqual(signal["separation"], 4)
            self.assertLess(signal["endpoint"], 7)

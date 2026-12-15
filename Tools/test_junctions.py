"""Regression tests against the compiled geometry, signals and source IDs."""

from collections import Counter
import json
import unittest

from corridor import GEOMETRY, OUT
from signal_history import HOURS


def read(file):
    folder = GEOMETRY if file == "Road.json" else OUT

    return json.loads((folder / file).read_text(encoding="utf-8"))


class DistrictSignals(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.sites = read("Signals.json")["sites"]
        cls.bars = {line["id"] for line in read("Road.json")["paint"] if line["k"] == 4}

    def test_arterial_and_neighborhood_controllers(self):
        codes = {site["id"] for site in self.sites}
        self.assertEqual(len(codes), 123)
        self.assertTrue({2978, 1424, 4165, 2215, 3021, 3199, 3984, 3305} <= codes)

        for site in self.sites:
            self.assertEqual([row["hour"] for row in site["days"]], list(HOURS))
            self.assertTrue(all(row["source"] == site["id"] for row in site["days"]))

    def test_each_approach_is_served_by_its_own_channel(self):
        for site in self.sites:
            used = set()

            for stop in site["stops"]:
                i = stop["axis"]
                self.assertNotIn(i, used)
                used.add(i)

                for row in site["days"]:
                    use = row["approaches"][i]

                    with self.subTest(key=site["id"], hour=row["hour"], approach=i):
                        self.assertTrue(use["straight"])

    def test_surveyed_and_estimated_marks_are_distinct(self):
        used = Counter(gate["line"] for site in self.sites for gate in site["stops"])
        extra = [gate["busMark"] for site in self.sites for gate in site["stops"] if gate.get("busMark")]
        used.update(extra)
        inferred = used.pop("")

        self.assertEqual(len(extra), 13)
        self.assertEqual(inferred, 13)
        self.assertEqual(len(used), 308)
        self.assertEqual(set(used.values()), {1})
        self.assertFalse(set(used) - self.bars)


if __name__ == "__main__":
    unittest.main()

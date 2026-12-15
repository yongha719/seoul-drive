import csv
import unittest

from district_report import compare, ROOT


class DistrictReport(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        source = ROOT / "Docs/Flow-v2-district.csv"

        with source.open(encoding="utf-8-sig") as stream:
            cls.rows = list(csv.DictReader(stream))

    def test_counts_are_scoped_to_measured_detectors(self):
        result = compare(self.rows)

        self.assertEqual(result["samples"], 720)
        self.assertEqual(len(result["counts"]), 2 * 2 * 3)
        self.assertEqual(len(result["corridors"]), 13 * 2 * 3)
        self.assertEqual(len(result["links"]), 80 * 3)
        self.assertEqual({r["detector"] for r in result["counts"]}, {"D-35", "D-42"})

    def test_no_duplicates_missing_or_truncated(self):
        with self.assertRaises(ValueError):
            compare(self.rows + self.rows[:1])

        with self.assertRaises(ValueError):
            compare(self.rows[:-1])

        with self.assertRaises(ValueError):
            compare([dict(self.rows[0], seconds=300), *self.rows[1:]])

    def test_recomputes_measures(self):
        for key in ("travelKph", "targetKph", "metres", "targetPerHour"):
            modified = {**self.rows[0], key: "99999"}

            with self.assertRaises(ValueError):
                compare([modified, *self.rows[1:]])

    def test_no_unfinished_entries_in_speed(self):
        row = self.rows[0]
        result = compare(self.rows)
        more_entries = dict(row, entries=int(row["entries"]) + 90)
        extra = compare([more_entries, *self.rows[1:]])

        self.assertEqual(result["linkMae"], extra["linkMae"])
        self.assertEqual(result["corridorMae"], extra["corridorMae"])
        self.assertEqual(result["finished"], extra["finished"])
        self.assertEqual(result["entered"] + 90, extra["entered"])


if __name__ == "__main__":
    unittest.main()

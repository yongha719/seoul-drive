import unittest

from flow_report import travel_summary


class LinkTimeTests(unittest.TestCase):
    def setUp(self):
        self.lengths = [326, 554, 555, 589, 722]
        self.cohort = []

        for seed, seconds, completed in [(3157, 10, 1), (7213, 20, 3)]:
            for link, length in enumerate(self.lengths):
                self.cohort.append({
                    "link": link,
                    "seed": seed,
                    "entered": completed + 1,
                    "finished": completed,
                    "travelSeconds": seconds * completed,
                    "kph": 3.6 * length / seconds,
                })

    def test_total_time_weights_completed_trips(self):
        report = travel_summary(self.cohort, self.lengths)

        self.assertEqual(report["entered"], 30)
        self.assertEqual(report["finished"], 20)
        self.assertAlmostEqual(report["kph"], 3.6 * sum(self.lengths) / (17.5 * 5), places=2)

    def test_no_partial_or_duplicated_trial(self):
        with self.assertRaises(ValueError):
            travel_summary(self.cohort[:-1], self.lengths)

        with self.assertRaises(ValueError):
            travel_summary(self.cohort + [self.cohort[0]], self.lengths)

    def test_invalid_duration(self):
        self.cohort[4]["travelSeconds"] = 0

        with self.assertRaises(ValueError):
            travel_summary(self.cohort, self.lengths)


if __name__ == "__main__":
    unittest.main()

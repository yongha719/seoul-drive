"""Checks for upper and lower floor shop signs in the baked district."""
import csv
import json
import unittest
from collections import Counter

from corridor import GEOMETRY, OUT
from tenants import LocatedTrades, attach, classify, floor_number, optimize, TABLE


def building(way, x, use="office", levels=6):
    return dict(
        id=way, near=4, use=use, levels=levels, height=19,
        p=[dict(x=x + u, z=v) for u, v in [(0, 0), (12, 0), (12, 11), (0, 11)]],
    )


class TenantMix(unittest.TestCase):
    def test_only_observed_floors(self):
        self.assertEqual([1, 5], [floor_number(value) for value in ("1", "5")])

        for value in ("B1", "", "지하 1층", "-2", "옥상", "0", "6"):
            self.assertIsNone(floor_number(value))

    def test_no_address_fallback_or_ambiguous_outline(self):
        index = LocatedTrades([building(100, 5), building(200, 13)])

        self.assertEqual(100, index.locate(8, 4))
        self.assertIsNone(index.locate(14, 4))
        self.assertIsNone(index.locate(25.3, 4))

    def test_category_never_uses_shop_name(self):
        self.assertEqual(("약국", 4), classify("약국", "의약·화장품 소매"))
        self.assertEqual(("세무사", 1), classify("세무사", "회계·세무"))
        self.assertIsNone(classify("없는 상호", "미분류"))

    def test_attach_culls_duplicates_invalid_floors_and_private_homes(self):
        city = [building(80, 0, levels=3), building(90, 20, "house")]
        counts = Counter({
            (80, 1, "편의점", 6): 3, (80, 1, "카페", 0): 1,
            (80, 3, "세무사", 1): 3, (80, 3, "의원", 1): 1,
            (80, 4, "학원", 1): 1, (90, 1, "세탁", 6): 1,
        })

        attach(city, counts)
        signs = city[0]["trades"]

        self.assertEqual(["편의점", "카페", "세무사"], [o["sign"] for o in signs])
        self.assertEqual([1, 1, 3], [o["floor"] for o in signs])
        self.assertNotIn("trades", city[1])

        attach(city, {})

        self.assertNotIn("trades", city[0])

    def test_sign_budget_for_a_dense_building(self):
        tally = Counter({(n, str(k), 1): k for k in range(1, 20) for n in range(1, 6)})
        result = optimize(tally, 10)

        self.assertEqual(6, sum(row["floor"] == 1 for row in result))
        self.assertEqual(2, sum(row["floor"] > 1 for row in result))

    def test_regeneration_from_the_reduced_table(self):
        records = json.loads((GEOMETRY / "City.json").read_bytes())["buildings"]
        before = {b["id"]: b["trades"] for b in records if "trades" in b}
        font = json.loads((OUT.parent / "Type/Atlas.json").read_bytes())["chars"]

        with TABLE.open(encoding="utf-8-sig", newline="") as source:
            rows = csv.DictReader(source)

            self.assertEqual(["way", "floor", "sign", "style", "count"], rows.fieldnames)

        attach(records)
        self.assertGreater(len(before), 1500)
        self.assertEqual(before, {b["id"]: b["trades"] for b in records if "trades" in b})

        for row in before.values():
            self.assertLessEqual(len(row), 8)

            for entry in row:
                self.assertTrue(set(entry["sign"]) <= set(font))
                self.assertIn(entry["style"], range(7))

import unittest

import shapely as sh

import road_symbols as rs


def marker(key, x, z, layer="arrow", code=7, label="", angle=0):
    return dict(
        id=key, p=[dict(x=x, z=z)], angle=angle,
        layer=layer, k=code, name=label, length=5,
    )


class PaintClearance(unittest.TestCase):
    def test_repeated_visits_and_stop_bars(self):
        path = [dict(x=0, z=z) for z in (-11, -3, 1, 11, -11)]
        crossing = dict(a=dict(x=-5, z=0), b=dict(x=5, z=0), width=6)
        data = dict(
            paint=[
                dict(p=path, id="stop", k=4),
                dict(p=path, id="stripe", k=6),
            ],
            walks=[crossing, crossing],
        )

        cuts = rs.paint_clearance(data, [])
        self.assertEqual(len(cuts), 2)

        for cut, centre in zip(cuts, (11, 33)):
            self.assertEqual(cut["index"], 1)
            self.assertEqual(cut["id"], "stripe")
            self.assertAlmostEqual(cut["first"], centre - 3.28)
            self.assertAlmostEqual(cut["last"], centre + 3.28)

    def test_bays_do_not_erase_centrelines(self):
        points = [dict(x=0, z=z) for z in (-10, 10)]
        records = [dict(p=points, id=str(k), k=k) for k in (1, 4, 6, 9, 10, 15)]
        area = dict(x=0, z=1, dx=0, dz=1, width=2.1, length=6)
        cuts = rs.paint_clearance(dict(paint=records, walks=[]), [], [area])

        self.assertEqual([9, 10], [int(p["id"]) for p in cuts])

        for cut in cuts:
            self.assertAlmostEqual(cut["first"], 7.77)
            self.assertAlmostEqual(cut["last"], 14.23)

    def test_diagonal_and_adjacent_hump(self):
        points = [dict(x=x, z=-x) for x in range(-10, 11)]
        crossing = dict(a=dict(x=-4, z=-4), b=dict(x=4, z=4), width=3.6)
        hump = dict(x=3, z=-3, dx=0, dz=1, width=4.5, length=3.6)
        data = dict(paint=[dict(p=points, id="median", k=1)], walks=[crossing])
        cuts = rs.paint_clearance(data, [hump])

        self.assertEqual(len(cuts), 1)
        self.assertAlmostEqual(cuts[0]["first"], 200 ** .5 - 2.08, places=3)
        self.assertGreater(cuts[0]["last"], 20)


class SymbolPlacement(unittest.TestCase):
    def build(self, records, obstacles=()):
        surface = sh.box(-1.45, -20, 1.45, 20)
        symbols, changes = rs.place(records, surface, list(obstacles))
        boxes = [rs.bounds(s) for s in symbols]

        for i, box in enumerate(boxes):
            self.assertTrue(surface.covers(box))
            self.assertFalse(any(box.intersects(other) for other in boxes[i + 1:]))
            self.assertFalse(any(box.intersects(other) for other in obstacles))

        return {s["id"]: s for s in symbols}, changes

    def test_approach_label_below_arrow(self):
        for heading, direction in [(0, 1), (180, -1)]:
            records = [
                marker("a", 0, 7, angle=heading),
                marker("b", .12, 7, "text", 1, "종합", heading),
                marker("c", .12, 7 - direction * 5, "text", 1, "운동장", heading),
            ]
            placed, _ = self.build(records)

            self.assertEqual(len(placed), 3)
            self.assertGreater((placed["a"]["z"] - placed["b"]["z"]) * direction, 3)
            self.assertGreater((placed["b"]["z"] - placed["c"]["z"]) * direction, 2)

    def test_conflicts_and_duplicates(self):
        records = [
            marker("a", .2, -2, code=12),
            marker("a", .2, -2, code=12),
            marker("b", -.1, 9, "text", 1, "보호구역"),
            marker("c", 9, -10),
        ]
        blocks = [sh.box(-2, 0, 2, 2), sh.box(-2, 9.25, 2, 10)]

        placed, changes = self.build(records, blocks)

        self.assertEqual(set(placed), {"a", "b"})
        self.assertEqual(placed["a"]["k"], 12)
        self.assertEqual(records[0]["p"][0]["z"], -2)
        self.assertTrue(any(c["reason"] == "duplicate" for c in changes))

    def test_fail_closed_at_the_stop_line(self):
        symbols, notes = self.build([marker("a", 0, 0)], [sh.box(-2, -6, 2, 6)])

        self.assertFalse(symbols)
        self.assertEqual(notes[0]["reason"], "clearance")

    def test_yeoksam_turns(self):
        marks = [
            marker("05-0000092879", 0, 0, code=12),
            marker("05-0000213046", 0, 10, code=7),
            marker("05-0000192238", 0, -10, code=9),
        ]
        symbols, _ = self.build(marks)

        self.assertEqual([symbols[m["id"]]["k"] for m in marks], [5, 5, 6])

    def test_text_height_and_scale(self):
        records = [
            marker("a", 0, 0, "text", 1, "어린이"),
            marker("b", 0, -3, "text", 1, "보호구역"),
            marker("c", 0, -6, "text", 1, "30"),
        ]
        placed, _ = self.build(records)

        self.assertEqual(len(placed), 3)
        self.assertTrue(placed["c"]["school"])
        self.assertLessEqual(placed["a"]["length"], 2.4)
        self.assertEqual(placed, self.build(records[::-1])[0])


if __name__ == "__main__":
    unittest.main()

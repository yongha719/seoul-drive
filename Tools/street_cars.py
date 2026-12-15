"""Three additional original bodies on the same two animated wheelbases."""

from math import pi, sin
from mathutils import Vector

from fleet import Car, FRONT, PI2, RIGHT, UP, curve, mix, smooth, steps


class UrbanCar(Car):
    door_opens = False
    roof_rails = False
    spoke_count = 7

    def spokes(self, part, hub, axis, lip, spoke):
        for i in range(self.spoke_count):
            angle = PI2 * i / self.spoke_count
            twist = .245 if self.suv else -.16
            inner = hub + .094 * axis + spoke(angle) * .048
            outer = hub + .107 * axis + spoke(angle + twist) * lip
            beam = outer - inner
            cross = axis.cross(beam).normalized()
            centre = .5 * (inner + outer)
            width = .07 if self.suv else .041

            part.block(centre, [axis * .022, beam, cross * width], "Graphite")
            part.block(
                centre + axis * .012 + cross * .011,
                [axis * .004, beam, cross * (width - .023)], "Alloy",
            )

    def marker(self, sign, x, z, size, color):
        point, normal = self.moulding(sign, x, z, .008)

        self.body.oval(point, (size, size * .55, size), "Seam", 10, 5)
        self.body.oval(point + normal * .003, (size * .8, size * .45, size * .8), color, 10, 5)

    def rear_trim(self, lower, latch):
        if not self.detail:
            return

        self.band(-1, -.214, .214, latch - .037, latch - .018, "Seam", .017)
        self.marker(-1, 0, latch, .015, "Glass")

        for side in (-1, 1):
            for x in (.265, .606):
                self.marker(-1, x * side, lower + .053, .015, "Paint")

            lower_corner = [
                (0, lower + .026), (.353, lower + .026),
                (.392, lower + .038), (.405, lower + .095),
                (.416, latch + .135),
            ]
            points = [self.moulding(-1, x * side, z, .004)[0] for x, z in lower_corner]

            self.body.line(points, .003, "Seam")

    def stop_strip(self, y, span):
        tail = [self.top(y, t) - FRONT * .012 + UP * .009 for t in steps(-span, span, 19)]

        self.body.line(tail, .011, "Lens", 6)
        self.stop.line([p - FRONT * .007 + UP * .004 for p in tail], .01, "Brake", 6)

    def spoiler(self, y, extension, color):
        lip = []

        for t in steps(-1, 1, 26):
            start = self.top(y, t)
            back = start - FRONT * extension + UP * (.035 - .025 * t * t)
            lip.append([start - UP * .02, start + UP * .009, back, back - UP * .026])

        self.body.surface(lip, color, lambda i, j: (FRONT, UP, -FRONT)[j])
        self.body.surface([[row[0], row[-1]] for row in lip], "Graphite", -UP)
        edge = [row[-1] for row in lip[8:-8]]

        self.body.line(edge, .012, "Lens")
        self.stop.line([p - FRONT * .009 for p in edge], .01, "Brake")

    def deck(self):
        super().deck()

        if not self.detail:
            return

        for i in range(7):
            y = mix(self.glass_start + .047, self.back - .036, i / 6)
            points = [self.top(y, u) + UP * .0035 for u in steps(-.84, .84, 17)]

            self.body.line(points, .0014, "Steel", 3)

    def daytime(self, side, top):
        lamp = self.left if side < 0 else self.right

        self.band(
            1, side * .433, side * .863,
            lambda t: top - .119 + .066 * t,
            lambda t: top + .008 + .065 * t * t,
            "GlassEdge", .016,
        )
        self.band(
            1, side * .48, side * .841,
            lambda t: top - .018 + .052 * t * t,
            lambda t: top - .001 + .052 * t * t,
            "WhiteLamp", .023,
        )
        self.band(
            1, side * .508, side * .831,
            lambda t: top - .101 + .061 * t,
            lambda t: top - .081 + .061 * t,
            "Signal", .03, lamp,
        )

        if self.detail:
            for i in range(3):
                x = .51 + i * .073
                z = top - .078 + i * .017

                self.band(1, side * x, side * (x + .059), z, z + .044, "Optic", .023, resolution=4)
                self.band(
                    1, side * (x + .006), side * (x + .049),
                    z + .005, z + .032, "WhiteLamp", .029, resolution=3,
                )


class Liftback(UrbanCar):
    """Low sloping roof with a short rear deck and separated tail clusters."""
    spoke_count = 10

    def fit_cabin(self):
        self.glass_start = -2.047
        self.glass_end = 1.331
        self.rear = -1.566
        self.back = -.856
        self.pillar = .278

    def height(self, y):
        return curve([
            (-self.half, .881), (-2.196, .939), (-2.047, .979),
            (-1.826, 1.044), (-1.463, 1.178), (-.856, 1.357),
            (-.382, 1.415), (-.116, 1.412), (.278, 1.365),
            (.528, 1.274), (.94, 1.038), (1.331, .871),
            (1.704, .858), (1.973, .819), (self.half, .712),
        ], y)

    def belt(self, y):
        return super().belt(y) + .024 * smooth(-2.28, -1.77, y) * smooth(.8, -.96, y)

    def nose(self):
        self.band(1, -.802, .802, .162, .222, "Graphite", .016, resolution=28)
        self.band(
            1, -.609, .609, .208,
            lambda t: .366 + .113 * (2 * t - 1) ** 4,
            "Liner", .012, resolution=28,
        )

        if self.detail:
            for i in range(3):
                z = .243 + i * .046

                self.band(1, -.58, .58, z, z + .009, "Steel", .021, resolution=22)

        self.badge(1, .622)

        for s in (-1, 1):
            self.daytime(s, .68)
            self.band(1, .668 * s, .802 * s, .233, lambda t: .42 + .091 * t, "GlassEdge", .016)
            self.band(1, .756 * s, .779 * s, .319, .501, "WhiteLamp", .024)

    def tail(self):
        self.band(-1, -.853, .853, .17, lambda t: .286 + .116 * (2 * t - 1) ** 6, "Vinyl", .014)
        self.band(-1, -.542, .542, .216, .246, "Steel", .018, resolution=24)
        self.badge(-1, .741)
        self.rear_trim(.297, .632)
        self.stop_strip(-.961, .36)

        for s in (-1, 1):
            turn = self.left if s < 0 else self.right
            self.band(
                -1, .251 * s, .851 * s,
                lambda t: .687 - .054 * t + .061 * t * t,
                lambda t: .793 + .076 * t,
                "Lens", .017, resolution=21,
            )
            self.band(-1, .352 * s, .759 * s, .709, .771, "GlassEdge", .022)
            self.band(-1, .373 * s, .708 * s, .718, .74, "Signal", .032, turn)
            self.band(-1, .304 * s, .798 * s, .69, .708, "Position", .031)
            self.band(-1, .772 * s, .81 * s, .695, .827, "Position", .029)
            self.band(
                -1, .269 * s, .815 * s,
                lambda t: .763 + .068 * t,
                lambda t: .781 + .068 * t, "Position", .023,
            )
            self.band(
                -1, .334 * s, .814 * s,
                lambda t: .738 + .055 * t,
                lambda t: .781 + .061 * t, "Brake", .034, self.stop,
            )
            self.band(-1, .786 * s, .824 * s, .69, .834, "Brake", .035, self.stop)
            self.band(-1, .664 * s, .807 * s, .326, .353, "Reflector", .016)

            if self.detail:
                points = [self.side(s, y, .872, .014) for y in steps(-2.282, -1.929, 12)]

                self.body.line(points, .021, "Lens")
                self.body.line([p + UP * .009 + RIGHT * s * .016 for p in points], .009, "Position")

        wing = [self.top(-2.265, u) + UP * .023 for u in steps(-.92, .92, 35)]

        self.body.line(wing, .022, "Graphite", 7)

class Cross(UrbanCar):
    """Lower two-tone crossover, stepped belt line and two vertical lamp blades."""
    spoke_count = 5

    def fit_cabin(self):
        self.glass_start = -2.158
        self.glass_end = 1.326
        self.rear = -1.723
        self.back = -1.19
        self.pillar = .386

    def height(self, y):
        return curve([
            (-self.half, .997), (-2.158, 1.101), (-1.823, 1.317),
            (-1.52, 1.437), (-1.19, 1.496), (-.68, 1.525),
            (-.08, 1.536), (.386, 1.488), (.691, 1.397),
            (1.08, 1.144), (1.326, 1.005), (1.713, .989),
            (2.19, .929), (self.half, .87),
        ], y)

    def belt(self, y):
        return super().belt(y) + .029 * smooth(-2.33, -1.621, y) * smooth(-.31, -1.421, y)

    def deck(self):
        super().deck()
        self.spoiler(-1.291, .196, "Graphite")

        if self.detail:
            for s in (-1, 1):
                rail = [self.top(y, .896 * s) + UP * .022 for y in steps(-1.12, .326, 23)]

                self.body.line(rail, .015, "Graphite", 7)
                self.body.line([p + RIGHT * .011 * s for p in rail], .007, "Alloy", 7)

    def nose(self):
        self.band(1, -.84, .84, .229, .342, "Vinyl", .016)
        self.band(1, -.652, .652, .245, .309, "Steel", .024)
        self.band(
            1, -.535, .535,
            lambda t: .341 + .121 * (2 * t - 1) ** 4,
            .808, "GlassEdge", .012, resolution=40,
        )
        self.band(1, -.522, .522, .783, .814, "Chrome", .016, resolution=30)

        if self.detail:
            for i in range(-9, 10):
                x = i * .053
                bottom = .343 + .136 * (i / 10) ** 4

                self.band(1, x - .014, x + .014, bottom, .784, "Graphite", .019, resolution=3)
                self.band(1, x + .006, x + .016, bottom, .778, "Alloy", .021, resolution=3)

        self.badge(1, .707)

        for s in (-1, 1):
            lamp = self.left if s < 0 else self.right
            self.band(1, s * .578, s * .812, .322, .64, "Vinyl", .018)
            self.band(1, s * .619, s * .819, .409, .823, "GlassEdge", .021)
            self.band(1, s * .682, s * .713, .53, .827, "WhiteLamp", .024)
            self.band(1, s * .759, s * .782, .507, .84, "WhiteLamp", .025)
            self.band(1, s * .66, s * .802, .466, .498, "Signal", .028, lamp)
            self.band(1, s * .589, s * .796, .349, .379, "Steel", .023)

    def tail(self):
        self.band(-1, -.864, .864, .231, lambda t: .388 + .139 * (2 * t - 1) ** 6, "Vinyl", .015)
        self.band(-1, -.622, .622, .234, .305, "Steel", .024)
        self.band(-1, -.552, .552, .841, .882, "Graphite", .013)
        self.rear_trim(.371, .708)
        self.badge(-1, .867)

        for s in (-1, 1):
            turn = self.left if s < 0 else self.right
            self.band(-1, .594 * s, .849 * s, .575, lambda t: .954 + .053 * t, "Lens", .018)
            self.band(-1, .465 * s, .825 * s, .811, .926, "GlassEdge", .023)
            self.band(-1, .497 * s, .783 * s, .828, .85, "Signal", .032, turn)
            self.band(-1, .502 * s, .803 * s, .876, .912, "Brake", .034, self.stop)

            for x in (.639, .767):
                self.band(-1, x * s, (x + .042) * s, .623, .959, "Position", .027)
                self.band(-1, x * s, (x + .054) * s, .664, .929, "Brake", .035, self.stop)

            self.band(-1, .666 * s, .81 * s, .398, .427, "Reflector", .022)

            if self.detail:
                seam = [self.side(s, y, .905, .017) for y in steps(-2.308, -1.957, 11)]
                points = [self.window(s, y, .21, .015) for y in steps(-2.148, -1.866, 10)]

                self.body.line(seam, .027, "Lens")
                self.body.line(points, .013, "Graphite")

        if self.detail:
            self.body.line(
                [self.top(-1.998 + .048 * t, .57 * t) + UP * .012 for t in steps(0, 1, 9)],
                .014, "Graphite", 8,
            )

class Courier(UrbanCar):
    """Compact commercial van with blind cargo sides and a pair of barn doors."""
    spoke_count = 8

    def fit_cabin(self):
        self.glass_start = -2.375
        self.glass_end = 1.62
        self.back = -2.362
        self.rear = -.146
        self.end = 1.107
        self.pillar = .797
        self.shut = -1.29

    def width(self, y):
        width = super().width(y)
        full = .921 + .008 * smooth(-.45, -1.6, y)
        weight = smooth(-2.36, -2.115, y) * smooth(1.745, 1.196, y)

        return mix(width, full, weight)

    def height(self, y):
        return curve([
            (-self.half, 1.844), (-2.28, 1.885), (-2.087, 1.903),
            (-1.127, 1.916), (.383, 1.917), (.638, 1.892),
            (.797, 1.814), (1.09, 1.536), (1.534, 1.131),
            (1.62, 1.085), (1.91, 1.009), (2.21, .906),
            (self.half, .868),
        ], y)

    def window(self, s, y, u, offset=0):
        low = self.belt(y)
        height = max(0, self.height(y) - low)
        roll = (.065 * u + .021 * u ** 5) * height
        width = self.side_x(y, 1) - roll

        return Vector((s * (width + offset), y, low + height * u))

    def side_windows(self, part, ys, sign):
        levels = [0, .06, .104, .47, .685, .799, .86, .917, 1]

        def glass(i, j):
            y = .5 * (ys[i] + ys[i + 1])
            u = .5 * (levels[j] + levels[j + 1])

            if -.034 < y < self.end and .06 < u < .86:
                if u < .104 or u > .799 or y < .065 or y > .76 and u > .685:
                    return "GlassEdge"

                return "Glass"

            return "Paint"

        part.surface([[self.window(sign, y, u) for u in levels] for y in ys], glass, RIGHT * sign)

        if self.detail:
            self.cargo_lines(sign)

    def cargo_lines(self, s):
        # Shallow stamped panel and the roller track of the sliding door.
        for lo, hi in ((-2.082, -1.392), (-1.26, -.184)):
            rail = [
                (lo + .059, .038), (hi - .053, .038), (hi, .103),
                (hi, .751), (hi - .06, .81), (lo + .054, .81),
                (lo, .753), (lo, .102), (lo + .059, .038),
            ]
            points = []

            for first, last in zip(rail, rail[1:]):
                for t in steps(0, 1, 8):
                    y = mix(first[0], last[0], t)
                    u = mix(first[1], last[1], t)

                    points.append(self.window(s, y, u, .006))

            self.body.line(points, .008, "Steel")
            self.body.line([p + UP * .011 for p in points], .007, "Paint")

        track = [self.side(s, y, .868, .017) for y in steps(-2.089, -1.204, 16)]
        side = [self.side(s, y, .369, .015) for y in steps(-.989, .982, 23)]

        self.body.line(track, .017, "Graphite", 7)
        self.body.line([p + UP * .015 for p in track], .008, "Alloy")
        self.body.line(side, .026, "Vinyl", 7)

    def deck(self):
        levels = steps(-1, 1, 14)

        def top(i, j):
            y = .5 * (self.sections[i] + self.sections[i + 1])

            if self.pillar < y < self.glass_end:
                return "GlassEdge" if j in (0, len(levels) - 2) else "Glass"

            return "Paint"

        self.body.surface([[self.top(y, u) for u in levels] for y in self.sections], top, UP)

        if self.detail:
            for y in (self.pillar, self.glass_end):
                seal = [self.top(y, u) + UP * .003 for u in levels]

                self.body.line(seal, .009, "GlassEdge")

            for u in steps(-.732, .732, 8):
                run = [self.top(y, u) + UP * .009 for y in steps(-2.1, .593, 19)]

                self.body.line(run, .021, "Paint", 6)

            for s in (-1, 1):
                wiper = [
                    self.top(1.544 - .027 * t, s * .447 + .375 * t) + UP * .018
                    for t in steps(-1, 1, 12)
                ]

                self.body.line(wiper, .014, "Vinyl")

    def nose(self):
        self.band(1, -.861, .861, .231, .427, "Vinyl", .014, resolution=32)
        self.band(1, -.527, .527, .281, .437, "Liner", .019)
        self.band(1, -.458, .458, .563, .791, "Graphite", .013)

        for i in range(3):
            z = .584 + i * .077

            self.band(1, -.448, .448, z, z + .019, "Steel", .022)

        self.badge(1, .693)

        for s in (-1, 1):
            turn = self.left if s < 0 else self.right
            self.band(1, .496 * s, .825 * s, .621, .813, "Optic", .017)
            self.band(1, .526 * s, .742 * s, .658, .758, "WhiteLamp", .024)
            self.band(1, .769 * s, .811 * s, .634, .794, "AmberLens", .023)
            self.band(1, .759 * s, .823 * s, .627, .805, "Signal", .033, turn)
            self.band(1, .615 * s, .784 * s, .304, .391, "Liner", .023)
            self.band(1, .647 * s, .731 * s, .324, .371, "Optic", .024)

    def fascia(self, sign):
        if sign > 0 or not self.detail:
            super().fascia(sign)
            return

        # Keep the same bumper section as the closed van. Leave a real
        # opening between the D pillars from the sill to the header.
        y = -self.half
        belt = self.belt(y)
        threshold = .651
        lintel = 1.713
        edge = .54
        side = [.063, .145, .223, .35, .592, .738, .814, .859, .925, .983]
        levels = [self.sill] + [mix(self.sill, belt, t) for t in side]
        levels.extend([belt, threshold, lintel, 1.21, 1.39, 1.58])
        levels.sort()
        rows = []
        cap = []

        for height in levels:
            fraction = min(1, (height - self.sill) / (belt - self.sill))
            rise = max(0, (height - belt) / (self.height(y) - belt))
            width = self.window(1, y, rise).x if rise else self.side_x(y, fraction)
            bulge = .022 * sin(pi * fraction)
            corners = steps(edge, width, 5)
            centre = steps(-edge, edge, 20)
            row = []

            for x in [-v for v in corners[:0:-1]] + centre + corners[1:]:
                z = y - bulge * (1 - (x / width) ** 2)
                row.append(Vector((x, z, height)))

            rows.append(row)

        for point in rows[-1]:
            cap.append(self.top(y, point.x / width))

        rows.append(cap)
        bottom = levels.index(threshold)
        top = levels.index(lintel)

        self.body.surface(rows[:bottom + 1], "Paint", -FRONT)
        self.body.surface([r[:6] for r in rows[bottom:top + 1]], "Paint", -FRONT)
        self.body.surface([r[-6:] for r in rows[bottom:top + 1]], "Paint", -FRONT)
        self.body.surface(rows[top:], "Paint", -FRONT)

        self.cargo_liner()
        self.tail()

    def cargo_liner(self):
        inside = self.part("LoadSpace")

        inside.box((0, -1.39, .633), (1.45, 1.95, .068), "Vinyl")
        inside.box((0, -.427, 1.16), (1.47, .075, 1.19), "Liner")
        inside.box((0, -1.38, 1.735), (1.48, 1.96, .067), "Thread")

        for x in steps(-.67, .67, 11):
            inside.box((x, -1.42, .67), (.019, 1.85, .006), "Steel")

        for s in (-1, 1):
            inside.box((.736 * s, -1.37, 1.182), (.055, 1.87, 1.102), "Delivery")
            inside.box((.616 * s, -2.335, 1.206), (.183, .041, 1.142), "Graphite")
            inside.box((.542 * s, -2.359, 1.18), (.046, .053, 1.061), "Rubber")
            inside.box((.701 * s, -1.37, 1.114), (.022, 1.78, .044), "Alloy")

            for y in (-.61, -.995, -1.55, -1.999):
                inside.box((.704 * s, y, 1.22), (.021, .023, .98), "Thread")

        for x, bottom, depth, height, color in [
            (-.356, .674, -1.968, .274, "Kraft"),
            (-.356, .949, -1.953, .21, "Manila"),
            (-.282, 1.16, -1.891, .194, "Kraft"),
            (.261, .674, -1.956, .34, "Manila"),
            (.212, 1.015, -1.857, .194, "Kraft"),
            (.291, .674, -1.237, .417, "Kraft"),
            (-.283, .674, -1.207, .514, "Kraft"),
            (-.322, 1.19, -1.254, .329, "Manila"),
        ]:
            self.carton(inside, x, depth, bottom, height, color)

    @staticmethod
    def carton(part, x, y, bottom, height, color):
        z = bottom + height * .5

        part.box((x, y, z), (.461, .344, height), color)
        part.box((x, y, z), (.054, .348, height + .003), "Tape")
        part.box((x - .091, y - .174, z + .027), (.114, .003, .071), "Waybill")

        for offset in (-.118, -.106, -.093, -.085, -.081, -.061):
            part.box((x + offset, y - .176, z + .024), (.004, .002, .032), "Graphite")

    def cargo_door(self, side):
        pivot = (.542 * side, -2.417, 1.184)
        name = "CargoR" if side > 0 else "CargoL"
        panel = self.part(name, pivot)
        mid = .269 * side

        panel.box((mid, -2.373, 1.182), (.526, .056, 1.052), "Paint")
        panel.box((mid, -2.34, 1.181), (.489, .022, 1.002), "Vinyl")
        panel.box((mid, -2.326, 1.314), (.415, .017, .429), "Tint")
        panel.box((mid, -2.322, .864), (.378, .026, .297), "Thread")
        panel.box((mid, -2.405, 1.319), (.476, .021, .495), "GlassEdge")
        panel.box((mid, -2.415, 1.32), (.437, .017, .451), "Tint")
        panel.box((mid, -2.406, .694), (.437, .015, .015), "Piping")
        panel.box((.409 * side, -2.308, 1.02), (.089, .019, .032), "Reflector")

        for z in (.874, 1.536):
            self.body.box((.564 * side, -2.395, z), (.041, .05, .067), "Steel")
            panel.box((.51 * side, -2.412, z), (.073, .036, .058), "Graphite")
            panel.line([(.54 * side, -2.43, z - .032), (.54 * side, -2.43, z + .032)], .019, "Steel", 8)

        if side < 0:
            panel.box((-.163, -2.419, .974), (.177, .047, .044), "Graphite")
            panel.box((-.163, -2.443, .986), (.149, .007, .014), "Alloy")
            panel.box((-.143, -2.307, .983), (.105, .025, .042), "Steel")

    def tail(self):
        self.band(-1, -.84, .84, .217, .412, "Vinyl", .016, resolution=28)
        self.band(-1, -.471, .471, .302, .41, "Graphite", .021)
        self.body.box((0, -2.396, 1.783), (.391, .029, .049), "Lens")
        self.stop.box((0, -2.415, 1.787), (.372, .014, .04), "Brake")

        for s in (-1, 1):
            lamp = self.left if s < 0 else self.right
            self.band(-1, .573 * s, .754 * s, .639, .948, "Lens", .018)
            self.band(-1, .595 * s, .707 * s, .853, .931, "Position", .025)
            self.band(-1, .596 * s, .714 * s, .774, .832, "Optic", .025)
            self.band(-1, .585 * s, .731 * s, .769, .835, "Signal", .032, lamp)
            self.band(-1, .596 * s, .709 * s, .661, .752, "Reflector", .026)
            self.band(-1, .589 * s, .73 * s, .653, .756, "Brake", .034, self.stop)
            self.band(-1, .638 * s, .799 * s, .349, .383, "Reflector", .027)

            if self.detail:
                self.cargo_door(s)
            else:
                self.body.box((.271 * s, -2.389, 1.319), (.476, .021, .495), "GlassEdge")
                self.body.box((.271 * s, -2.398, 1.32), (.437, .017, .451), "Tint")

        if not self.detail:
            self.body.box((-.16, -2.392, .974), (.177, .056, .044), "Graphite")

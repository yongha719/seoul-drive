"""Original ten-metre low-floor city bus with two independent boarding portals."""
from math import cos, pi, sin, sqrt

from mathutils import Vector

from fleet import FRONT, RIGHT, UP, PI2, Part, clamp, make_parent, mix, steps


class Coach:
    half = 5.33
    side_end = 5.03
    axle = 2.94
    radius = .496
    arch = .609
    threshold = .304

    def __init__(self, detail):
        self.detail = detail
        self.parts = {}
        self.body = self.part("Coach")
        self.stop = self.part("Stop")
        self.left = self.part("Left")
        self.right = self.part("Right")

    def part(self, key, pivot=(0, 0, 0)):
        part = Part(key, pivot)

        self.parts[key] = part

        return part

    @staticmethod
    def width(z):
        lower = .068 * clamp((.413 - z) / .183)
        top = .043 * clamp((z - 2.51) / .415) + .088 * clamp((z - 2.925) / .114)

        return 1.234 - lower - top

    def arch_height(self, y):
        radius = self.arch
        gap = abs(abs(y) - self.axle)

        if gap >= radius:
            return .231

        return self.radius + sqrt(radius * radius - gap * gap)

    def side(self, sign, start, end):
        columns = [start, end]

        for axle in (-self.axle, self.axle):
            if start < axle < end:
                columns.extend([axle - self.arch, axle + self.arch])

                for angle in steps(.01, pi - .01, 24 if self.detail else 10):
                    columns.append(axle + self.arch * cos(angle))

        columns.sort()
        face = RIGHT * sign
        color = self.body
        contours = [.231, .412, 1.143, 1.19, 1.233, 1.346, 2.414, 2.53, 2.616, 2.814, 2.925, 3.039]
        stripes = [
            "Graphite", "Paint", "Seam", "GlassEdge", "Tint", "Glass", "Tint",
            "GlassEdge", "Paint", "Paint", "Paint",
        ]

        for index, finish in enumerate(stripes):
            panel = []

            for z in contours[index:index + 2]:
                row = []

                for y in columns:
                    top = max(z, self.arch_height(y))

                    row.append((self.width(top) * sign, y, top))

                panel.append(row)

            color.surface(panel, finish, face)

        bays = max(1, round((end - start) / 1.43))

        for edge in steps(start + .048, end - .048, bays):
            color.box((sign * 1.232, edge, 1.894), (.027, .073, 1.393), "GlassEdge")

        if not self.detail:
            return

        # Rubber window seals, an upper vent and a white coach line below the roof.
        for z, thickness, finish in [(.397, .026, "Alloy"), (1.196, .024, "GlassEdge"),
                                      (2.17, .036, "GlassEdge"), (2.748, .085, "Pearl")]:
            extents = [(start, end)]

            if z < .5:
                extents = []

                for low, high in zip(columns, columns[1:]):
                    if self.arch_height((low + high) * .5) < z:
                        extents.append((low, high))

            for low, high in extents:
                x = sign * (self.width(z) + .007)

                color.box((x, (low + high) / 2, z), (.018, high - low, thickness), finish)

        for axis in (-self.axle, self.axle):
            if not start < axis < end:
                continue

            ring = [Vector((1.231 * sign, axis - self.arch, .333))]

            for theta in steps(pi, 0, 24):
                ring.append(Vector((1.231 * sign, axis + self.arch * cos(theta), self.radius + self.arch * sin(theta))))

            ring.append(Vector((1.231 * sign, axis + self.arch, .333)))

            color.line(ring, .031, "Rubber", 8)
            color.surface([ring, [v - face * .216 for v in ring]], "Liner", -UP)
            color.box((1.078 * sign, axis - .595, .283), (.263, .05, .346), "Rubber")

        for y in [-4.81, -3.75, -1.985, -1.133, 1.91, 3.611, 4.938]:
            if not start + .05 < y < end - .05:
                continue

            color.box((sign * 1.237, y, .796), (.012, .012, .721), "Seam")
            color.box((sign * 1.252, y, .59), (.034, .128, .072), "Graphite")
            color.box((sign * 1.273, y, .59), (.011, .091, .04), "AmberLens")

        if start < -4:
            for j in range(9):
                color.box((sign * 1.238, -4.329, .726 + j * .046), (.012, .814, .024), "GlassEdge")

            color.box((sign * 1.239, -4.32, 1.893), (.018, .814, .641), "GlassEdge")

    def portal(self, name, at):
        half = .609
        x = 1.234
        top = 2.535
        bottom = self.threshold

        for z, h, tint in [(2.585, .103, "GlassEdge"), (2.679, .085, "Paint"),
                           (2.749, .071, "Pearl"), (2.852, .153, "Paint"), (2.991, .132, "Paint")]:
            self.body.box((self.width(z) - .051, at, z), (.102, 2 * half, h), tint)

        self.body.box((.918, at, .247), (.645, 1.229, .111), "Graphite")
        self.body.box((1.21, at, .296), (.075, 1.227, .022), "Safety")

        if not self.detail:
            self.body.box((x, at, 1.41), (.03, half * 2, 2.218), "Tint")
            self.body.box((x + .02, at, 1.41), (.025, .045, 2.218), "Rubber")

            return

        # A visible floor and aisle behind the sliding leaves. There is no
        # static panel behind either opening to cut through a boarding figure.
        self.body.box((.178, at, .267), (1.907, 1.34, .074), "Vinyl")
        self.body.box((.342, at, 2.456), (1.785, 1.311, .15), "Liner")
        self.body.box((-.585, at, 1.331), (.072, 1.61, 2.303), "Graphite")
        self.body.box((.71, at, 2.37), (.069, .92, .02), "Service")

        for sign in (-1, 1):
            z = (top + bottom) * .5
            y = at + sign * half
            origin = (x + .012, at + sign * half / 2, z)
            door = self.part(name + ("Front" if sign > 0 else "Rear"), origin)
            left = origin[1]

            self.body.box((.375, y + sign * .039, 1.303), (1.657, .078, 2.003), "Vinyl")
            self.body.box((x - .045, y, z), (.091, .046, top - bottom), "Rubber")
            self.body.line([
                (.931, y - sign * .05, .315),
                (.931, y - sign * .05, 1.85),
                (.87, y - sign * .07, 1.92),
                (.407, y - sign * .073, 1.92),
            ], .02, "Safety", 8)
            self.body.box((.751, y - sign * .101, .948), (.129, .094, .506), "Steel")

            if name == "Entry" and sign < 0:
                self.body.box((.834, y + .093, 1.167), (.157, .217, .255), "Rubber")
                self.body.box((.917, y + .093, 1.221), (.016, .153, .071), "Display")

            door.box(origin, (.046, half - .008, top - bottom), "GlassEdge")
            door.box((x + .041, left, 1.529), (.014, half - .093, 1.807), "Glass")
            door.box((x + .051, left, .455), (.022, half - .081, .228), "Paint")
            door.box((x + .055, left, .319), (.012, half - .039, .037), "Safety")
            door.box((x + .055, left, 1.307), (.013, half - .034, .032), "Rubber")
            door.box((x + .059, left, 1.141), (.015, .207, .107), "Safety")
            door.box((x + .064, left, 1.141), (.011, .157, .055), "Rubber")

    @staticmethod
    def front_y(x, z):
        return 5.324 - .052 * x * x - .078 * clamp((z - 1.03) / 1.7) - .046 * clamp((z - 2.9) / .16)

    @staticmethod
    def rear_y(x, z):
        return 5.32 - .036 * x * x - .094 * clamp((z - 2.22) / .83)

    def wrap_end(self, sign):
        front = sign == 1
        face = FRONT * sign
        shape = self.front_y if front else self.rear_y
        ends = 8 if self.detail else 4
        count = 24 if self.detail else 10
        start = 1.011
        profile = list(steps(-start, start, count))

        def rim(z, side):
            curve = []
            reach = self.width(z) - start
            depth = shape(start, z) - self.side_end

            for angle in steps(0, pi / 2, ends)[1:]:
                x = start + reach * sin(angle)
                y = self.side_end + depth * cos(angle)

                curve.append((x * side, sign * y, z))

            return curve

        def contour(z):
            points = [(x, shape(x, z) * sign, z) for x in profile]

            return rim(z, -1)[::-1] + points + rim(z, 1)

        bands = [
            (.231, "Graphite"), (.33, "Paint"), (.586, "Paint"), (.884, "GlassEdge"),
            (1.027, "GlassEdge"), (1.123, "Tint"), (1.254, "Glass"), (2.288, "GlassEdge"),
            (2.363, "Tint"), (2.779, "GlassEdge"), (2.917, "Paint"), (3.039, "Paint"),
        ]

        if not front:
            bands = [
                (.231, "Graphite"), (.354, "Paint"), (.811, "Paint"), (1.371, "Paint"),
                (1.762, "GlassEdge"), (1.858, "Tint"), (2.262, "GlassEdge"), (2.839, "Paint"),
                (2.956, "Paint"), (3.039, "Paint"),
            ]

        for (z, tint), (other, _) in zip(bands, bands[1:]):
            self.body.surface(
                [contour(z), contour(other)],
                tint,
                lambda i, j: face + RIGHT * (1 if j > ends + count else -1 if j < ends else 0),
            )

        self.body.box((0, sign * (5.242 if front else 5.305), 2.552), (1.983, .088, .421), "Liner")

        if self.detail:
            self.body.line(
                [(x, sign * (shape(x, .888) + .008), .888) for x in profile],
                .017, "Chrome", 8,
            )

        if front:
            self.driver_side()
        else:
            self.back_panel()
    def driver_side(self):
        body = self.body

        for sign in (-1, 1):
            flasher = self.left if sign < 0 else self.right
            around = .887 * sign

            body.oval((around, 5.29, .599), (.19, .041, .212), "GlassEdge", 14, 6)
            body.oval((around, 5.319, .625), (.104, .033, .112), "Optic", 12, 6)
            body.oval((around, 5.34, .62), (.076, .019, .076), "WhiteLamp", 12, 5)
            flasher.oval((around, 5.33, .463), (.073, .019, .035), "Signal", 10, 5)

            def sweep(x):
                height = .916 + .102 * (x - .53) ** 2 + .057 * (x - .57)

                return Vector((sign * x, self.front_y(x, height) + .016, height))

            body.line([sweep(x) for x in steps(.53, 1.016, 7)], .037, "WhiteLamp", 8)

            if not self.detail:
                continue

            body.line(
                [
                    (sign * .974, 5.095, 2.748),
                    (sign * 1.198, 5.261, 2.702),
                    (sign * 1.403, 5.287, 2.57),
                    (sign * 1.465, 5.232, 2.29),
                ],
                .044, "Graphite", 10,
            )
            body.oval((sign * 1.448, 5.22, 2.169), (.123, .118, .342), "GlassEdge", 18, 10)
            body.oval((sign * 1.451, 5.155, 2.201), (.11, .093, .221), "Optic", 14, 7)
            body.oval((sign * 1.445, 5.155, 1.969), (.096, .077, .093), "Optic", 14, 7)

            flasher.box((sign * 1.464, 5.338, 2.17), (.126, .014, .029), "Signal")
            body.box((sign * .996, 5.262, 1.749), (.07, .04, 1.247), "Graphite")

            for j in range(5):
                body.box((sign * (.781 + .041 * j), 5.234, 2.862), (.028, .023, .044), "Optic")

            body.line([
                (sign * .685, 5.318, 1.077),
                (sign * .387, 5.353, 1.321),
                (sign * .186, 5.327, 1.684),
            ], .013, "Rubber", 7)
            body.line([
                (sign * .317, 5.339, 1.204),
                (sign * .183, 5.312, 1.671),
                (sign * .041, 5.306, 2.248),
            ], .017, "GlassEdge", 7)
            body.oval((sign * .685, 5.321, 1.077), (.049, .026, .033), "Steel", 12, 6)

        if self.detail:
            body.box((0, 5.326, 1.692), (.025, .016, 1.156), "Seam")
            body.box((0, 5.31, .359), (1.281, .046, .041), "Steel")
            body.box((0, 5.237, 2.889), (1.053, .026, .067), "GlassEdge")

            for y in [.768, .743, .718]:
                body.box((0, 5.321, y), (1.279, .018, .012), "Steel")

    def back_panel(self):
        body = self.body

        body.box((0, -5.322, 1.279), (1.46, .04, .664), "FleetBlue")
        body.box((0, -5.35, 1.424), (1.233, .028, .243), "Pearl")
        body.box((0, -5.298, 2.941), (.803, .06, .066), "Lens")
        self.stop.box((0, -5.334, 2.946), (.714, .024, .04), "Brake")

        for sign in (-1, 1):
            x = .978 * sign
            flash = self.left if sign < 0 else self.right

            body.oval((x, -5.295, .962), (.134, .048, .502), "Graphite", 14, 8)
            body.oval((x, -5.321, 1.071), (.103, .028, .313), "Lens", 16, 8)
            body.line([(x + sign * .058, -5.353, 1.27), (x + sign * .058, -5.354, .936),
                       (x, -5.355, .893), (x - sign * .056, -5.354, .937)], .017, "Position", 8)
            body.oval((x, -5.34, .65), (.073, .03, .051), "Optic", 12, 6)
            self.stop.box((x - sign * .016, -5.366, 1.022), (.087, .035, .154), "Brake")
            flash.box((x, -5.363, .786), (.151, .03, .062), "Signal")
            flash.box((sign * 1.231, -4.83, .593), (.059, .11, .061), "Signal")
            body.box((.895 * sign, -5.312, .414), (.146, .029, .042), "Reflector")

            if self.detail:
                body.box((.815 * sign, -5.283, 1.073), (.017, .055, 1.078), "Graphite")
                body.box((.829 * sign, -5.277, 2.882), (.148, .049, .049), "Position")

                for i in range(7):
                    body.box((sign * .846, -5.256, 2.324 + i * .056), (.226, .073, .029), "GlassEdge")

        if self.detail:
            for i in range(8):
                body.box((0, -5.354, .899 + i * .041), (1.267, .048, .023), "Liner")

            for x in [-.549, .549]:
                body.box((x, -5.352, .615), (.252, .051, .083), "Graphite")
                body.box((x, -5.381, .627), (.223, .023, .034), "Alloy")

            body.oval((0, -5.36, 1.849), (.054, .03, .052), "Graphite")

    def roof(self):
        color = self.body

        color.box((0, 0, .303), (2.303, 10.34, .119), "Liner")
        color.box((0, 0, 2.992), (2.189, 10.259, .093), "Paint")

        for center, length, breadth, height, tint in [
            (2.393, 4.182, 1.997, .342, "Paint"),
            (-1.016, 2.329, 1.727, .247, "Pearl"),
            (-3.282, 1.893, 1.961, .294, "Paint"),
        ]:
            rings = []

            for offset, scale in [(0, 1), (.57, .98), (.91, .91), (1, .84)]:
                row = []

                for i in range(32 if self.detail else 16):
                    theta = PI2 * i / (32 if self.detail else 16)
                    x = abs(cos(theta)) ** .35 * (1 if cos(theta) > 0 else -1)
                    y = abs(sin(theta)) ** .35 * (1 if sin(theta) > 0 else -1)

                    row.append(Vector((x * scale * breadth / 2, center + y * scale * length / 2, 3.03 + offset * height)))

                rings.append(row)

            color.surface(rings, tint, lambda i, j: rings[i][j] - Vector((0, center, 3.01)), wrap=True)
            boundary = [color.vertex(v) for v in rings[-1]]
            middle = color.vertex((0, center, 3.03 + height))

            for i in range(len(boundary)):
                color.face((boundary[i-1], boundary[i], middle), tint, UP, False)

        if self.detail:
            for sign in [-1, 1]:
                for i in range(14):
                    color.box((.815 * sign, -1.432 + .077 * i, 3.158), (.036, .035, .126), "Graphite")

            for y in [-.491, -1.508]:
                for i in range(8):
                    color.box((0, y + i * .045 - .15, 3.286), (1.254, .023, .019), "Graphite")

    def wheel(self, side):
        origin = Vector((1.074 * side, self.axle, self.radius))
        wheel = self.part("RimL" if side < 0 else "RimR", origin)
        face = RIGHT * side
        count = 40 if self.detail else 16

        def radial(i):
            a = PI2 * i / count

            return FRONT * cos(a) + UP * sin(a)

        def ring(at, radius):
            return [origin + face * at + radial(i) * radius for i in range(count)]

        section = [
            (-.143, .288), (-.139, .427), (-.116, .476), (-.093, self.radius),
            (.091, self.radius), (.115, .479), (.143, .426), (.15, .345),
            (.144, .306), (.128, .291),
        ]

        if not self.detail:
            section = [(-.134, .379), (-.089, .496), (.091, .496), (.142, .401), (.138, .283)]

        wheel.surface([ring(*pair) for pair in section], "Rubber", lambda i, j: radial(j), wrap=True)
        wheel.surface([ring(.09, .013), ring(.111, .285), ring(.148, .307), ring(.143, .333)], "Alloy", face, wrap=True)
        wheel.oval(origin + face * .114, (.049, .134, .134), "Steel", 20, 7)

        if self.detail:
            edge = ring(.146, .294)
            wheel.line(edge + [edge[0]], .013, "Chrome", 7)

            for i in range(10):
                axle = radial(i * 4)
                bolt = origin + face * .138 + axle * .151
                vent = origin + face * .12 + axle * .231

                wheel.oval(bolt, (.026, .018, .018), "Chrome", 7, 4)
                wheel.oval(vent, (.013, .04, .04), "Rubber", 10, 5)
                wheel.oval(vent + face * .005, (.009, .033, .033), "Liner", 9, 4)

    def build(self):
        self.side(-1, -self.side_end, self.side_end)
        self.side(1, -self.side_end, .051)
        self.side(1, 1.269, 3.631)
        self.side(1, 4.849, self.side_end)
        self.portal("Entry", 4.24)
        self.portal("Exit", .66)
        self.wrap_end(-1)
        self.wrap_end(1)
        self.roof()
        self.wheel(-1)
        self.wheel(1)


def make_coach(name, detail, finishes):
    coach = Coach(detail)
    coach.build()
    parent, collection = make_parent(name, (8.604, 0, 0))
    objects = {}

    for component, material_group in coach.parts.items():
        obj = material_group.build(parent, collection, finishes)
        objects[component] = obj

        if component in ("Left", "Right", "Stop"):
            obj.hide_render = True
            obj.hide_viewport = True

        for slot in obj.material_slots:
            if slot.material.name == "Paint":
                slot.link = "OBJECT"
                slot.material = finishes["FleetBlue"]

        if component in ("RimL", "RimR"):
            rear = obj.copy()
            rear.location.y = -coach.axle
            collection.objects.link(rear)

    collection.hide_render = not detail
    collection.hide_viewport = not detail

    return objects

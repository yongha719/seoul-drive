"""Original urban delivery scooter with a posed courier and separate IK pivots.

Dimensions in metres. Blender +Y is forward and +Z is up. The centred
wheel is instanced on both axles by the same exporter as the car rims.
"""
from math import copysign, cos, pi, sin

from mathutils import Vector

from fleet import FRONT, PI2, RIGHT, UP, Part, make_parent, steps


def rounded(value, power):
    return copysign(abs(value) ** power, value)


def loft(mesh, rows, finish, sides, power=.8):
    """Build horizontal sections from height, station, half-width and half-depth."""
    profile = []

    for z, y, width, depth in rows:
        ring = []

        for j in range(sides):
            t = j * PI2 / sides
            x = width * rounded(cos(t), power)
            front = y + depth * rounded(sin(t), power)

            ring.append(Vector((x, front, z)))

        profile.append(ring)

    def outside(i, j):
        a = profile[i][j]
        b = profile[i][(j + 1) % sides]
        up = profile[i + 1][j] - a

        if up.length_squared < 1e-12 or (b - a).length_squared < 1e-12:
            return UP if i > 0 else -UP

        return (b - a).cross(up)

    mesh.surface(profile, finish, outside, wrap=True)


def sleeve(mesh, a, b, sections, finish, sides=12):
    """Skin an articulated limb, including the cuff and fabric folds."""
    a = Vector(a)
    b = Vector(b)
    v = (b - a).normalized()
    base = UP if abs(v.z) < .95 else FRONT
    u = base.cross(v).normalized()
    w = v.cross(u)
    radial = [u * cos(PI2 * j / sides) + w * sin(PI2 * j / sides) for j in range(sides)]
    points = []

    for t, radius in sections:
        middle = a.lerp(b, t)
        points.append([middle + direction * radius for direction in radial])

    mesh.surface(points, finish, lambda i, j: radial[j], wrap=True)


def arch(mesh, origin, profile, tint, count, start=0, end=PI2):
    rings = []
    radial = []
    center = Vector(origin)

    for t in steps(start, end, count + 1):
        normal = FRONT * cos(t) + UP * sin(t)

        rings.append([center + RIGHT * x + normal * radius for x, radius in profile])
        radial.append(normal)

    def outside(i, j):
        x, r = profile[j]
        x2, r2 = profile[j + 1]

        return radial[i] * (x2 - x) + RIGHT * (r - r2)

    mesh.surface(rings, tint, outside)


def wheel(mesh, detail):
    origin = mesh.pivot
    count = 36 if detail else 14
    rubber = [
        (-.035, .182), (-.059, .21), (-.061, .254), (-.051, .27),
        (-.024, .288), (0, .291), (.024, .288), (.051, .27),
        (.061, .254), (.059, .21), (.035, .182),
    ]

    if not detail:
        rubber = rubber[::2]
        rubber.insert(3, (0, .291))

    arch(mesh, origin, rubber, "Rubber", count)
    arch(mesh, origin, [(-.04, .173), (-.04, .19), (.04, .19), (.04, .173)], "Steel", count)
    arch(mesh, origin, [(.04, .174), (.02, .163), (-.02, .163), (-.04, .174)], "Graphite", count)

    mesh.line([origin - RIGHT * .066, origin + RIGHT * .066], .045, "Steel", 18 if detail else 8)

    for t in steps(0, PI2 * 5 / 6, 6):
        point = origin + (FRONT * cos(t) + UP * sin(t)) * .029
        direction = FRONT * cos(t + .28) + UP * sin(t + .28)
        side = RIGHT.cross(direction)

        mesh.block(point + direction * .072, [RIGHT * .04, side * .027, direction * .145], "Graphite")

        if detail:
            mesh.block(point + direction * .088 - RIGHT * .021, [
                RIGHT * .004, side * .011, direction * .122,
            ], "Alloy")

    if not detail:
        return

    arch(mesh, origin, [(.049, .068), (.049, .116), (.054, .116), (.054, .068)], "Alloy", 28)

    for t in steps(0, PI2 * 23 / 24, 24):
        mark = origin + RIGHT * .055 + (FRONT * cos(t) + UP * sin(t)) * .104

        mesh.oval(mark, (.0017, .005, .005), "Liner", 6, 4)

        for sign in (-1, 1):
            tread = []

            for x, r, rotation in [(.013, .29, 0), (.034, .283, .048), (.05, .27, .08)]:
                radial = FRONT * cos(t + rotation) + UP * sin(t + rotation)
                tread.append(origin + radial * r + RIGHT * x * sign)

            mesh.line(tread, .0026, "Tread", 4)


def running_gear(shell, detail):
    for s in (-1, 1):
        bottom = Vector((.086 * s, .71, .291))
        upper = Vector((.086 * s, .427, 1.029))
        axle = Vector((s * .094, -.71, .291))
        shock = Vector((s * .151, -.515, .657))

        shell.line([bottom, upper], .019, "Chrome", 10 if detail else 6)
        shell.line([bottom - UP * .026, bottom.lerp(upper, .339)], .032, "Graphite", 10)
        shell.line([axle, shock], .029, "Steel", 9)
        shell.line([axle, (.094 * s, -.103, .28)], .051, "Graphite", 9)

        if not detail:
            continue

        spring = []
        direction = (shock - axle).normalized()
        normal = direction.cross(RIGHT).normalized()

        for t in steps(.19, .91, 79):
            radial = normal * cos(t * PI2 * 11) + direction.cross(normal) * sin(t * PI2 * 11)
            spring.append(axle.lerp(shock, t) + radial * .037)

        shell.line(spring, .005, "Tread", 6)
        shell.oval(axle, (.019, .016, .016), "Steel", 12, 6)
        shell.oval(bottom, (.037, .034, .031), "Steel", 12, 6)

    cover = [(-.074, .297), (-.062, .321), (0, .337), (.062, .321), (.074, .297)]

    arch(shell, (0, .71, .291), cover, "Pearl", 25 if detail else 7, .45, 2.96)
    arch(shell, (0, -.71, .291), cover, "Vinyl", 22 if detail else 6, .2, 3.33)
    shell.oval((-.129, -.51, .32), (.068, .346, .103), "Graphite", 22 if detail else 8, 7)
    shell.line([(.135, -.152, .252), (.198, -.391, .293), (.199, -.898, .413)], .059, "Steel", 11)

    if detail:
        pipe = Vector((.201, -.935, .421))

        shell.oval(pipe, (.051, .03, .051), "Graphite")
        shell.oval(pipe - FRONT * .026, (.032, .013, .032), "Liner")
        shell.line([(.241, -.398, .306), (.246, -.839, .409)], .028, "Alloy", 8)
        shell.oval((-.172, -.68, .32), (.029, .091, .078), "Steel", 16, 7)


def fairing(shell, indicators, detail):
    sides = 24 if detail else 10
    loft(shell, [
        (.108, .043, 0, 0), (.112, .048, .166, .256),
        (.163, .046, .238, .301), (.191, .052, .239, .294),
        (.193, .052, 0, 0),
    ], "Vinyl", sides, .44)

    for sign in (-1, 1):
        shell.box((.19 * sign, .121, .186), (.144, .459, .019), "Tread")

        if detail:
            for j in range(9):
                shell.box((.19 * sign, -.072 + j * .045, .197), (.112, .005, .004), "Rubber")

    loft(shell, [
        (.125, .19, 0, 0), (.146, .172, .182, .267),
        (.284, .263, .152, .232), (.393, .391, .141, .135),
        (.466, .406, 0, 0),
    ], "Graphite", sides)
    loft(shell, [
        (.185, .368, .035, .128), (.355, .427, .19, .155),
        (.51, .476, .206, .16), (.67, .554, .222, .183),
        (.788, .562, .257, .24), (.873, .511, .231, .197),
        (.988, .474, .159, .098), (1, .479, 0, 0),
    ], lambda i, j: "Vinyl" if i in (0, 5, 6) else "Pearl", sides, .67)
    loft(shell, [
        (.75, .794, 0, 0), (.788, .761, .203, .058), (.817, .742, .219, .057),
        (.873, .704, .193, .041), (.903, .683, .099, .026),
    ], "GlassEdge", sides)
    loft(shell, [
        (.887, .651, .164, .02), (1.071, .583, .193, .028),
        (1.184, .549, .163, .024), (1.21, .538, .139, .012),
        (1.215, .538, 0, 0),
    ], "Glass", sides)

    for s, indicator in zip((-1, 1), indicators):
        lamp = [(s * .021, .815, .796), (s * .127, .81, .819), (s * .203, .744, .86)]
        lens = Vector((s * .224, .685, .792))
        mirror = Vector((s * .379, .495, 1.258))
        lever = (s * .305, .43, 1.051)

        shell.line(lamp, .012, "WhiteLamp", 7)
        shell.oval(lens, (.024, .047, .036), "AmberLens", 12 if detail else 6, 5)
        indicator.oval(lens, (.026, .049, .038), "Signal", 12 if detail else 6, 5)
        shell.line([(0, .427, 1.016), lever], .024, "Vinyl", 10)
        shell.line([(.233 * s, .43, 1.051), (.378 * s, .43, 1.051)], .021, "Rubber", 9)
        shell.line([(.217 * s, .44, 1.061), (.285 * s, .487, 1.189), mirror], .008, "Steel", 7)
        shell.oval(mirror, (.074, .029, .047), "Vinyl", 14 if detail else 7, 6)
        shell.oval(mirror - FRONT * .014, (.066, .021, .041), "Glass", 12 if detail else 6, 5)

        if detail:
            shell.line([(.22 * s, .459, 1.041), (.249 * s, .508, 1.037), (.362 * s, .499, 1.028)], .007, "Alloy", 6)
            shell.oval((s * .183, .588, .56), (.054, .063, .091), "Granite", 12, 6)
            shell.line([(.189 * s, .56, .48), (.248 * s, .60, .771), (.219 * s, .421, .814)], .008, "Vinyl")

    if detail:
        # Clamp, phone case and route screen between the controls.
        shell.line([(-.161, .458, .975), (-.141, .426, 1.108)], .012, "Steel", 7)
        shell.box((-.141, .432, 1.114), (.088, .035, .166), "Vinyl")
        shell.box((-.141, .413, 1.114), (.079, .006, .147), "Glass")
        shell.line([(-.174, .409, 1.143), (-.145, .409, 1.117), (-.145, .409, 1.072)], .004, "Display")


def seat_and_lamps(shell, brake, indicators, detail):
    sides = 24 if detail else 10

    loft(shell, [
        (.18, -.128, .106, .14), (.275, -.172, .163, .145),
        (.443, -.246, .148, .184), (.559, -.366, .178, .327),
        (.694, -.362, .213, .474), (.757, -.322, .192, .436),
        (.772, -.3, 0, 0),
    ], lambda i, j: "Graphite" if i < 3 else "Pearl", sides)
    loft(shell, [
        (.704, -.351, .164, .356), (.742, -.298, .188, .426),
        (.791, -.278, .177, .391), (.81, -.28, .142, .312),
        (.812, -.264, 0, 0),
    ], "Vinyl", sides, .64)
    loft(shell, [
        (.735, -.517, .14, .192), (.81, -.564, .177, .162),
        (.847, -.572, .154, .172), (.855, -.592, 0, 0),
    ], "Tread", sides)

    rear = [(-.205, -.731, .718), (-.152, -.814, .721), (0, -.85, .69),
            (.152, -.814, .721), (.205, -.731, .718)]

    shell.line(rear, .035, "Lens", 8)
    shell.line([(x, y - .029, z - .013) for x, y, z in rear], .011, "Position", 6)
    brake.line([(x, y - .032, z + .008) for x, y, z in rear], .016, "Brake", 6)
    shell.box((0, -1.014, .522), (.249, .016, .137), "FleetBlue")
    shell.box((0, -1.024, .522), (.241, .007, .129), "Pearl")

    for s, indicator in zip((-1, 1), indicators):
        lamp = Vector((s * .172, -.865, .632))

        shell.line([(.137 * s, -.744, .671), lamp], .016, "Graphite", 7)
        shell.oval(lamp, (.053, .025, .025), "AmberLens", 10, 6)
        indicator.oval(lamp, (.054, .0265, .026), "Signal", 10, 6)
        shell.line([(.129 * s, -.654, .695), (.11 * s, -.92, .625),
                    (.089 * s, -1.006, .492)], .017, "Vinyl")
        shell.line([(.139 * s, -.469, .667), (.178 * s, -.723, .872),
                    (.17 * s, -.96, .868)], .017, "Steel")

        if detail:
            shell.line([(.134 * s, -.093, .454), (.188 * s, -.235, .623),
                        (.19 * s, -.484, .68), (.12 * s, -.713, .646)], .015, "Granite")
            shell.oval((.087 * s, -1.028, .574), (.008, .005, .008), "Steel", 8, 4)


def cargo(shell, detail):
    n = 28 if detail else 12
    y = -.683

    loft(shell, [
        (.854, y, 0, 0), (.861, y, .264, .249),
        (.909, y, .312, .282), (1.182, y, .325, .294),
        (1.29, y, .325, .294), (1.306, y, .32, .285),
    ], "Delivery", n, .245)
    loft(shell, [
        (1.26, y, .321, .292), (1.276, y, .337, .304),
        (1.314, y, .339, .306), (1.34, y, .313, .281),
        (1.35, y, 0, 0),
    ], "Vinyl", n, .245)
    loft(shell, [
        (.955, y, .319, .29), (.992, y, .322, .292),
    ], "Tape", n, .245)

    shell.box((0, -.99, 1.231), (.096, .016, .126), "Alloy")
    shell.box((0, -1.001, 1.211), (.074, .011, .048), "Graphite")

    for side in (-1, 1):
        x = side * .207

        shell.box((x, -.977, 1.051), (.172, .01, .034), "Reflector")
        shell.box((side * .329, y, 1.131), (.008, .355, .129), "Pearl")

        if not detail:
            continue

        for z in (1.197, 1.281):
            shell.oval((side * .032, -1.003, z), (.006, .004, .006), "Steel", 8, 5)

        for d in (-1, 1):
            shell.box((side * .289, y + d * .235, 1.082), (.022, .021, .407), "Liner")
            shell.box((side * .33, y + d * .18, 1.133), (.01, .02, .132), "Piping")


HIP = Vector((-.116, -.094, .88))
KNEE = Vector((-.245, .266, .637))
ANKLE = Vector((-.207, .113, .283))
HEAD = Vector((0, .115, 1.562))


def legs(body, parts, detail):
    n = 14 if detail else 7
    for side in (-1, 1):
        hip = Vector((-HIP.x * side, HIP.y, HIP.z))
        knee = Vector((-KNEE.x * side, KNEE.y, KNEE.z))
        ankle = Vector((-ANKLE.x * side, ANKLE.y, ANKLE.z))
        thigh = parts["Thigh"] if side < 0 else body
        shin = parts["Shin"] if side < 0 else body
        boot = parts["Boot"] if side < 0 else body
        top = [(0, .102), (.42, .104), (.872, .078), (1, .075)]
        lower = [(0, .075), (.36, .079), (.81, .053), (1, .049)]

        if detail:
            top = [
                (0, .103), (.23, .115), (.46, .095), (.49, .099),
                (.61, .09), (.81, .08), (.86, .084), (.91, .076), (1, .079),
            ]
            lower = [
                (0, .075), (.14, .075), (.17, .072), (.27, .078),
                (.5, .07), (.68, .059), (.75, .062), (.83, .057),
                (.87, .061), (.93, .058), (1, .054),
            ]

        sleeve(thigh, hip, knee, top, "Denim", n)
        sleeve(shin, knee, ankle, lower, "Denim", n)
        thigh.oval(knee, (.081, .085, .081), "Denim", n, 8 if detail else 5)
        boot.oval(ankle, (.063, .066, .074), "Rubber", n, 7)
        boot.oval(ankle + FRONT * .068 - UP * .028, (.071, .139, .05), "Rubber", n, 7)
        boot.oval(ankle + FRONT * .071 - UP * .068, (.073, .14, .018), "Pearl", n, 7)

        if detail:
            knee_pad = knee + Vector((side * .034, .05, .02))
            thigh.oval(knee_pad, (.058, .034, .066), "Vinyl", 12, 7)
            seam = [hip + RIGHT * side * .101, hip.lerp(knee, .48) + RIGHT * side * .092,
                    knee + RIGHT * side * .079]
            thigh.line(seam, .003, "Thread")
            shin.line([knee + RIGHT * side * .074, knee.lerp(ankle, .5) + RIGHT * side * .067,
                       ankle + RIGHT * side * .056], .002, "Thread")

            for i in range(4):
                bow = ankle + FRONT * (.039 + .018 * i) + UP * (.039 - i * .007)
                boot.line([bow - RIGHT * .043 - UP * .017, bow, bow + RIGHT * .043 - UP * .017], .004, "Steel")


def rider(shell, parts, detail):
    n = 22 if detail else 9

    loft(shell, [
        (.792, -.092, 0, 0), (.803, -.087, .142, .103),
        (.884, -.088, .186, .154), (.978, -.077, .151, .124),
    ], "Denim", n)
    legs(shell, parts, detail)
    torso = [
        (.9, -.086, 0, 0), (.918, -.084, .175, .161), (.962, -.072, .189, .169),
        (1.064, -.059, .168, .163), (1.196, -.012, .201, .154),
        (1.306, .012, .227, .141), (1.359, .032, .184, .123),
        (1.409, .064, .113, .094), (1.439, .073, 0, 0),
    ]

    if detail:
        torso[3:3] = [(.977, -.073, .18, .162), (.988, -.072, .186, .166)]
        torso[6:6] = [(1.209, -.009, .199, .15), (1.225, -.004, .201, .155)]

    loft(shell, torso, "Paint", n)
    sleeve(shell, (0, .061, 1.362), (0, .103, 1.486),
           [(0, .098), (.3, .111), (.89, .078)], "Rubber", n)

    if detail:
        trim = [(.003, y + depth, z) for z, y, _, depth in torso[1:-1]]

        shell.line(trim, .006, "Thread")
        shell.box((0, .164, 1.307), (.012, .009, .026), "Steel")
        loft(shell, [
            (1.245, .001, .211, .157), (1.272, .004, .222, .153),
        ], "Tape", n)

    for sign in (-1, 1):
        shoulder = Vector((sign * .186, .023, 1.286))
        elbow = Vector((sign * .294, .151, 1.086))
        hand = Vector((sign * .306, .427, 1.063))
        top = [(0, .089), (.5, .082), (.94, .074), (1, .072)]
        forearm = [(0, .075), (.29, .071), (.77, .058), (.884, .057)]

        if detail:
            top[2:2] = [(.71, .074), (.79, .08), (.87, .071)]
            forearm[2:2] = [(.33, .076), (.49, .068), (.62, .07)]

        shell.oval(shoulder, (.088, .096, .079), "Paint", n, 9 if detail else 5)
        shell.oval(elbow, (.075, .075, .075), "Paint", n, 8 if detail else 5)
        sleeve(shell, shoulder, elbow, top, "Paint", n)
        sleeve(shell, elbow, hand, forearm, "Paint", n)
        sleeve(shell, elbow, hand, [(.79, .059), (.913, .049)], "Rubber", n)
        shell.oval(hand, (.056, .063, .048), "Vinyl", n, 7 if detail else 5)

        if detail:
            sleeve(shell, shoulder, elbow, [(.375, .087), (.479, .085)], "Tape", n)
            sleeve(shell, elbow, hand, [(.54, .072), (.61, .072)], "Tape", n)
            shell.oval(hand + UP * .042, (.048, .032, .014), "Graphite", 10, 5)

            for i in range(4):
                knuckle = hand + RIGHT * sign * (.021 * i - .035)

                shell.line([knuckle + FRONT * .031, knuckle + FRONT * .046 - UP * .029,
                            knuckle + FRONT * .023 - UP * .048], .012, "Vinyl", 7)

    helmet = parts["Helmet"]

    loft(helmet, [
        (1.416, .112, .086, .087), (1.44, .122, .136, .139),
        (1.531, .111, .152, .177), (1.608, .097, .153, .178),
        (1.671, .098, .134, .149), (1.717, .101, .09, .108),
        (1.737, .107, 0, 0),
    ], lambda i, j: "Rubber" if i == 0 else "Pearl", n)
    loft(helmet, [
        (1.449, .158, .104, .116), (1.495, .183, .138, .137),
        (1.537, .191, .142, .126), (1.572, .19, .135, .094),
        (1.594, .174, .099, .041),
    ], "Granite", n)
    loft(helmet, [
        (1.498, .161, .14, .135), (1.541, .163, .158, .15),
        (1.609, .16, .155, .151), (1.641, .141, .136, .138),
        (1.651, .141, 0, 0),
    ], "GlassEdge", n)

    if detail:
        helmet.box((0, .313, 1.493), (.073, .024, .022), "Rubber")
        helmet.line([(-.131, .2, 1.664), (0, .252, 1.683), (.131, .2, 1.664)], .009, "Steel", 7)
        helmet.line([(-.123, .013, 1.563), (-.068, -.052, 1.576), (0, -.073, 1.58),
                     (.068, -.052, 1.576), (.123, .013, 1.563)], .012, "Tape", 6)

        for side in (-1, 1):
            pad = Vector((side * .15, .126, 1.582))

            helmet.oval(pad, (.019, .028, .029), "Vinyl", 14, 8)
            helmet.oval(pad + RIGHT * side * .015, (.007, .015, .015), "Steel", 12, 7)
            helmet.line([(side * .079, .222, 1.674), (side * .061, .107, 1.72),
                         (side * .067, .021, 1.706)], .01, "Granite", 6)


def make_bike(detail, finishes):
    name = "Delivery ride" if detail else "Lod Delivery ride"
    parent, collection = make_parent(name, (-7.4, 0, 0))
    pieces = [Part("Shell"), Part("Left"), Part("Right"), Part("Stop"),
              Part("RimL", (0, .71, .291)), Part("Thigh", HIP),
              Part("Shin", KNEE), Part("Boot", ANKLE), Part("Helmet", HEAD)]
    parts = {piece.name: piece for piece in pieces}
    shell = parts["Shell"]
    indicators = [parts["Left"], parts["Right"]]

    wheel(parts["RimL"], detail)
    running_gear(shell, detail)
    fairing(shell, indicators, detail)
    seat_and_lamps(shell, parts["Stop"], indicators, detail)
    cargo(shell, detail)
    rider(shell, parts, detail)
    objects = {}

    for key, piece in parts.items():
        obj = piece.build(parent, collection, finishes)
        objects[key] = obj

        if key in ("Left", "Right", "Stop"):
            obj.hide_render = True
            obj.hide_viewport = True

        for slot in obj.material_slots:
            if slot.material.name == "Paint":
                slot.link = "OBJECT"
                slot.material = finishes["Jacket"]

    rear = objects["RimL"].copy()
    rear.location.y = -.71
    collection.objects.link(rear)
    collection.hide_render = not detail
    collection.hide_viewport = not detail

    return objects

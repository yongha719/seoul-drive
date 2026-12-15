"""Build the original Seoul Drive fleet with Blender 4.5.

Run with --background --factory-startup --python-exit-code 1 --python Tools/fleet.py.
Additional arguments after -- select --render, --front, --taxi, --coach, --street or --quick.
The studio uses metres, X right, Y forward and Z up. Each component has its
own local origin. The runtime file groups shared parts by motion and material.
"""
from collections import defaultdict
from dataclasses import dataclass
from math import atan2, cos, pi, sin, sqrt
from pathlib import Path
import struct
import sys

import bpy
from mathutils import Vector


ROOT = Path(__file__).resolve().parents[1]
OPTIONS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUTPUT = ROOT / "Assets/Resources/Models/Fleet.bytes"
BLEND = ROOT / "Models/SeoulFleet.blend"
ARTIFACTS = ROOT / "Artifacts"
UP = Vector((0, 0, 1))
RIGHT = Vector((1, 0, 0))
FRONT = Vector((0, 1, 0))
PI2 = pi * 2


@dataclass(frozen=True)
class Finish:
    rgb: int
    smooth: float
    metal: float
    glow: float = 0


FINISHES = {
    "Paint": Finish(0xaabfcb, .83, .43),
    "Granite": Finish(0x374352, .84, .39),
    "Burgundy": Finish(0x913a43, .81, .42),
    "Pearl": Finish(0xf1f1ec, .82, .31),
    "Seoul": Finish(0xf18c3d, .82, .32),
    "Graphite": Finish(0x24282c, .65, .54),
    "Glass": Finish(0x223341, .933, .71),
    "Tint": Finish(0x192732, .918, .68),
    "GlassEdge": Finish(0x0d1116, .859, .36),
    "Chrome": Finish(0xbfc7d0, .85, .86),
    "Alloy": Finish(0xadb1b4, .69, .73),
    "Steel": Finish(0x666c78, .59, .64),
    "Rubber": Finish(0x16191c, .21, .02),
    "Tread": Finish(0x202124, .29, .01),
    "Vinyl": Finish(0x1c2025, .425, .07),
    "Liner": Finish(0x0c0e12, .16, .01),
    "Seam": Finish(0x181e21, .38, .18),
    "Lens": Finish(0x700b19, .84, .38),
    "Reflector": Finish(0xb50f17, .73, .24),
    "Optic": Finish(0x8394a1, .88, .66),
    "WhiteLamp": Finish(0xe5f3ff, .66, .16, 2.2),
    "Position": Finish(0xeb1724, .68, .12, .83),
    "Brake": Finish(0xff0e08, .6, .1, 5.5),
    "Signal": Finish(0xff980f, .59, .1, 4.4),
    "Service": Finish(0xe7f4ee, .53, .07, .68),
    "Piping": Finish(0xbc8758, .48, .09),
    "FleetBlue": Finish(0x1358bd, .764, .298),
    "Safety": Finish(0xf6b51d, .431, .061),
    "Display": Finish(0x85dec9, .65, .061, .65),
    "AmberLens": Finish(0xd3741a, .811, .432),
    "Delivery": Finish(0x2a3742, .27, .06),
    "Denim": Finish(0x273745, .303, .04),
    "Tape": Finish(0xe6ddaf, .51, .25),
    "Thread": Finish(0x666867, .26, .01),
    "Jacket": Finish(0xc85832, .23, .01),
    "Kraft": Finish(0xb68855, .17, .01),
    "Manila": Finish(0xd5ac75, .24, .01),
    "Waybill": Finish(0xede8dd, .32, .01),
}


def linear(v):
    v /= 255

    return v / 12.92 if v <= .04045 else ((v + .055) / 1.055) ** 2.4


def make_material(name, spec):
    color = tuple(linear((spec.rgb >> n) & 255) for n in (16, 8, 0)) + (1,)
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    mat.diffuse_color = color
    mat.roughness = 1 - spec.smooth
    mat.metallic = spec.metal
    node = mat.node_tree.nodes.get("Principled BSDF")
    node.inputs["Base Color"].default_value = color
    node.inputs["Metallic"].default_value = spec.metal
    node.inputs["Roughness"].default_value = 1 - spec.smooth

    if name in ("Paint", "Pearl", "Seoul"):
        node.inputs["Coat Weight"].default_value = .5
        node.inputs["Coat Roughness"].default_value = .13

    if spec.glow:
        node.inputs["Emission Color"].default_value = color
        node.inputs["Emission Strength"].default_value = spec.glow

    return mat


def clamp(t, a=0, b=1):
    return max(a, min(t, b))


def mix(a, b, t):
    return a + (b - a) * t


def smooth(a, b, t):
    x = clamp((t - a) / (b - a))

    return x * x * (3 - 2 * x)


def steps(a, b, count):
    return [mix(a, b, i / count) for i in range(count + 1)]


def curve(keys, t):
    """Cubic Hermite sections with flat slopes at local extrema."""
    if t <= keys[0][0]:
        return keys[0][1]

    if t >= keys[-1][0]:
        return keys[-1][1]

    def tangent(i):
        left = keys[max(0, i - 1)]
        right = keys[min(i + 1, len(keys) - 1)]
        center = keys[i]

        if 0 < i < len(keys) - 1 and (center[1] - left[1]) * (right[1] - center[1]) <= 0:
            return 0

        return (right[1] - left[1]) / (right[0] - left[0])

    for i in range(1, len(keys)):
        if t <= keys[i][0]:
            x0, y0 = keys[i - 1]
            x1, y1 = keys[i]
            u = (t - x0) / (x1 - x0)
            value = mix(y0, y1, u * u * (3 - 2 * u))

            return value + u * (1 - u) * (x1 - x0) * ((1 - u) * tangent(i - 1) - u * tangent(i))

    raise ValueError(t)


def path(points, count):
    result = []

    for a, b in zip(points, points[1:]):
        result.extend(Vector(a).lerp(Vector(b), i / count) for i in range(count))

    result.append(Vector(points[-1]))

    return result


class Part:
    """Surface builder. Sections share normals along a strip, never across a shut line."""

    def __init__(self, name, pivot=(0, 0, 0)):
        self.name = name
        self.pivot = Vector(pivot)
        self.points = []
        self.faces = []
        self.colors = []
        self.smooth = []

    def vertex(self, p):
        self.points.append(Vector(p) - self.pivot)

        return len(self.points) - 1

    def face(self, indices, color, outward, shade=True):
        unique = []

        for index in indices:
            p = self.points[index]

            if all((p - self.points[j]).length_squared > 1e-12 for j in unique):
                unique.append(index)

        if len(unique) < 3:
            return

        a, b, c = (self.points[i] for i in unique[:3])
        normal = (b - a).cross(c - a)

        if normal.length_squared < 1e-17:
            return

        if normal.dot(Vector(outward)) < 0:
            unique.reverse()

        self.faces.append(tuple(unique))
        self.colors.append(color)
        self.smooth.append(shade)

    def surface(self, rows, color, normal, shade=True, wrap=False):
        grid = [[self.vertex(p) for p in row] for row in rows]

        for i, (bottom, top) in enumerate(zip(grid, grid[1:])):
            count = len(bottom)

            for j in range(count if wrap else count - 1):
                k = (j + 1) % count
                indices = (bottom[j], bottom[k], top[k], top[j])
                tint = color(i, j) if callable(color) else color
                outside = normal(i, j) if callable(normal) else normal

                self.face(indices, tint, outside, shade)

        return grid

    def block(self, center, axes, color):
        p = Vector(center)
        u, v, w = (Vector(d) / 2 for d in axes)
        corners = [
            self.vertex(p + i * u + j * v + k * w)
            for i in (-1, 1) for j in (-1, 1) for k in (-1, 1)
        ]

        for base, bit, a, b in ((u, 4, 2, 1), (v, 2, 1, 4), (w, 1, 4, 2)):
            for offset in (0, bit):
                indices = [corners[offset + n] for n in (0, a, a + b, b)]

                self.face(indices, color, base if offset else -base, False)

    def box(self, center, size, color):
        self.block(center, [RIGHT * size[0], FRONT * size[1], UP * size[2]], color)

    def line(self, points, radius, color, sides=5):
        pp = [Vector(p) for p in points]
        rings = []
        normals = []
        v = None

        for i, point in enumerate(pp):
            tangent = (pp[min(i + 1, len(pp) - 1)] - pp[max(i - 1, 0)]).normalized()

            if v is None:
                v = UP if abs(tangent.z) < .9 else RIGHT

            u = tangent.cross(v).normalized()
            v = u.cross(tangent).normalized()
            radial = [u * cos(PI2 * j / sides) + v * sin(PI2 * j / sides) for j in range(sides)]

            rings.append([point + radius * axis for axis in radial])
            normals.append(radial)

        self.surface(rings, color, lambda i, j: normals[i][j], wrap=True)

    def oval(self, center, size, color, sides=16, bands=8):
        p = Vector(center)
        rings = []

        for theta in steps(-pi / 2, pi / 2, bands):
            ring = []

            for j in range(sides):
                a = PI2 * j / sides
                offset = Vector((size[0] * cos(theta) * cos(a), size[1] * cos(theta) * sin(a), size[2] * sin(theta)))
                ring.append(p + offset)

            rings.append(ring)

        self.surface(rings, color, lambda i, j: rings[i + 1][j] + rings[i][j] - p * 2, wrap=True)

    def build(self, parent, collection, finishes):
        mesh = bpy.data.meshes.new(self.name)
        mesh.from_pydata(self.points, [], self.faces)
        mesh.update()
        indices = {}

        for key in self.colors:
            if key not in indices:
                indices[key] = len(indices)
                mesh.materials.append(finishes[key])

        for polygon, key, smooth_face in zip(mesh.polygons, self.colors, self.smooth):
            polygon.material_index = indices[key]
            polygon.use_smooth = smooth_face

        mesh.validate(verbose=False)
        obj = bpy.data.objects.new(self.name, mesh)
        collection.objects.link(obj)
        obj.parent = parent
        obj.location = self.pivot
        obj["motion"] = self.name

        return obj

class Car:
    hinge = -.096
    shut = -1.093
    door_opens = True
    roof_rails = True

    def __init__(self, suv, detail):
        self.suv = suv
        self.detail = detail
        self.half = 2.38 if suv else 2.34
        self.axle = 1.445 if suv else 1.41
        self.radius = .365 if suv else .335
        self.arch = self.radius + (.076 if suv else .056)
        self.sill = .196 if suv else .143
        self.end = .86 if suv else .878
        self.rear = -1.81 if suv else -1.326
        self.glass_start = -2.23 if suv else -1.695
        self.glass_end = 1.205 if suv else 1.166
        self.pillar = .52 if suv else .395
        self.back = -1.725 if suv else -1.02
        self.fit_cabin()
        self.parts = {}
        self.roundover = {}
        self.body = self.part("Shell")
        self.door = self.body

        if detail and self.door_opens:
            self.door = self.part("RearDoor", (.898, self.hinge, .79))
        self.stop = self.part("Stop")
        self.left = self.part("Left")
        self.right = self.part("Right")

        key_points = [
            self.shut, self.hinge, self.end, self.rear, self.glass_start, self.glass_end,
            self.pillar, self.back, -.172, -.034, .733, -1.169, -1.48, 1.61, .695,
        ]
        stations = set(key_points + steps(-self.half, self.half, 56 if detail else 20))

        for sign in (-1, 1):
            center = sign * self.axle

            for offset in (.032, .079, .15, .32):
                stations.add(sign * (self.half - offset))

            for a in steps(0, pi, 26 if detail else 10):
                stations.add(center + self.arch * cos(a))

            for direction in (-1, 1):
                stations.add(center + direction * (self.arch + .034))

        self.sections = sorted({round(u, 5) for u in stations})

    def fit_cabin(self):
        """Adjust the roof and window stations before sampling the perimeter."""

    def part(self, name, pivot=(0, 0, 0)):
        item = Part(name, pivot)
        self.parts[name] = item

        return item

    def width(self, y):
        return curve([
            (-1, .657), (-.984, .757), (-.947, .841), (-.887, .891),
            (-.69, .931), (-.50, .925), (-.12, .906), (.28, .903),
            (.61, .926), (.764, .91), (.912, .856), (.967, .781),
            (.986, .705), (1, .585),
        ], y / self.half)

    def belt(self, y):
        base = curve([
            (-1, .881), (-.937, .936), (-.712, .963), (-.461, .951),
            (.032, .901), (.421, .866), (.69, .857), (.905, .792), (1, .712),
        ], y / self.half)

        return base + (.116 + .042 * smooth(1, 2, y) if self.suv else 0)

    def height(self, y):
        if self.suv:
            return curve([
                (-self.half, .994), (-2.23, 1.058), (-2.14, 1.294), (-1.94, 1.541),
                (-1.725, 1.59), (-1.17, 1.612), (-.33, 1.619), (.134, 1.61),
                (.52, 1.55), (.643, 1.482), (.985, 1.205), (1.205, 1.004),
                (1.69, .992), (2.18, .928), (self.half, .87),
            ], y)

        return curve([
            (-self.half, .881), (-2.207, .943), (-1.88, .954), (-1.695, .966),
            (-1.565, 1.074), (-1.277, 1.242), (-1.02, 1.342), (-.668, 1.389),
            (-.272, 1.399), (.045, 1.388), (.395, 1.341), (.61, 1.231),
            (.947, 1.004), (1.166, .879), (1.535, .873), (1.907, .84),
            (2.201, .766), (self.half, .712),
        ], y)

    def floor(self, y):
        diff = abs(abs(y) - self.axle)
        arc = self.arch

        if diff <= arc:
            return self.radius + sqrt(max(0, arc * arc - diff * diff))

        return mix(self.radius, self.sill, clamp((diff - arc) / .034))

    def side_x(self, y, u):
        line = curve([
            (0, -.069), (.063, -.031), (.145, -.019), (.223, -.043),
            (.35, -.046), (.592, -.013), (.738, -.002), (.814, .004),
            (.859, -.003), (.925, -.009), (1, -.056),
        ], u)
        crown = smooth(.42, .06, abs(abs(y) - self.axle)) * .016 * (1 - u)

        return self.width(y) + line + crown

    def side(self, s, y, u, offset=0):
        bottom = self.floor(y)
        belt = self.belt(y)
        z = max(mix(self.sill, belt, u), bottom)
        profile = (z - self.sill) / (belt - self.sill)

        return Vector((s * (self.side_x(y, profile) + offset), y, z))

    def window(self, s, y, u, offset=0):
        belt = self.belt(y)
        top = max(belt, self.height(y))
        fall = (.38 if self.suv else .419) * (top - belt)
        w = self.side_x(y, 1) - u * fall + u * (1 - u) * .047 * smooth(0, .122, top - belt)

        return Vector((s * (w + offset), y, mix(belt, top, u)))

    def top(self, y, u):
        edge = self.window(1, y, 1)
        crown = (.06 if self.suv else .052) * (1 - u * u)
        crease = .014 * smooth(1.04, 1.48, y) * smooth(self.half, self.half - .21, y)
        ridge = crease * smooth(.54, .75, abs(u)) * smooth(.97, .81, abs(u))
        bow = .051 * (1 - u * u) * smooth(self.half, self.half - .28, abs(y))
        bow *= smooth(0, .68, abs(y)) * (1 if y > 0 else -1)

        return Vector((u * edge.x, y + bow, edge.z + crown + ridge))

    def spans(self, sign):
        if sign < 0 or self.door is self.body:
            yield self.body, self.sections

            return

        for component, low, high in [
            (self.body, -self.half, self.shut),
            (self.door, self.shut, self.hinge),
            (self.body, self.hinge, self.half),
        ]:
            yield component, [v for v in self.sections if low <= v <= high]

    def skin(self):
        for s in (-1, 1):
            for part, ys in self.spans(s):
                heights = [0, .063, .145, .223, .35, .592, .738, .814, .859, .925, .983, 1]

                if not self.detail:
                    heights = [0, .151, .488, .81, .93, 1]

                def color(i, j):
                    if self.suv and heights[j] < .14:
                        return "Vinyl"

                    return "Paint"

                rows = [[self.side(s, y, u) for u in heights] for y in ys]
                part.surface(rows, color, RIGHT * s)
                self.side_windows(part, ys, s)

            if self.detail:
                self.trim(s)

            for end in (-1, 1):
                self.fender(s, end)

        self.deck()
        self.body.box((0, 0, self.sill + .064), (1.49, self.half * 1.9, .126), "Liner")

        for sign in (-1, 1):
            self.fascia(sign)

    def side_windows(self, part, ys, sign):
        coords = [0, .048, .094, .31, .58, .868, .922, 1] if self.detail else [0, .095, .902, 1]

        def glass(i, j):
            y = (ys[i] + ys[i + 1]) / 2
            u = (coords[j] + coords[j + 1]) / 2
            frame = not self.rear < y < self.end or u > .925 or u < .047

            if frame:
                return "Paint"

            if u < .095 or u > .866 or -.172 < y < -.034 or y > .733 and u > .57:
                return "GlassEdge"

            if self.suv and -1.48 < y < -1.169 and y < -1.33 + .14 * u:
                return "GlassEdge"

            return "Glass" if y > -.09 else "Tint"

        grid = [[self.window(sign, y, u) for u in coords] for y in ys]
        part.surface(grid, glass, RIGHT * sign)

        if not self.detail:
            return

        glass_run = [v for v in ys if self.rear <= v <= self.end]

        if len(glass_run) >= 2:
            base = [self.window(sign, y, .076, .006) for y in glass_run]
            cap = [self.window(sign, y, .917, .008) for y in glass_run]

            part.line(base, .010, "Chrome", 6)
            part.line(cap, .008, "Steel" if self.suv else "Chrome", 5)

    def deck(self):
        across = [-1, -.963, -.916, -.835, -.76, -.67, -.49, -.27, 0, .27, .49, .67, .76, .835, .916, .963, 1]

        if not self.detail:
            across = [-1, -.899, -.71, -.41, 0, .41, .71, .899, 1]

        def finish(i, j):
            y = (self.sections[i] + self.sections[i + 1]) / 2
            u = abs(across[j] + across[j + 1]) / 2

            if self.glass_start < y < self.back or self.pillar < y < self.glass_end:
                if u > .96:
                    return "Paint"

                return "GlassEdge" if u > .916 else "Glass"

            if self.back + .12 < y < self.pillar - .115 and u < .759:
                return "Tint"

            return "Paint"

        self.body.surface([[self.top(y, u) for u in across] for y in self.sections], finish, UP)

        if not self.detail:
            return

        for y in (self.glass_start, self.back, self.pillar, self.glass_end):
            points = [self.top(y, u) + UP * .0015 for u in steps(-.96, .96, 18)]
            self.body.line(points, .006, "GlassEdge")

        for s in (-1, 1):
            points = [self.top(y, .87 * s) for y in steps(self.glass_end, self.half - .038, 18)]
            self.body.line(points, .0035, "Seam", 4)

            if self.suv and self.roof_rails:
                points = [self.top(y, .89 * s) + UP * .039 for y in steps(-1.65, .45, 20)]
                self.body.line(points, .022, "Alloy", 8)
                self.body.line([p - UP * .018 for p in points], .021, "Graphite", 7)

        for index in (-1, 1):
            points = [
                self.top(self.glass_end - .03 - .08 * t, index * .46 + t * .369) + UP * .012
                for t in steps(-1, 1, 11)
            ]
            self.body.line(points, .009, "Vinyl")

        fin = self.top(self.back + .12, 0)
        for i in range(4):
            self.body.oval(fin + UP * (.012 + i * .014) - FRONT * i * .013,
                           (.038 - i * .006, .112 - i * .023, .024), "Paint", 11, 4)

    def fender(self, s, end):
        center = self.axle * end
        samples = steps(pi, 0, 33 if self.detail else 12)
        rows = []

        for a in samples:
            y = center + cos(a) * self.arch
            z = self.radius + sin(a) * self.arch
            u = (z - self.sill) / (self.belt(y) - self.sill)
            x = self.side_x(y, u)
            lip = Vector((s * (x + .008), y, z))
            edge = Vector((0, cos(a), sin(a)))
            width = .047 if self.suv else .024

            rows.append([
                lip + edge * width - RIGHT * s * .002,
                lip + edge * .009 + RIGHT * s * .004,
                lip,
                lip - RIGHT * s * .069,
                lip - RIGHT * s * .283,
            ])

        def tint(i, j):
            if j >= 2:
                return "Liner"

            return "Vinyl" if self.suv else "Paint"

        def normal(i, j):
            if j < 2:
                return RIGHT * s

            return Vector((0, -cos(samples[i]), -sin(samples[i])))

        self.body.surface(rows, tint, normal)
        self.body.surface(
            [[p[-1], Vector((s * .609, center, self.radius))] for p in rows],
            "Liner", RIGHT * s, False
        )

    def trim(self, s):
        for y in [self.shut, self.hinge, self.end]:
            lower = [self.side(s, y, u, .004) for u in steps(0, 1, 17)]
            upper = [self.window(s, y, u, .005) for u in steps(.015, .947, 9)]

            self.body.line(lower + upper, .0045, "Seam")

        for at in (-.951, .067):
            door = self.door if s > 0 and at < 0 else self.body
            pos = self.side(s, at, .761, .007)

            door.oval(pos, (.013, .103, .027), "Seam")
            door.oval(pos + RIGHT * s * .007 + UP * .004, (.016, .098, .019), "Paint")
            door.line([
                pos + Vector((s * .019, -.064, .008)),
                pos + Vector((s * .019, .066, .008)),
            ], .004, "Alloy", 4)

        for part, start, end in [
            (self.door if s > 0 else self.body, -.946, self.hinge),
            (self.body, self.hinge, .972),
        ]:
            channel = [self.side(s, y, .129, .011) for y in steps(start, end, 10)]
            part.line(channel, .011, "Steel" if self.suv else "Alloy")

        p = self.window(s, .728, .17, .022)
        post = p + Vector((s * .127, -.032, .023))

        self.body.line([p - RIGHT * .038 * s, post], .027, "Graphite", 8)
        self.body.oval(post, (.116, .086, .054), "Vinyl", 18)
        self.body.oval(post + UP * .031, (.118, .088, .046), "Paint", 18)
        self.body.oval(post - FRONT * .065 + UP * .011, (.091, .024, .040), "Optic", 18)
        signal = self.right if s > 0 else self.left
        signal.line([
            post + Vector((.024 * s, .084, .01)),
            post + Vector((.091 * s, .06, .01)),
            post + Vector((.117 * s, .008, .009)),
        ], .006, "Signal")

        if s > 0 and self.door_opens:
            self.interior()

    def interior(self):
        # The aperture belongs to the car. The trim and inner panel belong to the door.
        edge = [self.side(1, y, .033, -.002) for y in steps(self.shut, self.hinge, 18)]
        self.body.line(edge, .018, "Vinyl", 8)
        self.body.box((.243, -.548, .291), (1.16, 1.096, .165), "Liner")
        self.body.box((.173, -.765, .431), (1.067, .46, .15), "Vinyl")
        self.body.oval((.439, -.931, .721), (.291, .128, .335), "Vinyl")
        self.body.oval((.457, -.946, 1.048), (.129, .063, .122), "Graphite")
        self.body.oval((.464, .096, .726), (.278, .115, .37), "Vinyl")
        self.body.oval((.464, .061, 1.114), (.124, .078, .143), "Graphite")
        self.body.line([(.708, -.849, .467), (.708, -.703, .489), (.708, -.562, .465)], .005, "Piping")
        self.body.line([(.754, -.09, .231), (.79, -.09, .906), (.608, -.09, 1.34)], .033, "Liner", 9)

        for y in (self.hinge, self.shut):
            inner = []
            sign = -1 if y == self.shut else 1

            for u in steps(.003, 1, 12):
                p = self.side(1, y, u, -.003)

                inner.append([p, p - RIGHT * .075])

            for u in steps(.08, 1, 8):
                p = self.window(1, y, u, -.003)

                inner.append([p, p - RIGHT * .044])

            self.door.surface(inner, "Vinyl", FRONT * sign)

        self.door.surface(
            [[self.side(1, y, u, -.059) for u in steps(.02, .989, 6)]
             for y in steps(self.shut, self.hinge, 9)],
            "Vinyl", -RIGHT
        )
        self.door.surface(
            [[self.window(1, y, u, -.024) for u in steps(0, 1, 5)]
             for y in steps(self.shut, self.hinge, 9)],
            "Glass", -RIGHT
        )
        self.door.oval((.787, -.518, .628), (.059, .332, .051), "Graphite")
        self.door.box((.807, -.401, .752), (.039, .148, .022), "Alloy")

    def fascia(self, sign):
        front = sign > 0
        y = sign * self.half
        columns = steps(-1, 1, 26 if self.detail else 10)
        rows = []

        for fraction in (0, .08, .16, .245, .48, .74, .92, 1):
            row = []

            for u in columns:
                corner = self.side(1, y, fraction)
                bulge = (1 - u * u) * .022 * sin(pi * fraction)

                row.append(Vector((u * corner.x, y + sign * bulge, corner.z)))

            rows.append(row)

        rows.append([self.top(y, u) for u in columns])
        self.body.surface(rows, "Paint", sign * FRONT)

        if front:
            self.nose()
        else:
            self.tail()

    def rim_curve(self, s, z):
        # Parameterize a horizontal cut by distance along the sheet metal.
        # Near a corner a few mm of width can run halfway up the wheel arch.
        key = s, round(z * 500)

        if key in self.roundover:
            return self.roundover[key]

        height = key[1] * .002
        u = clamp((height - self.sill) / (self.belt(s * self.half) - self.sill))
        width = self.side_x(s * self.half, u)
        bulge = .022 * sin(u * pi)
        profile = []

        for t in steps(0, 1, 16):
            profile.append(Vector((t * width, self.half + bulge * (1 - t * t))))

        for d in steps(0, .64, 80)[1:]:
            y = s * (self.half - d)
            u = clamp((height - self.sill) / (self.belt(y) - self.sill))
            profile.append(Vector((self.side_x(y, u), self.half - d)))

        trace = []
        distance = 0

        for a, b in zip(profile, profile[1:]):
            step = b - a
            normal = Vector((-step.y, step.x)).normalized()

            trace.append((distance, a, normal))
            distance += step.length

        trace.append((distance, profile[-1], normal))
        self.roundover[key] = trace

        return trace

    def moulding(self, s, x, height, offset):
        trace = self.rim_curve(s, height)
        distance = abs(x) + .154 * max(0, (abs(x) - .48) / .37) ** 2

        for index in range(1, len(trace)):
            length, b, nb = trace[index]

            if length < distance:
                continue

            start, a, na = trace[index - 1]
            t = (distance - start) / (length - start)
            side = -1 if x < 0 else 1
            point = a.lerp(b, t)
            normal = na.lerp(nb, t).normalized()
            axis = Vector((normal.x * side, normal.y * s, 0))
            origin = Vector((point.x * side, point.y * s, height))

            return origin + axis * offset, axis

        raise ValueError(f"Trim extends outside the bumper: {s}, {x}, {height}")

    def face_y(self, s, x, clearance, height=.56):
        return self.moulding(s, x, height, clearance)[0].y

    def band(self, s, x1, x2, low, high, color, offset, component=None, resolution=12):
        part = component or self.body
        rows = []
        inner = []
        n = resolution if self.detail else max(3, resolution // 3)
        samples = set(steps(0, 1, n))

        # Add samples where the strip bends. This keeps even the distant mesh
        # on the outside of the round corner without densifying the whole strip.
        for sign in (-1, 1):
            for cut in (.54, .59, .63, .66, .70, .74, .79):
                t = (sign * cut - x1) / (x2 - x1)

                if .001 < t < .999 and min(abs(t - v) for v in samples) > .005:
                    samples.add(t)

        sections = []

        for t in sorted(samples):
            a = low(t) if callable(low) else low
            b = high(t) if callable(high) else high
            sections.append((mix(x1, x2, t), a, b))

        tallest = max(b - a for _, a, b in sections)
        slices = max(1, round(tallest / (.047 if self.detail else .124)))
        gap = offset + (0 if self.detail else .005)

        for x, a, b in sections:
            outside = []
            inside = []

            for z in steps(a, b, slices):
                p, normal = self.moulding(s, x, z, gap)
                outside.append(p)
                inside.append(p - normal * (gap + .003))

            rows.append(outside)
            inner.append(inside)

        def outward(i, j):
            return rows[i][j] - inner[i][j]

        part.surface(rows, color, outward)

        if part is self.body and self.detail and offset > .009:
            for j, face in [(0, -UP), (-1, UP)]:
                lip = [[row[j], inside[j]] for row, inside in zip(rows, inner)]
                part.surface(lip, color, face, False)

            for i, other in [(0, 1), (-1, -2)]:
                lip = [[a, b] for a, b in zip(rows[i], inner[i])]
                edge = rows[i][0] - rows[other][0]
                part.surface(lip, color, edge, False)

    def badge(self, s, z):
        if not self.detail:
            return

        y = self.face_y(s, 0, .021, z)

        for side in (-1, 1):
            points = [
                (.071 * side, y, z + .013), (.045 * side, y + s * .004, z - .006),
                (.013 * side, y + s * .008, z - .016), (0, y + s * .01, z + .009),
            ]
            self.body.line(points, .006, "Chrome", 7)

    def nose(self):
        top = .817 if self.suv else .699
        lower = .251 if self.suv else .183
        color = "Steel" if self.suv else "Graphite"

        self.band(1, -.814, .814, lower, lower + .056, "Vinyl", .014, resolution=28)
        self.band(1, -.725, .725, lower + .01, lower + .024, "Alloy", .017, resolution=26)

        # A wide dark intake with a low central plate and three raked side inlets.
        self.band(1, -.614, .614,
                  lambda t: lower + .046 + .036 * (2 * t - 1) ** 4,
                  lambda t: top - .142 - .067 * (2 * t - 1) ** 4,
                  "Liner", .006, resolution=30)
        self.band(1, -.869, .869,
                  lambda t: top - .046 + .074 * (2 * t - 1) ** 4,
                  lambda t: top + .028 + .064 * (2 * t - 1) ** 4,
                  "GlassEdge", .021, resolution=40)
        self.band(1, -.849, .849,
                  lambda t: top + .002 + .064 * (2 * t - 1) ** 4,
                  lambda t: top + .014 + .064 * (2 * t - 1) ** 4,
                  "WhiteLamp", .026, resolution=42)
        self.badge(1, top - .087)

        if self.detail:
            for i in range(5):
                z = mix(lower + .091, top - .205, i / 4)
                self.band(1, -.582, .582, z, z + .009, color, .012, resolution=18)

            for i in range(-12, 13):
                x = i * .044
                y = self.face_y(1, x, .01)
                self.body.block(
                    (x, y, (lower + top) / 2 - .045),
                    [(.008, 0, 0), (0, .008, 0), (x * .077, 0, top - lower - .27)],
                    "Graphite"
                )

        for s in (-1, 1):
            signal = self.left if s < 0 else self.right
            self.band(1, .489 * s, .859 * s,
                      lambda t: top - .168 + .095 * t * t,
                      lambda t: top + .007 + .048 * t * t,
                      "GlassEdge", .017, resolution=16)
            self.band(1, .559 * s, .819 * s,
                      lambda t: top - .039 + .043 * t,
                      lambda t: top - .022 + .043 * t,
                      "Signal", .031, signal)
            self.band(1, .665 * s, .825 * s,
                      lambda t: lower + .085 * t,
                      lambda t: top - .16 + .012 * t,
                      "Vinyl", .013)
            self.band(1, .716 * s, .777 * s, lower + .098, top - .177,
                      "Liner", .017)

            if self.suv:
                self.band(1, .816 * s, .837 * s, lower + .13, top + .022,
                          "WhiteLamp", .028)

            if not self.detail:
                continue

            for bulb in range(4):
                x = .541 + .063 * bulb
                z = top - .118 + .016 * bulb

                self.band(1, x * s, (x + .049) * s, z, z + .051, "Optic", .022, resolution=3)
                self.band(1, (x + .004) * s, (x + .046) * s, z + .007, z + .021,
                          "WhiteLamp", .029, resolution=3)

            for i in range(3):
                z = lower + .106 + i * .065

                self.band(1, .674 * s, .777 * s, z, z + .013, "Steel", .019, resolution=4)

    def tail(self):
        height = .892 if self.suv else .801
        trim = .34 if self.suv else .294
        bottom = self.sill + .03
        lens = "Position"
        self.band(-1, -.85, .85, bottom,
                  lambda t: trim + .118 * (2 * t - 1) ** 6, "Vinyl", .015, resolution=36)
        self.band(-1, -.735, .735, bottom + .02, bottom + .054, "Steel", .021, resolution=28)
        self.band(-1, -.81, .81, height - .067, height + .042, "Lens", .011, resolution=32)
        self.band(-1, -.842, .842,
                  lambda t: height - .007 + .036 * (2 * t - 1) ** 6,
                  lambda t: height + .010 + .036 * (2 * t - 1) ** 6,
                  lens, .018, resolution=34)
        self.band(-1, -.32, .32, height - .223, height - .207, "Seam", .015)
        self.badge(-1, height - .126)

        for s in (-1, 1):
            outer = .855 if self.suv else .836
            indicator = self.left if s < 0 else self.right
            self.band(-1, .481 * s, outer * s,
                      lambda t: height - .173 + .056 * t,
                      lambda t: height + .042 + .035 * t,
                      "Lens", .015, resolution=16)
            self.band(-1, .474 * s, outer * s,
                      lambda t: height - .119 + .074 * t,
                      lambda t: height - .066 + .061 * t,
                      "GlassEdge", .024)
            self.band(-1, .524 * s, .81 * s,
                      lambda t: height - .096 + .05 * t,
                      lambda t: height - .073 + .05 * t,
                      "Signal", .033, indicator)
            self.band(-1, .53 * s, .836 * s,
                      lambda t: height - .045 + .055 * t,
                      lambda t: height + .02 + .052 * t,
                      "Brake", .036, self.stop)
            self.band(-1, .47 * s, .842 * s,
                      lambda t: height - .157 + .057 * t,
                      lambda t: height - .143 + .057 * t,
                      lens, .027)
            self.band(-1, .61 * s, .812 * s,
                      lambda t: trim - .044 + .038 * t,
                      lambda t: trim - .022 + .043 * t,
                      "Reflector", .028)

            if self.suv:
                self.band(-1, .806 * s, .839 * s, height - .262, height + .033, lens, .035)
                self.band(-1, .804 * s, .846 * s, height - .282, height - .17, "Brake", .038, self.stop)

            if not self.detail:
                continue

            for segment in range(5):
                x = .549 + segment * .054
                z = height - .043 + segment * .011

                self.band(-1, x * s, (x + .038) * s, z, z + .032, "Reflector", .026, resolution=3)

            shoulder = []
            lower_rail = []

            for y in steps(-self.half + .084, -self.half + .481, 14):
                shoulder.append(self.side(s, y, .862, .012))
                lower_rail.append(self.side(s, y, .813, .016))

            self.body.line(shoulder, .019, "Lens")

            points = [
                (x * s, self.face_y(-1, x, .021, z), z)
                for x, z in [(.477, height - .309), (.477, height + .039), (.612, height + .049)]
            ]

            self.body.line(points, .003, "Seam")
            self.body.line([
                (.477 * s, self.face_y(-1, .477, .007, height - .309), height - .309),
                (.415 * s, self.face_y(-1, .415, .007, trim + .075), trim + .075),
                (0, self.face_y(-1, 0, .004, trim + .075), trim + .075)
            ], .003, "Seam")
            self.body.line(lower_rail, .009, "Position")
            self.stop.line([p + UP * .004 + RIGHT * s * .013 for p in shoulder], .01, "Brake")

            if not self.suv:
                x = .529 * s
                y = self.face_y(-1, x, .029)
                self.body.oval((x, y, .221), (.121, .022, .039), "Chrome", 16, 6)
                self.body.oval((x, y - .011, .221), (.103, .022, .03), "Liner", 16, 6)

        lip_y = -1.94 if self.suv else -self.half + .006
        lip_z = 1.563 if self.suv else .946

        self.body.oval((0, lip_y, lip_z), (.702, .162 if self.suv else .051, .022), "Paint", 24, 6)
        self.stop.box((0, lip_y - (.155 if self.suv else .048), lip_z - .005),
                      (.375, .016, .019), "Brake")

        if self.detail:
            self.body.box((0, -self.half - .012, height - .209), (.083, .048, .028), "Graphite")
            self.body.oval((0, -self.half - .038, height - .211), (.013, .013, .013), "Glass", 10, 5)

            for i in (-3, -1, 1, 3):
                x = .161 * i
                y = self.face_y(-1, x, .005)

                self.body.oval((x, y, trim + .051), (.014, .006, .014), "Seam", 10, 5)
                self.body.oval((x, y - .003, trim + .051), (.011, .006, .011), "Paint", 10, 5)

    def wheels(self):
        r = self.radius
        lip = r * (.651 if self.suv else .663)

        for side in (-1, 1):
            hub = Vector((.812 * side, self.axle, r))

            if self.detail:
                part = self.part("RimR" if side > 0 else "RimL", hub)
                self.tire_and_rim(part, side, hub, lip)
            else:
                self.tire_and_rim(self.body, side, hub, lip)
                hub.y = -self.axle
                self.tire_and_rim(self.body, side, hub, lip)

    def tire_and_rim(self, part, side, hub, lip):
        r = self.radius
        axis = RIGHT * side
        count = 42 if self.detail else 12

        def spoke(angle):
            return FRONT * cos(angle) + UP * sin(angle)

        radii = [spoke(j * PI2 / count) for j in range(count)]

        def lathe(shape):
            def normal(i, j):
                x1, r1 = shape[i][:2]
                x2, r2 = shape[i + 1][:2]

                return axis * (r1 - r2) + radii[j] * (x2 - x1)

            rings = [[hub + axis * x + radius * d for d in radii] for x, radius, *_ in shape]

            part.surface(rings, lambda i, j: shape[i][2], normal, wrap=True)

        if not self.detail:
            lathe([
                (-.085, 0, "Rubber"), (-.085, r, "Rubber"), (.093, r, "Rubber"),
                (.116, lip, "Alloy"), (.116, 0, "Alloy")
            ])

            return

        tread = [
            (-.09, 0, "Liner"), (-.101, lip, "Rubber"),
            (-.111, r - .054, "Rubber"), (-.107, r - .019, "Rubber"),
            (-.093, r - .003, "Tread"),
        ]

        for x in (-.057, -.018, .018, .057):
            tread.extend([
                (x - .0045, r, "Liner"), (x, r - .005, "Liner"),
                (x + .0045, r, "Tread")
            ])

        tread.extend([
            (.093, r - .003, "Rubber"), (.107, r - .019, "Rubber"),
            (.115, r - .046, "Rubber"), (.116, r - .051, "Tread"),
            (.116, r - .055, "Rubber"), (.11, lip, "Rubber"),
            (.093, lip * .968, "Rubber")
        ])
        lathe(tread)
        lathe([
            (.086, lip * 1.025, "Chrome"), (.109, lip * 1.025, "Alloy"),
            (.115, lip, "Alloy"), (.116, lip * .965, "Graphite"),
            (.106, lip * .933, "Graphite"), (.027, lip * .926, "Liner"),
            (.022, lip * .82, "Steel"), (.036, lip * .81, "Steel"),
            (.036, lip * .55, "Graphite"), (.04, lip * .5, "Graphite"), (.04, 0, "Graphite")
        ])
        lathe([
            (.036, .054, "Graphite"), (.096, .071, "Alloy"), (.098, .053, "Steel"),
            (.095, .029, "Chrome"), (.101, .027, "Graphite"), (.101, 0, "Graphite")
        ])

        for j in range(5):
            start = j * PI2 / 5
            bolt = hub + .1 * axis + spoke(start) * .041
            part.oval(bolt, (.008, .007, .007), "Alloy", 6, 4)

        self.spokes(part, hub, axis, lip, spoke)

    def spokes(self, part, hub, axis, lip, spoke):
        for j in range(5):
            start = j * PI2 / 5

            for sign in (-1, 1):
                angle = start + sign * .115
                inner = hub + .089 * axis + spoke(angle) * .049
                outer = hub + .103 * axis + spoke(angle + .18 * sign) * lip
                beam = outer - inner
                cross = axis.cross(beam).normalized()
                center = (inner + outer) / 2

                part.block(center, [axis * .021, beam, cross * .037], "Graphite")
                part.block(center + axis * .011, [axis * .004, beam, cross * .018], "Alloy")

    def taxi(self):
        part = self.part("Cap")
        height = 1.446
        part.box((0, -.091, height), (.471, .199, .033), "Vinyl")

        rings = []

        for size, depth, z in [(.226, .097, .011), (.197, .076, .133), (.181, .061, .145)]:
            rings.append([
                Vector((x * size, -.091 + y * depth, height + z))
                for x, y in [(-1, -1), (1, -1), (1, 1), (-1, 1)]
            ])

        part.surface(rings, "Service", lambda i, j: (-FRONT, RIGHT, FRONT, -RIGHT)[j], False, True)
        part.box((0, -.091, height + .142), (.365, .128, .007), "Service")


def make_parent(name, location):
    collection = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(collection)
    group = bpy.data.objects.new(name, None)
    collection.objects.link(group)
    group.empty_display_type = "PLAIN_AXES"
    group.empty_display_size = .24
    group.location = location

    return group, collection


def make_car(name, x, finishes, suv=False, cab=False, detail=True, model=Car, paint=None, y=0):
    car = model(suv, detail)
    car.skin()
    car.wheels()

    if cab:
        car.taxi()

    parent, collection = make_parent(name, (x, y, 0))
    objects = {}

    for component, part in car.parts.items():
        obj = part.build(parent, collection, finishes)
        objects[component] = obj

        if component in ("Left", "Right", "Stop"):
            obj.hide_render = True
            obj.hide_viewport = True

        if suv or cab or paint:
            for slot in obj.material_slots:
                if slot.material.name == "Paint":
                    slot.link = "OBJECT"
                    slot.material = finishes[paint or ("Seoul" if cab else "Pearl")]

        if component == "RearDoor" and cab:
            obj.rotation_euler.z = .735

        if component in ("RimL", "RimR"):
            rear = obj.copy()
            rear.location.y = -car.axle
            collection.objects.link(rear)

    collection.hide_render = not detail
    collection.hide_viewport = not detail

    return objects

CATEGORIES = {
    "Paint": 0,
    "WhiteLamp": 2,
    "Position": 3,
    "Brake": 4,
    "Signal": 5,
    "Service": 6,
}


def label(out, value):
    encoded = value.encode("ascii")

    if len(encoded) > 127:
        raise ValueError(value)

    out.write(bytes([len(encoded)]) + encoded)


def convert(v):
    return v.x, v.z, v.y


def write_part(out, part, obj):
    mesh = obj.data
    mesh.calc_loop_triangles()
    normals = mesh.corner_normals
    triangles = defaultdict(list)
    vertices = {}
    names = list(FINISHES)
    keys = [mat.name for mat in mesh.materials]

    for tri in mesh.loop_triangles:
        key = keys[tri.material_index]
        palette = names.index(key)
        group = CATEGORIES.get(key, 1)
        batch = triangles[group]

        for offset in (0, 2, 1):
            corner = tri.loops[offset]
            position = mesh.vertices[tri.vertices[offset]].co
            vertex = convert(position) + convert(normals[corner].vector) + (palette,)
            batch.append(vertices.setdefault(vertex, len(vertices)))

    if len(vertices) > 65535:
        raise RuntimeError("Use a smaller component for 16-bit indices")

    label(out, part)
    out.write(struct.pack("<3fI", *convert(obj.location), len(vertices)))

    for vertex in vertices:
        out.write(struct.pack("<6fB", *vertex))

    out.write(struct.pack("<I", len(triangles)))

    for group, indices in sorted(triangles.items()):
        out.write(struct.pack("<BI", group, len(indices)))
        out.write(struct.pack(f"<{len(indices)}H", *indices))

    return len(mesh.loop_triangles)


def write_fleet(groups):
    OUTPUT.parent.mkdir(exist_ok=True)

    with OUTPUT.open("wb") as out:
        out.write(struct.pack("<4sI", b"SFV3", len(FINISHES)))

        for key, finish in FINISHES.items():
            label(out, key)
            out.write(struct.pack("<Iff", finish.rgb, finish.smooth, finish.metal))

        out.write(struct.pack("<I", len(groups)))

        for key, items in groups.items():
            label(out, key)
            out.write(struct.pack("<I", len(items)))
            triangles = 0

            for part, obj in items.items():
                count = write_part(out, part, obj)
                triangles += count * (2 if part.startswith("Rim") else 1)

            print(f"{key}  {triangles:,} triangles  {len(items)} motions")

    print(f"Fleet  {OUTPUT.stat().st_size / 1048576:.2f} MiB")


def arrange_studio(finishes):
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 6 if "--quick" in OPTIONS else 24
    scene.cycles.use_denoising = True
    scene.render.resolution_percentage = 100
    scene.render.resolution_x = 1248 if "--quick" in OPTIONS else 2000
    scene.render.resolution_y = scene.render.resolution_x * 9 // 16
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.look = "AgX - Medium High Contrast"
    parent, collection = make_parent("Studio", (0, 0, 0))

    world = bpy.data.worlds.new("Urban daylight")
    world.use_nodes = True
    node = world.node_tree.nodes.get("Background")
    node.inputs["Strength"].default_value = .7
    environment = world.node_tree.nodes.new("ShaderNodeTexEnvironment")
    environment.image = bpy.data.images.load(str(ROOT / "Assets/Resources/Surface/Day.hdr"))
    world.node_tree.links.new(environment.outputs["Color"], node.inputs["Color"])
    scene.world = world

    floor = Part("Studio floor")
    floor.box((0, 0, -.056), (500, 500, .1), "Asphalt")
    floor.build(parent, collection, finishes)

    def point_at(obj, position):
        obj.rotation_euler = (Vector(position) - obj.location).to_track_quat("-Z", "Y").to_euler()

    aim = (0, 0, .65)

    for name, location, power, size in [
        ("Lift", (5, -2, 6), 704, 5),
        ("Key", (-4, 5, 7), 1153, 6),
        ("Roof", (0, 1, 9), 366, 8),
    ]:
        lamp = bpy.data.lights.new(name, "AREA")
        lamp.energy = power
        lamp.shape = "RECTANGLE"
        lamp.size = size
        lamp.size_y = 1.2
        obj = bpy.data.objects.new(name, lamp)
        obj.parent = parent
        collection.objects.link(obj)
        obj.location = location

        point_at(obj, aim)

    camera = bpy.data.cameras.new("Fleet camera")
    camera.lens = 50
    obj = bpy.data.objects.new("Fleet camera", camera)
    collection.objects.link(obj)
    scene.camera = obj
    front = "--front" in OPTIONS
    obj.location = (9.5, 12.6 if front else -12.6, 4.9)

    street = "--street" in OPTIONS

    for name in ("Liftback", "Cross", "Courier"):
        bpy.data.collections[name].hide_render = not street

    if street:
        for name in ("Sedan", "SUV", "Seoul taxi"):
            bpy.data.collections[name].hide_render = True

        obj.location.y += 7
        aim = (0, 7, .75)

    if "--taxi" in OPTIONS:
        for name in ("Sedan", "SUV"):
            bpy.data.collections[name].hide_render = True

        obj.location = (6.55, 4.86 if front else -4.86, 2.64)
        aim = (0, -.12, .76)

    if "--coach" in OPTIONS:
        for name in ("Sedan", "SUV", "Seoul taxi"):
            bpy.data.collections[name].hide_render = True

        aim = (8.604, 0, 1.56)
        obj.location = (19.93, 13.63 if front else -13.63, 4.41)

        for item in bpy.data.collections["City Coach"].objects:
            motion = item.get("motion", "")

            if motion in ("EntryFront", "EntryRear", "ExitFront", "ExitRear"):
                item.location.y += .584 if motion.endswith("Front") else -.584
                item.location.x += .093
    else:
        bpy.data.collections["City Coach"].hide_render = True

    bike = "--bike" in OPTIONS
    bpy.data.collections["Delivery ride"].hide_render = not bike

    if bike:
        for name in ("Sedan", "SUV", "Seoul taxi"):
            bpy.data.collections[name].hide_render = True

        aim = (-7.4, 0, .872)
        obj.location = (-11.54, 3.56 if front else -3.56, 1.79)

    point_at(obj, aim)

    return environment.image


def main():
    sys.path.insert(0, str(Path(__file__).resolve().parent))

    from city_bus import make_coach
    from courier_bike import make_bike
    from street_cars import Cross, Courier, Liftback

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version = 0
    finishes = {name: make_material(name, spec) for name, spec in FINISHES.items()}
    finishes["Asphalt"] = make_material("Asphalt", Finish(0x676e75, .29, .04))
    taxi = make_car("Seoul taxi", 0, finishes, cab=True)

    groups = {
        "Sedan": make_car("Sedan", 3.65, finishes),
        "Suv": make_car("SUV", -3.65, finishes, suv=True),
        "SedanFar": make_car("Lod Sedan", 3.65, finishes, detail=False),
        "SuvFar": make_car("Lod SUV", -3.65, finishes, suv=True, detail=False),
        "Taxi": {"Cap": taxi["Cap"]},
        "Scooter": make_bike(True, finishes),
        "ScooterFar": make_bike(False, finishes),
        "Coach": make_coach("City Coach", True, finishes),
        "CoachFar": make_coach("Lod City Coach", False, finishes),
    }

    for model, x, suv, paint in [
        (Liftback, 3.65, False, "Burgundy"),
        (Cross, 0, True, "Granite"),
        (Courier, -3.65, True, "Pearl"),
    ]:
        name = model.__name__

        for detail in (True, False):
            label = name if detail else "Lod " + name
            key = name if detail else name + "Far"

            groups[key] = make_car(
                label, x, finishes, suv=suv,
                detail=detail, model=model, paint=paint, y=7,
            )

    if "--quick" not in OPTIONS:
        write_fleet(groups)

    sky = arrange_studio(finishes)

    if "--quick" not in OPTIONS:
        BLEND.parent.mkdir(exist_ok=True)
        sky.filepath = "//../Assets/Resources/Surface/Day.hdr"
        bpy.ops.wm.save_as_mainfile(filepath=str(BLEND), compress=True, relative_remap=False)

    if "--render" in OPTIONS:
        ARTIFACTS.mkdir(exist_ok=True)
        scene = bpy.context.scene
        scene.render.image_settings.file_format = "JPEG"
        scene.render.image_settings.quality = 95
        suffix = "-taxi" if "--taxi" in OPTIONS else ""
        suffix += "-coach" if "--coach" in OPTIONS else ""
        suffix += "-street" if "--street" in OPTIONS else ""
        suffix += "-bike" if "--bike" in OPTIONS else ""
        suffix += "-front" if "--front" in OPTIONS else ""
        scene.render.filepath = str(ARTIFACTS / f"fleet{suffix}.jpg")

        bpy.ops.render.render(write_still=True)


if __name__ == "__main__":
    main()

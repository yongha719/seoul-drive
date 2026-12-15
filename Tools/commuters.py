"""Fit twelve dressed adults to a common 16-joint rig using only MakeHuman CC0 data.

Supply the MPFB data files and system.zip listed in Docs/Sources.md.
The output under Artifacts is the exchange format for Blender (citizens.py).
No MakeHuman plugin or runtime is required to play the simulator.
"""
import argparse
import io
import json
import re
import zipfile
from dataclasses import dataclass
from functools import lru_cache
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter


ROOT = Path(__file__).resolve().parents[1]
EXPORT = ROOT / "Artifacts/Commuters"
ATLAS = ROOT / "Assets/Resources/Models/StreetLife.png"
JOINTS = ["pelvis", "spine_02", "neck_01", "head"]

for side in ("l", "r"):
    for limb in ("thigh", "calf", "foot", "upperarm", "lowerarm", "hand"):
        JOINTS.append(limb + "_" + side)


@dataclass(frozen=True)
class Style:
    sex: str
    age: float
    stature: float
    hair: str
    suit: str
    shoes: str
    tone: tuple = (1, 1, 1)
    colour: float = 1
    brow: str = "eyebrow001"

    @property
    def complexion(self):
        age = "young" if self.age < .27 else "middleage" if self.age < .64 else "old"
        number = 3 if age == "young" else 2

        return f"skins/{age}_asian_{self.sex}/{age}_lightskinned_{self.sex}_diffuse{number}.png"


OFFICE = "male_elegantsuit01"
DENIM = "male_casualsuit01"
QUILTED = "male_casualsuit05"
SHIRT = "male_casualsuit03"
SKIRT = "female_elegantsuit01"

STYLES = (
    Style("male", .36, 1.785, "short02", OFFICE, "shoes03", (.74, .86, 1.1)),
    Style("female", .14, 1.652, "bob02", DENIM, "shoes05", (1.98, 1.75, 1.52), .05, "eyebrow005"),
    Style("male", .10, 1.743, "short03", QUILTED, "shoes05", (.73, .83, 1.1)),
    Style("female", .45, 1.62, "ponytail01", SKIRT, "shoes03", (1.09, 1.04, 1), .16, "eyebrow009"),
    Style("male", .72, 1.706, "short04", SHIRT, "shoes01", (.63, .84, 1.04), .13),
    Style("female", .50, 1.683, "bob01", QUILTED, "shoes02", (1.82, 1.20, .89), .12, "eyebrow005"),
    Style("male", .18, 1.824, "short01", DENIM, "shoes05", (1.07, 1.21, 1.12)),
    Style("female", .08, 1.598, "ponytail01", SHIRT, "shoes05", (1.53, 1.61, 1.49), .06, "eyebrow009"),
    Style("male", .43, 1.76, "short03", OFFICE, "shoes03", (.73, .70, .71)),
    Style("female", .25, 1.66, "bob02", SKIRT, "shoes03", (1.28, .85, .94), .35, "eyebrow005"),
    Style("male", .11, 1.803, "short02", QUILTED, "shoes06", (.82, 1.14, .75), .68),
    Style("female", .69, 1.584, "short01", DENIM, "shoes04", (1.28, .63, .62), .05, "eyebrow009"),
)


class Shape:
    """Read the UV quads shared by the adult mesh, helpers and garments."""

    def __init__(self, source, main=False):
        vertices = []
        texture = []
        quads = []
        group = ""
        self.landmarks = {}

        for line in source.splitlines():
            if line.startswith("v "):
                vertices.append(line.split()[1:4])
            elif line.startswith("vt "):
                texture.append(line.split()[1:3])
            elif line.startswith("g "):
                group = line[2:].strip()
            elif line.startswith("f "):
                quad = [item.split("/")[:2] for item in line.split()[1:]]

                if not main or group == "body":
                    quads.append(quad)
                elif group.startswith("joint-"):
                    marker = self.landmarks.setdefault(group, set())
                    marker.update(int(p[0]) - 1 for p in quad)

        faces = np.array(quads, dtype=np.int32) - 1
        self.points = np.array(vertices, dtype=np.float64)
        self.faces = faces[:, :, 0]
        self.uv = np.array(texture, dtype=np.float64)[faces[:, :, 1]]

    def part(self, points, weights, visible=None):
        if visible is None:
            visible = slice(None)

        indices, inverse = np.unique(self.faces[visible].ravel(), return_inverse=True)

        return Part(points[indices], inverse.reshape(-1, 4), self.uv[visible], weights[indices])


@dataclass
class Part:
    vertices: np.ndarray
    faces: np.ndarray
    uv: np.ndarray
    weights: np.ndarray

    def save(self, output, name, tile, origin, scale):
        x, y, size = tile
        bounds = np.clip(self.uv, 0, 1) * (size - 8)
        texels = bounds + np.array([x + 4, 4096 - y - size + 4])

        output[name + "_uv"] = (texels / 4096).astype(np.float32)
        output[name + "_xyz"] = ((self.vertices - origin) * scale).astype(np.float32)
        output[name + "_faces"] = self.faces.astype(np.int32)
        output[name + "_weights"] = self.weights.astype(np.float32)


def joint_number(key):
    if key in JOINTS:
        return JOINTS.index(key)

    if key in ("spine_01", "Root"):
        return 0

    if key == "spine_03" or key.startswith("clavicle"):
        return 1

    if key.startswith("ball"):
        return JOINTS.index("foot" + key[-2:])

    if key.startswith(("thumb_", "pinky_", "index_", "middle_", "ring_")):
        return JOINTS.index("hand" + key[-2:])

    raise ValueError(key)


def blend_weights(rows):
    weights = np.maximum(0, rows)

    return weights / weights.sum(1, keepdims=True)


class Adults:
    def __init__(self, folder):
        self.folder = folder
        self.shape = Shape((folder / "base.obj").read_text(encoding="utf8"), main=True)
        self.rig = json.loads((folder / "rig.game_engine.json").read_bytes())
        weights = json.loads((folder / "weights.game_engine.json").read_bytes())["weights"]
        self.weights = np.zeros((len(self.shape.points), len(JOINTS)))

        for key, items in weights.items():
            index = joint_number(key)

            for v, amount in items:
                self.weights[v, index] += amount

        self.weights = blend_weights(self.weights)

    @lru_cache(maxsize=4)
    def target(self, sex, age):
        delta = np.loadtxt(self.folder / f"asian-{sex}-{age}.target.gz")
        position = self.shape.points.copy()
        position[delta[:, 0].astype(np.int32)] += delta[:, 1:4]

        return position

    def dressed_fit(self, style):
        young = self.target(style.sex, "young")
        old = self.target(style.sex, "old")
        points = young + style.age * (old - young)
        joints = []

        for name in JOINTS:
            key = self.rig[name]["head"]["cube_name"]
            indices = sorted(self.shape.landmarks[key])
            joints.append(points[indices].mean(0))

        return points, np.array(joints)


class Fitting:
    """Project wardrobe vertices and joint influences onto a fitted adult."""

    def __init__(self, archive, kind, name):
        path = f"{kind}/{name}/{name}"
        self.shape = Shape(archive.read(path + ".obj").decode("utf8"))
        metadata = archive.read(path + ".mhclo").decode("utf8")
        settings, data = re.split(r"(?m)^verts\s+0\s*$", metadata, maxsplit=1)
        rows, _, hidden = data.partition("delete_verts")
        self.scales = []
        self.hidden = []

        for axis in "xyz":
            a, b, length = re.search(rf"{axis}_scale +(\d+) +(\d+) +([\d.]+)", settings).groups()
            self.scales.append((int(a), int(b), float(length)))

        for a, b in re.findall(r"(\d+)(?:\s*-\s*(\d+))?", hidden):
            self.hidden.extend(range(int(a), int(b or a) + 1))

        references = []

        for row in rows.splitlines():
            row = row.strip()

            if row and row[0].isdigit():
                values = row.split()

                if len(values) == 1:
                    values = values * 3 + [1, 0, 0, 0, 0, 0]

                references.append(values)

        numbers = np.array(references, dtype=np.float64)
        self.binding = numbers[:, :3].astype(np.int32)
        self.blend = numbers[:, 3:6]
        self.offset = numbers[:, 6:]

        if len(numbers) != len(self.shape.points):
            raise ValueError(path)

    def fit(self, points, weights, rigid_head=False, shoes=False):
        scale = [
            abs(points[a, i] - points[b, i]) / length
            for i, (a, b, length) in enumerate(self.scales)
        ]
        fitted = np.einsum("ij,ijk->ik", self.blend, points[self.binding]) + self.offset * scale
        influences = np.einsum("ij,ijk->ik", self.blend, weights[self.binding])

        if rigid_head:
            influences[:] = 0
            influences[:, 3] = 1
        elif shoes:
            influences[:] = 0
            influences[fitted[:, 0] > 0, 6] = 1
            influences[fitted[:, 0] <= 0, 12] = 1

        return self.shape.part(fitted, blend_weights(influences))

class DressedTextiles:
    """Share skin and accessories, retain a unique clothing tile per outfit."""

    def __init__(self, archive):
        self.archive = archive
        self.texture = Image.new("RGBA", (4096, 4096), (28, 26, 23, 255))
        self.footprints = {}
        self.cached = {}
        self.accessories = 0
        self.brows = 0

    def image(self, path, size):
        source = Image.open(io.BytesIO(self.archive.read(path)))

        return source.convert("RGBA").resize((size - 8, size - 8), Image.Resampling.LANCZOS)

    def insert(self, image, tile):
        x, y, size = tile
        padded = np.pad(np.asarray(image), ((4, 4), (4, 4), (0, 0)), "edge")

        self.texture.paste(Image.fromarray(padded), (x, y))

        return tile

    def outfit(self, slot, style, garment, origin, scale):
        tile = 768 * (slot % 4), 768 * (slot // 4), 768
        prefix = f"clothes/{style.suit}/{style.suit}"
        picture = self.image(prefix + "_diffuse.png", 768)
        rgb = np.float32(picture)[:, :, :3]
        grey = rgb.mean(2, keepdims=True)
        rgb = (grey + style.colour * (rgb - grey)) * np.array(style.tone)

        if prefix + "_ao.png" in self.archive.NameToInfo:
            shade = self.image(prefix + "_ao.png", 768).convert("L")
            rgb *= .36 + .64 * np.asarray(shade)[:, :, None] / 255

        if style.suit != OFFICE:
            # Keep denim, suit trousers and skirts distinct from the shirt dye.
            h = (garment.vertices[:, 1] - origin[1]) * scale
            y = h[garment.faces].mean(1)
            if style.suit == DENIM:
                # The belt is sewn to the shirt in this one-piece mesh.
                lower = garment.uv[y < style.stature * .568]
            else:
                # Flood only trouser and skirt islands, including the waist
                # hidden by the jacket. Retain the dye on jacket pockets.
                marked = h < style.stature * .456

                while True:
                    count = marked.sum()
                    bottom = marked[garment.faces].any(axis=1)
                    marked[garment.faces[bottom]] = True

                    if marked.sum() == count:
                        break

                lower = garment.uv[bottom]
            mask = Image.new("L", (760, 760))
            brush = ImageDraw.Draw(mask)
            coords = np.rint((lower * [1, -1] + [0, 1]) * 759).astype(np.int32)

            for quad in coords.reshape(-1, 8):
                brush.polygon(quad.tolist(), fill=255)

            opacity = np.float32(mask.filter(ImageFilter.MaxFilter(5)))[:, :, None] / 255
            dye = (.42, .49, .61) if slot % 2 else (.59, .64, .73)
            jeans = np.array(dye) * grey
            rgb = opacity * jeans + (1 - opacity) * rgb

        tinted = Image.fromarray(np.uint8(np.clip(rgb, 3, 255)))

        return self.insert(tinted.convert("RGBA"), tile)

    def visible_skin(self, key, uv):
        # Only texels for uncovered parts of the dressed commuter are published.
        if key not in self.footprints:
            i = len(self.footprints)
            tile = (i % 4 * 768, 2304 + i // 4 * 768, 768)
            self.footprints[key] = (tile, Image.new("L", (760, 760)))

        tile, mask = self.footprints[key]
        draw = ImageDraw.Draw(mask)
        quads = np.rint((uv * [1, -1] + [0, 1]) * 759).astype(np.int32)

        for face in quads.reshape(-1, 8):
            draw.polygon(face.tolist(), fill=255)

        return tile

    def accessory(self, category, name):
        if name in self.cached:
            return self.cached[name]

        if category == "eyebrows":
            tile = (3584 + self.brows % 2 * 256, 3584 + self.brows // 2 * 256, 256)
            self.brows += 1
            filename = f"eyebrows/{name}/{name}.png"
        else:
            if self.accessories >= 15:
                raise ValueError("Accessory atlas exhausted")

            i = self.accessories
            self.accessories += 1
            tile = (3072 + i % 2 * 512, i // 2 * 512, 512)
            filename = f"{category}/{name}/{name}_diffuse.png"

            if category == "eyes":
                filename = "eyes/materials/brown_eye.png"

        image = self.image(filename, tile[-1])

        if category == "hair":
            pixels = np.array(image)
            gain = {
                "bob02": .22,
                "short02": .5,
                "short03": .54,
                "ponytail01": .53,
                "short04": 1.5,
            }.get(name, .95)

            pixels[:, :, :3] = np.uint8(np.clip(pixels[:, :, :3] * gain, 6, 140))
            image = Image.fromarray(pixels)

        self.cached[name] = self.insert(image, tile)

        return tile

    def write(self):
        for key, (tile, mask) in self.footprints.items():
            picture = self.image(key, tile[-1])
            dest = Image.new("RGBA", picture.size, (134, 101, 88, 255))

            dest.paste(picture, (0, 0), mask.filter(ImageFilter.MaxFilter(11)))
            self.insert(dest, tile)

        self.texture.save(ATLAS)


def assemble(index, style, adults, garment, texture):
    points, joints = adults.dressed_fit(style)
    suit = garment("clothes", style.suit)
    shoes = garment("clothes", style.shoes)
    hidden = np.zeros(len(points), dtype=bool)
    hidden[suit.hidden + shoes.hidden] = True
    visible = ~hidden[adults.shape.faces].all(axis=1)
    skin = adults.shape.part(points, adults.weights, visible)
    outfit = suit.fit(points, adults.weights)
    shoe = shoes.fit(points, adults.weights, shoes=True)
    origin = np.array([0, shoe.vertices[:, 1].min(), joints[0, 2]])
    scale = style.stature / (skin.vertices[:, 1].max() - origin[1])
    data = {"anchors": (joints - origin) * scale}

    skin.save(data, "Skin", texture.visible_skin(style.complexion, skin.uv), origin, scale)
    outfit.save(data, "Cloth", texture.outfit(index, style, outfit, origin, scale), origin, scale)
    shoe.save(data, "Shoes", texture.accessory("clothes", style.shoes), origin, scale)

    for label, category, name in (
        ("Hair", "hair", style.hair),
        ("Eyes", "eyes", "low-poly"),
        ("Brows", "eyebrows", style.brow),
    ):
        part = garment(category, name).fit(points, adults.weights, rigid_head=True)
        part.save(data, label, texture.accessory(category, name), origin, scale)

    # Bind the upper sock to the calf, so the ankle can flex inside the shoe.
    for offset in (4, 10):
        boot = data["Shoes_xyz"]
        ankle = data["anchors"][offset + 2]
        knee = data["anchors"][offset + 1]
        side = boot[:, 0] * ankle[0] > 0
        upper = np.clip((boot[:, 1] - ankle[1] - .015) / .064, 0, 1) * side
        weight = data["Shoes_weights"]
        weight[side, offset + 1] = upper[side]
        weight[side, offset + 2] = 1 - upper[side]
        mid = ankle + ((boot[:, 1:2] - ankle[1]) / (knee[1] - ankle[1])) * (knee - ankle)
        cuff = .22 if style.suit == SKIRT else -.23

        for axis in (0, 2):
            boot[:, axis] += cuff * upper * (boot[:, axis] - mid[:, axis])

    hair = data["Hair_xyz"]
    eyes = data["Eyes_xyz"].mean(0)
    sides = np.clip((.079 - np.abs(hair[:, 0])) / .036, 0, 1)
    fringe = np.clip((hair[:, 2] - eyes[2] + .018) / .042, 0, 1)
    lift = np.logaddexp(0, (eyes[1] + .032 - hair[:, 1]) * 55) / 55
    hair[:, 1] += lift * sides * fringe

    np.savez(EXPORT / f"{index:02}.npz", **data)
    print(f"{index + 1:2}  {style.suit:24}  {style.stature:.3f} m  {style.hair}")


def generate(folder):
    adults = Adults(folder)
    EXPORT.mkdir(exist_ok=True, parents=True)
    ATLAS.parent.mkdir(exist_ok=True, parents=True)

    with zipfile.ZipFile(folder / "system.zip") as pack:
        textile = DressedTextiles(pack)

        @lru_cache(maxsize=None)
        def garment(category, name):
            return Fitting(pack, category, name)

        for slot, style in enumerate(STYLES):
            assemble(slot, style, adults, garment, textile)

        textile.write()


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--source", type=Path, default=ROOT / "SourceData/mpfb")
    generate(parser.parse_args().source)

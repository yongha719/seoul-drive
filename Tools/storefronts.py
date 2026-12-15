"""Draw original, small-scale shop interior and glass textures for 3D building bays."""
import random

import numpy as np
from PIL import Image, ImageDraw, ImageFont

from corridor import OUT

FONT = OUT.parent / "Type/Pretendard-Bold.otf"
OUTPUT = OUT.parent / "Facades"
PALETTES = [
    ("#6c5241", "#d4954f", "COFFEE", "#f1c587"),
    ("#66777e", "#b2c9cc", "OFFICE", "#b1d3d6"),
    ("#343d43", "#d6ad6f", "BAKERY", "#ffdb9d"),
    ("#547176", "#9bb8be", "은행", "#d3edfc"),
    ("#727978", "#bbcecc", "약국", "#b9f4b6"),
    ("#584c4d", "#b09268", "BOOKS", "#f5dfa5"),
    ("#404f4f", "#afc5bd", "24 H", "#e1f7ee"),
    ("#525966", "#c0c0b2", "LOBBY", "#cfe1eb"),
]


def lamp(pixels, x, y, size, rgb):
    region = np.s_[max(0, y - size):y + size, max(0, x - size):x + size]
    fy, fx = np.ogrid[:pixels[region].shape[0], :pixels[region].shape[1]]
    falloff = np.exp(-((fy - min(y, size)) ** 2 + (fx - min(x, size)) ** 2) * 4 / size**2)

    pixels[region] += falloff[..., None] * np.asarray(rgb, dtype=float)


def bay(index):
    rng = random.Random(190 + index)
    base, trim, title, light = PALETTES[index]
    picture = Image.new("RGB", (1024, 512), base)
    draw = ImageDraw.Draw(picture)

    draw.rectangle((0, 0, 1024, 126), "#343737")
    draw.rectangle((0, 361, 1024, 512), "#52514e")

    for x in range(-60, 1090, 140):
        draw.line((x, 0, .78 * x + 103, 128), "#262c31", 6)
        draw.line((x, 512, .78 * x + 103, 361), "#383637", 2)
        draw.rectangle((x + 52, 68, x + 116, 73), light)
        draw.rectangle((x + 74, 108, x + 119, 111), light)

    draw.rectangle((60, 135, 975, 149), "#303436")

    if index in (4, 5, 6):
        for x in (0, 583):
            for row in range(5):
                top = 176 + row * 42
                draw.rectangle((x, top, x + 394, top + 42), "#292d30")
                offset = 3

                while offset < 378:
                    width = rng.randrange(4, 17)
                    height = rng.randrange(18, 36)
                    color = rng.choice([light, "#b3856d", "#6b7f91", "#e6e4d6", "#c5cebe", "#539a90"])

                    draw.rectangle((x + offset, top + 39 - height, x + offset + width, top + 39), color)
                    offset += width + rng.randrange(1, 5)

                draw.rectangle((x, top + 40, x + 394, top + 44), "#a09f8b")
    elif index in (0, 2):
        for x in (50, 242, 687, 965):
            draw.rectangle((x - 2, 65, x + 2, 192), "#28272c")
            draw.polygon([(x - 12, 174), (x + 12, 174), (x + 31, 201), (x - 31, 201)], "#342b29")
            draw.ellipse((x - 28, 196, x + 28, 206), light)
            draw.rectangle((x - 6, 332, x + 6, 413), "#161715")
            draw.rectangle((x - 72, 330, x + 72, 341), trim)

            for side in (-1, 1):
                px = x + side * 78
                draw.rectangle((px - 22, 319, px + 23, 376), "#3d3530")
                draw.rectangle((px - 24, 371, px + 24, 380), "#b68859")
                draw.rectangle((px - 19, 378, px - 13, 424), "#1d1d1d")
                draw.rectangle((px + 13, 378, px + 19, 424), "#1d1d1d")
    else:
        for x in (28, 153, 276, 592, 780, 920):
            draw.rectangle((x, 115, x + 25, 373), "#383d41")
            draw.rectangle((x, 336, x + 155, 398), trim)
            draw.rectangle((x + 21, 281, x + 91, 328), "#29343d")
            draw.rectangle((x + 50, 328, x + 56, 339), "#202f33")

    for x in (103, 868):
        draw.polygon([(x - 29, 357), (x + 34, 357), (x + 23, 435), (x - 18, 435)], "#505353")

        for _ in range(74):
            a = x + rng.randint(-41, 43)
            b = rng.randint(235, 348)

            draw.line((x, 363, a, b), "#293a30", 3)
            draw.ellipse((a - 9, b, a + 9, b + 14), rng.choice(["#4d6739", "#465d42", "#637742"]))

    draw.rectangle((387, 115, 637, 483), "#364044")
    draw.rectangle((402, 127, 620, 436), "#455556")

    for x in (404, 516):
        draw.rectangle((x, 136, x + 103, 421), "#283a42")
        draw.rectangle((x + 2, 146, x + 101, 267), "#405158")

    font = ImageFont.truetype(str(FONT), 27)
    if index == 7:
        draw.text((514, 212), title, fill="#e5e2d9", font=font, anchor="mm")
    else:
        draw.rectangle((481, 190, 542, 230), "#d5d5ce")
        draw.text((511, 210), "OPEN", fill="#213138", font=ImageFont.truetype(str(FONT), 16), anchor="mm")
    draw.rectangle((0, 285, 1024, 298), trim)

    for x in (0, 248, 389, 511, 636, 771, 1014):
        draw.rectangle((x, 0, x + 10, 511), "#16212d")
        draw.rectangle((x + 2, 0, x + 4, 511), "#879191")

    for x in (480, 541):
        draw.rectangle((x, 267, x + 7, 364), "#b0b7b8")
        draw.line((x, 272, x, 357), "#edefef", 2)

    picture_pixels = np.asarray(picture, dtype=float)

    for x in range(24, 1090, 140):
        lamp(picture_pixels, x, 71, 55, (98, 91, 72))

    if index in (0, 2):
        for x in (50, 242, 687, 965):
            lamp(picture_pixels, x, 202, 89, (127, 82, 22))

    y, x = np.mgrid[:512, :1024]
    sky = np.exp(-y / 176) * .27
    sky += .095 * np.sin(.009 * x + y * .003) + .062 * (np.sin(.02 * x) > .5)
    tint = np.stack([sky * 125 + 9, sky * 152 + 16, sky * 178 + 22], axis=2)
    noise = np.random.default_rng(index).normal(0, 2.6, (512, 1024, 1))
    output = picture_pixels * .81 + tint + noise

    return Image.fromarray(np.clip(output, 0, 255).astype("uint8"))


if __name__ == "__main__":
    for i in range(8):
        bay(i).save(OUTPUT / f"Lobby{i}.jpg", quality=93)

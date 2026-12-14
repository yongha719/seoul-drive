"""Generate seamless curtain-wall materials from mullion, slab and blind dimensions."""
from pathlib import Path

import numpy as np
from PIL import Image

OUTPUT = Path(__file__).resolve().parent.parent / "Assets/Resources/Facades"
CONFIG = [
    # glass, spandrel, frame, corner thickness, sill height, lintel, mullion
    ("4a7980", "48656a", "4b555b", 4, 42, 14, 4),
    ("476378", "253648", "374354", 2, 28, 9, 1),
    ("537078", "a1a5a5", "a6aab0", 8, 32, 39, 5),
    ("43545c", "c7c1af", "656869", 22, 48, 35, 4),
    ("485664", "a49e94", "474342", 32, 55, 52, 2),
    ("456773", "364d59", "8c9da1", 6, 15, 11, 4),
    ("496871", "d4d0c6", "b2b7b8", 15, 33, 14, 4),
    ("4b545e", "72574b", "4d4b49", 24, 61, 27, 3),
    ("36555b", "234951", "47575b", 3, 45, 19, 2),
    ("4e6474", "425663", "1f2a33", 2, 1, 5, 2),
    ("627785", "c2b9aa", "8c8b86", 9, 80, 27, 6),
    ("486079", "9b9a9a", "333942", 4, 24, 15, 4),
]


def rgb(value):
    return np.array(list(bytes.fromhex(value)), dtype=float)


def generate(index, setup):
    rng = np.random.default_rng(4825 + index)
    glass, block, frame, margin, base, top, mullion = setup
    y, x = np.mgrid[0:1024, 0:1024]
    u = x % 128
    v = y % 256
    bay = x // 128
    floor = y // 256
    nearest = np.minimum(u, 127 - u)
    shade = rng.uniform(.86, 1.1, (4, 8))[floor, bay]

    diffuse = np.full((1024, 1024, 3), rgb(block))
    diffuse *= (1 + rng.normal(0, .014, (1024, 1024)))[:, :, None]
    diffuse *= (.85 + .15 * np.clip(nearest / 5, 0, 1))[:, :, None]
    pbr = np.full((1024, 1024, 4), [12, 243, 255, 78], dtype=float)

    if margin <= 7:
        pbr[:, :, 0] = 97
        pbr[:, :, 3] = 165

    if margin > 11:
        seam = (v % 52 == 0) | (u == 0)
        diffuse[seam] *= .64
        pbr[seam, 1] = 164

    border = np.minimum.reduce((nearest - margin, v - top, 255 - v - base))
    rim = (border >= 0) & (border < 5)
    window = border >= 5
    pane = np.full((1024, 1024, 3), rgb(glass)) * shade[:, :, None]

    # Some tenants close the blinds or switch on warm ceiling strips.
    blinds = rng.choice([0, 0, 0, .3, .62, .92, 1], (4, 8))[floor, bay]
    closed = window & (v - top < (256 - top - base) * blinds)
    pane[closed] = pane[closed] * .68 + np.array([29, 27, 24])
    pane[closed & (v % 4 == 2)] *= .81
    reflection = np.sin(y * .034 + .6 * np.sin(x * .02)) * 2
    pane += reflection[:, :, None]
    pane *= (.72 + .28 * np.clip((border - 4) / 18, 0, 1))[:, :, None]
    diffuse[window] = pane[window]
    pbr[window] = [182, 244, 255, 222]
    pbr[closed] = [157, 215, 255, 213]
    bright = (rng.random((4, 8)) > .72)[floor, bay]
    tube = window & bright & ~closed & (v > top + 21) & (v < top + 24) & (nearest > 35)
    diffuse[tube] = [161, 158, 138]

    divider = window & (abs(u - 64) <= mullion // 2)
    rail = window & (abs(v - (190 - base)) < 2) & (index in (3, 4, 5, 7, 10, 11))
    frame_mask = rim | divider | rail
    diffuse[frame_mask] = rgb(frame)
    pbr[frame_mask] = [86, 209, 255, 129]
    diffuse[(border == 0) | (border == 4) | (v == 0)] *= .55
    diffuse[border == 1] *= 1.3

    for name, array in (("Pane", diffuse), ("Mask", pbr)):
        image = Image.fromarray(np.clip(array, 0, 255).astype("uint8"))
        image.save(OUTPUT / f"{name}{index}.png", compress_level=2)


if __name__ == "__main__":
    OUTPUT.mkdir(parents=True, exist_ok=True)

    for i, config in enumerate(CONFIG):
        generate(i, config)

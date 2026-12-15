"""Convert selected CC BY engine recordings into short, phase-matched loops.

Dejan Ciric and Marko Milivojčević, Sounds of Vehicle Internal Combustion
Engines, v1, doi:10.5281/zenodo.18777405. See Docs/Sources.md for credits.
"""
from argparse import ArgumentParser
from hashlib import md5
from io import BytesIO
from pathlib import Path
from struct import pack
from zipfile import ZipFile
import wave

import numpy as np


ROOT = Path(__file__).resolve().parents[1]
RATE = 16000
DIGEST = {
    "Petrol": "896accd703c04b46af23485698ce6c45",
    "Diesel": "962e7d025e0efbfcfa1e56960c85c5b2",
}

# Approximate RPM from the repeating four-stroke cycle in each recording.
# Names indicate use in the game. The archive does not identify a vehicle.
PROFILES = [
    ("Seat", "Petrol", "REC92", 800),
    ("Auto", "Petrol", "REC194", 766),
    ("Van ", "Petrol", "REC227", 772),
    ("City", "Diesel", "REC164", 828),
]


def recording(archive, item):
    matches = [name for name in archive.namelist() if Path(name).stem == item]

    if len(matches) != 1:
        raise ValueError(item)

    with wave.open(BytesIO(archive.read(matches[0]))) as source:
        if source.getnchannels() != 1 or source.getsampwidth() != 2:
            raise ValueError("Expected mono PCM16")

        audio = np.frombuffer(source.readframes(source.getnframes()), "<i2")

        return audio.astype(float) / 32768, source.getframerate()


def cabin_filter(samples, rate, rpm, interior):
    # Emphasize the engine orders while reducing background rumble and
    # distant, unrelated high frequencies before resampling.
    freq = np.fft.rfftfreq(len(samples), 1 / rate)
    high_pass = 1 - np.exp(-((freq / 19) ** 4))
    low_pass = 1 / np.sqrt(1 + (freq / (1120 if interior else 1870)) ** 8)
    harmonics = freq / (rpm / 120)
    centre = np.rint(harmonics)
    width = .19 + .003 * centre
    tonal = np.exp(-((harmonics - centre) / width) ** 2)
    mask = high_pass * low_pass * (.47 + tonal * .53)

    if interior:
        mask *= 1 / np.sqrt(1 + (freq / 302) ** 2)

    spectrum = np.fft.rfft(samples)

    return np.fft.irfft(spectrum * mask, n=len(samples))


def loop(samples, rate, rpm):
    # Search within a narrow range of powered rotations. Align over
    # the whole crossfade to avoid clicks and sudden volume changes.
    points = np.arange(0, len(samples) - 1, rate / RATE)
    signal = np.interp(points, np.arange(len(samples)), samples)
    period = 120 / rpm * RATE
    base = round(period * round(2.63 * RATE / period))
    fade = round(period * 1.7)
    ends = len(signal) - base - fade - int(period * .55)
    best = None

    for start in range(RATE // 4, ends, RATE // 11):
        lo = start + base - 190
        hi = start + base + 191 + fade
        tail = signal[lo:hi]
        head = signal[start:start + fade]
        dot = np.correlate(tail, head, "valid")
        total = np.cumsum(np.concatenate(([0.0], tail * tail)))
        error = total[fade:] - total[:-fade] - 2 * dot + np.dot(head, head)
        index = int(error.argmin())
        match = (float(error[index]), start, lo + index)

        if best is None or match < best:
            best = match

    if best is None:
        raise ValueError("Not enough clean cycles")

    _, first, last = best
    data = signal[first:last].copy()
    blend = .5 - .5 * np.cos(np.linspace(0, np.pi, fade))

    data[:fade] = blend * data[:fade] + (1 - blend) * signal[last:last + fade]
    data -= data.mean()
    data *= .178 / np.std(data)

    if np.max(np.abs(data)) >= .97:
        raise ValueError("Outlier in field recording")

    return np.rint(data * 32767).astype("<i2")


def render(folder):
    records = [pack("<4sII", b"SDV1", RATE, len(PROFILES))]
    sources = {}

    for fuel, expected in DIGEST.items():
        raw = (folder / f"{fuel} Motor Sounds.zip").read_bytes()

        if md5(raw).hexdigest() != expected:
            raise ValueError(f"Mismatched {fuel} data")

        sources[fuel] = raw

    for role, fuel, item, rpm in PROFILES:
        with ZipFile(BytesIO(sources[fuel])) as archive:
            samples, rate = recording(archive, item)

        cleaned = cabin_filter(samples, rate, rpm, role == "Seat")
        track = loop(cleaned, rate, rpm)
        records.append(pack("<4sfI", role.encode("ascii"), rpm, len(track)))
        records.append(track.tobytes())

        print(f"{role} {fuel} {item} {rpm} rpm, {len(track) / RATE:.3f}s, peak {np.max(abs(track))}")

    return b"".join(records)


if __name__ == "__main__":
    parser = ArgumentParser()
    parser.add_argument("--source", default=ROOT / "SourceData", type=Path)
    args = parser.parse_args()
    bank = render(args.source)
    output = ROOT / "Assets/Resources/Sound/Engines.bytes"

    output.parent.mkdir(exist_ok=True)
    output.write_bytes(bank)

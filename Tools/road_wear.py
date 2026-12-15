"""Build an optional, per-street HDRP detail channel from driving paths.

The dates and directions are public roadworks records. Colour, seams, lane
selection, wheel wander and polishing are visual estimates. No change to grip.
"""
import csv
import hashlib
import json
import struct
import zlib
from typing import NamedTuple

import numpy as np

from seoul_data import ROOT, SOURCE

ROUTES = ROOT / 'Assets/Resources/Route'
GEOMETRY = ROOT / 'Assets/Editor/GeometrySource'
SOURCE_HASH = '60a1e7eda905b8e7606013c91fcf3fe27e8bf76ff0717b5d2878719155c62b30'
CELL = 125
SPAN = 800
MARGIN = 48
TEXELS = SPAN + MARGIN * 2
STEP = CELL / SPAN
NEUTRAL = 132

# OA-23130 work no., road, start and end C-ITS site, both directions.
# Use only records for which both named junctions are present in this map.
WORKS = [
    (3, '테헤란로', 2219, 2214, False),
    (42, '강남대로', 2978, 1424, False),
    (43, '강남대로', 2968, 2978, False),
    (148, '역삼로', 2968, 3007, True),
    (149, '역삼로', 3007, 3049, True),
    (150, '역삼로', 2967, 3049, False),
    (280, '테헤란로', 2212, 2214, False),
    (285, '논현로', 2217, 3049, False),
    (286, '도곡로', 3984, 3019, True),
    (424, '삼성로', 3022, 3048, True),
    (527, '삼성로', 2214, 3002, True),
    (529, '논현로', 3019, 3049, True),
    (530, '역삼로', 3049, 2967, True),
]


class Work(NamedTuple):
    number: int
    road: str
    start: float
    end: float
    both: bool
    month: int


class Track(NamedTuple):
    name: str
    along_x: bool
    positive: bool
    samples: np.ndarray
    centre: np.ndarray
    seed: int
    stops: np.ndarray


def completion(value):
    # The source stores decimal years, e.g. .09, .1, .11, .12. Interpret
    # .1 as October (.10), not the year 202 with a nonexistent 41st month.
    year, digits = value.split(".")
    month = int(digits.ljust(2, '0'))

    if len(year) != 4 or len(digits) > 2 or not 1 <= month <= 12:
        raise ValueError(value)

    return int(year) * 100 + month


def records(sites, along_x):
    path = SOURCE / 'resurfacing.csv'

    if hashlib.sha256(path.read_bytes()).hexdigest() != SOURCE_HASH:
        raise ValueError('Check OA-23130 revision before matching junctions')

    with path.open(encoding='cp949', newline='') as source:
        reader = csv.reader(source)
        next(reader)
        rows = {int(fields[0]): fields for fields in reader}

    if len(rows) != 608:
        raise ValueError('Incomplete roadworks table')

    matched = []

    with (ROOT / 'Docs/Resurfacing.csv').open('w', encoding='utf-8', newline='') as f:
        writer = csv.writer(f, lineterminator='\n')
        writer.writerow(['record', 'direction', 'sourceDate', 'assumedYYYYMM', 'startSite', 'endSite', 'both'])

        for number, road, a, b, both in WORKS:
            fields = rows[number]
            label = fields[4]
            code = 'x' if along_x[road] else 'z'
            month = fields[6]

            if not label.startswith(road) or ('↔' in label) != both or '차로' not in fields[5]:
                raise ValueError(label)

            matched.append(Work(
                number, road, sites[a][code], sites[b][code], both, completion(month)
            ))
            writer.writerow([number, label, month, completion(month), a, b, int(both)])

    return matched


def latest(jobs, road, positive, station):
    month = np.zeros(station.shape, dtype=np.int32)

    for job in jobs:
        if job.road != road or not job.both and (job.end > job.start) != positive:
            continue

        a, b = sorted((job.start, job.end))
        mask = (station >= a) & (station < b) & (month < job.month)
        month[mask] = job.month

    return month


def road_tracks(pairs, sites):
    tracks = []

    for lane in pairs:
        along = lane['alongX']
        samples = [float(p['at']) for p in lane['sections']]
        start = lane['start']
        end = lane['end']

        for positive in [True, False]:
            key = 'positive' if positive else 'negative'
            centres = [p[key] for p in lane['sections']]
            lower = start + (lane.get('entryOffset', 0) if positive else 0)
            upper = lane.get('mergeAt', end) if positive else end
            steps = np.asarray([lower, *[s for s in samples if lower < s < upper], upper])
            curve = np.interp(steps, samples, centres)
            stops = []

            for site in sites.values():
                if not site['full']:
                    continue

                at = site['x'] if along else site['z']
                across = site['z'] if along else site['x']

                if lower <= at <= upper and abs(np.interp(at, steps, curve) - across) < 30:
                    stops.append(at)

            seed = zlib.crc32((lane['key'] + key).encode()) % 1363

            tracks.append(Track(
                lane['road'], along, positive, steps, curve, seed, np.asarray(stops)
            ))

    return tracks


def profile(station, lateral, seed, works):
    """Signed departure from neutral. The tyre paths are deliberately diffuse."""
    s = station[:, None]
    phase = seed * .713
    years, months = np.divmod(works, 100)
    age = (2026 - years) * 12 + 11 - months
    newer = np.clip(1 - age[:, None] / 72, 0, 1)
    # Lane IDs and the precise work limits are not in the survey.
    # Vary the response by lane and leave breaks within each recorded zone.
    coverage = np.clip(.78 + .36 * np.sin(.037 * s + phase), .32, 1)
    newer *= (.71 + .29 * np.cos(phase)) * coverage
    wave = np.sin(.086 * s + phase)
    sweep = np.cos(.051 * s - 2 * phase)
    center = lateral - (.062 * wave + .037 * np.sin(.314 * s + phase))
    spread = .795 + .038 * np.sin(.233 * s + 2 * phase)
    track = np.abs(center) - spread
    wander = .21 + .04 * sweep
    tyre = np.exp(-.5 * (track / wander) ** 2)
    tint = 6 * np.cos(phase) + 4 * sweep + 3 * np.cos(s * .41 + lateral * 2.2)
    seams = np.exp(-.5 * ((np.abs(lateral) - 1.515) / .079) ** 2)
    stain = np.maximum(0, np.sin(s * .52 + phase) * sweep) ** 5
    oil = np.exp(-2.1 * center ** 2) * stain
    shoulder = np.clip((1.87 - np.abs(lateral)) / .37, 0, 1)
    polish = (51 + 11 * wave + 5 * np.cos(.72 * s)) * (1 - .24 * newer)
    joint = (23 + 11 * np.cos(s * .051 + phase)) * (.58 + newer)
    tone = 4 + tint - 36 * newer - tyre * polish - oil * 39 - joint * seams

    return tone * shoulder


def add_track(field, track, jobs, x, z):
    # Work on a narrow strip. Sampling in world coordinates ensures the two
    # copies of each page boundary agree even at a negative cell index.
    axis, cross = (x, z) if track.along_x else (z, x)
    indices = np.flatnonzero((axis >= track.samples[0]) & (axis < track.samples[-1]))

    if not len(indices):
        return

    station = axis[indices]
    middle = np.interp(station, track.samples, track.centre)
    low = max(0, np.searchsorted(cross, middle.min() - 2.1) - 1)
    high = min(TEXELS, np.searchsorted(cross, middle.max() + 2.1) + 1)

    if high <= low:
        return

    lateral = cross[None, low:high] - middle[:, None]
    jobs_here = latest(jobs, track.name, track.positive, station)
    val = profile(station, lateral, track.seed, jobs_here)
    fade = np.minimum(station - track.samples[0], track.samples[-1] - station) / 15

    for stop in track.stops:
        separation = np.abs(station - stop)
        fade = np.minimum(fade, (separation - 13) / 18)
        approach = (stop - station) * (1 if track.positive else -1)
        waiting = np.exp(-.5 * ((approach - 34) / 7) ** 2)
        val *= 1 + waiting[:, None] * .22

    val *= np.clip(fade[:, None], 0, 1)
    image = field.T if track.along_x else field
    current = image[indices[0]:indices[-1] + 1, low:high]

    # Do not add wear twice where crossing approaches overlap.
    np.copyto(current, val, where=np.abs(val) > np.abs(current), casting='unsafe')


def surface(tracks, jobs, col, row):
    grid = (np.arange(TEXELS) + .5 - MARGIN) * STEP
    x = grid + col * CELL
    z = grid + row * CELL
    shade = np.zeros((TEXELS, TEXELS), dtype=np.float32)

    for track in tracks:
        add_track(shade, track, jobs, x, z)

    return np.rint(np.clip(shade + NEUTRAL, 26, 176)).astype(np.uint8)


def crop(samples, bounds=None):
    if bounds is not None:
        # A neighbouring lane can end inside the overlap without touching
        # any triangle. Use the actual triangle footprint plus filtering room.
        left, bottom, right, top = bounds
        x0 = max(0, left - 3)
        z0 = max(0, bottom - 3)
        area = samples[z0:top + 3, x0:right + 3]

        if np.all(area == NEUTRAL):
            return None

    rows = np.flatnonzero((samples != NEUTRAL).any(axis=1))

    if not len(rows):
        return None

    cols = np.flatnonzero((samples != NEUTRAL).any(axis=0))

    def limits(coords):
        lower = max(0, (coords[0] - 16) // 32 * 32)
        upper = min(TEXELS, (coords[-1] + 48) // 32 * 32)

        return int(lower), int(upper)

    x, end_x = limits(cols)
    z, end_z = limits(rows)

    return x, z, samples[z:end_z, x:end_x]


def encode(level):
    """BC1 for one degree of freedom. Blue is the inverse roughness hint."""
    h, w = level.shape
    padded = np.pad(level, ((0, -h % 4), (0, -w % 4)), mode='edge')
    blocks = padded.reshape((h + 3) // 4, 4, (w + 3) // 4, 4)
    blocks = blocks.transpose(0, 2, 1, 3).reshape(-1, 16).astype(np.int32)
    lo = (blocks.min(axis=1) * 31 + 127) // 255
    hi = (blocks.max(axis=1) * 31 + 127) // 255
    encoded = np.zeros((len(blocks), 2), dtype='<u4')

    def rgb(red):
        return red * 2048 + 32 * 32 + (31 - red)

    encoded[:, 0] = rgb(hi) | rgb(lo).astype(np.uint32) << 16
    span = np.maximum(1, (hi - lo) * 255)
    delta = (blocks * 31 - lo[:, None] * 255) * 3
    buckets = np.clip((delta + span[:, None] // 2) // span[:, None], 0, 3)
    bits = np.array([1, 3, 2, 0], dtype=np.uint32)[buckets]
    bits[hi == lo] = 0
    encoded[:, 1] = np.bitwise_or.reduce(bits << (np.arange(16, dtype=np.uint32) * 2), axis=1)

    return encoded.tobytes()


def compress(samples):
    buffer = bytearray()
    level = samples

    while True:
        h, w = level.shape

        buffer.extend(encode(level))

        if h == 1 and w == 1:
            return bytes(buffer)

        a, b = max(1, h // 2), max(1, w // 2)
        source = level[:a * 2, :b * 2].astype(np.uint16)
        shape = (a, min(2, h), b, min(2, w))
        pixels = shape[1] * shape[3]

        level = ((source.reshape(shape).sum(axis=(1, 3)) + pixels // 2) // pixels).astype(np.uint8)


def decode(data, width, height):
    rows, cols = (height + 3) // 4, (width + 3) // 4
    blocks = np.frombuffer(data, '<u4', count=2 * rows * cols).reshape(-1, 2)
    high = ((blocks[:, 0] >> 11) & 31) * 255 / 31
    low = (blocks[:, 0] >> 27) * 255 / 31
    lookup = np.stack([high, low, (high * 2 + low) / 3, (high + 2 * low) / 3], axis=1)
    indices = (blocks[:, 1:2] >> (np.arange(16) * 2)) & 3
    pixels = np.take_along_axis(lookup, indices, axis=1)
    samples = pixels.reshape(rows, cols, 4, 4).transpose(0, 2, 1, 3).reshape(rows * 4, cols * 4)

    return np.rint(samples[:height, :width]).astype(np.uint8)


def tiles():
    with (GEOMETRY / 'Topology.bytes').open('rb') as f:
        version, _, count = struct.unpack('<4sii', f.read(12))

        if version != b'ST01':
            raise ValueError(version)

        faces = np.fromfile(f, '<f4', count=count * 2).reshape(-1, 3, 2)

    if np.abs(faces - faces[:, 0:1]).max() >= (MARGIN - 2) * STEP:
        raise ValueError('Extend the overlap for these triangles')

    keys = np.floor(faces[:, 0] / CELL).astype(int)

    cells, inverse = np.unique(keys, axis=0, return_inverse=True)
    inverse = inverse.reshape(-1)
    lower = np.full((len(cells), 2), np.inf)
    upper = np.full((len(cells), 2), -np.inf)

    np.minimum.at(lower, inverse, faces.min(axis=1))
    np.maximum.at(upper, inverse, faces.max(axis=1))
    lower = np.floor((lower - cells * CELL) / STEP + MARGIN).astype(int)
    upper = np.ceil((upper - cells * CELL) / STEP + MARGIN).astype(int)

    for key, a, b in zip(cells, lower, upper):
        yield key[0], key[1], (*a, *b)


def save(f, col, row, tile):
    left, bottom, samples = tile
    h, w = samples.shape
    data = compress(samples)
    restored = decode(data, w, h)
    errors = np.abs(samples.astype(float) - restored)
    codec = zlib.compressobj(level=6, wbits=-15)
    payload = codec.compress(data) + codec.flush()

    f.write(struct.pack(
        '<iiffHHii', col, row,
        col * CELL + (left - MARGIN) * STEP, row * CELL + (bottom - MARGIN) * STEP,
        w, h, len(data), len(payload)
    ))
    f.write(payload)

    return len(data), errors.sum(), errors.size, errors.max()


def main():
    sites = {s['id']: s for s in json.loads((ROUTES / 'Signals.json').read_bytes())['sites']}
    pairs = json.loads((ROUTES / 'Lanes.json').read_bytes())['pairs']
    tracks = road_tracks(pairs, sites)
    jobs = records(sites, {p['road']: p['alongX'] for p in pairs})
    count = memory = drift = points = largest = 0
    path = GEOMETRY / 'RoadWear.bytes'
    sources = [ROUTES / 'Lanes.json', ROUTES / 'Signals.json']
    digest = hashlib.sha256()

    for source in sources:
        digest.update(source.read_bytes().replace(b'\r\n', b'\n'))
        digest.update(b'\0')

    digest.update((GEOMETRY / 'Topology.bytes').read_bytes())
    signature = digest.digest()

    with path.open('wb') as f:
        f.write(struct.pack('<4sii32s', b'SDW1', 0, CELL, signature))

        for col, row, bounds in tiles():
            image = surface(tracks, jobs, col, row)
            tile = crop(image, bounds)

            if tile is None:
                continue

            size, error, n, maximum = save(f, col, row, tile)
            memory += size
            drift += error
            points += n
            largest = max(largest, maximum)
            count += 1

        f.seek(4)
        f.write(struct.pack('<i', count))

    print(f'{len(jobs)} resurfacing records, {len(tracks)} directional lane profiles')
    print(f'{count} road patches, {memory} BC1 bytes, {path.stat().st_size} packaged bytes')
    print(f'Band fit {points} pixels, mean {drift / points:.3f}/255, peak {largest}/255')


if __name__ == '__main__':
    main()

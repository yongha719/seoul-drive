"""Interpolate measured elevation away from the four surveyed driving profiles."""
import numpy as np

from region import RELIEF


def landmarks(samples):
    anchors = []

    # Samples are ordered by release, most recent first.
    for x, z, height, _ in samples:
        if any((x - u) ** 2 + (z - v) ** 2 < 12 ** 2 for u, v, _ in anchors):
            continue

        anchors.append((x, z, height))

    return np.array(anchors)


def kernel(square_distance):
    # Thin plate bending energy in units of 100 m.
    return .5 * square_distance * np.log(np.maximum(square_distance, 1e-14))


def solve(points, smoothing):
    centres = points[:, :2] * .01
    distance = ((centres[:, None, :] - centres[None, :, :]) ** 2).sum(axis=2)
    radial = kernel(distance) + np.eye(len(points)) * smoothing
    plane = np.column_stack([np.ones(len(points)), centres])
    matrix = np.block([[radial, plane], [plane.T, np.zeros((3, 3))]])
    values = np.append(points[:, 2], np.zeros(3))
    coefficients = np.linalg.solve(matrix, values)

    return centres, coefficients


def evaluate(centres, weights, xs, zs):
    x0, z0, x1, z1 = RELIEF
    x = np.clip(xs, x0, x1).astype(float) * .01
    z = np.clip(zs, z0, z1).astype(float) * .01
    delta = (x[None, :, None] - centres[:, 0]) ** 2
    field = weights[-3] + weights[-2] * x[None, :] + weights[-1] * z[:, None]

    for i in range(0, len(z), 20):
        dz = (z[i:i + 20, None, None] - centres[:, 1]) ** 2
        field[i:i + 20] += kernel(delta + dz) @ weights[:-3]

    return field


def extend(grid, samples, xs, zs, smooth, penalty=.12):
    anchors = landmarks(samples)
    centres, weights = solve(anchors, penalty)
    surface = evaluate(centres, weights, xs, zs)
    x, z = np.meshgrid(xs, zs)

    # The measured longitudinal sections remain authoritative at road level.
    # Continue the tangent of the observed side roads toward the arterial.
    # Blending the two absolute heights exaggerates the slope halfway uphill.
    ix = np.clip(np.searchsorted(xs, np.sign(x) * 92), 1, len(xs) - 2)
    iz = np.arange(len(zs))[:, None]
    rise = surface[iz, ix] - grid[iz, ix]
    slope = (
        surface[iz, ix + 1] - surface[iz, ix - 1] - grid[iz, ix + 1] + grid[iz, ix - 1]
    ) / (xs[ix + 1] - xs[ix - 1])
    u = np.clip((np.abs(x) - 23) / 69, 0, 1)
    bridge = rise * smooth(u) + slope * np.sign(x) * 69 * u ** 2 * (u - 1)
    correction = np.where(np.abs(x) < 92, bridge, surface - grid)
    main = np.where(np.abs(x) < 23, 0, 1)
    eonju = smooth((np.abs(z - 1430) - 18) / 88)
    seolleung = smooth((np.abs(z - 2019) - 17) / 90)
    yeoksam = smooth((np.abs(x - 478) - 17) / 86)
    cross = smooth(x / 95) * smooth((649 - x) / 185)
    along = smooth((z - 1299) / 120) * smooth((2144 - z) / 120)
    weight = main * (1 - cross * (1 - eonju * seolleung)) * (1 - along * (1 - yeoksam))

    return grid + correction * weight

def taper(value):
    clipped = np.clip(value, 0, 1)

    return clipped * clipped * (3 - 2 * clipped)


def smooth_profile(values, step, sigma):
    radius = int(np.ceil(3 * sigma / step))
    x = np.arange(-radius, radius + 1) * step
    weights = np.exp(-.5 * (x / sigma) ** 2)
    samples = np.pad(values, radius, mode="edge")

    return np.convolve(samples, weights / weights.sum(), "valid")


def project_corridor(grid, axis, lateral, rows, goals, weights):
    station, left, right = np.array(rows, dtype=float).T
    step = axis[1] - axis[0]
    start = np.searchsorted(axis, station[0] - 40)
    end = np.searchsorted(axis, station[-1] + 40)
    low = np.searchsorted(lateral, min(left) - 65)
    high = np.searchsorted(lateral, max(right) + 65)

    if end <= start or high <= low:
        return

    s = axis[start:end]
    lo = np.interp(s, station, left)
    hi = np.interp(s, station, right)
    center = smooth_profile((lo + hi) / 2, step, 22)
    bank = np.gradient(center, step)
    index = np.clip(np.searchsorted(lateral, center), 1, len(lateral) - 1)
    row = np.arange(start, end)
    u = np.clip((center - lateral[index - 1]) / step, 0, 1)
    height = (1 - u) * grid[row, index - 1] + u * grid[row, index]
    profile = smooth_profile(height, step, 21)

    # Project onto the local tangent rather than the global map axis.
    # A diagonal street gains elevation in both grid directions.
    offset = lateral[None, low:high] - center[:, None]
    projection = s[:, None] + offset * (bank / (1 + bank ** 2))[:, None]
    elevation = np.interp(projection, s, profile)
    dist = np.maximum(lo[:, None] - lateral[None, low:high], lateral[None, low:high] - hi[:, None])
    influence = 1 - taper((dist - 3) / 57)
    influence *= taper((np.minimum(s - station[0], station[-1] - s) + 36) / 36)[:, None]

    goals[start:end, low:high] += influence * elevation
    weights[start:end, low:high] += influence


def lower_envelope(height, step):
    """Minimum over the grid of height plus a cost per cell of travel.

    The cost is measured along grid axes. A diagonal grade can be steeper
    than either component, so validation also samples actual travel vectors.
    """
    for axis in range(height.ndim):
        shape = [1] * height.ndim
        shape[axis] = height.shape[axis]
        distance = np.arange(height.shape[axis], dtype=float).reshape(shape) * step
        forward = np.minimum.accumulate(height - distance, axis=axis) + distance
        reverse = np.flip(height + distance, axis)
        backward = np.flip(np.minimum.accumulate(reverse, axis=axis), axis) - distance
        height = np.minimum(forward, backward)

    return height


def soften_corners(height):
    # Two separable binomial filters round off abrupt changes of gradient.
    kernel = np.array([1, 4, 6, 4, 1]) / 16

    for axis in range(height.ndim):
        pad = [(0, 0)] * height.ndim
        pad[axis] = (2, 2)
        padded = np.pad(height, pad, mode="edge")
        windows = np.lib.stride_tricks.sliding_window_view(padded, 5, axis=axis)
        height = windows @ kernel

    return height


def constrain_grade(target, influence, cell):
    # These are modelling limits, not a survey of the street gradients.
    # Start by finding a common height for intersecting major streets.
    main_step = .08 * cell
    side_step = .135 * cell
    main = np.where(influence > .97, 0, np.inf)

    if not np.any(main == 0):
        return target

    upper = lower_envelope(target + main, main_step)
    lower = -lower_envelope(-target + main, main_step)
    spine = .5 * (upper + lower)

    # Both downhill and uphill constraints propagate across side roads. A
    # narrow blend alone just transfers the hillside onto the first alley.
    ceiling = lower_envelope(spine + main, side_step)
    floor = -lower_envelope(-spine + main, side_step)
    field = np.clip(target, floor, ceiling)
    high = lower_envelope(field, side_step)
    low = -lower_envelope(-field, side_step)

    return .5 * (high + low)


def roadbed(grid, xs, zs, roads, local_grades=None):
    """Use the same input surface for every profile, independent of road order."""
    heights = np.zeros_like(grid, dtype=float)
    weights = np.zeros_like(heights)
    influence = np.zeros_like(heights)
    coverage = np.zeros_like(heights)
    step = xs[1] - xs[0]

    for rows, across in roads:
        weight = np.zeros_like(heights)
        goal = np.zeros_like(heights)

        if across:
            project_corridor(grid.T, xs, zs, rows, goal.T, weight.T)
        else:
            project_corridor(grid, zs, xs, rows, goal, weight)

        heights += goal * weight
        weights += weight * weight
        coverage += weight
        influence = np.maximum(influence, weight)

    terrain_weight = (1 - influence) ** 2
    target = (heights + grid * terrain_weight) / (weights + terrain_weight)
    bounded = constrain_grade(target, influence, step)

    surface = soften_corners(soften_corners(bounded))

    if local_grades is not None:
        return local_grades.correct(surface, taper((coverage - .943) / .05))

    return surface

"""Coverage of the Gangnam district, separated from the common map algorithms.

Coordinates in DRIVE and RELIEF follow corridor.local (right, forward).
The other bounds are expressed in the CRS of their source, with margin for
features crossing an edge. Only links connected back to the spine are routed.
"""

GEOGRAPHIC = (126.99, 37.46, 127.11, 37.54)
FACILITIES = (200300, 542100, 207700, 547800)
HEIGHT_SOURCE = (200100, 442100, 207200, 447500)
DRIVE = (-948, -426, 1108, 3074)
RELIEF = (-1260, -840, 1460, 3640)
HEIGHT_GRID = (-1408, -1024, 1664, 3840)
SPINE = 218864491


def inside(bounds, x, y):
    left, bottom, right, top = bounds

    return left < x < right and bottom < y < top
# At Teheran-ro 84-gil the OSM way reaches the opposite carriageway.
# Both outer median lines are continuous through this entrance in the paint survey.
CLOSED_EDGES = {frozenset((733859395, 2280678853))}

# Align shared OSM nodes to lanes where their original centreline ran into
# the kerb. Each profile maps distance along local axis 0 (X) or 1 (Z) to
# a lateral ordinate, keeping other incident roads attached to the same node.
CENTRELINES = {
    # Use the nearest stripe through a side street. Where two consecutive
    # points mark one short feeder throat, keep them collinear and move
    # the shared node only along the avenue, never across its carriageway.
    417750336: (0, [(-121, 321.5), (-60, 320.9), (-22, 321)]),
    117790039: (0, [(-85, 486.3), (-21, 486.1)]),
    176732663: (0, [(20, 483.35), (76, 483.56)]),
    210332891: (0, [(12, 754.94), (74, 754.39), (133, 754.88)]),
    417927289: (0, [(21, 1150.5), (91, 1151.3)]),
    78061509: (0, [(15, 2191.66), (72, 2191.41), (173, 2189.8)]),
    72465315: (0, [(-140, 2390.74), (-16, 2392.73)]),
    417920132: (0, [(24, 2395.6), (70, 2395.67), (126, 2397.15)]),
    78061501: (0, [(15, 2595.24), (163, 2596.04), (176, 2596.78)]),
    130065880: (1, [(1450, 146.3), (1516, 146.95)]),
    375049444: (0, [(13, 1421), (45, 1423.4), (116, 1422.75), (148, 1422.31), (234, 1421.07)]),
    218448824: (0, [(-216, 1423.1), (-116, 1421.7), (-32, 1420.3), (0, 1420)]),
    443035108: (1, [(2748, 14.2), (2794, 15), (2870, 14.8), (2950, 14.7)]),
}

"""
Helpers shared by the v2 weapons' part scripts (parts.py): every part is one hard solid at a segment
level q, from which the low poly (q = 1) and the high poly (q = 3) both come. Kit frame, millimetres:
x right, y forward, z up from the bore.
"""
import numpy as np
from mathutils import Matrix, Vector

import hp_sdf as H
from kit import core


def S(q, lo, hi):
    """A segment count (or radius) for the low (q 1) or the high (q > 1)."""
    return lo if q <= 1 else hi


def R(q, r):
    """Small radii (under 1.5 mm) exist only at the high's level: the low gets its one-segment chamfer
    there, the high its SDF edge break (both a few tenths of a mm off the sharp corner)."""
    return r if (q > 1 or r >= 1.5) else 0.0


def resample(pts, n):
    """A closed polyline at n points evenly spaced along its length."""
    p = np.asarray(pts, float)
    q = np.vstack([p, p[:1]])
    seg = np.linalg.norm(np.diff(q, axis=0), axis=1)
    t = np.concatenate([[0.0], np.cumsum(seg)])
    s_ = np.linspace(0.0, t[-1], n, endpoint=False)
    return [(float(np.interp(v, t, q[:, 0])), float(np.interp(v, t, q[:, 1]))) for v in s_]


def curve(points):
    """Monotone cubic through (x, value) points (Fritsch-Carlson): no overshoot between them."""
    p = np.asarray(sorted(points), float)
    x, y = p[:, 0], p[:, 1]
    h = np.diff(x)
    d = np.diff(y) / h
    m = np.zeros(len(x))
    m[0], m[-1] = d[0], d[-1]
    for i in range(1, len(x) - 1):
        if d[i - 1] * d[i] > 0:
            w1, w2 = 2 * h[i] + h[i - 1], h[i] + 2 * h[i - 1]
            m[i] = (w1 + w2) / (w1 / d[i - 1] + w2 / d[i])

    def f(v):
        v = min(max(float(v), x[0]), x[-1])
        i = min(int(np.searchsorted(x, v, side="right")) - 1, len(h) - 1)
        t = (v - x[i]) / h[i]
        return float((1 + 2 * t) * (1 - t) ** 2 * y[i] + t * (1 - t) ** 2 * h[i] * m[i]
                     + t * t * (3 - 2 * t) * y[i + 1] + t * t * (t - 1) * h[i] * m[i + 1])
    return f


def xprism(name, pts, x0, x1):
    return core.prism(name, pts, min(x0, x1), max(x0, x1), "x")


def yloft(name, sections):
    """Skin along y through sections [(y, [(x, z), ...]), ...], point to point (same count each)."""
    n = len(sections[0][1])
    verts, faces = [], []
    for y, pts in sections:
        assert len(pts) == n, (name, y, len(pts), n)
        verts += [(p[0], y, p[1]) for p in pts]
    for k in range(len(sections) - 1):
        for i in range(n):
            j = (i + 1) % n
            faces.append((k * n + i, k * n + j, (k + 1) * n + j, (k + 1) * n + i))
    faces.append(tuple(range(n))[::-1])
    faces.append(tuple(range((len(sections) - 1) * n, len(sections) * n)))
    o = core.from_pydata(name, verts, faces)
    return o


def side_solid(name, rings, x0, x1):
    """The outer ring extruded along x, its holes cut."""
    o = xprism(name, rings[0], x0, x1)
    if len(rings) > 1:
        core.boolean(o, [xprism("%s_hole%d" % (name, i), r, x0 - 1.0, x1 + 1.0) for i, r in enumerate(rings[1:])])
    return o


def mirror_x(o):
    o.data.transform(Matrix.Scale(-1.0, 4, (1, 0, 0)))
    o.data.flip_normals()
    o.data.update()
    return o


def both_sides(make, name):
    """make(side) builds the right (+x) shape for side=+1; the left is its mirror. Joined (two shells)."""
    r = make()
    l = mirror_x(core.duplicate(r, name + "_l"))
    return core.join([r, l], name)


def rrect4(a0, a1, b0, b1, radii, n):
    """Rounded rectangle with one radius per corner (a1 b0, a1 b1, a0 b1, a0 b0), n segments each, and
    the same point count whatever the radii (lofts pair sections point by point)."""
    out = []
    for (ca, cb, s), r in zip(((a1, b0, -90), (a1, b1, 0), (a0, b1, 90), (a0, b0, 180)), radii):
        r = max(1e-3, min(r, (a1 - a0) / 2 - 1e-3, (b1 - b0) / 2 - 1e-3))
        sa = ca - r if s in (-90, 0) else ca + r
        sb = cb + r if s in (-90, 180) else cb - r
        out += core.arc((sa, sb), r, s, s + 90, n)
    return out


def rod(name, p0, p1, r, segs):
    """A cylinder of radius r between two points (kit frame)."""
    p0, p1 = Vector(p0), Vector(p1)
    d = p1 - p0
    o = core.cylinder(name, r, 0.0, d.length, segs, "z")
    o.data.transform(core.frame_matrix(p0, d))
    o.data.update()
    return o


def small_high(r, voxel=0.06):
    """The high of a small part: its hard solid with every convex edge rounded r."""
    def high(o):
        return H.edge_break(H.mesh(o), r), voxel, []
    return high


class Part:
    """One part: hard(q) -> object; high(obj) -> (hp_sdf expression, voxel mm, floaters), or None (the hard
    solid itself); the FBX node and its parent node (None: the root itself); the low's chamfer and bevel
    angle; the UV density class."""

    def __init__(self, name, node, hard, high, parent, chamfer=0.5, angle=30.0, density="hero", sdf=True):
        self.name, self.node, self.hard, self.high, self.parent = name, node, hard, high, parent
        self.chamfer, self.angle, self.density, self.sdf = chamfer, angle, density, sdf

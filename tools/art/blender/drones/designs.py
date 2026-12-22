"""
The shapes of the three drones, part by part (build.py makes them into game models).

One family: slab-cut hulls with broken edges, painted field green over dark cast joints, bare steel
where metal slides, black rubber where it meets the floor, worn orange only on what a mechanic must see
(latches, stripes) and one orange light that means "looking at you". No brand, no real product.

Frame: millimetres, +z up, the drone faces -y, so its own right hand is at -x. The origin is the
enemy's root: 100 mm over the floor for the Skitter, 750 for the Breacher, the middle of the pod for
the Warden (EnemyDefinition.BodyHeight). Every part's pivot is a joint EnemyRig.cs turns it about.

A Solid is in the low model and in the high one; a Float lies on the surface and exists only while
baking: bolts, seams, vents. Marks are paint (finishes.mark).
"""
import math
import random

import bmesh
from mathutils import Matrix, Vector

from kit import core, fasteners
import finishes

X, Y, Z = Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1))


class Solid:
    def __init__(self, obj, finish="armour", bevel=1.6, angle=28, low=True):
        self.obj, self.finish, self.bevel, self.angle, self.low = obj, finish, bevel, angle, low


class Float:
    def __init__(self, obj, finish="steel"):
        self.obj, self.finish = obj, finish


class Part:
    """dense: its share of the texture against the other parts, per mm. rests: it lies on the floor for good,
    so its underside is left out."""
    def __init__(self, name, pivot=(0, 0, 0), cage=2.4, emissive=None, copy_of=None, turn=None, dense=1.0, rests=False):
        self.name, self.pivot, self.cage, self.emissive, self.copy_of = name, tuple(pivot), cage, emissive, copy_of
        self.turn, self.dense, self.rests = turn, dense, rests
        self.solids, self.floats = [], []

    def add(self, obj, finish="armour", bevel=1.6, angle=28, low=True):
        self.solids.append(Solid(obj, finish, bevel, angle, low))
        return obj

    def lay(self, obj, finish="steel"):
        self.floats.append(Float(obj, finish))
        return obj

    def placing(self):
        return self.turn or Matrix.Identity(4)


class Design:
    def __init__(self, name, size, budget, floor):
        self.name, self.size, self.budget, self.floor = name, size, budget, floor
        self.parts, self.points = [], {}
        self.home = "Enemies"          # folder under Assets/Roomfire/Art
        self.groups = {}               # name: parts, for a model whose parts are things of their own
        self.reach = 60.0              # mm a ray looks for the way out of a gap (build.hidden_faces)

    def new(self, name, **kw):
        p = Part(name, **kw)
        self.parts.append(p)
        return p

    def part(self, name):
        return next(p for p in self.parts if p.name == name)


# ----------------------------------------------------------------------------- shapes

def hull(name, side=None, front=None, top=None):
    """The solid three silhouettes share: side (y, z), front (x, z), top (x, y). Leave one out for none."""
    big, objs = 4000.0, []
    if side:
        objs.append(core.prism("_s", side, -big, big, "x"))
    if front:
        objs.append(core.prism("_f", front, -big, big, "y"))
    if top:
        objs.append(core.prism("_t", top, -big, big, "z"))
    o = core.intersect(name, objs)
    return core.clean(o, dissolve_deg=0.3, merge=0.02)


def mirror(pts):
    """A half outline, x >= 0 from the bottom up, closed over the middle line."""
    return pts + [(-x, z) for x, z in reversed(pts) if x > 1e-6]


def box(x0, x1, y0, y1, z0, z1):
    return core.box("box", min(x0, x1), max(x0, x1), min(y0, y1), max(y0, y1), min(z0, z1), max(z0, z1))


def slab(outline, t, at, normal, up=(0, 0, 1)):
    """A plate: outline in its own plane (right, up) as seen from outside, t thick behind the face at at."""
    n = Vector(normal).normalized()
    u = Vector(up)
    u = (u - n * u.dot(n)).normalized()
    r = u.cross(n)
    o = core.prism("slab", outline, -t, 0.0, "z")
    m = Matrix((r, u, n)).transposed().to_4x4()
    m.translation = Vector(at)
    return core.transform(o, m)


def rod(a, b, r, segs=10, r2=None):
    a, b = Vector(a), Vector(b)
    L = (b - a).length
    r2 = r if r2 is None else r2
    o = core.lathe("rod", [(0.0, 0.0), (0.0, r), (L, r2), (L, 0.0)], segs, "z")
    return core.place(o, a, (b - a).normalized(), x_hint=(1, 0.001, 0.002))


def turned(prof, at, axis, segs=20):
    """A lathe part: (t, r) from at along axis."""
    o = core.lathe("turned", [(prof[0][0], 0.0)] + list(prof) + [(prof[-1][0], 0.0)], segs, "z")
    return core.place(o, at, axis, x_hint=(1, 0.001, 0.002))


def ring(prof, at, axis, segs=32):
    """A lathe part with a hole: a closed (t, r) outline."""
    return core.place(core.lathe("ring", prof, segs, "z"), at, axis, x_hint=(1, 0.001, 0.002))


def beam(a, b, w0, h0, w1, h1, side, ch=0.28):
    """A tapered bar with its long edges cut, from a to b: w across (along side), h the other way."""
    a, b = Vector(a), Vector(b)
    d = (b - a).normalized()
    s = Vector(side)
    s = (s - d * s.dot(d)).normalized()
    t = d.cross(s)

    def sec(w, h):
        c = min(w, h) * ch
        return [(w / 2 - c, -h / 2), (w / 2, -h / 2 + c), (w / 2, h / 2 - c), (w / 2 - c, h / 2),
                (-w / 2 + c, h / 2), (-w / 2, h / 2 - c), (-w / 2, -h / 2 + c), (-w / 2 + c, -h / 2)]
    o = core.loft("beam", [(0.0, sec(w0, h0)), ((b - a).length, sec(w1, h1))])
    m = Matrix((s, t, d)).transposed().to_4x4()
    m.translation = a
    return core.transform(o, m)


def tube(path, r, segs=8, up=(0, 0, 1)):
    return core.sweep("tube", path, core.circle((0, 0), r, segs), up=up)


def arc3(a, b, bulge, n=10):
    """Points of a hanging curve from a to b through the middle pushed by bulge."""
    a, b, c = Vector(a), Vector(b), Vector(bulge)
    return [tuple(a.lerp(b, k / n) + c * (4 * (k / n) * (1 - k / n))) for k in range(n + 1)]


_bolts = {}


def bolt(d):
    """A hex socket screw head of d mm (one is cut per size, the rest are copies)."""
    if d not in _bolts:
        _bolts[d] = fasteners.screw(head_d=d, head_h=d * 0.42, drive="hex", head="cheese", drive_size=d * 0.5, edge=d * 0.07,
                                    shank_len=d * 0.4, segs=28)
    return core.duplicate(_bolts[d], "bolt")


def bolts(part, points, normal, d=6.0, finish="steel"):
    for p in points:
        part.lay(core.place(bolt(d), Vector(p), normal, x_hint=(1, 0.1, 0.2)), finish)


def seam(part, path, up, w=2.6, depth=0.9, finish="seam"):
    """The gap between two panels as it bakes: a strip over the surface whose middle dips."""
    prof = [(-2.4 * w, 0.05), (-0.6 * w, depth), (-0.26 * w, 0.10), (0.26 * w, 0.10), (0.6 * w, depth), (2.4 * w, 0.05)]
    part.lay(core.sweep("seam", path, prof[::-1], up=up), finish)


def louvre(part, at, normal, along, n, pitch, length, width, finish="void"):
    """A row of n vent slots: a raised rim round each dark opening."""
    nv, a = Vector(normal).normalized(), Vector(along).normalized()
    b = nv.cross(a)
    for i in range(n):
        c = Vector(at) + b * ((i - (n - 1) / 2) * pitch)
        m = Matrix((a, b, nv)).transposed().to_4x4()
        m.translation = c
        rim = core.prism("rim", core.stadium(-length / 2 - 1.2, length / 2 + 1.2, 0.0, width + 2.4), 0.0, 0.9, "z")
        rim = core.boolean(rim, [core.prism("hole", core.stadium(-length / 2, length / 2, 0.0, width), -1.0, 2.0, "z")])
        part.lay(core.transform(rim, m), "seam")
        part.lay(core.transform(core.prism("slot", core.stadium(-length / 2, length / 2, 0.0, width), 0.0, 0.12, "z"), m), finish)


# ----------------------------------------------------------------------------- Skitter

def skitter():
    d = Design("Skitter", 1024, 5200, -100.0)

    b = d.new("Body", cage=2.2)
    side = [(-128, -16), (-126, 2), (-84, 32), (-20, 39), (92, 37), (120, 18), (116, -20), (92, -40), (-88, -42)]
    front = mirror([(46, -44), (70, -24), (76, 2), (58, 40)])
    top = [(44, -140), (66, -92), (76, -30), (76, 40), (60, 122), (-60, 122), (-76, 40), (-76, -30), (-66, -92), (-44, -140)]
    b.add(hull("hull", side, front, top), "armour", 2.2)
    # Hip blocks: the dark castings the legs turn in, showing under the hull's edge.
    hips = [(sx * 74.0, sy * 62.0 + 2.0, 0.0) for sx, sy in ((-1, -1), (1, -1), (-1, 1), (1, 1))]
    for x, y, z in hips:
        b.add(turned([(-21, 15), (-18, 19), (17, 19), (20, 16)], (x, y, z), Z, 16), "cast", 0)
    # Nose: a dark sensor block let into the wedge, a brow over it, two steel contacts under it.
    b.add(hull("nose", [(-141, -9), (-141, 7), (-132, 14), (-104, 14), (-104, -20), (-134, -18)], None,
               [(40, -142), (52, -124), (52, -100), (-52, -100), (-52, -124), (-40, -142)]), "cast", 1.4)
    b.add(slab([(-49, -8), (49, -8), (43, 9), (-43, 9)], 5.0, (0, -131, 17.5), (0, -0.62, 0.78)), "armour", 1.4)
    for sx in (-1, 1):
        b.add(box(sx * 16, sx * 34, -140, -108, -37, -22), "polymer", 1.6)
        b.add(turned([(0, 3.6), (25, 3.6), (29, 1.5)], (sx * 25, -139, -29.5), (sx * 0.10, -1, -0.05), 10), "steel", 0)
        b.add(turned([(-2, 5.6), (4, 5.6), (5, 4.6)], (sx * 25, -139, -29.5), (sx * 0.10, -1, -0.05), 12), "orange", 0)
    # Battery on the deck: slides out to the rear, latch and grab handle.
    b.add(hull("pack", [(-34, 34), (-28, 55), (78, 53), (88, 45), (88, 30), (-34, 30)], mirror([(44, 28), (44, 47), (37, 60)]), None), "polymer", 1.8)
    b.add(box(-15, 15, 80, 92.5, 38, 50), "orange", 1.6)
    b.add(tube([(-30, 58, 50), (-30, 60, 62), (-24, 61, 67), (24, 61, 67), (30, 60, 62), (30, 58, 50)], 3.4, 8, up=(0, 1, 0)), "steel", 0)
    # Side skirts between the legs.
    for sx in (-1, 1):
        b.add(slab([(-31, -20), (31, -20), (37, -6), (28, 17), (-28, 17), (-37, -6)], 5.0, (sx * 80.5, 2, -6), (sx, 0, -0.10)), "armour", 1.4)
        b.add(box(sx * 68, sx * 75, -14, 18, -14, 2), "cast", 0)
    b.add(rod((44, 100, 30), (46, 108, 41), 5.2, 10, 4.0), "cast", 0)
    b.add(rod((46, 108, 41), (55, 152, 128), 1.7, 5, 1.1), "polymer", 0)

    seam(b, [(-57, -84, 31.6), (57, -84, 31.6)], (0, -0.4, 0.92))
    seam(b, [(-50, 96, 36.7), (50, 96, 36.7)], Z)
    for sx in (-1, 1):
        seam(b, [(sx * 51, -70, 34.6), (sx * 51, 92, 38.4)], Z, 2.2)
        bolts(b, [(sx * 34, -98, 23.0), (sx * 40, -73, 34.0)], (0, -0.45, 0.89), 6.5)
        bolts(b, [(sx * 80.8, 2 + y, -6 + z) for y, z in ((-26, -14), (26, -14), (-23, 11), (23, 11))], (sx, 0, -0.10), 5.2)
        louvre(b, (sx * 55, 108, 7), (sx * 0.42, 0.9, 0.05), (sx * 0.9, -0.42, 0), 3, 6.0, 24, 2.8)
        bolts(b, [(sx * 34, y, 56.0) for y in (-14, 66)], Z, 4.6)
    louvre(b, (0, 10, 57.6), Z, X, 5, 7.0, 40, 3.0)
    bolts(b, [(-30, 119, 24), (30, 119, 24)], (0, 0.6, 0.8), 5.0)
    for sx in (-1, 1):
        finishes.mark(finishes.stencil("07"), (sx * 80.5, 2, -4), Y * sx, (sx, 0, -0.10), 31, 19, (0.62, 0.61, 0.56), reach=6)
    finishes.mark(finishes.stripes(74, 11, 7), (0, 88, 49), X, (0, 0.7, 0.7), 74, 13, (0.56, 0.15, 0.022), reach=12)

    t = d.new("Telegraph", pivot=(0, -141.5, -1), emissive="DroneSensor")
    t.add(hull("slit", [(-143.2, -4.2), (-143.2, 2.4), (-139, 3.6), (-139, -5.4)], mirror([(33, -8), (36, -1), (33, 8)]), None), "light", 0)

    # One leg in its own plane (r outwards, z up, symmetric across), then turned to its corner.
    hip, knee, foot = (0.0, 0.0), (60.0, 50.0), (104.0, -100.0)
    x0, y0, _ = hips[0]
    az = [math.atan2(sy * 0.74, sx) for sx, sy in ((-1, -1), (1, -1), (-1, 1), (1, 1))]

    def at(i):
        return Matrix.Translation(Vector(hips[i])) @ Matrix.Rotation(az[i], 4, "Z")
    names = ("FR", "FL", "BR", "BL")                       # the drone's own right is -x
    to = at(0)

    def P(r, z, y=0.0):
        return Vector((r, y, z))
    up = d.new("Leg%s_Upper" % names[0], pivot=to @ P(*hip), cage=1.8)
    a, k = P(*hip), P(*knee)
    along = (k - a).normalized()
    out = Vector((-along.z, 0, along.x))
    parts = [
        (beam(a + along * 4, k - along * 2, 22, 25, 17, 19, Y), "cast", 1.2),
        (slab([(-26, -10), (22, -7.5), (22, 7.5), (-26, 10)], 5.0, a.lerp(k, 0.52) + out * 14.6, out, up=Y), "armour", 1.3),
        (turned([(-15, 11.5), (-13, 13.5), (13, 13.5), (15, 11.5)], k, Y, 14), "cast", 0),
        (turned([(-16.6, 7), (-15, 8.4), (15, 8.4), (16.6, 7)], k, Y, 12), "steel", 0),
        (turned([(-24, 12), (-22, 14.5), (22, 14.5), (24, 12)], a, Z, 14), "cast", 0),
    ]
    for o, fin, bev in parts:
        up.add(core.transform(o, to), fin, bev)
    for s in (-1, 1):
        for q in (0.30, 0.74):
            o = bolt(4.4)
            up.lay(core.transform(core.place(o, a.lerp(k, q) + out * 14.6 + Y * s * 4.6, out), to), "steel")
    lo = d.new("Leg%s_Lower" % names[0], pivot=to @ P(*knee), cage=1.8)
    f = P(*foot)
    along = (f - k).normalized()
    out = Vector((-along.z, 0, along.x))
    parts = [
        (beam(k - along * 7, k + along * 74, 13, 21, 11, 15, Y), "cast", 1.0),
        (slab([(-34, -6), (30, -8.5), (36, 0), (30, 8.5), (-34, 6)], 4.4, k.lerp(f, 0.30) + out * 11.6, out, up=Y), "armour", 1.2),
        (rod(k + along * 60, f - along * 12, 5.4, 10, 4.4), "steel", 0),
        (turned([(-3, 5.5), (0, 8.2), (7, 8.2), (10, 6.4)], k + along * 74, along, 12), "cast", 0),
        (turned([(-17, 5.6), (-14, 8.4), (-6, 9.6), (-1.5, 8.2), (0.5, 4.5)], f, (along * 0.45 - Z * 0.55).normalized(), 12), "rubber", 0),
        (rod(k + along * 14 - out * 12.5, k + along * 70 - out * 9.0, 2.6, 7), "chrome", 0),
    ]
    for o, fin, bev in parts:
        lo.add(core.transform(o, to), fin, bev)
    d.points["Foot" + names[0]] = tuple(to @ f)
    for i in range(1, 4):
        turn = at(i) @ to.inverted()
        d.new("Leg%s_Upper" % names[i], pivot=turn @ (to @ P(*hip)), copy_of=up.name, turn=turn)
        d.new("Leg%s_Lower" % names[i], pivot=turn @ (to @ P(*knee)), copy_of=lo.name, turn=turn)
        d.points["Foot" + names[i]] = tuple(turn @ (to @ f))
    return d


# ----------------------------------------------------------------------------- Warden

def warden():
    d = Design("Warden", 1024, 6000, None)

    b = d.new("Body", cage=2.4)
    side = [(-146, 30), (-146, -34), (-112, -66), (34, -72), (120, -34), (172, -8), (172, 20), (116, 52), (-10, 76), (-96, 64)]
    front = mirror([(30, -74), (56, -40), (61, 6), (55, 40), (27, 78)])
    top = [(47, -150), (61, -96), (61, 40), (24, 176), (-24, 176), (-61, 40), (-61, -96), (-47, -150)]
    b.add(hull("pod", side, front, top), "armour", 2.6)
    # Eye: a turned barrel in a square bezel, the lens set deep in it.
    b.add(hull("bezel", [(-158, 40), (-158, -44), (-140, -52), (-128, -52), (-128, 48), (-140, 48)], mirror([(36, -52), (50, -38), (50, 32), (36, 48)]), None), "cast", 1.8)
    b.add(ring([(0, 26), (0, 40), (20, 40), (24, 37), (24, 31), (16, 26)], (0, -156, -2), (0, -1, 0), 28), "cast", 0)
    b.add(turned([(0, 27), (12, 27), (15.5, 19), (17, 9)], (0, -157, -2), (0, -1, 0), 20), "glass", 0)
    for z, r in ((33, 7.0), (-39, 5.0)):
        b.add(turned([(0, r), (6, r), (6.6, r - 1.2)], (37 if z > 0 else -37, -157, z * 0.86), (0, -1, 0), 12), "glass", 0)
    # Shoulders: the arms that carry the fans.
    for sx in (-1, 1):
        b.add(beam((sx * 50, 12, 6), (sx * 76, 12, 6), 58, 26, 44, 20, Y), "cast", 1.8)
        b.add(slab([(-30, -20), (30, -20), (38, -4), (26, 18), (-34, 18), (-42, 0)], 4.0, (sx * 62.0, -52, -4), (sx, -0.05, 0.02)), "armour", 1.5)
    # Spine: a battery saddle, the tail fin with its aerial.
    b.add(hull("saddle", [(-50, 66), (-40, 90), (60, 78), (74, 58), (74, 40), (-50, 50)], mirror([(24, 40), (24, 78), (17, 94)]), None), "polymer", 1.8)
    b.add(box(-9, 9, 58, 77, 66, 82), "orange", 1.4)
    b.add(slab([(-34, -30), (22, -30), (40, 34), (18, 34)], 6.0, (3, 146, 48), (1, 0, 0)), "armour", 1.5)
    b.add(rod((0, 160, 76), (0, 176, 146), 1.8, 5, 1.2), "polymer", 0)
    # Belly gun: a short cannon in a cradle.
    b.add(hull("cradle", [(-70, -66), (-78, -104), (-40, -114), (48, -112), (70, -92), (70, -60)], mirror([(18, -116), (25, -104), (25, -62)]), None), "cast", 1.8)
    b.add(ring([(0, 7.5), (0, 13), (86, 13), (90, 16.5), (116, 16.5), (119, 14), (119, 7.5), (60, 7.5)], (0, -74, -90), (0, -1, 0), 18), "steel", 0)
    b.add(turned([(0, 7.6), (62, 7.6)], (0, -72, -90), (0, -1, 0), 10), "void", 0)
    b.add(ring([(0, 13), (0, 19), (50, 19), (54, 16), (54, 13)], (0, -76, -90), (0, -1, 0), 18), "polymer", 0)
    b.add(tube(arc3((22, 60, -88), (40, 96, -36), (10, 14, -16)), 4.0, 7), "rubber", 0)

    for sx in (-1, 1):
        seam(b, [(sx * 61.2, -92, 6), (sx * 61.2, 38, 6)], (sx, 0, 0))
        bolts(b, [(sx * 62.4, -52 + y, -4 + z) for y, z in ((-34, 0), (30, -4), (-26, 13), (20, 13))], (sx, -0.05, 0.02), 5.2)
        louvre(b, (sx * 43.5, 102, 8), (sx * 0.964, 0.265, 0.0), (0, 0, 1), 5, 8.0, 34, 3.4)
        bolts(b, [(sx * 42, -159, z) for z in (-34, 28)], (0, -1, 0), 5.2)
        bolts(b, [(sx * 25.6, y, -84) for y in (-52, 0, 48)], (sx, 0, 0), 5.0)
        bolts(b, [(sx * 24.8, y, 68) for y in (-30, 50)], (sx, 0, 0), 4.6)
    seam(b, [(-29, -90, 65.4), (29, -90, 65.4)], (0, -0.1, 0.99))
    louvre(b, (0, 10, 88.6), (0, 0.12, 0.99), X, 4, 9.0, 22, 3.4)
    # Ahead of the fan, where it is seen; a short reach, or the paint lands on the ring inside the fan too.
    finishes.mark(finishes.stencil("W3"), (57.4, -76, 27), (0, 1, 0), (1, 0, 0.17), 31, 17, (0.62, 0.61, 0.56), reach=4)
    finishes.mark(finishes.stencil("W3"), (-57.4, -76, 27), (0, -1, 0), (-1, 0, 0.17), 31, 17, (0.62, 0.61, 0.56), reach=4)
    finishes.mark(finishes.stripes(84, 14, 5), (0, 128, 48), X, (0, 0.45, 0.89), 84, 14, (0.56, 0.15, 0.022), reach=16)

    t = d.new("Telegraph", pivot=(0, -172, -2), emissive="DroneSensor")
    t.add(turned([(0, 13), (3.2, 12), (5.0, 8), (5.6, 3)], (0, -172.6, -2), (0, -1, 0), 18), "light", 0)

    # A ducted fan: lip, barrel, three stators, the motor. The rotor is its own part.
    c = Vector((-140, 12, 6))
    fan = d.new("FanR", pivot=(-70, 12, 6), cage=2.0)
    fan.add(ring([(-22, 72), (-20, 76), (6, 79.5), (22, 80), (29, 77.5), (31, 74), (28, 70.5), (14, 69), (-14, 69.5)], c, Z, 32), "armour", 0)
    fan.add(turned([(-18, 9), (-14, 15), (6, 15), (9, 13)], c, Z, 16), "cast", 0)
    for i in range(3):
        q = math.radians(90 + 120 * i)
        r = Vector((math.cos(q), math.sin(q), 0))
        fan.add(beam(c + r * 12 - Z * 11, c + r * 70 - Z * 11, 4.0, 13, 4.0, 10, Z.cross(r)), "cast", 0)
    fan.add(box(c.x + 58, c.x + 74, -10, 34, -8, 20), "cast", 1.6)
    q = [math.radians(a) for a in range(30, 360, 60)]
    for a in q:
        r = Vector((math.cos(a), math.sin(a), 0))
        if r.x > 0.8:
            continue
        o = bolt(5.6)
        fan.lay(core.place(o, c + r * 79.6 + Z * 9, r), "steel")
    finishes.mark(finishes.stripes(60, 26, 4), c + Vector((-78, 0, 12)), Y, (-1, 0, 0.05), 60, 26, (0.56, 0.15, 0.022), reach=16)
    rot = d.new("RotorR", pivot=c + Z * 10, cage=1.4)
    rot.add(turned([(9.5, 13), (17, 13), (22, 9), (24, 4)], c, Z, 14), "steel", 0)
    for i in range(5):
        q = math.radians(72 * i + 11)
        r = Vector((math.cos(q), math.sin(q), 0))
        s = Z.cross(r)
        secs = []
        for t_, chord, pitch in ((10, 17, 36), (30, 20, 25), (50, 18, 17), (66.5, 12, 12)):
            a = math.radians(pitch)
            u = s * math.cos(a) + Z * math.sin(a)
            v = -s * math.sin(a) + Z * math.cos(a)
            o = c + r * t_ + Z * 13
            secs.append([o + u * (chord * 0.55), o + v * 1.1 + u * (chord * 0.1), o - u * (chord * 0.45), o - v * 0.7 + u * (chord * 0.1)])
        verts = [tuple(p) for sec in secs for p in sec]
        faces = [tuple(4 * j + m for m in (k, (k + 1) % 4)) + tuple(4 * (j + 1) + m for m in ((k + 1) % 4, k)) for j in range(3) for k in range(4)]
        faces += [(3, 2, 1, 0), (12, 13, 14, 15)]
        o = core.from_pydata("blade", verts, faces)
        bm = bmesh.new()
        bm.from_mesh(o.data)
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        bm.to_mesh(o.data)
        bm.free()
        rot.add(o, "polymer", 0)
    half = Matrix.Translation((0, 24, 12)) @ Matrix.Rotation(math.pi, 4, "Z") @ Matrix.Translation((0, 0, -12))
    d.new("FanL", pivot=half @ Vector((-70, 12, 6)), copy_of="FanR", turn=half)
    d.new("RotorL", pivot=half @ (c + Z * 10), copy_of="RotorR", turn=half)
    d.points["Muzzle"] = (0, -196, -90)
    return d


# ----------------------------------------------------------------------------- Breacher

def breacher():
    d = Design("Breacher", 2048, 13000, -750.0)

    # Hips: a cast yoke with a painted skid plate.
    p = d.new("Pelvis", pivot=(0, 10, -20), cage=3.0)
    p.add(hull("yoke", [(-86, 34), (-96, -10), (-60, -72), (76, -76), (112, -20), (104, 40)], mirror([(74, -80), (112, -40), (112, 26), (92, 44)]), None), "cast", 3.0)
    p.add(slab([(-86, -40), (86, -40), (104, 6), (84, 34), (-84, 34), (-104, 6)], 12, (0, -104, -14), (0, -0.96, -0.28)), "armour", 3.0)
    p.add(turned([(-8, 78), (0, 84), (34, 84), (44, 74)], (0, 10, 28), Z, 28), "steel", 0)
    for sx in (-1, 1):
        p.add(turned([(0, 60), (6, 68), (24, 68), (30, 60)], (sx * 88, 10, -26), (sx, 0, 0), 24), "cast", 0)
    bolts(p, [(sx * x, -108 - z * 0.29, -14 + z) for sx in (-1, 1) for x, z in ((78, -26), (88, 6), (70, 24))], (0, -0.96, -0.28), 11)

    # Trunk: dark casting, painted slabs bolted over it with real gaps between them.
    b = d.new("Body", pivot=(0, 10, 72), cage=3.2)
    b.add(hull("trunk", [(-120, 74), (-168, 190), (-176, 430), (-120, 604), (120, 610), (168, 520), (172, 180), (120, 74)],
               mirror([(150, 72), (214, 190), (222, 470), (168, 612)]), None), "cast", 4.0)
    for sx in (-1, 1):
        b.add(slab([(-126, -108), (110, -108), (132, -70), (132, 92), (96, 128), (-104, 128), (-132, 92), (-132, -84)], 17, (sx * 229, -4, 352), (sx, 0, 0.028)), "armour", 3.2)
        b.add(slab([(-104, -34), (104, -34), (84, 36), (-84, 36)], 14, (sx * 197, 0, 150), (sx, 0, -0.50)), "armour", 3.0)
        # Shoulder trunnions the arms hang from.
        b.add(turned([(0, 60), (8, 68), (34, 68), (44, 58)], (sx * 214, -10, 512), (sx, 0, 0), 24), "cast", 0)
        # Exhausts behind the shoulders.
        b.add(rod((sx * 150, 146, 560), (sx * 160, 166, 700), 25, 14, 23), "steel", 0)
        b.add(ring([(0, 17), (0, 29), (26, 29), (30, 26), (30, 17)], (sx * 159, 164, 676), (0.07 * sx, 0.14, 1), 16), "cast", 0)
        b.add(turned([(0, 17.4), (2, 17.4)], (sx * 160.5, 167, 697), (0.07 * sx, 0.14, 1), 12), "void", 0)
    b.add(slab([(-150, -78), (150, -78), (128, 86), (-128, 86)], 16, (0, 24, 617), Z, up=(0, 1, 0)), "armour", 3.0)
    b.add(turned([(-10, 74), (0, 80), (16, 80), (22, 72)], (0, -44, 616), Z, 26), "steel", 0)
    # The back: a frame round the bay the power cell sits in, four guard bars across it.
    frame = hull("frame", None, mirror([(118, 196), (142, 222), (142, 478), (118, 504)]), None)
    frame = core.intersect("frame", [frame, core.prism("_d", [(158, 0), (206, 0), (206, 800), (158, 800)], -400, 400, "x")])
    frame = core.boolean(frame, [core.prism("_h", mirror([(84, 226), (104, 246), (104, 454), (84, 474)]), 100, 300, "y")])
    b.add(core.clean(frame, 0.3, 0.02), "armour", 3.0)
    b.add(turned([(0, 64), (12, 64), (20, 56)], (0, 190, 226), Z, 24), "cast", 0)
    b.add(turned([(0, 64), (12, 64), (20, 56)], (0, 190, 474), (0, 0, -1), 24), "cast", 0)
    for z in (292, 350, 408):
        b.add(ring([(-7, 40), (-7, 58), (7, 58), (7, 40)], (0, 190, z), Z, 24), "cast", 0)
    for sx in (-1, 1):
        b.add(tube([(sx * 34, 204, 212), (sx * 34, 262, 238), (sx * 34, 262, 462), (sx * 34, 204, 488)], 8.5, 8, up=X), "steel", 0)
        b.add(tube(arc3((sx * 128, 176, 520), (sx * 70, 196, 484), (0, 44, 26)), 10, 8), "rubber", 0)
        b.add(tube(arc3((sx * 110, 170, 176), (sx * 60, 196, 214), (0, 46, -20)), 10, 8), "rubber", 0)

    for sx in (-1, 1):
        n = Vector((sx, 0, 0.028)).normalized()
        c = Vector((sx * 229.4, -4, 352))
        r = Vector((0, sx, 0))
        bolts(b, [c + r * y + Z * z for y, z in ((-112, -88), (-116, 0), (-112, 86), (112, -74), (116, 8), (92, 108), (-84, 108))], n, 13)
        louvre(b, c + r * 44 + Z * 26, n, (0, 0, 1), 6, 15, 74, 6.5)
        seam(b, [c + r * -70 + Z * -106, c + r * -70 + Z * 126], n, 4.2, 2.0)
        bolts(b, [(sx * x, 206, z) for x, z in ((126, 234), (130, 350), (126, 466))], Y, 11)
    bolts(b, [(sx * x, y, 617) for sx in (-1, 1) for x, y in ((128, -36), (108, 88))], Z, 12)
    louvre(b, (0, 84, 617), Z, X, 3, 13, 120, 6)
    finishes.mark(finishes.stencil("B2"), (-231, 62, 300), (0, -1, 0), (-1, 0, 0.03), 84, 56, (0.62, 0.61, 0.56), reach=14)
    finishes.mark(finishes.stencil("B2"), (231, 62, 300), (0, 1, 0), (1, 0, 0.03), 84, 56, (0.62, 0.61, 0.56), reach=14)

    w = d.new("WeakPoint", pivot=(0, 190, 350), emissive="DroneCore")
    w.add(turned([(0, 47), (4, 51), (208, 51), (212, 47)], (0, 190, 244), Z, 24), "light", 0)

    # Front armour: two thick slabs meeting at the visor slot, hung on the trunk (it can come off).
    f = d.new("Armour", pivot=(0, -180, 340), cage=3.2)
    n_up, n_lo = Vector((0, -0.94, 0.34)).normalized(), Vector((0, -0.955, -0.30)).normalized()
    f.add(slab([(-262, -92), (262, -92), (286, -40), (236, 116), (150, 142), (-150, 142), (-236, 116), (-286, -40)], 34, (0, -214, 470), n_up), "armour", 5.0)
    f.add(slab([(-196, -116), (196, -116), (262, 40), (246, 78), (-246, 78), (-262, 40)], 34, (0, -224, 236), n_lo), "armour", 5.0)
    f.add(box(-236, 236, -236, -196, 306, 380), "cast", 3.0)
    f.add(slab([(-30, -92), (30, -92), (22, 120), (-22, 120)], 9, Vector((0, -214, 470)) + n_up * 9, n_up), "armour", 2.6)
    for sx in (-1, 1):
        f.add(box(sx * 120, sx * 156, -214, -160, 250, 300), "cast", 0)
        f.add(box(sx * 120, sx * 156, -206, -120, 470, 520), "cast", 0)
        # Tow eyes at the foot of the plate.
        f.add(ring([(-9, 13), (-9, 25), (9, 25), (9, 13)], (sx * 118, -224, 142), (1, 0, 0), 14), "steel", 0)
    up_ax = Vector((0, 0, 1))
    up_u = (up_ax - n_up * up_ax.dot(n_up)).normalized()
    lo_u = (up_ax - n_lo * up_ax.dot(n_lo)).normalized()
    bolts(f, [Vector((0, -214, 470)) + X * x + up_u * z for x, z in ((-248, -62), (-262, -30), (-222, 92), (248, -62), (262, -30), (222, 92), (-140, 122), (140, 122))], n_up, 17)
    bolts(f, [Vector((0, -224, 236)) + X * x + lo_u * z for x, z in ((-232, 44), (232, 44), (-186, -92), (186, -92), (-60, -96), (60, -96))], n_lo, 17)
    for sx in (-1, 1):
        seam(f, [Vector((sx * 170, -214, 470)) + up_u * -90, Vector((sx * 150, -214, 470)) + up_u * 138], n_up, 4.4, 2.2)
    finishes.mark(finishes.stripes(380, 44, 11), Vector((0, -224, 236)) + lo_u * -86, X, n_lo, 380, 44, (0.56, 0.15, 0.022), reach=20)
    finishes.mark(finishes.stencil("02"), Vector((-206, -214, 470)) + up_u * 26, X, n_up, 70, 60, (0.62, 0.61, 0.56), reach=20)

    t = d.new("Telegraph", pivot=(0, -237, 343), emissive="DroneSensor")
    t.add(hull("visor", [(-240.5, 335), (-240.5, 351), (-234, 353), (-234, 333)], mirror([(128, 300), (136, 343), (128, 390)]), None), "light", 0)

    # Head: a low armoured camera turret.
    h = d.new("Head", pivot=(0, -44, 636), cage=2.6)
    h.add(hull("skull", [(-142, 664), (-148, 696), (-112, 742), (30, 748), (58, 716), (52, 640), (-112, 638)], mirror([(76, 636), (102, 668), (98, 720), (64, 750)]), None), "armour", 3.4)
    h.add(hull("face", [(-156, 668), (-156, 704), (-120, 712), (-100, 712), (-100, 652), (-140, 652)], mirror([(62, 650), (72, 660), (72, 704), (62, 714)]), None), "cast", 2.4)
    for x, r in ((-34, 21), (28, 14)):
        h.add(ring([(0, r - 4), (0, r + 3), (12, r + 3), (14, r + 1), (14, r - 4)], (x, -154, 682), (0, -1, 0), 18), "steel", 0)
        h.add(turned([(0, r - 3.4), (6, r - 3.4), (9, r * 0.45)], (x, -155, 682), (0, -1, 0), 16), "glass", 0)
    h.add(slab([(-86, -20), (86, -20), (70, 22), (-70, 22)], 9, (0, -146, 727), (0, -0.72, 0.70)), "armour", 2.4)
    for sx in (-1, 1):
        h.add(box(sx * 98, sx * 116, -56, 26, 668, 712), "cast", 2.4)
        bolts(h, [(sx * 116.2, y, 690) for y in (-42, 12)], (sx, 0, 0), 8)
    h.add(rod((78, 30, 740), (86, 44, 856), 2.6, 6, 1.8), "polymer", 0)
    h.add(turned([(0, 8), (12, 8), (16, 5)], (78, 30, 738), (0.05, 0.1, 1), 10), "cast", 0)
    louvre(h, (0, 0, 748.6), Z, X, 3, 12, 70, 5)

    # Right arm: a breaching ram. The housing swings from the shoulder; the head runs out along -y.
    sh = (-300.0, -10.0, 512.0)
    a = d.new("ArmR", pivot=sh, cage=3.0)
    a.add(turned([(-42, 58), (-34, 66), (34, 66), (42, 58)], sh, X, 24), "cast", 0)
    a.add(beam((-306, -6, 500), (-338, 26, 330), 58, 92, 50, 76, X), "cast", 3.0)
    a.add(slab([(-58, -86), (58, -86), (74, -20), (64, 74), (30, 92), (-30, 92), (-64, 74), (-74, -20)], 16, (-352, 4, 476), (-0.98, 0, 0.16)), "armour", 3.2)
    ax = Vector((-356, 0, 286))
    a.add(ring([(-168, 40), (-168, 74), (-156, 84), (150, 84), (164, 74), (164, 40)], ax, Y, 28), "armour", 0)
    a.add(turned([(0, 68), (22, 68), (32, 56)], ax + Y * 158, Y, 22), "cast", 0)
    a.add(turned([(-1, 40.5), (1, 40.5)], ax - Y * 166, Y, 18), "void", 0)
    for y in (-124, 108):
        a.add(ring([(-15, 80), (-15, 92), (15, 92), (15, 80)], ax + Y * y, Y, 28), "cast", 0)
    for sx in (-1, 1):
        a.add(tube(arc3((ax.x + sx * 26, 176, 300), (-306 + sx * 22, 60, 470), (0, 74, 30)), 9, 7, up=X), "rubber", 0)
    c = Vector((-352.4, 4, 476))
    bolts(a, [c + Y * -y + Z * z for y, z in ((-52, -66), (52, -66), (-58, 10), (58, 10), (-40, 72), (40, 72))], (-0.98, 0, 0.16), 12)
    for q in range(0, 360, 60):
        r = Vector((math.cos(math.radians(q + 30)), 0, math.sin(math.radians(q + 30))))
        for y in (-124, 108):
            o = bolt(9.0)
            a.lay(core.place(o, ax + Y * y + r * 91.6, r), "steel")
    finishes.mark(finishes.stripes(170, 60, 5), ax + Vector((-84, 0, -4)), Y, (-1, 0, 0), 170, 74, (0.56, 0.15, 0.022), reach=40)
    m = d.new("RamHead", pivot=ax - Y * 160, cage=2.6)
    m.add(turned([(0, 33), (345, 33)], ax - Y * 200, Y, 20), "chrome", 0)      # long enough to stay in the housing at full reach
    m.add(ring([(0, 12), (0, 50), (18, 64), (30, 64), (40, 44), (40, 12)], ax - Y * 176, (0, -1, 0), 20), "cast", 0)
    m.add(turned([(0, 62), (12, 76), (66, 76), (84, 62), (90, 42)], ax - Y * 210, (0, -1, 0), 6), "steel", 3.4)
    m.add(turned([(0, 19), (11, 16)], ax - Y * 299, (0, -1, 0), 14), "steel", 0)

    # Left arm: a shield on a forearm.
    sh = (300.0, -10.0, 512.0)
    a = d.new("ArmL", pivot=sh, cage=3.0)
    a.add(turned([(-42, 58), (-34, 66), (34, 66), (42, 58)], sh, X, 24), "cast", 0)
    a.add(beam((306, -6, 500), (336, 34, 330), 58, 92, 48, 72, X), "cast", 3.0)
    a.add(slab([(-58, -86), (58, -86), (74, -20), (64, 74), (30, 92), (-30, 92), (-64, 74), (-74, -20)], 16, (352, 4, 476), (0.98, 0, 0.16)), "armour", 3.2)
    a.add(turned([(-38, 40), (-32, 47), (32, 47), (38, 40)], (337, 36, 322), X, 20), "cast", 0)
    a.add(beam((337, 30, 318), (344, -168, 262), 50, 62, 42, 50, X), "cast", 2.6)
    n_s = Vector((0.30, -0.95, 0.05)).normalized()
    c = Vector((334, -214, 282))
    a.add(slab([(-104, -212), (70, -212), (112, -160), (112, 128), (62, 190), (-84, 190), (-122, 146), (-122, -176)], 22, c, n_s), "armour", 4.0)
    a.add(slab([(-52, -30), (52, -30), (52, 30), (-52, 30)], 16, c - n_s * 22, n_s), "cast", 0)
    r_s = Vector((0, 0, 1)).cross(n_s).normalized()
    u_s = n_s.cross(r_s)
    a.add(core.transform(tube([(-84, 0, 6), (-84, 0, 22), (-84, 60, 22), (-84, 60, 6)], 5, 7, up=(1, 0, 0)),
                         Matrix.Translation(c) @ Matrix((r_s, u_s, n_s)).transposed().to_4x4()), "steel", 0)
    bolts(a, [c + r_s * x + u_s * z for x, z in ((-104, -160), (-104, 0), (-104, 132), (94, -146), (94, 0), (94, 116), (-60, -196), (40, -196), (-60, 174), (44, 174))], n_s, 14)
    bolts(a, [Vector((352.4, 4, 476)) + Y * y + Z * z for y, z in ((-52, -66), (52, -66), (-58, 10), (58, 10), (-40, 72), (40, 72))], (0.98, 0, 0.16), 12)
    seam(a, [c + r_s * -118 + u_s * 92, c + r_s * 108 + u_s * 92], n_s, 4.2, 2.0)
    finishes.mark(finishes.stripes(190, 40, 6), c + u_s * -170, r_s, n_s, 206, 42, (0.56, 0.15, 0.022), reach=12)
    finishes.mark(finishes.stencil("02"), c + u_s * 20 + r_s * 24, r_s, n_s, 118, 100, (0.62, 0.61, 0.56), reach=12)

    # One leg (symmetric across x): thigh back and down to the hock, shank forward to the ankle.
    H, K, A = Vector((-166, 10, -26)), Vector((-166, 134, -322)), Vector((-166, -30, -632))
    th = d.new("LegR_Upper", pivot=H, cage=3.0)
    dn = (K - H).normalized()
    fr = X.cross(dn) * -1.0                                  # forward of the bone, in the leg's plane
    fr = fr if fr.y < 0 else -fr
    th.add(turned([(-56, 62), (-46, 72), (46, 72), (56, 62)], H, X, 26), "cast", 0)
    th.add(beam(H + dn * 10, K - dn * 6, 100, 132, 80, 102, X), "cast", 4.0)
    th.add(slab([(-46, -122), (46, -122), (66, -64), (66, 74), (44, 108), (-44, 108), (-66, 74), (-66, -64)], 18, H.lerp(K, 0.50) + fr * 76, fr, up=-dn), "armour", 3.6)
    th.add(turned([(-52, 50), (-43, 59), (43, 59), (52, 50)], K, X, 24), "cast", 0)
    th.add(turned([(-60, 28), (-55, 33), (55, 33), (60, 28)], K, X, 18), "steel", 0)
    for sx in (-1, 1):
        th.add(slab([(-60, -52), (54, -46), (62, 14), (32, 54), (-42, 54), (-66, 8)], 13, H.lerp(K, 0.44) + X * sx * 57, X * sx, up=-dn), "armour", 2.8)
        bolts(th, [H.lerp(K, 0.44) + X * sx * 57.4 + dn * z + fr * y for y, z in ((-34, -34), (34, -34), (-34, 32), (36, 28))], X * sx, 11)
    bolts(th, [H.lerp(K, 0.50) + fr * 76.4 + X * x + dn * z for x, z in ((-48, -62), (48, -62), (-48, 50), (48, 50))], fr, 12)
    sk = d.new("LegR_Lower", pivot=K, cage=3.0)
    dn = (A - K).normalized()
    fr = Vector((0, dn.z, -dn.y))
    fr = fr if fr.y < 0 else -fr
    sk.add(beam(K - dn * 10, A - dn * 4, 76, 106, 66, 76, X), "cast", 3.6)
    sk.add(slab([(-42, -102), (42, -102), (58, -52), (62, 84), (38, 124), (-38, 124), (-62, 84), (-58, -52)], 18, K.lerp(A, 0.48) + fr * 63, fr, up=-dn), "armour", 3.6)
    sk.add(rod(K + dn * 44 - fr * 64, K + dn * 190 - fr * 58, 20, 16), "cast", 0)
    sk.add(rod(K + dn * 186 - fr * 58, A - dn * 26 - fr * 40, 11.5, 14), "chrome", 0)
    sk.add(turned([(-47, 40), (-40, 47), (40, 47), (47, 40)], A, X, 22), "cast", 0)
    sk.add(turned([(-55, 21), (-51, 25), (51, 25), (55, 21)], A, X, 16), "steel", 0)
    bolts(sk, [K.lerp(A, 0.48) + fr * 63.4 + X * x + dn * z for x, z in ((-46, -66), (46, -66), (-42, 46), (42, 46))], fr, 12)
    finishes.mark(finishes.stripes(116, 36, 5), K.lerp(A, 0.48) + fr * 63 + dn * 78, X, fr, 116, 36, (0.56, 0.15, 0.022), reach=12)
    ft = d.new("LegR_Foot", pivot=A, cage=3.0)
    ft.add(hull("ankle", [(-60, -676), (-44, -622), (4, -606), (44, -640), (70, -690), (70, -712), (-60, -712)], [(-218, -720), (-114, -720), (-114, -640), (-136, -600), (-196, -600), (-218, -640)], None), "cast", 3.0)
    for x0, x1, x2, x3 in ((-268, -172, -254, -178), (-160, -64, -154, -78)):
        ft.add(hull("toe", [(-196, -738), (-190, -712), (-120, -682), (-10, -676), (30, -700), (30, -738)], None, [(x2, -200), (x3, -200), (x1, -150), (x1, 36), (x0, 36), (x0, -150)]), "armour", 3.0)
        ft.add(hull("sole", [(-190, -750), (-198, -742), (-196, -734), (28, -734), (28, -750)], None, [(x2 + 3, -210), (x3 - 3, -210), (x1 - 3, -150), (x1 - 3, 40), (x0 + 3, 40), (x0 + 3, -150)]), "rubber", 1.6)
    ft.add(hull("heel", [(40, -738), (40, -690), (74, -684), (118, -716), (118, -738)], [(-214, -760), (-214, -600), (-118, -600), (-118, -760)], None), "armour", 3.0)
    ft.add(hull("heel_sole", [(42, -750), (42, -734), (122, -734), (120, -750)], [(-211, -760), (-211, -600), (-121, -600), (-121, -760)], None), "rubber", 1.6)
    for x in (-222, -110):
        bolts(ft, [(x, y, -690 + (y + 120) * 0.05) for y in (-96, -40)], (0, -0.12, 0.99), 10)
    over = Matrix.Translation((332, 0, 0))
    for q in ("Upper", "Lower", "Foot"):
        src = d.part("LegR_" + q)
        d.new("LegL_" + q, pivot=over @ Vector(src.pivot), copy_of=src.name, turn=over)
    d.points["SoleR"] = (-166, -30, -750)
    d.points["SoleL"] = (166, -30, -750)
    return d


# ----------------------------------------------------------------------------- the plate a player loses

def plates():
    """A player's chest plate, broken by one round: a painted skin over ceramic on a woven back, each layer
    torn along its own line. The pieces stand a little apart, as they are a moment after the hit; the
    origin is the middle of the whole plate, 26 x 30 cm. ImpactFx.Down throws them."""
    d = Design("Plates", 1024, 5000, None)
    d.home, d.reach = "Fx", 260.0
    outline = [(-130, -112), (-96, -150), (96, -150), (130, -112), (130, 84), (74, 150), (34, 150), (24, 138), (-24, 138), (-34, 150), (-74, 150), (-130, 84)]
    raised = [(-54, -92), (-40, -108), (40, -108), (54, -92), (54, 84), (38, 102), (-38, 102), (-54, 84)]
    hub, degrees = (14.0, 22.0), (24, 82, 143, 196, 262, 318)

    def front(x):
        """The plate's face: flat in the middle, its sides folded back round the ribs."""
        return 4.0 + max(0.0, abs(x) - 66.0) * 0.62

    def layer(d0, d1):
        xs = (-140, -66, 66, 140)
        return [(x, front(x) + d0) for x in xs] + [(x, front(x) + d1) for x in reversed(xs)]

    def crack(k, shift, seed):
        """The k-th crack from the hole outwards, moved shift mm to its left; every layer (seed) breaks a little differently."""
        a, main, own = math.radians(degrees[k % 6]), random.Random(100 + k % 6), random.Random(1000 * seed + k % 6)
        r, side, pts = 10.0 + main.uniform(0, 7), 0.0, []
        while r < 420:
            side = side * 0.55 + main.uniform(-8.5, 8.5)
            s = side + shift + own.uniform(-1.8, 1.8)
            pts.append((hub[0] + math.cos(a) * r - math.sin(a) * s, hub[1] + math.sin(a) * r + math.cos(a) * s))
            r += main.uniform(13, 30)
        return pts

    def cut(shape_xz, k, d0, d1, gap, seed):
        wedge = crack(k, gap, seed) + crack(k + 1, -gap, seed)[::-1]
        o = core.intersect("piece", [core.prism("o", shape_xz, -60, 90, "y"), core.prism("w", wedge, -70, 100, "y"), core.prism("l", layer(d0, d1), -400, 400, "z")])
        return core.clean(o, dissolve_deg=0.3, merge=0.05)

    for k in range(6):
        a = math.radians((degrees[k] + degrees[(k + 1) % 6] + (360 if k == 5 else 0)) / 2)
        apart = Matrix.Translation(Vector((math.cos(a), -0.15, math.sin(a))) * 46)
        # Each layer is let into the one it lies on, so nothing between them is left to texture.
        skin, tile = cut(outline, k, 0.0, 3.4, 2.4, 1), cut(outline, k, 3.0, 9.6, -0.4, 2)
        back, panel = cut(outline, k, 9.2, 11.8, 4.6, 3), cut(raised, k, -3.2, 0.4, 3.4, 4)
        core.boolean(tile, [skin], keep=True)
        core.boolean(tile, [back], keep=True)
        if len(panel.data.polygons):
            core.boolean(skin, [panel], keep=True)
        layers = [(skin, "graphite", 0.9), (tile, "ceramic", 0.7), (back, "polymer", 0.0), (panel, "graphite", 1.0)]
        body = skin
        mid = sum((v.co for v in body.data.vertices), Vector()) / len(body.data.vertices)
        p = d.new("Piece%d" % k, pivot=apart @ mid, cage=3.0)
        for o, fin, bev in layers:
            if len(o.data.polygons):
                p.add(core.transform(o, apart), fin, bev)
        # What the wedge holds: bolts round the rim, two latches, two buckles.
        lo, hi = degrees[k], degrees[(k + 1) % 6] + (360 if k == 5 else 0)

        def mine(x, z, margin=5.0):
            t = math.degrees(math.atan2(z - hub[1], x - hub[0])) % 360
            return any(lo + margin < t + turn < hi - margin for turn in (0, 360))
        for x, z in ((-116, 72), (116, 72), (-62, 136), (62, 136), (-118, -100), (118, -100), (-86, -138), (86, -138), (-118, -14), (118, -14)):
            if mine(x, z):
                n = Vector((math.copysign(0.62, x), -1, 0)) if abs(x) > 66 else -Y
                p.lay(core.transform(core.place(bolt(6.2), Vector((x, front(x), z)), n.normalized(), x_hint=(0.1, 0.2, 1)), apart), "steel")
        for x, z in ((-42, -88), (42, -88), (-42, 80), (42, 80)):
            if mine(x, z):
                p.lay(core.transform(core.place(bolt(5.0), Vector((x, front(x) - 3.2, z)), -Y, x_hint=(0.1, 0.2, 1)), apart), "steel")
        for x in (-92, 92):
            n = Vector((math.copysign(0.62, x), -1, 0)).normalized()     # the folded side's face
            if mine(x, 108):                                             # quick-release tab
                at = Vector((x, front(x), 106)) + n * 2.0
                p.add(core.transform(slab([(-10, -13), (10, -13), (10, 7), (6, 13), (-6, 13), (-10, 7)], 11.0, at + n * 0.6, n), apart), "orange", 1.2)
                p.lay(core.transform(slab([(-6, -2), (6, -2), (6, 1), (-6, 1)], 1.0, at + n * 0.9 - Z * 4, n), apart), "void")
            if mine(x, -64):                                             # strap buckle, and what is left of the strap
                at = Vector((x, front(x), -58)) + n * 2.6
                p.add(core.transform(slab([(-20, -15), (-17, -18), (17, -18), (20, -15), (20, 15), (17, 18), (-17, 18), (-20, 15)], 6.0, at, n), apart), "polymer", 1.3)
                for z in (-8.5, 8.5):
                    p.lay(core.transform(slab([(-15, -3), (15, -3), (15, 3), (-15, 3)], 1.2, at + n * 3.0 + Z * z, n), apart), "void")
                hang = (n + Z * 0.16).normalized()
                p.add(core.transform(slab([(-15, 8), (15, 8), (14.5, -30), (10, -37), (7, -31), (1, -42), (-4, -33), (-9, -39), (-15.5, -34)], 2.2, at + n * 4.6 - Z * 14, hang), apart), "rubber", 0.6)
        if mine(-22, 62):
            finishes.mark(finishes.stencil("02"), tuple(apart @ Vector((-24, front(0) - 3.2, 66))), X, -Y, 38, 24, (0.62, 0.61, 0.56), reach=6)
    return d


BUILD = {"Skitter": skitter, "Warden": warden, "Breacher": breacher, "Plates": plates}


def make(name):
    d = BUILD[name]()
    core.remove(list(_bolts.values()))
    _bolts.clear()
    return d

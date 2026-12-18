"""
FPHands: first-person gloved tactical hands with forearm sleeves, built in Blender from code (backlog item 9,
part A). Original design: no manufacturer names, marks or logos (DECISIONS 41).

    python -I build_hands.py <repo root> [--stage geo|full] [--size 2048] [--samples 16] [--subdiv 3]
        [--out-root <dir>] [--no-render] [--review-samples 64] [--save-blend]

geo   builds the anatomy, the low (game) and high (bake) meshes, the armature and skin weights and the UVs,
      prints triangle counts and texel density and renders clay views plus two deformation tests (a fist
      and a pistol grip) into <out-root>/geo/hands_*.jpg.
full  geo, then bakes the maps from the high, composes base colour, normal and MetallicSmoothness (occlusion
      in green, DECISIONS 75), exports Assets/Roomfire/Art/Hands/FPHands.fbx + PNGs and renders the review
      turntables into docs/art/turntables/hands_*.jpg.

Shape. The glove surface is a signed distance field in millimetres (hand frame, below): round cones for
the phalanges and the thumb, a tapered rounded slab for the palm with the transverse arch, ellipsoids for
the thenar and hypothenar eminences, the distal palm pad and the finger pads, an elliptical tube for the
wrist and the cuff, and a raised knuckle guard that is the glove surface offset by 2.6 mm over the
metacarpal heads. Sizes are an adult (50th to 75th percentile male) hand plus a glove: breadth across
the knuckles 86 mm, middle finger 79 mm from the palmar crease to the tip, wrist 66 x 43 mm in the glove.

Low poly. A quad cage lofted from rings: one 36-vertex loft from the cuff to the knuckles, a 12-vertex tube
per finger and for the thumb, a 24-vertex loft for the sleeve, a strap band and its tab. Each finger's
base ring is four top and four bottom vertices of the knuckle ring plus two web vertices, so the cage is
manifold where the fingers leave the palm; the thumb's base ring is a 2 x 4 hole in the palm's side. Every
finger and thumb joint has three loops (before, on and after the joint) and the wrist has four, for clean
bends. Every cage vertex is moved onto the field along its guide normal, so the low is the true surface.

High poly. The cage subdivided (Catmull-Clark, --subdiv levels) and moved onto the same field, then
displaced by the glove's construction: segmented knuckle guard, padded proximal-phalanx panels, side
seams (fourchettes) on every finger, tip caps, palm and thumb-saddle reinforcements, flex creases at the
joints, the cuff seam and hem, the strap's border and the sleeve's folds and underside seam. Stitches,
weave, leather grain, wear and grime are composed per texel from fields baked off the high (region, seam
distance, position), so they stay sharp at 2048.

Frames. Hand frame (one hand, millimetres): origin on the wrist joint, +y along the middle finger, +z out
of the back of the hand, +x towards the thumb. It is the working frame of the weapons (weapon_from_mesh,
build_corvin_ar7: y forward, z up, Unity = (-x, z, y)), so the right hand is built as it is and the left
is its mirror in x. The FBX is written with y negated, as the weapons are (DECISIONS 43).

Bones (per side, suffix _R or _L): forearm, wrist, palm, thumb_01..03, index_01..03, middle_01..03,
ring_01..03, pinky_01..03 (01 the proximal: metacarpal for the thumb, proximal phalanx for the fingers).
Parents: forearm (root) > wrist > palm > fingers and thumb_01; each _02 under its _01, _03 under _02.
"""
import functools
import json
import math
import os
import sys
import time

import bpy
import bmesh  # noqa: E402
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

print = functools.partial(print, flush=True)
T0 = time.time()
HERE = os.path.dirname(os.path.abspath(__file__))
args = sys.argv[1:]


def opt(flag, default):
    return args[args.index(flag) + 1] if flag in args else default


ROOT = os.path.abspath(args[0]) if args and not args[0].startswith("--") else os.getcwd()
STAGE = opt("--stage", "full")
SIZE = int(opt("--size", 2048))
SAMPLES = int(opt("--samples", 16))
SUBDIV = int(opt("--subdiv", 3))
OUT_ROOT = os.path.abspath(opt("--out-root", ROOT))
RENDER = "--no-render" not in args
REVIEW_SAMPLES = int(opt("--review-samples", 64))
NAME = "FPHands"
TAG = "[%s]" % NAME
OUT_DIR = os.path.join(OUT_ROOT, "Assets", "Roomfire", "Art", "Hands")
REVIEW_DIR = os.path.join(OUT_ROOT, "docs", "art", "turntables")
GEO_DIR = os.path.join(OUT_ROOT, "geo")
for d in (OUT_DIR, REVIEW_DIR, GEO_DIR):
    os.makedirs(d, exist_ok=True)


def log(*a):
    print(TAG, "%6.0fs" % (time.time() - T0), *a)


# ============================================================================= anatomy (millimetres, hand frame)

FINGERS = ["index", "middle", "ring", "pinky"]
# Metacarpophalangeal joint centres, rest splay (degrees, + towards the thumb), glove width and
# phalanx lengths (joint to joint; the last is the distal joint to the tip).
MCP = {"index": (27.0, 95.0, 0.0), "middle": (7.0, 98.0, 0.5), "ring": (-13.0, 94.0, 0.0), "pinky": (-32.0, 85.0, -1.5)}
SPLAY = {"index": 9.0, "middle": 1.5, "ring": -7.5, "pinky": -16.0}
WIDTH = {"index": 20.5, "middle": 21.0, "ring": 19.5, "pinky": 17.5}
LENGTHS = {"index": (41.0, 24.5, 22.0), "middle": (45.0, 28.0, 23.0), "ring": (42.0, 27.0, 22.5), "pinky": (33.0, 20.5, 20.5)}
REST_FLEX = 4.0                         # degrees per finger joint in the bind pose (a relaxed hand is never flat)
FLAT = 0.86                             # finger section height / width
THUMB_CMC = np.array([19.0, 17.0, -13.0])
THUMB_LEN = (44.0, 31.0, 27.0)
THUMB_R = ((13.0, 11.6), (11.6, 10.9), (10.9, 9.9))
THUMB_DIRS = [np.array(v, float) for v in ((0.74, 0.60, -0.30), (0.62, 0.76, -0.18), (0.50, 0.86, -0.12))]
THUMB_NAIL = np.array([0.80, -0.05, 0.60])
FOREARM_HEAD_Y = -250.0
WRIST_TAIL_Y = 30.0
CUFF_END = -62.0
STRAP = (-38.0, -15.0)
SLEEVE_Y = (-30.0, -262.0)


def unit(v):
    v = np.asarray(v, float)
    return v / np.linalg.norm(v)


def rot_axis(axis, deg):
    a = unit(axis)
    t = math.radians(deg)
    K = np.array([[0, -a[2], a[1]], [a[2], 0, -a[0]], [-a[1], a[0], 0]])
    return np.eye(3) + math.sin(t) * K + (1 - math.cos(t)) * K @ K


def finger_chain(f):
    """Joint points J0 (MCP), J1 (PIP), J2 (DIP), tip and the segment frames (along, lateral, dorsal)."""
    j0 = np.array(MCP[f])
    along = rot_axis((0, 0, 1), -SPLAY[f]) @ np.array([0.0, 1.0, 0.0])
    lat = unit(np.cross(along, (0, 0, 1)))                  # +x side (towards the thumb) for along = +y
    pts, frames = [j0], []
    d = along
    for i, L in enumerate(LENGTHS[f]):
        d = rot_axis(lat, -REST_FLEX) @ d
        dors = unit(np.cross(lat, d))
        frames.append((d, lat, dors))
        pts.append(pts[-1] + L * d)
    return pts, frames


def thumb_chain():
    pts, frames = [THUMB_CMC.copy()], []
    for L, d in zip(THUMB_LEN, THUMB_DIRS):
        d = unit(d)
        nail = unit(THUMB_NAIL - (THUMB_NAIL @ d) * d)
        lat = unit(np.cross(d, nail))
        frames.append((d, lat, nail))
        pts.append(pts[-1] + L * d)
    return pts, frames


CHAINS = {f: finger_chain(f) for f in FINGERS}
CHAINS["thumb"] = thumb_chain()


def chain_point(name, s):
    """Point, along, lateral and dorsal at arc length s (mm) along a finger or thumb chain."""
    pts, frames = CHAINS[name]
    lens = THUMB_LEN if name == "thumb" else LENGTHS[name]
    acc = 0.0
    for i, L in enumerate(lens):
        if s <= acc + L or i == len(lens) - 1:
            t = (s - acc)
            d, lat, dors = frames[i]
            # blend the frame across a joint (+-4 mm) so the rings turn smoothly
            if i > 0 and t < 4.0:
                w = 0.5 + 0.5 * t / 4.0
                d = unit(w * d + (1 - w) * frames[i - 1][0])
            elif i < len(lens) - 1 and L - t < 4.0:
                w = 0.5 + 0.5 * (L - t) / 4.0
                d = unit(w * d + (1 - w) * frames[i + 1][0])
            dors = unit(dors - (dors @ d) * d)
            lat = unit(np.cross(d, dors))
            return pts[i] + t * frames[i][0], d, lat, dors
        acc += L


# ============================================================================= signed distance field (mm)


def smin(a, b, k):
    h = np.clip(0.5 + 0.5 * (b - a) / k, 0.0, 1.0)
    return b * (1 - h) + a * h - k * h * (1 - h)


def sd_round_cone(p, a, b, r1, r2):
    """Inigo Quilez's round cone, vectorised over p (N, 3)."""
    ba = b - a
    l2 = ba @ ba
    rr = r1 - r2
    a2 = l2 - rr * rr
    il2 = 1.0 / l2
    pa = p - a
    y = pa @ ba
    z = y - l2
    xv = pa * l2 - np.outer(y, ba)
    x2 = np.einsum("ij,ij->i", xv, xv)
    y2 = y * y * l2
    z2 = z * z * l2
    k = np.sign(rr) * rr * rr * x2
    d_end = np.sqrt(x2 + z2) * il2 - r2
    d_start = np.sqrt(x2 + y2) * il2 - r1
    d_mid = (np.sqrt(np.maximum(x2 * a2 * il2, 0)) + y * rr) * il2 - r1
    return np.where(np.sign(z) * a2 * z2 > k, d_end, np.where(np.sign(y) * a2 * y2 < k, d_start, d_mid))


def sd_ellipsoid(p, c, r, frame=None):
    q = p - c
    if frame is not None:
        q = q @ np.array(frame).T
    k0 = np.linalg.norm(q / r, axis=1)
    k1 = np.linalg.norm(q / (r * r), axis=1)
    return k0 * (k0 - 1.0) / np.maximum(k1, 1e-9)


def interp(x, xs, ys):
    return np.interp(x, xs, ys)


def knuckle_line(x):
    return interp(x, [-46, -32, -13, 7, 27, 46], [82.0, 85.0, 94.0, 98.0, 95.0, 92.0])


def sd_palm(p):
    x, y, z = p[:, 0], p[:, 1], p[:, 2]
    cx = -2.0
    hw = interp(y, [4, 40, 75, 100], [31.0, 40.0, 43.0, 43.0])
    hz = interp(y, [4, 40, 80, 100], [16.0, 14.5, 12.0, 11.0])
    zc = -1.0 - 0.0030 * (x - cx) ** 2 + interp(y, [4, 60, 100], [0.5, 0.0, 0.5])
    r = np.minimum(hz, 10.0)
    qx = np.abs(x - cx) - (hw - r)
    qz = np.abs(z - zc) - (hz - r)
    d2 = np.sqrt(np.maximum(qx, 0) ** 2 + np.maximum(qz, 0) ** 2) + np.minimum(np.maximum(qx, qz), 0) - r
    y1 = knuckle_line(x) - 4.0
    qy = np.maximum(4.0 - y, y - y1)
    ry = 7.0
    wx, wy = d2 + ry, qy + ry
    return np.sqrt(np.maximum(wx, 0) ** 2 + np.maximum(wy, 0) ** 2) + np.minimum(np.maximum(wx, wy), 0) - ry


CUFF_TABLE = ([-64, -40, -15, 0, 14], [39.0, 37.0, 34.5, 33.0, 33.0], [27.0, 25.5, 23.0, 21.5, 21.0])


def sd_tube(p, table, y0, y1, cx=-2.0, zc=0.0):
    x, y, z = p[:, 0], p[:, 1], p[:, 2]
    rx = interp(y, table[0], table[1])
    rz = interp(y, table[0], table[2])
    q = np.sqrt(((x - cx) / rx) ** 2 + ((z - zc) / rz) ** 2)
    d = (q - 1.0) * np.minimum(rx, rz)
    return np.maximum(d, np.maximum(y - y1, y0 - y))


def sd_finger(p, f):
    pts, frames = CHAINS[f]
    w = WIDTH[f] / 2.0
    radii = [(w, 0.92 * w), (0.92 * w, 0.86 * w), (0.86 * w, 0.80 * w)]
    d = None
    for i in range(3):
        a, b = pts[i], pts[i + 1]
        along, lat, dors = frames[i]
        if i == 2:
            b = b - along * radii[2][1]
        # flatten: scale the dorsal coordinate about the segment axis
        q = p - a
        dz = q @ dors
        ps = p - np.outer(dz * (1 - 1 / FLAT), dors)
        di = sd_round_cone(ps, a, b, radii[i][0], radii[i][1]) * (0.5 + 0.5 * FLAT)
        L = np.linalg.norm(b - a)
        pad = sd_ellipsoid(p, (a + b) / 2 - dors * 0.32 * radii[i][0] + along * (0.08 * L if i == 2 else 0.0),
                           np.array([0.80 * radii[i][0], 0.43 * L, 0.55 * radii[i][0]]), frame=(lat, along, dors))
        di = smin(di, pad, 2.0)
        d = di if d is None else smin(d, di, 1.5)
    # metacarpal head under the knuckle
    head = np.linalg.norm(p - (pts[0] + np.array([0, -3.0, 3.5])), axis=1) - 0.50 * WIDTH[f]
    return smin(d, head, 3.0)


def sd_thumb(p):
    pts, frames = CHAINS["thumb"]
    d = None
    for i in range(3):
        a, b = pts[i], pts[i + 1]
        along, lat, nail = frames[i]
        if i == 2:
            b = b - along * THUMB_R[2][1]
        q = p - a
        dz = q @ nail
        ps = p - np.outer(dz * (1 - 1 / 0.9), nail)
        di = sd_round_cone(ps, a, b, *THUMB_R[i]) * 0.95
        if i > 0:
            L = np.linalg.norm(b - a)
            pad = sd_ellipsoid(p, (a + b) / 2 - nail * 0.30 * THUMB_R[i][0],
                               np.array([0.85 * THUMB_R[i][0], 0.45 * L, 0.55 * THUMB_R[i][0]]), frame=(lat, along, nail))
            di = smin(di, pad, 2.0)
        d = di if d is None else smin(d, di, 2.0)
    return d


def sd_base(p):
    d = sd_palm(p)
    d = smin(d, sd_ellipsoid(p, np.array([-29.0, 40.0, -8.0]), np.array([12.5, 32.0, 11.0])), 8.0)   # hypothenar
    d = smin(d, sd_ellipsoid(p, np.array([18.0, 33.0, -10.0]), np.array([15.0, 25.0, 12.5])), 8.0)   # thenar
    d = smin(d, sd_ellipsoid(p, np.array([-3.0, 83.0, -8.5]), np.array([37.0, 10.0, 6.5])), 5.0)     # distal palm pad
    d = smin(d, sd_tube(p, CUFF_TABLE, CUFF_END - 2.0, 16.0), 10.0)
    return d


def guard_footprint(p):
    """2D rounded rectangle under the knuckle line, in (x, y - knuckle line)."""
    x, y = p[:, 0], p[:, 1]
    yr = y - knuckle_line(x) + 5.5                        # from 15 mm behind the knuckle line to 4 mm past it
    qx = np.abs(x + 2.0) - (37.0 - 5.0)
    qy = np.abs(yr) - (9.5 - 5.0)
    return np.sqrt(np.maximum(qx, 0) ** 2 + np.maximum(qy, 0) ** 2) + np.minimum(np.maximum(qx, qy), 0) - 5.0


GUARD_T = 2.6


def sd_glove(p, guard=True):
    base = sd_base(p)
    d = smin(base, sd_thumb(p), 7.0)
    for f in FINGERS:
        d = np.minimum(d, smin(base, sd_finger(p, f), 5.0))
    if guard:
        g = np.maximum(np.maximum(d - GUARD_T, guard_footprint(p)), 3.0 - p[:, 2])
        d = smin(d, g, 1.2)
    return d


SLEEVE_TABLE = ([-266, -200, -150, -100, -72, -64, -55, -25],
                [53.0, 51.0, 48.0, 44.0, 41.5, 36.5, 36.0, 34.5],
                [44.0, 42.0, 39.0, 34.0, 31.0, 24.5, 24.0, 23.0])


def sd_sleeve(p):
    return sd_tube(p, SLEEVE_TABLE, SLEEVE_Y[1] - 4.0, SLEEVE_Y[0] + 4.0, cx=-2.0, zc=-1.0)


def grad(fn, p, h=0.05):
    g = np.zeros_like(p)
    for i in range(3):
        e = np.zeros(3)
        e[i] = h
        g[:, i] = (fn(p + e) - fn(p - e)) / (2 * h)
    return g


def cast(fn, origins, dirs, tmax=80.0, step=0.5, level=0.0):
    """First crossing of fn = level along each ray (t >= 0), refined by bisection; misses keep t = tmax."""
    o = np.array(origins, float)
    d = np.array(dirs, float)
    d /= np.linalg.norm(d, axis=1, keepdims=True)
    ts = np.arange(0.0, tmax + 1e-9, step)
    vals = np.stack([fn(o + t * d) - level for t in ts], 1)
    s0 = np.sign(vals[:, :1])
    change = np.sign(vals[:, 1:]) != s0
    hit = change.any(1)
    k = np.where(hit, np.argmax(change, 1), len(ts) - 2)
    lo, hi = ts[k], ts[k] + step
    for _ in range(24):
        mid = (lo + hi) / 2
        fm = np.sign(fn(o + mid[:, None] * d) - level)
        same = fm == s0[:, 0]
        lo = np.where(same, mid, lo)
        hi = np.where(same, hi, mid)
    return o + ((lo + hi) / 2)[:, None] * d, hit


def snap(fn, p, dirs=None, level=0.0, reach=14.0, step=0.5):
    """Move points onto fn = level: along dirs (the crossing nearest the point), else by Newton steps."""
    p = np.array(p, float)
    if dirs is not None:
        dirs = np.array(dirs, float)
        dirs /= np.linalg.norm(dirs, axis=1, keepdims=True)
        ts = np.arange(-reach, reach + 1e-9, step)
        vals = np.stack([fn(p + t * dirs) - level for t in ts], 1)          # (N, T)
        sgn = np.sign(vals)
        cross = (sgn[:, :-1] * sgn[:, 1:]) <= 0
        dist = np.abs(ts[:-1] + step / 2)[None, :] + np.where(cross, 0.0, 1e9)
        k = np.argmin(dist, axis=1)
        ok = cross[np.arange(len(p)), k]
        lo = ts[k].copy()
        hi = lo + step
        flo = vals[np.arange(len(p)), k]
        for _ in range(24):
            mid = (lo + hi) / 2
            fm = fn(p + mid[:, None] * dirs) - level
            same = np.sign(fm) == np.sign(flo)
            lo = np.where(same, mid, lo)
            flo = np.where(same, fm, flo)
            hi = np.where(same, hi, mid)
        out = p + ((lo + hi) / 2)[:, None] * dirs
        p = np.where(ok[:, None], out, p)
        if (~ok).any():
            p[~ok] = snap(fn, p[~ok], None, level)
        return p
    for _ in range(12):
        v = fn(p) - level
        g = grad(fn, p)
        p = p - (v / np.maximum(np.einsum("ij,ij->i", g, g), 1e-9))[:, None] * g
    return p


# ============================================================================= cage (the low poly), with labels

NT = 4                                  # top (and bottom) segments per finger: finger rings have 12 vertices
NRING = 2 * (4 * NT + 1) + 2            # 36: R, T0..T16, U, B16..B0
FR = 2 * NT + 4                         # 12


class Cage:
    def __init__(self):
        self.co, self.vlab, self.faces, self.flab = [], [], [], []

    def add(self, p, **lab):
        self.co.append(np.asarray(p, float))
        self.vlab.append(lab)
        return len(self.co) - 1

    def face(self, idx, **lab):
        self.faces.append(tuple(idx))
        self.flab.append(lab)


CAGE = Cage()


def outline(fn, c, ex, ez, n=720, reach=80.0):
    """Cross-section of fn in the plane through c spanned by ex, ez: n points by angle from ex towards ez."""
    ang = np.arange(n) * 2 * np.pi / n
    dirs = np.outer(np.cos(ang), ex) + np.outer(np.sin(ang), ez)
    pts, _ = cast(fn, np.tile(c, (n, 1)), dirs, tmax=reach, step=0.5)
    return pts


def arclen_param(pts):
    seg = np.linalg.norm(np.roll(pts, -1, 0) - pts, axis=1)
    cum = np.concatenate([[0], np.cumsum(seg)])
    return cum / cum[-1], pts


def sample_outline(pts, u):
    t, _ = arclen_param(pts)
    closed = np.vstack([pts, pts[:1]])
    return np.stack([np.interp(u % 1.0, t, closed[:, i]) for i in range(3)], 1)


def outline_u_at_x(pts, x, top=True):
    """Arc-length parameter where the upper (or lower) half of the outline crosses x."""
    t, _ = arclen_param(pts)
    n = len(pts)
    half = range(0, n // 2 + 1) if top else range(n // 2, n + 1)
    hx = np.array([pts[i % n][0] for i in half])
    x = float(np.clip(x, hx.min() + 0.3, hx.max() - 0.3))
    best = None
    for i in half:
        a, b = pts[i % n], pts[(i + 1) % n]
        if (a[0] - x) * (b[0] - x) <= 0 and a[0] != b[0]:
            w = (x - a[0]) / (b[0] - a[0])
            ti = t[i] + w * ((t[i + 1] if i + 1 < len(t) else 1.0) - t[i])
            if best is None or (top and a[2] > best[1]) or (not top and a[2] < best[1]):
                best = (ti, a[2])
    return best[0]


# Finger column x positions at the knuckle ring (radial to ulnar): each finger spans four top segments.
EDGES = [MCP["index"][0] + WIDTH["index"] / 2]
for fa, fb in zip(FINGERS[:-1], FINGERS[1:]):
    EDGES.append((MCP[fa][0] + MCP[fb][0]) / 2)
EDGES.append(MCP["pinky"][0] - WIDTH["pinky"] / 2)
XCOL = []
for f in range(4):
    for i in range(NT):
        XCOL.append(EDGES[f] + (EDGES[f + 1] - EDGES[f]) * i / NT)
XCOL.append(EDGES[4])
XCOL = np.array(XCOL)                   # 17 values, T0 (radial) .. T16 (ulnar)


def main_ring(y, knuckle_blend, offset=0.0, label=None):
    """36 points round the glove at y. Wrist rings are spaced by arc length; towards the knuckles the top and
    bottom vertices move onto the finger columns, so the fingers leave the palm on whole faces."""
    c = np.array([-2.0, y, -1.0])
    pts = outline(sd_glove, c, np.array([1.0, 0, 0]), np.array([0, 0, 1.0]))
    u_uni = np.arange(NRING) / NRING
    if knuckle_blend > 0:
        xs = pts[:, 0]
        cx = (xs.max() + xs.min()) / 2
        half = (xs.max() - xs.min()) / 2
        scale = half / ((EDGES[0] - EDGES[4]) / 2 + 3.5)
        xc = cx + (XCOL - (EDGES[0] + EDGES[4]) / 2) * scale
        u_col = np.zeros(NRING)
        u_col[0] = 0.0
        for j in range(17):
            u_col[1 + j] = outline_u_at_x(pts, xc[j], top=True)
        u_col[18] = 0.5
        for j in range(17):
            u_col[35 - j] = outline_u_at_x(pts, xc[j], top=False)
        # unwrap so the blend does not wrap round 0
        u = u_uni * (1 - knuckle_blend) + u_col * knuckle_blend
    else:
        u = u_uni
    ring = sample_outline(pts, u)
    if offset:
        ring = ring + offset * ring_normals(ring)
    return ring


def ring_normals(ring):
    """Outward in-plane normals of a closed ring (perpendicular to its tangent and to y)."""
    t = np.roll(ring, -1, 0) - np.roll(ring, 1, 0)
    n = np.cross(t, np.array([0.0, 1.0, 0.0]))
    n[:, 1] = 0
    n /= np.linalg.norm(n, axis=1, keepdims=True)
    if np.sum(n * (ring - ring.mean(0))) < 0:
        n = -n
    return n


def add_ring(points, **lab):
    return [CAGE.add(p, k=i, **lab) for i, p in enumerate(points)]


def bridge(ra, rb, **lab):
    n = len(ra)
    for i in range(n):
        j = (i + 1) % n
        CAGE.face((ra[i], ra[j], rb[j], rb[i]), col=i, **lab)


def side_of_col(col, n):
    return "dorsal" if col < n // 2 else "palmar"


log("cage: main loft")
MAIN_Y = [-62.0, -50.0, -39.0, -27.0, -15.5, -6.0, 3.0, 10.0, 21.0, 31.0, 42.0, 52.0, 63.0]
rings = []
lip = [main_ring(CUFF_END + 10.0, 0.0, -2.6), main_ring(CUFF_END - 0.2, 0.0, -2.6), main_ring(CUFF_END - 1.3, 0.0, -1.2)]
lip[1][:, 1] = CUFF_END - 0.4
lip[2][:, 1] = CUFF_END - 1.2
for i, pts in enumerate(lip):
    rings.append(add_ring(pts, chain="main", s=float(pts[:, 1].mean()), inner=True))
for y in MAIN_Y:
    blend = float(np.clip((y - 10.0) / 45.0, 0, 1)) ** 0.8
    rings.append(add_ring(main_ring(y, blend), chain="main", s=y))
# rings that follow the knuckle line: behind the guard, the guard's back edge, and the knuckle ring itself
for back in (17.5, 13.0):
    pts = main_ring(78.0 - back + 6.0, 1.0)
    shift = knuckle_line(pts[:, 0]) - back - pts[:, 1]
    pts[:, 1] += shift
    pts = snap(sd_glove, pts, ring_normals(pts), reach=8)
    rings.append(add_ring(pts, chain="main", s=float(pts[:, 1].mean())))

# knuckle ring: T on the knuckles (cast down), B on the palm (cast up), R and U on the sides
kn = np.zeros((NRING, 3))
for j in range(17):
    x = XCOL[j]
    top = np.array([[x, knuckle_line(x) - 1.0, 45.0]])
    kn[1 + j] = cast(sd_glove, top, np.array([[0, 0, -1.0]]), tmax=60.0, step=0.25)[0][0]
    bot = np.array([[x, knuckle_line(x) + 9.0, -45.0]])
    kn[35 - j] = cast(sd_glove, bot, np.array([[0, 0, 1.0]]), tmax=60.0, step=0.25)[0][0]
for idx, f, sgn in ((0, "index", 1.0), (18, "pinky", -1.0)):
    p = np.array([[MCP[f][0], knuckle_line(MCP[f][0]) + 3.0, -1.0]])
    kn[idx] = cast(sd_glove, p, np.array([[sgn, 0, 0.0]]), tmax=40.0, step=0.25)[0][0]
rings.append(add_ring(kn, chain="main", s=90.0, knuckle=True))
KNUCKLE = rings[-1]

for a in range(len(rings) - 1):
    ra, rb = rings[a], rings[a + 1]
    for i in range(NRING):
        j = (i + 1) % NRING
        inner = a < 3
        CAGE.face((ra[i], ra[j], rb[j], rb[i]), col=i, part="main", region="cuff_in" if inner else "glove",
                  side=side_of_col(i, NRING), ring=a)

# the thumb's hole: columns B1-B0 (34), B0-R (35) and R-T0 (0) over the three rows from y=21 to y=52
r21 = 3 + MAIN_Y.index(21.0)
HOLE_RINGS = list(range(r21, r21 + 4))
HOLE_COLS = (34, 35, 0)
drop = [n for n, (f, lab) in enumerate(zip(CAGE.faces, CAGE.flab))
        if lab.get("part") == "main" and lab.get("ring") in HOLE_RINGS[:-1] and lab["col"] in HOLE_COLS]
for n in sorted(drop, reverse=True):
    del CAGE.faces[n]
    del CAGE.flab[n]
first, last, mids = rings[HOLE_RINGS[0]], rings[HOLE_RINGS[-1]], [rings[r] for r in HOLE_RINGS[1:-1]]
hole = ([first[34], first[35], first[0], first[1]] + [r[1] for r in mids] + [last[1], last[0], last[35], last[34]]
        + [r[34] for r in reversed(mids)])
assert len(hole) == 12, len(hole)
REMOVED = [rings[r][c] for r in HOLE_RINGS[1:-1] for c in (35, 0)]


def tube_rings(name, specs, radius_guess):
    """Rings along a finger or the thumb. specs: (s_top, s_bottom) per ring; vertex k sits at angle
    2 pi k / 12 from the lateral (thumb-side) axis towards the back of the hand."""
    out = []
    for st, sb in specs:
        pts, dirs = [], []
        for k in range(FR):
            th = 2 * np.pi * k / FR
            s = (st + sb) / 2 + (st - sb) / 2 * math.sin(th)
            c, al, lat, dors = chain_point(name, s)
            d = math.cos(th) * lat + math.sin(th) * dors
            pts.append(c)
            dirs.append(d)
        pts, _ = cast(sd_glove, np.array(pts), np.array(dirs), tmax=radius_guess * 3.0, step=0.25)
        out.append(add_ring(pts, chain=name, s=float((st + sb) / 2)))
    return out


def cap(ring, name, s_tip):
    """Close a 12-vertex ring with a 4 x 2 quad grid over the tip."""
    c, al, lat, dors = chain_point(name, s_tip)
    top = [ring[1 + i] for i in range(5)]
    bot = [ring[11 - i] for i in range(5)]
    mid = [ring[0]]
    for i in range(1, 4):
        p = (CAGE.co[top[i]] + CAGE.co[bot[i]]) / 2
        q = cast(sd_glove, p[None], al[None], tmax=20.0, step=0.2)[0][0]
        mid.append(CAGE.add(q, chain=name, s=float(s_tip), tip=True))
    mid.append(ring[6])
    for i in range(4):
        CAGE.face((top[i], top[i + 1], mid[i + 1], mid[i]), col=i, part=name, region="glove", side="dorsal", ring=99)
        CAGE.face((mid[i], mid[i + 1], bot[i + 1], bot[i]), col=6 + i, part=name, region="glove", side="palmar", ring=99)


log("cage: fingers")
WEB = []
for f in range(1, 4):
    fa, fb = FINGERS[f - 1], FINGERS[f]
    x = EDGES[f]
    p = np.array([[x, (MCP[fa][1] + MCP[fb][1]) / 2 + 15.0, -1.5]])
    WEB.append(CAGE.add(snap(sd_glove, p)[0], chain="web", s=0.0, fingers=(fa, fb)))
for f, name in enumerate(FINGERS):
    L1, L2, L3 = LENGTHS[name]
    base = ([KNUCKLE[0] if f == 0 else WEB[f - 1]] + [KNUCKLE[1 + 4 * f + i] for i in range(5)]
            + [KNUCKLE[18] if f == 3 else WEB[f]] + [KNUCKLE[35 - 4 * f - 4 + i] for i in range(5)])
    # base[7..11] must run ulnar to radial along the bottom: B(4f+4) .. B(4f) -> ring indices 35-(4f+4) .. 35-4f
    rtip = 0.40 * WIDTH[name]
    specs = [(8.0, 22.0), (0.62 * L1, 0.64 * L1), (L1 - 5.5, L1 - 5.0), (L1, L1), (L1 + 5.0, L1 + 5.0),
             (L1 + 0.5 * L2, L1 + 0.5 * L2), (L1 + L2 - 4.0, L1 + L2 - 4.0), (L1 + L2, L1 + L2),
             (L1 + L2 + 4.0, L1 + L2 + 4.0), (L1 + L2 + 0.45 * L3, L1 + L2 + 0.45 * L3),
             (L1 + L2 + L3 - 0.75 * rtip, L1 + L2 + L3 - 0.75 * rtip)]
    tube = [base] + tube_rings(name, specs, WIDTH[name] / 2)
    for a in range(len(tube) - 1):
        for i in range(FR):
            j = (i + 1) % FR
            CAGE.face((tube[a][i], tube[a][j], tube[a + 1][j], tube[a + 1][i]), col=i, part=name, region="glove",
                      side=side_of_col(i, FR), ring=a)
    cap(tube[-1], name, L1 + L2 + L3)

log("cage: thumb")
Lm, Lp, Ld = THUMB_LEN
tspecs = [(33.0, 29.0), (39.0, 38.0), (Lm, Lm), (Lm + 4.0, Lm + 4.0), (Lm + 0.5 * Lp, Lm + 0.5 * Lp),
          (Lm + Lp - 4.0, Lm + Lp - 4.0), (Lm + Lp, Lm + Lp), (Lm + Lp + 4.0, Lm + Lp + 4.0),
          (Lm + Lp + 0.45 * Ld, Lm + Lp + 0.45 * Ld), (Lm + Lp + Ld - 0.75 * THUMB_R[2][1], Lm + Lp + Ld - 0.75 * THUMB_R[2][1])]
trings = tube_rings("thumb", tspecs, 12.0)
# match the hole to the first thumb ring: best rotation and direction
first = np.array([CAGE.co[i] for i in trings[0]])
hp = np.array([CAGE.co[i] for i in hole])
best = None
for rev in (False, True):
    order = hole[::-1] if rev else hole
    pts = hp[::-1] if rev else hp
    for r in range(12):
        cost = float(np.sum((np.roll(pts, -r, 0) - first) ** 2))
        if best is None or cost < best[0]:
            best = (cost, list(np.roll(order, -r)))
hole_ring = best[1]
ttube = [hole_ring] + trings
for a in range(len(ttube) - 1):
    for i in range(FR):
        j = (i + 1) % FR
        CAGE.face((ttube[a][i], ttube[a][j], ttube[a + 1][j], ttube[a + 1][i]), col=i, part="thumb", region="glove",
                  side=side_of_col(i, FR), ring=a)
cap(trings[-1], "thumb", Lm + Lp + Ld)

log("cage: strap, tab, sleeve")
srings = []
for y, off in ((STRAP[0] - 0.6, -0.5), (STRAP[0] + 0.6, 2.1), (STRAP[1] - 0.6, 2.1), (STRAP[1] + 0.6, -0.5)):
    pts = main_ring(y, 0.0, off)
    srings.append(add_ring(pts, chain="strap", s=y))
for a in range(3):
    for i in range(NRING):
        j = (i + 1) % NRING
        CAGE.face((srings[a][i], srings[a][j], srings[a + 1][j], srings[a + 1][i]), col=i, part="strap",
                  region="strap", side="strap", ring=a)

# the strap's tab: a 2.4 mm flap over the band from the back of the wrist round to the little-finger side
TAB_U = np.linspace(0.16, 0.47, 9)                   # outline parameter (0 = thumb side, 0.25 = back, 0.5 = ulnar)
TAB_Y = np.linspace(STRAP[0] - 1.2, STRAP[1] + 1.2, 4)
grid_top, grid_bot = [], []
for y in TAB_Y:
    c = np.array([-2.0, y, -1.0])
    pts = outline(sd_glove, c, np.array([1.0, 0, 0]), np.array([0, 0, 1.0]))
    p = sample_outline(pts, TAB_U)
    nrm = ring_normals(sample_outline(pts, np.arange(NRING) / NRING))
    nrm = np.stack([np.interp(TAB_U, np.arange(NRING + 1) / NRING, np.append(nrm[:, i], nrm[0, i])) for i in range(3)], 1)
    nrm /= np.linalg.norm(nrm, axis=1, keepdims=True)
    grid_top.append(p + 4.5 * nrm)
    grid_bot.append(p + 1.6 * nrm)
grid_top, grid_bot = np.array(grid_top), np.array(grid_bot)
# round the four corners in
for (a, b), (da, db) in (((0, 0), (1, 1)), ((0, -1), (1, -2)), ((-1, 0), (-2, 1)), ((-1, -1), (-2, -2))):
    for g in (grid_top, grid_bot):
        g[a, b] = g[a, b] * 0.55 + (g[da, b] + g[a, db]) * 0.225
T_top = [[CAGE.add(grid_top[i, j], chain="tab", s=float(TAB_Y[i])) for j in range(len(TAB_U))] for i in range(len(TAB_Y))]
T_bot = [[CAGE.add(grid_bot[i, j], chain="tab", s=float(TAB_Y[i])) for j in range(len(TAB_U))] for i in range(len(TAB_Y))]
nI, nJ = len(TAB_Y), len(TAB_U)
for i in range(nI - 1):
    for j in range(nJ - 1):
        CAGE.face((T_top[i][j], T_top[i][j + 1], T_top[i + 1][j + 1], T_top[i + 1][j]), col=j, part="tab", region="tab",
                  side="tab", ring=i)
border = ([(0, j) for j in range(nJ)] + [(i, nJ - 1) for i in range(1, nI)] + [(nI - 1, j) for j in range(nJ - 2, -1, -1)]
          + [(i, 0) for i in range(nI - 2, 0, -1)])
for n in range(len(border)):
    (i0, j0), (i1, j1) = border[n], border[(n + 1) % len(border)]
    CAGE.face((T_top[i1][j1], T_top[i0][j0], T_bot[i0][j0], T_bot[i1][j1]), col=n, part="tab", region="tab", side="tab", ring=9)


def sleeve_ring(y, offset=0.0):
    c = np.array([-2.0, y, -1.0])
    ang = np.arange(24) * 2 * np.pi / 24
    dirs = np.outer(np.cos(ang), [1.0, 0, 0]) + np.outer(np.sin(ang), [0, 0, 1.0])
    pts, _ = cast(sd_sleeve_detail, np.tile(c, (24, 1)), dirs, tmax=80.0, step=0.5)
    return pts + offset * dirs


def sd_sleeve_detail(p):
    """The sleeve with its slack: a soft swell just past the cuff and two broad folds."""
    y = p[:, 1]
    ang = np.arctan2(p[:, 2] + 1.0, p[:, 0] + 2.0)
    swell = 1.6 * np.exp(-((y + 80.0) / 14.0) ** 2) * (1 + 0.5 * np.sin(2 * ang + 0.7))
    folds = 0.9 * np.sin(ang * 3 + y * 0.035) * np.clip((-y - 66.0) / 30.0, 0, 1)
    return sd_sleeve(p) - swell - folds


SLEEVE_RINGS_Y = [-30.0, -45.0, -58.0, -64.0, -70.0, -80.0, -95.0, -115.0, -140.0, -170.0, -200.0, -230.0, -255.0, -262.0]
sl = []
for y in SLEEVE_RINGS_Y:
    sl.append(add_ring(sleeve_ring(y), chain="sleeve", s=y))
for y, off in ((-263.2, -1.4), (-262.2, -2.8), (-250.0, -2.8)):
    sl.append(add_ring(sleeve_ring(y, off), chain="sleeve", s=y, inner=True))
for a in range(len(sl) - 1):
    for i in range(24):
        j = (i + 1) % 24
        inner = a >= len(SLEEVE_RINGS_Y) - 1
        CAGE.face((sl[a][i], sl[a][j], sl[a + 1][j], sl[a + 1][i]), col=i, part="sleeve",
                  region="sleeve_in" if inner else "sleeve", side="sleeve", ring=a)
log("cage: %d vertices, %d quads" % (len(CAGE.co), len(CAGE.faces)))


def flipped_faces():
    """Glove faces whose winding disagrees with the field's outward normal (folds)."""
    co = np.array(CAGE.co)
    out = []
    for n, (f, lab) in enumerate(zip(CAGE.faces, CAGE.flab)):
        if lab["region"] != "glove":
            continue
        pts = co[list(f)]
        nrm = np.cross(pts[2] - pts[0], pts[3] - pts[1])
        out.append((n, nrm, pts.mean(0)))
    cen = np.array([o[2] for o in out])
    g = grad(sd_glove, cen)
    dots = np.einsum("ij,ij->i", np.array([o[1] for o in out]), g)
    return dots


def relax(iterations=6, lam=0.5):
    """Tangential smoothing of the palm and thumb-root vertices on the field: evens the quads round the
    thumb's root without moving the joint loops."""
    co = np.array(CAGE.co)
    nb = [set() for _ in co]
    for f, lab in zip(CAGE.faces, CAGE.flab):
        if lab["region"] != "glove":
            continue
        for i in range(len(f)):
            nb[f[i]].add(f[i - 1])
            nb[f[i]].add(f[(i + 1) % len(f)])
    move = [i for i, lab in enumerate(CAGE.vlab)
            if nb[i] and ((lab["chain"] == "main" and not lab.get("knuckle") and not lab.get("inner") and 0.0 < lab["s"] < 80.0)
                          or (lab["chain"] == "thumb" and lab["s"] < 36.0))]
    idx = np.array(move)
    for _ in range(iterations):
        avg = np.array([co[list(nb[i])].mean(0) for i in move])
        g = grad(sd_glove, co[idx])
        g /= np.linalg.norm(g, axis=1, keepdims=True)
        dlt = avg - co[idx]
        dlt -= np.einsum("ij,ij->i", dlt, g)[:, None] * g
        co[idx] = snap(sd_glove, co[idx] + lam * dlt)
    for i in move:
        CAGE.co[i] = co[i]


# the ring's orientation: dots < 0 means the face winds inwards relative to its neighbours; count against
# the majority sign so the report is independent of the loft's winding
d0 = flipped_faces()
relax()
d1 = flipped_faces()
sg = np.sign(np.median(d1))
log("cage folds: %d glove faces against the field before relaxing, %d after" % (int((np.sign(d0) != sg).sum()),
                                                                               int((np.sign(d1) != sg).sum())))


# ============================================================================= Blender objects

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.unit_settings.system = "METRIC"
COLL = bpy.context.collection


def cage_object(name):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(c / 1000.0) for c in CAGE.co], [], [list(f) for f in CAGE.faces])
    me.update()
    o = bpy.data.objects.new(name, me)
    COLL.objects.link(o)
    # face labels as integer attributes, so they survive subdivision
    regions = ["glove", "cuff_in", "strap", "tab", "sleeve", "sleeve_in"]
    parts = ["main"] + FINGERS + ["thumb", "strap", "tab", "sleeve"]
    for attr, values in (("region", [regions.index(l["region"]) for l in CAGE.flab]),
                         ("part", [parts.index(l["part"]) for l in CAGE.flab]),
                         ("palmar", [1 if l["side"] == "palmar" else 0 for l in CAGE.flab])):
        a = me.attributes.new(attr, "INT", "FACE")
        a.data.foreach_set("value", values)
    me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
    return o


REGIONS = ["glove", "cuff_in", "strap", "tab", "sleeve", "sleeve_in"]
PARTS = ["main"] + FINGERS + ["thumb", "strap", "tab", "sleeve"]
low = cage_object("Hand_R")
bm = bmesh.new()
bm.from_mesh(low.data)
bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
nonman = [e for e in bm.edges if len(e.link_faces) > 2]
boundary = [e for e in bm.edges if len(e.link_faces) == 1]
loose = [v for v in bm.verts if not v.link_faces]
log("low: %d edges on >2 faces, %d boundary edges, %d loose vertices" % (len(nonman), len(boundary), len(loose)))
assert not nonman, "cage is not manifold"
bmesh.ops.delete(bm, geom=loose, context="VERTS")
bm.to_mesh(low.data)
bm.free()
low.data.update()


def tris_of(o):
    return sum(len(p.vertices) - 2 for p in o.data.polygons)


log("low triangles, one hand: %d (both: %d)" % (tris_of(low), 2 * tris_of(low)))


def look(o, loc, target):
    o.location = loc
    o.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()


def clay_scene():
    world = bpy.data.worlds.new("clay")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.05, 0.05, 0.055, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 1.0
    scene.world = world
    for loc, e, s in (((0.5, -0.3, 0.6), 60.0, 0.5), ((-0.6, 0.2, 0.2), 15.0, 0.8), ((0.0, 0.6, 0.3), 30.0, 0.4)):
        ld = bpy.data.lights.new("l", "AREA")
        ld.energy, ld.size = e, s
        lo = bpy.data.objects.new("l", ld)
        COLL.objects.link(lo)
        look(lo, loc, (0, 0.03, 0))
    cd = bpy.data.cameras.new("cam")
    cd.lens = 50
    cam = bpy.data.objects.new("cam", cd)
    COLL.objects.link(cam)
    scene.camera = cam
    scene.view_settings.view_transform = "AgX"
    return cam


CLAY = bpy.data.materials.new("clay")
CLAY.use_nodes = True
CLAY.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.42, 0.42, 0.42, 1)
CLAY.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.6


def clay_views(objs, prefix, views, target=(0.0, 0.03, 0.0), res=(1400, 1000), samples=24, wire=False):
    cam = scene.camera or clay_scene()
    scene.render.resolution_x, scene.render.resolution_y = res
    scene.cycles.samples = samples
    scene.cycles.use_denoising = True
    scene.render.image_settings.file_format = "JPEG"
    for o in objs:
        o.data.materials.clear()
        o.data.materials.append(CLAY)
    for vname, loc in views.items():
        look(cam, loc, target)
        scene.render.filepath = os.path.join(GEO_DIR, "%s_%s.jpg" % (prefix, vname))
        bpy.ops.render.render(write_still=True)


WIRE = bpy.data.materials.new("wire")
WIRE.use_nodes = True
WIRE.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.02, 0.05, 0.12, 1)


def wire_overlay(o):
    w = o.copy()
    w.data = o.data.copy()
    COLL.objects.link(w)
    m = w.modifiers.new("w", "WIREFRAME")
    m.thickness = 0.00035
    m.use_replace = True
    w.data.materials.clear()
    w.data.materials.append(WIRE)
    return w


if STAGE == "cage":
    clay_scene()
    wo = wire_overlay(low)
    tgt = (0.005, 0.05, 0.0)
    scene.camera.data.lens = 60
    views = {"top": (0.03, 0.02, 0.38), "palm": (0.03, 0.02, -0.38), "side": (0.38, 0.03, 0.02),
             "uln": (-0.38, 0.03, 0.02), "front": (0.05, 0.40, 0.08), "thumb1": (0.22, 0.06, -0.16),
             "thumb2": (0.18, 0.16, 0.14)}
    only = opt("--views", "")
    if only:
        views = {k: v for k, v in views.items() if k in only.split(",")}
    clay_views([low], "cagec", views, target=tgt, samples=12)
    sys.exit(0)
    clay_views([low], "cage", {"top": (0.08, 0.0, 0.75), "palm": (0.08, 0.0, -0.75), "side": (0.75, -0.02, 0.05),
                               "uln": (-0.75, -0.02, 0.05)}, target=(0.0, -0.04, 0.0), samples=12)
    sys.exit(0)


# ============================================================================= armature and skin weights

def bone_specs():
    """(name, parent, head, tail, up) in the hand frame, millimetres, one side (no suffix)."""
    out = [("forearm", None, np.array([-2.0, FOREARM_HEAD_Y, -1.0]), np.array([0.0, 0.0, 0.0]), np.array([0, 0, 1.0])),
           ("wrist", "forearm", np.array([0.0, 0.0, 0.0]), np.array([1.0, WRIST_TAIL_Y, 0.0]), np.array([0, 0, 1.0])),
           ("palm", "wrist", np.array([1.0, WRIST_TAIL_Y, 0.0]), np.array(MCP["middle"]), np.array([0, 0, 1.0]))]
    for name in ["thumb"] + FINGERS:
        pts, frames = CHAINS[name]
        for i in range(3):
            out.append(("%s_%02d" % (name, i + 1), "palm" if i == 0 else "%s_%02d" % (name, i),
                        pts[i], pts[i + 1], frames[i][2]))
    return out


BONES = bone_specs()
BONE_NAMES = [b[0] for b in BONES]


def sstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3 - 2 * t)


def finger_share(x):
    """How a point at x across the knuckles splits between the four fingers (linear between their MCPs)."""
    xs = [MCP[f][0] for f in FINGERS]           # descending
    w = {}
    if x >= xs[0]:
        return {FINGERS[0]: 1.0}
    if x <= xs[-1]:
        return {FINGERS[-1]: 1.0}
    for a in range(3):
        if xs[a + 1] <= x <= xs[a]:
            t = (xs[a] - x) / (xs[a] - xs[a + 1])
            w[FINGERS[a]] = 1 - t
            w[FINGERS[a + 1]] = t
    return w


def chain_s(name, p):
    """Arc length of the closest point on a chain's polyline."""
    pts, _ = CHAINS[name]
    best, acc = None, 0.0
    for i in range(3):
        a, b = pts[i], pts[i + 1]
        L = np.linalg.norm(b - a)
        t = float(np.clip((p - a) @ (b - a) / (L * L), 0, 1))
        d = np.linalg.norm(a + t * (b - a) - p)
        if best is None or d < best[0]:
            best = (d, acc + t * L)
        acc += L
    return best[1]


def thumb_axis_dist(p):
    a, b = CHAINS["thumb"][0][0], CHAINS["thumb"][0][1]
    t = float(np.clip((p - a) @ (b - a) / ((b - a) @ (b - a)), 0, 1))
    return float(np.linalg.norm(a + t * (b - a) - p))


def weights_for(lab, p):
    ch = lab["chain"]
    w = {}
    if ch in ("sleeve",):
        return {"forearm": 1.0}
    if ch in ("main", "strap", "tab"):
        y = p[1]
        fa = 1.0 - sstep(-14.0, 8.0, y)
        palm = (1 - fa) * sstep(16.0, 42.0, y)
        wr = (1 - fa) - palm
        w = {"forearm": fa, "wrist": wr, "palm": palm}
        if ch == "main":
            line = knuckle_line(p[0])
            fing = 0.5 * sstep(line - 20.0, line - 1.0, y)
            if fing > 0:
                for f, s in finger_share(p[0]).items():
                    w[f + "_01"] = fing * s
                w["palm"] *= (1 - fing)
                w["wrist"] *= (1 - fing)
            if p[0] > 2.0 and 4.0 < y < 75.0:
                th = float(np.clip(1.0 - (thumb_axis_dist(p) - 13.0) / 11.0, 0, 1)) * 0.75 * sstep(4.0, 16.0, y)
                if th > 0:
                    for k in list(w):
                        w[k] *= (1 - th)
                    w["thumb_01"] = th
        return w
    if ch == "web":
        fa, fb = lab["fingers"]
        return {"palm": 0.4, fa + "_01": 0.3, fb + "_01": 0.3}
    if ch in FINGERS:
        L1, L2, L3 = LENGTHS[ch]
        s = chain_s(ch, p)
        w2 = sstep(L1 - 6.0, L1 + 6.0, s)
        w3 = sstep(L1 + L2 - 5.0, L1 + L2 + 5.0, s)
        pl = 0.5 * (1 - sstep(0.0, 16.0, s))
        w = {"palm": pl, ch + "_01": (1 - pl) * (1 - w2), ch + "_02": (1 - pl) * w2 * (1 - w3), ch + "_03": (1 - pl) * w2 * w3}
        return w
    if ch == "thumb":
        Lm, Lp, Ld = THUMB_LEN
        s = chain_s("thumb", p)
        w2 = sstep(Lm - 6.0, Lm + 6.0, s)
        w3 = sstep(Lm + Lp - 5.0, Lm + Lp + 5.0, s)
        pl = 0.5 * (1 - sstep(24.0, 40.0, s))
        return {"palm": pl, "thumb_01": (1 - pl) * (1 - w2), "thumb_02": (1 - pl) * w2 * (1 - w3),
                "thumb_03": (1 - pl) * w2 * w3}
    raise ValueError(ch)


VERT_LABELS = [lab for lab in CAGE.vlab]
USED = set(i for f in CAGE.faces for i in f)
LIVE = [i for i in range(len(CAGE.co)) if i in USED]                   # loose vertices were deleted, order kept
log("unused cage vertices:", sorted(set((CAGE.vlab[i]["chain"], round(CAGE.vlab[i]["s"])) for i in range(len(CAGE.co)) if i not in USED)))
assert len(LIVE) == len(low.data.vertices), (len(LIVE), len(low.data.vertices))
W_LOW = []
for vi, ci in enumerate(LIVE):
    w = weights_for(CAGE.vlab[ci], CAGE.co[ci])
    w = {k: v for k, v in w.items() if v > 1e-4}
    tot = sum(w.values())
    W_LOW.append({k: v / tot for k, v in w.items()})
for b in BONE_NAMES:
    low.vertex_groups.new(name=b + "_R")
for vi, w in enumerate(W_LOW):
    for k, v in w.items():
        low.vertex_groups[k + "_R"].add([vi], v, "REPLACE")
log("weights: max influences per vertex %d" % max(len(w) for w in W_LOW))


def make_armature(name, sides):
    """sides: list of (suffix, matrix 4x4 from the hand frame in metres to the armature's space, mirrored)."""
    arm = bpy.data.armatures.new(name)
    ao = bpy.data.objects.new(name, arm)
    COLL.objects.link(ao)
    bpy.context.view_layer.objects.active = ao
    bpy.ops.object.mode_set(mode="EDIT")
    for suffix, mat, mirrored in sides:
        for bname, parent, head, tail, up in BONES:
            eb = arm.edit_bones.new(bname + suffix)
            eb.head = mat @ Vector(head / 1000.0)
            eb.tail = mat @ Vector(tail / 1000.0)
            upw = (mat.to_3x3() @ Vector(up)).normalized()
            eb.align_roll(upw)
            eb.use_deform = True
            if parent:
                eb.parent = arm.edit_bones[parent + suffix]
                eb.use_connect = False
    bpy.ops.object.mode_set(mode="OBJECT")
    return ao


# ============================================================================= UVs

def mark_seams(o):
    me = o.data
    bm = bmesh.new()
    bm.from_mesh(me)
    reg = bm.faces.layers.int.get("region")
    part = bm.faces.layers.int.get("part")
    pal = bm.faces.layers.int.get("palmar")
    for e in bm.edges:
        fs = e.link_faces
        seam = len(fs) != 2
        if len(fs) == 2:
            a, b = fs
            seam = a[reg] != b[reg] or a[pal] != b[pal] or a[part] != b[part]
        e.seam = seam
    bm.to_mesh(me)
    bm.free()


def tube_cut(o):
    """Exactly one longitudinal cut per closed tube region: the edge chain closest to straight under (-z)."""
    me = o.data
    bm = bmesh.new()
    bm.from_mesh(me)
    reg = bm.faces.layers.int.get("region")
    for rname in ("sleeve", "sleeve_in", "strap"):
        ri = REGIONS.index(rname)
        verts = set(v for f in bm.faces if f[reg] == ri for v in f.verts)
        # vertex nearest the -z direction of each ring: group by rounded y
        rows = {}
        for v in verts:
            rows.setdefault(round(v.co.y, 4), []).append(v)
        pick = {}
        for y, vs in rows.items():
            pick[y] = min(vs, key=lambda v: abs(math.atan2(v.co.x + 0.002, -(v.co.z + 0.001))))
        chosen = set(pick.values())
        for e in bm.edges:
            if all(v in chosen for v in e.verts) and any(f[reg] == ri for f in e.link_faces):
                e.seam = True
    bm.to_mesh(me)
    bm.free()


DENSITY = {"glove": 1.0, "cuff_in": 0.35, "strap": 0.8, "tab": 1.0, "sleeve": 0.5, "sleeve_in": 0.25}


def unwrap(o, margin=0.004):
    mark_seams(o)
    tube_cut(o)
    bpy.ops.object.select_all(action="DESELECT")
    o.select_set(True)
    bpy.context.view_layer.objects.active = o
    if not o.data.uv_layers:
        o.data.uv_layers.new(name="UVMap")
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.unwrap(method="MINIMUM_STRETCH", margin=margin)
    bpy.ops.uv.average_islands_scale()
    bpy.ops.object.mode_set(mode="OBJECT")
    # density classes: scale each island about its centre
    me = o.data
    uv = me.uv_layers.active.data
    reg = me.attributes["region"].data
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.faces.ensure_lookup_table()
    lay = bm.loops.layers.uv.active
    rl = bm.faces.layers.int.get("region")
    seen = set()
    for f in bm.faces:
        if f.index in seen:
            continue
        # flood fill the UV island through non-seam edges
        stack, isl = [f], []
        seen.add(f.index)
        while stack:
            g = stack.pop()
            isl.append(g)
            for e in g.edges:
                if e.seam:
                    continue
                for h in e.link_faces:
                    if h.index not in seen:
                        seen.add(h.index)
                        stack.append(h)
        k = DENSITY[REGIONS[isl[0][rl]]]
        if k == 1.0:
            continue
        pts = [l[lay].uv.copy() for g in isl for l in g.loops]
        c = sum(pts, Vector((0, 0))) / len(pts)
        for g in isl:
            for l in g.loops:
                l[lay].uv = c + (l[lay].uv - c) * k
    bm.to_mesh(me)
    bm.free()
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.pack_islands(rotate=True, rotate_method="ANY", shape_method="CONCAVE", margin_method="FRACTION",
                            margin=margin)
    bpy.ops.object.mode_set(mode="OBJECT")


def texel_density(o, size):
    """px per cm per region: sqrt(uv area x size^2 / world area)."""
    me = o.data
    uvd = np.empty(len(me.loops) * 2)
    me.uv_layers.active.data.foreach_get("uv", uvd)
    uvd = uvd.reshape(-1, 2)
    reg = np.empty(len(me.polygons), dtype=np.int64)
    me.attributes["region"].data.foreach_get("value", reg)
    out = {}
    for ri, rname in enumerate(REGIONS):
        wa, ua = 0.0, 0.0
        for p in me.polygons:
            if reg[p.index] != ri:
                continue
            wa += p.area
            li = list(p.loop_indices)
            pts = uvd[li]
            x, y = pts[:, 0], pts[:, 1]
            ua += 0.5 * abs(float(np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1))))
        if wa > 0:
            out[rname] = math.sqrt(ua * size * size / (wa * 1e4))
            out[rname + "_cm2"] = wa * 1e4
    tot = 0.0
    for p in me.polygons:
        pts = uvd[list(p.loop_indices)]
        x, y = pts[:, 0], pts[:, 1]
        tot += 0.5 * abs(float(np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1))))
    out["coverage"] = tot
    return out


log("unwrapping")
unwrap(low)
TD = texel_density(low, SIZE)
log("texel density at %d px (px/cm): %s" % (SIZE, {k: round(v, 1) for k, v in TD.items()}))


def dump_uv(o, path):
    me = o.data
    uvd = np.empty(len(me.loops) * 2)
    me.uv_layers.active.data.foreach_get("uv", uvd)
    reg = np.empty(len(me.polygons), dtype=np.int64)
    me.attributes["region"].data.foreach_get("value", reg)
    polys = [[int(i) for i in p.loop_indices] for p in me.polygons]
    json.dump({"uv": uvd.round(5).tolist(), "polys": polys, "region": reg.tolist()}, open(path, "w"))


dump_uv(low, os.path.join(GEO_DIR, "uv.json"))


# ============================================================================= high poly

def make_high():
    h = low.copy()
    h.data = low.data.copy()
    h.name = h.data.name = "Hand_R_high"
    COLL.objects.link(h)
    h.vertex_groups.clear()
    m = h.modifiers.new("sub", "SUBSURF")
    m.levels = m.render_levels = SUBDIV
    m.uv_smooth = "PRESERVE_BOUNDARIES"
    m.boundary_smooth = "PRESERVE_CORNERS"
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(h.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
    old = h.data
    h.modifiers.clear()
    h.data = me
    bpy.data.meshes.remove(old)
    return h


high = make_high()
log("high: %d faces; attributes %s" % (len(high.data.polygons), [a.name for a in high.data.attributes]))


def mesh_arrays(o):
    me = o.data
    n = len(me.vertices)
    co = np.empty(n * 3)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    nrm = np.empty(n * 3)
    me.vertices.foreach_get("normal", nrm)
    nrm = nrm.reshape(-1, 3)
    lv = np.empty(len(me.loops), dtype=np.int64)
    me.loops.foreach_get("vertex_index", lv)
    lf = np.repeat(np.arange(len(me.polygons)), [p.loop_total for p in me.polygons])
    return co, nrm, lv, lf


def vertex_face_attr(o, name, lv, lf, mode="min"):
    me = o.data
    fa = np.empty(len(me.polygons), dtype=np.int64)
    me.attributes[name].data.foreach_get("value", fa)
    out_min = np.full(len(me.vertices), 1 << 30, dtype=np.int64)
    out_max = np.full(len(me.vertices), -1, dtype=np.int64)
    np.minimum.at(out_min, lv, fa[lf])
    np.maximum.at(out_max, lv, fa[lf])
    return out_min, out_max


def frame_coords(name, p):
    """Arc length s, angle theta (0 thumb side, pi/2 back of the hand) and radius about a chain."""
    s = np.array([chain_s(name, q) for q in p])
    th = np.empty(len(p))
    rad = np.empty(len(p))
    for i, (q, si) in enumerate(zip(p, s)):
        c, al, lat, dors = chain_point(name, si)
        v = q - c
        th[i] = math.atan2(v @ dors, v @ lat)
        rad[i] = np.linalg.norm(v - (v @ al) * al)
    return s, th, rad


def groove(d, depth, width):
    return -depth * np.exp(-(d / width) ** 2)


def rect_sdf(u, v, u0, u1, v0, v1, r):
    cu, cv = (u0 + u1) / 2, (v0 + v1) / 2
    qu = np.abs(u - cu) - ((u1 - u0) / 2 - r)
    qv = np.abs(v - cv) - ((v1 - v0) / 2 - r)
    return np.sqrt(np.maximum(qu, 0) ** 2 + np.maximum(qv, 0) ** 2) + np.minimum(np.maximum(qu, qv), 0) - r


# material ids (baked, then given their finishes per texel)
MAT = {"fabric": 0, "leather": 1, "guard": 2, "pad": 3, "patch": 4, "cuff": 5, "strap": 6, "tab": 7, "sleeve": 8,
       "hidden": 9}


def detail(high):
    """Snap the subdivided cage onto the fields, displace the glove's construction and return per-vertex
    material, seam distance, seam arc length (stitch phase) and height."""
    co, nrm, lv, lf = mesh_arrays(high)
    p = co * 1000.0
    rmin, rmax = vertex_face_attr(high, "region", lv, lf)
    pmin, pmax = vertex_face_attr(high, "part", lv, lf)
    palm_min, palm_max = vertex_face_attr(high, "palmar", lv, lf)
    glove = (rmin == rmax) & (rmin == REGIONS.index("glove"))
    sleeve = (rmin == rmax) & (rmin == REGIONS.index("sleeve"))
    log("high: snapping %d glove and %d sleeve vertices" % (glove.sum(), sleeve.sum()))
    p[glove] = snap(sd_glove, p[glove], nrm[glove], reach=4.0, step=0.4)
    p[sleeve] = snap(sd_sleeve_detail, p[sleeve], nrm[sleeve], reach=4.0, step=0.4)
    n = len(p)
    height = np.zeros(n)
    mat = np.full(n, MAT["fabric"], dtype=np.float64)
    seam_d = np.full(n, 99.0)                  # mm to the nearest stitched seam (signed, + is the stitch side)
    seam_a = np.zeros(n)                       # mm along it (stitch phase)

    def seam(sel, d, a, depth=0.32, width=0.45):
        """A sewn seam: a groove on d = 0; keep the nearest one for the stitches."""
        nonlocal height
        h = np.zeros(n)
        h[sel] = groove(d, depth, width)
        height += h
        idx = np.where(sel)[0]
        closer = np.abs(d) < np.abs(seam_d[idx])
        seam_d[idx[closer]] = d[closer]
        seam_a[idx[closer]] = a[closer]

    reg = rmin
    part = pmin
    x, y, z = p[:, 0], p[:, 1], p[:, 2]

    # ---- fingers: fourchette side seams, proximal pads, flex creases, tip caps
    for f in FINGERS:
        sel = glove & (part == PARTS.index(f)) & (pmax == part)
        idx = np.where(sel)[0]
        if not len(idx):
            continue
        s, th, rad = frame_coords(f, p[idx])
        L1, L2, L3 = LENGTHS[f]
        r = WIDTH[f] / 2
        arc0 = rad * np.abs(np.angle(np.exp(1j * th)))                 # distance from theta = 0 (thumb side)
        arcpi = rad * np.abs(np.angle(np.exp(1j * (th - np.pi))))      # from theta = pi
        side = np.minimum(arc0, arcpi)
        sub = np.zeros(n, dtype=bool)
        sub[idx] = True
        seam(sub, np.where(arc0 < arcpi, arc0, arcpi) * np.sign(np.sin(th) + 1e-9), s, 0.30, 0.42)
        # padded panel on the proximal phalanx, back of the finger
        u = s
        v = rad * (th - np.pi / 2)                                      # arc from the top line
        rs = rect_sdf(u, v, 0.40 * L1, 0.86 * L1, -0.62 * r, 0.62 * r, 3.0)
        pad = 0.95 * sstep(0.9, -0.9, rs)
        height[idx] += pad
        mat[idx[rs < 0]] = MAT["pad"]
        outline = np.abs(rs + 1.6)
        near = outline < 2.5
        cand = idx[near]
        closer = outline[near] < np.abs(seam_d[cand])
        seam_d[cand[closer]] = (rs + 1.6)[near][closer]
        seam_a[cand[closer]] = (s * 1.0 + v)[near][closer]
        height[idx] += groove(rs, 0.28, 0.4)
        # flex creases: palm side at the joints, fabric bunching on the back
        palm_side = np.sin(th) < -0.25
        for jl in (L1, L1 + L2):
            height[idx] += np.where(palm_side, groove(s - jl, 0.45, 0.55), 0.0)
            back = np.sin(th) > 0.35
            for k, off in enumerate((-2.6, 0.0, 2.4)):
                height[idx] += np.where(back, 0.22 * np.exp(-((s - jl - off) / 0.7) ** 2) * (1 - 0.4 * k % 2), 0.0)
        # leather tip cap: U seam over the back of the distal phalanx
        cap_s = L1 + L2 + L3 * (0.30 + 0.28 * (1 - np.clip(np.sin(th), 0, 1)))
        tip = (s - cap_s)
        capsel = np.sin(th) > -0.2
        subc = np.zeros(n, dtype=bool)
        subc[idx[capsel]] = True
        seam(subc, tip[capsel], rad[capsel] * th[capsel], 0.30, 0.42)
        mat[idx[(tip > 0) | (np.sin(th) < -0.2)]] = MAT["leather"]

    # ---- thumb: root seam, flex creases, tip cap, saddle patch
    sel = glove & (part == PARTS.index("thumb")) & (pmax == part)
    idx = np.where(sel)[0]
    s, th, rad = frame_coords("thumb", p[idx])
    Lm, Lp, Ld = THUMB_LEN
    sub = np.zeros(n, dtype=bool)
    sub[idx] = True
    arc0 = rad * np.abs(np.angle(np.exp(1j * th)))
    arcpi = rad * np.abs(np.angle(np.exp(1j * (th - np.pi))))
    seam(sub, np.where(arc0 < arcpi, arc0, arcpi), s, 0.28, 0.42)
    root = sub.copy()
    seam(root, (s - 34.5), rad * th, 0.35, 0.45)
    palm_side = np.sin(th) < -0.2
    for jl in (Lm, Lm + Lp):
        height[idx] += np.where(palm_side, groove(s - jl, 0.45, 0.55), 0.0)
    cap_s = Lm + Lp + Ld * (0.32 + 0.26 * (1 - np.clip(np.sin(th), 0, 1)))
    capsel = np.sin(th) > -0.2
    subc = np.zeros(n, dtype=bool)
    subc[idx[capsel]] = True
    seam(subc, (s - cap_s)[capsel], (rad * th)[capsel], 0.30, 0.42)
    mat[idx[(s > cap_s) | palm_side]] = MAT["leather"]

    # ---- palm and back of the hand (the main loft)
    sel = glove & (part == PARTS.index("main"))
    idx = np.where(sel)[0]
    q = p[idx]
    qx, qy, qz = q[:, 0], q[:, 1], q[:, 2]
    palmar = palm_max[idx] == 1
    dors = ~palmar
    line = knuckle_line(qx)
    # knuckle guard: segments between the knuckles, a rib across, perimeter stitch
    fp = guard_footprint(q)
    in_guard = dors & (fp < 0.5) & (qz > 3.0)
    gsel = idx[in_guard]
    mat[gsel] = MAT["guard"]
    hg = np.zeros(len(idx))
    for e in EDGES[1:4]:
        hg += groove(qx - e, 0.9, 0.55) * sstep(0.0, -1.5, fp)
    hg += groove(qy - (line - 9.0), 0.35, 0.45) * sstep(0.0, -2.0, fp)
    height[idx] += np.where(in_guard, hg, 0.0)
    gnear = dors & (np.abs(fp + 1.8) < 2.5) & (qz > 2.0)
    cand = idx[gnear]
    closer = np.abs(fp[gnear] + 1.8) < np.abs(seam_d[cand])
    seam_d[cand[closer]] = (fp + 1.8)[gnear][closer]
    seam_a[cand[closer]] = (qx + qy)[gnear][closer]
    # panel seams on the back: two lines from the guard to the cuff seam
    for xs_ in (-21.0, 17.0):
        on = dors & (qy > -10.0) & (qy < line - 15.0)
        sub = np.zeros(n, dtype=bool)
        sub[idx[on]] = True
        seam(sub, (qx - xs_ - 0.06 * (qy - 40.0))[on], qy[on], 0.30, 0.45)
    # palm: leather, a saddle patch from the thumb's web onto the index base and a heel patch
    mat[idx[palmar & (qy > -8.0)]] = MAT["leather"]
    saddle = sd_ellipsoid(np.stack([qx, qy, np.zeros_like(qx)], 1), np.array([24.0, 70.0, 0.0]),
                          np.array([20.0, 30.0, 50.0]))
    heel = sd_ellipsoid(np.stack([qx, qy, np.zeros_like(qx)], 1), np.array([-24.0, 26.0, 0.0]),
                        np.array([17.0, 24.0, 50.0]))
    for sd in (saddle, heel):
        insd = palmar & (sd < 0)
        mat[idx[insd]] = MAT["patch"]
        height[idx] += np.where(palmar, 0.6 * sstep(0.8, -0.8, sd) + groove(sd, 0.25, 0.4), 0.0)
        nearp = palmar & (np.abs(sd + 1.7) < 2.5)
        cand = idx[nearp]
        closer = np.abs(sd[nearp] + 1.7) < np.abs(seam_d[cand])
        seam_d[cand[closer]] = (sd + 1.7)[nearp][closer]
        seam_a[cand[closer]] = (qx * 0.7 + qy)[nearp][closer]
    # palm creases (life lines read through thin leather, softened)
    for a0, b0, c0 in ((0.0, 1.0, -84.0), (-0.45, 1.0, -60.0), (0.55, 1.0, -62.0)):
        dd = (a0 * qx + b0 * qy + c0) / math.hypot(a0, b0)
        height[idx] += np.where(palmar & (qx < 30) & (qx > -40), groove(dd, 0.25, 0.8), 0.0)
    # cuff: the seam where the hand meets the cuff, neoprene from there back, the hem stitch
    cuff = qy < -12.0
    mat[idx[cuff]] = MAT["cuff"]
    sub = np.zeros(n, dtype=bool)
    sub[idx] = True
    seam(sub, qy + 12.0, np.arctan2(qz, qx + 2.0) * 30.0, 0.40, 0.5)
    hem = cuff & (qy < -50.0)
    sub = np.zeros(n, dtype=bool)
    sub[idx[hem]] = True
    seam(sub, (qy + 58.0)[hem], (np.arctan2(qz, qx + 2.0) * 30.0)[hem], 0.12, 0.5)
    # elastic gathers round the cuff
    ang = np.arctan2(qz + 1.0, qx + 2.0)
    height[idx] += np.where(cuff & (qy > -50), 0.18 * np.sin(ang * 26.0) * sstep(-14, -22, qy) * sstep(-48, -40, qy), 0.0)

    # ---- strap and tab
    sel = (reg == REGIONS.index("strap"))
    idx = np.where(sel)[0]
    q = p[idx]
    mat[idx] = MAT["strap"]
    for edge, sgn in ((STRAP[0] + 1.6, 1.0), (STRAP[1] - 1.6, -1.0)):
        sub = np.zeros(n, dtype=bool)
        sub[idx] = True
        dd = (q[:, 1] - edge) * sgn
        near = np.abs(dd) < np.abs(seam_d[idx])
        seam_d[idx[near]] = dd[near]
        seam_a[idx[near]] = (np.arctan2(q[:, 2], q[:, 0] + 2.0) * 36.0)[near]
    sel = (reg == REGIONS.index("tab"))
    idx = np.where(sel)[0]
    mat[idx] = MAT["tab"]
    q = p[idx]
    ang = np.arctan2(q[:, 2] + 1.0, q[:, 0] + 2.0)
    # moulded grip ridges at the tab's free (little-finger) end
    free = sstep(1.95, 2.35, ang)
    height[idx] += 0.35 * np.clip(np.sin(ang * 60.0), 0, 1) * free

    # ---- sleeve: compression wrinkles above the cuff, underside seam
    sel = sleeve
    idx = np.where(sel)[0]
    q = p[idx]
    mat[idx] = MAT["sleeve"]
    ang = np.arctan2(q[:, 2] + 1.0, q[:, 0] + 2.0)
    yy = q[:, 1]
    wr = np.exp(-((yy + 76.0) / 12.0) ** 2)
    height[idx] += 0.55 * wr * np.sin(ang * 5.0 + np.sin(yy * 0.4) * 1.3) * np.sin(yy * 0.55 + ang * 2.0)
    height[idx] += 0.35 * np.sin(yy * 0.09 + ang * 3.0) * np.clip((-yy - 90.0) / 60.0, 0, 1) * np.sin(ang * 2.0 + 0.4)
    under = rad_under = np.abs(np.angle(np.exp(1j * (ang + np.pi / 2)))) * 40.0
    sub = np.zeros(n, dtype=bool)
    sub[idx] = True
    seam(sub, np.abs(np.angle(np.exp(1j * (ang + np.pi / 2)))) * 40.0 - 1.4, yy, 0.30, 0.45)
    mat[(reg == REGIONS.index("cuff_in")) | (reg == REGIONS.index("sleeve_in"))] = MAT["hidden"]

    # displace along the (snapped surface's) normal
    disp_sel = glove | sleeve | (reg == REGIONS.index("tab"))
    co_new = p.copy()
    co_new[disp_sel] += nrm[disp_sel] * height[disp_sel, None]
    high.data.vertices.foreach_set("co", (co_new / 1000.0).ravel())
    high.data.update()
    return mat, seam_d, seam_a, height


HMAT, HSEAM_D, HSEAM_A, HHEIGHT = detail(high)
log("high: details done")


# ============================================================================= geo review: clay, wire, deformation tests

FIST = {"thumb_01": (-20.0, 0.0, 28.0), "thumb_02": (-35.0, 0, 0), "thumb_03": (-40.0, 0, 0)}
for f, (a, b, c) in zip(FINGERS, ((82, 95, 55), (85, 98, 58), (88, 98, 58), (90, 95, 55))):
    FIST.update({f + "_01": (-a, 0, 0), f + "_02": (-b, 0, 0), f + "_03": (-c, 0, 0)})
PISTOL = {"wrist": (8.0, 0, -12.0), "thumb_01": (-18.0, 0.0, 30.0), "thumb_02": (-20.0, 0, 0), "thumb_03": (-25.0, 0, 0),
          "index_01": (-28.0, 0, 3.0), "index_02": (-42.0, 0, 0), "index_03": (-18.0, 0, 0)}
for f, (a, b, c) in zip(FINGERS[1:], ((72, 88, 45), (76, 90, 45), (80, 88, 42))):
    PISTOL.update({f + "_01": (-a, 0, 0), f + "_02": (-b, 0, 0), f + "_03": (-c, 0, 0)})


def pose_test(arm, pose):
    for pb in arm.pose.bones:
        pb.rotation_mode = "XYZ"
        pb.rotation_euler = (0, 0, 0)
    for k, (ax, ay, az) in pose.items():
        pb = arm.pose.bones[k + "_R"]
        pb.rotation_euler = (math.radians(ax), math.radians(ay), math.radians(az))
    bpy.context.view_layer.update()


if STAGE == "geo":
    if RENDER:
        clay_scene()
        cam = scene.camera
        cam.data.lens = 60
        tgt = (0.005, 0.06, 0.0)
        hv = {"top": (0.03, 0.03, 0.36), "palm": (0.03, 0.03, -0.36), "thumb": (0.18, 0.16, 0.14),
              "front": (0.05, 0.40, 0.08), "radial": (0.36, 0.05, 0.02), "sleeve": (-0.2, -0.25, 0.25)}
        low.hide_render = True
        if "--no-high-render" not in args:
            clay_views([high], "high", hv, target=tgt, samples=16)
        high.hide_render = True
        arm = make_armature("FPHands", [("_R", Matrix.Identity(4), False)])
        low.hide_render = False
        mod = low.modifiers.new("arm", "ARMATURE")
        mod.object = arm
        low.parent = arm
        wo = wire_overlay(low)
        wo.modifiers.clear()
        wm = wo.modifiers.new("arm", "ARMATURE")
        wm.object = arm
        w2 = wo.modifiers.new("w", "WIREFRAME")
        w2.thickness = 0.00035
        w2.use_replace = True
        wo.parent = arm
        for pname, pose in (("fist", FIST), ("pistol", PISTOL)):
            pose_test(arm, pose)
            clay_views([low], "pose_" + pname, {"a": (0.10, 0.0, 0.30), "b": (0.30, 0.10, -0.05), "c": (-0.25, 0.25, 0.1)},
                       target=(0.0, 0.07, -0.02), samples=12)
    if "--save-blend" in args:
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(GEO_DIR, "geo.blend"))
    log("geo done")
    sys.exit(0)

"""
FPHands v2: first-person gloved hands with forearm sleeves (art pipeline v2, Phase B task B2). Original
design: no manufacturer names, marks or logos (DECISIONS 41). Run through make.py (one entry point); this
is its Blender stage:

    <blender python> -I build.py <repo root> --out <dir> [--stage geo|export] [--size 2048] [--subdiv 3]
        [--no-render] [--weapons all|A,B]

geo     anatomy, low (game) and high (bake) meshes, armature, skin weights and UVs; triangle counts,
        texel density, the posed joint check over every pose in HandPoses.json, clay views.
export  geo, then writes <out>/FPHands.fbx and FPHands.rig.json (bones identical to the shipped rig,
        asserted), <out>/bake/bake.blend (the right hand split into bake parts, *_low, with their
        *_high pieces and the stitched-on panels as floaters, built through hp_sdf), and
        <out>/bake/attrs.npz (per high vertex: construction label, seam distance and phase, height,
        glove contact over every weapon pose) for labels.py.

What v2 changes from the v1 builder (tools/art/blender/build_hands.py, kept for reference):
  - Sleeve: a real hem. The ranger-green sleeve now goes OVER the glove's cuff (brief: the hem overlaps the
    cuff by 10 to 20 mm) with a rolled, turned-in edge 3.4 mm thick, a 16 mm hem band, a cuff tab on the
    ulnar side, four stacked folds 40 to 120 mm above the hem that break the silhouette, and a closed,
    tapered elbow end: no open tube edge exists anywhere on the mesh.
  - Glove: neoprene cuff shortened to 46 mm past the wrist joint and tapered; 23 mm strap.
  - Skin weights: the joint blends are offset dorsal / palmar so a bent knuckle keeps its volume (the
    collapse is measured per pose in HandPoses.json, posed / rest triangle area).
  - High: stitched-on panels (knuckle guard segments and bridge, finger-back pads with accordion ribs,
    palm saddle and heel patches, the strap tab) are real solids built through hp_sdf (filleted,
    edge-broken, vents cut) laid on the fabric as floaters, so their edges, flanges and gaps bake.
  - Maps: bake_masks.py + compose.py + textile.py (stitches, grip print, ripstop, abrasion, grime).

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
import tempfile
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
RENDER = "--no-render" not in args
NAME = "FPHands"
TAG = "[%s v2]" % NAME
# everything goes to --out (a scratch directory); make.py copies the finished files into the repository
OUT_DIR = os.path.abspath(opt("--out", os.path.join(tempfile.gettempdir(), "fphands_v2")))
GEO_DIR = os.path.join(OUT_DIR, "geo")
BAKE_DIR = os.path.join(OUT_DIR, "bake")
REPO_BLENDER = os.path.join(ROOT, "tools", "art", "blender")
if REPO_BLENDER not in sys.path:
    sys.path.insert(0, REPO_BLENDER)
for d in (OUT_DIR, GEO_DIR, BAKE_DIR):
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
# knuckle size per finger: real hands are not four copies of one finger
KNUCKLE_SCALE = {"index": 1.05, "middle": 1.1, "ring": 0.95, "pinky": 0.85}
REST_FLEX = 4.0                         # degrees per finger joint in the bind pose (a relaxed hand is never flat)
FLAT = 0.86                             # finger section height / width
THUMB_CMC = np.array([19.0, 17.0, -13.0])
THUMB_LEN = (44.0, 31.0, 27.0)
THUMB_R = ((13.0, 11.6), (11.6, 10.9), (10.9, 9.9))
THUMB_DIRS = [np.array(v, float) for v in ((0.74, 0.60, -0.30), (0.62, 0.76, -0.18), (0.50, 0.86, -0.12))]
THUMB_NAIL = np.array([0.80, -0.05, 0.60])
FOREARM_HEAD_Y = -250.0
WRIST_TAIL_Y = 30.0
CUFF_END = -46.0                        # the glove's cuff ends 46 mm past the wrist joint, under the sleeve's hem
STRAP = (-29.0, -6.0)                   # 23 mm hook-and-loop strap on the cuff
SLEEVE_Y = (-33.0, -262.0)              # the sleeve's hem edge (over the cuff) to its closed elbow end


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


CUFF_TABLE = ([-50, -30, -12, 0, 14], [36.5, 35.0, 34.0, 33.0, 33.0], [25.0, 24.0, 22.8, 21.5, 21.0])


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
        # the shaft narrows between the joints (the glove pulls in over the bone's waist)
        mid = (a + b) / 2
        di = di + 0.45 * np.exp(-(((p - mid) @ along) / (0.30 * L)) ** 2) * np.exp(-((p - mid) @ lat / radii[i][0]) ** 2 * 0.3)
        d = di if d is None else smin(d, di, 1.5)
        if i < 2:
            # the joint's condyles: a little wider than the shafts and a rounded knuckle on the back
            j = pts[i + 1]
            jr = radii[i][1]
            bump = sd_ellipsoid(p, j + dors * (0.28 * jr) - along * 0.5,
                                np.array([0.96 * jr, (4.6 if i == 0 else 3.6) * KNUCKLE_SCALE[f], 0.78 * jr]),
                                frame=(lat, along, dors))
            d = smin(d, bump, 1.6)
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


# the low's knuckle guard bulk; the segments themselves are hp_sdf floaters. Round 1: 4.6 mm (was 3.6) under
# segments that stand 5.6 mm proud (brief: 4 to 6), and the flex gaps between the segments cut into the low
# (GUARD_GAP deep at the finger columns), so the guard breaks the hand's outline at hip, not only in the normals
GUARD_T = 4.6
GUARD_GAP = 1.8


def guard_gaps(x):
    g = np.zeros_like(x)
    for e in ((MCP["index"][0] + MCP["middle"][0]) / 2, (MCP["middle"][0] + MCP["ring"][0]) / 2,
              (MCP["ring"][0] + MCP["pinky"][0]) / 2):
        g += GUARD_GAP * np.exp(-((x - e) / 1.6) ** 2)
    return g


def guard_bulk_footprint(p):
    """The low's guard bulk (round 2): the footprint from 17.5 mm behind the knuckle line to the line itself,
    so the bulk ramps up under the segments' back edge and is down to a third at the knuckle ring (the
    segments' front, 4 mm past the line, stands proud in the normal map: a full-height bulk there made a
    cliff and a spike over the little finger between the knuckle ring and the fingers' first rings)."""
    x, y = p[:, 0], p[:, 1]
    yr = y - knuckle_line(x) + 8.75
    qx = np.abs(x + 2.0) - (37.0 - 5.0)
    qy = np.abs(yr) - (8.75 - 5.0)
    return np.sqrt(np.maximum(qx, 0) ** 2 + np.maximum(qy, 0) ** 2) + np.minimum(np.maximum(qx, qy), 0) - 5.0


def sd_glove(p, guard=True):
    base = sd_base(p)
    d = smin(base, sd_thumb(p), 7.0)
    for f in FINGERS:
        d = np.minimum(d, smin(base, sd_finger(p, f), 5.0))
    if guard:
        # the gaps only through the segments (in front of the bridge, kd > -11)
        gap = guard_gaps(p[:, 0]) * sstep_np(-13.0, -10.0, p[:, 1] - knuckle_line(p[:, 0]))
        # round 2: the bulk ramps up over 5.5 mm at its back and its ends instead of standing on a 4.6 mm wall:
        # the low's outline turned 45 degrees at the wall's top and foot (the guard-edge facets of 1.5 to 1.65
        # px in the WaspVK9 and Bastion12 frames); the segments' crisp edges are the floaters' (normal map)
        fp = guard_bulk_footprint(p)
        ramp = sstep_np(2.0, -3.5, fp)
        g = np.maximum(np.maximum(d - (GUARD_T - gap) * ramp, fp - 2.0), 3.0 - p[:, 2])
        d = smin(d, g, 1.2)
    return d


def sstep_np(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3 - 2 * t)


# the sleeve over the cuff: its hem's inner layer clears the cuff by 1.2 to 1.7 mm
SLEEVE_TABLE = ([-266, -200, -150, -100, -70, -50, -30],
                [53.0, 51.0, 48.0, 45.0, 42.5, 41.0, 40.5],
                [44.0, 42.0, 39.0, 35.0, 31.5, 30.0, 29.5])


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
MAIN_Y = [-46.0, -37.0, -27.5, -17.0, -6.0, 3.0, 10.0, 21.0, 31.0, 42.0, 52.0, 60.0]
rings = []
# round 1: the cuff's turned-in lip (two inner bands, 144 triangles) is gone. The sleeve's hem covers the cuff's
# end by 13 mm and both are skinned 100 % to the forearm there, so the inside of the cuff is never seen; the cuff
# ends in its rolled edge (one band) and the triangles go to the fingers and the sleeve's folds.
# round 2: the rolled edge's band goes too (72 triangles to the guard's ramp): the cuff ends in an open
# edge 13 mm up inside the sleeve's hem, never in view (listed in the gate's open-edge report)
lip = []
for i, pts in enumerate(lip):
    rings.append(add_ring(pts, chain="main", s=float(pts[:, 1].mean()), inner=True))
for y in MAIN_Y:
    blend = float(np.clip((y - 10.0) / 45.0, 0, 1)) ** 0.8
    rings.append(add_ring(main_ring(y, blend), chain="main", s=y))
# rings that follow the knuckle line: behind the guard, the guard's back edge, and the knuckle ring itself
# round 2: three rings over the bulk's ramp (its foot, middle and top), was two over a wall
for back in (20.0, 16.5, 13.0):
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
        inner = a < len(lip)
        CAGE.face((ra[i], ra[j], rb[j], rb[i]), col=i, part="main", region="cuff_in" if inner else "glove",
                  side=side_of_col(i, NRING), ring=a)

# the thumb's hole: columns B1-B0 (34), B0-R (35) and R-T0 (0) over the three rows from y=21 to y=52
r21 = len(lip) + MAIN_Y.index(21.0)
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


FR16 = 16                               # round 1: finger and thumb sections have 16 sides (brief section 5)


def tube_rings(name, specs, radius_guess, nside=FR16):
    """Rings along a finger or the thumb. specs: (s_top, s_bottom) per ring; vertex k sits at angle
    2 pi k / nside from the lateral (thumb-side) axis towards the back of the hand."""
    out = []
    for st, sb in specs:
        pts, dirs = [], []
        for k in range(nside):
            th = 2 * np.pi * k / nside
            s = (st + sb) / 2 + (st - sb) / 2 * math.sin(th)
            c, al, lat, dors = chain_point(name, s)
            d = math.cos(th) * lat + math.sin(th) * dors
            pts.append(c)
            dirs.append(d)
        pts, _ = cast(sd_glove, np.array(pts), np.array(dirs), tmax=radius_guess * 3.0, step=0.25)
        out.append(add_ring(pts, chain=name, s=float((st + sb) / 2)))
    return out


def bridge_12_16(ra, rb, part):
    """The band from a 12-vertex base ring (the knuckle ring's columns, or the thumb's hole) to the first
    16-sided ring: quads where the vertices line up by angle, a triangle where the 16 ring gains a vertex
    (four triangles round the band, two on the back and two on the palm side)."""
    na, nb = len(ra), len(rb)
    ta = [360.0 * i / na for i in range(na + 1)]
    tb = [360.0 * j / nb for j in range(nb + 1)]
    i = j = 0
    while i < na or j < nb:
        A0, B0 = ra[i % na], rb[j % nb]
        mid = (ta[i] + tb[j]) / 2
        lab = dict(part=part, region="glove", side="dorsal" if mid < 180.0 else "palmar", ring=0, col=j % nb)
        if i < na and j < nb and abs(ta[i + 1] - tb[j + 1]) <= abs(ta[i] - tb[j + 1]):
            CAGE.face((A0, ra[(i + 1) % na], rb[(j + 1) % nb], B0), **lab)
            i, j = i + 1, j + 1
        elif j < nb:
            CAGE.face((A0, rb[(j + 1) % nb], B0), **lab)
            j += 1
        else:
            CAGE.face((A0, ra[(i + 1) % na], B0), **lab)
            i += 1


def cap(ring, name, s_tip):
    """Close a 2m+2 vertex ring with an (m-1) x 2 quad grid over the tip, rounded: the middle row is cast
    along the finger onto the field, so the tip is a dome, not a flat lid."""
    nside = len(ring)
    m = (nside - 2) // 2
    c, al, lat, dors = chain_point(name, s_tip)
    top = [ring[1 + i] for i in range(m)]
    bot = [ring[nside - 1 - i] for i in range(m)]
    mid = [ring[0]]
    for i in range(1, m - 1):
        p = (CAGE.co[top[i]] + CAGE.co[bot[i]]) / 2
        q = cast(sd_glove, p[None], al[None], tmax=20.0, step=0.2)[0][0]
        mid.append(CAGE.add(q, chain=name, s=float(s_tip), tip=True))
    mid.append(ring[m + 1])
    for i in range(m - 1):
        CAGE.face((top[i], top[i + 1], mid[i + 1], mid[i]), col=i, part=name, region="glove", side="dorsal", ring=99)
        CAGE.face((mid[i], mid[i + 1], bot[i + 1], bot[i]), col=m + 1 + i, part=name, region="glove", side="palmar", ring=99)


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
    # round 1: 16-sided rings at the stations that carry the shape (brief section 5): the slanted exit from
    # the palm, the proximal shaft's waist, three loops over the PIP (before, on the knuckle peak, after), the
    # middle shaft's waist, two over the DIP and a two-ring tip wrap before the domed cap
    # round 2: the exit ring's palm side and the waist ring's are kept 4.5 mm apart: on the short pinky the
    # waist (0.58 L1 = 19 mm) sat behind the exit (22 mm), four palm-side faces folded over (the 430-texel
    # pinch in the bake at the pinky's palmar root)
    b0 = min(22.0, 0.5 * L1 + 3.0)
    b1 = max(0.58 * L1, b0 + 4.5)
    specs = [(8.0, b0), (0.55 * L1, b1), (L1 - 4.5, L1 - 4.0), (L1, L1), (L1 + 4.0, L1 + 4.5),
             (L1 + 0.5 * L2, L1 + 0.5 * L2), (L1 + L2 - 3.5, L1 + L2 - 3.5), (L1 + L2 + 3.0, L1 + L2 + 3.0),
             (L1 + L2 + L3 - 1.25 * rtip, L1 + L2 + L3 - 1.25 * rtip),
             (L1 + L2 + L3 - 0.55 * rtip, L1 + L2 + L3 - 0.55 * rtip)]
    tube = tube_rings(name, specs, WIDTH[name] / 2)
    bridge_12_16(base, tube[0], name)
    for a in range(len(tube) - 1):
        for i in range(FR16):
            j = (i + 1) % FR16
            CAGE.face((tube[a][i], tube[a][j], tube[a + 1][j], tube[a + 1][i]), col=i, part=name, region="glove",
                      side=side_of_col(i, FR16), ring=a + 1)
    cap(tube[-1], name, L1 + L2 + L3)

log("cage: thumb")
Lm, Lp, Ld = THUMB_LEN
tspecs = [(33.0, 29.0), (39.0, 38.0), (Lm + 1.0, Lm + 1.0), (Lm + 0.5 * Lp, Lm + 0.5 * Lp), (Lm + Lp - 3.0, Lm + Lp - 3.0),
          (Lm + Lp + 3.0, Lm + Lp + 3.0), (Lm + Lp + 0.45 * Ld, Lm + Lp + 0.45 * Ld),
          (Lm + Lp + Ld - 1.25 * THUMB_R[2][1], Lm + Lp + Ld - 1.25 * THUMB_R[2][1]),
          (Lm + Lp + Ld - 0.55 * THUMB_R[2][1], Lm + Lp + Ld - 0.55 * THUMB_R[2][1])]
trings = tube_rings("thumb", tspecs, 12.0)
# match the hole to the first thumb ring: best rotation and direction (compared on its 12 even angles)
first12 = np.array([CAGE.co[trings[0][int(round(k * FR16 / 12.0)) % FR16]] for k in range(12)])
hp = np.array([CAGE.co[i] for i in hole])
best = None
for rev in (False, True):
    order = hole[::-1] if rev else hole
    pts = hp[::-1] if rev else hp
    for r in range(12):
        cost = float(np.sum((np.roll(pts, -r, 0) - first12) ** 2))
        if best is None or cost < best[0]:
            best = (cost, list(np.roll(order, -r)))
hole_ring = best[1]
bridge_12_16(hole_ring, trings[0], "thumb")
for a in range(len(trings) - 1):
    for i in range(FR16):
        j = (i + 1) % FR16
        CAGE.face((trings[a][i], trings[a][j], trings[a + 1][j], trings[a + 1][i]), col=i, part="thumb", region="glove",
                  side=side_of_col(i, FR16), ring=a + 1)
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


SLEEVE_N = 24                           # round 2: 24 sides again (28 in round 1): the triangles go to the folds' shoulders


def sleeve_dirs():
    ang = np.arange(SLEEVE_N) * 2 * np.pi / SLEEVE_N
    return np.outer(np.cos(ang), [1.0, 0, 0]) + np.outer(np.sin(ang), [0, 0, 1.0])


def _ss(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3 - 2 * t)


# Stacked compression folds where the sleeve bunches above the hem (brief section 4: 3 to 5 folds 3 to 6 mm
# deep, breaking the silhouette by 2 to 4 mm, placed differently on each side): (y of the crest, depth mm,
# angle of the fullest side (0 thumb side, pi/2 back of the forearm), how far round the arm it runs (1 all
# the way), tilt mm per radian, wobble mm). Round 1: the low's rings follow each fold's crest and trough line
# (FOLD_RINGS), so the folds are geometry, not only normal map; the first four are the modelled ones, the
# rest (shallow, up the forearm) live in the high and the normal map. The left arm (the support arm) gets
# its own set, SLEEVE_FOLDS_L: other depths, other fullest sides and a long diagonal fold up the forearm.
# The modelled folds' depths were cut by a fifth after the first 1K run: with one crest and one trough ring
# per fold the outline turned 25 degrees at a crest, 1.6 px of facet in the CorvinAR7 and Bastion12 frames.
SLEEVE_FOLDS = ((-62.0, 2.8, 2.7, 0.85, 1.0, 1.0), (-83.0, 3.1, 1.3, 0.95, -0.9, 0.9), (-105.0, 2.6, 3.9, 0.75, 1.1, 1.0),
                (-131.0, 2.4, 0.5, 0.7, -0.8, 0.8), (-160.0, 2.2, 2.0, 0.55, 6.0, 1.5),
                (-188.0, 1.8, 4.0, 0.5, -5.0, 1.5), (-216.0, 1.5, 1.0, 0.5, 4.0, 1.5))
SLEEVE_FOLDS_L = ((-62.0, 2.3, 3.5, 0.7, -0.9, 0.8), (-83.0, 2.8, 2.1, 1.0, 1.1, 1.0), (-105.0, 2.1, 0.8, 0.6, -0.8, 0.9),
                  (-131.0, 2.9, 2.6, 0.9, 2.6, 0.6), (-160.0, 2.2, 2.0, 0.55, 6.0, 1.5),
                  (-188.0, 1.8, 4.0, 0.5, -5.0, 1.5), (-216.0, 1.5, 1.0, 0.5, 4.0, 1.5))
N_FOLD_RINGS = 4
FOLD_TROUGH = 8.5                       # mm from a crest to the trough behind it
# long creases where the sleeve hangs from the elbow: (angle, depth mm, y start, y end)
SLEEVE_CREASES = ((0.9, 0.9, -230.0, -70.0), (2.3, 0.7, -215.0, -90.0), (4.0, 0.8, -240.0, -80.0),
                  (5.3, 0.6, -200.0, -100.0))
SLEEVE_HEM = (SLEEVE_Y[0] - 1.6, -50.0)  # the hem band's outer face: from its rolled edge to its stitch line


def fold_crest_y(fold, ang):
    yc, dep, ph, ext, tilt, wob = fold
    da = np.angle(np.exp(1j * (ang - ph)))
    return yc + tilt * da + wob * np.sin(2.0 * ang + yc)


def sleeve_folds(y, ang, folds=SLEEVE_FOLDS):
    """Outward offset (mm) of the sleeve's folds at (y, angle)."""
    out = np.zeros_like(y)
    for fold in folds:
        yc, dep, ph, ext, tilt, wob = fold
        da = np.angle(np.exp(1j * (ang - ph)))
        around = np.clip(1.0 - np.abs(da) / (np.pi * ext), 0, 1) ** 0.7
        yy = fold_crest_y(fold, ang)
        out += dep * (0.25 + 0.75 * around) * (np.exp(-((y - yy) / 4.6) ** 2) - 0.35 * np.exp(-((y - yy + FOLD_TROUGH) / 4.0) ** 2))
    return out


def sd_sleeve_detail(p, folds=SLEEVE_FOLDS):
    """The sleeve with its slack: a hem band a little fuller than the cloth above it, the stacked folds,
    a soft swell over the forearm muscle."""
    y = p[:, 1]
    ang = np.arctan2(p[:, 2] + 1.0, p[:, 0] + 2.0)
    swell = 1.2 * np.exp(-((y + 160.0) / 40.0) ** 2) * (1 + 0.5 * np.sin(2 * ang + 0.7))
    band = 0.5 * _ss(SLEEVE_HEM[1] - 2.0, SLEEVE_HEM[1] + 2.0, y)
    crease = np.zeros_like(y)
    for a0, dep, y0, y1 in SLEEVE_CREASES:
        da = np.angle(np.exp(1j * (ang - a0 - 0.004 * (y - y0))))
        crease += dep * np.exp(-(da / 0.07) ** 2) * _ss(y0, y0 + 25.0, y) * (1 - _ss(y1 - 25.0, y1, y))
    return sd_sleeve(p) - swell - band - sleeve_folds(y, ang, folds) + crease


def sleeve_ring(y, offset=0.0, scale=1.0, folds=SLEEVE_FOLDS):
    """One ring of the sleeve: y a number, or one y per direction (a ring along a fold's crest line)."""
    dirs = sleeve_dirs()
    yv = np.broadcast_to(np.asarray(y, float), (SLEEVE_N,))
    c = np.stack([np.full(SLEEVE_N, -2.0), yv, np.full(SLEEVE_N, -1.0)], 1)
    pts, _ = cast(functools.partial(sd_sleeve_detail, folds=folds), c, dirs, tmax=80.0, step=0.5)
    return c + (pts - c) * scale + offset * dirs


SLEEVE_ANG = np.arctan2(sleeve_dirs()[:, 2], sleeve_dirs()[:, 0])
# rings: the hem (inner layer's free end, inner layer, the rolled lip, the outer edge, the band's stitch
# line), then each modelled fold's crest and trough line, the forearm, and a taper into a closed elbow end
HEM_RINGS = ((SLEEVE_HEM[1] + 3.0, -3.6, "sleeve_in"), (SLEEVE_Y[0] - 1.2, -3.4, "sleeve_in"),
             (SLEEVE_Y[0] + 0.4, -1.7, "sleeve"), (SLEEVE_Y[0] - 1.6, 0.0, "sleeve"))
SLEEVE_TAIL_Y = [-152.0]                # round 2: the -246 ring is gone (always out of frame, fp_anim_check)
FOLD_SHOULDER = 2.2                     # round 2: each modelled fold's crest is two rings 4.4 mm apart (a crest
                                        # on one ring turned the outline 35 to 41 degrees: 1.4 px facets)


def sleeve_ring_specs(folds):
    """(y per direction, offset, scale) for every sleeve ring after the hem rings."""
    out = [(np.full(SLEEVE_N, SLEEVE_HEM[1]), 0.0, 1.0)]
    for fold in folds[:N_FOLD_RINGS]:
        yc = fold_crest_y(fold, SLEEVE_ANG)
        out.append((yc + FOLD_SHOULDER, 0.0, 1.0))
        out.append((yc - FOLD_SHOULDER, 0.0, 1.0))
        out.append((yc - FOLD_TROUGH, 0.0, 1.0))
    for y in SLEEVE_TAIL_Y:
        out.append((np.full(SLEEVE_N, y), 0.0, 1.0))
    out.append((np.full(SLEEVE_N, -256.0), 0.0, 0.80))
    return out


def sleeve_rings_points(folds):
    pts = [sleeve_ring(y, off, folds=folds) for y, off, reg in HEM_RINGS]
    pts += [sleeve_ring(y, off, sc, folds=folds) for y, off, sc in sleeve_ring_specs(folds)]
    return pts


for _a, _b in zip(sleeve_ring_specs(SLEEVE_FOLDS)[:-1], sleeve_ring_specs(SLEEVE_FOLDS)[1:]):
    assert (_a[0] - _b[0]).min() > 3.0, "sleeve rings cross (R)"
for _a, _b in zip(sleeve_ring_specs(SLEEVE_FOLDS_L)[:-1], sleeve_ring_specs(SLEEVE_FOLDS_L)[1:]):
    assert (_a[0] - _b[0]).min() > 3.0, "sleeve rings cross (L)"
SL_PTS_R = sleeve_rings_points(SLEEVE_FOLDS)
SL_PTS_L = sleeve_rings_points(SLEEVE_FOLDS_L)
sl = []
LEFT_CO = {}                            # cage index -> the left arm's position (hand frame, before the mirror)
for r, (pr, pl) in enumerate(zip(SL_PTS_R, SL_PTS_L)):
    inner = r < len(HEM_RINGS) and HEM_RINGS[r][2] == "sleeve_in"
    ys = float(pr[:, 1].mean())
    ids = add_ring(pr, chain="sleeve", s=ys, inner=inner)
    for i, q in zip(ids, pl):
        LEFT_CO[i] = q
    sl.append(ids)
for a in range(len(sl) - 1):
    for i in range(SLEEVE_N):
        j = (i + 1) % SLEEVE_N
        reg = "sleeve_in" if a == 0 else "sleeve"
        CAGE.face((sl[a][i], sl[a][j], sl[a + 1][j], sl[a + 1][i]), col=i, part="sleeve",
                  region=reg, side="sleeve", ring=a)
# the elbow end: closed, a shallow dome (it is never meant to be seen; fp_anim_check keeps it out of frame)
_end = SL_PTS_R[-1].mean(0) + np.array([0.0, -5.0, 0.0])
end_c = CAGE.add(_end, chain="sleeve", s=-261.0)
LEFT_CO[end_c] = SL_PTS_L[-1].mean(0) + np.array([0.0, -5.0, 0.0])
for i in range(SLEEVE_N):
    j = (i + 1) % SLEEVE_N
    CAGE.face((sl[-1][i], sl[-1][j], end_c), col=i, part="sleeve", region="sleeve_in", side="sleeve", ring=98)

# the sleeve's cuff tab: a 2 mm flap, 23 mm across the hem band and 56 mm round it on the ulnar side
STAB_A = np.linspace(1.55, 3.00, 5)          # angle round the arm (pi/2 the back, pi the ulnar side)
STAB_Y = np.linspace(-37.5, -59.5, 4)


def sleeve_tab_grid(folds):
    st_top, st_bot = [], []
    for y in STAB_Y:
        c = np.array([-2.0, y, -1.0])
        dirs = np.stack([np.cos(STAB_A), np.zeros_like(STAB_A), np.sin(STAB_A)], 1)
        pts, _ = cast(functools.partial(sd_sleeve_detail, folds=folds), np.tile(c, (len(STAB_A), 1)), dirs, tmax=80.0, step=0.5)
        st_top.append(pts + 2.3 * dirs)
        st_bot.append(pts + 0.25 * dirs)
    st_top, st_bot = np.array(st_top), np.array(st_bot)
    for (a, b), (da, db) in (((0, 0), (1, 1)), ((0, -1), (1, -2)), ((-1, 0), (-2, 1)), ((-1, -1), (-2, -2))):
        for g in (st_top, st_bot):
            g[a, b] = g[a, b] * 0.55 + (g[da, b] + g[a, db]) * 0.225
    return st_top, st_bot


st_top, st_bot = sleeve_tab_grid(SLEEVE_FOLDS)
lt_top, lt_bot = sleeve_tab_grid(SLEEVE_FOLDS_L)
S_top = [[CAGE.add(st_top[i, j], chain="sleeve_tab", s=float(STAB_Y[i])) for j in range(len(STAB_A))]
         for i in range(len(STAB_Y))]
S_bot = [[CAGE.add(st_bot[i, j], chain="sleeve_tab", s=float(STAB_Y[i])) for j in range(len(STAB_A))]
         for i in range(len(STAB_Y))]
for i in range(len(STAB_Y)):
    for j in range(len(STAB_A)):
        LEFT_CO[S_top[i][j]] = lt_top[i, j]
        LEFT_CO[S_bot[i][j]] = lt_bot[i, j]
nI, nJ = len(STAB_Y), len(STAB_A)
for i in range(nI - 1):
    for j in range(nJ - 1):
        CAGE.face((S_top[i][j], S_top[i + 1][j], S_top[i + 1][j + 1], S_top[i][j + 1]), col=j, part="sleeve_tab",
                  region="sleeve_tab", side="tab", ring=i)
border = ([(0, j) for j in range(nJ)] + [(i, nJ - 1) for i in range(1, nI)] + [(nI - 1, j) for j in range(nJ - 2, -1, -1)]
          + [(i, 0) for i in range(nI - 2, 0, -1)])
for n in range(len(border)):
    (i0, j0), (i1, j1) = border[n], border[(n + 1) % len(border)]
    CAGE.face((S_top[i0][j0], S_top[i1][j1], S_bot[i1][j1], S_bot[i0][j0]), col=n, part="sleeve_tab",
              region="sleeve_tab", side="tab", ring=9)
log("cage: %d vertices, %d quads" % (len(CAGE.co), len(CAGE.faces)))


def flipped_faces():
    """Glove faces whose winding disagrees with the field's outward normal (folds)."""
    co = np.array(CAGE.co)
    out = []
    for n, (f, lab) in enumerate(zip(CAGE.faces, CAGE.flab)):
        if lab["region"] != "glove":
            continue
        pts = co[list(f)]
        nrm = np.cross(pts[2] - pts[0], pts[-1] - pts[1])   # a quad's diagonals; a triangle's two edges from p1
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
_gl = [n for n, lab in enumerate(CAGE.flab) if lab["region"] == "glove"]
for _k in np.nonzero(np.sign(d1) != sg)[0]:
    _n = _gl[_k]
    _lab = CAGE.flab[_n]
    log("  folded face %d: part %s ring %s col %s at %s" % (_n, _lab["part"], _lab.get("ring"), _lab.get("col"),
                                                          np.round(np.mean([CAGE.co[i] for i in CAGE.faces[_n]], 0), 1).tolist()))


# ============================================================================= Blender objects

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.unit_settings.system = "METRIC"
COLL = bpy.context.collection
REGIONS = ["glove", "cuff_in", "strap", "tab", "sleeve", "sleeve_in", "sleeve_tab"]
PARTS = ["main"] + FINGERS + ["thumb", "strap", "tab", "sleeve", "sleeve_tab"]


def cage_object(name):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(c / 1000.0) for c in CAGE.co], [], [list(f) for f in CAGE.faces])
    me.update()
    o = bpy.data.objects.new(name, me)
    COLL.objects.link(o)
    # face labels as integer attributes, so they survive subdivision
    for attr, values in (("region", [REGIONS.index(l["region"]) for l in CAGE.flab]),
                         ("part", [PARTS.index(l["part"]) for l in CAGE.flab]),
                         ("palmar", [1 if l["side"] == "palmar" else 0 for l in CAGE.flab])):
        a = me.attributes.new(attr, "INT", "FACE")
        a.data.foreach_set("value", values)
    me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
    return o


low = cage_object("Hand_R")
bm = bmesh.new()
bm.from_mesh(low.data)
bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
nonman = [e for e in bm.edges if len(e.link_faces) > 2]
boundary = [e for e in bm.edges if len(e.link_faces) == 1]
loose = [v for v in bm.verts if not v.link_faces]
log("low: %d edges on >2 faces, %d boundary edges, %d loose vertices" % (len(nonman), len(boundary), len(loose)))
# round 2 (review nit): every open edge by where it is; none may be on a visible border
_rl = bm.faces.layers.int.get("region")
_where = {}
for e in boundary:
    f = e.link_faces[0]
    reg_ = REGIONS[f[_rl]]
    y_ = 1000.0 * (e.verts[0].co.y + e.verts[1].co.y) / 2
    key = {"glove": "cuff end, 13 mm inside the sleeve's hem" if y_ < CUFF_END + 2.0 else "glove (VISIBLE?)",
           "strap": "strap edges, sunk 0.5 mm into the cuff", "tab": "strap tab underside, on the strap",
           "sleeve_in": "sleeve hem's inner layer, free end inside the hem", "sleeve_tab": "sleeve tab underside, on the hem",
           "sleeve": "sleeve (VISIBLE?)", "cuff_in": "cuff lip"}[reg_]
    _where[key] = _where.get(key, 0) + 1
OPEN_EDGES = _where
log("open edges: %s" % _where)
assert not any("VISIBLE" in k for k in _where), _where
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
    for loc, e, s in (((0.5, -0.3, 0.6), 14.0, 0.5), ((-0.6, 0.2, 0.2), 4.0, 0.8), ((0.0, 0.6, 0.3), 7.0, 0.4)):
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


WRIST_BAND = tuple(float(v) for v in opt("--wrist-band", "-27,30").split(","))   # round 1: was -12,14 (posed flips 607 -> 424)


def weights_for(lab, p):
    ch = lab["chain"]
    w = {}
    if ch in ("sleeve", "sleeve_tab"):
        return {"forearm": 1.0}
    if ch in ("main", "strap", "tab"):
        y = p[1]
        # v2: the forearm-to-wrist blend runs 40 mm (was 22) so a wrist at its limits with the forearm
        # twisted spreads over more rings; the cuff under the sleeve's hem (y < -28) stays on the forearm
        # with the sleeve, so the two never cross
        fa = 1.0 - sstep(WRIST_BAND[0], WRIST_BAND[1], y)
        palm = (1 - fa) * sstep(16.0, 42.0, y)
        wr = (1 - fa) - palm
        w = {"forearm": fa, "wrist": wr, "palm": palm}
        if ch == "main":
            line = knuckle_line(p[0])
            # v2: on the palm side the skin distal of the MCP joint follows the finger (0.85 at the knuckle
            # ring, 9 mm past the joint), not half of it: a gripping finger no longer pinches the palm
            pal_k = float(sstep(2.0, -8.0, p[2]))
            # round 2: on the back the fingers take over only from 8 mm behind the knuckle line, so the guard's
            # bulk (from 19.5 mm behind it) moves with the hand, rigid, and does not melt as the knuckles bend
            # (review: the Bastion12 reload guard read wavy); was from 20 mm behind
            fing = (0.5 * sstep(line - 8.0, line + 1.0, y) * (1 - pal_k)
                    + 0.85 * sstep(line - 16.0, line + 9.0, y) * pal_k)
            if fing > 0:
                for f, s in finger_share(p[0]).items():
                    w[f + "_01"] = fing * s
                w["palm"] *= (1 - fing)
                w["wrist"] *= (1 - fing)
            if p[0] > 2.0 and 2.0 < y < 75.0:
                # v2: the thenar mass follows the thumb's metacarpal further (opposition no longer folds it)
                th = float(np.clip(1.0 - (thumb_axis_dist(p) - 12.0) / 16.0, 0, 1)) * 0.85 * sstep(2.0, 14.0, y)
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
        # v2: the joint blends sit a little distal on the back of the finger (the knuckle keeps its
        # volume as it wraps) and a little proximal on the palm side (the crease folds, it does not invert)
        c_, al_, lat_, dors_ = chain_point(ch, s)
        sd = float(np.clip((p - c_) @ dors_ / (WIDTH[ch] / 2), -1, 1))
        w2 = sstep(L1 - 6.0 + 1.5 * sd, L1 + 6.0 + 1.5 * sd, s)
        w3 = sstep(L1 + L2 - 5.0 + 1.2 * sd, L1 + L2 + 5.0 + 1.2 * sd, s)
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
        if rname == "sleeve":
            # round 1: the sleeve's fold rings are not at one y; every ring has a vertex straight under the
            # arm (direction 18 of 24), so the cut runs through those
            chosen = set(v for v in verts if abs(math.atan2(v.co.x + 0.002, -(v.co.z + 0.001))) < 0.02)
        else:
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


DENSITY = {"glove": 1.0, "cuff_in": 0.3, "strap": 0.8, "tab": 1.0, "sleeve": 0.5, "sleeve_in": 0.25, "sleeve_tab": 0.6}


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


# finger back panels: (start, end) as fractions of the proximal phalanx, half width as a fraction of the
# finger's radius, corner radius (mm), skew (mm across per mm along); and where the bend split sits (mm)
PAD_CUT = {"index": (0.42, 0.84, 0.58, 4.2, 0.03), "middle": (0.38, 0.87, 0.64, 3.4, -0.02),
           "ring": (0.41, 0.85, 0.60, 4.8, 0.04), "pinky": (0.45, 0.83, 0.55, 3.0, -0.03)}
PAD_SPLIT = {"index": -1.5, "middle": 1.0, "ring": -0.5, "pinky": 0.8}

# material ids (baked, then given their finishes per texel)
MAT = {"fabric": 0, "leather": 1, "guard": 2, "pad": 3, "patch": 4, "cuff": 5, "strap": 6, "tab": 7, "sleeve": 8,
       "hidden": 9, "sleeve_hem": 10, "sleeve_tab": 11, "fourchette": 12, "tipwrap": 13, "rib": 14, "flange": 15}
CUFF_SEAM = -2.5                        # where the hand's panels meet the neoprene cuff (y, mm)


def back_seam_dist(x, y):
    """Signed distance (mm, + towards the thumb) to the back panel's radial seam: a curve from under the
    guard's radial end (16, 64) round the thumb's root to the cuff seam on the radial side (27, -2.5)."""
    t = np.linspace(0, 1, 64)[:, None]
    p0, p1, p2, p3 = (np.array(v) for v in ((16.0, 64.0), (9.0, 40.0), (12.0, 12.0), (27.0, CUFF_SEAM)))
    c = ((1 - t) ** 3) * p0 + 3 * ((1 - t) ** 2) * t * p1 + 3 * (1 - t) * t * t * p2 + t ** 3 * p3
    d = np.sqrt((x[:, None] - c[None, :, 0]) ** 2 + (y[:, None] - c[None, :, 1]) ** 2)
    k = np.argmin(d, 1)
    ref = c[np.clip(k, 0, 62)] - c[np.clip(k + 1, 1, 63)]
    side = np.sign((x - c[k, 0]) * ref[:, 1] - (y - c[k, 1]) * ref[:, 0] + 1e-9)
    return d[np.arange(len(x)), k] * -side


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
    p[glove] = snap(functools.partial(sd_glove, guard=False), p[glove], nrm[glove], reach=6.0, step=0.4)
    sn = sleeve & (p[:, 1] < SLEEVE_HEM[0] - 0.3)         # the rolled hem edge keeps its roll
    p[sn] = snap(sd_sleeve_detail, p[sn], nrm[sn], reach=4.0, step=0.4)
    n = len(p)
    height = np.zeros(n)
    mat = np.full(n, MAT["fabric"], dtype=np.float64)
    seam_d = np.full(n, 99.0)                  # mm to the nearest stitched seam (signed, + is the stitch side)
    seam_a = np.zeros(n)                       # mm along it (stitch phase)
    # round 1: the grip print's own coordinates (mm, rectified: along and round each finger and the thumb,
    # x / y on the palm) and its weight (0 to 1: faded out over the joints, at the panel edges and where one
    # part meets the next, so the print never ends on a UV island's border)
    pr_u = np.zeros(n)
    pr_v = np.zeros(n)
    pr_w = np.zeros(n)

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
        # each finger's panel cut to its own finger: lengths, widths, corner radii and a slight skew
        u0, u1, wv, cr, sk = PAD_CUT[f]
        vv = v + sk * (u - 0.63 * L1)
        rs = rect_sdf(u, vv, u0 * L1, u1 * L1, -wv * r, wv * r, cr)
        # a crowned foam panel, split once across where the finger bends over it
        # the padded panel is an hp_sdf floater (floaters()); the fabric under it is pulled in a little
        height[idx] += groove(rs, 0.25, 0.6)
        # flex creases: two on the palm side of each joint, and the fabric bunched over the back of the
        # joint in uneven, curved folds (not evenly spaced: the glove gathers where it was pulled)
        palm_side = np.sin(th) < -0.25
        rng = np.random.default_rng(FINGERS.index(f) + 3)
        for jn, jl in enumerate((L1, L1 + L2)):
            for off, dep in ((-1.4, 0.40), (1.5, 0.30)):
                height[idx] += np.where(palm_side, groove(s - jl - off - 0.6 * np.cos(th), dep, 0.5), 0.0)
            back = np.clip((np.sin(th) - 0.1) / 0.5, 0, 1)
            nf = 5 if jn == 0 else 4
            offs = np.sort(rng.uniform(-4.5, 4.0, nf))
            for off in offs:
                bow = 1.1 * np.cos(th) ** 2 + rng.uniform(-0.4, 0.4) * np.cos(th)   # the fold curves round the joint
                amp = rng.uniform(0.18, 0.38) * (1.0 - 0.6 * abs(off) / 5.0)
                w = rng.uniform(0.45, 0.8)
                height[idx] += back * amp * (np.exp(-((s - jl - off - bow) / w) ** 2)
                                             - 0.5 * np.exp(-((s - jl - off - bow - 1.1 * w) / w) ** 2))
        # leather tip cap: U seam over the back of the distal phalanx
        cap_s = L1 + L2 + L3 * (0.30 + 0.28 * (1 - np.clip(np.sin(th), 0, 1)))
        tip = (s - cap_s)
        capsel = np.sin(th) > -0.2
        subc = np.zeros(n, dtype=bool)
        subc[idx[capsel]] = True
        seam(subc, tip[capsel], rad[capsel] * th[capsel], 0.30, 0.42)
        mat[idx[(np.sin(th) < -0.2)]] = MAT["leather"]
        mat[idx[(np.abs(np.sin(th)) <= 0.2) & (side < 7.0) & (tip <= 0)]] = MAT["fourchette"]
        # round 1: the tip wrap is the palm's leather carried over the tip to a seam on the back; on the palm
        # side it stays leather (no lighter disc on the finger pad)
        mat[idx[(tip > 0) & (np.sin(th) > -0.55)]] = MAT["tipwrap"]
        # grip print: one printed panel per phalanx (glove_coyote_grip_and_magazine.jpg), plain across the
        # joint creases, faded towards the fourchettes and before the tip
        w = sstep(0.30, 0.55, -np.sin(th)) * sstep(12.0, 15.0, s)
        for jl in (L1, L1 + L2):
            w *= sstep(1.6, 3.4, np.abs(s - jl))
        w *= 1 - sstep(L1 + L2 + 0.50 * L3, L1 + L2 + 0.62 * L3, s)
        pr_u[idx] = s
        pr_v[idx] = rad * th
        pr_w[idx] = w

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
    mat[idx[palm_side]] = MAT["leather"]
    mat[idx[(s > cap_s) & (np.sin(th) > -0.55)]] = MAT["tipwrap"]
    w = sstep(0.30, 0.55, -np.sin(th)) * sstep(38.0, 41.0, s)
    for jl in (Lm, Lm + Lp):
        w *= sstep(1.6, 3.4, np.abs(s - jl))
    w *= 1 - sstep(Lm + Lp + 0.50 * Ld, Lm + Lp + 0.62 * Ld, s)
    pr_u[idx] = s
    pr_v[idx] = rad * th
    pr_w[idx] = w

    # ---- palm and back of the hand (the main loft)
    sel = glove & (part == PARTS.index("main"))
    idx = np.where(sel)[0]
    q = p[idx]
    qx, qy, qz = q[:, 0], q[:, 1], q[:, 2]
    palmar = palm_max[idx] == 1
    dors = ~palmar
    line = knuckle_line(qx)
    # knuckle guard: hp_sdf floaters (floaters()); the fabric between its segments dips into the gaps
    fp = guard_footprint(q)
    hg = np.zeros(len(idx))
    for e in EDGES[1:4]:
        hg += groove(qx - e, 0.5, 0.9) * sstep(0.0, -1.5, fp)
    height[idx] += np.where(dors, hg, 0.0)
    # the back panel: one stretch panel, its seam a curve from under the guard's radial end round the
    # thumb's root to the cuff seam (no straight parallel seams, brief), and the ulnar side seam where
    # the back meets the palm
    cb = back_seam_dist(qx, qy)
    on = dors & (qy > -3.0) & (qy < line - 14.0)
    sub = np.zeros(n, dtype=bool)
    sub[idx[on]] = True
    seam(sub, cb[on], qy[on], 0.32, 0.5)
    # palm: leather (the saddle and heel patches are hp_sdf floaters)
    mat[idx[palmar & (qy > -3.0)]] = MAT["leather"]
    # the palm's print: in the hand's own x / y, faded at the cuff seam, round the palm's sides, before the
    # finger creases (where the finger parts begin) and round the thumb's root
    nz = -nrm[idx, 2]
    tdist = np.array([thumb_axis_dist(qq) for qq in q])
    w = (palmar * sstep(0.45, 0.75, nz) * sstep(2.0, 6.0, qy) * (1 - sstep(line + 2.0, line + 5.0, qy))
         * sstep(15.0, 19.0, tdist))
    pr_u[idx] = qy
    pr_v[idx] = qx
    pr_w[idx] = w
    # tension lines along the metacarpals on the open hand's back (brief section 2): shallow, one per finger,
    # from the wrist towards each knuckle, fading under the guard and at the wrist
    for f in FINGERS:
        a0 = np.array([MCP[f][0] * 0.35 - 1.0, 12.0])
        b0 = np.array([MCP[f][0], knuckle_line(MCP[f][0]) - 22.0])
        dvec = (b0 - a0) / np.linalg.norm(b0 - a0)
        rel = np.stack([qx - a0[0], qy - a0[1]], 1)
        t_ = rel @ dvec
        dd = rel @ np.array([-dvec[1], dvec[0]])
        L_ = np.linalg.norm(b0 - a0)
        env = sstep(0.0, 0.25 * L_, t_) * (1 - sstep(0.8 * L_, L_, t_))
        height[idx] += np.where(dors, (0.16 * np.exp(-(dd / 1.6) ** 2) - 0.08 * np.exp(-(np.abs(dd) - 2.6) ** 2 / 1.2)) * env, 0.0)
    # fabric folds across the back of the wrist, where the stretch panel bunches above the cuff
    for yc, amp, bow, w in ((3.5, 0.45, 2.5, 1.4), (8.5, 0.38, -1.8, 1.2), (14.0, 0.28, 3.2, 1.3), (19.0, 0.2, -2.0, 1.5)):
        yy = yc + bow * ((qx + 2.0) / 30.0) ** 2 + 0.8 * np.sin(qx * 0.21 + yc)
        height[idx] += np.where(dors, amp * (np.exp(-((qy - yy) / w) ** 2) - 0.5 * np.exp(-((qy - yy - 1.3 * w) / w) ** 2))
                                * sstep(-45.0, -25.0, qx) * sstep(36.0, 20.0, qx), 0.0)
    # palm creases (life lines read through thin leather, softened)
    for a0, b0, c0 in ((0.0, 1.0, -84.0), (-0.45, 1.0, -60.0), (0.55, 1.0, -62.0)):
        dd = (a0 * qx + b0 * qy + c0) / math.hypot(a0, b0)
        height[idx] += np.where(palmar & (qx < 30) & (qx > -40), groove(dd, 0.25, 0.8), 0.0)
    # cuff: the seam where the hand meets the cuff (double needle), neoprene from there back
    cuff = qy < CUFF_SEAM
    mat[idx[cuff]] = MAT["cuff"]
    ang = np.arctan2(qz, qx + 2.0) * 30.0
    for off in (0.0, -2.2):
        sub = np.zeros(n, dtype=bool)
        sub[idx] = True
        seam(sub, qy - CUFF_SEAM - off, ang, 0.40 if off == 0 else 0.12, 0.5)
    # elastic gathers round the cuff between the seam and the strap
    ang = np.arctan2(qz + 1.0, qx + 2.0)
    height[idx] += np.where(cuff, 0.16 * np.sin(ang * 26.0) * sstep(-3.0, -5.0, qy) * sstep(-40, -34, qy), 0.0)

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

    # ---- sleeve: hem band (double-needle stitch line), the folds' secondary creases, felled underside
    # seam, radial pleats where the cuff tab pulls the hem in
    sel = sleeve
    idx = np.where(sel)[0]
    q = p[idx]
    mat[idx] = MAT["sleeve"]
    ang = np.arctan2(q[:, 2] + 1.0, q[:, 0] + 2.0)
    yy = q[:, 1]
    band = yy > SLEEVE_HEM[1] - 0.5
    mat[idx[band]] = MAT["sleeve_hem"]
    for off in (0.0, 1.8):
        sub = np.zeros(n, dtype=bool)
        sub[idx] = True
        seam(sub, yy - SLEEVE_HEM[1] - 1.4 - off, ang * 40.0, 0.30 if off == 0 else 0.12, 0.45)
    # the hem's fold line just behind the rolled edge
    height[idx] += groove(yy - (SLEEVE_HEM[0] - 2.0), 0.25, 0.8)
    # secondary creases: short, curved, running off each primary fold's crest and fading round the arm
    rng = np.random.default_rng(11)
    for yc, dep, ph, ext, tilt, _wob in SLEEVE_FOLDS:
        for k in range(5):
            a0 = ph + rng.uniform(-1.6, 1.6) * ext
            da = np.angle(np.exp(1j * (ang - a0)))
            span = rng.uniform(0.35, 0.7)
            yk = yc + tilt * da + rng.uniform(-6.0, 6.0) + 6.0 * da * rng.uniform(-1, 1)
            fade = np.clip(1 - np.abs(da) / span, 0, 1) ** 1.5
            height[idx] += fade * rng.uniform(0.25, 0.5) * (np.exp(-((yy - yk) / 1.6) ** 2) - 0.6 * np.exp(-((yy - yk - 2.2) / 1.4) ** 2))
    # broad slack over the forearm, never periodic
    height[idx] += 0.3 * np.sin(yy * 0.07 + ang * 2.0 + 0.6) * np.clip((-yy - 150.0) / 60.0, 0, 1) * np.sin(ang * 3.0 + 0.4)
    # felled underside seam: two stitch rows 6 mm apart and the fold of the fell between them
    ua = np.angle(np.exp(1j * (ang + np.pi / 2))) * 40.0             # mm round the arm from the underside
    for off in (-3.0, 3.0):
        sub = np.zeros(n, dtype=bool)
        sub[idx] = True
        seam(sub, ua - off, yy, 0.28, 0.42)
    height[idx] += 0.35 * np.exp(-(ua / 2.6) ** 2) * (yy < SLEEVE_HEM[1])
    # radial pleats on the hem band where the cuff tab gathers it (both ends of the tab)
    for a_end, sgn in ((STAB_A[0], -1.0), (STAB_A[-1], 1.0)):
        da = np.angle(np.exp(1j * (ang - a_end)))
        near = np.clip(1 - np.abs(da) / 0.55, 0, 1) * band * (sgn * da > 0)
        height[idx] += near * 0.45 * np.sin(da * 40.0 / 3.2 * np.pi) ** 2 * sstep(SLEEVE_HEM[1], SLEEVE_HEM[1] + 6.0, yy)
    # ---- the sleeve's cuff tab: stitched border, moulded hook face under it
    sel = (reg == REGIONS.index("sleeve_tab"))
    idx = np.where(sel)[0]
    mat[idx] = MAT["sleeve_tab"]
    q = p[idx]
    ang = np.arctan2(q[:, 2] + 1.0, q[:, 0] + 2.0)
    du = np.minimum(np.minimum(q[:, 1] - STAB_Y[-1], STAB_Y[0] - q[:, 1]),
                    np.minimum(ang - STAB_A[0], STAB_A[-1] - ang) * 42.0)
    near = du < 4.0
    cand = idx[near]
    closer = np.abs(du[near] - 2.2) < np.abs(seam_d[cand])
    seam_d[cand[closer]] = (du - 2.2)[near][closer]
    seam_a[cand[closer]] = (q[:, 1] + ang * 42.0)[near][closer]
    mat[(reg == REGIONS.index("cuff_in")) | (reg == REGIONS.index("sleeve_in"))] = MAT["hidden"]

    # displace along the (snapped surface's) normal
    disp_sel = glove | sleeve | (reg == REGIONS.index("tab"))
    co_new = p.copy()
    co_new[disp_sel] += nrm[disp_sel] * height[disp_sel, None]
    high.data.vertices.foreach_set("co", (co_new / 1000.0).ravel())
    high.data.update()
    return mat, seam_d, seam_a, height, pr_u, pr_v, np.clip(pr_w, 0, 1) * glove


HMAT, HSEAM_D, HSEAM_A, HHEIGHT, HPU, HPV, HPW = detail(high)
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



# ============================================================================= v2: Unity frame, rig check

import hands_rig  # noqa: E402  (tools/art/blender)

O_R = Vector((-0.14, 0.30, -0.19))           # right wrist in the bind pose (working frame; Unity (0.14, -0.19, 0.30))
MIRROR_X = Matrix.Scale(-1.0, 4, (1, 0, 0))
SHIPPED_RIG = os.path.join(ROOT, "Assets", "Roomfire", "Art", "Hands", "FPHands.rig.json")
POSES = json.load(open(os.path.join(ROOT, "Assets", "Roomfire", "Art", "Hands", "HandPoses.json")))


def to_unity(v):
    return [round(-v[0], 5) + 0.0, round(v[2], 5) + 0.0, round(v[1], 5) + 0.0]


def unity_pts(p_hand_mm, side="R"):
    """Hand frame (mm) -> Unity model space (m) for the right hand; the left is its x mirror."""
    w = np.asarray(p_hand_mm) / 1000.0 + np.array(O_R)
    u = np.stack([-w[:, 0], w[:, 2], w[:, 1]], 1)
    if side == "L":
        u[:, 0] *= -1
    return u


def unity_vecs(n, side="R"):
    u = np.stack([-n[:, 0], n[:, 2], n[:, 1]], 1)
    if side == "L":
        u[:, 0] *= -1
    return u


def rig_bones():
    """Bones in Unity numbers from the builder's anatomy, as the v1 export wrote them."""
    out = {}
    for suffix, mirror in (("_R", False), ("_L", True)):
        for bname, parent, head, tail, up in BONES:
            def u(v, vec=False):
                w = np.asarray(v, float) / 1000.0 + (0 if vec else np.array(O_R))
                r = np.array([-w[0], w[2], w[1]])
                if mirror:
                    r[0] = -r[0]
                return r
            upu = u(up, True)
            out[bname + suffix] = {"parent": parent + suffix if parent else None, "head": u(head), "tail": u(tail),
                                   "up": upu / np.linalg.norm(upu)}
    return out


SHIP = json.load(open(SHIPPED_RIG))
RIG = rig_bones()
_dev = 0.0
for bn, b in SHIP["bones"].items():
    for k in ("head", "tail"):
        _dev = max(_dev, float(np.abs(np.array(b[k]) - RIG[bn][k]).max()))
    assert b["parent"] == RIG[bn]["parent"], bn
log("skeleton: %d bones, largest head/tail difference from the shipped rig %.6f m" % (len(RIG), _dev))
assert _dev < 2e-5, "the v2 anatomy moved a bone: HandPoses.json would not apply"


# ============================================================================= v2: posed checks over HandPoses.json

def low_arrays():
    me = low.data
    n = len(me.vertices)
    co = np.empty(n * 3)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3) * 1000.0                      # hand frame mm (no O_R yet)
    me.calc_loop_triangles()
    tri = np.empty(len(me.loop_triangles) * 3, dtype=np.int64)
    me.loop_triangles.foreach_get("vertices", tri)
    tri = tri.reshape(-1, 3)
    tpoly = np.empty(len(me.loop_triangles), dtype=np.int64)
    me.loop_triangles.foreach_get("polygon_index", tpoly)
    nrm = np.empty(n * 3)
    me.vertices.foreach_get("normal", nrm)
    return co, tri, tpoly, nrm.reshape(-1, 3)


def make_hand(side, co_mm, tri):
    w = {}
    for vi, wd in enumerate(W_LOW):
        for k, v in wd.items():
            w.setdefault(k + "_" + side, np.zeros(len(co_mm)))[vi] = v
    bones = {k: {kk: (vv.tolist() if isinstance(vv, np.ndarray) else vv) for kk, vv in b.items()}
             for k, b in RIG.items() if k.endswith("_" + side)}
    return hands_rig.Hand(side, unity_pts(co_mm, side), tri if side == "R" else tri[:, ::-1], w, bones)


def pose_DP(pose):
    D, P = {}, {}
    for bn, v in pose["bones"].items():
        D[bn] = hands_rig.quat_matrix(v["delta"])
        P[bn] = np.array(v["position"])
    return D, P


def tri_area_normal(co, tri):
    c = np.cross(co[tri[:, 1]] - co[tri[:, 0]], co[tri[:, 2]] - co[tri[:, 0]])
    a = np.linalg.norm(c, axis=1)
    return a / 2, c / np.maximum(a, 1e-12)[:, None]


def all_poses():
    for wname, wv in POSES["weapons"].items():
        for pname, pose in wv["poses"].items():
            yield wname, pname, pose


HIST = {}
FLIPS = {}


def edge_pairs(tri):
    """Pairs of triangles that share an edge."""
    e = np.concatenate([np.sort(tri[:, [0, 1]], 1), np.sort(tri[:, [1, 2]], 1), np.sort(tri[:, [2, 0]], 1)])
    t = np.tile(np.arange(len(tri)), 3)
    key = e[:, 0] * (int(tri.max()) + 1) + e[:, 1]
    o = np.argsort(key, kind="stable")
    k, t = key[o], t[o]
    same = k[1:] == k[:-1]
    return np.stack([t[:-1][same], t[1:][same]], 1)


def dihedral(nrm, pairs, vis):
    keep = vis[pairs[:, 0]] & vis[pairs[:, 1]]
    p_ = pairs[keep]
    return np.degrees(np.arccos(np.clip(np.einsum("ij,ij->i", nrm[p_[:, 0]], nrm[p_[:, 1]]), -1, 1)))


def posed_check():
    """Per pose: triangles whose posed area falls under half (or a third) of the rest area, and those
    that turn over against their dominant bone's rotation (a collapsed joint)."""
    co, tri, tpoly, _ = low_arrays()
    reg = np.empty(len(low.data.polygons), dtype=np.int64)
    low.data.attributes["region"].data.foreach_get("value", reg)
    vis = np.isin(reg[tpoly], [REGIONS.index(r) for r in ("glove", "strap", "tab", "sleeve", "sleeve_tab")])
    hands = {s: make_hand(s, co, tri) for s in "RL"}
    global EDGE_PAIRS
    EDGE_PAIRS = edge_pairs(hands["R"].faces)
    out = {}
    for wname, pname, pose in all_poses():
        h = hands[pose["hand"]]
        D, P = pose_DP(pose)
        posed = h.skin(D, P)
        a0, n0 = tri_area_normal(h.co, h.faces)
        a1, n1 = tri_area_normal(posed, h.faces)
        ratio = a1 / np.maximum(a0, 1e-12)
        dom = h.dominant[h.faces].T                    # per corner
        # expected normal: the rest normal turned by the first corner's dominant bone
        exp = np.stack([D[b] @ n for b, n in zip(dom[0], n0)])
        flip = (np.einsum("ij,ij->i", exp, n1) < 0.0) & vis
        palm_t = np.zeros(len(tpoly), bool)
        pal_attr = np.empty(len(low.data.polygons), dtype=np.int64)
        low.data.attributes["palmar"].data.foreach_get("value", pal_attr)
        palm_t = pal_attr[tpoly] == 1
        for kind, sel in (("flip", flip), ("half", (ratio < 0.5) & vis & ~flip)):
            for t in np.nonzero(sel)[0]:
                key = "%s %s|%s|%s" % (kind, dom[0][t][:-2], REGIONS[reg[tpoly[t]]], "pal" if palm_t[t] else "dor")
                HIST[key] = HIST.get(key, 0) + 1
        FLIPS["%s/%s" % (wname, pname)] = flip | ((ratio < 0.33) & vis)
        # round 2 (review: shading facets inside the outline are not measured): the angle between the posed
        # normals of neighbouring visible triangles, p99 and the share over 40 degrees, against rest
        dih = dihedral(n1, EDGE_PAIRS, vis)
        dih0 = dihedral(n0, EDGE_PAIRS, vis)
        out["%s/%s" % (wname, pname)] = {
            "under_half": int(((ratio < 0.5) & vis).sum()), "under_third": int(((ratio < 0.33) & vis).sum()),
            "flipped": int(flip.sum()), "min_ratio": round(float(ratio[vis].min()), 3),
            "p1_ratio": round(float(np.percentile(ratio[vis], 1)), 3),
            "dihedral_p99_deg": round(float(np.percentile(dih, 99)), 1), "dihedral_rest_p99_deg": round(float(np.percentile(dih0, 99)), 1),
            "dihedral_over40_pct": round(100.0 * float((dih > 40).mean()), 2),
            "worst_bones": sorted(set(dom[0][(ratio < 0.5) & vis].tolist()))[:6]}
    return out


# ============================================================================= v2: glove contact over every weapon pose

def weapon_surface(wname):
    """The weapon's LOD0 as the hand poses were solved against it: Blender's FBX import, then BM."""
    path = os.path.join(ROOT, "Assets", "Roomfire", "Art", "Weapons", wname, wname + ".fbx")
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    new = [o for o in bpy.data.objects if o not in before]

    def in_lod0(o):
        while o is not None:
            if o.name.endswith("_LOD0") or "_LOD0" in o.name:
                return True
            o = o.parent
        return False
    meshes = [o for o in new if o.type == "MESH" and in_lod0(o)] or [o for o in new if o.type == "MESH"]
    V, F = [], []
    dg = bpy.context.evaluated_depsgraph_get()
    for o in meshes:
        me = o.evaluated_get(dg).to_mesh()
        mw = np.array(o.matrix_world)
        co = np.empty(len(me.vertices) * 3)
        me.vertices.foreach_get("co", co)
        co = co.reshape(-1, 3) @ mw[:3, :3].T + mw[:3, 3]
        me.calc_loop_triangles()
        t = np.empty(len(me.loop_triangles) * 3, dtype=np.int64)
        me.loop_triangles.foreach_get("vertices", t)
        F.append(t.reshape(-1, 3) + sum(len(v) for v in V))
        V.append(co @ hands_rig.BM.T)
        o.evaluated_get(dg).to_mesh_clear()
    for o in new:
        bpy.data.objects.remove(o, do_unlink=True)
    V, F = np.concatenate(V), np.concatenate(F)
    WEAPON_MESH[wname] = (V, F)
    return BVHTree.FromPolygons([tuple(v) for v in V], [tuple(int(i) for i in f) for f in F])


WEAPON_MESH = {}
PENETRATION = {}


def penetration(posed, faces, bvh_w, V, F):
    """Hand against weapon in one pose (round 2, review: the WaspVK9 index went through the trigger guard
    unseen by any check): the posed hand's and the weapon's triangles that intersect (BVH overlap), and the
    depth (mm) of the deepest vertex of an intersecting triangle inside the other surface, both ways (a hand
    vertex under the weapon's nearest face, a weapon vertex under the hand's). Depth is along the nearest
    face's normal, so it is the clearance a fix has to make up."""
    hb = BVHTree.FromPolygons([tuple(v) for v in posed], [tuple(int(i) for i in f) for f in faces])
    pairs = bvh_w.overlap(hb)
    if not pairs:
        return {"tris": 0, "depth_mm": 0.0}
    ih = sorted(set(p_[1] for p_ in pairs))
    iw = sorted(set(p_[0] for p_ in pairs))
    depth, where = 0.0, None
    # sample points on each intersecting triangle (corners, edge midpoints, inner points): a thin part can
    # cross a finger between its vertices with none of its own corners inside
    bary = np.array([[1, 0, 0], [0, 1, 0], [0, 0, 1], [.5, .5, 0], [0, .5, .5], [.5, 0, .5], [1 / 3, 1 / 3, 1 / 3],
                     [2 / 3, 1 / 6, 1 / 6], [1 / 6, 2 / 3, 1 / 6], [1 / 6, 1 / 6, 2 / 3]])
    # the weapon's triangles wind inwards in Unity numbers (the import's BM has determinant -1; glove_contact
    # reads them the same way), the hand's outwards
    for pts, tree, sgn, src in ((np.einsum("kj,tjc->tkc", bary, np.asarray(posed)[faces[ih]]).reshape(-1, 3), bvh_w, 1.0, "hand"),
                                (np.einsum("kj,tjc->tkc", bary, np.asarray(V)[F[iw]]).reshape(-1, 3), hb, -1.0, "weapon")):
        for q in pts:
            loc, nn, _, _ = tree.find_nearest(Vector(q), 0.03)
            if loc is not None:
                d = sgn * float(np.dot(q - np.array(loc), np.array(nn)))
                if d > depth:
                    depth, where = d, (src, q)
    out = {"tris": len(ih), "depth_mm": round(depth * 1000.0, 2)}
    if where is not None:
        out["deepest"] = {"from": where[0], "at_m": [round(float(c), 4) for c in where[1]]}
    return out


def glove_contact(near_mm=1.5, far_mm=6.0):
    """Per low vertex (right hand, shared with the mirrored left): contact with the weapons in every pose,
    R the gun hand (grip_R), G the support hand (support_L), B the reload poses."""
    co, tri, _, nrm = low_arrays()
    hands = {s: make_hand(s, co, tri) for s in "RL"}
    out = np.zeros((len(co), 3))
    per = {}
    for wname in POSES["weapons"]:
        bvh = weapon_surface(wname)
        for pname, pose in POSES["weapons"][wname]["poses"].items():
            h = hands[pose["hand"]]
            D, P = pose_DP(pose)
            posed = h.skin(D, P)
            n_u = unity_vecs(nrm, pose["hand"])
            dom = h.dominant
            n_p = np.stack([D[b] @ n for b, n in zip(dom, n_u)])
            c = np.zeros(len(co))
            for i, (v, nn) in enumerate(zip(posed, n_p)):
                hit = bvh.find_nearest(Vector(v), far_mm / 1000.0)
                if hit[0] is None:
                    continue
                d = hit[3] * 1000.0
                outside = float(np.dot(np.array(hit[0]) - v, nn)) * 1000.0 > -0.6
                if outside:
                    c[i] = float(np.clip((far_mm - d) / (far_mm - near_mm), 0, 1))
            ch = 0 if pname.startswith("grip") else (1 if pname.startswith("support") else 2)
            out[:, ch] = np.maximum(out[:, ch], c)
            PENETRATION["%s/%s" % (wname, pname)] = penetration(posed, h.faces, bvh, *WEAPON_MESH[wname])
            per["%s/%s" % (wname, pname)] = int((c > 0.5).sum())
    return out, per


# ============================================================================= v2: stitched-on panels as hp_sdf floaters

import hp_sdf as H  # noqa: E402
from kit import core as K  # noqa: E402


def high_arrays():
    me = high.data
    n = len(me.vertices)
    co = np.empty(n * 3)
    me.vertices.foreach_get("co", co)
    nrm = np.empty(n * 3)
    me.vertices.foreach_get("normal", nrm)
    lv = np.empty(len(me.loops), dtype=np.int64)
    me.loops.foreach_get("vertex_index", lv)
    ls = np.empty(len(me.polygons), dtype=np.int64)
    me.polygons.foreach_get("loop_start", ls)
    lt = np.empty(len(me.polygons), dtype=np.int64)
    me.polygons.foreach_get("loop_total", lt)
    return co.reshape(-1, 3) * 1000.0, nrm.reshape(-1, 3), lv, ls, lt


def slab(name, vmask, lo, hi):
    """A closed shell over the high's faces whose corners are all in vmask, from lo to hi mm along the
    surface normal (mm object, hand frame)."""
    co, nrm, lv, ls, lt = high_arrays()
    inside = np.logical_and.reduceat(vmask[lv], ls)
    faces = [lv[s:s + t] for s, t, ok in zip(ls, lt, inside) if ok]
    used = np.unique(np.concatenate(faces))
    remap = -np.ones(len(co), dtype=np.int64)
    remap[used] = np.arange(len(used))
    nv = len(used)
    top = co[used] + nrm[used] * hi
    bot = co[used] + nrm[used] * lo
    fl = [remap[f] for f in faces]
    # boundary edges of the patch (used by one face), in the face's winding: the rim walls
    edges = {}
    for f in fl:
        for a, b in zip(f, np.roll(f, -1)):
            k = (min(a, b), max(a, b))
            edges[k] = None if k in edges else (a, b)
    rims = [(a, b, b + nv, a + nv) for v in edges.values() if v is not None for a, b in [v]]
    allf = [list(f) for f in fl] + [list(f[::-1] + nv) for f in fl] + [[int(r[1]), int(r[0]), int(r[3]), int(r[2])] for r in rims]
    o = K.from_pydata(name, np.concatenate([top, bot]), allf)
    bm_ = bmesh.new()
    bm_.from_mesh(o.data)
    bmesh.ops.recalc_face_normals(bm_, faces=bm_.faces)
    bm_.to_mesh(o.data)
    bm_.free()
    return o


def outline_xy(sdf2, bbox, n=900, step=0.12):
    """The zero contour of a 2D signed distance function (x, y -> d) as one closed polygon: marched from
    its centre outwards along n rays (the shapes here are star-shaped about their centres)."""
    (x0, x1), (y0, y1) = bbox
    gx, gy = np.meshgrid(np.arange(x0, x1, 0.4), np.arange(y0, y1, 0.4))
    ins = sdf2(gx.ravel(), gy.ravel()) < 0
    assert ins.any(), "outline_xy: no inside point in the box"
    c = np.array([gx.ravel()[ins].mean(), gy.ravel()[ins].mean()])
    ang = np.arange(n) * 2 * np.pi / n
    dirs = np.stack([np.cos(ang), np.sin(ang)], 1)
    t = np.zeros(n)
    rmax = math.hypot(x1 - x0, y1 - y0)
    done = np.zeros(n, bool)
    while not done.all() and t.max() < rmax:
        p = c + dirs * t[:, None]
        d = sdf2(p[:, 0], p[:, 1])
        done |= d > 0
        t = np.where(done, t, t + step)
    pts = c + dirs * t[:, None]
    return [tuple(p) for p in pts[::3]]


def kd(x, y):
    return y - knuckle_line(x)


# guard construction in (x, kd): four segments over the knuckles and a bridge behind them (brief: 4
# segments + bridge, about 70 x 28 mm, 1.5 to 2 mm gaps, 4 to 6 mm proud, a 2 to 3 mm stitched flange)
GUARD_SEGS = [(EDGES[i + 1] + 0.9, EDGES[i] - 0.9) for i in range(4)]
GUARD_SEGS[0] = (GUARD_SEGS[0][0], 33.5)
GUARD_SEGS[3] = (-37.5, GUARD_SEGS[3][1])
GUARD_KD = (-10.5, 3.5)
BRIDGE_KD = (-19.0, -12.3)


def guard_seg_sdf(x, y, i):
    a0, a1 = GUARD_SEGS[i]
    return rect_sdf(x, kd(x, y), a0, a1, GUARD_KD[0], GUARD_KD[1], 4.0)


def bridge_sdf(x, y):
    return rect_sdf(x, kd(x, y), -35.0, 31.0, BRIDGE_KD[0], BRIDGE_KD[1], 3.0)


def guard_all_sdf(x, y):
    d = bridge_sdf(x, y)
    for i in range(4):
        d = np.minimum(d, guard_seg_sdf(x, y, i))
    return d


def flange_sdf(x, y):
    return rect_sdf(x, kd(x, y), -40.0, 36.0, BRIDGE_KD[0] - 2.6, GUARD_KD[1] + 2.6, 6.0)


VENTS = [(-20.0, 3.2), (-2.0, 3.2), (16.0, 3.2)]          # (x, half length): slots in the bridge


def vent_sdf(x, y, i):
    xc, hl = VENTS[i]
    kc = (BRIDGE_KD[0] + BRIDGE_KD[1]) / 2
    return rect_sdf(x, kd(x, y), xc - hl, xc + hl, kc - 1.1, kc + 1.1, 1.1)


def saddle_sdf(x, y):
    # thumb web to the index base, ending short of the index's palmar crease (y about 95) so it stays on
    # the palm's bake part
    return sd_ellipsoid(np.stack([x, y, np.zeros_like(x)], 1), np.array([24.0, 66.0, 0.0]), np.array([19.0, 25.0, 50.0]))


def heel_sdf(x, y):
    return sd_ellipsoid(np.stack([x, y, np.zeros_like(x)], 1), np.array([-24.0, 26.0, 0.0]), np.array([16.0, 23.0, 50.0]))


def finger_frame(f, s):
    c, al, lat, dors = chain_point(f, s)
    return c, al, lat, dors


def pad_uv(f, p):
    """Finger panel coordinates of hand-frame points: u along the finger (mm, arc length), v across the
    back (mm, + towards the thumb), h along the finger's dorsal axis."""
    s = np.array([chain_s(f, q) for q in p])
    u = np.empty(len(p))
    v = np.empty(len(p))
    for i, (q, si) in enumerate(zip(p, s)):
        c, al, lat, dors = chain_point(f, si)
        u[i] = si
        v[i] = (q - c) @ lat
    return u, v


def pad_sdf(f, u, v):
    L1 = LENGTHS[f][0]
    u0, u1, wv, cr, sk = PAD_CUT[f]
    r = WIDTH[f] / 2
    return rect_sdf(u, v + sk * (u - 0.63 * L1), u0 * L1, u1 * L1, -wv * r, wv * r, cr)


def rib_sdf(f, u, v, k):
    L1 = LENGTHS[f][0]
    r = WIDTH[f] / 2
    uc = L1 - 3.6 + 3.3 * k
    return rect_sdf(u, v, uc - 0.85, uc + 0.85, -0.52 * r, 0.52 * r, 0.8)


def local_prism(name, f, sdf_uv, bbox, s_mid):
    """A prism along the finger's dorsal axis at s_mid over the 2D outline of sdf_uv in (u, v)."""
    pts = outline_xy(sdf_uv, bbox, n=600, step=0.06)
    c, al, lat, dors = finger_frame(f, s_mid)
    o = K.prism(name, [(u - s_mid, v) for u, v in pts], -6.0, 16.0, "z")
    # prism x is u (along), y is v (across): map (u, v, h) -> c + al u + lat v + dors h
    M = Matrix(((al[0], lat[0], dors[0], c[0]), (al[1], lat[1], dors[1], c[1]),
                (al[2], lat[2], dors[2], c[2]), (0, 0, 0, 1)))
    o.data.transform(M)
    o.data.update()
    return o


VOXEL = float(opt("--voxel", 0.2))


def floaters():
    """The guard, the finger-back pads and their PIP ribs, the palm patches: hp_sdf solids in mm.
    Returns [(object (mm, hand frame), bake part, label)]."""
    co, nrm, lv, ls, lt = high_arrays()
    reg = np.empty(len(high.data.polygons), dtype=np.int64)
    high.data.attributes["region"].data.foreach_get("value", reg)
    part = np.empty(len(high.data.polygons), dtype=np.int64)
    high.data.attributes["part"].data.foreach_get("value", part)
    pal = np.empty(len(high.data.polygons), dtype=np.int64)
    high.data.attributes["palmar"].data.foreach_get("value", pal)
    lf = np.repeat(np.arange(len(ls)), lt)

    def vmask_of(face_ok):
        m = np.zeros(len(co), bool)
        m[lv[face_ok[lf]]] = True
        return m
    out = []
    t0 = time.time()
    # ---- guard
    main_dors = (np.isin(part, [PARTS.index(q) for q in ["main"] + FINGERS]) & (pal == 0)
                 & (reg == REGIONS.index("glove")))
    x, y = co[:, 0], co[:, 1]
    near = vmask_of(main_dors) & (flange_sdf(x, y) < 3.0)
    s_seg = slab("g_seg", near, -1.4, 5.6)
    s_bri = slab("g_bri", near, -1.4, 4.0)
    s_fla = slab("g_fla", near, -1.4, 1.1)
    box = ((-46.0, 42.0), (40.0, 112.0))

    def xy_prism(name, sdf2, z0=-30.0, z1=60.0):
        return K.prism(name, outline_xy(sdf2, box), z0, z1, "z")
    segs = [H.intersect(H.mesh(s_seg), H.mesh(xy_prism("g_p%d" % i, functools.partial(guard_seg_sdf, i=i))), fillet=1.4)
            for i in range(4)]
    bri = H.intersect(H.mesh(s_bri), H.mesh(xy_prism("g_pb", bridge_sdf)), fillet=1.1)
    fla = H.intersect(H.mesh(s_fla), H.mesh(xy_prism("g_pf", flange_sdf)), fillet=0.5)
    g = H.union(H.union(*segs, bri), fla, fillet=0.9)
    vents = [H.mesh(xy_prism("g_v%d" % i, functools.partial(vent_sdf, i=i), 0.6, 60.0)) for i in range(len(VENTS))]
    g = H.subtract(g, *vents, fillet=0.35)
    go, info = H.to_mesh(g, "guard_floater", voxel=VOXEL)
    H.decimate_collapse(go, 0.3)
    log("floater guard: %d tris (%d before the collapse), %.1fs" % (len(go.data.polygons), info["tris"], info["seconds"]))
    out.append((go, "main", "guard"))
    # ---- palm patches (0.8 mm proud)
    palm = (np.isin(part, [PARTS.index("main"), PARTS.index("index")]) & (pal == 1)
            & (reg == REGIONS.index("glove")))
    for nm, sdf2, bb in (("saddle", saddle_sdf, ((0.0, 48.0), (36.0, 104.0))), ("heel", heel_sdf, ((-44.0, -4.0), (0.0, 52.0)))):
        nearp = vmask_of(palm) & (sdf2(x, y) < 3.0)
        sp = slab("p_" + nm, nearp, -1.0, 0.85)
        pr = K.prism("p_pr_" + nm, outline_xy(sdf2, bb), -40.0, 30.0, "z")
        e = H.intersect(H.mesh(sp), H.mesh(pr), fillet=0.6)
        po, info = H.to_mesh(e, nm + "_floater", voxel=VOXEL)
        out.append((po, "main", "patch"))
    # ---- finger-back pads and the accordion ribs over each PIP
    for f in FINGERS:
        L1 = LENGTHS[f][0]
        fd = (part == PARTS.index(f)) & (pal == 0) & (reg == REGIONS.index("glove"))
        vm = vmask_of(fd)
        cand = np.nonzero(vm)[0]
        u, v = pad_uv(f, co[cand])
        sel = np.zeros(len(co), bool)
        sel[cand[(pad_sdf(f, u, v) < 3.0)]] = True
        sp = slab("pad_" + f, sel, -1.1, 2.1)
        r = WIDTH[f] / 2
        pr = local_prism("pad_pr_" + f, f, functools.partial(pad_sdf, f), ((0.2 * L1, L1), (-r, r)), 0.63 * L1)
        e = H.intersect(H.mesh(sp), H.mesh(pr), fillet=1.0)
        po, info = H.to_mesh(e, "pad_%s_floater" % f, voxel=VOXEL)
        out.append((po, f, "pad"))
        sel = np.zeros(len(co), bool)
        sel[cand[(np.abs(u - L1) < 9.0) & (np.abs(v) < 0.8 * r)]] = True
        sr = slab("rib_" + f, sel, -0.9, 1.35)
        ribs = [H.intersect(H.mesh(sr), H.mesh(local_prism("rib_pr_%s%d" % (f, k), f, functools.partial(rib_sdf, f, k=k),
                                                               ((L1 - 8, L1 + 8), (-r, r)), L1)), fillet=0.55) for k in range(3)]
        ro, info = H.to_mesh(H.union(*ribs), "rib_%s_floater" % f, voxel=VOXEL)
        out.append((ro, f, "rib"))
    log("floaters: %d objects in %.0fs" % (len(out), time.time() - t0))
    for o in list(bpy.data.objects):
        if o.type == "MESH" and (o.name.startswith(("g_", "p_", "pad_", "rib_")) and not o.name.endswith("_floater")):
            bpy.data.objects.remove(o, do_unlink=True)
    return out


def floater_labels(o, label, f=None):
    """Per vertex of a floater (mm): material id and the distance to its stitch line (mm)."""
    me = o.data
    co = np.empty(len(me.vertices) * 3)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    x, y = co[:, 0], co[:, 1]
    if label == "guard":
        seg = guard_all_sdf(x, y)
        mat = np.where(seg < 0.2, MAT["guard"], MAT["flange"])
        sd = flange_sdf(x, y) + 1.3                         # stitched 1.3 mm in from the flange's edge
        sa = x + kd(x, y)
    elif label == "patch":
        d = np.minimum(saddle_sdf(x, y), heel_sdf(x, y))
        mat = np.full(len(x), MAT["patch"])
        sd = d + 1.6
        sa = x * 0.7 + y
    else:
        u, v = pad_uv(f, co)
        if label == "pad":
            d = pad_sdf(f, u, v)
            mat = np.full(len(x), MAT["pad"])
            sd = d + 1.5
        else:
            d = np.min([rib_sdf(f, u, v, k) for k in range(3)], 0)
            mat = np.full(len(x), MAT["rib"])
            sd = np.full(len(x), 9.0)
        sa = u + v
    return mat.astype(np.float64), sd, sa


# ============================================================================= v2: run

BAKE_PARTS = {"main": "main", "strap": "main", "tab": "main", "thumb": "thumb", "sleeve": "sleeve",
              "sleeve_tab": "sleeve", **{f: f for f in FINGERS}}
REPORT = {"name": NAME, "stage": STAGE, "open_edges": OPEN_EDGES}


def triangulate(o):
    m = o.modifiers.new("tri", "TRIANGULATE")
    m.quad_method = "BEAUTY"
    m.ngon_method = "BEAUTY"
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
    old = o.data
    o.modifiers.clear()
    o.data = me
    me.name = o.name
    bpy.data.meshes.remove(old)


def mirror_mesh(o, axis):
    me = o.data
    me.transform(Matrix.Scale(-1.0, 4, axis))
    me.flip_normals()
    me.update()


def set_coords(o, co_m):
    o.data.vertices.foreach_set("co", np.asarray(co_m, dtype=np.float64).ravel())
    o.data.update()


def split_by_part(src, name_fmt, part_attr="part", keep_normals=False, overlap_mm=0.0):
    """Copies of src, one per bake part, keeping only that part's faces.

    keep_normals (the lows, round 2): each piece keeps the whole mesh's vertex normals as custom normals,
    so its tangent frame and its cage rays at a part border are the shipped mesh's (a piece's own normals
    at an open border lean outwards: the bake then disagreed with the game's shading along every finger
    root, the thumb's root and the strap, the 'part-border creases' of the round 2 review).
    overlap_mm (the highs, round 2): each piece also keeps the neighbouring parts' faces within overlap_mm
    of the border it shares with them, so a cage ray from a low texel next to the border still meets the
    high (round 1 left the high cut exactly at the border: misses and sideways normals at every finger
    root and round the thumb, most of the 0.33 % bake error)."""
    me = src.data
    pa = np.empty(len(me.polygons), dtype=np.int64)
    me.attributes[part_attr].data.foreach_get("value", pa)
    bp_of = {PARTS.index(q): b for q, b in BAKE_PARTS.items()}
    fbp = np.array([bp_of.get(int(v), "") for v in pa])
    if keep_normals:
        nv = np.empty(len(me.vertices) * 3)
        me.vertices.foreach_get("normal", nv)
        if "n_full" in me.attributes:
            me.attributes.remove(me.attributes["n_full"])
        me.attributes.new("n_full", "FLOAT_VECTOR", "POINT").data.foreach_set("vector", nv)
    extra = {}
    if overlap_mm > 0:
        ls = np.empty(len(me.polygons), dtype=np.int64)
        me.polygons.foreach_get("loop_start", ls)
        lt = np.empty(len(me.polygons), dtype=np.int64)
        me.polygons.foreach_get("loop_total", lt)
        lv = np.empty(len(me.loops), dtype=np.int64)
        me.loops.foreach_get("vertex_index", lv)
        co = np.empty(len(me.vertices) * 3)
        me.vertices.foreach_get("co", co)
        co = co.reshape(-1, 3) * 1000.0
        fv = np.repeat(np.arange(len(pa)), lt)
        vparts = {}
        for f_, v_ in zip(fbp[fv], lv):
            vparts.setdefault(int(v_), set()).add(f_)
        cen = np.add.reduceat(co[lv], ls) / lt[:, None]
        from mathutils.kdtree import KDTree as _KD
        for bp in sorted(set(BAKE_PARTS.values())):
            border = [v for v, ps in vparts.items() if bp in ps and len(ps) > 1]
            if not border:
                continue
            kd = _KD(len(border))
            for i, v in enumerate(border):
                kd.insert(Vector(co[v]), i)
            kd.balance()
            nbr = set(q for v in border for q in vparts[v]) - {bp}
            cand = np.nonzero(np.isin(fbp, list(nbr)))[0]
            extra[bp] = np.array([f for f in cand if kd.find(Vector(cen[f]))[2] <= overlap_mm], dtype=np.int64)
    out = {}
    for bp in sorted(set(BAKE_PARTS.values())):
        keep = fbp == bp
        if bp in extra and len(extra[bp]):
            keep[extra[bp]] = True
        o = src.copy()
        o.data = src.data.copy()
        o.name = o.data.name = name_fmt % bp
        COLL.objects.link(o)
        bm_ = bmesh.new()
        bm_.from_mesh(o.data)
        bm_.faces.ensure_lookup_table()
        bmesh.ops.delete(bm_, geom=[f for f in bm_.faces if not keep[f.index]], context="FACES")
        bm_.to_mesh(o.data)
        bm_.free()
        o.data.update()
        if keep_normals:
            n_ = np.empty(len(o.data.vertices) * 3)
            o.data.attributes["n_full"].data.foreach_get("vector", n_)
            o.data.normals_split_custom_set_from_vertices([tuple(v) for v in n_.reshape(-1, 3)])
            o.data.update()
        o["part"] = bp
        out[bp] = o
    if keep_normals:
        me.attributes.remove(me.attributes["n_full"])
    log("split %s: %s" % (name_fmt % "*", ", ".join("%s %d faces (+%d overlap)" % (
        bp, len(o.data.polygons), len(extra.get(bp, []))) for bp, o in out.items())))
    return out


def attr_float_color(o, name, rgb):
    me = o.data
    if name in me.attributes:
        me.attributes.remove(me.attributes[name])
    a = me.attributes.new(name, "FLOAT_COLOR", "POINT")
    rgba = np.ones((len(me.vertices), 4))
    rgba[:, :3] = rgb
    a.data.foreach_set("color", rgba.ravel())


def attr_face_label(o, name, vlabel):
    """A label constant over each face (its first corner's vertex), on the face-corner domain: the bake
    never blends two labels inside a face."""
    me = o.data
    if name in me.attributes:
        me.attributes.remove(me.attributes[name])
    lv = np.empty(len(me.loops), dtype=np.int64)
    me.loops.foreach_get("vertex_index", lv)
    ls = np.empty(len(me.polygons), dtype=np.int64)
    me.polygons.foreach_get("loop_start", ls)
    lt = np.empty(len(me.polygons), dtype=np.int64)
    me.polygons.foreach_get("loop_total", lt)
    fl = vlabel[lv[ls]]
    a = me.attributes.new(name, "FLOAT_COLOR", "CORNER")
    rgba = np.ones((len(me.loops), 4))
    rgba[:, 0] = np.repeat(fl, lt) / 32.0
    rgba[:, 1] = 0.0
    rgba[:, 2] = 0.0
    a.data.foreach_set("color", rgba.ravel())


def emit_attr_material(attr):
    m = bpy.data.materials.new("emit_" + attr)
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    at = nt.nodes.new("ShaderNodeAttribute")
    at.attribute_name = attr
    em = nt.nodes.new("ShaderNodeEmission")
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    nt.links.new(at.outputs["Color"], em.inputs["Color"])
    nt.links.new(em.outputs[0], out.inputs["Surface"])
    return m


def label_bake(lows, highs_of, size, cage_mm, ray_mm):
    """Bake the highs' construction attributes (lab0..lab2) into the shared UV layout: float arrays."""
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 1
    scene.cycles.use_denoising = False
    res = {}
    for attr in ("labm", "lab0", "lab1", "lab2", "lab3"):
        img = bpy.data.images.new("bake_" + attr, size, size, alpha=False, float_buffer=True)
        img.colorspace_settings.name = "Non-Color"
        mat = emit_attr_material(attr)
        for bp, lo in lows.items():
            tm = bpy.data.materials.new("t_%s_%s" % (attr, bp))
            tm.use_nodes = True
            tn = tm.node_tree.nodes.new("ShaderNodeTexImage")
            tn.image = img
            tm.node_tree.nodes.active = tn
            lo.hide_render = False
            lo.data.materials.clear()
            lo.data.materials.append(tm)
            for h in highs_of[bp]:
                h.data.materials.clear()
                h.data.materials.append(mat)
            bpy.ops.object.select_all(action="DESELECT")
            for h in highs_of[bp]:
                h.hide_render = False
                h.select_set(True)
            lo.select_set(True)
            bpy.context.view_layer.objects.active = lo
            bpy.ops.object.bake(type="EMIT", use_selected_to_active=True, cage_extrusion=cage_mm / 1000.0,
                                max_ray_distance=ray_mm / 1000.0, margin=6, margin_type="EXTEND", use_clear=False,
                                target="IMAGE_TEXTURES")
        a = np.array(img.pixels[:], dtype=np.float32).reshape(size, size, 4)[::-1, :, :3]
        res[attr] = a
        log("label bake %s done" % attr)
    return res


co_low_mm, TRI, TPOLY, NRM_LOW = low_arrays()
REPORT["triangles_one_hand"] = int(len(TRI))
REPORT["texel_density_px_per_cm"] = {k: round(v, 1) for k, v in TD.items() if not k.endswith("_cm2") and k != "coverage"}
REPORT["size"] = SIZE
REPORT["uv_coverage"] = round(TD["coverage"], 3)
log("low: %d triangles per hand, %d both (budget 8000, DECISIONS 86 and 90)" % (len(TRI), 2 * len(TRI)))
REPORT["posed"] = posed_check()
for k, v in REPORT["posed"].items():
    log("posed %-28s under half %3d, under a third %3d, flipped %3d, p1 %.2f, min %.2f %s" % (
        k, v["under_half"], v["under_third"], v["flipped"], v["p1_ratio"], v["min_ratio"], v["worst_bones"]))

log("collapsed or flipped triangles over all poses, by dominant bone and region: %s" % sorted(HIST.items(), key=lambda kv: -kv[1])[:24])
REPORT["collapse_hist"] = HIST


RED = bpy.data.materials.new("red")
RED.use_nodes = True
RED.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.8, 0.02, 0.02, 1)


def pose_render(wname, pname, views, tag):
    """The low posed as the game poses it (numpy skin), flipped / collapsed triangles in red."""
    co, tri, tpoly, _ = low_arrays()
    pose = POSES["weapons"][wname]["poses"][pname]
    h = make_hand(pose["hand"], co, tri)
    D, P = pose_DP(pose)
    posed = h.skin(D, P)
    w = np.stack([-posed[:, 0], posed[:, 2], posed[:, 1]], 1) if pose["hand"] == "R" else np.stack([posed[:, 0], posed[:, 2], posed[:, 1]], 1)
    o = low.copy()
    o.data = low.data.copy()
    o.name = "posed"
    COLL.objects.link(o)
    o.modifiers.clear()
    set_coords(o, w)
    o.hide_render = False
    o.data.materials.clear()
    o.data.materials.append(CLAY)
    o.data.materials.append(RED)
    bad = FLIPS["%s/%s" % (wname, pname)]
    mi = np.zeros(len(o.data.polygons), dtype=np.int64)
    mi[tpoly[bad]] = 1
    o.data.polygons.foreach_set("material_index", mi)
    cen = w.mean(0)
    cam = scene.camera
    for vn, off in views.items():
        look(cam, tuple(cen + np.array(off)), tuple(cen))
        scene.render.filepath = os.path.join(GEO_DIR, "pose_%s_%s.jpg" % (tag, vn))
        bpy.ops.render.render(write_still=True)
    bpy.data.objects.remove(o, do_unlink=True)


if RENDER and "--no-geo-render" not in args:
    clay_scene()
    cam = scene.camera
    cam.data.lens = 60
    tgt = (0.0, -0.02, 0.0)
    hv = {"top": (0.03, -0.04, 0.46), "palm": (0.03, -0.04, -0.46), "radial": (0.44, -0.05, 0.05),
          "ulnar": (-0.44, -0.05, 0.05), "front": (0.05, 0.42, 0.12), "back": (-0.12, -0.55, 0.22)}
    low.hide_render = True
    if "--no-high-render" not in args:
        clay_views([high], "high", hv, target=tgt, samples=48)
    low.hide_render = False
    high.hide_render = True
    wo = wire_overlay(low)
    clay_views([low], "low", {"top": hv["top"], "radial": hv["radial"], "back": hv["back"]}, target=tgt, samples=12)
    bpy.data.objects.remove(wo, do_unlink=True)
    low.hide_render = True
    scene.cycles.samples = 24
    for wname, pname, tag in (("WaspVK9", "grip_R", "wasp_grip"), ("CorvinAR7", "reload_charge_L", "corvin_charge"),
                              ("Bastion12", "support_L", "bastion_support")):
        pose_render(wname, pname, {"a": (0.25, 0.25, 0.1), "b": (-0.25, 0.1, -0.25), "c": (0.0, -0.3, 0.2)}, tag)
    low.hide_render = False

if STAGE == "geo":
    json.dump(REPORT, open(os.path.join(OUT_DIR, "geo_report.json"), "w"), indent=1)
    log("geo done")
    sys.exit(0)

# ---------------------------------------------------------------- floaters, contact, label bake, bake.blend
FLO = floaters()
CONTACT, REPORT["contact_vertices"] = glove_contact()
REPORT["penetration"] = PENETRATION
for k, v in PENETRATION.items():
    log("penetration %-28s %4d hand triangles through the weapon, deepest %.2f mm" % (k, v["tris"], v["depth_mm"]))
log("glove contact: %s" % REPORT["contact_vertices"])
from mathutils.kdtree import KDTree  # noqa: E402
kdt = KDTree(len(co_low_mm))
for i, c in enumerate(co_low_mm):
    kdt.insert(Vector(c), i)
kdt.balance()


def contact_at(pts_mm):
    out = np.zeros((len(pts_mm), 3))
    for i, q in enumerate(pts_mm):
        out[i] = CONTACT[kdt.find(Vector(q))[1]]
    return out


hco, _, _, _, _ = high_arrays()
hc = contact_at(hco)
attr_face_label(high, "labm", HMAT)
attr_float_color(high, "lab0", np.stack([HMAT / 32.0, np.clip(HSEAM_D, -8, 8) / 16.0 + 0.5, HHEIGHT / 4.0 + 0.5], 1))
attr_float_color(high, "lab1", np.stack([HSEAM_A / 2000.0 + 0.5, hc[:, 0], hc[:, 1]], 1))
attr_float_color(high, "lab2", np.stack([hc[:, 2], np.zeros(len(hc)), np.zeros(len(hc))], 1))
attr_float_color(high, "lab3", np.stack([HPU / 2000.0 + 0.5, HPV / 2000.0 + 0.5, HPW], 1))
# pieces per bake part: the fabric high split by part, the floaters copied to every part they overlap
# round 2: the low is triangulated before the split, as it ships, so the bake's tangent frames are the game's
triangulate(low)
LOWS = split_by_part(low, "%s_low", keep_normals=True)
HIGHS = split_by_part(high, "%s_high", overlap_mm=float(opt("--high-overlap", 5.0)))
highs_of = {bp: [h] for bp, h in HIGHS.items()}
for k, (fo, bp0, label) in enumerate(FLO):
    f = bp0 if label in ("pad", "rib") else None
    mat_, sd_, sa_ = floater_labels(fo, label, f)
    me = fo.data
    fco = np.empty(len(me.vertices) * 3)
    me.vertices.foreach_get("co", fco)
    fco = fco.reshape(-1, 3)
    fc = contact_at(fco)
    attr_face_label(fo, "labm", mat_)
    attr_float_color(fo, "lab0", np.stack([mat_ / 32.0, np.clip(sd_, -8, 8) / 16.0 + 0.5, np.full(len(fco), 0.5)], 1))
    attr_float_color(fo, "lab1", np.stack([sa_ / 2000.0 + 0.5, fc[:, 0], fc[:, 1]], 1))
    attr_float_color(fo, "lab2", np.stack([fc[:, 2], np.zeros(len(fco)), np.zeros(len(fco))], 1))
    attr_float_color(fo, "lab3", np.stack([np.full(len(fco), 0.5), np.full(len(fco), 0.5), np.zeros(len(fco))], 1))
    me.transform(Matrix.Scale(0.001, 4))
    me.update()
    lo_box = fco.min(0) - 2.0, fco.max(0) + 2.0
    for bp, lo in LOWS.items():
        lco = np.empty(len(lo.data.vertices) * 3)
        lo.data.vertices.foreach_get("co", lco)
        lco = lco.reshape(-1, 3) * 1000.0
        if not np.all((lco >= lo_box[0]) & (lco <= lo_box[1]), axis=1).any():
            continue
        c = fo.copy()
        c.data = fo.data
        c.name = "%s_%s_floater_high" % (fo.name.replace("_floater", ""), bp)
        COLL.objects.link(c)
        c["part"] = bp
        c["floater"] = True
        highs_of[bp].append(c)
    bpy.data.objects.remove(fo, do_unlink=True)
REPORT["floaters"] = {bp: [h.name for h in hs[1:]] for bp, hs in highs_of.items()}
if RENDER and "--no-floater-render" not in args:
    if scene.camera is None:
        clay_scene()
    scene.camera.data.lens = 60
    low.hide_render = True
    for o in LOWS.values():
        o.hide_render = True
    for hs in highs_of.values():
        for h in hs:
            h.hide_render = False
    clay_views([h for hs in highs_of.values() for h in hs], "hfl",
               {"guard": (0.02, 0.03, 0.20), "fingers": (0.06, 0.20, 0.16), "palm": (0.05, 0.05, -0.22),
                "wrist": (0.10, -0.14, 0.16), "sleeve": (-0.16, -0.22, 0.10), "radial": (0.24, 0.02, 0.05)},
               target=(0.0, 0.04, 0.0), samples=40)
    for hs in highs_of.values():
        for h in hs:
            h.hide_render = True
CAGE_MM, RAY_MM = 2.5, 8.0
LAB = label_bake(LOWS, highs_of, SIZE, CAGE_MM, RAY_MM)
np.savez_compressed(os.path.join(BAKE_DIR, "labels_%d.npz" % SIZE), **{k: v.astype(np.float32) for k, v in LAB.items()})
# bake.blend in the right hand's Unity-equivalent working frame (metres, O_R applied): to_model (-x, z, y)
for o in list(LOWS.values()) + [h for hs in highs_of.values() for h in hs]:
    o.data.materials.clear()
    if o.data.users > 1:
        o.data = o.data.copy()
    o.data.transform(Matrix.Translation(O_R))
    o.data.update()
for o in list(bpy.data.objects):
    if o not in LOWS.values() and o not in [h for hs in highs_of.values() for h in hs] and o not in (low, high):
        if o.type in ("MESH", "LIGHT", "CAMERA") and o.name not in ("Hand_R",):
            bpy.data.objects.remove(o, do_unlink=True)
high.hide_render = True
bpy.data.objects.remove(high, do_unlink=True)
low.hide_set(False)
keep_low = low
bpy.context.view_layer.objects.active = None
for o in list(LOWS.values()) + [h for hs in highs_of.values() for h in hs]:
    o.hide_render = False
low_tmp_parent = None
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(BAKE_DIR, "bake.blend"), compress=True)
log("bake.blend written")
# remove the bake pieces again before the export
for o in list(LOWS.values()) + [h for hs in highs_of.values() for h in hs]:
    if o.name in bpy.data.objects:
        bpy.data.objects.remove(o, do_unlink=True)

# ---------------------------------------------------------------- FBX + rig.json (v1's export, unchanged axes)
triangulate(low)
low.name = low.data.name = "Hand_R"
low.data.materials.clear()
mat_final = bpy.data.materials.new(NAME)
low.data.materials.append(mat_final)
left = low.copy()
left.data = low.data.copy()
COLL.objects.link(left)
left.name = left.data.name = "Hand_L"
# round 1: the left (support) arm's sleeve has its own folds (SLEEVE_FOLDS_L), same topology and UVs
_lco = np.empty(len(left.data.vertices) * 3)
left.data.vertices.foreach_get("co", _lco)
_lco = _lco.reshape(-1, 3)
_moved = 0
for vi, ci in enumerate(LIVE):
    if ci in LEFT_CO:
        _lco[vi] = LEFT_CO[ci] / 1000.0
        _moved += 1
set_coords(left, _lco)
log("left sleeve: %d vertices on its own folds" % _moved)
REPORT["left_sleeve_vertices"] = _moved
mirror_mesh(left, (1, 0, 0))
for vg in left.vertex_groups:
    vg.name = vg.name[:-2] + "_L"
for o, t in ((low, O_R), (left, MIRROR_X @ O_R)):
    o.data.transform(Matrix.Translation(t))
    o.data.update()
arm = make_armature(NAME, [("_R", Matrix.Translation(O_R), False),
                           ("_L", Matrix.Translation(MIRROR_X @ O_R) @ MIRROR_X, True)])
for o in (low, left):
    o.parent = arm
    md = o.modifiers.new("Armature", "ARMATURE")
    md.object = arm
ntri = tris_of(low) + tris_of(left)
log("both hands: %d triangles (LOD0 budget 8000)" % ntri)
assert ntri <= 8000, ntri
rest = {}
for b in arm.data.bones:
    rest[b.name] = {"parent": b.parent.name if b.parent else None, "head": to_unity(b.head_local), "tail": to_unity(b.tail_local),
                    "up": to_unity(b.z_axis.normalized())}
_dev = max(float(np.abs(np.array(rest[n][k]) - np.array(SHIP["bones"][n][k])).max()) for n in SHIP["bones"] for k in ("head", "tail", "up"))
log("rig.json bones against the shipped rig: largest difference %.6f" % _dev)
assert _dev < 2e-4, _dev
rig = {"name": NAME, "units": "metres", "space": "Unity model space of FPHands.fbx (x right, y up, z forward)",
       "bindWristRight": to_unity(O_R), "bones": rest,
       "order": [b.name for b in arm.data.bones],
       "triangles": {"Hand_R": tris_of(low), "Hand_L": tris_of(left)},
       "texelDensityPxPerCm": REPORT["texel_density_px_per_cm"],
       "uvCoverage": REPORT["uv_coverage"], "textureSize": SIZE}
for o in (low, left):
    mirror_mesh(o, (0, 1, 0))
bpy.context.view_layer.objects.active = arm
bpy.ops.object.mode_set(mode="EDIT")
for eb in arm.data.edit_bones:
    z = eb.z_axis.copy()
    eb.head = (eb.head.x, -eb.head.y, eb.head.z)
    eb.tail = (eb.tail.x, -eb.tail.y, eb.tail.z)
    eb.align_roll(Vector((z.x, -z.y, z.z)))
bpy.ops.object.mode_set(mode="OBJECT")
bpy.ops.object.select_all(action="DESELECT")
for o in (arm, low, left):
    o.select_set(True)
bpy.ops.export_scene.fbx(
    filepath=os.path.join(OUT_DIR, NAME + ".fbx"), use_selection=True, apply_scale_options="FBX_SCALE_UNITS",
    axis_forward="-Z", axis_up="Y", bake_space_transform=False, object_types={"ARMATURE", "MESH"},
    mesh_smooth_type="OFF", use_tspace=True, add_leaf_bones=False, primary_bone_axis="Y",
    secondary_bone_axis="X", use_armature_deform_only=True, bake_anim=False, path_mode="STRIP",
    embed_textures=False, use_mesh_modifiers=False)
with open(os.path.join(OUT_DIR, NAME + ".rig.json"), "w") as f:
    json.dump(rig, f, indent=2)
REPORT["triangles_both"] = ntri
json.dump(REPORT, open(os.path.join(OUT_DIR, "build_report.json"), "w"), indent=1)
log("exported %s" % os.path.join(OUT_DIR, NAME + ".fbx"))

"""
Grip poses for FPHands on each weapon: solves where the hands sit and how the fingers close, checks
them against the weapon's LOD0 mesh, and writes Assets/Roomfire/Art/Hands/HandPoses.json.

    python -I hand_poses.py <repo root> [--weapons A,B] [--renders DIR] [--hands-root DIR] [--out FILE]

Everything happens in Unity numbers (hands_rig.py): the weapon's model space, metres, x right,
y up, z forward, the origin at the trigger blade (DECISIONS 43). The rig files' gripHand and
supportHand anchors seed the placement; the rest is measured on the mesh.

Per pose:
  1. Rigid placement. The hand is turned so its palm faces the part it holds (a pistol grip or
     stock wrist from the right, a handguard or pump from below and left, a magazine from the left,
     the charging handle from behind), then pushed off the mesh along its outward normals until no
     palm or wrist vertex is inside, then brought back until the palm touches.
  2. Fingers close joint by joint, proximal first (the closing order of a real grasp): each joint
     turns until a vertex of its own segment or of a segment beyond it would sink more than
     CONTACT into the weapon (or into the other hand, for the pistol's support hand), and stops
     there. Joint limits stop a finger that finds nothing.
  3. The trigger finger and the thumb are steered instead: coordinate descent on their joint
     angles towards a target (the trigger blade's face; a thumb rest on the frame's left side),
     with the same no-sink rule.
  4. The forearm turns towards an elbow point (camera space, carried into weapon space through the
     rig's aim pose), at most MAX_WRIST degrees off the hand's own axis.
Checks: the deepest any hand vertex sits inside the weapon (penetration) and the distance from
each contact landmark (palm centre, finger and thumb pads) to the nearest weapon surface (gap),
both in mm. The sign of a distance comes from the nearest face's normal, confirmed by a ray
through the solid (a sharp edge's wrong face normal would otherwise read as inside).

HandPoses.json schema (see DECISIONS 87):
  {
    "space": text, "units": "metres", "quaternion": "x, y, z, w (UnityEngine.Quaternion)",
    "bones": [bone names, rig order],
    "weapons": {
      "<Weapon>": {
        "poses": {
          "<pose>": {                     # grip_R, support_L, and on CorvinAR7 reload_magazine_L, reload_charge_L
            "hand": "R" | "L",
            "follows": null | "<part>",   # a part of the weapon's rig whose motion the pose rides with
            "wrist": {"position": [x, y, z], "rotation": [x, y, z, w]},
            "bones": {"<bone>": {"position": [x, y, z],   # posed head, weapon space
                                 "delta": [x, y, z, w],    # D: posed world rotation = weapon rotation * D * rest rotation
                                 "local": [x, y, z, w]}},  # D_parent^-1 * D (D itself for the forearm, the root)
            "metrics": {"maxPenetrationMm": n, "maxGapMm": n, "gapsMm": {landmark: n}}
          }
        }
      }
    }
  }
Rest rotations are the bones' rotations in FPHands' bind pose relative to the FPHands root (as the
imported prefab holds them). With rest local rotation L0_b and rest root-relative rotation R_b,
Unity's localRotation_b = L0_b * (inverse(R_b) * local_b * R_b); the root bone (forearm) takes
rotation = weapon.rotation * delta * R_b and position = weapon.TransformPoint(position).
"""
import json
import math
import os
import sys
import time

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hands_rig as hr  # noqa: E402
from hands_rig import rot, swing  # noqa: E402

ROOT = os.path.abspath(sys.argv[1])


def opt(flag, default):
    return sys.argv[sys.argv.index(flag) + 1] if flag in sys.argv else default


HANDS_ROOT = os.path.abspath(opt("--hands-root", ROOT))
HANDS_DIR = os.path.join(HANDS_ROOT, "Assets", "Roomfire", "Art", "Hands")
OUT = opt("--out", os.path.join(HANDS_DIR, "HandPoses.json"))
RENDERS = opt("--renders", None)
ALL = ["WaspVK9", "HaldenPDW4", "CorvinAR7", "Bastion12", "TallowDMR", "MorrowM60R"]
WEAPONS = opt("--weapons", ",".join(ALL)).split(",")
T0 = time.time()

CONTACT = 0.0004          # m: a joint stops when its segments would come closer than this
MAX_WRIST = 60.0          # deg: forearm off the hand's own axis (wrist flexion reaches about 80, deviation 35)
X, Y, Z = np.eye(3)


def log(*a):
    print("[HandPoses] %6.0fs" % (time.time() - T0), *a, flush=True)


def unit(v):
    v = np.asarray(v, float)
    return v / np.linalg.norm(v)


# ----------------------------------------------------------------------------- weapon geometry

class Solid:
    """A triangle mesh in Unity numbers with signed distances (negative inside)."""

    def __init__(self, V, F):
        self.V, self.F = V, F
        self.bvh = BVHTree.FromPolygons([tuple(v) for v in V], [tuple(f) for f in F])

    def sdist(self, pts, reach=0.03):
        out = np.full(len(pts), reach)
        for i, p in enumerate(pts):
            pv = Vector(p)
            loc, nrm, _, d = self.bvh.find_nearest(pv, reach)
            if loc is None:
                continue
            diff = pv - loc
            if diff.dot(nrm) >= 0 or d < 1e-7:
                out[i] = d
                continue
            # confirm: from inside, a ray going on away from the surface meets a back face
            hit = self.bvh.ray_cast(pv, diff.normalized(), 0.25)
            out[i] = -d if hit[0] is not None and hit[1].dot(diff) > 0 else d
        return out

    def ray(self, o, d, dist=0.5):
        h = self.bvh.ray_cast(Vector(o), Vector(unit(d)), dist)
        return None if h[0] is None else np.array(h[0])


def load_weapon(name):
    art = os.path.join(ROOT, "Assets", "Roomfire", "Art", "Weapons", name)
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.join(art, name + ".fbx"))
    new = [o for o in bpy.data.objects if o not in before]
    root = next(o for o in new if o.type == "MESH" and o.name.endswith("_LOD0"))
    parts = [root] + [o for o in root.children_recursive if o.type == "MESH"]
    V, F, off = [], [], 0
    for o in parts:
        me = o.data
        mw = np.array(o.matrix_world)
        co = np.empty(len(me.vertices) * 3)
        me.vertices.foreach_get("co", co)
        co = co.reshape(-1, 3) @ mw[:3, :3].T + mw[:3, 3]
        V.append(co @ hr.BM.T)
        F += [[i + off for i in list(p.vertices)[::-1]] for p in me.polygons]
        off += len(co)
    for o in new:
        bpy.data.objects.remove(o, do_unlink=True)
    rig = json.load(open(os.path.join(art, name + ".rig.json")))
    return Solid(np.concatenate(V), F), rig


# ----------------------------------------------------------------------------- per-weapon setup
# tilt: the grip's lean (deg from vertical, bottom towards the back); top: the back of the grip's top
# (where the web of the hand sits) above gripHand along the grip axis, m; yaw: palm turned about the
# grip axis (deg, + turns the fingers towards the left side); pitch: hand turned about its dorsal axis
# (deg, + lifts the fingers); support: kind of support hold; sp_*: its placement.
CFG = {
    "WaspVK9": dict(tilt=18, top=0.019, yaw=-38, pitch=26, support="pistol", thumb=(-0.006, 0.000, 0.004)),
    "HaldenPDW4": dict(tilt=24, top=0.016, yaw=-38, pitch=26, support="handguard", sp_roll=22, sp_yaw=28),
    "CorvinAR7": dict(tilt=26, top=0.016, yaw=-38, pitch=26, support="handguard", sp_roll=22, sp_yaw=28),
    "Bastion12": dict(tilt=58, top=0.024, yaw=-18, pitch=24, support="handguard", sp_roll=18, sp_yaw=30),
    "TallowDMR": dict(tilt=55, top=0.024, yaw=-18, pitch=24, support="handguard", sp_roll=18, sp_yaw=30),
    "MorrowM60R": dict(tilt=22, top=0.016, yaw=-38, pitch=26, support="handguard", sp_roll=22, sp_yaw=28),
}
# elbows in camera space (Unity, m), carried into weapon space by the rig's aim position
ELBOW = {"R": np.array([0.20, -0.40, 0.04]), "L": np.array([-0.22, -0.40, 0.14])}
ELBOW_PISTOL = {"R": np.array([0.12, -0.30, 0.10]), "L": np.array([-0.12, -0.30, 0.10])}

for item in [a for i, a in enumerate(sys.argv) if i > 0 and sys.argv[i - 1] == "--set"]:
    key, val = item.split("=")
    wn, field = key.split(".")
    CFG[wn][field] = float(val)

LIMITS = {1: (-10, 95), 2: (0, 105), 3: (-5, 80)}
THUMB_LIMITS = {"thumb_01": [(-40, 75), (-55, 55), (-45, 45)], "thumb_02": [(-10, 70)], "thumb_03": [(-15, 80)]}


# ----------------------------------------------------------------------------- hand helpers

class Ctx:
    def __init__(self, hand, solids):
        self.h = hand
        self.solids = solids
        s = hand.s
        self.seg = {}
        for f, chain in hr.CHAINS.items():
            for k, short in enumerate(chain):
                beyond = chain[k:]
                self.seg[short] = np.where(np.isin(hand.dominant, [b + s for b in beyond]))[0]
        core = ["palm", "wrist"]
        self.core = np.where(np.isin(hand.dominant, [b + s for b in core]))[0]
        self.forearm = np.where(hand.dominant == "forearm" + s)[0]
        self.core_thumb = np.where(np.isin(hand.dominant, ["palm" + s, "wrist" + s, "thumb_01" + s]))[0]
        self.marks = landmarks(hand)

    def sd(self, pts):
        d = self.solids[0].sdist(pts)
        for o in self.solids[1:]:
            d = np.minimum(d, o.sdist(pts))
        return d


def landmarks(h):
    """Vertex indices of the contact landmarks: palm centre and the pads of the distal segments."""
    s = h.s
    out = {}
    pal = -h.dorsal_axis
    for f, chain in hr.CHAINS.items():
        bn = chain[2] + s
        L = np.linalg.norm(h.tail[bn] - h.head[bn])
        idx = np.where(h.dominant == bn)[0]
        along = (h.co[idx] - h.head[bn]) @ h.dir[bn]
        ok = idx[(along > 0.3 * L) & (along < 0.7 * L)]
        palmar = -h.up[bn]
        out[f] = int(ok[np.argmax((h.co[ok] - h.head[bn]) @ palmar)])
    idx = np.where(h.dominant == "palm" + s)[0]
    rel = h.co[idx] - h.head["wrist" + s]
    fy, rx = rel @ h.finger_axis, rel @ h.radial_axis
    ok = idx[(fy > 0.035) & (fy < 0.065) & (np.abs(rx) < 0.014)]
    out["palm"] = int(ok[np.argmax((h.co[ok] - h.head["wrist" + s]) @ pal)])
    return out


def frame_rotation(h, radial, finger, dorsal):
    """Rotation taking the hand's rest axes onto the given ones (re-orthogonalised on dorsal first)."""
    d = unit(dorsal)
    f = unit(finger - d * np.dot(finger, d))
    r = np.cross(f, d) if np.dot(np.cross(f, d), radial) > 0 else -np.cross(f, d)
    T = np.stack([r, f, d], 1)
    R = T @ h.rest_frame().T
    if np.linalg.det(R) < 0:
        raise ValueError("frame handedness does not match the %s hand" % h.side)
    return R


def place_out(ctx, R, t, push_dir, idx=None, iters=40):
    """Moves the hand off the mesh (core vertices), then back along -push_dir until it touches."""
    h = ctx.h
    idx = ctx.core if idx is None else idx
    ang = {}
    for _ in range(iters):
        D, P = h.fk(R, t, ang)
        pts = h.skin(D, P, idx)
        d = ctx.sd(pts)
        m = d.min()
        if m >= CONTACT:
            break
        t = t + push_dir * (CONTACT - m + 0.0005)
    # come back until contact
    lo, hi = 0.0, 0.04
    for _ in range(18):
        mid = 0.5 * (lo + hi)
        D, P = h.fk(R, t - push_dir * mid, ang)
        if ctx.sd(h.skin(D, P, idx)).min() >= CONTACT:
            lo = mid
        else:
            hi = mid
    return t - push_dir * lo


def snug(ctx, R, t, dirs, idx=None, reach=0.05):
    """Moves the hand along each direction in turn as far as it goes without sinking in."""
    h = ctx.h
    idx = ctx.core if idx is None else idx
    for d in dirs:
        d = unit(d)
        lo, hi = 0.0, reach
        if ctx.sd(h.skin(*h.fk(R, t + d * hi, {}), idx)).min() >= CONTACT:
            t = t + d * hi
            continue
        for _ in range(16):
            mid = 0.5 * (lo + hi)
            if ctx.sd(h.skin(*h.fk(R, t + d * mid, {}), idx)).min() >= CONTACT:
                lo = mid
            else:
                hi = mid
        t = t + d * lo
    return t


def min_dist(ctx, R, t, ang, idx, Rf=None):
    D, P = ctx.h.fk(R, t, ang, Rf)
    return ctx.sd(ctx.h.skin(D, P, idx)).min()


def close_finger(ctx, R, t, ang, finger, pre=(0, 18, 12), limits=LIMITS, step=2.0):
    """Joint by joint from the knuckle: turn until a segment from this one on would touch."""
    chain = hr.CHAINS[finger]
    for k, short in enumerate(chain):
        prev = ang.get(short, (0.0, 0.0))
        ang[short] = (float(pre[k]), prev[1] if len(prev) > 1 else 0.0)
    for k, short in enumerate(chain):
        idx = ctx.seg[short]
        lo_lim, hi_lim = limits[k + 1]
        a = ang[short][0]
        spread = ang[short][1] if len(ang[short]) > 1 else 0.0
        if min_dist(ctx, R, t, ang, idx) < CONTACT:
            # already touching at the pre-curl: straighten the joints beyond first, then this one
            for later in chain[k + 1:]:
                ang[later] = (0.0, ang[later][1])
        if min_dist(ctx, R, t, ang, idx) < CONTACT:
            # still touching: open up until clear (or to the lower limit)
            while a > lo_lim and min_dist(ctx, R, t, {**ang, short: (a, spread)}, idx) < CONTACT:
                a -= step
            ang[short] = (max(a, lo_lim), spread)
            continue
        while a + step <= hi_lim:
            trial = {**ang, short: (a + step, spread)}
            if min_dist(ctx, R, t, trial, idx) < CONTACT:
                lo, hi = a, a + step
                for _ in range(5):
                    mid = 0.5 * (lo + hi)
                    if min_dist(ctx, R, t, {**ang, short: (mid, spread)}, idx) < CONTACT:
                        hi = mid
                    else:
                        lo = mid
                a = lo
                break
            a += step
        ang[short] = (a, spread)
    return ang


def steer(ctx, R, t, ang, shorts, mark, target, limits, w_pen=4000.0, iters=80, step0=6.0, n_rand=300):
    """Coordinate descent on the given joints' angles: the landmark onto the target, nothing sunk."""
    h = ctx.h
    idx = np.unique(np.concatenate([ctx.seg[s] for s in shorts]))
    vi = ctx.marks[mark]

    def cost(a):
        D, P = h.fk(R, t, a)
        p = h.skin(D, P, np.array([vi]))[0]
        d = ctx.sd(h.skin(D, P, idx))
        pen = np.clip(CONTACT - d, 0, None)
        return float(np.linalg.norm(p - target)) + w_pen * float((pen ** 2).sum()) ** 0.5 * 0.05

    dims = [(s, j) for s in shorts for j in range(len(limits[s]))]
    cur = {k: tuple(v) for k, v in ang.items()}
    for s in shorts:
        v = list(cur.get(s, (0.0,)))
        v += [0.0] * (len(limits[s]) - len(v))
        cur[s] = tuple(v)
    best = cost(cur)
    rng = np.random.default_rng(7)
    for _ in range(n_rand):                       # coarse random search inside the limits first
        trial = dict(cur)
        for sh in shorts:
            trial[sh] = tuple(float(rng.uniform(*limits[sh][j])) for j in range(len(limits[sh])))
        c = cost(trial)
        if c < best:
            best, cur = c, trial
    step = step0
    for _ in range(iters):
        improved = False
        for s, j in dims:
            for sgn in (1, -1):
                v = list(cur[s])
                v[j] = float(np.clip(v[j] + sgn * step, *limits[s][j]))
                trial = {**cur, s: tuple(v)}
                c = cost(trial)
                if c < best - 1e-7:
                    best, cur, improved = c, trial, True
                    break
        if not improved:
            step *= 0.5
            if step < 0.25:
                break
    return cur, best


def forearm_rotation(h, R, t, elbow_w):
    d0 = R @ h.dir["forearm" + h.s]                          # forearm axis if the wrist were straight
    want = unit(t - elbow_w)
    ang = math.degrees(math.acos(np.clip(np.dot(d0, want), -1, 1)))
    if ang > MAX_WRIST:
        axis = unit(np.cross(d0, want))
        want = rot(axis, MAX_WRIST) @ d0
    return swing(d0, want) @ R


def metrics(ctx, R, t, ang, Rf, contacts):
    h = ctx.h
    D, P = h.fk(R, t, ang, Rf)
    pts = h.skin(D, P)
    d = ctx.sd(pts)                     # the weapon, and for the pistol's support hand the gun hand too
    pen = float(max(0.0, -d.min())) * 1000
    gaps = {}
    for c in contacts:
        gaps[c] = round(float(max(0.0, d[ctx.marks[c]])) * 1000, 2)
    return {"maxPenetrationMm": round(pen, 2), "maxGapMm": max(gaps.values()) if gaps else 0.0, "gapsMm": gaps}, D, P, pts


# ----------------------------------------------------------------------------- weapon features

def grip_frame(sol, rig, cfg):
    g = unit([0, math.cos(math.radians(cfg["tilt"])), math.sin(math.radians(cfg["tilt"]))])
    k = unit(np.cross(X, g))                                  # forward, across the grip
    a = np.array(rig["gripHand"], float)
    # gripHand lies inside the grip: cast outwards from it (a cast from outside can start inside a stock)
    back = sol.ray(a, -k, 0.08)
    front = sol.ray(a, k, 0.08)
    right = sol.ray(a, X, 0.08)
    left = sol.ray(a, -X, 0.08)
    c = a.copy()
    if back is not None and front is not None:
        c = 0.5 * (back + front)
    half_w = 0.5 * (right[0] - left[0]) if right is not None and left is not None else 0.016
    depth = float(np.dot(front - back, k)) if back is not None and front is not None else 0.05
    return dict(g=g, k=k, c=c, half_w=half_w, depth=depth, back=back)


def trigger_point(sol):
    hits = []
    for y in np.arange(-0.004, -0.034, -0.002):
        p = sol.ray([0, y, 0.014], -Z, 0.03)
        if p is not None and -0.016 < p[2] < 0.013:
            hits.append(p)
    if not hits:
        return np.array([0.0, -0.015, 0.0])
    hits = np.array(hits)
    return hits[len(hits) * 3 // 5]


def support_frame(sol, rig):
    s = np.array(rig["supportHand"], float)
    top = sol.ray(s - Y * 0.1, Y, 0.3)             # first surface above the anchor point (the underside)
    lft = sol.ray(s + Y * 0.02 - X * 0.1, X, 0.2)
    rgt = sol.ray(s + Y * 0.02 + X * 0.1, -X, 0.2)
    under = top if top is not None else s
    cx = 0.0
    half = 0.5 * (rgt[0] - lft[0]) if lft is not None and rgt is not None else 0.02
    return dict(s=s, under=under, half=half, cx=cx)


# ----------------------------------------------------------------------------- poses

def grip_attempt(h, ctx, sol, gf, trig, cfg, yaw, pitch, top):
    """One rigid placement on the grip plus the finger closing; returns (score, R, t, ang, metrics)."""
    g, k = gf["g"], gf["k"]
    # palm on the grip's right side, turned by yaw about the grip axis; the web at the back strap's top
    dorsal = rot(g, -yaw) @ X
    kk = unit(np.cross(dorsal, g))
    if np.dot(kk, Z) < 0:
        kk = -kk
    p = math.radians(pitch)
    radial = math.cos(p) * g - math.sin(p) * kk
    finger = math.sin(p) * g + math.cos(p) * kk
    R = frame_rotation(h, radial, finger, dorsal)
    web_h = h.to_rest([33.0, 58.0, -10.0])
    web_target = gf["c"] + g * top - k * (0.5 * gf["depth"] - 0.004) + X * 0.004
    t = web_target - R @ (web_h - h.head["wrist_R"])
    t = place_out(ctx, R, t, dorsal, idx=ctx.core)
    # the back strap deep in the web, then the palm flat on the panel
    for _ in range(2):
        t = snug(ctx, R, t, [unit(radial * 0.25 + finger), -dorsal], reach=0.03)
    # middle, ring and pinky close on the grip from a light pre-curl
    ang = {"index_01": (35.0, 0.0), "index_02": (45.0, 0.0), "index_03": (15.0, 0.0)}
    for f in ("middle", "ring", "pinky"):
        ang = close_finger(ctx, R, t, ang, f, pre=(5, 30, 15))
    # trigger finger: the distal pad on the blade's face
    lim = {"index_01": [(-10, 80), (-20, 20)], "index_02": [(0, 100)], "index_03": [(-5, 70)]}
    ang, _ = steer(ctx, R, t, ang, ["index_01", "index_02", "index_03"], "index", trig, lim, n_rand=150)
    # thumb: round the back strap onto the frame's left side, pointing forward
    thumb_t = gf["c"] + g * (top - 0.006) + k * (0.5 * gf["depth"] + 0.006) - X * (gf["half_w"] + 0.008)
    ang, _ = steer(ctx, R, t, ang, ["thumb_01", "thumb_02", "thumb_03"], "thumb", thumb_t, THUMB_LIMITS, n_rand=150)
    D, P = h.fk(R, t, ang)
    th_err = float(np.linalg.norm(h.skin(D, P, np.array([ctx.marks["thumb"]]))[0] - thumb_t)) * 1000
    contacts = ["palm", "middle", "ring", "index"] + (["pinky"] if cfg["support"] != "pistol" else [])
    m, _, _, _ = metrics(ctx, R, t, ang, None, contacts)
    gaps = list(m["gapsMm"].values())
    score = (m["maxGapMm"] + 0.5 * float(np.mean(gaps)) + 1.5 * m["gapsMm"]["index"] + 6.0 * m["maxPenetrationMm"] + 0.08 * th_err
             + 0.05 * abs(yaw - cfg["yaw"]) + 0.05 * abs(pitch - cfg["pitch"]))
    m["thumbOffTargetMm"] = round(th_err, 1)
    return score, R, t, ang, m



def solve_grip(H, sol, rig, cfg, name):
    """Searches the rigid placement (yaw, pitch, height) around the weapon's settings for the best hold."""
    h = H["R"]
    ctx = Ctx(h, [sol])
    gf = grip_frame(sol, rig, cfg)
    trig = trigger_point(sol)
    best = None
    for yaw in cfg["yaw"] + np.array([-12.0, -6.0, 0.0, 6.0, 12.0]):
        for pitch in cfg["pitch"] + np.array([-10.0, -4.0, 2.0, 8.0]):
            for top in cfg["top"] + np.array([-0.012, -0.006, 0.0, 0.006]):
                r = grip_attempt(h, ctx, sol, gf, trig, cfg, float(yaw), float(pitch), float(top))
                if best is None or r[0] < best[0]:
                    best = r + ((float(yaw), float(pitch), float(top)),)
    score, R, t, ang, m0, chosen = best
    elbow = (ELBOW_PISTOL if cfg["support"] == "pistol" else ELBOW)["R"] - np.array(rig["aim"])
    Rf = forearm_rotation(h, R, t, elbow)
    m, D, P, pts = metrics(ctx, R, t, ang, Rf, list(m0["gapsMm"]))
    m["trigger"] = [round(v, 4) for v in trig.tolist()]
    m["thumbOffTargetMm"] = m0["thumbOffTargetMm"]
    m["placement"] = {"yaw": chosen[0], "pitch": chosen[1], "top": round(chosen[2], 4)}
    log(name, "grip_R", m)
    return dict(hand="R", D=D, P=P, pts=pts, metrics=m, follows=None)


def support_attempt(h, ctx, sol, rig, cfg, gf, sf, q):
    """One placement of the support hand; q holds the varied settings. Returns (score, R, t, ang, contacts, thumb error)."""
    if cfg["support"] == "pistol":
        g, k = gf["g"], gf["k"]
        # palm on the grip's left side over the gun hand's fingertips, fingers forward and down
        # round the front of the gun hand, thumb forward along the frame under the gun hand's thumb
        n = unit(X + 0.25 * Y)
        dorsal = -n
        finger = unit(-q["drop"] * g + k)
        finger = unit(finger - dorsal * np.dot(finger, dorsal))
        radial = np.cross(dorsal, finger)
        R = frame_rotation(h, radial, finger, dorsal)
        target = gf["c"] - X * (gf["half_w"] + 0.020) + g * q["dy"] + k * q["dz"]
        thumb_t = gf["c"] + g * (cfg["top"] - 0.030) + k * (0.5 * gf["depth"] + 0.028) - X * (gf["half_w"] + 0.010)
        pre, contacts = (10, 20, 10), ["palm", "index", "middle", "thumb"]
    else:
        # palm under the handguard's lower left, fingers across under it and up its right side,
        # thumb along its left side
        n = unit(rot(Z, -q["roll"]) @ Y)
        dorsal = -n
        across = unit(np.cross(n, Z))
        finger = rot(dorsal, q["yaw"]) @ across
        radial = np.cross(dorsal, finger)
        if np.dot(radial, Z) < 0:
            finger = rot(dorsal, -q["yaw"]) @ across
            radial = np.cross(dorsal, finger)
        R = frame_rotation(h, radial, finger, dorsal)
        target = sf["under"] - X * 0.012 + Z * q["dz"]
        thumb_t = sf["under"] + Y * 0.022 - X * (sf["half"] + 0.008) + Z * (0.045 + q["dz"])
        pre, contacts = (5, 15, 10), ["palm", "index", "middle", "ring"]
    t = target - R @ (h.co[ctx.marks["palm"]] - h.head["wrist_L"])
    t = place_out(ctx, R, t, dorsal, idx=ctx.core_thumb)
    t = snug(ctx, R, t, [-dorsal], idx=ctx.core_thumb, reach=0.02)
    ang = {}
    for f in ("index", "middle", "ring", "pinky"):
        ang = close_finger(ctx, R, t, ang, f, pre=pre)
    ang, _ = steer(ctx, R, t, ang, ["thumb_01", "thumb_02", "thumb_03"], "thumb", thumb_t, THUMB_LIMITS, n_rand=150)
    D, P = h.fk(R, t, ang)
    th_err = float(np.linalg.norm(h.skin(D, P, np.array([ctx.marks["thumb"]]))[0] - thumb_t)) * 1000
    m, _, _, _ = metrics(ctx, R, t, ang, None, contacts)
    score = m["maxGapMm"] + 0.5 * float(np.mean(list(m["gapsMm"].values()))) + 6.0 * m["maxPenetrationMm"] + 0.05 * th_err
    return score, R, t, ang, contacts, th_err


def solve_support(H, sol, rig, cfg, name, right_pts=None):
    h = H["L"]
    gf = grip_frame(sol, rig, cfg)
    sf = support_frame(sol, rig)
    if cfg["support"] == "pistol":
        ctx = Ctx(h, [sol, Solid(right_pts, H["R"].faces)])     # the support hand wraps the gun hand
        grid = [dict(drop=dr, dy=dy, dz=dz) for dr in (0.2, 0.4, 0.65) for dy in (-0.006, 0.0, 0.006)
                for dz in (0.0, 0.01, 0.02)]
        elbow = ELBOW_PISTOL["L"] - np.array(rig["aim"])
    else:
        ctx = Ctx(h, [sol])
        grid = [dict(roll=cfg["sp_roll"] + dr, yaw=cfg["sp_yaw"] + dyw, dz=dz) for dr in (-10, 0, 10)
                for dyw in (-12, 0, 12) for dz in (-0.02, 0.0, 0.02)]
        elbow = ELBOW["L"] - np.array(rig["aim"])
    best = None
    for q in grid:
        r = support_attempt(h, ctx, sol, rig, cfg, gf, sf, q)
        if best is None or r[0] < best[0]:
            best = r + (q,)
    score, R, t, ang, contacts, th_err, q = best
    Rf = forearm_rotation(h, R, t, elbow)
    m, D, P, pts = metrics(ctx, R, t, ang, Rf, contacts)
    m["thumbOffTargetMm"] = round(th_err, 1)
    m["placement"] = {k: round(float(v), 4) for k, v in q.items()}
    log(name, "support_L", m)
    return dict(hand="L", D=D, P=P, pts=pts, metrics=m, follows=None)


def solve_reload(H, sol, rig, name):
    """CorvinAR7's reload hand: on the magazine, and on the charging handle."""
    h = H["L"]
    out = {}
    parts = rig["parts"]
    if isinstance(parts, list):
        parts = {p["name"]: p for p in parts}
    elbow = ELBOW["L"] - np.array(rig["aim"])

    def best_of(attempts):
        best = None
        for fn, q in attempts:
            r = fn(q)
            if best is None or r[0] < best[0]:
                best = r + (q,)
        return best

    # magazine: palm on its left face, fingers round its front, the hand coming from below and behind
    mp = np.array(parts["magazine"]["pivot"], float)
    ctx = Ctx(h, [sol])

    def mag(q):
        centre = mp + np.array([0.0, -0.075 + q[0], 0.004 + q[1]])
        lf = sol.ray(centre - X * 0.1, X, 0.2)
        dorsal = -X
        finger = unit(np.array([0.0, q[2], 1.0]))
        radial = np.cross(dorsal, finger)
        R = frame_rotation(h, radial, finger, dorsal)
        t = (lf if lf is not None else centre) - R @ (h.co[ctx.marks["palm"]] - h.head["wrist_L"]) - Z * 0.01
        t = place_out(ctx, R, t, dorsal, idx=ctx.core_thumb)
        t = snug(ctx, R, t, [X], idx=ctx.core_thumb, reach=0.02)
        ang = {}
        for f in ("index", "middle", "ring", "pinky"):
            ang = close_finger(ctx, R, t, ang, f, pre=(5, 20, 10))
        thumb_t = centre - X * 0.02 - Z * 0.022 + Y * 0.01
        ang, _ = steer(ctx, R, t, ang, ["thumb_01", "thumb_02", "thumb_03"], "thumb", thumb_t, THUMB_LIMITS, n_rand=120)
        m, _, _, _ = metrics(ctx, R, t, ang, None, ["palm", "index", "middle"])
        return m["maxGapMm"] + 6 * m["maxPenetrationMm"], R, t, ang

    _, R, t, ang, q = best_of([(mag, (dy, dz, up)) for dy in (-0.015, 0.0, 0.015) for dz in (-0.01, 0.0, 0.01)
                               for up in (0.3, 0.55, 0.8)])
    m, D, P, pts = metrics(ctx, R, t, ang, forearm_rotation(h, R, t, elbow), ["palm", "index", "middle"])
    log(name, "reload_magazine_L", m)
    out["reload_magazine_L"] = dict(hand="L", D=D, P=P, pts=pts, metrics=m, follows="magazine")

    # charging handle: index and middle hook its left latch from behind, palm forward
    cp = np.array(parts["charging_handle"]["pivot"], float)
    ctx = Ctx(h, [sol])
    hook_idx = np.unique(np.concatenate([ctx.seg["index_01"], ctx.seg["middle_01"]]))

    def charge(q):
        dorsal = unit(-Z - 0.35 * X + q[3] * Y)
        finger = unit(X - Z * 0.2)
        finger = unit(finger - dorsal * np.dot(finger, dorsal))
        radial = np.cross(dorsal, finger)
        R = frame_rotation(h, radial, finger, dorsal)
        hook_h = h.to_rest([10.0, 105.0, -12.0])        # the index's middle segment, palm side
        target = cp + np.array([-0.030 + q[0], 0.004 + q[1], -0.014 + q[2]])
        t = target - R @ (hook_h - h.head["wrist_L"])
        t = place_out(ctx, R, t, dorsal, idx=np.concatenate([ctx.core_thumb, hook_idx]))
        ang = {"thumb_01": (10.0, 10.0, 0.0), "thumb_02": (20.0,), "thumb_03": (15.0,)}
        for f in ("index", "middle"):
            ang = close_finger(ctx, R, t, ang, f, pre=(15, 40, 20))
        for f in ("ring", "pinky"):
            ang = close_finger(ctx, R, t, ang, f, pre=(45, 70, 40))
        m, _, _, _ = metrics(ctx, R, t, ang, None, ["index", "middle"])
        return m["maxGapMm"] + 6 * m["maxPenetrationMm"], R, t, ang

    _, R, t, ang, q = best_of([(charge, (dx, dy, dz, up)) for dx in (-0.01, 0.0, 0.01) for dy in (-0.008, 0.0, 0.008)
                               for dz in (-0.008, 0.0, 0.008) for up in (0.1, 0.35)])
    m, D, P, pts = metrics(ctx, R, t, ang, forearm_rotation(h, R, t, elbow), ["index", "middle"])
    log(name, "reload_charge_L", m)
    out["reload_charge_L"] = dict(hand="L", D=D, P=P, pts=pts, metrics=m, follows="charging_handle")
    return out


# ----------------------------------------------------------------------------- output

def pose_json(h, pose):
    D, P = pose["D"], pose["P"]
    bones = {}
    for bn in h.names:
        parent = h.bones[bn]["parent"]
        local = D[bn] if parent is None else D[parent].T @ D[bn]
        bones[bn] = {"position": [round(float(v), 5) for v in P[bn]],
                     "delta": [round(float(v), 6) for v in hr.quat(D[bn])],
                     "local": [round(float(v), 6) for v in hr.quat(local)]}
    w = "wrist_" + h.side
    return {"hand": h.side, "follows": pose["follows"],
            "wrist": {"position": bones[w]["position"], "rotation": bones[w]["delta"]},
            "bones": bones, "metrics": pose["metrics"]}


def debug_render(name, sol, H, poses, path):
    """Workbench views of the weapon and the posed hands, for checking contact by eye."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"                    # no GPU here, so no Workbench / EEVEE
    sc.cycles.samples = 12
    sc.cycles.use_denoising = True
    sc.render.resolution_x, sc.render.resolution_y = 800, 620
    world = bpy.data.worlds.new("w")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.8, 0.82, 0.85, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 1.0
    sc.world = world

    def obj(nm, V, F, col):
        me = bpy.data.meshes.new(nm)
        me.from_pydata((V @ hr.BM).tolist(), [], [list(f)[::-1] for f in F])
        o = bpy.data.objects.new(nm, me)
        mat = bpy.data.materials.new(nm)
        mat.diffuse_color = col
        mat.use_nodes = True
        mat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = col
        mat.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.6
        me.materials.append(mat)
        bpy.context.collection.objects.link(o)
        return o

    obj("weapon", sol.V, sol.F, (0.5, 0.5, 0.52, 1))
    cols = {"R": (0.85, 0.45, 0.25, 1), "L": (0.25, 0.55, 0.85, 1)}
    hand_objs = {key: obj(key, p["pts"], H[p["hand"]].faces, cols[p["hand"]]) for key, p in poses.items()}
    cam_d = bpy.data.cameras.new("c")
    cam_d.type = "ORTHO"
    cam_d.ortho_scale = 0.2
    cam = bpy.data.objects.new("c", cam_d)
    bpy.context.collection.objects.link(cam)
    sc.camera = cam
    files = []
    views = {"right": X, "left": -X, "below": unit(-Y * 0.9 + X * 0.25 - Z * 0.2), "back": unit(-Z * 0.8 + X * 0.35 + Y * 0.45)}
    for key, p in poses.items():
        # each pose on its own (the pistol's support pose keeps the gun hand, which it wraps)
        for k2, o in hand_objs.items():
            o.hide_render = not (k2 == key or (key == "support_L" and k2 == "grip_R"))
        focus = p["P"]["palm_" + p["hand"]] + (p["P"]["middle_01_" + p["hand"]] - p["P"]["palm_" + p["hand"]]) * 0.6
        for vn, d in views.items():
            eye_b = hr.BM.T @ (focus + d * 0.6)
            fwd_b = hr.BM.T @ (-d)
            cam.location = eye_b.tolist()
            cam.rotation_euler = Vector(fwd_b.tolist()).to_track_quat("-Z", "Y").to_euler()
            f = "%s_%s_%s.png" % (path, key, vn)
            sc.render.filepath = f
            bpy.ops.render.render(write_still=True)
            files.append(f)
    return files


def main():
    H, _, objs = hr.load(os.path.join(HANDS_DIR, "FPHands.fbx"), os.path.join(HANDS_DIR, "FPHands.rig.json"))
    for o in objs:
        bpy.data.objects.remove(o, do_unlink=True)
    log("hands: %d + %d vertices" % (len(H["R"].co), len(H["L"].co)))
    data = json.load(open(OUT)) if os.path.isfile(OUT) and set(WEAPONS) != set(ALL) else {}
    weapons = data.get("weapons", {})
    for name in WEAPONS:
        sol, rig = load_weapon(name)
        cfg = CFG[name]
        poses = {}
        poses["grip_R"] = solve_grip(H, sol, rig, cfg, name)
        poses["support_L"] = solve_support(H, sol, rig, cfg, name, right_pts=poses["grip_R"]["pts"])
        if name == "CorvinAR7":
            poses.update(solve_reload(H, sol, rig, name))
        weapons[name] = {"poses": {k: pose_json(H[p["hand"]], p) for k, p in poses.items()}}
        if RENDERS:
            os.makedirs(RENDERS, exist_ok=True)
            debug_render(name, sol, H, poses, os.path.join(RENDERS, name))
            H, _, objs = hr.load(os.path.join(HANDS_DIR, "FPHands.fbx"), os.path.join(HANDS_DIR, "FPHands.rig.json"))
            for o in objs:
                bpy.data.objects.remove(o, do_unlink=True)
    rig_h = json.load(open(os.path.join(HANDS_DIR, "FPHands.rig.json")))
    doc = {
        "about": "First-person hand poses per weapon, written by tools/art/blender/hand_poses.py (DECISIONS 87).",
        "space": "the weapon's model space (Unity: metres, x right, y up, z forward, origin at the trigger blade)",
        "units": "metres",
        "quaternion": "x, y, z, w (UnityEngine.Quaternion)",
        "apply": ("posed world rotation of bone b = weapon.rotation * delta_b * rest_b, rest_b being b's bind-pose "
                  "rotation relative to the FPHands root; localRotation_b = restLocal_b * (inverse(rest_b) * local_b * rest_b); "
                  "the forearm (root) also takes position: weapon.TransformPoint(position)."),
        "follows": "null: the weapon root; otherwise the rig part (Weapons/<Name>/<Name>.rig.json parts) the pose moves with",
        "bones": rig_h["order"],
        "weapons": {k: weapons[k] for k in ALL if k in weapons},
    }
    with open(OUT, "w") as f:
        json.dump(doc, f, indent=1)
    log("wrote", OUT)


main()

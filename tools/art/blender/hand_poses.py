"""
Grip poses for FPHands on each weapon: solves where the hands sit and how the fingers close, checks
them against the weapon's LOD0 mesh, and writes Assets/Roomfire/Art/Hands/HandPoses.json.

    python -I hand_poses.py <repo root> [--weapons A,B] [--poses P,Q] [--renders DIR] [--hands-root DIR] [--out FILE]

--poses writes only the named poses and keeps the file's others: WaspVK9's grip_R and support_L are
the ones solved before its v2 mesh, which hold higher on the grip than a new solve does; only its
reload_magazine_L is solved on the v2 mesh (DECISIONS 128).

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
  4. Contact closure: the palm is pressed along its normal until its centre is within PALM_WANT of
     the surface (tilting a few degrees about the contact if a knuckle or the wrist stops it first),
     the pads of the fingers and the thumb are closed onto the surface, and a glove may give SOFT
     doing it. Afterwards no contact landmark may be more than GAP_FAIL off the weapon: the run
     fails (exit 1) when one is, and lists any over GAP_WANT.
  5. The forearm turns within the wrist's range (flexion WRIST_FLEX, deviation WRIST_DEV) towards
     a direction given in camera space (FOREARM_DIR: down and out, 35-50 degrees below the bore),
     never closer to the eye than EYE_CLEAR in the aim pose and as little on screen as it can be in
     the hip and aim poses (the rig file's hip/hipRot and aim/aimRot).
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
          "<pose>": {                     # grip_R, support_L, reload_magazine_L, reload_charge_L (a cocking handle, or the LMG's feed cover)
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
import fp_anim  # noqa: E402  (the reload as the game plays it)
import fp_camera  # noqa: E402  (the view-model camera the rig's poses are framed for)
import hands_rig as hr  # noqa: E402
from hands_rig import rot  # noqa: E402

ROOT = os.path.abspath(sys.argv[1])


def opt(flag, default):
    return sys.argv[sys.argv.index(flag) + 1] if flag in sys.argv else default


HANDS_ROOT = os.path.abspath(opt("--hands-root", ROOT))
HANDS_DIR = os.path.join(HANDS_ROOT, "Assets", "Roomfire", "Art", "Hands")
OUT = opt("--out", os.path.join(HANDS_DIR, "HandPoses.json"))
RENDERS = opt("--renders", None)
POSES = opt("--poses", None)
ALL = ["WaspVK9", "HaldenPDW4", "CorvinAR7", "Bastion12", "TallowDMR", "MorrowM60R"]
WEAPONS = opt("--weapons", ",".join(ALL)).split(",")
T0 = time.time()

CONTACT = 0.0004          # m: a joint stops when its segments would come closer than this
SOFT = 0.0012            # m: a palm or a pad may press this far in (the glove and the flesh under it give)
PALM_WANT = 0.0015       # m: the palm centre is pressed until it is this close
GAP_WANT, GAP_FAIL = 0.003, 0.005   # m: a contact further off than GAP_FAIL fails the run
WRIST_FLEX, WRIST_DEV = (-75.0, 75.0), (-30.0, 30.0)   # deg: the forearm's turn off the hand (palmar flexion +)
EYE_CLEAR = 0.15         # m: no hand or forearm point nearer the eye in the aim pose
# wrist -> elbow, camera space (Unity, x right, y up, z forward): down and out, the elbows low and wide
FOREARM_DIR = {"long": {"R": (0.55, -0.50, -0.67), "L": (-0.45, -0.72, -0.52)},
               "pistol": {"R": (0.22, -0.78, -0.58), "L": (-0.22, -0.78, -0.58)}}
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
# (deg, + lifts the fingers); support: kind of support hold; sp_*: its placement; mag_anchor: on a
# weapon whose magazine is not a moving part (or leans, so its pivot does not lie over the hand), where the
# support hand closes in the reload (solve_magazine's mp: the hand's palm centre lands 75 mm under it): the
# magazine's top (HaldenPDW4, TallowDMR), the shotgun's loading port side (Bastion12), the LMG's feed tray
# side (MorrowM60R); the pose rides with the magazine where the rig moves it; mag_hold: how the hand holds it
# there (solve_magazine: "side", or "under" the floorplate; the pistol's own magazine is held under); charge:
# "side" for a cocking handle on the weapon's left side (solve_charge_side); cover: model z (m) of the feed
# cover's free end, where the hand lifts it and shuts it (solve_cover; the LMG's reload_charge_L).
CFG = {
    "WaspVK9": dict(tilt=18, top=0.019, yaw=-38, pitch=26, support="pistol", thumb=(-0.006, 0.000, 0.004),
                    mag_hold="under"),
    "HaldenPDW4": dict(tilt=24, top=0.016, yaw=-38, pitch=26, support="handguard", sp_roll=22, sp_yaw=28,
                       mag_anchor=(0.0, -0.025, 0.114), charge="side"),
    "CorvinAR7": dict(tilt=26, top=0.016, yaw=-38, pitch=26, support="handguard", sp_roll=22, sp_yaw=28),
    "Bastion12": dict(tilt=58, top=0.024, yaw=-18, pitch=24, support="handguard", sp_roll=18, sp_yaw=30,
                      mag_anchor=(0.0, 0.110, 0.100)),
    "TallowDMR": dict(tilt=55, top=0.024, yaw=-18, pitch=24, support="handguard", sp_roll=18, sp_yaw=30,
                      mag_anchor=(0.0, 0.000, 0.096), mag_hold="under"),
    "MorrowM60R": dict(tilt=22, top=0.016, yaw=-38, pitch=26, support="handguard", sp_roll=22, sp_yaw=28,
                       mag_anchor=(-0.092, 0.012, -0.011), cover=-0.142),
}


def unity_euler(e):
    """Quaternion.Euler(pitch, yaw, roll) as a matrix: about z, then x, then y."""
    x, y, z = (math.radians(v) for v in e)
    rx = np.array([[1, 0, 0], [0, math.cos(x), -math.sin(x)], [0, math.sin(x), math.cos(x)]])
    ry = np.array([[math.cos(y), 0, math.sin(y)], [0, 1, 0], [-math.sin(y), 0, math.cos(y)]])
    rz = np.array([[math.cos(z), -math.sin(z), 0], [math.sin(z), math.cos(z), 0], [0, 0, 1]])
    return ry @ rx @ rz


def views(rig):
    """The hip and aim cameras as (rotation, position): camera-space point = Rc @ weapon point + pc."""
    return {k: (unity_euler(rig[k + "Rot"]), np.array(rig[k], float)) for k in ("aim", "hip")}


CONE_DEG = 6.0           # deg: the sights' neighbourhood in the aim view, where no hand may show


def view_metrics(rig, pts, sol, step=3):
    """In the aim view: the hand's nearest point to the eye (m) and how many of its points (every step-th)
    show inside CONE_DEG of the screen centre, not hidden behind the weapon."""
    Rc, pc = views(rig)["aim"]
    q = pts @ Rc.T + pc
    eye = float(np.linalg.norm(q, axis=1).min())
    cam = Rc.T @ (-pc)                                        # the eye in weapon space
    sub = pts[::step]
    qs = q[::step]
    ang = np.degrees(np.arctan2(np.linalg.norm(qs[:, :2], axis=1), np.maximum(qs[:, 2], 1e-6)))
    shown = 0
    for p_, a_, z_ in zip(sub, ang, qs[:, 2]):
        if z_ <= 0 or a_ > CONE_DEG:
            continue
        d = p_ - cam
        L = float(np.linalg.norm(d))
        hit = sol.ray(cam, d, L)
        if hit is None or np.linalg.norm(hit - cam) > L - 0.001:
            shown += 1
    return round(eye, 3), shown


def forearm_want(rig, kind, side):
    """The wrist -> elbow direction in weapon space (FOREARM_DIR carried through the aim pose)."""
    Rc, _ = views(rig)["aim"]
    return Rc.T @ unit(FOREARM_DIR[kind][side])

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


def reload_frames(name, rig, times):
    """The camera at instants of the weapon's own reload: (rotation, position, the feed cover's displacement),
    as the game places the weapon then (fp_anim.py). For a pose that is only ever seen mid-reload."""
    Rc, pc = views(rig)["hip"]
    out = []
    for t in times:
        a = fp_anim.State("reload", t, fp_anim.CLASS_OF[name], rig["parts"])
        pos, eul = a.offset()
        out.append((unity_euler(eul) @ Rc, pc + pos, a.cover_displacement()))
    return out


def forearm_rotation(ctx, R, t, ang, want_w, rig, frames=None):
    """
    The forearm's rotation: a turn of the hand's own (R) by flexion about the radial axis and deviation
    about the dorsal axis within the wrist's range, closest to want_w (wrist -> elbow, weapon space),
    kept EYE_CLEAR from the aim camera, as little on screen as it goes, and out of the weapon.
    frames (reload_frames): judge it at those instants instead of at the hip and aimed; the sleeve's cut
    end counts most there.
    """
    h = ctx.h
    s = h.s
    rad, dor = R @ h.radial_axis, R @ h.dorsal_axis
    zero = np.zeros(len(h.co))
    idx = np.where((h.w.get("forearm" + s, zero) > 0.05) | (h.w.get("wrist" + s, zero) > 0.05))[0]
    base = min(0.0, float(ctx.sd(h.skin(*h.fk(R, t, ang), idx)).min()))   # what the hand itself already sinks
    cams = [(k, Rc, pc, 0.0) for k, (Rc, pc) in views(rig).items()] if frames is None else [("reload",) + f for f in frames]
    along = h.co[idx] - h.head["wrist" + s]
    far = -(along @ h.dir["forearm" + s])                     # how far up the sleeve each vertex lies
    cut = far > far.max() - 0.012
    tv = fp_camera.half_v()
    th = fp_camera.half_h(fp_camera.REFERENCE_ASPECT)          # the rig's hip is framed for 19.5:9
    e2w = -unit(want_w)                                       # dir runs elbow -> wrist
    cands = []
    for a in np.arange(WRIST_FLEX[0], WRIST_FLEX[1] + 0.1, 5.0):
        for b in np.arange(WRIST_DEV[0], WRIST_DEV[1] + 0.1, 5.0):
            Rf = rot(rad, a) @ rot(dor, b) @ R
            d = Rf @ h.dir["forearm" + s]
            cost = 0.5 * math.degrees(math.acos(np.clip(np.dot(d, e2w), -1, 1)))
            cost += 15.0 * (a / WRIST_FLEX[1]) ** 2 + 15.0 * (b / WRIST_DEV[1]) ** 2   # a wrist near its limit strains
            pts = h.skin(*h.fk(R, t, ang, Rf), idx)
            for k, Rc, pc, moved in cams:
                q = (pts + moved) @ Rc.T + pc
                if k == "aim":
                    near = np.clip(EYE_CLEAR - np.linalg.norm(q, axis=1), 0, None).max()
                    cost += 4000.0 * near                     # 4 degrees per mm inside the clearance
                z = np.maximum(q[:, 2], 1e-4)
                seen = (q[:, 2] > 0.01) & (np.abs(q[:, 0] / z) < th) & (np.abs(q[:, 1] / z) < tv)
                cost += 120.0 * float(seen.mean())
                if k == "reload":
                    cost += 250.0 * float(seen[cut].mean())
            cands.append((cost, float(a), float(b), Rf))
    cands.sort(key=lambda c: c[0])
    for cost, a, b, Rf in cands:
        if ctx.sd(h.skin(*h.fk(R, t, ang, Rf), idx)).min() > min(base, -0.0012) - 0.0003:
            return Rf, {"flex": a, "deviation": b, "cost": round(cost, 1)}
    c = cands[0]
    return c[3], {"flex": c[1], "deviation": c[2], "cost": round(c[0], 1), "intoWeapon": True}


def press(ctx, R, t, d, idx, want=PALM_WANT, soft=SOFT, tilt=6.0):
    """
    Presses the hand along d until the palm centre is within want of the surface, letting the core sink
    at most soft; when something else stops it first, tries tilts of a few degrees about the palm centre.
    Returns (R, t, palm gap).
    """
    h = ctx.h
    vi = np.array([ctx.marks["palm"]])

    def gap(R_, t_):
        return float(ctx.sd(h.skin(*h.fk(R_, t_, {}), vi))[0])

    def ok(R_, t_):
        return ctx.sd(h.skin(*h.fk(R_, t_, {}), idx)).min() >= -soft

    def push(R_, t_):
        for _ in range(14):
            g = gap(R_, t_)
            if g <= want:
                break
            step = min(g - 0.5 * want, 0.004)
            if ok(R_, t_ + d * step):
                t_ = t_ + d * step
                continue
            lo, hi = 0.0, step
            for _ in range(8):
                mid = 0.5 * (lo + hi)
                if ok(R_, t_ + d * mid):
                    lo = mid
                else:
                    hi = mid
            t_ = t_ + d * lo
            break
        return t_, gap(R_, t_)

    best = (R, t) + (None,)
    t0, g0 = push(R, t)
    best = (R, t0, g0)
    if g0 <= want or tilt <= 0:
        return best
    pivot = h.skin(*h.fk(R, t0, {}), vi)[0]
    rad, fin = R @ h.radial_axis, R @ h.finger_axis
    for a in (-tilt, 0.0, tilt):
        for b in (-tilt, 0.0, tilt):
            if a == 0 and b == 0:
                continue
            Q = rot(rad, a) @ rot(fin, b)
            R2 = Q @ R
            t2 = pivot + Q @ (t0 - pivot)
            if not ok(R2, t2):
                continue
            t2, g2 = push(R2, t2)
            if g2 < best[2] - 1e-4:
                best = (R2, t2, g2)
    return best


def seat_thumb(ctx, R, t, ang, rounds=3):
    """Brings the thumb's pad onto the nearest weapon surface (local descent, no random restarts)."""
    h = ctx.h
    for _ in range(rounds):
        p = h.skin(*h.fk(R, t, ang), np.array([ctx.marks["thumb"]]))[0]
        best = None
        for so in ctx.solids:
            loc, nrm, _, d = so.bvh.find_nearest(Vector(p), 0.06)
            if loc is not None and (best is None or d < best[0]):
                best = (d, np.array(loc), np.array(nrm))
        if best is None or best[0] < PALM_WANT:
            break
        target = best[1] + unit(best[2]) * 0.0004
        ang, _ = steer(ctx, R, t, ang, ["thumb_01", "thumb_02", "thumb_03"], "thumb", target, THUMB_LIMITS,
                       w_pen=20000.0, iters=60, step0=4.0, n_rand=0)
    return ang


def close_pads(ctx, R, t, ang, fingers, contact=-0.5 * SOFT, step=1.5):
    """
    Seats each finger's (and the thumb's) pad: a coordinate descent on the pad's gap over the finger's
    joints, both ways (a finger curled past the surface opens again) and the knuckle's spread, never
    letting a segment sink deeper than contact.
    """
    h = ctx.h
    for f in fingers:
        chain = hr.CHAINS[f]
        vi = np.array([ctx.marks[f]])

        pv = np.array([ctx.marks["palm"]])
        palm0 = float(ctx.sd(h.skin(*h.fk(R, t, ang), pv))[0])

        def gap(a_):
            D_, P_ = h.fk(R, t, a_)
            v = float(ctx.sd(h.skin(D_, P_, vi))[0])
            if f == "thumb":                                  # the thumb's root carries the thenar: keep the palm down
                v += 2.0 * max(0.0, float(ctx.sd(h.skin(D_, P_, pv))[0]) - palm0)
            return v

        axes = []                                             # (bone, axis, limits), distal first
        for short in reversed(chain):
            k = chain.index(short)
            if f == "thumb":
                lims = THUMB_LIMITS[short]
            else:
                lims = [LIMITS[k + 1]] + ([(-15, 15)] if k == 0 else [])
            for ax, lim in enumerate(lims):
                axes.append((short, ax, lim))
        zero = np.zeros(len(h.co))
        moves = {}                                            # every vertex a joint moves, weighted or not dominant
        for k, short in enumerate(chain):
            wsum = sum(h.w.get(b + h.s, zero) for b in chain[k:])
            moves[short] = np.where(wsum > 0.02)[0]
        best = gap(ang)
        st = 3.0
        while best > PALM_WANT and st >= step * 0.5:
            moved = False
            for short, ax, lim in axes:
                cur = list(ang.get(short, (0.0,) * len(THUMB_LIMITS[short] if f == "thumb" else (0.0, 0.0))))
                while len(cur) <= ax:
                    cur.append(0.0)
                floor = min(contact, min_dist(ctx, R, t, ang, moves[short]))   # never deeper than now
                for sgn in (1.0, -1.0):
                    v = min(max(cur[ax] + sgn * st, lim[0]), lim[1])
                    if v == cur[ax]:
                        continue
                    trial = list(cur)
                    trial[ax] = v
                    tr = {**ang, short: tuple(trial)}
                    gv = gap(tr)
                    if gv < best - 1e-5 and min_dist(ctx, R, t, tr, moves[short]) >= floor:
                        ang, best, cur, moved = tr, gv, trial, True
                        break
            if not moved:
                st *= 0.5
    return ang


def metrics(ctx, R, t, ang, Rf, contacts):
    h = ctx.h
    D, P = h.fk(R, t, ang, Rf)
    pts = h.skin(D, P)
    d = ctx.sd(pts)                     # the weapon, and for the pistol's support hand the gun hand too
    pen = float(max(0.0, -d.min())) * 1000
    deep = str(h.dominant[int(np.argmin(d))])
    gaps = {}
    for c in contacts:
        gaps[c] = round(float(max(0.0, d[ctx.marks[c]])) * 1000, 2)
    if "thumb" in gaps:
        # a thumb holds with its pad or its side (thumb over a stock wrist, along a handguard): the
        # distal segment's nearest point counts; the pad's own gap is kept for the record
        tip = np.where(h.dominant == "thumb_03" + h.s)[0]
        pad = gaps["thumb"]
        gaps["thumb"] = round(float(max(0.0, d[tip].min())) * 1000, 2)
        extra = {"thumbPadMm": pad}
    else:
        extra = {}
    if "palm" in gaps:
        # a palm on a ridged or round surface (the gun hand's fingers, a tube) touches on its ridges, not
        # always at its centre: the nearest point within 12 mm of the centre counts; the centre is kept
        pal = np.where((h.dominant == "palm" + h.s) & (np.linalg.norm(h.co - h.co[ctx.marks["palm"]], axis=1) < 0.012))[0]
        extra["palmCentreMm"] = gaps["palm"]
        gaps["palm"] = round(float(max(0.0, d[pal].min())) * 1000, 2)
    return dict({"maxPenetrationMm": round(pen, 2), "penetrationAt": deep, "maxGapMm": max(gaps.values()) if gaps else 0.0, "gapsMm": gaps},
                **extra), D, P, pts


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
    roof = sol.ray(under + Y * 0.15, -Y, 0.3)                    # the handguard's top (rail) over it
    height = float(roof[1] - under[1]) if roof is not None and roof[1] > under[1] else 0.04
    return dict(s=s, under=under, half=half, cx=cx, height=min(height, 0.07))


# ----------------------------------------------------------------------------- poses

def grip_attempt(h, ctx, sol, gf, trig, cfg, yaw, pitch, top, final=False, tilt=6.0):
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
    R, t, _ = press(ctx, R, t, -(R @ h.dorsal_axis), ctx.core, tilt=tilt if final else 0.0)
    dorsal, radial, finger = R @ h.dorsal_axis, R @ h.radial_axis, R @ h.finger_axis
    # middle, ring and pinky close on the grip from a light pre-curl
    ang = {"index_01": (35.0, 0.0), "index_02": (45.0, 0.0), "index_03": (15.0, 0.0)}
    for f in ("middle", "ring", "pinky"):
        ang = close_finger(ctx, R, t, ang, f, pre=(5, 30, 15))
    # trigger finger: the distal pad on the blade's face
    lim = {"index_01": [(-10, 80), (-20, 20)], "index_02": [(0, 100)], "index_03": [(-5, 70)]}
    ang, _ = steer(ctx, R, t, ang, ["index_01", "index_02", "index_03"], "index", trig, lim, n_rand=150)
    if cfg["tilt"] > 40:
        # stock wrist: the thumb over the top of the wrist onto its left (far) side, not up on the comb
        thumb_t = gf["c"] + g * (top - 0.004) - k * (0.15 * gf["depth"]) - X * (gf["half_w"] + 0.003)
    else:
        # pistol grip: round the back strap onto the frame's left side, pointing forward
        thumb_t = gf["c"] + g * (top - 0.006) + k * (0.5 * gf["depth"] + 0.006) - X * (gf["half_w"] + 0.008)
    ang, _ = steer(ctx, R, t, ang, ["thumb_01", "thumb_02", "thumb_03"], "thumb", thumb_t, THUMB_LIMITS, n_rand=150)
    if final:
        ang = seat_thumb(ctx, R, t, ang)
        ang = close_pads(ctx, R, t, ang, ["index", "middle", "ring", "pinky", "thumb"])
    D, P = h.fk(R, t, ang)
    th_err = float(np.linalg.norm(h.skin(D, P, np.array([ctx.marks["thumb"]]))[0] - thumb_t)) * 1000
    contacts = ["palm", "middle", "ring", "index", "thumb"] + (["pinky"] if cfg["support"] != "pistol" else [])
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
    chosen = best[-1]
    # the final closure, with and without a tilt about the palm (a tilt can close the palm and open the pinky)
    score, R, t, ang, m0 = min((grip_attempt(h, ctx, sol, gf, trig, cfg, *chosen, final=True, tilt=tl) for tl in (6.0, 0.0)),
                               key=lambda r: r[4]["maxGapMm"] + 6.0 * r[4]["maxPenetrationMm"])
    kind = "pistol" if cfg["support"] == "pistol" else "long"
    Rf, wrist = forearm_rotation(ctx, R, t, ang, forearm_want(rig, kind, "R"), rig)
    m, D, P, pts = metrics(ctx, R, t, ang, Rf, list(m0["gapsMm"]))
    m["wrist"] = wrist
    m["aimEyeM"], m["aimConePoints"] = view_metrics(rig, pts, sol)
    m["trigger"] = [round(v, 4) for v in trig.tolist()]
    m["thumbOffTargetMm"] = m0["thumbOffTargetMm"]
    m["placement"] = {"yaw": chosen[0], "pitch": chosen[1], "top": round(chosen[2], 4)}
    log(name, "grip_R", m)
    return dict(hand="R", D=D, P=P, pts=pts, metrics=m, follows=None)


def support_attempt(h, ctx, sol, rig, cfg, gf, sf, q, final=False, tilt=6.0):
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
        target = gf["c"] - X * (gf["half_w"] + q.get("dx", 0.020)) + g * q["dy"] + k * q["dz"]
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
        target = sf["under"] - X * q.get("dx", 0.012) + Z * q["dz"]
        # the thumb along the left side at mid height, the fingers' tips no higher than that on the right
        thumb_t = sf["under"] + Y * (0.45 * sf["height"]) - X * (sf["half"] + 0.004) + Z * (0.045 + q["dz"])
        pre, contacts = (q.get("pre", 5), 30, 20), ["palm", "index", "middle", "ring", "thumb"]
    t = target - R @ (h.co[ctx.marks["palm"]] - h.head["wrist_L"])
    t = place_out(ctx, R, t, dorsal, idx=ctx.core_thumb)
    t = snug(ctx, R, t, [-dorsal], idx=ctx.core_thumb, reach=0.02)
    # pressed on the palm and wrist alone: the thumb's root (the thenar) at its rest pose is what stopped the
    # palm short of the surface; the thumb is steered clear and onto its own contact afterwards
    R, t, _ = press(ctx, R, t, -(R @ h.dorsal_axis), ctx.core, tilt=tilt if final else 0.0)
    ang = {}
    for f in ("index", "middle", "ring", "pinky"):
        ang = close_finger(ctx, R, t, ang, f, pre=pre)
    ang, _ = steer(ctx, R, t, ang, ["thumb_01", "thumb_02", "thumb_03"], "thumb", thumb_t, THUMB_LIMITS, n_rand=150 if final else 60)
    if final:
        ang = seat_thumb(ctx, R, t, ang)
        ang = close_pads(ctx, R, t, ang, ["index", "middle", "ring", "pinky", "thumb"])
    D, P = h.fk(R, t, ang)
    th_err = float(np.linalg.norm(h.skin(D, P, np.array([ctx.marks["thumb"]]))[0] - thumb_t)) * 1000
    m, _, _, _ = metrics(ctx, R, t, ang, None, contacts)
    score = m["maxGapMm"] + 0.5 * float(np.mean(list(m["gapsMm"].values()))) + 6.0 * m["maxPenetrationMm"] + 0.05 * th_err
    if cfg["support"] != "pistol":
        # fingertips that stand up past the handguard's middle read as stiff claws over the rail
        tips = h.skin(D, P, np.array([ctx.marks[f] for f in ("index", "middle", "ring")]))
        over = np.clip(tips[:, 1] - (sf["under"][1] + 0.6 * sf["height"]), 0, None).max() * 1000
        score += 0.6 * float(over)
        _, shown = view_metrics(rig, h.skin(D, P), sol, step=4)
        score += 0.2 * shown                                   # fingers showing round the sights
    return score, R, t, ang, contacts, th_err


def solve_support(H, sol, rig, cfg, name, right_pts=None):
    h = H["L"]
    gf = grip_frame(sol, rig, cfg)
    sf = support_frame(sol, rig)
    if cfg["support"] == "pistol":
        ctx = Ctx(h, [sol, Solid(right_pts, H["R"].faces)])     # the support hand wraps the gun hand
        grid = [dict(drop=dr, dy=dy, dz=dz, dx=dx) for dr in (0.3, 0.55, 0.8) for dy in (-0.010, -0.004, 0.002)
                for dz in (0.0, 0.01, 0.02) for dx in (0.012, 0.020)]
        kind = "pistol"
    else:
        ctx = Ctx(h, [sol])
        grid = [dict(roll=cfg["sp_roll"] + dr, yaw=cfg["sp_yaw"] + dyw, dz=dz, pre=pc, dx=dx) for dr in (-10, 0, 10, 20)
                for dyw in (-12, 0, 12) for dz in (-0.02, 0.0, 0.02) for pc in (5, 25) for dx in (0.004, 0.012, 0.020)]
        kind = "long"
    tried = sorted(((support_attempt(h, ctx, sol, rig, cfg, gf, sf, q)[0], i) for i, q in enumerate(grid)))
    # the final closure (pads, thumb, palm tilts) on the three best placements: it can reorder them
    finals = [support_attempt(h, ctx, sol, rig, cfg, gf, sf, grid[i], final=True, tilt=tl) + (grid[i],)
              for _, i in tried[:3] for tl in (12.0, 6.0, 0.0)]
    score, R, t, ang, contacts, th_err, q = min(finals, key=lambda r: r[0])
    Rf, wrist = forearm_rotation(ctx, R, t, ang, forearm_want(rig, kind, "L"), rig)
    m, D, P, pts = metrics(ctx, R, t, ang, Rf, contacts)
    m["wrist"] = wrist
    m["aimEyeM"], m["aimConePoints"] = view_metrics(rig, pts, sol)
    m["thumbOffTargetMm"] = round(th_err, 1)
    m["placement"] = {k: round(float(v), 4) for k, v in q.items()}
    log(name, "support_L", m)
    return dict(hand="L", D=D, P=P, pts=pts, metrics=m, follows=None)


def best_of(attempts):
    best = None
    for fn, q in attempts:
        r = fn(q)
        if best is None or r[0] < best[0]:
            best = r + (q,)
    return best


def solve_magazine(H, sol, rig, name, mp, hold="side"):
    """The support hand closed on the magazine (or what is loaded in its place: the shotgun's loading
    port, the LMG's feed tray), the hand coming from below and behind. mp: the magazine's top at the well
    (a rig part's pivot, or CFG's "mag_anchor" for a weapon whose magazine does not move), model space
    metres. hold "side": palm on its left face, fingers round its front (a magazine narrow enough to wrap,
    HaldenPDW4's). hold "under": palm up under the floorplate, fingers curled up round its front, thumb up
    its left face (TallowDMR's box magazine is 80 mm long: palm on its side, the fingers could only lie flat
    along it and read as an open palm, review round 3)."""
    h = H["L"]
    want = forearm_want(rig, "long", "L")
    mp = np.asarray(mp, float)
    ctx = Ctx(h, [sol])

    if hold == "under":
        # the floorplate under the anchor; the magazine's faces just above it (higher up, a ray from behind
        # meets the stock's wrist or the trigger guard first)
        hit = sol.ray(mp - Y * 0.3, Y, 0.3)
        floor = float(hit[1]) if hit is not None else float(mp[1]) - 0.11
        mid_y = floor + 0.012
        front = sol.ray(np.array([mp[0], mid_y, mp[2] + 0.2]), -Z, 0.2)
        back = sol.ray(np.array([mp[0], mid_y, mp[2] - 0.2]), Z, 0.2)
        fz = float(front[2]) if front is not None else float(mp[2]) + 0.04
        bz = float(back[2]) if back is not None else float(mp[2]) - 0.04
        left = sol.ray(np.array([mp[0] - 0.2, mid_y, 0.5 * (fz + bz)]), X, 0.2)
        lx = float(left[0]) if left is not None else float(mp[0]) - 0.012
        log(name, "magazine: floor y %.4f, faces z %.4f..%.4f, left x %.4f" % (floor, bz, fz, lx))

        def under(q):
            # q: (palm along the floorplate from its back, m; fingers' tilt to the right; palm roll to the left, deg)
            dorsal = unit(rot(Z, q[2]) @ -Y)                      # palm up, the back of the hand down and a little out
            finger = unit(Z + q[1] * X)
            finger = unit(finger - dorsal * np.dot(finger, dorsal))
            radial = np.cross(dorsal, finger)
            R = frame_rotation(h, radial, finger, dorsal)
            centre = np.array([0.5 * lx, floor, bz + q[0]])
            t = centre - R @ (h.co[ctx.marks["palm"]] - h.head["wrist_L"])
            t = place_out(ctx, R, t, -Y, idx=ctx.core_thumb)
            t = snug(ctx, R, t, [Y], idx=ctx.core_thumb, reach=0.02)
            R, t, _ = press(ctx, R, t, -(R @ h.dorsal_axis), ctx.core_thumb)
            ang = {}
            for f in ("index", "middle", "ring", "pinky"):
                ang = close_finger(ctx, R, t, ang, f, pre=(10, 35, 20))
            thumb_t = np.array([lx - 0.003, floor + 0.030, 0.5 * (fz + bz)])
            ang, _ = steer(ctx, R, t, ang, ["thumb_01", "thumb_02", "thumb_03"], "thumb", thumb_t, THUMB_LIMITS, n_rand=120)
            ang = close_pads(ctx, R, t, ang, ["index", "middle", "ring"])
            m, D, P, _ = metrics(ctx, R, t, ang, None, ["palm", "index", "middle", "ring", "thumb"])
            # the curled fingers must hold the front face, not stand off past it
            tips = h.skin(D, P, np.array([ctx.marks[f] for f in ("index", "middle", "ring")]))
            off = np.clip(tips[:, 2] - (fz + 0.004), 0, None).max() * 1000
            return m["maxGapMm"] + 6 * m["maxPenetrationMm"] + 0.5 * float(off), R, t, ang

        _, R, t, ang, q = best_of([(under, (dz, tilt, roll)) for dz in (0.020, 0.032, 0.044)
                                   for tilt in (-0.15, 0.0, 0.15) for roll in (-15.0, 0.0, 15.0)])
        Rf, wrist = forearm_rotation(ctx, R, t, ang, want, rig)
        m, D, P, pts = metrics(ctx, R, t, ang, Rf, ["palm", "index", "middle", "ring", "thumb"])
        m["wrist"] = wrist
        m["placement"] = {"hold": "under", "alongFloorplate": q[0], "fingerTilt": q[1], "roll": q[2]}
        log(name, "reload_magazine_L", m)
        return dict(hand="L", D=D, P=P, pts=pts, metrics=m, follows="magazine")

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
        R, t, _ = press(ctx, R, t, -(R @ h.dorsal_axis), ctx.core_thumb)
        ang = {}
        for f in ("index", "middle", "ring", "pinky"):
            ang = close_finger(ctx, R, t, ang, f, pre=(5, 20, 10))
        thumb_t = centre - X * 0.02 - Z * 0.022 + Y * 0.01
        ang, _ = steer(ctx, R, t, ang, ["thumb_01", "thumb_02", "thumb_03"], "thumb", thumb_t, THUMB_LIMITS, n_rand=120)
        ang = close_pads(ctx, R, t, ang, ["index", "middle"])
        m, _, _, _ = metrics(ctx, R, t, ang, None, ["palm", "index", "middle"])
        return m["maxGapMm"] + 6 * m["maxPenetrationMm"], R, t, ang

    _, R, t, ang, q = best_of([(mag, (dy, dz, up)) for dy in (-0.015, 0.0, 0.015) for dz in (-0.01, 0.0, 0.01)
                               for up in (0.3, 0.55, 0.8)])
    Rf, wrist = forearm_rotation(ctx, R, t, ang, want, rig)
    m, D, P, pts = metrics(ctx, R, t, ang, Rf, ["palm", "index", "middle"])
    m["wrist"] = wrist
    log(name, "reload_magazine_L", m)
    return dict(hand="L", D=D, P=P, pts=pts, metrics=m, follows="magazine")


def solve_reload(H, sol, rig, name):
    """CorvinAR7's reload hand: on the magazine, and on the charging handle."""
    h = H["L"]
    out = {}
    parts = rig["parts"]
    if isinstance(parts, list):
        parts = {p["name"]: p for p in parts}
    want = forearm_want(rig, "long", "L")
    out["reload_magazine_L"] = solve_magazine(H, sol, rig, name, parts["magazine"]["pivot"])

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
    Rf, wrist = forearm_rotation(ctx, R, t, ang, want, rig)
    m, D, P, pts = metrics(ctx, R, t, ang, Rf, ["index", "middle"])
    m["wrist"] = wrist
    log(name, "reload_charge_L", m)
    out["reload_charge_L"] = dict(hand="L", D=D, P=P, pts=pts, metrics=m, follows="charging_handle")
    return out


def solve_charge_side(H, sol, rig, name):
    """The support hand on a cocking handle at the weapon's left side (HaldenPDW4's, over the handguard): it
    comes from the left, thumb up, the palm towards the shooter, and the index and middle hook the front of
    the knob to draw it back. The pose rides with the handle."""
    h = H["L"]
    parts = {p["name"]: p for p in rig["parts"]}
    cp = np.array(parts["charging_handle"]["pivot"], float)
    want = forearm_want(rig, "long", "L")
    ctx = Ctx(h, [sol])
    hook_idx = np.unique(np.concatenate([ctx.seg["index_02"], ctx.seg["middle_02"]]))
    # the knob's outer end: the first thing met from the left beside the handle's pivot
    tips = [sol.ray(np.array([cp[0] - 0.12, cp[1] + dy, cp[2]]), X, 0.12) for dy in np.arange(-0.010, 0.031, 0.002)]
    tip = np.array(min((p for p in tips if p is not None), key=lambda p: p[0]), float)
    front = sol.ray(tip + X * 0.003 + Z * 0.05, -Z, 0.06)
    zf = float(front[2]) if front is not None else tip[2] + 0.008
    log(name, "cocking knob: end %s, front z %.4f" % (np.round(tip, 4).tolist(), zf))

    def charge(q):
        yaw = math.radians(q[2])
        dorsal = unit(Z * math.cos(yaw) - X * math.sin(yaw))         # the back of the hand forward and out
        finger = unit(X * math.cos(yaw) + Z * math.sin(yaw) + q[3] * Y)
        finger = unit(finger - dorsal * np.dot(finger, dorsal))
        radial = np.cross(dorsal, finger)
        R = frame_rotation(h, radial, finger, dorsal)
        hook_h = h.to_rest([-2.0, q[0], -12.0])                      # between the index and the middle, palm side
        target = np.array([tip[0] + 0.004, tip[1] + q[1], zf])
        t = target - R @ (hook_h - h.head["wrist_L"])
        t = place_out(ctx, R, t, dorsal, idx=np.concatenate([ctx.core_thumb, hook_idx]))
        ang = {"thumb_01": (10.0, 10.0, 0.0), "thumb_02": (20.0,), "thumb_03": (15.0,)}
        for f in ("index", "middle"):
            ang = close_finger(ctx, R, t, ang, f, pre=(10, 20, 15))
        for f in ("ring", "pinky"):
            ang = close_finger(ctx, R, t, ang, f, pre=(45, 70, 40))
        ang = close_pads(ctx, R, t, ang, ["index", "middle"])
        m, _, _, _ = metrics(ctx, R, t, ang, None, ["index", "middle"])
        return m["maxGapMm"] + 6 * m["maxPenetrationMm"], R, t, ang

    _, R, t, ang, q = best_of([(charge, (fy, dy, yaw, up)) for fy in (108.0, 120.0) for dy in (-0.008, 0.0, 0.008)
                               for yaw in (20.0, 45.0) for up in (-0.25, 0.1, 0.4)])
    Rf, wrist = forearm_rotation(ctx, R, t, ang, want, rig)
    m, D, P, pts = metrics(ctx, R, t, ang, Rf, ["index", "middle"])
    m["wrist"] = wrist
    m["placement"] = {"hold": "side", "along": q[0], "up": q[1], "yaw": q[2], "lift": q[3]}
    log(name, "reload_charge_L", m)
    return dict(hand="L", D=D, P=P, pts=pts, metrics=m, follows="charging_handle")


def solve_cover(H, sol, rig, name, z0):
    """The support hand on the free end of a belt-fed gun's feed cover, from the left: the palm beside the
    receiver, the fingers up and over the cover's left edge onto its top, so the forearm leaves downwards
    (palm down on the cover, it crossed the view and showed its cut end). It lifts the cover and later shuts
    it; ViewModelHands moves the pose with the cover's end without turning it."""
    h = H["L"]
    want = forearm_want(rig, "long", "L")
    ctx = Ctx(h, [sol])
    top = float(sol.ray(np.array([-0.016, 0.2, z0]), -Y, 0.3)[1])
    side = float(sol.ray(np.array([-0.2, top - 0.010, z0]), X, 0.3)[0])
    log(name, "feed cover at z %.4f: top y %.4f, left x %.4f" % (z0, top, side))

    # the thumb lies along the gun's side, behind the cover's end
    thumb_t = np.array(sol.ray(np.array([-0.2, top - 0.022, z0 - 0.045]), X, 0.3), float) - X * 0.001

    def lid(q):
        # q: (the palm's height under the cover's top, m; the fingers' lean to the right; and forward)
        dorsal = unit(np.array([-1.0, 0.25 * q[1], -0.15]))
        finger = unit(np.array([q[1], 1.0, q[2]]))
        finger = unit(finger - dorsal * np.dot(finger, dorsal))
        radial = np.cross(dorsal, finger)
        R = frame_rotation(h, radial, finger, dorsal)
        t = np.array([side, top - q[0], z0]) - R @ (h.co[ctx.marks["palm"]] - h.head["wrist_L"])
        t = place_out(ctx, R, t, dorsal, idx=ctx.core_thumb)
        t = snug(ctx, R, t, [X], idx=ctx.core_thumb, reach=0.03)
        ang = {"thumb_01": (0.0, 10.0, 0.0), "thumb_02": (12.0,), "thumb_03": (8.0,)}
        for f in ("index", "middle", "ring", "pinky"):
            ang = close_finger(ctx, R, t, ang, f, pre=(25, 20, 10))
        ang = close_pads(ctx, R, t, ang, ["index", "middle", "ring"])
        ang, _ = steer(ctx, R, t, ang, ["thumb_01", "thumb_02", "thumb_03"], "thumb", thumb_t, THUMB_LIMITS, n_rand=60)
        m, D, P, _ = metrics(ctx, R, t, ang, None, ["index", "middle", "ring"])
        # the pads belong on the top, not on the cover's side
        tips = h.skin(D, P, np.array([ctx.marks[f] for f in ("index", "middle", "ring")]))
        off = np.clip(top - 0.002 - tips[:, 1], 0, None).max() * 1000
        return m["maxGapMm"] + 6 * m["maxPenetrationMm"] + 2 * float(off), R, t, ang

    _, R, t, ang, q = best_of([(lid, (dy, lean, fwd)) for dy in (0.034, 0.044, 0.054, 0.064) for lean in (0.0, 0.3, 0.6)
                               for fwd in (-0.1, 0.2, 0.5)])
    # the hand is on the cover while it goes up and while it comes down; both with the gun in its reload hold
    Rf, wrist = forearm_rotation(ctx, R, t, ang, want, rig, frames=reload_frames(name, rig, (0.11, 0.15, 0.18, 0.21)))
    m, D, P, pts = metrics(ctx, R, t, ang, Rf, ["index", "middle", "ring"])
    m["wrist"] = wrist
    m["placement"] = {"hold": "cover", "under": q[0], "lean": q[1], "forward": q[2]}
    log(name, "reload_charge_L", m)
    return dict(hand="L", D=D, P=P, pts=pts, metrics=m, follows="feed_cover")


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
        kept = weapons.get(name, {}).get("poses", {}) if POSES else {}

        def due(k):
            """--poses: only these are solved; the file's others stay as they are."""
            return not POSES or k in POSES.split(",") or k not in kept

        if due("grip_R") or due("support_L"):
            poses["grip_R"] = solve_grip(H, sol, rig, cfg, name)
            poses["support_L"] = solve_support(H, sol, rig, cfg, name, right_pts=poses["grip_R"]["pts"])
        if name == "CorvinAR7":
            poses.update(solve_reload(H, sol, rig, name))
        elif name == "WaspVK9":
            # The pistol's magazine moves: the palm seats it from below and rides with it.
            parts = {p["name"]: p for p in rig["parts"]}
            poses["reload_magazine_L"] = solve_magazine(H, sol, rig, name, parts["magazine"]["pivot"], cfg["mag_hold"])
        elif "mag_anchor" in cfg:
            # The support hand goes to the magazine and closes on it: it rides with one that moves, and holds
            # still on one that does not (ViewModelHands blends to it while ReloadPose.HandAway is up, DECISIONS 108).
            moving = {p["name"] for p in rig["parts"] if p.get("move")}
            if due("reload_magazine_L"):
                pose = solve_magazine(H, sol, rig, name, cfg["mag_anchor"], cfg.get("mag_hold", "side"))
                pose["follows"] = "magazine" if "magazine" in moving else None
                poses["reload_magazine_L"] = pose
            if cfg.get("charge") == "side" and "charging_handle" in moving and due("reload_charge_L"):
                poses["reload_charge_L"] = solve_charge_side(H, sol, rig, name)
            if "cover" in cfg and "feed_cover" in moving and due("reload_charge_L"):
                poses["reload_charge_L"] = solve_cover(H, sol, rig, name, cfg["cover"])
        solved = {k: pose_json(H[p["hand"]], p) for k, p in poses.items()}
        solved = {k: solved[k] if k in solved and due(k) else kept[k] for k in list(dict.fromkeys(list(kept) + list(solved)))}
        weapons[name] = {"poses": solved}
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
    fails, wants = [], []
    for wn, wd in doc["weapons"].items():
        for pk, pz in wd["poses"].items():
            for c, g in pz["metrics"]["gapsMm"].items():
                if g > GAP_FAIL * 1000:
                    fails.append("%s %s %s %.1f mm" % (wn, pk, c, g))
                elif g > GAP_WANT * 1000:
                    wants.append("%s %s %s %.1f mm (over %.0f)" % (wn, pk, c, g, GAP_WANT * 1000))
            eye = pz["metrics"].get("aimEyeM")
            if eye is not None and eye < EYE_CLEAR - 1e-3:
                fails.append("%s %s %.3f m from the eye when aimed" % (wn, pk, eye))
            if pz["metrics"].get("aimConePoints", 0) > 0:
                wants.append("%s %s %d points round the sights" % (wn, pk, pz["metrics"]["aimConePoints"]))
            if pz["metrics"]["maxPenetrationMm"] > 2.0:
                fails.append("%s %s penetration %.1f mm at %s" % (wn, pk, pz["metrics"]["maxPenetrationMm"],
                                                                  pz["metrics"].get("penetrationAt")))
    for w_ in wants:
        log("note:", w_)
    for f_ in fails:
        log("FAIL:", f_)
    if fails:
        sys.exit(1)


main()

"""
Sleeve-end check of the first-person animation: no forearm is ever cut off inside the frame.

    python -I fp_anim_check.py <repo root> [--weapons A,B] [--step 0.05] [--margin 40]
        [--kinds hip,aim,reload,reload-empty,inspect] [--json out.json] [--hand-file HandPoses.json]

FPHands' forearms are open sleeves about 25 cm long. Wherever a pose brings an elbow end into the
view, the hollow end of the sleeve shows: the classic cut-off arm of an amateur view model (review
round 2 found it twice per magazine in the long guns' reload on 19.5:9). This walks every pose the
game can show from the hip, at every --step of the reload (and the empty reload on a weapon with
moving parts) and of the inspect, plus the hip and aim poses, on the 19.5:9 reference and the 16:9
phone (fp_camera.REVIEW_SIZE, NARROW_SIZE), and poses the weapon and both hands as the game does
(fp_anim: ViewModelTimeline, WeaponAnimProfile, WeaponAnimator, ViewModelHands; hip x scaled in on
the narrower screen as ViewModelMotion does). Two checks per frame and hand:

  end     every vertex of the sleeve's open end (the forearm vertices within END_MM of its far end)
          is at least --margin pixels outside the frame, or hidden behind the weapon or the other
          hand (z-buffer, the view-model camera's 0.01 m near plane);
  edge    every connected patch of visible sleeve (pixels whose nearest surface is a forearm
          triangle, at 1/4 scale) of MIN_PATCH pixels or more touches an edge of the frame: an arm
          enters the view, it never floats in it (smaller loose patches are slivers of the cuff
          seen between the hand and the weapon, listed as notes).

Exit 1 when any frame fails. The JSON lists, per weapon, kind, aspect and t, the end ring's nearest
visible distance inside the frame (end_px, px, negative: outside; null when no vertex is visible within
--margin), its closest approach whether hidden or not (nearest_px), the patches that touch no edge and
the hands' share of the frame (hands_pct, % of the 1/4-scale z-buffer whose nearest surface is a hand or
sleeve; printed as a range per weapon and kind).
"""
import json
import math
import os
import sys

import bpy
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fp_anim  # noqa: E402
import fp_camera  # noqa: E402
import hands_rig as hr  # noqa: E402
import muzzle_gate  # noqa: E402

ROOT = os.path.abspath(sys.argv[1]) if len(sys.argv) > 1 else os.getcwd()


def opt(flag, default):
    return sys.argv[sys.argv.index(flag) + 1] if flag in sys.argv else default


ALL = ["WaspVK9", "HaldenPDW4", "CorvinAR7", "Bastion12", "TallowDMR", "MorrowM60R"]
WEAPONS = opt("--weapons", ",".join(ALL)).split(",")
STEP = float(opt("--step", 0.05))
MARGIN = float(opt("--margin", 40))
KINDS = opt("--kinds", "hip,aim,reload,reload-empty,inspect").split(",")
OUT_JSON = opt("--json", None)
SIZES = [fp_camera.REVIEW_SIZE, fp_camera.NARROW_SIZE]
FOV = fp_camera.VIEW_MODEL_FOV
NEAR = 0.01
END_MM = 12.0             # the sleeve's open end: forearm vertices this close to its far end
SCALE = 4                 # the edge check's z-buffer is this many times smaller than the frame
MIN_PATCH = 200           # px (full frame): smaller loose patches are a sliver of cuff between the hand and the gun
B2U = np.array([[-1.0, 0, 0], [0, 0, 1], [0, -1, 0]])
HANDS_ART = os.path.join(ROOT, "Assets", "Roomfire", "Art", "Hands")


def load_weapon(name):
    """LOD0 in Unity model space: vertices, triangles and each vertex's part node (for moving parts)."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    art = os.path.join(ROOT, "Assets", "Roomfire", "Art", "Weapons", name)
    bpy.ops.import_scene.fbx(filepath=os.path.join(art, name + ".fbx"))
    low = next(o for o in bpy.data.objects if o.type == "MESH" and o.name.endswith("_LOD0"))
    parts = [low] + [o for o in low.children_recursive if o.type == "MESH"]
    V, F, node, base = [], [], [], 0
    for o in parts:
        me = o.data
        co = np.array([o.matrix_world @ v.co for v in me.vertices]) @ B2U.T
        me.calc_loop_triangles()
        t = np.array([lt.vertices[:] for lt in me.loop_triangles])
        V.append(co)
        F.append(t + base)
        node += [o.name.split(".")[0]] * len(co)
        base += len(co)
    rig = json.load(open(os.path.join(art, name + ".rig.json")))
    return np.concatenate(V), np.concatenate(F).astype(np.int64), np.array(node), rig


def sleeve_ends(hands):
    """Per side, the indices of the forearm's open-end vertices and of the forearm-dominated vertices."""
    out = {}
    for side, h in hands.items():
        fa = "forearm_" + side
        arm = np.nonzero(h.dominant == fa)[0]
        along = (h.co[arm] - h.head[fa]) @ h.dir[fa]           # 0 at the elbow-side head, + to the wrist
        end = arm[along <= along.min() + END_MM / 1000.0]
        out[side] = (end, arm)
    return out


def components_off_edge(mask):
    """Connected 4-neighbour patches of mask that touch no edge of the frame: their pixel counts."""
    H, W = mask.shape
    lab = np.where(mask, np.arange(H * W).reshape(H, W) + 1, 0)
    big = H * W + 10
    while True:
        cur = np.where(mask, lab, big)
        nb = cur.copy()
        nb[1:, :] = np.minimum(nb[1:, :], cur[:-1, :])
        nb[:-1, :] = np.minimum(nb[:-1, :], cur[1:, :])
        nb[:, 1:] = np.minimum(nb[:, 1:], cur[:, :-1])
        nb[:, :-1] = np.minimum(nb[:, :-1], cur[:, 1:])
        new = np.where(mask, nb, 0)
        if np.array_equal(new, lab):
            break
        lab = new
    edge = set(np.unique(np.concatenate([lab[0], lab[-1], lab[:, 0], lab[:, -1]]))) - {0}
    out = []
    for v in np.unique(lab):
        if v == 0 or v in edge:
            continue
        out.append(int((lab == v).sum()) * SCALE * SCALE)
    return out


def frame(name, kind, t, size, wv, wt, wnode, rig, hands, poses, ends, order, parents, heads):
    W, H = size
    cls = fp_anim.CLASS_OF.get(name, "AssaultRifle")
    pose = "aim" if kind == "aim" else "hip"
    pos = np.array(rig[pose], float)
    if pose == "hip":
        pos = np.array(fp_camera.hip_on_screen(pos, W / H), float)
    rot = muzzle_gate.euler(*rig.get(pose + "Rot", [0, 0, 0]))
    anim = None
    if kind in ("reload", "reload-empty", "inspect"):
        anim = fp_anim.State(kind, t, cls, rig.get("parts", []))
        a_pos, a_eul = anim.offset()
        pos = pos + a_pos
        rot = muzzle_gate.euler(*a_eul) @ rot
    v = wv.copy()
    if anim is not None:
        for pname, part in anim.parts.items():
            sel = wnode == part["node"]
            if sel.any():
                R, tr = anim.part_transform(pname)
                v[sel] = v[sel] @ R.T + tr
    if anim is not None:
        posed = anim.hands(poses, order, parents, heads, hr.quat_matrix)
    else:
        posed = {}
        for key in ("grip_R", "support_L"):
            if key in poses:
                pz = poses[key]
                posed[pz["hand"]] = ({b: hr.quat_matrix(q["delta"]) for b, q in pz["bones"].items()},
                                     {b: np.array(q["position"]) for b, q in pz["bones"].items()})
    hv = {s: hands[s].skin(D, P) for s, (D, P) in posed.items()}
    # one scene: weapon, then each hand; camera-space points
    allv = [v]
    allt = [wt]
    tag = [np.zeros(len(wt), int)]                 # 0 weapon, 1 sleeve, 2 other hand
    base = len(v)
    off = {}
    for s, co in hv.items():
        h = hands[s]
        allv.append(co)
        allt.append(h.faces + base)
        arm = np.zeros(len(co), bool)
        arm[ends[s][1]] = True
        tag.append(np.where(arm[h.faces].all(1), 1, 2))
        off[s] = base
        base += len(co)
    V = np.concatenate(allv) @ rot.T + pos
    T = np.concatenate(allt)
    tags = np.concatenate(tag)
    sv, z = muzzle_gate.project(V, size, FOV)
    res = {"end_px": {}, "nearest_px": {}, "patches": []}
    ok = True
    for s in hv:
        idx = ends[s][0] + off[s]
        p, zz = sv[idx], z[idx]
        front = zz > NEAR
        inside_d = np.minimum.reduce([p[:, 0], W - p[:, 0], p[:, 1], H - p[:, 1]])   # + inside, - outside
        near_frame = front & (inside_d > -MARGIN)
        # the ring's closest approach to the frame, hidden or not (px, negative: outside)
        res["nearest_px"][s] = round(float(inside_d[front].max()), 1) if front.any() else None
        worst = None
        if near_frame.any():
            # visible unless something nearer covers the pixel: z-buffer of the rest round those points
            xs, ys = p[near_frame, 0], p[near_frame, 1]
            x0, x1 = int(max(0, math.floor(xs.min()) - 2)), int(min(W, math.ceil(xs.max()) + 3))
            y0, y1 = int(max(0, math.floor(ys.min()) - 2)), int(min(H, math.ceil(ys.max()) + 3))
            vis = np.ones(near_frame.sum(), bool)
            if x1 > x0 and y1 > y0:
                ring = np.zeros(len(V), bool)
                ring[idx] = True
                occ = ~ring[T].any(1)
                ids, depth = muzzle_gate.zbuffer(sv, z, T[occ], (x0, y0, x1, y1), NEAR, z)
                for k, (x, y, d) in enumerate(zip(xs, ys, zz[near_frame])):
                    xi, yi = int(x), int(y)
                    if x0 <= xi < x1 and y0 <= yi < y1 and ids[yi - y0, xi - x0] >= 0 and depth[yi - y0, xi - x0] < d - 0.002:
                        vis[k] = False
            if vis.any():
                worst = float(inside_d[near_frame][vis].max())
        res["end_px"][s] = None if worst is None else round(worst, 1)
        if worst is not None:
            ok = False
    # edge check at 1/SCALE
    small = (W // SCALE, H // SCALE)
    ss = sv / SCALE
    ids, _ = muzzle_gate.zbuffer(ss, z, T, (0, 0, small[0], small[1]), NEAR, z)
    sleeve = np.zeros(ids.shape, bool)
    hit = ids >= 0
    sleeve[hit] = tags[ids[hit]] == 1
    # the hands' share of the frame (both hands and sleeves, the nearest surface), as fp_preview --stats
    res["hands_pct"] = round(100.0 * float((tags[ids[hit]] >= 1).sum()) / ids.size, 2)
    loose = components_off_edge(sleeve)
    res["patches"] = [a for a in loose if a >= MIN_PATCH]
    res["slivers"] = [a for a in loose if a < MIN_PATCH]
    if res["patches"]:
        ok = False
    res["ok"] = ok
    return res


def main():
    hands, _, objs = hr.load(os.path.join(HANDS_ART, "FPHands.fbx"), os.path.join(HANDS_ART, "FPHands.rig.json"))
    ends = sleeve_ends(hands)
    for s, (e, a) in ends.items():
        print("[fp_anim_check] %s sleeve end: %d of %d forearm vertices" % (s, len(e), len(a)), flush=True)
    rb = json.load(open(os.path.join(HANDS_ART, "FPHands.rig.json")))["bones"]
    hp = json.load(open(opt("--hand-file", os.path.join(HANDS_ART, "HandPoses.json"))))
    order = hp["bones"]
    parents = {b: rb[b]["parent"] for b in order}
    heads = {b: rb[b]["head"] for b in order}
    ts = [round(i * STEP, 4) for i in range(int(round(1 / STEP)) + 1)]
    report, fails = {}, []
    for name in WEAPONS:
        wv, wt, wnode, rig = load_weapon(name)
        poses = hp["weapons"][name]["poses"]
        moving = any(p.get("move") for p in rig.get("parts", []))
        for kind in KINDS:
            if kind == "reload-empty" and not moving:
                continue
            steps = [0.0] if kind in ("hip", "aim") else ts
            for size in SIZES:
                asp = "%dx%d" % size
                for t in steps:
                    r = frame(name, kind, t, size, wv, wt, wnode, rig, hands, poses, ends, order, parents, heads)
                    report.setdefault(name, {}).setdefault(kind, {}).setdefault(asp, {})[str(t)] = r
                    if not r["ok"]:
                        fails.append("%s %s %s t=%.2f end %s patches %s" % (name, kind, asp, t, r["end_px"], r["patches"]))
            near = [v for a in report[name][kind].values() for r in a.values() for v in r["nearest_px"].values()
                    if v is not None]
            share = [r["hands_pct"] for a in report[name][kind].values() for r in a.values()]
            print("[fp_anim_check] %s %s: sleeve ends at closest %s px %s the frame; hands %.2f-%.2f %%" % (
                name, kind, abs(max(near)) if near else "-", "inside" if near and max(near) > 0 else "outside",
                min(share), max(share)), flush=True)
    if OUT_JSON:
        json.dump(report, open(OUT_JSON, "w"), indent=1)
    for f in fails:
        print("[fp_anim_check] FAIL", f, flush=True)
    print("[fp_anim_check] %d failing frames" % len(fails), flush=True)
    sys.exit(1 if fails else 0)


if __name__ == "__main__":
    main()

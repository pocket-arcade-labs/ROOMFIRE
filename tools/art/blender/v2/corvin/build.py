"""
CorvinAR7 v2 build: one entry point, stages in order, everything under --work.

    <blender python> -I tools/art/blender/v2/corvin/build.py <stage[,stage...]> --work <dir>
        [--parts a,b] [--atlas 4096] [--force]

stages:
  lows    every part's low from its recipe at segment levels 1..4 (recipe(L)), cleaned by
          recipe.lowpoly; the level kept is closed, within the part's triangle allocation (parts.py),
          sliver-clean (slivers under 1 %, no degenerate triangles) if any level is, and the finest
          of those; health per part; <work>/lows.blend (pack frame, mm), lows.json, lows.npz
          (triangles for silhouette.py)
  highs   every part's high: the same recipe as an hp_sdf expression, meshed, decimated, cached by the
          expression's hash in <work>/highs/<part>_<hash>.blend (a part whose recipe did not change is
          not rebuilt); highs.json
  check   low against high per part, both ways (the bake cage must cover low -> high; high -> low
          shows the detail only the normal map carries); check.json
  scene   UVs (kit/uv.py, one atlas), the bake scene <work>/bake.blend (highs collapsed to BAKE_CAP;
          the builders' working frame: metres, -x right, y forward, z up, origin 35 mm under the bore),
          the game's files under <work>/root/Assets/Roomfire/Art/Weapons/CorvinAR7/ (FBX: LOD0 parts under the root
          CorvinAR7_LOD0, LOD1 and LOD2 merged; rig.json) and the bake / compose config
          <work>/chain_cfg.json (bake_masks.py / compose.py; the compose section is compose_cfg.json
          next to this file)
  look    matcap renders of the lows or highs (--what lows|highs) for review: orthographic views and
          the game's hip and aim cameras (hp_sdf.eye_from_rig on the current rig.json), <work>/look_<what>/

The silhouette against the pack's masks: python3 tools/art/blender/v2/corvin/silhouette.py <work>.
"""
import hashlib
import json
import math
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
BL = os.path.dirname(os.path.dirname(HERE))
REPO = os.path.abspath(os.path.join(BL, "..", "..", ".."))
for p in (HERE, BL):
    if p not in sys.path:
        sys.path.insert(0, p)

import bpy  # noqa: E402
import numpy as np  # noqa: E402
from mathutils import Matrix, Vector  # noqa: E402

bpy.ops.wm.read_factory_settings(use_empty=True)

import hp_sdf as H  # noqa: E402
import recipe as R  # noqa: E402
import parts as P  # noqa: E402
from kit import core  # noqa: E402

NAME = "CorvinAR7"
args = sys.argv[1:]


def opt(flag, default):
    return args[args.index(flag) + 1] if flag in args else default


STAGES = args[0].split(",")
WORK = os.path.abspath(opt("--work", "."))
ONLY = [s for s in opt("--parts", "").split(",") if s]
FORCE = "--force" in args
os.makedirs(WORK, exist_ok=True)
T0 = time.time()


def log(*a):
    print("[corvin %6.1fs]" % (time.time() - T0), *a, flush=True)


def selected():
    return [p for p in P.PARTS if not ONLY or p.name in ONLY]


def load_json(name, default=None):
    path = os.path.join(WORK, name)
    return json.load(open(path)) if os.path.isfile(path) else default


# ============================================================================= lows


def build_low(part, level):
    tree = part.recipe(level)
    o = R.hard(tree, False, part.name + "_low")
    R.lowpoly(o, chamfer=part.chamfer, angle=part.angle, keep_sharp=part.keep_sharp)
    o.name = part.name + "_low"
    return o


def stage_lows():
    stats = load_json("lows.json", {"parts": {}})
    path = os.path.join(WORK, "lows.blend")
    keep = {}
    if os.path.isfile(path) and ONLY:
        with bpy.data.libraries.load(path, link=False) as (src, dst):
            dst.objects = [n for n in src.objects if n.endswith("_low") and n[:-4] not in ONLY]
        for o in dst.objects:
            core.collection().objects.link(o)
            keep[o.name] = o
    fixed = {k: int(v) for k, v in (s.split("=") for s in opt("--level", "").split(",") if s)}
    for part in selected():
        t = time.time()
        tried, best = [], None
        levels = [fixed[part.name]] if part.name in fixed else [1, 2, 3, 4]
        for L in levels:
            before = set(bpy.data.objects)
            o = build_low(part, L)
            for x in set(bpy.data.objects) - before - {o}:
                core.remove([x])
            n = core.tri_count(o)
            h = core.health(o)
            closed = h["open_edges"] == 0 and h["nonmanifold_edges"] == 0
            tried.append({"level": L, "tris": n, "closed": closed, "degenerate": h.get("degenerate"), "slivers": h.get("slivers")})
            clean = h["sliver_tris"] <= 0.01 * n and h["degenerate_tris"] == 0
            rank = (closed, n <= part.tris, clean, 0 if clean else -h["sliver_tris"], L if n <= part.tris else -n)
            if best is None or rank > best[2]:
                if best is not None:
                    core.remove([best[0]])
                best = (o, L, rank)
            else:
                core.remove([o])
        o, L, _ = best
        o.name = part.name + "_low"      # the losing levels are gone now: take the plain name back from ".001"
        o.data.name = o.name
        o["part"], o["node"], o["level"] = part.name, part.node, L
        h = core.health(o)
        stats["parts"][part.name] = {"level": L, "tris": core.tri_count(o), "budget": part.tris, "health": h, "tried": tried,
                                     "seconds": round(time.time() - t, 1)}
        log(part.name, json.dumps(stats["parts"][part.name]))
        keep[o.name] = o
    for o in list(bpy.data.objects):
        if o.name not in keep:
            core.remove([o])
    stats["total_tris"] = sum(v["tris"] for v in stats["parts"].values())
    log("total triangles", stats["total_tris"])
    json.dump(stats, open(os.path.join(WORK, "lows.json"), "w"), indent=1)
    tmp = path[:-6] + ".tmp.blend"       # the file the kept parts came from is still a library of this session
    bpy.ops.wm.save_as_mainfile(filepath=tmp)
    os.replace(tmp, path)
    # triangles for the silhouette check (pack frame, mm)
    data = {}
    for o in keep.values():
        co, tri = core.arrays(o)
        data[o["part"]] = co[tri].astype(np.float32)
    np.savez_compressed(os.path.join(WORK, "lows.npz"), **data)


def load_lows():
    path = os.path.join(WORK, "lows.blend")
    with bpy.data.libraries.load(path, link=False) as (src, dst):
        dst.objects = [n for n in src.objects if n.endswith("_low")]
    out = {}
    for o in dst.objects:
        core.collection().objects.link(o)
        out[o["part"]] = o
    return out


# ============================================================================= highs


def high_key(part, e):
    h = R.expr_hash(e)
    h.update(repr((part.voxel, DECIMATE.get(part.name))).encode())
    return h.hexdigest()[:12]


DECIMATE = {}          # part -> target triangles (default by size below)
HIGH_CAP = {"receiver_upper": 1200000, "receiver_lower": 1200000, "handguard": 1200000, "barrel": 600000, "stock": 400000,
            "magazine": 500000, "grip": 400000, "buffer_tube": 500000}
# The bake scene's highs (scene stage): every high collapsed again to these, so the bake holds about
# 3.9 M triangles (8.2 M at HIGH_CAP took 6 GB in bake_masks and was killed for memory mid-bake).
BAKE_CAP = {"receiver_upper": 650000, "receiver_lower": 450000, "handguard": 550000, "barrel": 300000, "magazine": 220000,
            "grip": 200000, "stock": 180000, "buffer_tube": 160000}
BAKE_CAP_DEFAULT = 120000


def stage_highs():
    lows = load_json("lows.json")
    hdir = os.path.join(WORK, "highs")
    os.makedirs(hdir, exist_ok=True)
    stats = load_json("highs.json", {"parts": {}})
    for part in selected():
        L = lows["parts"][part.name]["level"]
        before = set(bpy.data.objects)
        tree = part.recipe(L)
        e = R.sdf(tree)
        key = high_key(part, e)
        path = os.path.join(hdir, "%s_%s.blend" % (part.name, key))
        if os.path.isfile(path) and not FORCE:
            log(part.name, "high cached", key)
            for x in set(bpy.data.objects) - before:
                core.remove([x])
            stats["parts"].setdefault(part.name, {})["file"] = path
            continue
        t = time.time()
        o, info = H.to_mesh(e, part.name + "_high", voxel=part.voxel)
        for x in H.sources(e):
            core.remove([x])
        for x in set(bpy.data.objects) - before - {o}:
            core.remove([x])
        full = core.tri_count(o)
        cap = HIGH_CAP.get(part.name, 250000)
        if full > cap:
            H.decimate_collapse(o, ratio=cap / full)
        core.shade_smooth(o)
        o["part"] = part.name
        bpy.data.libraries.write(path, {o}, fake_user=True)
        stats["parts"][part.name] = {"file": path, "key": key, "sdf": info, "tris_full": full, "tris": core.tri_count(o),
                                     "seconds": round(time.time() - t, 1)}
        log(part.name, json.dumps(stats["parts"][part.name]))
        core.remove([o])
    json.dump(stats, open(os.path.join(WORK, "highs.json"), "w"), indent=1)


def load_highs(names):
    stats = load_json("highs.json")
    out = {}
    for n in names:
        path = stats["parts"][n]["file"]
        with bpy.data.libraries.load(path, link=False) as (src, dst):
            dst.objects = [x for x in src.objects if x.endswith("_high")]
        for o in dst.objects:
            core.collection().objects.link(o)
            out[n] = o
    return out


# ============================================================================= check


def stage_check():
    lows = load_lows()
    names = [p.name for p in selected()]
    highs = load_highs(names)
    res = load_json("check.json", {"parts": {}})
    for n in names:
        lo, hi = lows[n], highs[n]
        a = H.surface_error(lo, hi, samples=15000)
        b = H.surface_error(hi, lo, samples=15000)
        res["parts"][n] = {"low_to_high_mm": {k: round(v, 3) for k, v in a.items()},
                           "high_to_low_mm": {k: round(v, 3) for k, v in b.items()}}
        log(n, json.dumps(res["parts"][n]))
    json.dump(res, open(os.path.join(WORK, "check.json"), "w"), indent=1)


# ============================================================================= scene, export, rig


def unity_pt(p):
    """Pack mm (x right, y forward, z up from the bore) -> the game's model space (metres)."""
    return [round(p[0] / 1000.0, 5) + 0.0, round((p[2] + 35.0) / 1000.0, 5) + 0.0, round(p[1] / 1000.0, 5) + 0.0]


M_PU = np.array([[1.0, 0.0, 0.0], [0.0, 0.0, 1.0], [0.0, 1.0, 0.0]])     # pack -> Unity axes (a reflection)


def rodrigues(axis, deg):
    a = np.array(axis, float)
    a /= np.linalg.norm(a)
    t = math.radians(deg)
    K = np.array([[0, -a[2], a[1]], [a[2], 0, -a[0]], [-a[1], a[0], 0]])
    return np.eye(3) + math.sin(t) * K + (1 - math.cos(t)) * K @ K


def rig_part(part, tris):
    m = part.motion
    e = {"name": part.name, "node": part.node, "finish": FINISHES.get(part.name, ""), "triangles": tris}
    if not m:
        return e
    piv = unity_pt(m["pivot"])
    if m["kind"] == "slide":
        ax = (M_PU @ np.array(m["axis"], float)).tolist()
        e.update({"pivot": piv, "move": "slide", "axis": [round(v, 6) + 0.0 for v in ax], "travel": round(m["travel"] / 1000.0, 5),
                  "units": "metres"})
    else:
        # a pack rotation R(a, t) is M R(a, t) M^-1 = R(det(M) M a, t) in the game's (reflected) frame
        ax = -(M_PU @ np.array(m["axis"], float))
        e.update({"pivot": piv, "move": "rotate", "axis": [round(v, 6) + 0.0 for v in ax], "travel": m["travel"], "units": "degrees"})
        if "test" in m:
            p = np.array(m["test"][0], float)
            c = np.array(m["pivot"], float)
            want = c + rodrigues(m["axis"], m["travel"]) @ (p - c)
            off = np.array([0.0, 35.0, 0.0])         # unity mm = M p + off (unrounded: unity_pt rounds to 0.01 mm)
            pu, cu = M_PU @ p + off, M_PU @ c + off
            got = cu + rodrigues(ax, m["travel"]) @ (pu - cu)
            err = float(np.linalg.norm(got - (M_PU @ want + off)))
            moved = want - p
            e["check"] = {"test_point_mm": m["test"][0], "pack_moves_mm": [round(v, 2) for v in moved], "expected": m["test"][1],
                          "unity_error_mm": round(err, 4)}
            assert err < 1e-3, "rotation sign for %s" % part.name
    return e


FINISHES = {}


def mirror_y(objs):
    """Negate y keeping the custom normals (build_corvin_ar7.py, DECISIONS 43)."""
    for o in objs:
        me = o.data
        cn = np.empty(len(me.loops) * 3)
        me.corner_normals.foreach_get("vector", cn)
        cn = cn.reshape(-1, 3) * [1.0, -1.0, 1.0]
        lv = np.empty(len(me.loops), dtype=np.int64)
        me.loops.foreach_get("vertex_index", lv)
        keyed = {}
        for p in me.polygons:
            for li in p.loop_indices:
                keyed[(p.index, int(lv[li]))] = cn[li]
        me.transform(Matrix.Scale(-1.0, 4, (0, 1, 0)))
        me.flip_normals()
        me.update()
        me.loops.foreach_get("vertex_index", lv)
        new = np.zeros((len(me.loops), 3))
        for p in me.polygons:
            for li in p.loop_indices:
                new[li] = keyed[(p.index, int(lv[li]))]
        me.normals_split_custom_set([tuple(v) for v in new])
        me.update()


def stage_scene():
    sys.path.insert(0, os.path.join(os.path.dirname(BL), "texture"))
    from kit import uv as kuv
    global FINISHES
    FINISHES = json.load(open(os.path.join(REPO, "tools", "art", "texture", "finishes.json")))["weapons"][NAME]["parts"]
    lows = load_lows()
    names = [p.name for p in P.PARTS]
    highs = load_highs(names)
    lstats = load_json("lows.json")
    size = int(opt("--atlas", 4096))
    scale = float(opt("--density-scale", 1.0))
    info = {}
    for k in range(12):
        items = [(lows[p.name], p.density * scale) for p in P.PARTS]
        try:
            info["uv"] = kuv.layout(items, size=size, margin_px=16)
            info["uv"]["density_scale"] = scale
            break
        except Exception as ex:          # does not fit: every density down 6 %
            log("uv layout at scale %.3f: %s" % (scale, ex))
            scale *= 0.94
    log("uv", json.dumps(info["uv"])[:400])
    info["bake_highs"] = {}
    for n, h in highs.items():
        full, cap = core.tri_count(h), BAKE_CAP.get(n, BAKE_CAP_DEFAULT)
        if full > cap:
            H.decimate_collapse(h, ratio=cap / full)
        info["bake_highs"][n] = [full, core.tri_count(h)]
    log("bake highs", json.dumps(info["bake_highs"]))
    to_work = Matrix.Translation((0.0, 0.0, 0.035)) @ Matrix.Scale(0.001, 4) @ Matrix.Scale(-1.0, 4, (1, 0, 0))
    for n in names:
        for o, suffix in ((lows[n], "_low"), (highs[n], "_high")):
            o.data.transform(to_work)
            o.data.flip_normals()
            o.data.update()
            if suffix == "_low":
                core.weighted_normals(o, keep_sharp=True)
            o.name = n + suffix
            o["part"] = n
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(WORK, "bake.blend"))
    # ---- the game's files
    art = os.path.join(WORK, "root", "Assets", "Roomfire", "Art", "Weapons", NAME)
    os.makedirs(art, exist_ok=True)
    for o in highs.values():
        core.remove([o])
    mat = bpy.data.materials.new(NAME)
    lod0 = []
    for p in P.PARTS:
        d = core.duplicate(lows[p.name], p.node)
        d.data.name = p.node
        d.data.materials.clear()
        d.data.materials.append(mat)
        lod0.append(d)
    root = next(d for d in lod0 if d.name == NAME + "_LOD0")
    lods = []
    for i, r in ((1, 0.5), (2, 0.22)):
        parts_dup = [core.duplicate(d, "_l%d" % i) for d in lod0]
        j = core.join(parts_dup, "%s_LOD%d" % (NAME, i))
        m = j.modifiers.new("dec", "DECIMATE")
        m.ratio = r
        m.use_collapse_triangulate = True
        core.apply_mods(j)
        core.weighted_normals(j, keep_sharp=False, angle=40.0)
        j.data.name = j.name
        j.data.materials.clear()
        j.data.materials.append(mat)
        lods.append(j)
    for o in list(bpy.data.objects):
        if o not in lod0 and o not in lods:
            core.remove([o])
    for d in lod0:
        if d is not root:
            d.parent = root
            d.matrix_parent_inverse = Matrix.Identity(4)
    export = lod0 + lods
    mirror_y(export)
    bpy.ops.object.select_all(action="DESELECT")
    for o in export:
        o.select_set(True)
    bpy.context.view_layer.objects.active = root
    bpy.ops.export_scene.fbx(filepath=os.path.join(art, NAME + ".fbx"), use_selection=True, apply_scale_options="FBX_SCALE_UNITS",
                             axis_forward="-Z", axis_up="Y", bake_space_transform=True, object_types={"MESH"},
                             mesh_smooth_type="OFF", use_tspace=True, path_mode="STRIP", embed_textures=False)
    # ---- rig
    old = json.load(open(os.path.join(REPO, "Assets", "Roomfire", "Art", "Weapons", NAME, NAME + ".rig.json")))
    tris = {p.name: lstats["parts"][p.name]["tris"] for p in P.PARTS}
    rig = {"name": NAME, "muzzle": unity_pt((0.0, P.MUZZLE_Y, 0.0)), "lengthM": round((P.MUZZLE_Y - (-303.9)) / 1000.0, 4),
           "triangles": sum(tris.values())}
    for k in ("hip", "hipRot", "aim", "aimRot", "eject", "gripHand", "supportHand", "rearSight", "frontSight"):
        rig[k] = old[k]
    rig["parts"] = [rig_part(p, tris[p.name]) for p in P.PARTS]
    json.dump(rig, open(os.path.join(art, NAME + ".rig.json"), "w"), indent=2)
    info["rig"] = {k: v for k, v in rig.items() if k != "parts"}
    info["motion_checks"] = {e["name"]: e.get("check") for e in rig["parts"] if e.get("check")}
    info["lod_tris"] = {o.name: core.tri_count(o) for o in lods}
    json.dump(info, open(os.path.join(WORK, "scene.json"), "w"), indent=1)
    write_cfg(art)
    log("scene", json.dumps(info["rig"]), json.dumps(info["lod_tris"]))


def write_cfg(art):
    """bake_masks / compose config (paths absolute; the compose section in compose_cfg.json next to
    this file, unity-model mm)."""
    comp = json.load(open(os.path.join(HERE, "compose_cfg.json")))
    cfg = {"name": NAME, "about": "CorvinAR7 v2 (tools/art/blender/v2/corvin)",
           "low": {"path": os.path.join(WORK, "bake.blend"), "objects": "_low", "to_model": [[-1, 0, 0], [0, 0, 1], [0, 1, 0]],
                   "offset_mm": [0, 0, 0]},
           "high": {"path": os.path.join(WORK, "bake.blend"), "objects": "_high", "to_low": "none"},
           "rig": os.path.join(art, NAME + ".rig.json"), "finishes": "tools/art/texture/finishes.json",
           "hands": {"poses": "Assets/Roomfire/Art/Hands/HandPoses.json", "fbx": "Assets/Roomfire/Art/Hands/FPHands.fbx",
                     "rig": "Assets/Roomfire/Art/Hands/FPHands.rig.json",
                     "weights": {"grip_R": 1.0, "support_L": 1.0, "reload_magazine_L": 0.5, "reload_charge_L": 0.5}, "near_mm": 1.5, "far_mm": 7.0},
           "bake": {"cage_mm": 1.0, "max_ray_mm": 4.0, "ao_mm": [1.5, 6.0, 25.0], "thickness_mm": 10.0, "edge_deg": 20.0, "edge_max_mm": 8.0},
           "compose": comp}
    json.dump(cfg, open(os.path.join(WORK, "chain_cfg.json"), "w"), indent=1)


# ============================================================================= look (matcap renders for review)

VIEWS = {
    "left": ((0.0, 106.0, -55.0), (-1.0, 0.0, 0.0), 840.0, True),
    "right": ((0.0, 106.0, -55.0), (1.0, 0.0, 0.0), 840.0, True),
    "receiver_left": ((0.0, 15.0, -45.0), (-1.0, -0.25, 0.25), 260.0, True),
    "receiver_right": ((0.0, 15.0, -30.0), (1.0, -0.2, 0.25), 240.0, True),
    "rear_top": ((0.0, -50.0, 20.0), (-0.45, -1.0, 0.75), 150.0, True),
    "rail_top": ((0.0, 120.0, 30.0), (-0.25, -0.35, 1.0), 260.0, True),
    "front": ((0.0, 380.0, 10.0), (-0.6, 0.45, 0.45), 230.0, True),
    "under": ((0.0, 0.0, -90.0), (-0.5, 0.15, -1.0), 300.0, True),
}


def stage_look():
    from kit import review
    import fp_camera
    what = opt("--what", "lows")
    objs = list(load_lows().values()) if what == "lows" else list(load_highs([p.name for p in selected()]).values())
    size = tuple(int(v) for v in opt("--size", "1600x1000").split("x"))
    review.scene(*size, samples=int(opt("--samples", 16)))
    review.matcap(objs)
    out = os.path.join(WORK, "look_" + what)
    os.makedirs(out, exist_ok=True)
    names = [v for v in opt("--views", ",".join(list(VIEWS) + ["fp_hip", "fp_aim"])).split(",") if v]
    rig = json.load(open(os.path.join(REPO, "Assets", "Roomfire", "Art", "Weapons", NAME, NAME + ".rig.json")))
    for v in names:
        if v.startswith("fp_"):
            eye, fwd, up = H.eye_from_rig(rig, v[3:], aspect=size[0] / size[1])
            cam = review.camera(tuple(eye + fwd * 300.0), tuple(-fwd), width_mm=100.0, ortho=False, up=tuple(up))
            cam.data.sensor_fit = "VERTICAL"
            cam.data.angle_y = math.radians(fp_camera.VIEW_MODEL_FOV)
            cam.location = eye
        else:
            t, d, w, ortho = VIEWS[v]
            review.camera(t, d, width_mm=w, ortho=ortho)
        review.render(os.path.join(out, v + ".png"))
        log("look", v)


for st in STAGES:
    if st != STAGES[0]:
        bpy.ops.wm.read_factory_settings(use_empty=True)
    {"lows": stage_lows, "highs": stage_highs, "check": stage_check, "scene": stage_scene, "look": stage_look}[st]()
    log("stage", st, "done")

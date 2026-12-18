"""
Quality gate for a built weapon (backlog item 8): measures what the game ships, the exported FBX and
its four PNG maps, and fails the weapon on numbers rather than on a look at a render.

    python -I quality_gate.py <repo root> <Name ...|all> [--asset-root <dir>] [--out <dir>]
        [--thresholds quality_gate.json] [--no-render] [--samples 24] [--frames 8] [--res 2048]
        [--window-mm 6] [--no-config] [--hand-file HandPoses.json] [--no-hands] [--muzzle-only]

Run with Blender's Python (bpy as a module), e.g. from the repo root:
    <blender python> -I tools/art/blender/quality_gate.py . all
About two minutes a weapon with renders, 35 s with --no-render (4 cores). --no-config measures a
weapon built without a tools/art/weapons config (e.g. the old procedural build) as one region.

<asset-root> (default: the repo) holds Assets/Roomfire/Art/Weapons/<Name>/; tools/art/weapons/<Name>.json
supplies regions, sights and landmarks when it exists (a weapon without a config is measured as one
"body" region with no sight check). Results go to <out> (default docs/art/quality_gate):
<name>_gate.json per weapon, <name>_turntable.jpg (contact sheet) unless --no-render, and
gate_summary.json rebuilt from every report in <out>. Exit code 1 when any weapon fails a hard check;
with --muzzle-only, when any weapon fails the muzzle block or its self-test (the Phase A bar, DECISIONS
105: the other metrics are the Phase B weapon art's and still run, print and go in the reports).

Metrics, all on LOD0 and the shipped maps (thresholds in quality_gate.json next to this file):
  lod0_tris           triangle count of the _LOD0 mesh (budget 15000).
  mesh                open (boundary) edges and their length, non-manifold edges (> 2 faces), after
                      welding vertices closer than 0.01 mm. Open edges show as black slits and tear bakes.
  texel density       px/cm at the map's own size, per region (area-weighted median), from each
                      triangle's UV area against its surface area. Item 8 asks about 100 px/cm on the
                      receiver and the sights ("hot" regions) and half that elsewhere.
  bake error area     share of the surface whose tangent-space normal points sideways or inwards
                      (encoded blue < 0.63, the builder's own bake-health test), sampled at full size.
  metallic coverage   share of the surface with metallic > 0.5. Coated steel and aluminium are
                      dielectric (DECISIONS 70), so metal is the worn edges and the bare or blued parts
                      (a blued pistol is mostly metal). Regions whose PALETTE finish is polymer,
                      rubber, wood or paint must carry next to no metal.
  roughness spread    area-weighted p5 / p50 / p95 and standard deviation of roughness (1 - smoothness),
                      and the median within-region standard deviation: a finish with no variation
                      reads as plastic, one with too much as dirt.
  lumpiness           shading smoothness. The shading normal (vertex normal bent by the normal map,
                      MikkTSpace as Unity) is rebuilt in world space on a texel grid over the UV atlas.
                      In a window of about --window-mm (6 mm) round each texel the normal is fitted
                      as an affine function of the 3D surface position (a flat's normal is constant,
                      a cylinder's or sphere's (p - c) / r); the RMS residual angle is what a flat or
                      evenly curved surface (a machined face, a tube, a bevel's middle) does not have
                      and a clay-like, lumpy surface has everywhere. Edges and real detail are thin
                      bands with a high residual, so each region reports the area-weighted median
                      (the typical patch) and the share of its area over lumpy_deg. Windows that
                      leave the UV island are skipped, so the measure is of large regions only. Also
                      reported weighted by where the player looks (hip and aim poses, the builder's
                      view-importance formula): "fp_seen".
  sight alignment     the aim pose from <Name>.rig.json (aim, aimRot) applied as ViewModelMotion and
                      fp_preview apply it (Quaternion.Euler, the game's landscape view-model camera
                      from fp_camera.py: 2340 x 1080, 30 degrees vertical), rays cast against the
                      posed LOD0 mesh: the front tip (top of the post or blade) and the rear
                      reference (aperture or drum hole centre, notch top) must sit on the screen
                      centre, found by bisection to 0.01 px. The limit is an angle
                      (sight_max_error_arcmin), so it means the same at any render size; the
                      reports give pixels of this render too. This is the check of DECISIONS 62
                      (bdf220d), done on geometry.
  muzzle              muzzle_gate.py (numpy): the rig's muzzle socket on the mesh's front face (2 mm),
                      the eject socket on the right side of the receiver, and at the hip pose on the
                      19.5:9 reference and the 16:9 phone (2340 x 1080 and 1920 x 1080, hip x scaled
                      in as ViewModelMotion does): the muzzle at least 5 % inside the screen, the bore
                      at least bore_min_deg off the eye's ray to the muzzle (warning under
                      bore_target_deg), and at least tip_px_min pixels of the muzzle end (front 15 mm)
                      the nearest surface in a z-buffer of the weapon with the posed first-person
                      hands (grip_R and support_L from HandPoses.json; --no-hands leaves them out).
                      Every run also feeds the check broken copies of the weapon's rig file (socket
                      at the butt, millimetres, eject mirrored, hip off screen): any it passes fails
                      the weapon ("muzzle self-test").
  turntable           studio-rig renders (the builder's review light rig and studio HDRI) at --frames
                      angles plus the hip view, as a contact sheet for the human review against the
                      reference images: numbers catch regressions, eyes still approve (owner on device).

Region and zone frames. Regions are the config's, in its measure frame (mm: x to the weapon's right,
y from the butt, z from the lowest point). The measure frame is recovered from the exported mesh:
Unity (x, y, z) = (x_m, y_min + z_m, z_min + y_m) / 1000 (the butt is the rearmost point and the
lowest point is z_m = 0), within the decimation's fraction of a millimetre. Sight parts count as
their own "sights" region and a muzzle device (its turned volume) as "muzzle_device".
quality_gate.json "zones" adds named boxes per weapon (the owner's near-camera surfaces on the
rifle: receiver rear, buffer tube, stock, handguard top), with optional
"x" limits, "up" (minimum normal y) or "side" (minimum |normal x|) filters and, for a weapon built in
parts, "parts" (rig.json part names the zone is limited to).

Blender only rasterises and ray casts; everything else is numpy. A weapon takes about a minute
without renders. Needs Blender's Python (bpy); tools/ci/repo_checks.py only checks the
budget-type numbers from the rig files and that this gate's thresholds file parses.
"""
import functools
import json
import math
import os
import sys
import time

import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

print = functools.partial(print, flush=True)

HERE = os.path.dirname(os.path.abspath(__file__))
args = [a for a in sys.argv[1:]]
if "--" in args:
    args = args[args.index("--") + 1:]


def opt(flag, default):
    return args[args.index(flag) + 1] if flag in args else default


def positional():
    out, skip = [], False
    for a in args:
        if skip:
            skip = False
            continue
        if a.startswith("--"):
            skip = a not in ("--no-render", "--no-config", "--no-hands", "--muzzle-only")
            continue
        out.append(a)
    return out


POS = positional()
REPO = os.path.abspath(POS[0])
NAMES = POS[1:]
ASSET_ROOT = os.path.abspath(opt("--asset-root", REPO))
OUT = os.path.abspath(opt("--out", os.path.join(REPO, "docs", "art", "quality_gate")))
TH = json.load(open(opt("--thresholds", os.path.join(HERE, "quality_gate.json"))))
RENDER = "--no-render" not in args
MUZZLE_ONLY = "--muzzle-only" in args             # exit status from the muzzle block alone
SAMPLES = int(opt("--samples", 24))
FRAMES = int(opt("--frames", 8))
RES = int(opt("--res", 2048))                      # texel grid of the gate (the maps are read at full size)
WINDOW_MM = float(opt("--window-mm", TH["lumpiness"]["window_mm"]))
WEAPONS = os.path.join(ASSET_ROOT, "Assets", "Roomfire", "Art", "Weapons")
if NAMES == ["all"]:
    NAMES = sorted(d for d in os.listdir(WEAPONS) if os.path.isfile(os.path.join(WEAPONS, d, d + ".fbx")))
os.makedirs(OUT, exist_ok=True)

# Unity's view-model camera (ArRig, fp_camera.py): a landscape phone, 30 degrees top to bottom.
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fp_camera  # noqa: E402
import muzzle_gate  # noqa: E402
CAM_W, CAM_H = fp_camera.REVIEW_SIZE
CAM_FOV = fp_camera.VIEW_MODEL_FOV
TAN_V = fp_camera.half_v()
PX_PER_TAN = CAM_H / 2 / TAN_V                 # pixels of this render per unit of tan(angle) off the centre


def tan_px(tan):
    """A length on the screen given as tan(angle) off the centre, in pixels of this render."""
    return tan * PX_PER_TAN
B2U = np.array([[-1.0, 0, 0], [0, 0, 1], [0, -1, 0]])     # Blender world -> Unity (x, y, z) = (-x, z, -y)


def unity_rot(euler):
    """Quaternion.Euler(pitch, yaw, roll) as a matrix on Unity coordinates: about z, then x, then y."""
    ex, ey, ez = (math.radians(v) for v in euler)
    rx = np.array([[1, 0, 0], [0, math.cos(ex), -math.sin(ex)], [0, math.sin(ex), math.cos(ex)]])
    ry = np.array([[math.cos(ey), 0, math.sin(ey)], [0, 1, 0], [-math.sin(ey), 0, math.cos(ey)]])
    rz = np.array([[math.cos(ez), -math.sin(ez), 0], [math.sin(ez), math.cos(ez), 0], [0, 0, 1]])
    return ry @ rx @ rz


def wquant(values, weights, qs):
    """Weighted quantiles."""
    if len(values) == 0 or weights.sum() <= 0:
        return [float("nan")] * len(qs)
    o = np.argsort(values)
    v, w = values[o], weights[o]
    c = np.cumsum(w)
    c = c / c[-1]
    return [float(np.interp(q, c, v)) for q in qs]


def wstd(values, weights):
    if weights.sum() <= 0:
        return float("nan")
    m = (values * weights).sum() / weights.sum()
    return float(math.sqrt(max(((values - m) ** 2 * weights).sum() / weights.sum(), 0.0)))


def r(v, n=3):
    return None if v is None or (isinstance(v, float) and math.isnan(v)) else round(float(v), n)


# ============================================================================= loading


def load_weapon(name):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    art = os.path.join(WEAPONS, name)
    bpy.ops.import_scene.fbx(filepath=os.path.join(art, name + ".fbx"))
    low = next((o for o in bpy.data.objects if o.type == "MESH" and o.name.endswith("_LOD0")), None)
    assert low is not None, "%s: no _LOD0 mesh in the FBX" % name
    # A weapon built in parts (build_corvin_ar7) ships LOD0 as the _LOD0 mesh with the other parts as
    # its children: measured joined, each triangle tagged with its part's node name.
    parts = [low] + [o for o in low.children_recursive if o.type == "MESH"]
    for o in list(bpy.data.objects):
        if o not in parts:
            bpy.data.objects.remove(o, do_unlink=True)
    part_nodes = [o.name for o in parts]
    if len(parts) > 1:
        for i, o in enumerate(parts):
            a = o.data.attributes.new("gate_part", "INT", "FACE")
            a.data.foreach_set("value", [i] * len(o.data.polygons))
        bpy.ops.object.select_all(action="DESELECT")
        for o in parts:
            o.select_set(True)
        bpy.context.view_layer.objects.active = low
        bpy.ops.object.join()
        low = bpy.context.view_layer.objects.active
    me = low.data
    me.calc_tangents(uvmap=me.uv_layers.active.name)
    rot = np.array(low.matrix_world.to_3x3())
    nv, nl, nf = len(me.vertices), len(me.loops), len(me.polygons)
    co = np.empty(nv * 3, dtype=np.float64)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3) @ np.array(low.matrix_world.to_3x3()).T + np.array(low.matrix_world.translation)
    lv = np.empty(nl, dtype=np.int32)
    me.loops.foreach_get("vertex_index", lv)
    ls = np.empty(nf, dtype=np.int32)
    me.polygons.foreach_get("loop_total", ls)
    assert (ls == 3).all(), "LOD0 is not triangulated"
    cn = np.empty(nl * 3, dtype=np.float32)
    me.corner_normals.foreach_get("vector", cn)
    tg = np.empty(nl * 3, dtype=np.float32)
    me.loops.foreach_get("tangent", tg)
    bs = np.empty(nl, dtype=np.float32)
    me.loops.foreach_get("bitangent_sign", bs)
    uv = np.empty(nl * 2, dtype=np.float32)
    me.uv_layers.active.data.foreach_get("uv", uv)
    # Everything in Unity model coordinates from here on (a mirror of Blender's world: lengths and
    # angles hold, handedness does not matter to anything measured below).
    m = B2U
    part_of = np.zeros(len(me.polygons), dtype=np.int32)
    if "gate_part" in me.attributes:
        me.attributes["gate_part"].data.foreach_get("value", part_of)
    d = {
        "obj": low,
        "part_nodes": part_nodes,
        "part_of": part_of,
        "co": co @ m.T,
        "tri": lv.reshape(-1, 3),
        "cn": (cn.reshape(-1, 3).astype(np.float64) @ rot.T) @ m.T,
        "tg": (tg.reshape(-1, 3).astype(np.float64) @ rot.T) @ m.T,
        "bs": bs.astype(np.float64),
        "uv": uv.reshape(-1, 2).astype(np.float64),
    }
    maps = {}
    for key, suffix in (("base", "_BaseColor.png"), ("ms", "_MetallicSmoothness.png"),
                        ("normal", "_Normal.png"), ("occ", "_Occlusion.png")):
        path = os.path.join(art, name + suffix)
        if not os.path.isfile(path):
            continue
        img = bpy.data.images.load(path)
        img.colorspace_settings.name = "Non-Color"
        if key == "ms":
            img.alpha_mode = "CHANNEL_PACKED"
        w, h = img.size
        px = np.empty(w * h * 4, dtype=np.float32)
        img.pixels.foreach_get(px)
        maps[key] = px.reshape(h, w, 4)            # rows bottom to top, as UV v
        bpy.data.images.remove(img)
    d["maps"] = maps
    d["size"] = maps["normal"].shape[0]
    rig_path = os.path.join(art, name + ".rig.json")
    d["rig"] = json.load(open(rig_path)) if os.path.isfile(rig_path) else None
    cfg_path = os.path.join(REPO, "tools", "art", "weapons", name + ".json")
    d["cfg"] = json.load(open(cfg_path)) if os.path.isfile(cfg_path) and "--no-config" not in args else None
    return d


# ============================================================================= regions


def in_poly(y, z, poly):
    inside = np.zeros(len(y), dtype=bool)
    n = len(poly)
    for i in range(n):
        y0, z0 = poly[i]
        y1, z1 = poly[(i + 1) % n]
        if z0 == z1:
            continue
        hit = ((z0 > z) != (z1 > z)) & (y < (y1 - y0) * (z - z0) / (z1 - z0) + y0)
        inside ^= hit
    return inside


def to_measure_mm(d, p):
    """Unity model coordinates (m) -> the config's measure frame (mm)."""
    lo = d["co"].min(axis=0)
    return np.stack([p[:, 0] * 1000.0, (p[:, 2] - lo[2]) * 1000.0, (p[:, 1] - lo[1]) * 1000.0], axis=1)


def from_measure_mm(d, x, y, z):
    lo = d["co"].min(axis=0)
    return np.array([x / 1000.0, lo[1] + z / 1000.0, lo[2] + y / 1000.0])


def shape_mask(pm, reg):
    if "box" in reg:
        y0, y1, z0, z1 = reg["box"]
        poly = [[y0, z0], [y1, z0], [y1, z1], [y0, z1]]
    else:
        poly = reg["poly"]
    m = in_poly(pm[:, 1], pm[:, 2], poly)
    if "x" in reg:
        m &= (pm[:, 0] >= reg["x"][0]) & (pm[:, 0] <= reg["x"][1])
    return m


def face_regions(d):
    """Region name per triangle, first match wins as in the builder: sight parts, then config regions."""
    cfg = d["cfg"] or {}
    tri = d["tri"]
    cen = d["co"][tri].mean(axis=1)
    pm = to_measure_mm(d, cen)
    names = np.full(len(tri), "body", dtype=object)
    rig_parts = (d["rig"] or {}).get("parts")
    if rig_parts and len(d["part_nodes"]) > 1:
        # Built in parts: each part is its own region, named as in rig.json ("sight_rear" and
        # "receiver_upper" are hot by name), finish from rig.json.
        by_node = {p["node"]: p["name"] for p in rig_parts}
        lut = np.array([by_node.get(n_, n_) for n_ in d["part_nodes"]], dtype=object)
        return lut[d["part_of"]], pm
    todo = np.ones(len(tri), dtype=bool)
    for part in cfg.get("sights", []):
        if part["type"] == "muzzle":                         # a turned device: its own region, by its volume
            yr = [float(q[0]) for o in part["profiles"] for q in o]
            rr = max(float(q[1]) for o in part["profiles"] for q in o)
            rad = np.hypot(pm[:, 0] - float(part.get("x", 0.0)), pm[:, 2] - float(part["z"]))
            m = (pm[:, 1] >= min(yr) - 0.5) & (pm[:, 1] <= max(yr) + 0.5) & (rad <= rr + 0.5) & todo
            names[m] = "muzzle_device"
            todo &= ~m
    for part in cfg.get("sights", []):
        clears = part.get("clear", [])
        if clears and not isinstance(clears[0], (list, tuple)):
            clears = [clears]
        for c in clears:
            m = (pm[:, 1] >= c[0]) & (pm[:, 1] <= c[1]) & (pm[:, 2] >= c[2]) & (pm[:, 2] <= c[3]) & todo
            if "clear_x" in part:
                m &= (pm[:, 0] >= part["clear_x"][0]) & (pm[:, 0] <= part["clear_x"][1])
            names[m] = "sights"
            todo &= ~m
    for reg in cfg.get("regions", []):
        m = shape_mask(pm, reg) & todo
        names[m] = reg["name"]
        todo &= ~m
    return names, pm


def zone_masks(d, pm, fnormal):
    out = {}
    for zone in (TH.get("zones", {}).get(d["name"], []) if d["cfg"] else []):
        m = shape_mask(pm, zone) if ("box" in zone or "poly" in zone) else np.ones(len(pm), dtype=bool)
        if "parts" in zone and d.get("face_names") is not None:
            m &= np.isin(d["face_names"], zone["parts"])
        if "up" in zone:
            m &= fnormal[:, 1] >= zone["up"]
        if "side" in zone:
            m &= np.abs(fnormal[:, 0]) >= zone["side"]
        out[zone["name"]] = m
    return out


# ============================================================================= mesh health


def mesh_health(d):
    co, tri = d["co"], d["tri"]
    # Weld positions closer than 0.01 mm (the exporter keeps one control point per vertex, but a
    # generated shell can carry coincident duplicates).
    key = np.round(co / 1e-5).astype(np.int64)
    _, inv = np.unique(key, axis=0, return_inverse=True)
    t = inv.ravel()[tri]
    t = t[(t[:, 0] != t[:, 1]) & (t[:, 1] != t[:, 2]) & (t[:, 2] != t[:, 0])]
    e = np.sort(np.concatenate([t[:, [0, 1]], t[:, [1, 2]], t[:, [2, 0]]]), axis=1)
    ue, cnt = np.unique(e, axis=0, return_counts=True)
    pos = np.zeros((inv.max() + 1, 3))
    pos[inv.ravel()] = co
    open_e = ue[cnt == 1]
    open_len = float(np.linalg.norm(pos[open_e[:, 0]] - pos[open_e[:, 1]], axis=1).sum() * 1000.0)
    return {"open_edges": int((cnt == 1).sum()), "open_edge_length_mm": r(open_len, 1),
            "nonmanifold_edges": int((cnt > 2).sum()), "degenerate_tris": int(len(tri) - len(t))}


# ============================================================================= texel grid


def rasterise(d, res):
    """Triangle id and barycentrics for each texel centre of a res x res grid over the UV atlas."""
    uv = d["uv"].reshape(-1, 3, 2) * res - 0.5          # texel centres at integers
    tid = np.full((res, res), -1, dtype=np.int32)
    bary = np.zeros((res, res, 3), dtype=np.float32)
    lo = np.floor(uv.min(axis=1)).astype(int)
    hi = np.ceil(uv.max(axis=1)).astype(int)
    lo = np.clip(lo, 0, res - 1)
    hi = np.clip(hi, 0, res - 1)
    for f in range(len(uv)):
        (x0, y0), (x1, y1) = lo[f], hi[f]
        a, b, c = uv[f]
        den = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
        if abs(den) < 1e-12:
            continue
        xs, ys = np.meshgrid(np.arange(x0, x1 + 1), np.arange(y0, y1 + 1))
        w0 = ((b[1] - c[1]) * (xs - c[0]) + (c[0] - b[0]) * (ys - c[1])) / den
        w1 = ((c[1] - a[1]) * (xs - c[0]) + (a[0] - c[0]) * (ys - c[1])) / den
        w2 = 1.0 - w0 - w1
        inside = (w0 >= -1e-6) & (w1 >= -1e-6) & (w2 >= -1e-6)
        if not inside.any():
            continue
        yy, xx = ys[inside], xs[inside]
        free = tid[yy, xx] < 0
        yy, xx = yy[free], xx[free]
        tid[yy, xx] = f
        bary[yy, xx] = np.stack([w0[inside][free], w1[inside][free], w2[inside][free]], axis=1)
    return tid, bary


def block_mean(img, res):
    """Downsample a (S, S, C) map to (res, res, C) by block means (S a multiple of res), or sample."""
    s = img.shape[0]
    if s == res:
        return img
    if s % res == 0:
        k = s // res
        return img.reshape(res, k, res, k, img.shape[2]).mean(axis=(1, 3))
    idx = ((np.arange(res) + 0.5) * s / res).astype(int)
    return img[idx][:, idx]


def box_sum(a, h):
    """Sum over a (2h+1)^2 window round each texel (zero outside the grid), any trailing channels."""
    pad = np.pad(a, [(h + 1, h)] + [(h + 1, h)] + [(0, 0)] * (a.ndim - 2))
    c = pad.cumsum(0).cumsum(1)
    k = 2 * h + 1
    return c[k:, k:] - c[:-k, k:] - c[k:, :-k] + c[:-k, :-k]


def lumpiness_map(n, valid, h, pos):
    """RMS residual angle (radians) of an affine fit of the normal field to the 3D surface position
    over a (2h+1)^2 texel window; NaN where the window leaves the valid texels.

    The fit is n ~ a + B p with p the texel's position on the mesh (not its texel coordinates): a
    flat's normal is constant and a perfect cylinder's or sphere's, (p - c) / r, is exactly affine in
    p, so machined flats and rounds of any radius leave no residual and what remains is shape that is
    neither (lumps, dents, waves). Against texel coordinates a smooth 15 mm tube already left 0.4 to
    0.6 degrees (its unwrap is flat, its normal is not affine in it), on the lump band's edge.
    A small ridge keeps flat windows (no spread in depth) solvable; it changes nothing measurable."""
    v = valid.astype(np.float64)
    k = 2 * h + 1
    full = box_sum(v, h) > k * k - 0.5
    cnt = float(k * k)
    pw = pos * v[..., None]
    nw = n * v[..., None]
    mp = box_sum(pw, h) / cnt                                     # (res, res, 3)
    mn = box_sum(nw, h) / cnt
    cpp = np.empty(pos.shape[:2] + (3, 3))
    cnp = np.empty(pos.shape[:2] + (3, 3))
    for a in range(3):
        for b in range(a, 3):
            cpp[..., a, b] = box_sum(pw[..., a] * pos[..., b] * v, h) / cnt - mp[..., a] * mp[..., b]
            cpp[..., b, a] = cpp[..., a, b]
        for b in range(3):
            cnp[..., a, b] = box_sum(nw[..., a] * pos[..., b] * v, h) / cnt - mn[..., a] * mp[..., b]
    snn = box_sum((nw * n).sum(axis=2), h) / cnt - (mn * mn).sum(axis=2)
    ridge = (0.02e-3) ** 2                                        # (0.02 mm)^2
    cpp += np.eye(3) * ridge
    out = np.full(valid.shape, np.nan)
    sel = full & valid
    if sel.any():
        c, x = cpp[sel], cnp[sel]
        coef = np.linalg.solve(c, np.transpose(x, (0, 2, 1)))     # (m, 3 p, 3 n) = C^-1 X^T
        explained = np.einsum("mij,mji->m", x, coef)              # trace(X C^-1 X^T)
        out[sel] = np.sqrt(np.maximum(snn[sel] - explained, 0.0))
    return out


def seen(points, normals, position, euler):
    """The builder's view importance (weapon_from_mesh.seen) on Unity model coordinates."""
    rm = unity_rot(euler)
    cam = points @ rm.T + np.array(position)
    ncam = normals @ rm.T
    dist = np.linalg.norm(cam, axis=1) + 1e-9
    facing = np.clip(-(ncam * cam).sum(1) / dist * 2.5 + 0.6, 0.0, 1.0)
    depth = np.maximum(cam[:, 2], 1e-6)
    half_v = TAN_V
    half_h = fp_camera.half_h()
    inside = (cam[:, 2] > 0.02) & (np.abs(cam[:, 0]) / depth < half_h * 1.25) & (np.abs(cam[:, 1]) / depth < half_v * 1.15)
    return facing * np.clip(0.30 / dist, 0.0, 1.0) * inside


def texel_metrics(d, names, zmasks):
    res = RES
    t0 = time.time()
    tid, bary = rasterise(d, res)
    cov = tid >= 0
    print("  rasterised %d x %d in %.1f s, %.1f%% of the atlas covered" % (res, res, time.time() - t0, 100 * cov.mean()))
    tri, co = d["tri"], d["co"]
    f = np.where(cov, tid, 0)
    b = bary.astype(np.float64)
    corner = np.arange(len(tri) * 3).reshape(-1, 3)

    def interp(attr_corner):
        a = attr_corner[corner[f]]                       # (res, res, 3, C)
        return (a * b[..., None]).sum(axis=2)

    pos = interp(co[tri.ravel()])
    nv = interp(d["cn"])
    nv /= np.linalg.norm(nv, axis=2, keepdims=True) + 1e-12
    tg = interp(d["tg"])
    tg -= nv * (tg * nv).sum(2, keepdims=True)
    tg /= np.linalg.norm(tg, axis=2, keepdims=True) + 1e-12
    sign = interp(d["bs"][:, None])[..., 0]
    bt = np.cross(nv, tg) * np.sign(np.where(sign == 0, 1, sign))[..., None]

    size = d["size"]
    nmap_full = d["maps"]["normal"][..., :3]
    bad_full = (nmap_full[..., 2] < 0.63).astype(np.float32)[..., None]
    bad = block_mean(bad_full, res)[..., 0]
    nm = block_mean(nmap_full, res) * 2.0 - 1.0
    shade = tg * nm[..., 0:1] + bt * nm[..., 1:2] + nv * nm[..., 2:3]
    shade /= np.linalg.norm(shade, axis=2, keepdims=True) + 1e-12
    msr = block_mean(d["maps"]["ms"], res)
    metal, smooth = msr[..., 0], msr[..., 3]

    # Surface area per texel (m^2) and texel density at the map's own size (px per cm).
    p = co[tri]
    area = np.linalg.norm(np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0]), axis=1) / 2
    q = d["uv"].reshape(-1, 3, 2)
    e1, e2 = q[:, 1] - q[:, 0], q[:, 2] - q[:, 0]
    uv_area = np.abs(e1[:, 0] * e2[:, 1] - e1[:, 1] * e2[:, 0]) / 2
    tri_texels = uv_area * res * res
    w = np.where(cov, (area / np.maximum(tri_texels, 1e-12))[f], 0.0)
    dens_tri = np.sqrt(uv_area * size * size / np.maximum(area * 1e4, 1e-12))

    # Lumpiness: window half-size per texel from its own density, so the window is WINDOW_MM wide
    # whatever the region's texel density.
    dens_tex = dens_tri[f] * res / size                  # gate texels per cm at this texel
    half_tex = WINDOW_MM / 20.0 * dens_tex               # half window, gate texels
    hs = sorted(set(int(h) for h in np.unique(np.clip(np.round(half_tex[cov]), 1, 24))))
    lump = np.full((res, res), np.nan)
    for h in hs:
        sel = cov & (np.clip(np.round(half_tex), 1, 24) == h)
        if sel.any():
            lump[sel] = lumpiness_map(shade, cov, h, pos)[sel]
    lump_deg = np.degrees(lump)
    print("  lumpiness windows %s texels, %.1f s" % (hs, time.time() - t0))

    imp = np.zeros((res, res))
    rig = d["rig"]
    if rig:
        pts, nrm = pos[cov], nv[cov]
        v = seen(pts, nrm, rig["hip"], rig.get("hipRot", [0, 0, 0]))
        if "aim" in rig:
            v = np.maximum(v, seen(pts, nrm, rig["aim"], rig.get("aimRot", [0, 0, 0])))
        imp[cov] = v

    tex_names = names[f]
    fnorm = nv
    zone_tex = {k: np.where(cov, m[f], False) for k, m in zmasks.items()}
    T = TH
    lumpy_deg = T["lumpiness"]["lumpy_deg"]

    def stats(mask):
        m = mask & cov
        wm = w[m]
        if wm.sum() <= 0:
            return None
        lm = ~np.isnan(lump_deg) & m
        lv, lw = lump_deg[lm], w[lm]
        rough = 1.0 - smooth[m]
        out = {
            "area_cm2": r(wm.sum() * 1e4, 1),
            "texel_density_px_cm": r(wquant(dens_tri[f][m], wm, [0.5])[0], 1),
            "metallic_coverage": r((wm * (metal[m] > 0.5)).sum() / wm.sum(), 4),
            "rough_p50": r(wquant(rough, wm, [0.5])[0]),
            "rough_std": r(wstd(rough, wm)),
            "bake_error_area": r((wm * bad[m]).sum() / wm.sum(), 4),
            "lump_measured_share": r(lw.sum() / wm.sum()),
        }
        if lw.sum() > 0:
            p50, p75 = wquant(lv, lw, [0.5, 0.75])
            b0, b1 = T["lumpiness"]["band_deg"]
            out.update({"lump_p50_deg": r(p50, 2), "lump_p75_deg": r(p75, 2),
                        "lumpy_area": r((lw * (lv > lumpy_deg)).sum() / lw.sum(), 3),
                        "lump_band_area": r((lw * ((lv > b0) & (lv < b1))).sum() / lw.sum(), 3)})
        return out

    regions = {}
    for nm_ in sorted(set(tex_names[cov])):
        s = stats(tex_names == nm_)
        if s:
            regions[nm_] = s
    zones = {k: stats(m) for k, m in zone_tex.items()}
    seen_mask = imp > 0.5
    rough_all = 1.0 - smooth[cov]
    wc = w[cov]
    within = [v["rough_std"] for v in regions.values() if v["area_cm2"] and v["area_cm2"] > 5]
    hot = np.zeros_like(cov)
    for nm_ in set(tex_names[cov]):
        if any(h in nm_ for h in T["texel_density"]["hot_regions"]):
            hot |= tex_names == nm_
    whole = {
        "area_cm2": r(wc.sum() * 1e4, 1),
        "atlas_used": r(cov.mean(), 3),
        "metallic_coverage": r((wc * (metal[cov] > 0.5)).sum() / wc.sum(), 4),
        "rough_p5_p50_p95": [r(v) for v in wquant(rough_all, wc, [0.05, 0.5, 0.95])],
        "rough_std": r(wstd(rough_all, wc)),
        "rough_within_region_std_median": r(float(np.median(within)) if within else float("nan")),
        "smoothness_over_cap": r((wc * (smooth[cov] > 0.7)).sum() / wc.sum(), 4),
        "bake_error_area": r((wc * bad[cov]).sum() / wc.sum(), 4),
        "texel_density_px_cm_hot": r(wquant(dens_tri[f][cov & hot], w[cov & hot], [0.5])[0], 1) if (cov & hot).any() else None,
        "texel_density_px_cm_other": r(wquant(dens_tri[f][cov & ~hot], w[cov & ~hot], [0.5])[0], 1) if (cov & ~hot).any() else None,
        "texel_density_px_cm_p10_hot": r(wquant(dens_tri[f][cov & hot], w[cov & hot], [0.1])[0], 1) if (cov & hot).any() else None,
        "all": stats(cov),
        "fp_seen": stats(seen_mask) if rig else None,
    }
    occ = d["maps"].get("occ")
    ms_full = d["maps"]["ms"]
    whole["occlusion_in_ms_green"] = bool(np.abs(ms_full[::8, ::8, 1] - ms_full[::8, ::8, 0]).mean() > 0.01)
    whole["occlusion_map"] = occ is not None
    print("  texel metrics %.1f s" % (time.time() - t0))
    return whole, regions, zones, {"lump": lump_deg, "cov": cov}


# ============================================================================= sight alignment


def sight_landmarks(cfg):
    lm = {}
    for part in cfg.get("sights", []):
        t = part["type"]
        if t in ("muzzle", "box"):                           # no sight landmark
            continue
        role = part.get("role", "rear" if t in ("aperture", "ghost_ring", "drum", "notch") else "front")
        z = part.get("z1") if t == "notch" else part.get("z")
        if z is None:
            continue
        lm.setdefault(role, {"type": t, "xyz": [float(part.get("x", 0.0)), float(part["y"]), float(z)]})
    for key, role in (("rear_sight", "rear"), ("front_sight", "front")):
        p = cfg.get("landmarks", {}).get(key)
        if p and role not in lm:
            lm[role] = {"type": "landmark", "xyz": [p[0] if len(p) == 3 else 0.0, p[-2], p[-1]]}
    return lm


def sight_alignment(d):
    rig, cfg = d["rig"], d["cfg"]
    if not rig or "aim" not in rig or not (cfg or "rearSight" in rig):
        return None
    if "rearSight" in rig and "frontSight" in rig:
        # The builder's own sight points (Unity model coordinates): rear aperture centre, front tip.
        lms = {"rear": {"type": "aperture", "unity": rig["rearSight"]}, "front": {"type": "post", "unity": rig["frontSight"]}}
    else:
        lms = sight_landmarks(cfg)
    if "rear" not in lms or "front" not in lms:
        return None
    rm = unity_rot(rig.get("aimRot", [0, 0, 0]))
    posed = d["co"] @ rm.T + np.array(rig["aim"])
    bvh = BVHTree.FromPolygons([tuple(v) for v in posed], [tuple(t) for t in d["tri"]])
    cam = {k: rm @ (np.array(v["unity"]) if "unity" in v else from_measure_mm(d, *v["xyz"])) + np.array(rig["aim"])
           for k, v in lms.items()}
    split = (cam["rear"][2] + cam["front"][2]) / 2

    def ray(px, py):
        """First hit distance along the pixel's ray (pixel coordinates, top-left origin, centres at .5)."""
        x = (px - CAM_W / 2) / (CAM_H / 2) * TAN_V
        y = -(py - CAM_H / 2) / (CAM_H / 2) * TAN_V
        dvec = Vector((x, y, 1.0)).normalized()
        hit = bvh.ray_cast(Vector((0, 0, 0)), dvec, 5.0)
        return hit[3] * dvec.z if hit[0] is not None else math.inf      # depth along +z

    def kind(px, py):
        dep = ray(px, py)
        return 0 if dep == math.inf else (1 if dep < split else 2)       # 0 miss, 1 rear, 2 front

    def edge(p0, p1, inside, axis_y, fixed):
        """Bisection between p0 (inside(kind)) and p1 (not) along one axis to 0.01 px."""
        a, b = p0, p1
        for _ in range(30):
            m = (a + b) / 2
            k = kind(fixed, m) if axis_y else kind(m, fixed)
            if inside(k):
                a = m
            else:
                b = m
            if abs(b - a) < 0.005:
                break
        return (a + b) / 2

    def march(start, step, inside, axis_y, fixed, limit):
        """From start (inside) in 1 px steps to the first texel outside, then bisect: the nearest edge."""
        p = start
        for _ in range(int(limit)):
            q = p + step
            k = kind(fixed, q) if axis_y else kind(q, fixed)
            if not inside(k):
                return edge(p, q, inside, axis_y, fixed)
            p = q
        return None

    cx, cy = CAM_W / 2, CAM_H / 2
    out = {"rear_type": lms["rear"]["type"], "front_type": lms["front"]["type"]}
    # Projected landmarks (the config's numbers through the pose): a check of the pose maths itself.
    for k, c in cam.items():
        out["%s_landmark_px" % k] = [r(c[0] / c[2] / TAN_V * CAM_H / 2, 2), r(-c[1] / c[2] / TAN_V * CAM_H / 2, 2)]

    # Front tip: march up the centre column from well under the centre to the last front hit.
    span = int(tan_px(0.078))                    # search lengths are angles (tan), so any render size works
    tip = None
    prev_front = None
    for dy in range(span, -span, -1):
        py = cy + dy + 0.5
        k = kind(cx, py)
        if k == 2:
            prev_front = py
        elif prev_front is not None and k == 0:
            tip = edge(prev_front, py, lambda k: k == 2, True, cx)
            break
        elif k == 1:
            prev_front = None                   # the rear sight in front: the tip, if any, is higher up
    if tip is None:
        out["error"] = "front tip not found on the centre column (hidden or off screen)"
        return out
    out["front_tip_dy_px"] = r(tip - cy, 2)
    row = tip + 3.0                              # just under the tip: the post's width there
    if kind(cx, row) == 2:
        left = march(cx, -1.0, lambda k: k == 2, False, row, 60)
        right = march(cx, 1.0, lambda k: k == 2, False, row, 60)
        if left is not None and right is not None:
            out["front_dx_px"] = r((left + right) / 2 - cx, 2)
    # Rear reference.
    rt = lms["rear"]["type"]
    if rt in ("aperture", "ghost_ring", "drum", "landmark"):
        not_rear = lambda k: k != 1
        if kind(cx, cy) == 1:
            out["error"] = "the rear sight covers the screen centre (no hole there)"
            return out
        lim = tan_px(0.195)
        up = march(cy, -1.0, not_rear, True, cx, lim)
        dn = march(cy, 1.0, not_rear, True, cx, lim)
        lf = march(cx, -1.0, not_rear, False, cy, lim)
        rg = march(cx, 1.0, not_rear, False, cy, lim)
        if None in (up, dn, lf, rg):
            out["error"] = "no rear ring round the screen centre"
            return out
        out["rear_dx_px"] = r((lf + rg) / 2 - cx, 2)
        out["rear_dy_px"] = r((up + dn) / 2 - cy, 2)
        out["rear_hole_px"] = [r(rg - lf, 1), r(dn - up, 1)]
    elif rt == "notch":
        lim = tan_px(0.09)
        # Notch walls on a row just under the centre, then the blade's top just outside each wall.
        rowy = cy + 4.0
        lf = march(cx, -1.0, lambda k: k != 1, False, rowy, lim)
        rg = march(cx, 1.0, lambda k: k != 1, False, rowy, lim)
        if lf is None or rg is None:
            out["error"] = "no notch walls either side of the screen centre"
            return out
        tops = []
        for xw in (lf - 3.0, rg + 3.0):
            start = None
            for dy in range(int(tan_px(0.0167)), -int(tan_px(0.025)), -1):
                if kind(xw, cy + dy + 0.5) == 1:
                    start = cy + dy + 0.5
                else:
                    if start is not None:
                        tops.append(edge(start, cy + dy + 0.5, lambda k: k == 1, True, xw))
                        break
        if tops:
            out["rear_dy_px"] = r(float(np.mean(tops)) - cy, 2)
        out["rear_dx_px"] = r((lf + rg) / 2 - cx, 2)
        out["notch_px"] = r(rg - lf, 1)
    keys = [k for k in ("front_tip_dy_px", "front_dx_px", "rear_dx_px", "rear_dy_px") if out.get(k) is not None]
    out["max_error_px"] = r(max(abs(out[k]) for k in keys), 2)
    out["max_error_arcmin"] = r(math.degrees(math.atan(out["max_error_px"] / PX_PER_TAN)) * 60.0, 2)
    return out


# ============================================================================= turntable


def turntable(d, name):
    scene = bpy.context.scene
    obj = d["obj"]
    art = os.path.join(WEAPONS, name)
    mat = bpy.data.materials.new(name + "_gate")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]

    def tex(suffix, cs):
        t = nt.nodes.new("ShaderNodeTexImage")
        t.image = bpy.data.images.load(os.path.join(art, name + suffix))
        t.image.colorspace_settings.name = cs
        return t

    base = tex("_BaseColor.png", "sRGB")
    ms = tex("_MetallicSmoothness.png", "Non-Color")
    ms.image.alpha_mode = "CHANNEL_PACKED"
    nrm = tex("_Normal.png", "Non-Color")
    nmap = nt.nodes.new("ShaderNodeNormalMap")
    nt.links.new(nrm.outputs["Color"], nmap.inputs["Color"])
    nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    sep = nt.nodes.new("ShaderNodeSeparateColor")
    nt.links.new(ms.outputs["Color"], sep.inputs["Color"])
    nt.links.new(sep.outputs["Red"], bsdf.inputs["Metallic"])
    inv = nt.nodes.new("ShaderNodeMath")
    inv.operation = "SUBTRACT"
    inv.inputs[0].default_value = 1.0
    nt.links.new(ms.outputs["Alpha"], inv.inputs[1])
    nt.links.new(inv.outputs[0], bsdf.inputs["Roughness"])
    occ_path = os.path.join(art, name + "_Occlusion.png")
    mix = nt.nodes.new("ShaderNodeMixRGB")                       # occlusion on the base at half strength
    mix.blend_type = "MULTIPLY"
    mix.inputs["Fac"].default_value = 0.5
    nt.links.new(base.outputs["Color"], mix.inputs["Color1"])
    if os.path.isfile(occ_path):
        occ = tex("_Occlusion.png", "Non-Color")
        nt.links.new(occ.outputs["Color"], mix.inputs["Color2"])
    else:
        nt.links.new(sep.outputs["Green"], mix.inputs["Color2"])
    nt.links.new(mix.outputs["Color"], bsdf.inputs["Base Color"])
    obj.data.materials.clear()
    obj.data.materials.append(mat)

    # Studio rig of weapon_from_mesh's review renders: studio HDRI at 0.35, three area lights scaled
    # to the weapon's length, AgX medium high contrast at -0.7 EV. The object stays as imported
    # (Blender world: muzzle on -y, the weapon's right on -x).
    world = bpy.data.worlds.new("review")
    world.use_nodes = True
    wn, wl = world.node_tree.nodes, world.node_tree.links
    bg = wn["Background"]
    env = wn.new("ShaderNodeTexEnvironment")
    env.image = bpy.data.images.load(os.path.join(bpy.utils.system_resource("DATAFILES"), "studiolights", "world", "studio.exr"))
    wl.new(env.outputs["Color"], bg.inputs["Color"])
    bg.inputs["Strength"].default_value = 0.35
    back = wn.new("ShaderNodeBackground")
    back.inputs["Color"].default_value = (0.045, 0.046, 0.048, 1)
    lp = wn.new("ShaderNodeLightPath")
    mx_ = wn.new("ShaderNodeMixShader")
    wl.new(lp.outputs["Is Camera Ray"], mx_.inputs[0])
    wl.new(bg.outputs[0], mx_.inputs[1])
    wl.new(back.outputs[0], mx_.inputs[2])
    wl.new(mx_.outputs[0], wn["World Output"].inputs["Surface"])
    scene.world = world
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = SAMPLES
    scene.cycles.use_denoising = True
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.exposure = -0.7
    for lk in ("AgX - Medium High Contrast", "Medium High Contrast"):
        try:
            scene.view_settings.look = lk
            break
        except TypeError:
            pass

    co_b = np.array([obj.matrix_world @ v.co for v in obj.data.vertices])
    mn, mxv = co_b.min(0), co_b.max(0)
    c = Vector(((mn + mxv) / 2).tolist())
    length = float(mxv[1] - mn[1])
    k = max(length / 0.7745, 0.45)

    def look(o, loc, target):
        o.location = loc
        o.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()

    def area_light(loc, energy, size):
        ld = bpy.data.lights.new("l", "AREA")
        ld.energy, ld.size = energy, size
        lo = bpy.data.objects.new("l", ld)
        bpy.context.collection.objects.link(lo)
        look(lo, loc, c)

    # The builder's key / fill / rim, expressed for the weapon as imported here: the builder's +y
    # (forward) is -y here and its +x (mirrored, the weapon's left) is +x here.
    area_light(c + Vector((0.9 * k, 0.58 * k, 1.13 * k)), 48 * k * k, 1.4 * k)
    area_light(c + Vector((-1.0 * k, -0.32 * k, 0.53 * k)), 10 * k * k, 1.8 * k)
    area_light(c + Vector((0.1 * k, -1.12 * k, 0.63 * k)), 45 * k * k, 0.6 * k)
    cd = bpy.data.cameras.new("cam")
    cd.lens = 55
    cam = bpy.data.objects.new("cam", cd)
    bpy.context.collection.objects.link(cam)
    scene.camera = cam
    scene.render.resolution_x, scene.render.resolution_y = 960, 540
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    tiles = []
    tmp = os.path.join(OUT, "_frames")
    os.makedirs(tmp, exist_ok=True)
    dist = 1.45 * k
    for i in range(FRAMES):
        a = 2 * math.pi * i / FRAMES
        loc = c + Vector((dist * math.cos(a), dist * math.sin(a), 0.45 * k))
        look(cam, loc, c)
        path = os.path.join(tmp, "%s_%02d.png" % (name, i))
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        tiles.append(path)
    # Close look at the near-camera surfaces: from behind and above the receiver, where the player's
    # eye is, at 35 cm.
    rig = d["rig"]
    if rig and "hip" in rig:
        rear = np.array(rig.get("gripHand", [0, 0, 0]))
        target = Vector((B2U.T @ np.array([0.0, 0.035, rear[2] + 0.05])).tolist())
        look(cam, target + Vector((-0.12, 0.30, 0.16)), target)      # behind (+y here), above, from the right
        path = os.path.join(tmp, "%s_near.png" % name)
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        tiles.append(path)
    cols = 3
    rows = int(math.ceil(len(tiles) / cols))
    sheet = np.full((rows * 540, cols * 960, 4), 1.0, dtype=np.float32)
    for i, p in enumerate(tiles):
        img = bpy.data.images.load(p)
        px = np.empty(960 * 540 * 4, dtype=np.float32)
        img.pixels.foreach_get(px)
        rr, cc = divmod(i, cols)
        y0 = (rows - 1 - rr) * 540
        sheet[y0:y0 + 540, cc * 960:(cc + 1) * 960] = px.reshape(540, 960, 4)
        bpy.data.images.remove(img)
        os.remove(p)
    try:
        os.rmdir(tmp)
    except OSError:
        pass
    out = bpy.data.images.new("sheet", cols * 960, rows * 540, alpha=False)
    out.pixels.foreach_set(sheet.ravel())
    out.file_format = "JPEG"
    path = os.path.join(OUT, "%s_turntable.jpg" % name.lower())
    out.filepath_raw = path
    out.save(quality=85)
    return os.path.relpath(path, REPO)


# ============================================================================= verdict


def verdict(rep):
    T = TH
    fails, warns = [], []

    def chk(cond, msg, hard=True):
        if not cond:
            (fails if hard else warns).append(msg)

    chk(rep["lod0_tris"] <= T["lod0_tris_max"], "LOD0 %d triangles > %d" % (rep["lod0_tris"], T["lod0_tris_max"]))
    chk(rep["texture_size"] >= T["texture_size_min"], "maps %d px < %d" % (rep["texture_size"], T["texture_size_min"]))
    m = rep["mesh"]
    chk(m["open_edges"] <= T["mesh"]["open_edges_max"], "%d open edges (%.1f mm)" % (m["open_edges"], m["open_edge_length_mm"]))
    chk(m["nonmanifold_edges"] <= T["mesh"]["nonmanifold_edges_max"], "%d non-manifold edges" % m["nonmanifold_edges"])
    w = rep["whole"]
    td = T["texel_density"]
    if w["texel_density_px_cm_hot"] is not None:
        chk(w["texel_density_px_cm_hot"] >= td["hot_min"], "hot texel density %.0f px/cm < %d" % (w["texel_density_px_cm_hot"], td["hot_min"]))
    if w["texel_density_px_cm_other"] is not None:
        chk(w["texel_density_px_cm_other"] >= td["other_min"], "texel density elsewhere %.0f px/cm < %d" % (w["texel_density_px_cm_other"], td["other_min"]))
    chk(w["bake_error_area"] <= T["bake_error_area_max"], "bake error area %.2f%% > %.2f%%" % (100 * w["bake_error_area"], 100 * T["bake_error_area_max"]))
    mc = T["metallic_coverage"]
    chk(mc[0] <= w["metallic_coverage"] <= mc[1], "metallic coverage %.1f%% outside %.1f-%.1f%%" % (100 * w["metallic_coverage"], 100 * mc[0], 100 * mc[1]))
    for reg, mat in rep.get("region_finish", {}).items():
        s_ = rep["regions"].get(reg)
        if s_ and mat in T["dielectric_finishes"]:
            chk(s_["metallic_coverage"] <= T["dielectric_metallic_max"], "metal under %s %s: %.1f%% metallic" % (mat, reg, 100 * s_["metallic_coverage"]))
    rs = T["roughness"]
    chk(w["rough_std"] >= rs["std_min"], "roughness spread %.3f < %.3f" % (w["rough_std"], rs["std_min"]))
    chk(w["rough_within_region_std_median"] >= rs["within_region_std_min"],
        "roughness within a finish %.3f < %.3f (flat finishes)" % (w["rough_within_region_std_median"], rs["within_region_std_min"]))
    L = T["lumpiness"]
    for scope, s in [("all", w["all"]), ("fp_seen", w.get("fp_seen"))] + [("zone " + k, v) for k, v in rep["zones"].items()]:
        if not s or s.get("lump_p50_deg") is None:
            continue
        chk(s["lump_p50_deg"] <= L["p50_deg_max"], "lumpy: %s median residual %.2f deg > %.2f" % (scope, s["lump_p50_deg"], L["p50_deg_max"]))
        chk(s["lump_band_area"] <= L["band_area_max"], "lumpy: %s %.0f%% of the area in the lump band %s deg > %.0f%%" % (
            scope, 100 * s["lump_band_area"], L["band_deg"], 100 * L["band_area_max"]))
    sa = rep.get("sight")
    if sa is None:
        warns.append("no sight alignment check (no rig aim pose or no sights in the config)")
    elif "error" in sa:
        fails.append("sights: " + sa["error"])
    else:
        chk(sa["max_error_arcmin"] <= T["sight_max_error_arcmin"], "sight picture %.2f arcmin (%.2f px) off the screen centre > %.2f arcmin" % (sa["max_error_arcmin"], sa["max_error_px"], T["sight_max_error_arcmin"]))
    mz = rep.get("muzzle")
    if mz is None:
        fails.append("muzzle: no rig file with a muzzle socket")
    else:
        fails.extend("muzzle: " + f_ for f_ in mz["fails"])
        warns.extend("muzzle: " + w_ for w_ in mz["warnings"])
        if mz.get("self_test_missed"):
            fails.append("muzzle self-test: the check passed broken rigs (%s)" % ", ".join(mz["self_test_missed"]))
    req = T.get("occlusion_packed_required", False)          # true, or a list of weapon names
    req = req is True or (isinstance(req, list) and rep["name"] in req)
    chk(w["occlusion_in_ms_green"] or not req, "occlusion is not packed into the metallic-smoothness green channel")
    return fails, warns


# ============================================================================= muzzle framing


def posed_hands(name):
    """The posed first-person hands (grip_R, support_L) in the weapon's Unity model space, as one
    (vertices, triangles) occluder, or None (no poses for the weapon, or --no-hands)."""
    if "--no-hands" in args:
        return None
    hands_art = os.path.join(ASSET_ROOT, "Assets", "Roomfire", "Art", "Hands")
    if not os.path.isfile(os.path.join(hands_art, "FPHands.fbx")):
        hands_art = os.path.join(REPO, "Assets", "Roomfire", "Art", "Hands")
    pose_file = opt("--hand-file", os.path.join(hands_art, "HandPoses.json"))
    if not os.path.isfile(pose_file):
        return None
    poses = json.load(open(pose_file)).get("weapons", {}).get(name, {}).get("poses", {})
    if not poses:
        return None
    import hands_rig as hr
    before = set(bpy.data.objects)
    hands, _, _ = hr.load(os.path.join(hands_art, "FPHands.fbx"), os.path.join(hands_art, "FPHands.rig.json"))
    for o in [o for o in bpy.data.objects if o not in before]:
        bpy.data.objects.remove(o, do_unlink=True)
    V, F, base = [], [], 0
    for key in ("grip_R", "support_L"):
        if key not in poses:
            continue
        pz = poses[key]
        h = hands[pz["hand"]]
        D = {b: hr.quat_matrix(v["delta"]) for b, v in pz["bones"].items()}
        P = {b: np.array(v["position"]) for b, v in pz["bones"].items()}
        co = h.skin(D, P)
        V.append(co)
        F.append(np.asarray(h.faces) + base)
        base += len(co)
    return (np.concatenate(V), np.concatenate(F).astype(np.int64)) if V else None


def muzzle_framing(d, name):
    """muzzle_gate.check on LOD0 and the rig file with the posed hands, plus its mutation self-test."""
    rig = d["rig"]
    if not rig or "muzzle" not in rig:
        return None
    T = dict(TH.get("muzzle", {}))
    th = {k: v for k, v in T.items() if k in muzzle_gate.TH}
    th.update(fov=CAM_FOV, reference_aspect=fp_camera.REFERENCE_ASPECT,
              sizes=[list(fp_camera.REVIEW_SIZE), list(fp_camera.NARROW_SIZE)])
    occ = posed_hands(name)
    tri = d["tri"].astype(np.int64)
    fails, warns, rep = muzzle_gate.check(d["co"], tri, rig, th, occ)
    rep["hands"] = occ is not None
    rep["fails"], rep["warnings"] = fails, warns
    rep["self_test_missed"] = muzzle_gate.self_test_mutations(d["co"], tri, rig, th, occ)
    return rep


# ============================================================================= main

summary = {}
any_fail = False
for name in NAMES:
    t0 = time.time()
    print("[gate] %s" % name)
    d = load_weapon(name)
    d["name"] = name
    names, _ = face_regions(d)
    d["face_names"] = names
    cen = d["co"][d["tri"]].mean(axis=1)
    fn = np.cross(d["co"][d["tri"][:, 1]] - d["co"][d["tri"][:, 0]], d["co"][d["tri"][:, 2]] - d["co"][d["tri"][:, 0]])
    fn /= np.linalg.norm(fn, axis=1, keepdims=True) + 1e-12
    zm = zone_masks(d, to_measure_mm(d, cen), fn)
    rep = {"name": name, "lod0_tris": int(len(d["tri"])), "texture_size": int(d["size"]),
           "window_mm": WINDOW_MM, "grid": RES, "mesh": mesh_health(d)}
    whole, regions, zones, _ = texel_metrics(d, names, zm)
    rep["region_finish"] = {g["name"]: g["material"] for g in (d["cfg"] or {}).get("regions", [])}
    if (d["rig"] or {}).get("parts") and len(d["part_nodes"]) > 1:
        rep["region_finish"] = {p["name"]: p["finish"] for p in d["rig"]["parts"]}
    rep["whole"], rep["regions"], rep["zones"] = whole, regions, zones
    rep["sight"] = sight_alignment(d)
    rep["muzzle"] = muzzle_framing(d, name)
    if RENDER:
        rep["turntable"] = turntable(d, name)
    fails, warns = verdict(rep)
    rep["fails"], rep["warnings"], rep["pass"] = fails, warns, not fails
    rep["muzzle_pass"] = not any(f_.startswith("muzzle") for f_ in fails)
    any_fail |= (not rep["muzzle_pass"]) if MUZZLE_ONLY else bool(fails)
    with open(os.path.join(OUT, "%s_gate.json" % name.lower()), "w") as f:
        json.dump(rep, f, indent=1)
    summary[name] = rep
    print("[gate] %s %s in %.0f s (muzzle block %s): %s" % (name, "PASS" if not fails else "FAIL", time.time() - t0,
                                                             "pass" if rep["muzzle_pass"] else "FAIL", "; ".join(fails) or "ok"))
    for wmsg in warns:
        print("[gate]   warning:", wmsg)

# The summary is rebuilt from every weapon report in <out>, so separate runs add up.
summary = {}
for fn_ in sorted(os.listdir(OUT)):
    if fn_.endswith("_gate.json"):
        rep_ = json.load(open(os.path.join(OUT, fn_)))
        summary[rep_["name"]] = {k: rep_.get(k) for k in ("lod0_tris", "texture_size", "mesh", "whole", "zones", "sight", "muzzle", "pass",
                                                          "muzzle_pass", "fails")}
with open(os.path.join(OUT, "gate_summary.json"), "w") as f:
    json.dump(summary, f, indent=1)
sys.exit(1 if any_fail else 0)

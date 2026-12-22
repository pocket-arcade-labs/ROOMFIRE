"""
Mask bakes for the art pipeline v2 texture composer (tools/art/texture/compose.py): everything the
composer needs to know about a weapon's surface, per texel of its UV layout, so wear, carbon, oil,
dust and handling marks go where they physically would (plan B1, weapon-art.md "Proposed pipeline"
steps 3 and 4).

    <blender python> -I tools/art/blender/bake_masks.py <config.json> --out <dir> [--mode iter|final]
        [--size N] [--skip contact,edges,curvature,projection] [--keep-blend]

<blender python> is a Python that imports bpy: Blender as a Python module (the bpy wheel for the
Blender version the builders use), not the system python3 and not `blender -b -P` (this script reads
its own argv). --help prints this text without bpy.

--mode iter (the default) bakes at 1024 with few samples, for looking and tuning (about a minute);
--mode final bakes at 4096 with the final sample counts, run once. --size overrides either.

Config (JSON; paths relative to the repository root, three levels above this file; $VARS expand):
  {
    "name": "CorvinAR7",
    "low":  {"path": "...fbx" | "...blend", "objects": "<LOD0 root name>" | "<suffix>",
             "to_model": [[3x3]], "offset_mm": [x, y, z]},
    "high": {"path": "...blend", "objects": "<suffix>", "to_low": "none" | "mirror_y",
             "floater_offset_mm": 0.05} | null,
    "rig": "Assets/.../<Name>.rig.json",           # node name -> part name (parts[].node / .name)
    "parts": {"<object name>": "<part>"},          # extra or overriding object -> part names
    "finishes": "tools/art/texture/finishes.json", # part -> finish: finishes.weapons[<name>].parts, read by
                                                   # finish_map.py (a part with no finish stops the bake)
    "finish_override": {"<part>": "<finish>"},     # optional
    "hands": {"poses": "Assets/Roomfire/Art/Hands/HandPoses.json",
              "fbx": "Assets/Roomfire/Art/Hands/FPHands.fbx", "rig": "Assets/Roomfire/Art/Hands/FPHands.rig.json",
              "weights": {"grip_R": 1.0, "support_L": 1.0, "reload_magazine_L": 0.5}, "near_mm": 1.5, "far_mm": 7.0},
    "bake": {"cage_mm": 0.6, "max_ray_mm": 6.0, "ao_mm": [1.5, 6.0, 25.0], "thickness_mm": 10.0,
             "edge_deg": 20.0, "edge_sharp_deg": 45.0, "edge_r_max_mm": 2.0, "edge_max_mm": 8.0,
             "curv_mid_mm": 0.6}
  }
"low" are the meshes the game ships (their UVs are the layout); "high" the detailed meshes the
normal map and the fine occlusion come from, paired with the lows by part name (object property
"part", else the "parts"/rig mapping, else the object name). Without a high the lows bake against
themselves (flat normal map, occlusion and thickness from the low).

Floaters: a high object with the custom property "floater" (true) or a name ending in "_floater" (before
"_high") is a detail laid on its part's surface (a screw head, a raised marking, a weld bead modelled
apart). It is pushed out along its normals by floater_offset_mm (default 0.05 mm) for the bake so the
cage ray meets it before the coplanar surface under it: the nearest hit wins, so the floater's detail
lands in the normal map and the surface beneath never shows through. It belongs to its part.

Frames. The bake runs in the frame the files load in (the "bake frame", Blender metres; an FBX in
Blender's import axes), so the tangent-space normal map comes out in the convention the builders
already ship. Model-frame outputs (position, model normal, and the hand poses on the way in) use
to_model: model = to_model @ bake + offset, the weapon's Unity model space (x right, y up, z forward,
metres; the origin on the trigger blade, as HandPoses.json and the rig files use). For an FBX import
to_model is [[-1,0,0],[0,0,1],[0,-1,0]] (Unity = BM b, DECISIONS 43); for a builder's working frame
(y forward, z up, -x right) it is [[-1,0,0],[0,0,1],[0,1,0]]. "to_low": "mirror_y" brings a builder
high (working frame) into an imported FBX low's frame (y negated, normals flipped).

Outputs in --out (PNG, rows top to bottom, v = 1 at the top; 16-bit where the value needs it):
  coverage.png      L8    255 on every texel a low triangle covers (the texel centre is inside)
  part_id.png       L8    index into masks.json "parts" (0 = no surface)
  finish_id.png     L8    index into masks.json "finishes" (0 = no surface)
  island_id.png     L16   UV island (1-based, unique over the asset) for island-aware filtering
  normal_ts.png     RGB16 tangent-space normal from the high (OpenGL, +y up; MikkTSpace as Unity)
  normal_os.png     RGB16 shading normal in the model frame (x right, y up, z forward), n * 0.5 + 0.5
  position.png      RGB16 model-frame position, (p - bbox_min) / (bbox_max - bbox_min), bbox in mm
  texel_mm.png      L16   surface size of one texel in mm, value * texel_mm_max
  ao.png            RGB16 ambient occlusion at the three ao_mm radii (1 = open): R fine (each part's
                          high on its own), G mid and B wide (the assembled lows, parts shade each other)
  thickness.png     L16   1 - inside occlusion at thickness_mm: 0 thin walls and edges, 1 thick
  curvature.png     RG16  mean curvature (1/mm, outward normals: convex > 0) at one texel (R) and at
                          curv_mid_mm (G), stored 0.5 + H / (2 * curv_max)
  edge_dist.png     RG16  distance (mm) to the nearest convex (R) and concave (G) feature edge of the
                          high, value * edge_max_mm. A feature edge bends by edge_sharp_deg or more,
                          or by edge_deg or more over faces so narrow that the bend is tighter than
                          edge_r_max_mm (a bevel's or fillet's segments count, the 30 degree facets of a
                          coarse cylinder do not). An edge counts for a texel only if one of its two
                          faces looks within 60 degrees of the texel's normal (of its edge_candidates
                          nearest edge samples, edge_spacing_mm apart; the distance is to the exact
                          segment): the far side of a thin wall is not this surface's edge
  contact.png       RGBA16 hand contact from HandPoses.json: R the trigger hand (grip_R), G the
                          support hand (support_L), B the reload poses (max), A all of them weighted
  bake_error.png    RGB8  texels counted as bake errors: R ray missed the high, G hit another part's
                          high, B normal tilted past 75 degrees (broken projection)
  projection.png    RG16  where each texel's cage ray met the high, against the low's own surface: R the
                          lateral offset (along the low face, mm), G the hit distance (along its
                          normal, mm), value / proj_max_mm; a skewed projection (smoothed cage normals
                          at a hard edge, a neighbour's feature) moves the hit sideways
  masks.json        size, frames, parts and finishes tables, value ranges, the bake error, timings

Bake error: the share of the lows' surface (texels weighted by the surface area they cover) where
the projection failed: the cage ray met no high, met another part's high, or produced a normal
tilted more than 75 degrees from the low's (blue under 0.63 encoded, the old gate's limit). Plan B1
asks for under 1 %. The bake explodes the parts (each pair 0.6 m from the next) so a ray can only meet
its own part's high. Projection (round 1 review M7: the error share alone is blind to a projection
that lands somewhere plausible but wrong): the high's position is baked too, and per UV island the
share of the surface whose hit lies more than lateral_max_mm (0.5) sideways along the low face, and
the 99th percentile hit distance, go to masks.json "projection" with the worst islands' UV boxes.

Hand contact: FPHands is skinned in numpy (hands_rig.py, the game's linear blend) into every pose the
weapon has in HandPoses.json (read only), in the weapon's model space; each texel's distance to the
posed hand surface (BVH nearest point) gives contact 1 at near_mm or closer, 0 from far_mm, only where
the hand is on the outside of the surface (a hand behind a thin wall does not count). Poses that
follow a part (the magazine, the charging handle) are solved against the part at rest, so they apply
as they are.
"""
import functools
import json
import math
import os
import sys
import time

if __name__ == "__main__" and ("--help" in sys.argv[1:] or "-h" in sys.argv[1:] or len(sys.argv) < 2):
    print(__doc__)
    sys.exit(0 if len(sys.argv) >= 2 else 2)

import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree

print = functools.partial(print, flush=True)
T0 = time.time()
HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(REPO, "tools", "art", "texture"))
import finish_map  # noqa: E402
import pngio  # noqa: E402

ARGS = sys.argv[1:]


def opt(flag, default):
    return ARGS[ARGS.index(flag) + 1] if flag in ARGS else default


CFG_PATH = os.path.abspath(ARGS[0])
CFG = json.load(open(CFG_PATH))
MODE = opt("--mode", "iter")
assert MODE in ("iter", "final"), "--mode is iter or final"
SIZE = int(opt("--size", 1024 if MODE == "iter" else 4096))
OUT = os.path.abspath(opt("--out", os.path.join(os.getcwd(), "masks_" + CFG["name"])))
SKIP = set(s for s in opt("--skip", "").split(",") if s)
NAME = CFG["name"]
BK = dict(cage_mm=0.6, max_ray_mm=6.0, ao_mm=[1.5, 6.0, 25.0], thickness_mm=10.0, edge_deg=20.0, edge_sharp_deg=45.0, edge_r_max_mm=2.0,
          edge_max_mm=8.0, curv_mid_mm=0.6, curv_max=2.0, edge_spacing_mm=1.0, edge_candidates=16,
          lateral_max_mm=0.5, proj_max_mm=4.0, island_flag_share=0.05, thickness_smooth_mm=0.5)
BK.update(CFG.get("bake", {}))
# Rays per texel: Cycles samples x the AO node's own samples.
SAMPLES = {"iter": dict(cycles=1, ao=16), "final": dict(cycles=4, ao=32)}[MODE]
TIMES = {}
os.makedirs(OUT, exist_ok=True)


def log(*a):
    print("[bake_masks %s]" % NAME, "%6.1fs" % (time.time() - T0), *a)


def rp(p):
    """A config path: environment variables expanded ($VAR, ${VAR}), then relative to the repository."""
    p = os.path.expanduser(os.path.expandvars(p))
    return p if os.path.isabs(p) else os.path.join(REPO, p)


class Timer:
    def __init__(self, key):
        self.key = key

    def __enter__(self):
        self.t = time.time()

    def __exit__(self, *exc):
        TIMES[self.key] = round(TIMES.get(self.key, 0.0) + time.time() - self.t, 2)


# ============================================================================= scene and sources

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.use_denoising = False
scene.render.bake.target = "IMAGE_TEXTURES"
COLL = scene.collection


_LOADED = {}


def load_objects(src):
    """Mesh objects of a source (FBX import or appended from a .blend), filtered by src["objects"]
    (a root object's name: it and its mesh children; else a name suffix such as "_low"). A file that
    holds both the lows and the highs is loaded once."""
    path = rp(src["path"])
    if path not in _LOADED:
        before = set(bpy.data.objects)
        if path.lower().endswith(".fbx"):
            bpy.ops.import_scene.fbx(filepath=path)
            new = [o for o in bpy.data.objects if o not in before]
        else:
            with bpy.data.libraries.load(path, link=False) as (src_data, dst):
                dst.objects = list(src_data.objects)
            new = [o for o in dst.objects if o is not None]
            for o in new:
                COLL.objects.link(o)
        _LOADED[path] = new
    new = _LOADED[path]
    sel = src.get("objects")
    meshes = [o for o in new if o.type == "MESH"]
    if sel:
        base = lambda o: o.name.rsplit(".", 1)[0] if o.name.rsplit(".", 1)[-1].isdigit() else o.name
        root = next((o for o in new if base(o) == sel), None)
        if root is not None:          # a root (mesh or empty) and its mesh children (a weapon built in parts)
            keep = ([root] if root.type == "MESH" else []) + [c for c in root.children_recursive if c.type == "MESH"]
        else:                         # a name suffix ("_low", "_high"), ignoring Blender's ".001" copies
            keep = [o for o in meshes if base(o).endswith(sel)]
    else:
        keep = meshes
    for o in keep:
        o.hide_render = False
    bpy.context.view_layer.update()
    return keep


def part_names():
    m = {}
    rig = CFG.get("rig")
    if rig:
        for p in json.load(open(rp(rig))).get("parts", []):
            m[p["node"]] = p["name"]
    m.update(CFG.get("parts", {}))
    return m


NAMES = part_names()


def part_of(o):
    if "part" in o.keys():
        return str(o["part"])
    base = o.name.split(".")[0]
    for suffix in ("_low", "_high"):
        if base.endswith(suffix):
            base = base[: -len(suffix)]
    return NAMES.get(o.name.split(".")[0], NAMES.get(base, base))


def finish_table(parts):
    """part -> finish id by finish_map.resolve (the composer's and the gate's reading of
    finishes.json weapons[<name>].parts: lists, side pairs, globs, the weapon's default)."""
    fin = finish_map.load(rp(CFG.get("finishes", "tools/art/texture/finishes.json")))
    res = finish_map.resolve(fin, NAME, parts, CFG.get("finish_override"))
    return res, sorted(fin["finishes"].keys())


def is_floater(o):
    base = o.name.rsplit(".", 1)[0] if o.name.rsplit(".", 1)[-1].isdigit() else o.name
    return bool(o.get("floater")) or base.endswith("_floater") or base.endswith("_floater_high")


with Timer("load"):
    LOWS = load_objects(CFG["low"])
    LOW_PART = {o: part_of(o) for o in LOWS}
    HIGHS = []
    FLOATERS = []
    if CFG.get("high"):
        HIGHS = load_objects(CFG["high"])
        mode = CFG["high"].get("to_low", "none")
        for h in HIGHS:
            h.data = h.data.copy()
            if mode == "mirror_y":
                h.data.transform(h.matrix_world)
                h.matrix_world = Matrix.Identity(4)
                h.data.transform(Matrix.Scale(-1.0, 4, (0, 1, 0)))
                h.data.flip_normals()
                h.data.update()
        # floaters: pushed out along their vertex normals (world size) so the nearest hit is theirs
        f_off = CFG["high"].get("floater_offset_mm", 0.05) / 1000.0
        for h in HIGHS:
            if not is_floater(h):
                continue
            me = h.data
            sc = max(h.matrix_world.to_scale())
            co = np.empty(len(me.vertices) * 3)
            me.vertices.foreach_get("co", co)
            vn = np.empty(len(me.vertices) * 3)
            me.vertices.foreach_get("normal", vn)
            me.vertices.foreach_set("co", co + vn * (f_off / max(sc, 1e-9)))
            me.update()
            FLOATERS.append(h.name)
    HIGH_OF = {}
    for h in HIGHS:
        HIGH_OF.setdefault(part_of(h), []).append(h)
    for o in LOWS:
        o.data = o.data.copy()             # never touch a linked or shared datablock
    missing = [LOW_PART[o] for o in LOWS if HIGHS and LOW_PART[o] not in HIGH_OF]
    assert not missing, "no high for parts %s" % missing
    PARTS = []
    for o in LOWS:
        if LOW_PART[o] not in PARTS:
            PARTS.append(LOW_PART[o])
    FIN_RES, FIN_ALL = finish_table(PARTS)
    if FIN_RES["unassigned"]:
        sys.exit("bake_masks: parts with no finish in finishes.json weapons.%s.parts: %s" % (NAME, ", ".join(FIN_RES["unassigned"])))
    FIN_OF = FIN_RES["finish"]
    if FIN_RES["via_default"]:
        log("parts on the weapon's default finish only: %s" % ", ".join(FIN_RES["via_default"]))
    FINISHES = sorted(set(FIN_OF[p] for p in PARTS))
    to_model = np.array(CFG["low"].get("to_model", np.eye(3).tolist()), float)
    offset_m = np.array(CFG["low"].get("offset_mm", [0, 0, 0]), float) / 1000.0
    assert abs(abs(np.linalg.det(to_model)) - 1) < 1e-6, "to_model must be a rotation or a reflection"
    log("lows %d (%s), highs %d (floaters %d), size %d, mode %s" % (len(LOWS), ", ".join(PARTS), len(HIGHS),
                                                                     len(FLOATERS), SIZE, MODE))

# ============================================================================= UV raster (numpy)


def mesh_arrays(o):
    """World-space (bake frame) triangles of an object's evaluated mesh: corners, UVs, smooth normals."""
    dg = bpy.context.evaluated_depsgraph_get()
    ev = o.evaluated_get(dg)
    me = ev.to_mesh()
    me.calc_loop_triangles()
    nt = len(me.loop_triangles)
    loops = np.empty(nt * 3, np.int64)
    me.loop_triangles.foreach_get("loops", loops)
    verts = np.empty(nt * 3, np.int64)
    me.loop_triangles.foreach_get("vertices", verts)
    co = np.empty(len(me.vertices) * 3)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    uv = np.empty(len(me.loops) * 2)
    me.uv_layers.active.data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 2)
    mw = np.array(o.matrix_world)
    wco = co @ mw[:3, :3].T + mw[:3, 3]
    out = dict(p=wco[verts].reshape(-1, 3, 3), uv=uv[loops].reshape(-1, 3, 2), vert=verts.reshape(-1, 3))
    ev.to_mesh_clear()
    return out


def islands(uv, vert):
    """UV islands of one object's triangles: union-find over (vertex, uv) corners."""
    key = np.concatenate([vert.reshape(-1, 1), np.round(uv.reshape(-1, 2) * 2 ** 20).astype(np.int64)], 1)
    _, inv = np.unique(key, axis=0, return_inverse=True)
    inv = inv.reshape(-1, 3)
    parent = np.arange(inv.max() + 1)

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    for a, b, c in inv:
        ra, rb, rc = find(a), find(b), find(c)
        parent[rb] = ra
        parent[find(rc)] = ra
    roots = np.array([find(i) for i in range(len(parent))])
    _, lab = np.unique(roots[inv[:, 0]], return_inverse=True)
    return lab


def rasterise(size):
    """Per texel (rows bottom-up as Blender stores images): triangle index, barycentrics. Plus the
    per-triangle tables: corners (bake frame, m), part index, island, UV->surface Jacobian (m / texel)."""
    P, UV, PART, ISL = [], [], [], []
    isl_base = 0
    for o in LOWS:
        a = mesh_arrays(o)
        lab = islands(a["uv"], a["vert"])
        P.append(a["p"])
        UV.append(a["uv"])
        PART.append(np.full(len(lab), PARTS.index(LOW_PART[o]) + 1))
        ISL.append(lab + isl_base + 1)
        isl_base += lab.max() + 1
    P, UV, PART, ISL = (np.concatenate(x) for x in (P, UV, PART, ISL))
    tri = np.full((size, size), -1, np.int32)
    bary = np.zeros((size, size, 3), np.float32)
    px = UV * size                                           # texel centres at i + 0.5
    for t in range(len(px)):
        (x0, y0), (x1, y1), (x2, y2) = px[t]
        d = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2)
        if abs(d) < 1e-12:
            continue
        cx0 = max(int(math.floor(min(x0, x1, x2) - 0.5)), 0)
        cx1 = min(int(math.ceil(max(x0, x1, x2) - 0.5)), size - 1)
        cy0 = max(int(math.floor(min(y0, y1, y2) - 0.5)), 0)
        cy1 = min(int(math.ceil(max(y0, y1, y2) - 0.5)), size - 1)
        if cx1 < cx0 or cy1 < cy0:
            continue
        xs = np.arange(cx0, cx1 + 1) + 0.5
        ys = np.arange(cy0, cy1 + 1) + 0.5
        gx, gy = np.meshgrid(xs, ys)
        l0 = ((y1 - y2) * (gx - x2) + (x2 - x1) * (gy - y2)) / d
        l1 = ((y2 - y0) * (gx - x2) + (x0 - x2) * (gy - y2)) / d
        l2 = 1.0 - l0 - l1
        inside = (l0 >= -1e-6) & (l1 >= -1e-6) & (l2 >= -1e-6)
        if not inside.any():
            continue
        iy, ix = np.nonzero(inside)
        iy += cy0
        ix += cx0
        free = tri[iy, ix] < 0          # the first triangle keeps a texel (as gate v2's raster): overlaps
        iy, ix = iy[free], ix[free]     # resolve the same way in the bake and the gate
        sel = (iy - cy0, ix - cx0)
        tri[iy, ix] = t
        bary[iy, ix, 0] = l0[sel]
        bary[iy, ix, 1] = l1[sel]
        bary[iy, ix, 2] = l2[sel]
    # Jacobian of the surface over texels (bake-frame metres per texel along +u and +v).
    e1, e2 = P[:, 1] - P[:, 0], P[:, 2] - P[:, 0]
    d1, d2 = px[:, 1] - px[:, 0], px[:, 2] - px[:, 0]
    det = d1[:, 0] * d2[:, 1] - d1[:, 1] * d2[:, 0]
    det = np.where(np.abs(det) < 1e-12, 1e-12, det)
    pu = (e1 * d2[:, 1:2] - e2 * d1[:, 1:2]) / det[:, None]
    pv = (e2 * d1[:, 0:1] - e1 * d2[:, 0:1]) / det[:, None]
    fn = np.cross(e1, e2)
    fn /= np.maximum(np.linalg.norm(fn, axis=1, keepdims=True), 1e-18)
    return dict(tri=tri, bary=bary, P=P, part=PART, isl=ISL, pu=pu, pv=pv, fn=fn)


with Timer("raster"):
    R = rasterise(SIZE)
    COV = R["tri"] >= 0
    T = np.where(COV, R["tri"], 0)
    POS_B = np.einsum("hwk,hwkc->hwc", R["bary"], R["P"][T].astype(np.float32))   # bake frame, m
    POS_B[~COV] = 0
    PART_ID = np.where(COV, R["part"][T], 0).astype(np.uint8)
    ISL_ID = np.where(COV, R["isl"][T], 0).astype(np.int32)
    TEXEL_MM = np.where(COV, np.sqrt(np.linalg.norm(np.cross(R["pu"], R["pv"]), axis=1))[T] * 1000.0, 0).astype(np.float32)
    log("raster: %d triangles, %.1f%% of the UV square covered, %d islands" %
        (len(R["P"]), 100 * COV.mean(), ISL_ID.max()))

# ============================================================================= Cycles bakes


def new_image(name, fill=(0, 0, 0, 1)):
    img = bpy.data.images.new(name, SIZE, SIZE, alpha=True, float_buffer=True)
    img.colorspace_settings.name = "Non-Color"
    img.generated_color = fill
    return img


def read_image(img, channels=3):
    a = np.empty(SIZE * SIZE * 4, np.float32)
    img.pixels.foreach_get(a)
    a = a.reshape(SIZE, SIZE, 4)[:, :, :channels].copy()
    bpy.data.images.remove(img)
    return a


def dup_joined(objs, name, offsets=None):
    copies = []
    for i, o in enumerate(objs):
        d = o.copy()
        d.data = o.data.copy()
        d.hide_render = False
        d.parent = None
        d.matrix_world = o.matrix_world.copy()
        COLL.objects.link(d)
        if offsets is not None:
            d.matrix_world = Matrix.Translation(offsets[i]) @ d.matrix_world
        copies.append(d)
    bpy.ops.object.select_all(action="DESELECT")
    for d in copies:
        d.select_set(True)
    bpy.context.view_layer.objects.active = copies[0]
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    if len(copies) > 1:
        bpy.ops.object.join()
    j = bpy.context.view_layer.objects.active
    j.name = name
    return j


def target_material(img):
    m = bpy.data.materials.new("bake_target_" + img.name)
    m.use_nodes = True
    node = m.node_tree.nodes.new("ShaderNodeTexImage")
    node.image = img
    m.node_tree.nodes.active = node
    return m


def set_target(obj, img):
    obj.data.materials.clear()
    obj.data.materials.append(target_material(img))


def emission_material(name, build):
    """A material whose surface is an emission of build(nodes, links) -> colour socket."""
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    em = nt.nodes.new("ShaderNodeEmission")
    em.inputs["Strength"].default_value = 1.0
    nt.links.new(build(nt.nodes, nt.links), em.inputs["Color"])
    nt.links.new(em.outputs[0], out.inputs["Surface"])
    return m


def ao_node(nodes, dist_mm, inside=False, local=False):
    a = nodes.new("ShaderNodeAmbientOcclusion")
    a.inputs["Distance"].default_value = dist_mm / 1000.0
    a.samples = SAMPLES["ao"]
    a.inside = inside
    a.only_local = local
    return a.outputs["AO"]


def combine(nodes, links, r, g, b):
    c = nodes.new("ShaderNodeCombineColor")
    for sock, v in zip(c.inputs, (r, g, b)):
        if isinstance(v, (int, float)):
            sock.default_value = v
        else:
            links.new(v, sock)
    return c.outputs[0]


def obj_attr(nodes, name):
    a = nodes.new("ShaderNodeAttribute")
    a.attribute_type = "OBJECT"
    a.attribute_name = name
    return a.outputs["Fac"]


def assign(objs, mat):
    for o in objs:
        o.data.materials.clear()
        o.data.materials.append(mat)


def bake(kind, active, selected, img, samples=1, **kw):
    """One Cycles bake into img: from the selected objects onto active (selected to active), or of
    active's own materials when selected is empty (the image node goes into each of them)."""
    if selected:
        set_target(active, img)
    else:
        for m in active.data.materials:
            node = m.node_tree.nodes.new("ShaderNodeTexImage")
            node.image = img
            m.node_tree.nodes.active = node
    bpy.ops.object.select_all(action="DESELECT")
    for o in selected:
        o.hide_render = False
        o.select_set(True)
    active.hide_render = False
    active.select_set(True)
    bpy.context.view_layer.objects.active = active
    b = scene.render.bake
    b.use_selected_to_active = bool(selected)
    b.cage_extrusion = BK["cage_mm"] / 1000.0
    b.max_ray_distance = BK["max_ray_mm"] / 1000.0
    b.margin = 2
    b.margin_type = "EXTEND"
    b.use_clear = True
    scene.cycles.samples = samples
    t = time.time()
    bpy.ops.object.bake(type=kind, **kw)
    log("baked %-7s %-12s %5.1fs" % (kind, img.name, time.time() - t))


with Timer("cycles"):
    for o in bpy.data.objects:
        o.hide_render = True
    for i, o in enumerate(LOWS):
        o["bake_id"] = float(PARTS.index(LOW_PART[o]) + 1)
    # --- per part: the lows exploded, each with its highs (or itself)
    offs = [Vector((0.6 * (i + 1), 0.0, 0.0)) for i in range(len(LOWS))]
    exploded = dup_joined(LOWS, "bake_low", offs)
    srcs = []
    if HIGHS:
        for o, d in zip(LOWS, offs):
            for h in HIGH_OF[LOW_PART[o]]:
                if h.get("_moved"):
                    continue
                h.matrix_world = Matrix.Translation(d) @ h.matrix_world
                h["_moved"] = True
                h["bake_id"] = o["bake_id"]
                srcs.append(h)
    ids_mat = emission_material("bake_ids", lambda n, l: combine(
        n, l, obj_attr(n, "bake_id"), 1.0, ao_node(n, BK["ao_mm"][0], local=True)))
    thick_mat = emission_material("bake_thick", lambda n, l: combine(
        n, l, ao_node(n, BK["thickness_mm"], inside=True, local=True), 0.0, 0.0))
    if HIGHS:
        assign(srcs, ids_mat)
        img = new_image("ids")
        bake("EMIT", exploded, srcs, img, SAMPLES["cycles"])
        IDS = read_image(img)
        assign(srcs, thick_mat)
        img = new_image("thick")
        bake("EMIT", exploded, srcs, img, SAMPLES["cycles"])
        THICK = read_image(img, 1)[:, :, 0]
        img = new_image("nts")
        bake("NORMAL", exploded, srcs, img, 1, normal_space="TANGENT")
        NTS = read_image(img)
        img = new_image("nos")
        bake("NORMAL", exploded, srcs, img, 1, normal_space="OBJECT")
        NOS = read_image(img)
        HITP = None
        if "projection" not in SKIP:
            # where each cage ray met the high: its world position, (p + 20 m) / 40 m to stay positive
            def pos_build(n, l):
                g = n.new("ShaderNodeNewGeometry")
                add = n.new("ShaderNodeVectorMath")
                add.operation = "MULTIPLY_ADD"
                add.inputs[1].default_value = (1 / 40.0, 1 / 40.0, 1 / 40.0)
                add.inputs[2].default_value = (0.5, 0.5, 0.5)
                l.new(g.outputs["Position"], add.inputs[0])
                return add.outputs[0]
            assign(srcs, emission_material("bake_pos", pos_build))
            img = new_image("hitpos")
            bake("EMIT", exploded, srcs, img, 1)
            HITP = (read_image(img) - 0.5) * 40.0
            # back to the parts' places: each part's highs moved with its first low
            first_off = {}
            for o, d in zip(LOWS, offs):
                first_off.setdefault(PARTS.index(LOW_PART[o]) + 1, np.array(d))
            sub = np.zeros((len(PARTS) + 1, 3))
            for k_, v_ in first_off.items():
                sub[k_] = v_
            HITP -= sub[PART_ID]
        for o, d in zip(LOWS, offs):                         # the highs back where they belong
            for h in HIGH_OF[LOW_PART[o]]:
                if h.get("_moved"):
                    h.matrix_world = Matrix.Translation(-d) @ h.matrix_world
                    h["_moved"] = False
        bpy.context.view_layer.update()
    else:
        # Without a high the lows bake against themselves: the attribute lives on the exploded copy's
        # faces, so the ids come from the raster instead.
        lowself = exploded
        assign([lowself], emission_material("bake_self", lambda n, l: combine(
            n, l, ao_node(n, BK["ao_mm"][0], local=True), ao_node(n, BK["thickness_mm"], inside=True, local=True), 0.0)))
        img = new_image("self")
        bake("EMIT", lowself, [], img, SAMPLES["cycles"])
        a = read_image(img)
        IDS = np.stack([PART_ID.astype(np.float32), COV.astype(np.float32), a[:, :, 0]], -1)
        THICK = a[:, :, 1]
        img = new_image("nos")
        plain = bpy.data.materials.new("plain")
        plain.use_nodes = True
        assign([lowself], plain)
        bake("NORMAL", lowself, [], img, 1, normal_space="OBJECT")
        NOS = read_image(img)
        NTS = np.zeros_like(NOS)
        NTS[:] = (0.5, 0.5, 1.0)
        HITP = None
    bpy.data.objects.remove(exploded, do_unlink=True)
    for h in srcs:
        h.hide_render = True
    # --- assembled lows: parts shade each other
    assembled = dup_joined(LOWS, "bake_assembled")
    assign([assembled], emission_material("bake_ao", lambda n, l: combine(
        n, l, ao_node(n, BK["ao_mm"][1]), ao_node(n, BK["ao_mm"][2]), 0.0)))
    img = new_image("ao_asm", (1, 1, 1, 1))
    bake("EMIT", assembled, [], img, SAMPLES["cycles"])
    AOA = read_image(img)
    bpy.data.objects.remove(assembled, do_unlink=True)

# ============================================================================= derived masks (numpy)

with Timer("derived"):
    # normals: tangent space as baked; object (bake frame) -> model frame
    NTS = NTS * 2.0 - 1.0
    nb = NOS * 2.0 - 1.0
    nb /= np.maximum(np.linalg.norm(nb, axis=2, keepdims=True), 1e-6)
    NOS_B = nb                                                   # bake frame
    NOS_M = (nb.reshape(-1, 3) @ to_model.T).reshape(nb.shape).astype(np.float32)
    POS_M = ((POS_B.reshape(-1, 3) @ to_model.T + offset_m) * 1000.0).reshape(POS_B.shape).astype(np.float32)
    POS_M[~COV] = 0
    hit_id = np.rint(IDS[:, :, 0]).astype(np.int32)
    hit = IDS[:, :, 1] > 0.5
    AO_FINE = np.clip(IDS[:, :, 2], 0, 1)
    # bake error
    miss = COV & ~hit
    wrong = COV & hit & (hit_id != PART_ID)
    broken = COV & hit & (NTS[:, :, 2] < 0.26)
    bad = miss | wrong | broken
    # a ray that found no high, or the wrong wall, says nothing about the surface: open and thick there, as the
    # low's own flat normal is used. Zeros painted black patches (the corner of Bastion12's forend).
    AO_FINE[bad] = 1.0
    THICK = np.where(bad, 1.0, THICK)
    area = TEXEL_MM ** 2
    tot_area = float(area[COV].sum())
    BAKE_ERR = {
        "area_pct": round(100.0 * float(area[bad].sum()) / tot_area, 4),
        "texel_pct": round(100.0 * float(bad.sum()) / max(int(COV.sum()), 1), 4),
        "miss_area_pct": round(100.0 * float(area[miss].sum()) / tot_area, 4),
        "wrong_part_area_pct": round(100.0 * float(area[wrong].sum()) / tot_area, 4),
        "broken_normal_area_pct": round(100.0 * float(area[broken].sum()) / tot_area, 4),
        "by_part_area_pct": {p: round(100.0 * float(area[bad & (PART_ID == i + 1)].sum()) /
                                      max(float(area[PART_ID == i + 1].sum()), 1e-9), 3)
                             for i, p in enumerate(PARTS)},
        "definition": "share of the lows' surface (texel area weighted) where the cage ray met no high, "
                      "met another part's high, or gave a normal tilted past 75 degrees",
        "limit_pct": 1.0,
    }
    log("bake error %.3f%% of the surface (miss %.3f, wrong part %.3f, broken normal %.3f)" %
        (BAKE_ERR["area_pct"], BAKE_ERR["miss_area_pct"], BAKE_ERR["wrong_part_area_pct"], BAKE_ERR["broken_normal_area_pct"]))
    # projection: the hit against the low's own face (its flat normal), lateral and along
    LAT = np.zeros((SIZE, SIZE), np.float32)
    HDIST = np.zeros((SIZE, SIZE), np.float32)
    PROJ = None
    if HITP is not None:
        ok = COV & hit & (hit_id == PART_ID)
        fnt = R["fn"][T]
        dsp = (HITP - POS_B) * 1000.0                            # mm, bake frame
        along = (dsp * fnt).sum(-1)
        lat = np.linalg.norm(dsp - along[..., None] * fnt, axis=-1)
        LAT[ok], HDIST[ok] = lat[ok], along[ok]
        sk = ok & (LAT > BK["lateral_max_mm"])
        isl_area = np.bincount(ISL_ID[COV], weights=area[COV], minlength=ISL_ID.max() + 1)
        isl_skew = np.bincount(ISL_ID[sk], weights=area[sk], minlength=ISL_ID.max() + 1)
        share = isl_skew / np.maximum(isl_area, 1e-9)
        rows = []
        flip = SIZE - 1                                          # Blender rows (v up) -> image rows
        for k_ in np.argsort(-isl_skew)[:40]:
            if share[k_] < BK["island_flag_share"] or isl_area[k_] < 25.0:     # 0.25 cm2 and up
                continue
            m_ = ISL_ID == k_
            ys, xs = np.nonzero(m_)
            rows.append({"island": int(k_), "part": PARTS[int(np.bincount(PART_ID[m_]).argmax()) - 1],
                         "area_cm2": round(float(isl_area[k_]) / 100.0, 2), "skewed_share": round(float(share[k_]), 3),
                         "lateral_mm_p90": round(float(np.percentile(LAT[m_ & ok], 90)), 2) if (m_ & ok).any() else None,
                         "uv_box": [round(xs.min() / SIZE, 4), round((flip - ys.max()) / SIZE, 4),
                                    round((xs.max() + 1) / SIZE, 4), round((flip - ys.min() + 1) / SIZE, 4)]})
        PROJ = {"lateral_max_mm": BK["lateral_max_mm"],
                "skewed_area_pct": round(100.0 * float(area[sk].sum()) / tot_area, 3),
                "lateral_mm_p50_p99": [round(float(np.percentile(LAT[ok], q)), 3) for q in (50, 99)],
                "hit_distance_mm_p1_p50_p99": [round(float(np.percentile(HDIST[ok], q)), 3) for q in (1, 50, 99)],
                "flagged_islands": rows,
                "definition": "lateral: the cage ray's hit on the high minus the texel's point on the low, "
                              "across the low face's normal (mm); hit distance: along it (outward > 0); an island "
                              "is flagged when over island_flag_share of its area lies over lateral_max_mm",
                "uv_box": "u0, v0 (top of the PNG = 0), u1, v1"}
        log("projection: %.2f%% of the surface over %.1f mm sideways, lateral p99 %.2f mm, hit distance p1/p99 %.2f/%.2f mm, "
            "%d islands flagged" % (PROJ["skewed_area_pct"], BK["lateral_max_mm"], PROJ["lateral_mm_p50_p99"][1],
                                    PROJ["hit_distance_mm_p1_p50_p99"][0], PROJ["hit_distance_mm_p1_p50_p99"][2], len(rows)))


def shifted(a, dy, dx):
    """a shifted so out[y, x] = a[y + dy, x + dx] (zero outside)."""
    out = np.zeros_like(a)
    h, w = a.shape[:2]
    ys, yd = (slice(dy, h), slice(0, h - dy)) if dy >= 0 else (slice(0, h + dy), slice(-dy, h))
    xs, xd = (slice(dx, w), slice(0, w - dx)) if dx >= 0 else (slice(0, w + dx), slice(-dx, w))
    out[yd, xd] = a[ys, xs]
    return out


def island_diff(f, s, axis):
    """Difference of field f over 2s texels along an axis (central where both neighbours are on the
    same island, one-sided otherwise, 0 at an island of one texel), and the step it spans in texels."""
    dy, dx = (s, 0) if axis == 0 else (0, s)
    fa, fb = shifted(f, dy, dx), shifted(f, -dy, -dx)
    ia, ib = shifted(ISL_ID, dy, dx), shifted(ISL_ID, -dy, -dx)
    va, vb = COV & (ia == ISL_ID), COV & (ib == ISL_ID)
    d = np.where((va & vb)[..., None], fa - fb, np.where(va[..., None], fa - f, np.where(vb[..., None], f - fb, 0)))
    span = np.where(va & vb, 2.0 * s, np.where(va | vb, float(s), 0.0))
    return d, span


def mean_curvature(n, p, s):
    """H = trace(S) / 2 of the shape operator dN = S dP, from differences over s texels in u and v."""
    dnu, su = island_diff(n, s, 1)
    dpu, _ = island_diff(p, s, 1)
    dnv, sv = island_diff(n, s, 0)
    dpv, _ = island_diff(p, s, 0)
    # Jp = [dpu dpv] (3x2), Jn = [dnu dnv]; S = (Jp^T Jp)^-1 Jp^T Jn
    g11 = (dpu * dpu).sum(-1)
    g12 = (dpu * dpv).sum(-1)
    g22 = (dpv * dpv).sum(-1)
    det = g11 * g22 - g12 * g12
    ok = COV & (su > 0) & (sv > 0) & (det > 1e-12)
    det = np.where(ok, det, 1.0)
    a11 = (dpu * dnu).sum(-1)
    a12 = (dpu * dnv).sum(-1)
    a21 = (dpv * dnu).sum(-1)
    a22 = (dpv * dnv).sum(-1)
    # trace of G^-1 A, G^-1 = [[g22, -g12], [-g12, g11]] / det
    tr = (g22 * a11 - g12 * a21 - g12 * a12 + g11 * a22) / det
    return np.where(ok, 0.5 * tr, 0.0).astype(np.float32)


with Timer("thickness"):
    # The inside-occlusion bake is noisy at the iter sample count: smooth it inside each UV island
    # (4-neighbour averaging over texels of the same island, about thickness_smooth_mm), never across
    # a seam or into the gutter.
    med_t = float(np.median(TEXEL_MM[COV])) if COV.any() else 1.0
    n_it = int(min(32, max(0, round(2 * (BK["thickness_smooth_mm"] / max(med_t, 1e-6)) ** 2))))
    th_ = np.where(COV, THICK, 0).astype(np.float32)
    nb_same = [(dy, dx, COV & (shifted(ISL_ID, dy, dx) == ISL_ID)) for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1))]
    for _ in range(n_it):
        acc = th_.copy()
        cnt = np.ones_like(th_)
        for dy, dx, same in nb_same:
            acc += np.where(same, shifted(th_, dy, dx), 0)
            cnt += same
        th_ = np.where(COV, acc / cnt, 0)
    THICK = th_
    log("thickness: smoothed inside islands, %d passes" % n_it)


with Timer("curvature"):
    if "curvature" in SKIP:
        CURV_F = np.zeros((SIZE, SIZE), np.float32)
        CURV_M = CURV_F
    else:
        pmm = POS_B * 1000.0
        CURV_F = mean_curvature(NOS_B, pmm, 1)
        med = float(np.median(TEXEL_MM[COV]))
        s_mid = max(1, int(round(BK["curv_mid_mm"] / max(med, 1e-6))))
        CURV_M = mean_curvature(NOS_B, pmm, s_mid)
        log("curvature: texel median %.3f mm, mid step %d texels; H p99 fine %.2f /mm, mid %.2f /mm" %
            (med, s_mid, float(np.percentile(np.abs(CURV_F[COV]), 99)), float(np.percentile(np.abs(CURV_M[COV]), 99))))


def feature_edges(objs):
    """Sampled points on convex and concave feature edges (dihedral over edge_deg) and open borders,
    bake frame metres. Returns {kind: (points (n, 3), segment index (n,), segments (m, 2, 3))}."""
    lim = math.cos(math.radians(BK["edge_deg"]))
    sharp = math.radians(BK["edge_sharp_deg"])
    segs = {"convex": [], "concave": []}
    segn = {"convex": [], "concave": []}          # the normals of the two faces that meet there
    dg = bpy.context.evaluated_depsgraph_get()
    for o in objs:
        ev = o.evaluated_get(dg)
        me = ev.to_mesh()
        mw = np.array(o.matrix_world)
        co = np.empty(len(me.vertices) * 3)
        me.vertices.foreach_get("co", co)
        co = co.reshape(-1, 3) @ mw[:3, :3].T + mw[:3, 3]
        np_ = len(me.polygons)
        fn = np.empty(np_ * 3)
        me.polygons.foreach_get("normal", fn)
        fn = fn.reshape(-1, 3) @ np.linalg.inv(mw[:3, :3])
        fn /= np.maximum(np.linalg.norm(fn, axis=1, keepdims=True), 1e-12)
        fc = np.empty(np_ * 3)
        me.polygons.foreach_get("center", fc)
        fc = fc.reshape(-1, 3) @ mw[:3, :3].T + mw[:3, 3]
        fa = np.empty(np_)
        me.polygons.foreach_get("area", fa)
        fa *= abs(np.linalg.det(mw[:3, :3])) ** (2.0 / 3.0)
        ev_ = np.empty(len(me.edges) * 2, np.int64)
        me.edges.foreach_get("vertices", ev_)
        ev_ = ev_.reshape(-1, 2)
        # edge -> faces through the polygons' edge keys
        lk = np.empty(len(me.loops), np.int64)
        me.loops.foreach_get("edge_index", lk)
        ls = np.empty(np_, np.int64)
        me.polygons.foreach_get("loop_start", ls)
        lt = np.empty(np_, np.int64)
        me.polygons.foreach_get("loop_total", lt)
        face_of_loop = np.repeat(np.arange(np_), lt)
        order = np.argsort(lk, kind="stable")
        e_sorted, f_sorted = lk[order], face_of_loop[order]
        first = np.searchsorted(e_sorted, np.arange(len(me.edges)))
        count = np.bincount(e_sorted, minlength=len(me.edges))
        ev.to_mesh_clear()
        two = count == 2
        f1 = np.where(two, f_sorted[np.minimum(first, len(f_sorted) - 1)], -1)
        f2 = np.where(two, f_sorted[np.minimum(first + 1, len(f_sorted) - 1)], -1)
        idx = np.nonzero(two)[0]
        cosang = (fn[f1[idx]] * fn[f2[idx]]).sum(1)
        # a bend under edge_sharp_deg counts only if it is tight: angle over the narrower face's width
        # across the edge (area / edge length; twice that for a triangle) above 1 / edge_r_max_mm
        ang = np.arccos(np.clip(cosang, -1, 1))
        elen = np.linalg.norm(co[ev_[idx, 1]] - co[ev_[idx, 0]], axis=1)
        wid = np.minimum(fa[f1[idx]] * np.where(lt[f1[idx]] == 3, 2, 1),
                         fa[f2[idx]] * np.where(lt[f2[idx]] == 3, 2, 1)) / np.maximum(elen, 1e-9)
        tight = ang / np.maximum(wid, 1e-9) > 1.0 / (BK["edge_r_max_mm"] / 1000.0)
        feat = idx[(cosang < lim) & ((ang >= sharp) | tight)]
        conv = ((fc[f2[feat]] - fc[f1[feat]]) * fn[f1[feat]]).sum(1) < 0
        segs["convex"].append(co[ev_[feat[conv]]])
        segs["concave"].append(co[ev_[feat[~conv]]])
        segn["convex"].append(np.stack([fn[f1[feat[conv]]], fn[f2[feat[conv]]]], 1))
        segn["concave"].append(np.stack([fn[f1[feat[~conv]]], fn[f2[feat[~conv]]]], 1))
        border = np.nonzero(count == 1)[0]
        segs["convex"].append(co[ev_[border]])
        fb = fn[f_sorted[np.minimum(first[border], len(f_sorted) - 1)]]
        segn["convex"].append(np.stack([fb, fb], 1))
    out = {}
    sp = BK["edge_spacing_mm"] / 1000.0
    for k, lst in segs.items():
        s = np.concatenate([x for x in lst if len(x)]) if any(len(x) for x in lst) else np.zeros((0, 2, 3))
        sn = np.concatenate([x for x in segn[k] if len(x)]) if len(s) else np.zeros((0, 2, 3))
        if not len(s):
            out[k] = (np.zeros((0, 3)), np.zeros(0, np.int64), s, sn)
            continue
        ln = np.linalg.norm(s[:, 1] - s[:, 0], axis=1)
        n = np.maximum(1, np.ceil(ln / sp).astype(np.int64)) + 1
        seg_idx = np.repeat(np.arange(len(s)), n)
        tt = np.concatenate([np.linspace(0, 1, k_) for k_ in n])
        pts = s[seg_idx, 0] + (s[seg_idx, 1] - s[seg_idx, 0]) * tt[:, None]
        out[k] = (pts, seg_idx, s, sn)
    return out


def seg_dist(p, a, b):
    ab = b - a
    t = np.clip(((p - a) * ab).sum(-1) / np.maximum((ab * ab).sum(-1), 1e-18), 0, 1)
    return np.linalg.norm(p - (a + ab * t[..., None]), axis=-1)


with Timer("edges"):
    EDGE = np.full((SIZE, SIZE, 2), BK["edge_max_mm"], np.float32)
    if "edges" not in SKIP:
        fe = feature_edges(HIGHS if HIGHS else LOWS)
        q = POS_B[COV]
        nq = NOS_B[COV]
        K = BK["edge_candidates"]
        for ci, kind in enumerate(("convex", "concave")):
            pts, seg_idx, segs, segn = fe[kind]
            if not len(pts):
                continue
            kd = KDTree(len(pts))
            for i, p in enumerate(pts.tolist()):
                kd.insert(p, i)
            kd.balance()
            d = np.empty(len(q), np.float64)
            chunk = 1 << 16
            for c0 in range(0, len(q), chunk):
                qq, nn = q[c0:c0 + chunk], nq[c0:c0 + chunk]
                ids = np.array([[r[1] for r in rr] + [rr[-1][1]] * (K - len(rr)) if rr else [0] * K
                                for rr in (kd.find_n(p, K) for p in qq.tolist())], np.int64)
                si = seg_idx[ids]
                s = segs[si]
                dd = seg_dist(qq[:, None, :], s[..., 0, :], s[..., 1, :])
                # an edge counts only if one of its faces looks the way the texel does: the edges
                # of a thin wall's other side (or of a shaft behind a plate) are near in space
                # but not on this surface
                ok = np.maximum((segn[si, 0] * nn[:, None]).sum(-1), (segn[si, 1] * nn[:, None]).sum(-1)) > 0.5
                d[c0:c0 + chunk] = np.where(ok, dd, np.inf).min(1)
            d = np.minimum(d * 1000.0, BK["edge_max_mm"])
            ch = EDGE[:, :, ci]
            ch[COV] = d
            log("edges: %s %d segments, %d sample points; median distance %.2f mm" %
                (kind, len(segs), len(pts), float(np.median(d))))


def hand_contact():
    hc = CFG.get("hands")
    out = np.zeros((SIZE, SIZE, 4), np.float32)
    if not hc:
        return out, {}
    import hands_rig as hr
    poses_all = json.load(open(rp(hc["poses"])))["weapons"].get(NAME, {}).get("poses", {})
    if not poses_all:
        log("no hand poses for %s" % NAME)
        return out, {}
    hands, objs, new = hr.load(rp(hc["fbx"]), rp(hc["rig"]))
    for o in new:
        bpy.data.objects.remove(o, do_unlink=True)
    weights = hc.get("weights", {})
    near_m, far_m = hc.get("near_mm", 1.5) / 1000.0, hc.get("far_mm", 7.0) / 1000.0
    inv = np.linalg.inv(to_model)
    idx = np.nonzero(COV)
    q = POS_B[idx]
    nrm = NOS_B[idx]
    info = {}
    for key, pz in poses_all.items():
        h = hands[pz["hand"]]
        D = {b: hr.quat_matrix(v["delta"]) for b, v in pz["bones"].items()}
        Pp = {b: np.array(v["position"]) for b, v in pz["bones"].items()}
        co_m = h.skin(D, Pp)                                   # Unity model space, metres
        co_b = (co_m - offset_m) @ inv.T                       # bake frame
        bvh = BVHTree.FromPolygons(co_b.tolist(), h.faces.tolist())
        lo, hi = co_b.min(0) - far_m, co_b.max(0) + far_m
        sel = np.nonzero(((q >= lo) & (q <= hi)).all(1))[0]
        c = np.zeros(len(q), np.float32)
        if len(sel):
            res = [bvh.find_nearest(p, far_m) for p in q[sel].tolist()]
            d = np.array([r[3] if r[0] is not None else far_m for r in res])
            loc = np.array([r[0][:] if r[0] is not None else (0.0, 0.0, 0.0) for r in res])
            facing = ((loc - q[sel]) * nrm[sel]).sum(1) > -0.001
            t = np.clip((far_m - d) / (far_m - near_m), 0, 1)
            c[sel] = np.where(facing, t * t * (3 - 2 * t), 0.0)
        ch = 0 if key.startswith("grip") else 1 if key.startswith("support") else 2
        cur = out[:, :, ch]
        cur[idx] = np.maximum(cur[idx], c)
        w = float(weights.get(key, 1.0 if ch < 2 else 0.5))
        a = out[:, :, 3]
        a[idx] = np.maximum(a[idx], c * w)
        area = TEXEL_MM[idx] ** 2
        info[key] = {"weight": w, "contact_mm2": round(float((c * area).sum()), 1),
                     "full_contact_mm2": round(float(area[c > 0.99].sum()), 1)}
        log("contact %-18s %8.0f mm2 (full %6.0f mm2) over %d texels in range" %
            (key, info[key]["contact_mm2"], info[key]["full_contact_mm2"], len(sel)))
    return out, info


with Timer("contact"):
    if "contact" in SKIP:
        CONTACT, CONTACT_INFO = np.zeros((SIZE, SIZE, 4), np.float32), {}
    else:
        CONTACT, CONTACT_INFO = hand_contact()

# ============================================================================= write


def up(a):
    """Blender buffer rows (v up) -> image rows (v = 1 at the top)."""
    return np.ascontiguousarray(np.flipud(a))


with Timer("write"):
    cov = COV
    lo_mm = POS_M[cov].min(0)
    hi_mm = POS_M[cov].max(0)
    tmax = float(TEXEL_MM[cov].max()) * 1.0001
    finish_idx = np.zeros(len(PARTS) + 1, np.uint8)
    for i, p in enumerate(PARTS):
        finish_idx[i + 1] = FINISHES.index(FIN_OF[p]) + 1
    files = {}

    def put(name, arr, bits, meaning):
        pngio.write(os.path.join(OUT, name), up(arr), bits)
        files[name] = meaning

    put("coverage.png", cov.astype(np.uint8) * 255, 8, "255 where a low triangle covers the texel centre")
    put("part_id.png", PART_ID, 8, "index into parts (0 = none)")
    put("finish_id.png", finish_idx[PART_ID], 8, "index into finishes (0 = none)")
    put("island_id.png", ISL_ID.astype(np.uint16), 16, "UV island, 1-based")
    put("normal_ts.png", np.where(cov[..., None], NTS * 0.5 + 0.5, (0.5, 0.5, 1.0)), 16, "tangent-space normal (OpenGL)")
    put("normal_os.png", np.where(cov[..., None], NOS_M * 0.5 + 0.5, 0.5), 16, "model-frame normal")
    pn = (POS_M - lo_mm) / np.maximum(hi_mm - lo_mm, 1e-6)
    put("position.png", np.where(cov[..., None], pn, 0), 16, "model-frame position over the bbox (mm)")
    put("texel_mm.png", TEXEL_MM / tmax, 16, "texel size in mm, value * texel_mm_max")
    ao = np.stack([AO_FINE, AOA[:, :, 0], AOA[:, :, 1]], -1)
    put("ao.png", np.where(cov[..., None], np.clip(ao, 0, 1), 1.0), 16, "AO at ao_mm: R fine (part), G mid, B wide (assembled)")
    put("thickness.png", np.where(cov, np.clip(THICK, 0, 1), 0), 16, "1 - inside occlusion at thickness_mm")
    cm = BK["curv_max"]
    put("curvature.png", np.stack([0.5 + CURV_F / (2 * cm), 0.5 + CURV_M / (2 * cm), np.zeros_like(CURV_F)], -1),
        16, "mean curvature: R one texel, G curv_mid_mm; 0.5 + H / (2 curv_max)")
    put("edge_dist.png", np.stack([EDGE[:, :, 0], EDGE[:, :, 1], np.zeros((SIZE, SIZE), np.float32)], -1) / BK["edge_max_mm"],
        16, "distance to convex (R) / concave (G) feature edges, value * edge_max_mm")
    put("contact.png", CONTACT, 16, "hand contact: R grip_R, G support_L, B reload poses, A weighted all")
    put("bake_error.png", np.stack([miss, wrong, broken], -1).astype(np.uint8) * 255, 8, "R miss, G wrong part, B broken normal")
    if PROJ is not None:
        pm = BK["proj_max_mm"]
        put("projection.png", np.stack([np.clip(LAT / pm, 0, 1), np.clip(0.5 + HDIST / (2 * pm), 0, 1),
                                        np.zeros_like(LAT)], -1), 16,
            "R lateral offset of the hit / proj_max_mm, G 0.5 + hit distance / (2 proj_max_mm)")
    man = {
        "name": NAME, "tool": "tools/art/blender/bake_masks.py", "mode": MODE, "size": SIZE,
        "config": os.path.relpath(CFG_PATH, REPO) if CFG_PATH.startswith(REPO) else CFG_PATH,
        "orientation": "PNG rows top to bottom; v = 1 is the top row",
        "model_frame": "Unity model space: x right, y up, z forward (mm in position)",
        "to_model": to_model.tolist(), "offset_mm": (offset_m * 1000).tolist(),
        "parts": ["(none)"] + PARTS, "finishes": ["(none)"] + FINISHES,
        "part_finish": {p: FIN_OF[p] for p in PARTS},
        "has_high": bool(HIGHS),
        "bbox_mm": [lo_mm.round(4).tolist(), hi_mm.round(4).tolist()],
        "texel_mm_max": tmax,
        "texel_mm_median": float(np.median(TEXEL_MM[cov])),
        "coverage_pct": round(100 * float(cov.mean()), 3),
        "bake": BK, "samples": SAMPLES,
        "edge_max_mm": BK["edge_max_mm"], "curv_max": cm,
        "bake_error": BAKE_ERR,
        "projection": PROJ,
        "floaters": FLOATERS,
        "via_default": FIN_RES["via_default"],
        "contact": CONTACT_INFO,
        "files": files,
    }
    TIMES["total"] = round(time.time() - T0, 2)
    man["timings_s"] = TIMES
    json.dump(man, open(os.path.join(OUT, "masks.json"), "w"), indent=1)

log("timings %s" % json.dumps(TIMES))
log("wrote %s" % OUT)
if "--keep-blend" in ARGS:
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, "bake_scene.blend"))

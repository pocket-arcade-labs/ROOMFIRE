"""
Weapon builder shared by the v2 weapons made of parts (art pipeline v2): every moving part its own
node with a named pivot, low poly and high poly from one hard solid per part. The weapon's own
folder holds what differs: parts.py (the solids, the part table and the rig) and build.py, which
calls main(Weapon(...)):

    <blender python> -I tools/art/blender/v2/<weapon>/build.py <stages> --out DIR [--parts a,b]
        [--size 2048] [--voxel-scale 1.0] [--no-render] [--samples 24]

stages (comma separated, run in this order whatever the order given):
  hard     every part's hard solid at the low's level; triangles, health; matcap renders (DIR/hard)
  low      the low polys (hp_sdf.lowpoly: one-segment chamfers, weighted normals); counts, health
  high     the high polys: the hard solid at the high's level through hp_sdf (edge breaks, closings, the
           bake-only cuts), decimated on its flats, plus the floaters (checkering); cached in
           DIR/cache by a hash of every source mesh and operation, so an unchanged part is not re-meshed
  export   UV layout (one 2048 atlas, texel density by visibility class), DIR/bake.blend for
           bake_masks.py (lows "<part>_low", highs "<part>_high", floaters "<part>_<n>_floater_high",
           metres, the builders' working frame: -x right, y forward, z up, origin on the trigger blade)
           and DIR/root/Assets/Roomfire/Art/Weapons/<Name>/<Name>.fbx + <Name>.rig.json for gate v2
           (LOD0 in parts, LOD1 and LOD2 merged and decimated)
  check    low vs high per part (hp_sdf.surface_error: how far the high's surface lies from the low's)
  look     studio renders of the low polys in the finish table's colours (DIR/look)
DIR/build_stats.json holds every number. Deterministic: no random input anywhere.

The orchestration (build, bake, compose, gate, board) is partmake.py, called by the weapon's make.py.
"""
import hashlib
import json
import math
import os
import sys
import time

import bpy  # noqa: I001  (bpy first: the module provides bmesh)
import bmesh
import numpy as np
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
BL = os.path.dirname(HERE)
REPO = os.path.abspath(os.path.join(BL, "..", "..", ".."))
for p in (BL, HERE):
    if p not in sys.path:
        sys.path.insert(0, p)
import hp_sdf as H  # noqa: E402
from kit import core, review  # noqa: E402

ARGS = sys.argv[1:]


def opt(flag, default):
    return ARGS[ARGS.index(flag) + 1] if flag in ARGS else default


ORDER = ["hard", "low", "high", "export", "check", "look"]
STAGES = [s for s in ORDER if s in ARGS[0].split(",")] if ARGS else []
OUT = os.path.abspath(opt("--out", "."))
ONLY = [p for p in opt("--parts", "").split(",") if p]
SIZE = int(opt("--size", 2048))
VOXEL_SCALE = float(opt("--voxel-scale", 1.0))
RENDER = "--no-render" not in ARGS
SAMPLES = int(opt("--samples", 24))
STATS = {"stages": STAGES, "parts": {}}
T0 = time.time()


class Weapon:
    """What a weapon's build.py gives the shared builder. parts: its parts.py (PARTS, BY_NAME, ROOT, RIG).
    origin: the trigger blade in the pack frame (X, Z mm), the model's origin. finish: part -> finish.
    hidden_face(part, centre, normal) and seen_bias(part, centre, normal), kit frame mm: texel density.
    facts(): the rig file's own fields (muzzle, lengthM, sights, states). high_keep: further collapse
    of the cached SDF highs per part. views: the look renders."""

    def __init__(self, name, parts, origin, finish, facts, hidden_face, seen_bias, views, low_budget=12000,
                 density=None, hidden_density=1.2, high_keep=None, floater_keep=0.12):
        self.name, self.parts, self.origin, self.finish, self.facts = name, parts, origin, finish, facts
        self.hidden_face, self.seen_bias, self.views, self.low_budget = hidden_face, seen_bias, views, low_budget
        self.density = density or {"hero": 6.4, "small": 4.0, "mag": 3.4}
        self.hidden_density, self.high_keep, self.floater_keep = hidden_density, high_keep or {}, floater_keep
        self.rig_src = json.load(open(os.path.join(REPO, "Assets", "Roomfire", "Art", "Weapons", name, name + ".rig.json")))


W = None          # the Weapon being built (main)
P = None          # its parts module


def log(*a):
    print("[%s %6.1fs]" % (W.name, time.time() - T0), *a, flush=True)


def selected():
    return [p for p in P.PARTS if not ONLY or p.name in ONLY]


def stat(part, key, val):
    STATS["parts"].setdefault(part, {})[key] = val


# ============================================================================= frames

# kit frame (mm: x right, y forward, z up from the bore) -> the builders' working frame (metres, -x right,
# y forward and z up from the trigger blade, W.origin)


def to_work_matrix():
    X0, Z0 = W.origin
    return Matrix.Translation((0.0, -X0 / 1000.0, -Z0 / 1000.0)) @ Matrix.Scale(0.001, 4) @ Matrix.Scale(-1.0, 4, (1, 0, 0))


def model_point(X, Y, Z):
    """Pack frame mm -> Unity model space metres (x right, y up, z forward, origin on the trigger blade)."""
    X0, Z0 = W.origin
    return [round(Y / 1000.0, 5) + 0.0, round((Z - Z0) / 1000.0, 5) + 0.0, round((X - X0) / 1000.0, 5) + 0.0]


def model_axis(ax):
    v = Vector((ax[1], ax[2], ax[0]))
    v.normalize()
    return [round(c, 5) + 0.0 for c in v]


# ============================================================================= stages


def build_hard(q):
    objs = {}
    for p in selected():
        t = time.time()
        o = p.hard(q)
        o.name = p.name
        h = core.health(o)
        objs[p.name] = o
        stat(p.name, "hard_q%d" % q, {"tris": core.tri_count(o), "open": h["open_edges"], "nonmanifold": h["nonmanifold_edges"],
                                      "seconds": round(time.time() - t, 2)})
        log("hard q%d %-15s %6d tris, open %d, nonmanifold %d" % (q, p.name, core.tri_count(o), h["open_edges"], h["nonmanifold_edges"]))
    return objs


def build_lows():
    hard = build_hard(1)
    lows = {}
    total = 0
    for p in selected():
        o = hard[p.name]
        if p.chamfer > 0:
            o = H.lowpoly(o, p.name, chamfer=p.chamfer, angle=p.angle)
        else:
            core.clean(o, dissolve_deg=0.5)
            core.triangulate(o)
            core.weighted_normals(o, keep_sharp=True, angle=35.0)
        fix_degenerate(o)
        t0, t1 = region_normals(o)
        o.name = p.name
        o["part"] = p.name
        h = core.health(o)
        n = core.tri_count(o)
        total += n
        lows[p.name] = o
        stat(p.name, "low", {"tris": n, "open": h["open_edges"], "nonmanifold": h["nonmanifold_edges"],
                             "degenerate": h["degenerate_tris"], "slivers": h["sliver_tris"],
                             "flat_tilt_deg": [round(t0, 2), round(t1, 2)]})
        log("low %-15s %6d tris  open %d nonmanifold %d degenerate %d slivers %d  flat tilt %.2f -> %.2f deg" % (
            p.name, n, h["open_edges"], h["nonmanifold_edges"], h["degenerate_tris"], h["sliver_tris"], t0, t1))
    STATS["low_total"] = total
    log("LOW TOTAL %d (budget %d)" % (total, W.low_budget))
    return lows


def fix_degenerate(o, passes=3):
    """Zero-area triangles left by the chamfer's clamped corners or a triangulated n-gon with a vertex on
    a straight edge (meshcheck: area under 1e-4 mm2 or an edge under 0.01 mm): flip the long edge to
    the neighbour's far corner when that leaves both triangles sound, else dissolve the triangle."""
    for _ in range(passes):
        bm = bmesh.new()
        bm.from_mesh(o.data)
        bm.faces.ensure_lookup_table()
        bad = [f for f in bm.faces if f.calc_area() < 1e-4 or min(e.calc_length() for e in f.edges) < 0.01]
        if not bad:
            bm.free()
            return o
        flip = []
        for f in bad:
            e = max(f.edges, key=lambda e: e.calc_length())
            if len(e.link_faces) == 2 and e not in flip:
                flip.append(e)
        if flip:
            bmesh.ops.rotate_edges(bm, edges=flip, use_ccw=False)
        bmesh.ops.dissolve_degenerate(bm, edges=bm.edges, dist=0.01)
        bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 3], quad_method="BEAUTY",
                              ngon_method="BEAUTY")
        bm.to_mesh(o.data)
        bm.free()
        o.data.update()
    return o


def region_normals(o, coplanar_deg=0.5, power=2.0, split_deg=60.0):
    """Vertex normals weighted by the area of the flat region each face belongs to, not by the face's
    own area. hp_sdf.lowpoly ends with weighted normals over the triangulated mesh, where a big flat
    is many thin triangles: at a chamfer's corner a sliver of the flat weighs no more than the chamfer
    and the flat's normal tilts by up to 30 degrees, which the bake then has to undo in the normal map
    (low-frequency gradients over flat islands: the gate's lumpiness, high-pass and skewed-island
    tests). Here coplanar faces (within coplanar_deg, across smooth edges) form a region; each smooth
    fan around a vertex sums its regions' normals x region area^power, so a flat stays flat up to its
    chamfer, the chamfer carries the turn, and a round (strips of similar area) stays round. The
    current splits (sharp edges, hard normals) are kept, and an edge turning more than split_deg
    becomes one: lowpoly's tidy collapses chamfers the bevel clamped to nothing, which leaves a 90
    degree edge neither chamfered nor sharp (the frame's rail edges), shaded round across the corner.
    A one-segment chamfer on a right angle turns 45 degrees per edge and stays smooth. Returns the area-weighted mean tilt (degrees)
    between corner and face normals on faces of regions over 20 mm^2, before and after."""
    me = o.data
    nl = len(me.loops)
    if nl == 0:
        return 0.0, 0.0
    cn = np.empty(nl * 3)
    me.corner_normals.foreach_get("vector", cn)
    cn = cn.reshape(-1, 3)
    ls = np.empty(len(me.polygons), dtype=np.int64)
    me.polygons.foreach_get("loop_start", ls)
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.faces.ensure_lookup_table()
    bm.edges.ensure_lookup_table()
    nf = len(bm.faces)
    fn = np.array([f.normal[:] for f in bm.faces])
    fa = np.array([f.calc_area() for f in bm.faces])

    def corner(f, v):
        for k, lp in enumerate(f.loops):
            if lp.vert is v:
                return ls[f.index] + k
        return -1

    smooth = np.zeros(len(bm.edges), dtype=bool)
    turned = np.zeros(len(bm.edges), dtype=bool)
    cos_s = math.cos(math.radians(split_deg))
    for e in bm.edges:
        if len(e.link_faces) != 2:
            continue
        f1, f2 = e.link_faces
        smooth[e.index] = all(np.dot(cn[corner(f1, v)], cn[corner(f2, v)]) > 0.9999 for v in e.verts)
        if smooth[e.index] and np.dot(fn[f1.index], fn[f2.index]) < cos_s:
            smooth[e.index] = False
            turned[e.index] = True
    # coplanar regions over smooth edges (union-find)
    parent = np.arange(nf)

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    cos_c = math.cos(math.radians(coplanar_deg))
    for e in bm.edges:
        if smooth[e.index]:
            f1, f2 = e.link_faces
            if np.dot(fn[f1.index], fn[f2.index]) >= cos_c:
                a, b = find(f1.index), find(f2.index)
                if a != b:
                    parent[a] = b
    reg = np.array([find(i) for i in range(nf)])
    racc = np.zeros((nf, 3))
    np.add.at(racc, reg, fn * fa[:, None])
    rarea = np.bincount(reg, weights=fa, minlength=nf)
    rn = racc / (np.linalg.norm(racc, axis=1, keepdims=True) + 1e-30)
    out = cn.copy()
    for v in bm.verts:
        faces = list(v.link_faces)
        if not faces:
            continue
        # fans: faces around v joined by smooth edges at v
        idx = {f.index: i for i, f in enumerate(faces)}
        fp = list(range(len(faces)))

        def ff(i):
            while fp[i] != i:
                i = fp[i]
            return i
        for e in v.link_edges:
            if smooth[e.index]:
                f1, f2 = e.link_faces
                if f1.index in idx and f2.index in idx:
                    a, b = ff(idx[f1.index]), ff(idx[f2.index])
                    if a != b:
                        fp[a] = b
        fans = {}
        for f in faces:
            fans.setdefault(ff(idx[f.index]), []).append(f)
        for fl in fans.values():
            regs = {int(reg[f.index]) for f in fl}
            n = sum(rn[r] * rarea[r] ** power for r in regs)
            ln = np.linalg.norm(n)
            if ln < 1e-12:
                continue
            n = n / ln
            for f in fl:
                out[corner(f, v)] = n
    bm.free()
    # face of each corner, for the report
    lf = np.repeat(np.arange(nf), np.diff(np.append(ls, nl)))
    big = rarea[reg[lf]] > 20.0
    w = fa[lf] * big

    def tilt(c):
        d = np.degrees(np.arccos(np.clip((c * fn[lf]).sum(1), -1, 1)))
        return float((d * w).sum() / max(w.sum(), 1e-12))
    before = tilt(cn)
    if turned.any():
        a = me.attributes.get("sharp_edge") or me.attributes.new("sharp_edge", "BOOLEAN", "EDGE")
        sh = np.zeros(len(me.edges), dtype=bool)
        a.data.foreach_get("value", sh)
        a.data.foreach_set("value", sh | turned)
    me.normals_split_custom_set([tuple(x) for x in out])
    me.update()
    after_c = np.empty(nl * 3)
    me.corner_normals.foreach_get("vector", after_c)
    return before, tilt(after_c.reshape(-1, 3))


def expr_hash(e, h=None):
    h = h or hashlib.sha256()
    h.update(e.op.encode())
    if e.op == "mesh":
        for o in e.val:
            co = np.empty(len(o.data.vertices) * 3)
            o.data.vertices.foreach_get("co", co)
            h.update(np.round(co, 4).tobytes())
            h.update(str(len(o.data.polygons)).encode())
    elif e.val is not None:
        h.update(repr(e.val).encode())
    for a in e.args:
        if isinstance(a, H.Expr):
            expr_hash(a, h)
        else:
            h.update(repr(a).encode())
    return h


def mesh_to_npz(o, path):
    co, tri = core.arrays(o, world=False)
    np.savez_compressed(path, co=co.astype(np.float32), tri=tri.astype(np.int32),
                        floater=np.array([1 if o.get("floater") else 0]))


def npz_to_mesh(path, name):
    d = np.load(path)
    co, tri = d["co"].astype(np.float64), d["tri"]
    me = bpy.data.meshes.new(name)
    me.vertices.add(len(co))
    me.vertices.foreach_set("co", co.ravel())
    me.loops.add(len(tri) * 3)
    me.loops.foreach_set("vertex_index", tri.ravel().astype(np.int32))
    me.polygons.add(len(tri))
    me.polygons.foreach_set("loop_start", (np.arange(len(tri)) * 3).astype(np.int32))
    me.update(calc_edges=True)
    o = bpy.data.objects.new(name, me)
    core.collection().objects.link(o)
    core.shade_smooth(o)
    if int(d["floater"][0]):
        o["floater"] = True
    return o


def build_highs():
    cache = os.path.join(OUT, "cache")
    os.makedirs(cache, exist_ok=True)
    highs = {}
    for p in selected():
        t = time.time()
        hard = p.hard(3)
        hard.name = p.name + "_hard"
        if p.high is None:
            core.triangulate(hard)
            hard.name = p.name + "_high"
            highs[p.name] = [hard]
            stat(p.name, "high", {"tris": core.tri_count(hard), "kind": "hard (kit)"})
            log("high %-15s %8d tris (the hard solid)" % (p.name, core.tri_count(hard)))
            continue
        e, voxel, floaters = p.high(hard)
        voxel *= VOXEL_SCALE
        key = expr_hash(e)
        key.update(("%.4f" % voxel).encode())
        key = key.hexdigest()[:16]
        path = os.path.join(cache, "%s_%s.npz" % (p.name, key))
        if os.path.isfile(path):
            for s in H.sources(e):
                core.remove([s])
            o = npz_to_mesh(path, p.name + "_high")
            how = "cache"
        else:
            o, info = H.to_mesh(e, p.name + "_high", voxel=voxel)
            for s in H.sources(e):
                core.remove([s])
            full = core.tri_count(o)
            H.decimate_collapse(o, ratio=0.25)
            mesh_to_npz(o, path)
            how = "sdf %.1fs, %d tris before decimation" % (info["seconds"], full)
        keep = W.high_keep.get(p.name, 1.0)
        if keep < 1.0:
            # the bake scene's size: Cycles syncs every high once per high object and pass, so the
            # big parts' flat faces are collapsed further (quadric error: flats and fillets go first)
            kpath = os.path.join(cache, "%s_%s_k%.2f.npz" % (p.name, key, keep))
            if os.path.isfile(kpath):
                core.remove([o])
                o = npz_to_mesh(kpath, p.name + "_high")
            else:
                H.decimate_collapse(o, ratio=keep)
                mesh_to_npz(o, kpath)
        o["part"] = p.name
        out = [o]
        kept_floaters = []
        for i, f in enumerate(floaters):
            fpath = os.path.join(cache, "%s_floater%d_%s_k%.2f.npz" % (p.name, i, key, W.floater_keep))
            if os.path.isfile(fpath):
                core.remove([f])
                f = npz_to_mesh(fpath, "floater")
            else:
                H.decimate_collapse(f, ratio=W.floater_keep)
                mesh_to_npz(f, fpath)
            f.name = "%s_%d_floater_high" % (p.name, i)
            f["part"] = p.name
            f["floater"] = True
            out.append(f)
            kept_floaters.append(f)
        highs[p.name] = out
        stat(p.name, "high", {"tris": core.tri_count(o), "voxel": voxel, "how": how, "floaters": [core.tri_count(f) for f in kept_floaters],
                              "seconds": round(time.time() - t, 1)})
        log("high %-15s %8d tris  voxel %.3f  %s  (%.1fs)" % (p.name, core.tri_count(o), voxel, how, time.time() - t))
    return highs


# ----------------------------------------------------------------------------- UV

def island_ids(me):
    """UV islands per polygon (union of polygons sharing an edge whose UVs agree on both ends)."""
    nl = len(me.loops)
    uv = np.empty(nl * 2)
    me.uv_layers.active.data.foreach_get("uv", uv)
    uv = np.round(uv.reshape(-1, 2) * 2 ** 20).astype(np.int64)
    lv = np.empty(nl, np.int64)
    me.loops.foreach_get("vertex_index", lv)
    key = np.concatenate([lv[:, None], uv], 1)
    _, corner = np.unique(key, axis=0, return_inverse=True)
    corner = corner.ravel()
    parent = np.arange(corner.max() + 1)

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    poly_corner = []
    for poly in me.polygons:
        ids = corner[poly.loop_start:poly.loop_start + poly.loop_total]
        r0 = find(ids[0])
        for k in ids[1:]:
            rk = find(k)
            if rk != r0:
                parent[rk] = r0
        poly_corner.append(ids[0])
    return np.array([find(c) for c in poly_corner])


def uv_layout(lows):
    """Smart-project each low, scale each UV island to its density class (hidden islands low), then
    pack all into one atlas scaled to fill it (every class keeps its ratio to the others)."""
    from kit import uv as kuv
    order = [lows[p.name] for p in P.PARTS if p.name in lows]
    for o in order:
        kuv.unwrap(o, 55.0)
        me = o.data
        isl = island_ids(me)
        uv = np.empty(len(me.loops) * 2)
        me.uv_layers.active.data.foreach_get("uv", uv)
        uv = uv.reshape(-1, 2)
        part = P.BY_NAME[o["part"]]
        target = W.density[part.density]
        # per island: surface area, UV area, hidden share
        area3, area2, hid, bias = {}, {}, {}, {}
        for poly in me.polygons:
            i = isl[poly.index]
            a3 = poly.area
            ls = range(poly.loop_start, poly.loop_start + poly.loop_total)
            pts = uv[list(ls)]
            a2 = 0.5 * abs(np.sum(pts[:, 0] * np.roll(pts[:, 1], -1) - np.roll(pts[:, 0], -1) * pts[:, 1]))
            area3[i] = area3.get(i, 0.0) + a3
            area2[i] = area2.get(i, 0.0) + a2
            if W.hidden_face(part.name, tuple(poly.center), tuple(poly.normal)):
                hid[i] = hid.get(i, 0.0) + a3
            bias[i] = bias.get(i, 0.0) + a3 * W.seen_bias(part.name, tuple(poly.center), tuple(poly.normal))
        for i in area3:
            dens = W.hidden_density if hid.get(i, 0.0) > 0.6 * area3[i] else target * bias[i] / max(area3[i], 1e-12)
            cur = math.sqrt(area2[i] / max(area3[i], 1e-12)) * SIZE
            f = dens / max(cur, 1e-12)
            sel = np.isin(isl, [i])
            loops = np.concatenate([np.arange(pl.loop_start, pl.loop_start + pl.loop_total) for pl, s in zip(me.polygons, sel) if s])
            c = uv[loops].mean(0)
            uv[loops] = (uv[loops] - c) * f + c
        me.uv_layers.active.data.foreach_set("uv", uv.ravel())
    kuv._select_only(order)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.select_all(action="SELECT")
    # 5 px of gutter round every island at 2048 (10 between neighbours): mips 0..2 stay clean, and the
    # composer fills gutters from the nearest covered texel
    bpy.ops.uv.pack_islands(udim_source="CLOSEST_UDIM", rotate=True, rotate_method="AXIS_ALIGNED", scale=True,
                            merge_overlap=False, margin_method="FRACTION", margin=5.0 / SIZE, shape_method="CONCAVE")
    bpy.ops.object.mode_set(mode="OBJECT")
    lo, hi = np.full(2, np.inf), np.full(2, -np.inf)
    for o in order:
        uv = np.empty(len(o.data.loops) * 2)
        o.data.uv_layers.active.data.foreach_get("uv", uv)
        uv = uv.reshape(-1, 2)
        lo, hi = np.minimum(lo, uv.min(0)), np.maximum(hi, uv.max(0))
    fits = bool((lo >= -1e-6).all() and (hi <= 1 + 1e-6).all())
    rep = {"size": SIZE, "fits": fits, "bounds": [lo.round(4).tolist(), hi.round(4).tolist()], "objects": {}}
    used = 0.0
    dens = {}
    for o in order:
        uv, a2, a3, vt = kuv._uv_and_area(o)
        d = np.sqrt(a2 / np.maximum(a3, 1e-12)) * SIZE
        ok = a3 > 1e-6
        q = kuv._wquant(d[ok], a3[ok], [0.1, 0.5, 0.9])
        rep["objects"][o.name] = {"px_per_mm_p10_p50_p90": [round(v, 2) for v in q], "uv_share": round(float(a2.sum()), 4),
                                  "islands": kuv.islands(vt, uv)}
        dens.setdefault(P.BY_NAME[o["part"]].density, []).append(q[2])
        used += float(a2.sum())
    rep["density_px_per_mm_p90"] = {k: round(max(v), 2) for k, v in dens.items()}
    rep["atlas_used_share"] = round(used, 4)
    log("uv " + json.dumps({k: rep[k] for k in ("size", "fits", "bounds", "density_px_per_mm_p90", "atlas_used_share")}))
    if not fits:
        raise RuntimeError("UV layout does not fit: %s" % rep)
    return rep


# ----------------------------------------------------------------------------- export


def to_work(o):
    o.data.transform(to_work_matrix())
    o.data.flip_normals()
    o.data.update()
    return o


def mirror_y_keep_normals(objs):
    """Negate y (DECISIONS 43) keeping the custom normals (build_corvin_ar7.mirror_y)."""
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


def export(lows, highs):
    art = os.path.join(OUT, "root", "Assets", "Roomfire", "Art", "Weapons", W.name)
    os.makedirs(art, exist_ok=True)
    STATS["uv"] = uv_layout(lows)
    log("uv", json.dumps({k: v for k, v in STATS["uv"].items() if k != "objects"}))
    # --- the game's file first (from duplicates of the lows, still in the kit frame)
    mat = bpy.data.materials.get(W.name) or bpy.data.materials.new(W.name)
    nodes = {}
    for p in P.PARTS:
        if p.name not in lows:
            continue
        d = core.duplicate(lows[p.name], p.node)
        d.data.name = p.node
        to_work(d)
        core.weighted_normals(d, keep_sharp=True)
        d.data.materials.clear()
        d.data.materials.append(mat)
        nodes[p.node] = d
    for p in P.PARTS:
        if p.node in nodes and p.parent:
            nodes[p.node].parent = nodes[p.parent]
            nodes[p.node].matrix_parent_inverse = Matrix.Identity(4)
    # Blender's FBX exporter (bake_space_transform) leaves the axis conversion as a local rotation on
    # nodes two levels down (Slide > RearSight, Magazine > MagBase): it takes their parent's FBX local
    # space without it. A basis of that same conversion cancels it, so every node is a pure
    # translation (fbx_read, the game) and the mesh data is converted like every other node's. It goes
    # in matrix_parent_inverse, a plain matrix with exact 0 / 1 entries (a basis would be stored as an
    # euler and come back with 1e-6 degree residues).
    from bpy_extras.io_utils import axis_conversion
    conv = axis_conversion(to_forward="-Z", to_up="Y").to_4x4()
    for o in nodes.values():
        if o.parent is not None and o.parent.parent is not None:
            o.matrix_parent_inverse = conv
    lods = []
    for i, r in ((1, 0.5), (2, 0.22)):
        cp = [core.duplicate(o) for o in nodes.values()]
        for c in cp:
            c.parent = None
        d = core.join(cp, "%s_LOD%d" % (W.name, i))
        core.clean(d, dissolve_deg=0.0, merge=1e-6)
        dm = d.modifiers.new("dec", "DECIMATE")
        dm.ratio = r
        dm.use_collapse_triangulate = True
        core.apply_mods(d)
        core.weighted_normals(d, keep_sharp=False, angle=40.0)
        d.data.materials.clear()
        d.data.materials.append(mat)
        lods.append(d)
    exp = list(nodes.values()) + lods
    mirror_y_keep_normals(exp)
    bpy.ops.object.select_all(action="DESELECT")
    for o in exp:
        o.select_set(True)
    bpy.context.view_layer.objects.active = nodes[P.ROOT]
    fbx = os.path.join(art, W.name + ".fbx")
    bpy.ops.export_scene.fbx(filepath=fbx, use_selection=True, apply_scale_options="FBX_SCALE_UNITS", axis_forward="-Z",
                             axis_up="Y", bake_space_transform=True, object_types={"MESH"}, mesh_smooth_type="OFF",
                             use_tspace=True, path_mode="STRIP", embed_textures=False)
    lod_tris = {o.name: core.tri_count(o) for o in lods}
    STATS["lod_tris"] = lod_tris
    for o in exp:
        core.remove([o])
    # --- rig file
    rig = {k: W.rig_src[k] for k in ("name", "hip", "hipRot", "aim", "aimRot", "eject", "gripHand", "supportHand") if k in W.rig_src}
    facts = W.facts()
    rig["muzzle"] = facts.pop("muzzle")
    rig["lengthM"] = facts.pop("lengthM")
    rig["triangles"] = int(sum(core.tri_count(o) for o in lows.values()))
    states = facts.pop("states")
    rig.update(facts)
    rig["detailMask"] = True
    parts = []
    for p in P.PARTS:
        if p.name not in lows:
            continue
        lo, hi = core.bbox(lows[p.name])
        ent = {"name": p.name, "node": p.node, "finish": W.finish.get(p.name, ""), "triangles": core.tri_count(lows[p.name])}
        if p.parent and p.parent != P.ROOT:
            ent["parent"] = p.parent
        r = P.RIG.get(p.name)
        if r:
            X, Y, Z = r["pivot"]
            Y = (lo[0] + hi[0]) / 2.0          # on the lateral axis any x will do: the part's own centre (WeaponSocketTests)
            ent["pivot"] = model_point(X, Y, Z)
            ent["move"] = r["move"]
            ent["axis"] = model_axis(r["axis"])
            ent["travel"] = round(r["travel"] / 1000.0, 4) if r["move"] == "slide" else r["travel"]
            ent["units"] = "metres" if r["move"] == "slide" else "degrees"
            ent["note"] = r["note"]
        parts.append(ent)
    rig["parts"] = parts
    rig["states"] = states
    with open(os.path.join(art, W.name + ".rig.json"), "w") as f:
        json.dump(rig, f, indent=1)
        f.write("\n")
    STATS["rig"] = rig
    # --- the bake scene: lows and highs in the working frame
    keep = []
    for name, o in lows.items():
        to_work(o)
        core.weighted_normals(o, keep_sharp=True)
        o.name = name + "_low"
        o["part"] = name
        keep.append(o)
    for name, hs in highs.items():
        for h in hs:
            to_work(h)
            h["part"] = name
            keep.append(h)
    core.remove([o for o in bpy.data.objects if o not in keep])
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, "bake.blend"))
    STATS["files"] = {"bake_blend": os.path.join(OUT, "bake.blend"), "fbx": fbx}
    log("wrote", fbx, "and bake.blend")


# ----------------------------------------------------------------------------- renders


def look(objs, folder, materials=None, matcap=False):
    if not RENDER:
        return
    review.scene(1400, 900, samples=SAMPLES)
    if matcap:
        review.matcap(objs)
    else:
        review.studio(objs, "anod_type2", materials=materials, exposure=0.6)
    for name, tgt, d, w, ortho in W.views:
        # the top view: forward to the image right, weapon right down (as the reference's top mask)
        review.camera(tgt, d, width_mm=w, ortho=ortho, up=(-1.0, 0.0, 0.0) if name == "top" else (0.0, 0.0, 1.0))
        review.render(os.path.join(folder, name + ".png"))


def main(weapon):
    global W, P
    W, P = weapon, weapon.parts
    bpy.ops.wm.read_factory_settings(use_empty=True)
    os.makedirs(OUT, exist_ok=True)
    lows, highs = None, None
    if "hard" in STAGES:
        objs = build_hard(1)
        look(list(objs.values()), os.path.join(OUT, "hard"), matcap=True)
        core.remove(list(objs.values()))
    if any(s in STAGES for s in ("low", "export", "check", "look")):
        lows = build_lows()
    if "look" in STAGES:
        look(list(lows.values()), os.path.join(OUT, "look"), materials={k: W.finish[k] if W.finish[k] in review_finishes() else "anod_type2"
                                                                         for k in lows})
    if any(s in STAGES for s in ("high", "export", "check")):
        highs = build_highs()
    if "check" in STAGES:
        err = {}
        for name, lo in lows.items():
            hi = highs[name][0]
            e = H.surface_error(lo, hi, samples=20000)
            err[name] = {k: round(v, 4) for k, v in e.items()}
            log("low->high %-15s %s" % (name, err[name]))
        STATS["low_to_high_mm"] = err
    if "export" in STAGES:
        export(lows, highs)
    STATS["seconds"] = round(time.time() - T0, 1)
    with open(os.path.join(OUT, "build_stats.json"), "w") as f:
        json.dump(STATS, f, indent=1, default=float)
    log("done")


def review_finishes():
    return set(json.load(open(review.FINISHES))["finishes"])


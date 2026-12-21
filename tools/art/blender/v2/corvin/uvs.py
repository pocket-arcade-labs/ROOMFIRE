"""
CorvinAR7 v2 UVs, round 1 review (fpad M5, armorer S1): the kit's smart projection cut the weapon
into 789 islands (thin fillet strips on their own, every cylinder in 55 degree wedges) and the atlas
held 46 % detail. Here each part is cut along its hard edges only, like a hand-marked hard-surface
unwrap:

  1. seams on edges turning more than seam_deg (default 50: the machined corners; fillets and
     edge breaks, whose segments turn 10 to 30 degrees each, stay inside their face's island);
  2. a region (faces joined across non-seam edges) that is not a disc (a tube: the barrel, the
     buffer tube, a pin's shank; a ring: an end face round a bore) gets one more seam, the shortest
     path between two of its boundary loops, preferring the hidden side (down and right in the pack
     frame), until it is a disc;
  3. one angle-based unwrap of the whole part over those seams; every island is then scaled to its
     own 3D area (the same texel density across the part), and an island the unwrap stretched
     (per-triangle scale p95 / p5 over stretch_max, or folded triangles) is unwrapped again by smart
     projection on its own;
  4. all parts packed together with an 8 px margin (bake_masks dilates into it), and the density
     scale searched upward until the atlas is full (the kit's layout only ever scaled down).

The parts' relative densities are parts.py's; the report has the islands, the stretch and the fill.
"""
import heapq
import math

import bmesh
import bpy
import numpy as np

from kit import uv as kuv


def _regions(bm, seam):
    """Face regions across non-seam edges: list of face index lists."""
    seen = set()
    out = []
    for f in bm.faces:
        if f.index in seen:
            continue
        stack, reg = [f], []
        seen.add(f.index)
        while stack:
            g = stack.pop()
            reg.append(g.index)
            for e in g.edges:
                if seam[e.index]:
                    continue
                for h in e.link_faces:
                    if h.index not in seen:
                        seen.add(h.index)
                        stack.append(h)
        out.append(reg)
    return out


def _region_topology(bm, reg, seam):
    """Euler characteristic of the region cut open along its seams (V' - E' + F, the cut edges and
    the vertices on them counted once per side), its vertices, edges and border edges."""
    fset = set(reg)
    vs, es, bnd = set(), set(), set()
    parent = {}

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a
    n_e = 0
    for fi in reg:
        f = bm.faces[fi]
        for v in f.verts:
            vs.add(v.index)
            parent.setdefault((fi, v.index), (fi, v.index))
        for e in f.edges:
            if e.index in es:
                continue
            es.add(e.index)
            inside = [h for h in e.link_faces if h.index in fset]
            if seam[e.index] or len(inside) < 2:
                bnd.add(e.index)
                n_e += len(inside)
            else:
                n_e += 1
                a, b = inside
                for v in e.verts:
                    for key in ((a.index, v.index), (b.index, v.index)):
                        parent.setdefault(key, key)
                    parent[find((a.index, v.index))] = find((b.index, v.index))
    n_v = len({find(k) for k in parent})
    return n_v - n_e + len(reg), vs, es, bnd


def _loops(bm, bnd):
    """Connected components of the boundary edges (by shared vertices)."""
    parent = {}

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a
    for ei in bnd:
        e = bm.edges[ei]
        a, b = e.verts[0].index, e.verts[1].index
        parent.setdefault(a, a)
        parent.setdefault(b, b)
        parent[find(a)] = find(b)
    comps = {}
    for v in parent:
        comps.setdefault(find(v), set()).add(v)
    return list(comps.values())


def _cut_path(bm, es, src, dst, hide):
    """Shortest path over region edges es from vertex set src to vertex set dst; edge cost is its
    length, cheaper on the hidden side (hide(v) in 0..1, 1 hidden)."""
    adj = {}
    for ei in es:
        e = bm.edges[ei]
        a, b = e.verts
        w = e.calc_length() * (1.6 - 0.8 * 0.5 * (hide(a) + hide(b)))
        adj.setdefault(a.index, []).append((b.index, w, ei))
        adj.setdefault(b.index, []).append((a.index, w, ei))
    dist = {v: 0.0 for v in src}
    prev = {}
    pq = [(0.0, v) for v in src]
    heapq.heapify(pq)
    while pq:
        d, v = heapq.heappop(pq)
        if d > dist.get(v, 1e30):
            continue
        if v in dst:
            path = []
            while v in prev:
                v, ei = prev[v]
                path.append(ei)
            return path
        for u, w, ei in adj.get(v, []):
            nd = d + w
            if nd < dist.get(u, 1e30):
                dist[u] = nd
                prev[u] = (v, ei)
                heapq.heappush(pq, (nd, u))
    return []


def mark_seams(o, seam_deg=50.0, hide_dir=(0.6, 0.0, -0.8), keep=None):
    """Seams on the hard edges (except where keep(a, b) says the edge joins, e.g. a rail's corrugated
    top: its teeth, slot walls and floors unfold flat along the rail as one island), then cuts until
    every region is a disc."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bm.edges.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    bm.verts.ensure_lookup_table()
    lim = math.radians(seam_deg)
    seam = [len(e.link_faces) != 2 or (e.calc_face_angle(0.0) > lim and not (keep is not None and keep(tuple(e.verts[0].co), tuple(e.verts[1].co))))
            for e in bm.edges]
    hd = np.array(hide_dir, float)
    hd /= np.linalg.norm(hd)
    co = np.array([v.co for v in bm.verts])
    c0 = co.mean(0)
    proj = (co - c0) @ hd
    lo, hi = proj.min(), proj.max()

    def hide(v):
        return float((proj[v.index] - lo) / max(hi - lo, 1e-9))

    cuts = 0
    for _ in range(40):
        changed = False
        for reg in _regions(bm, seam):
            chi, vs, es, bnd = _region_topology(bm, reg, seam)
            if chi == 1:
                continue
            loops = _loops(bm, bnd)
            if len(loops) >= 2:
                path = _cut_path(bm, es - bnd, loops[0], set().union(*loops[1:]), hide)
            elif len(loops) == 1 and chi < 1:
                # one border but a handle (a torus-like region): cut from the border round the far side
                path = _cut_path(bm, es - bnd, loops[0], set(vs) - loops[0], hide)[:1]
            else:
                # closed (no border): open it along the most hidden edge
                best = max(es, key=lambda ei: hide(bm.edges[ei].verts[0]) + hide(bm.edges[ei].verts[1]))
                path = [best]
            for ei in path:
                if not seam[ei]:
                    seam[ei] = True
                    changed = True
                    cuts += 1
        if not changed:
            break
    for e in bm.edges:
        e.seam = seam[e.index]
    bm.to_mesh(o.data)
    bm.free()
    o.data.update()
    return cuts


def _tri_scale(o):
    uv, a2, a3, vt = kuv._uv_and_area(o)
    return uv, a2, a3, vt


def _island_ids(o):
    """Island id per polygon (union-find over UV corners: the kit's rule)."""
    me = o.data
    n = len(me.loops)
    uv = np.empty(n * 2)
    me.uv_layers.active.data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 2)
    lv = np.empty(n, np.int64)
    me.loops.foreach_get("vertex_index", lv)
    key = np.concatenate([lv[:, None], np.round(uv * 2 ** 20).astype(np.int64)], 1)
    _, inv = np.unique(key, axis=0, return_inverse=True)
    inv = inv.ravel()
    parent = np.arange(inv.max() + 1)

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    poly_first = []
    for p in me.polygons:
        ids = inv[p.loop_start:p.loop_start + p.loop_total]
        r = find(ids[0])
        for i in ids[1:]:
            parent[find(i)] = r
        poly_first.append(ids[0])
    return np.array([find(i) for i in poly_first])


def _poly_measure(o):
    me = o.data
    uv = np.empty(len(me.loops) * 2)
    me.uv_layers.active.data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 2)
    a3 = np.empty(len(me.polygons))
    me.polygons.foreach_get("area", a3)
    a2 = np.zeros(len(me.polygons))
    for p in me.polygons:
        q = uv[p.loop_start:p.loop_start + p.loop_total]
        x, y = q[:, 0], q[:, 1]
        a2[p.index] = 0.5 * (np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1)))
    return uv, a2, a3


def _select_faces(o, mask):
    me = o.data
    me.polygons.foreach_set("select", mask.tolist())
    me.update()


def unwrap_part(o, seam_deg=50.0, stretch_max=1.7, fallback_deg=55.0, keep=None):
    if not o.data.uv_layers:
        o.data.uv_layers.new(name="UVMap")
    cuts = mark_seams(o, seam_deg, keep=keep)
    kuv._select_only([o])
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.unwrap(method="ANGLE_BASED", fill_holes=True, correct_aspect=True, margin=0.0)
    bpy.ops.object.mode_set(mode="OBJECT")
    redo = np.zeros(len(o.data.polygons), bool)
    isl = _island_ids(o)
    uv, a2, a3 = _poly_measure(o)
    bad_islands = 0
    for i in np.unique(isl):
        m = isl == i
        s = np.sqrt(np.abs(a2[m]) / np.maximum(a3[m], 1e-12))
        w = a3[m]
        if w.sum() < 1e-9:
            continue
        # folded: triangles whose UV winding disagrees with the island's majority
        sg = np.sign(a2[m])
        maj = np.sign((a2[m]).sum()) or 1.0
        fold = float(w[sg != maj].sum() / w.sum())
        q5, q95 = kuv._wquant(s, w, [0.05, 0.95])
        if fold > 0.002 or q95 / max(q5, 1e-12) > stretch_max:
            redo |= m
            bad_islands += 1
    if redo.any():
        _select_faces(o, redo)
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.uv.smart_project(angle_limit=math.radians(fallback_deg), island_margin=0.0, area_weight=0.0,
                                 correct_aspect=True, scale_to_bounds=False)
        bpy.ops.object.mode_set(mode="OBJECT")
    # every island to its own 3D area (one density across the part)
    isl = _island_ids(o)
    uv, a2, a3 = _poly_measure(o)
    me = o.data
    lp = np.repeat(np.arange(len(me.polygons)), [p.loop_total for p in me.polygons])
    for i in np.unique(isl):
        m = isl == i
        A2, A3 = float(np.abs(a2[m]).sum()), float(a3[m].sum())
        if A2 < 1e-15 or A3 < 1e-12:
            continue
        k = math.sqrt(A3 / A2)
        lm = m[lp]
        c = uv[lm].mean(0)
        uv[lm] = (uv[lm] - c) * k + c
    me.uv_layers.active.data.foreach_set("uv", uv.ravel())
    _select_faces(o, np.ones(len(me.polygons), bool))
    return {"seam_cuts": cuts, "refit_islands": bad_islands, "refit_area_share": round(float(a3[redo].sum() / a3.sum()), 4)}


def layout(items, size=4096, margin_px=8, seam_deg=50.0, log=print, keep=None):
    """items [(object mm, relative px/mm)]: unwrap each part, then pack every island at the largest
    common density scale that fits. keep: {object name: keep(a, b)} edges that never seam."""
    info = {"size": size, "margin_px": margin_px, "seam_deg": seam_deg, "objects": {}}
    for o, dens in items:
        info["objects"][o.name] = unwrap_part(o, seam_deg, keep=(keep or {}).get(o.name))
    base = {}
    for o, dens in items:
        uv, a2, a3 = _poly_measure(o)
        base[o.name] = np.empty(len(o.data.loops) * 2)
        o.data.uv_layers.active.data.foreach_get("uv", base[o.name])
        # uv units per mm now: sqrt(A2 / A3)
        info["objects"][o.name]["unit_per_mm"] = math.sqrt(float(np.abs(a2).sum()) / float(a3.sum()))
    objs = [o for o, _ in items]

    def pack(scale):
        for o, dens in items:
            u = base[o.name].reshape(-1, 2)
            k = dens * scale / size / info["objects"][o.name]["unit_per_mm"]
            o.data.uv_layers.active.data.foreach_set("uv", (u * k).ravel())
        kuv._select_only(objs)
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.select_all(action="SELECT")
        bpy.ops.uv.pack_islands(udim_source="CLOSEST_UDIM", rotate=True, rotate_method="AXIS_ALIGNED", scale=False,
                                merge_overlap=False, margin_method="ADD", margin=margin_px / float(size), shape_method="CONCAVE")
        bpy.ops.object.mode_set(mode="OBJECT")
        lo, hi = np.full(2, np.inf), np.full(2, -np.inf)
        for o in objs:
            u = np.empty(len(o.data.loops) * 2)
            o.data.uv_layers.active.data.foreach_get("uv", u)
            u = u.reshape(-1, 2)
            lo, hi = np.minimum(lo, u.min(0)), np.maximum(hi, u.max(0))
        return bool((lo >= -1e-6).all() and (hi <= 1 + 1e-6).all())

    lo_s, hi_s = 0.5, 1.0
    while pack(hi_s):
        lo_s, hi_s = hi_s, hi_s * 1.15
    for _ in range(7):
        mid = 0.5 * (lo_s + hi_s)
        if pack(mid):
            lo_s = mid
        else:
            hi_s = mid
        log("uv pack scale %.3f..%.3f" % (lo_s, hi_s))
    assert pack(lo_s), "uv: no fit"
    used = 0.0
    total_isl = 0
    for o, dens in items:
        uv, a2, a3, vt = kuv._uv_and_area(o)
        d = np.sqrt(a2 / np.maximum(a3, 1e-12)) * size
        ok = a3 > 1e-6
        q = kuv._wquant(d[ok], a3[ok], [0.1, 0.5, 0.9])
        n_isl = kuv.islands(vt, uv)
        total_isl += n_isl
        info["objects"][o.name].update({"target_px_per_mm": round(dens * lo_s, 3), "px_per_mm_p10_p50_p90": [round(v, 2) for v in q],
                                         "islands": n_isl, "uv_area_share": round(float(a2.sum()), 4)})
        used += float(a2.sum())
    info["density_scale"] = round(lo_s, 4)
    info["atlas_used_share"] = round(used, 4)
    info["islands"] = total_isl
    info["fits"] = True
    return info

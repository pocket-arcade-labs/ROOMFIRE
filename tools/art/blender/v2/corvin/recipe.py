"""
Feature recipes: each part of a v2 weapon is described ONCE as a tree of solids, unions,
intersections and cuts, and the same tree is evaluated twice (foundation review round 2, techart M1
and tools M4: the round 1 chain's low and high were two different solids, so 10.5 % of the bake
missed):

    hard(tree, hi=False)  exact mesh booleans (kit.core) at the low's segment counts: the low poly's
                          source, chamfered by lowpoly() below
    hard(tree, hi=True)   the same booleans at the high's segment counts: the hard reference the high
                          is measured against
    sdf(tree)             the same solids (hi segment counts) as an hp_sdf expression, where every
                          join and cut may carry a fillet, then the part's closing / opening: the high

A node marked hi_only() exists only in the high (a shallow recess, a raised land, a pin head's seat:
detail the normal map carries, kept within the bake cage); lo_only() only in the low (a simpler
stand-in). Nothing else differs, so low and high enclose the same volume up to the fillets, the edge
breaks and the arc facets, and stage "check" in build.py measures exactly that.

Units are millimetres in the pack frame (x right, y forward, z up from the bore).
"""
import hashlib
import math
import os
import sys

import bmesh
import bpy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
BL = os.path.dirname(os.path.dirname(HERE))
if BL not in sys.path:
    sys.path.insert(0, BL)
import hp_sdf as H  # noqa: E402
from kit import core  # noqa: E402


class Node:
    hi_only = False
    lo_only = False

    def keep(self, hi):
        return not ((self.hi_only and not hi) or (self.lo_only and hi))


class Solid(Node):
    """A leaf: fn(hi) returns a closed mesh object (or a list of them, joined: overlapping shells are
    unioned by the first boolean that sees them). hi selects the segment counts."""

    def __init__(self, name, fn):
        self.name, self.fn = name, fn

    def build(self, hi):
        o = self.fn(hi)
        if isinstance(o, (list, tuple)):
            # overlapping shells are unioned here: a joined, self-intersecting object makes the exact
            # solver drop shells in the booleans that follow (the buffer tube vanished in round 1)
            o = core.union(self.name, list(o)) if len(o) > 1 else o[0]
        o.name = self.name
        return o


class Union(Node):
    def __init__(self, *items, fillet=0.0, chamfer=0.0, blend=0.0):
        self.items, self.fillet, self.chamfer, self.blend = list(items), fillet, chamfer, blend


class Inter(Node):
    def __init__(self, *items, fillet=0.0):
        self.items, self.fillet = list(items), fillet


class Sub(Node):
    def __init__(self, base, *cutters, fillet=0.0):
        self.base, self.cutters, self.fillet = base, list(cutters), fillet


class Break(Node):
    """Edge break (opening) of a sub-tree in the high only; the low takes the sub-tree as it is."""

    def __init__(self, child, r):
        self.child, self.r = child, r


class Close(Node):
    """Closing (concave rounds) of a sub-tree in the high only."""

    def __init__(self, child, r):
        self.child, self.r = child, r


def hi_only(n):
    n.hi_only = True
    return n


def lo_only(n):
    n.lo_only = True
    return n


def _kids(n, hi):
    return [c for c in n if c.keep(hi)]


def hard(n, hi, name="part"):
    """Exact evaluation: one closed object (mm). Consumes the leaves it builds."""
    if isinstance(n, Solid):
        return n.build(hi)
    if isinstance(n, (Break, Close)):
        return hard(n.child, hi, name)
    if isinstance(n, Union):
        objs = [hard(c, hi, name) for c in _kids(n.items, hi)]
        if len(objs) == 1:
            return objs[0]
        return core.union(name, objs)
    if isinstance(n, Inter):
        objs = [hard(c, hi, name) for c in _kids(n.items, hi)]
        if len(objs) == 1:
            return objs[0]
        return core.intersect(name, objs)
    if isinstance(n, Sub):
        base = hard(n.base, hi, name)
        cut = [hard(c, hi, name + "_cut") for c in _kids(n.cutters, hi)]
        if cut:
            core.boolean(base, cut)
        base.name = name
        return base
    raise TypeError(n)


def sdf(n):
    """The hp_sdf expression of the tree (leaves at the high's segment counts)."""
    if isinstance(n, Solid):
        return H.mesh(n.build(True))
    if isinstance(n, Break):
        return H.edge_break(sdf(n.child), n.r)
    if isinstance(n, Close):
        return H.fill_concave(sdf(n.child), n.r)
    if isinstance(n, Union):
        items = [sdf(c) for c in _kids(n.items, True)]
        return H.union(*items, fillet=n.fillet, chamfer=n.chamfer, blend=n.blend)
    if isinstance(n, Inter):
        items = [sdf(c) for c in _kids(n.items, True)]
        return H.intersect(*items, fillet=n.fillet)
    if isinstance(n, Sub):
        cut = [sdf(c) for c in _kids(n.cutters, True)]
        return H.subtract(sdf(n.base), *cut, fillet=n.fillet)
    raise TypeError(n)


def mesh_hash(objs, h=None):
    """sha1 over the vertex positions (0.1 micron) and faces of objects."""
    h = h or hashlib.sha1()
    for o in objs:
        me = o.data
        co = np.empty(len(me.vertices) * 3)
        me.vertices.foreach_get("co", co)
        h.update(np.round(co * 1e4).astype(np.int64).tobytes())
        fv = np.empty(len(me.loops), np.int64)
        me.loops.foreach_get("vertex_index", fv)
        h.update(fv.tobytes())
    return h


def expr_hash(e, h=None):
    """sha1 of an hp_sdf expression: its operations, parameters and source meshes."""
    h = h or hashlib.sha1()
    h.update(e.op.encode())
    h.update(repr(e.val if e.op != "mesh" else len(e.val)).encode())
    if e.op == "mesh":
        mesh_hash(list(e.val), h)
    for a in e.args:
        if isinstance(a, H.Expr):
            expr_hash(a, h)
        else:
            h.update(repr(a).encode())
    return h


# ============================================================================= the low poly cage


def lowpoly(o, chamfer=0.5, angle=30.0, keep_sharp=None, max_aspect=40.0, min_feature=0.06):
    """hp_sdf.lowpoly with a per-edge exclusion: keep_sharp(a, b) (edge end points, mm) returns True
    for convex edges that stay sharp (the rail's teeth: 45 slots x 8 chamfered edges would cost 2,500
    triangles; the bake rounds them). Otherwise the same cage: tidy strips under min_feature, one
    chamfer segment on convex edges over angle whose slide edges are longer than 2 x chamfer, long thin
    faces split, triangulated, coplanar pairs flipped, weighted normals."""
    core.clean(o, dissolve_deg=0.5, merge=1e-3)
    if min_feature:
        before = o.data.copy()
        h0 = core.health(o)
        core.tidy(o, dist=min_feature)
        h1 = core.health(o)
        if h1["open_edges"] + h1["nonmanifold_edges"] > h0["open_edges"] + h0["nonmanifold_edges"]:
            old = o.data
            o.data = before
            bpy.data.meshes.remove(old)
        else:
            bpy.data.meshes.remove(before)
    if chamfer > 0:
        keep_me = o.data.copy()
        h0 = core.health(o)
        bm = bmesh.new()
        bm.from_mesh(o.data)
        lay = bm.edges.layers.float.get("bevel_weight_edge") or bm.edges.layers.float.new("bevel_weight_edge")
        lim = math.radians(angle)
        short = 2.0 * chamfer
        sharp = []
        n_bev = 0
        for e in bm.edges:
            turn = len(e.link_faces) == 2 and e.calc_face_angle(0.0) > lim
            ok = turn and e.is_convex
            if ok:
                ok = all(f is e or f.calc_length() > short for v in e.verts for f in v.link_edges)
            if ok and keep_sharp is not None:
                ok = not keep_sharp(tuple(e.verts[0].co), tuple(e.verts[1].co))
            e[lay] = 1.0 if ok else 0.0
            n_bev += ok
            sharp.append(bool(turn and not ok))
        bm.to_mesh(o.data)
        bm.free()
        a = o.data.attributes.get("sharp_edge") or o.data.attributes.new("sharp_edge", "BOOLEAN", "EDGE")
        a.data.foreach_set("value", sharp)
        m = o.modifiers.new("bevel", "BEVEL")
        m.width = chamfer
        m.segments = 1
        m.limit_method = "WEIGHT"
        m.use_clamp_overlap = True
        m.miter_outer = "MITER_SHARP"
        m.harden_normals = False
        m.face_strength_mode = "FSTR_ALL"
        o.data.polygons.foreach_set("use_smooth", [True] * len(o.data.polygons))
        core.apply_mods(o)
        core.tidy(o)
        h1 = core.health(o)
        if h1["open_edges"] + h1["nonmanifold_edges"] > h0["open_edges"] + h0["nonmanifold_edges"]:
            # the bevel tore the mesh (clamped chamfers meeting on a curved part): no chamfer here
            old = o.data
            o.data = keep_me
            bpy.data.meshes.remove(old)
            o["chamfer_dropped"] = True
            return lowpoly(o, 0.0, angle, keep_sharp, max_aspect, 0.0)
        bpy.data.meshes.remove(keep_me)
    else:
        sharp = []
        bm = bmesh.new()
        bm.from_mesh(o.data)
        for e in bm.edges:
            sharp.append(bool(len(e.link_faces) == 2 and e.calc_face_angle(0.0) > math.radians(angle)))
        bm.free()
        a = o.data.attributes.get("sharp_edge") or o.data.attributes.new("sharp_edge", "BOOLEAN", "EDGE")
        a.data.foreach_set("value", sharp)
    dissolve_valence2(o)
    # variants: long faces split (and thin strips projected) or not; keep the closed one that is cheapest
    # (rule below)
    base = o.data
    area0 = mesh_area(base)
    tried = []
    for split, project in (((True, True), (True, False), (False, False)) if max_aspect else ((False, False),)):
        o.data = base.copy()
        if split:
            split_long_edges(o, max_aspect)
        _finish(o, max_aspect, project)
        h = core.health(o)
        bad = h["open_edges"] + h["nonmanifold_edges"] + h["degenerate_tris"]
        # every step keeps the surface: more area means faces laid over an opening (a split across a
        # concave n-gon's notch closed the upper's ejection port with a zero-thickness double wall)
        if abs(mesh_area(o.data) - area0) > 1e-3 * area0:
            bad += 1000
        # a variant with slivers under 1 % of its triangles (the gate allows 3 % over the asset) wins on
        # triangle count; otherwise a sliver is worth eight triangles
        clean = h["sliver_tris"] <= 0.01 * h["tris"]
        tried.append(((bad, not clean, h["tris"] + (0 if clean else 8 * h["sliver_tris"])), o.data, split, project))
    tried.sort(key=lambda t: t[0])
    o.data = tried[0][1]
    o["split_long"], o["strips_projected"] = tried[0][2], tried[0][3]
    o["variants"] = repr([(t[2], t[3], t[0]) for t in tried])
    for t in tried[1:]:
        bpy.data.meshes.remove(t[1])
    bpy.data.meshes.remove(base)
    mark_sharp(o, angle)
    core.weighted_normals(o, keep_sharp=True)
    return o


def split_long_edges(o, max_aspect=40.0, min_width=0.01):
    """kit core.split_long_faces' cuts (no triangle of a thin face longer than max_aspect x its width),
    as vertices on the edges only: bmesh subdivide_edges also joins the new vertices across a face,
    and across a concave n-gon (the upper's right wall round the ejection port's notch) that edge
    runs outside the face and closed the port with a zero-thickness double wall."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    cuts = {}
    for f in bm.faces:
        if len(f.verts) < 4:
            continue
        ln = [x.calc_length() for x in f.edges]
        width = 2.0 * f.calc_area() / max(sum(ln), 1e-12)
        if width <= min_width:
            continue
        lim = max_aspect * width
        for e, L in zip(f.edges, ln):
            if len(e.link_faces) != 2 or any(len(lf.verts) == 3 and lf.calc_area() < 1e-9 for lf in e.link_faces):
                continue
            n = int(math.ceil(L / lim)) - 1
            if n > 0:
                cuts[e] = max(cuts.get(e, 0), n)
    for e, n in cuts.items():
        a, b = e.verts
        cur = e
        for k in range(n):
            # 1 / (n - k + 1) of what is left from a's end: n even cuts
            _, a = bmesh.utils.edge_split(cur, a, 1.0 / (n - k + 1))
            cur = next(x for x in a.link_edges if x.other_vert(a) is b)
    bm.to_mesh(o.data)
    bm.free()
    o.data.update()
    return sum(cuts.values())


def mesh_area(me):
    a = np.empty(len(me.polygons))
    me.polygons.foreach_get("area", a)
    return float(a.sum())


def guarded(o, step):
    """Run a mesh step; undo it if the mesh has more open or non-manifold edges afterwards."""
    before = o.data.copy()
    h0 = core.health(o)
    step()
    h1 = core.health(o)
    if h1["open_edges"] + h1["nonmanifold_edges"] > h0["open_edges"] + h0["nonmanifold_edges"]:
        old = o.data
        o.data = before
        bpy.data.meshes.remove(old)
        return False
    bpy.data.meshes.remove(before)
    return True


def drop_twin_tris(o, max_area=1e-3):
    """Two n-gons that share a chain of collinear vertices (a subdivided edge whose middle vertex has
    only the two faces) can each triangulate an ear from that chain: the same flat triangle twice, and
    the chain's chord then has four faces. Delete such twins and the orphaned middle vertex: the
    surface is unchanged (the vertex lies on the chord)."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    groups = {}
    for f in bm.faces:
        if len(f.verts) == 3:
            groups.setdefault(frozenset(v.index for v in f.verts), []).append(f)
    kill = [f for fs in groups.values() if len(fs) > 1 and all(f.calc_area() < max_area for f in fs) for f in fs]
    if kill:
        bmesh.ops.delete(bm, geom=kill, context="FACES_ONLY")
        loose_e = [e for e in bm.edges if not e.link_faces]
        bmesh.ops.delete(bm, geom=loose_e, context="EDGES")
        loose_v = [v for v in bm.verts if not v.link_faces]
        bmesh.ops.delete(bm, geom=loose_v, context="VERTS")
    bm.to_mesh(o.data)
    bm.free()
    o.data.update()
    return len(kill)


def _finish(o, max_aspect, project):
    if project:
        before = o.data.copy()
        project_strips(o)
        core.triangulate(o)
        drop_twin_tris(o)
        h = core.health(o)
        if h["open_edges"] + h["nonmanifold_edges"]:
            old = o.data
            o.data = before
            bpy.data.meshes.remove(old)
            core.triangulate(o)
            drop_twin_tris(o)
        else:
            bpy.data.meshes.remove(before)
    else:
        core.triangulate(o)
        drop_twin_tris(o)
    core.tidy(o, dist=0.012)          # no triangle keeps an edge under the gate's 0.01 mm weld
    core.triangulate(o)
    drop_twin_tris(o)
    flip_flat(o)
    if max_aspect:
        core.beautify_planar(o)
        flip_flat(o)


def _tri_shape(f):
    ln = [e.calc_length() for e in f.edges]
    area = f.calc_area()
    L = max(ln)
    s = min(ln)
    h = 2.0 * area / max(L, 1e-12)
    vs = [v.co for v in f.verts]
    ang = 180.0
    for i in range(3):
        u, w = vs[(i + 1) % 3] - vs[i], vs[(i + 2) % 3] - vs[i]
        if u.length < 1e-12 or w.length < 1e-12:
            return ln, area, h, 0.0
        ang = min(ang, math.degrees(u.angle(w)))
    return ln, area, h, ang


def flip_flat(o, min_area=2e-4, rounds=6, cap_h=0.01, needle=0.3, sliver_deg=1.0):
    """Triangles the gate calls degenerate or slivers, fixed without moving the surface:
    - caps (a vertex within cap_h mm of the opposite, longest edge: boolean T-junctions, a slot floor's
      corners on a band's edge) lose that edge by rotation with the neighbour across it. The cap is flat
      on a line that lies in the neighbour's plane, so the two new triangles cover exactly the old ones;
    - needles (a shortest edge under needle mm, smallest angle under sliver_deg) collapse that edge to its
      midpoint (the surface moves by at most needle / 2).
    A round whose result opens the mesh is undone."""
    for _ in range(rounds):
        bm = bmesh.new()
        bm.from_mesh(o.data)
        bad = []
        for f in bm.faces:
            if len(f.verts) != 3:
                continue
            ln, area, h, ang = _tri_shape(f)
            if area < min_area or ang < sliver_deg:
                bad.append(f)
        n = 0
        collapse = []
        for f in bad:
            if not f.is_valid:
                continue
            ln, area, h, ang = _tri_shape(f)
            es = sorted(f.edges, key=lambda x: x.calc_length())
            if es[0].calc_length() < needle and es[0].calc_length() < 0.25 * es[1].calc_length():
                collapse.append(es[0])
                continue
            if h >= cap_h and area >= min_area:
                continue
            e = es[-1]
            if len(e.link_faces) != 2:
                continue
            other = e.link_faces[0] if e.link_faces[1] == f else e.link_faces[1]
            if _tri_shape(other)[3] < sliver_deg and other in bad and _tri_shape(other)[2] < cap_h:
                continue                 # a fan of flat triangles: flip from the end with a real neighbour first
            if bmesh.utils.edge_rotate(e, True) is not None:
                n += 1
        seen = set()
        col = []
        for e in collapse:
            if e.is_valid and not (set(e.verts) & seen):
                seen.update(e.verts)
                col.append(e)
        if col:
            bmesh.ops.collapse(bm, edges=col, uvs=False)
            n += len(col)
        before = o.data.copy()
        h0 = core.health(o)
        bm.to_mesh(o.data)
        bm.free()
        o.data.update()
        h1 = core.health(o)
        if h1["open_edges"] + h1["nonmanifold_edges"] > h0["open_edges"] + h0["nonmanifold_edges"] or \
                h1["sliver_tris"] + h1["degenerate_tris"] > h0["sliver_tris"] + h0["degenerate_tris"]:
            old = o.data
            o.data = before
            bpy.data.meshes.remove(old)
            break
        bpy.data.meshes.remove(before)
        if not bad or not n:
            break


def dissolve_valence2(o, tol=0.05):
    """A vertex with only two edges sits on a crease shared by the same two faces twice (dissolve_deg
    merges the faces of a loft's near-flat side into n-gons that share a chain of edges). Both n-gons'
    triangulations can then emit the same triangle and the mesh opens: dissolve such vertices when they
    lie within tol mm of the line through their neighbours."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    vs = []
    for v in bm.verts:
        if len(v.link_edges) != 2:
            continue
        a, b = (e.other_vert(v).co for e in v.link_edges)
        d = b - a
        if d.length < 1e-9:
            continue
        t = (v.co - a).dot(d) / d.length_squared
        if (a + d * t - v.co).length <= tol:
            vs.append(v)
    if vs:
        bmesh.ops.dissolve_verts(bm, verts=vs)
    bm.to_mesh(o.data)
    bm.free()
    o.data.update()
    return len(vs)


def project_strips(o, max_w=2.0, min_aspect=12.0, min_gap=0.5, rounds=6):
    """A thin strip n-gon (the rail's 0.6 mm flat at its widest point, a chamfer band) with vertices on
    one long edge only (the slots' floor corners) triangulates as two fans of needles from its end
    corners. Insert the vertices' projections across the strip on the opposite long edge, so the strip
    becomes a row of quads; neighbours that are thin strips too get the same treatment next round.
    Vertices go on existing edges only: the surface does not move."""
    total = 0
    for _ in range(rounds):
        bm = bmesh.new()
        bm.from_mesh(o.data)
        cuts = {}
        for f in bm.faces:
            if len(f.verts) < 5:
                continue
            per = f.calc_perimeter()
            w = 2.0 * f.calc_area() / max(per, 1e-12)
            if w > max_w or w < 1e-3:
                continue
            el = max(f.edges, key=lambda x: x.calc_length())
            d = (el.verts[1].co - el.verts[0].co).normalized()
            p0 = el.verts[0].co.copy()
            ts = {v: (v.co - p0).dot(d) for v in f.verts}
            if (max(ts.values()) - min(ts.values())) / w < min_aspect:
                continue
            for e in f.edges:
                a, b = e.verts
                ed = b.co - a.co
                if ed.length < 2.0 * min_gap or abs(ed.normalized().dot(d)) < 0.985:
                    continue
                t0, t1 = sorted((ts[a], ts[b]))
                for v, t in ts.items():
                    if v not in (a, b) and t0 + min_gap < t < t1 - min_gap:
                        # the fraction along e where the strip's cross-line through v meets it
                        fac = (t - ts[a]) / (ts[b] - ts[a])
                        cuts.setdefault(e, []).append(fac)
        n = 0
        for e, facs in cuts.items():
            if not e.is_valid:
                continue
            a, b = e.verts
            L = e.calc_length()
            keep = []
            for fac in sorted(facs):
                if fac * L < min_gap or (1.0 - fac) * L < min_gap:
                    continue
                if not keep or (fac - keep[-1]) * L > min_gap:
                    keep.append(fac)
            cur, fcur, edge = a, 0.0, e
            for fac in keep:
                local = (fac - fcur) / (1.0 - fcur)
                ne, nv = bmesh.utils.edge_split(edge, cur, local)
                n += 1
                cur, fcur = nv, fac
                edge = next((x for x in nv.link_edges if x.other_vert(nv) == b), None)
                if edge is None:
                    break
        bm.to_mesh(o.data)
        bm.free()
        o.data.update()
        total += n
        if not n:
            break
    return total


def mark_sharp(o, angle=30.0):
    """Every edge turning more than angle is sharp (split normals); the rest smooth."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    lim = math.radians(angle)
    sharp = [bool(len(e.link_faces) != 2 or e.calc_face_angle(0.0) > lim) for e in bm.edges]
    bm.free()
    a = o.data.attributes.get("sharp_edge") or o.data.attributes.new("sharp_edge", "BOOLEAN", "EDGE")
    a.data.foreach_set("value", sharp)
    o.data.polygons.foreach_set("use_smooth", [True] * len(o.data.polygons))

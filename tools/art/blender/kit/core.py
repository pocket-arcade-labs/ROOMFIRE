"""
Core geometry for the part kit (art pipeline v2): 2D profiles, solids, booleans, bevels, normals,
placement and mesh health. Every kit module builds on these.

Units and frame. The kit works in MILLIMETRES: one Blender unit is one millimetre while a part is
built, which keeps the exact boolean solver and the SDF voxel grids (0.1 to 0.2 mm) well inside
float precision. to_metres() scales a finished object by 0.001 for the game's metre frame. Each
builder documents its local axes; place() moves a part onto a point and a direction.

Every builder returns a new mesh object linked to the active collection. Nothing here renders,
bakes or exports.
"""
import math

import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "v2"))
import meshcheck  # noqa: E402  (the gate's definition of degenerate and sliver triangles)

TAU = 2.0 * math.pi


def collection():
    return bpy.context.collection


# ============================================================================= objects


def new_obj(name, bm, recalc=True):
    """bmesh -> new linked object (frees the bmesh)."""
    me = bpy.data.meshes.new(name)
    if recalc:
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    collection().objects.link(o)
    return o


def from_pydata(name, verts, faces):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(map(float, v)) for v in verts], [], [tuple(int(i) for i in f) for f in faces])
    me.validate(clean_customdata=False)
    me.update()
    o = bpy.data.objects.new(name, me)
    collection().objects.link(o)
    return o


def remove(objs):
    for o in objs if isinstance(objs, (list, tuple)) else [objs]:
        if o is not None and o.name in bpy.data.objects:
            me = o.data
            bpy.data.objects.remove(o, do_unlink=True)
            if me is not None and me.users == 0:
                bpy.data.meshes.remove(me)


def duplicate(o, name=None):
    c = o.copy()
    c.data = o.data.copy()
    c.name = name or (o.name + "_copy")
    collection().objects.link(c)
    return c


def apply_mods(o):
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
    old = o.data
    o.modifiers.clear()
    o.data = me
    if old.users == 0:
        bpy.data.meshes.remove(old)
    return o


def apply_transform(o):
    o.data.transform(o.matrix_basis)
    o.matrix_basis = Matrix.Identity(4)
    return o


def join(objs, name):
    """Join meshes without a boolean (separate shells in one object). Returns the joined object."""
    objs = [o for o in objs if o is not None]
    for o in objs:
        apply_transform(o)
    bm = bmesh.new()
    for o in objs:
        bm.from_mesh(o.data)
    remove(objs)
    return new_obj(name, bm, recalc=False)


def to_metres(o):
    o.data.transform(Matrix.Scale(0.001, 4))
    return o


# ============================================================================= 2D profiles (lists of (a, b) in mm)


def area2(pts):
    return 0.5 * sum(pts[i][0] * pts[(i + 1) % len(pts)][1] - pts[(i + 1) % len(pts)][0] * pts[i][1] for i in range(len(pts)))


def ccw(pts):
    return list(pts) if area2(pts) > 0 else list(pts)[::-1]


def dedupe(pts, eps=1e-4):
    out = []
    for p in pts:
        p = (float(p[0]), float(p[1]))
        if not out or abs(p[0] - out[-1][0]) + abs(p[1] - out[-1][1]) > eps:
            out.append(p)
    while len(out) > 2 and abs(out[0][0] - out[-1][0]) + abs(out[0][1] - out[-1][1]) <= eps:
        out.pop()
    return out


def arc(c, r, a0, a1, n):
    """Points on a circular arc, degrees a0 -> a1, n segments (n + 1 points)."""
    return [(c[0] + r * math.cos(math.radians(a0 + (a1 - a0) * k / n)), c[1] + r * math.sin(math.radians(a0 + (a1 - a0) * k / n))) for k in range(n + 1)]


def circle(c, r, n, a0=0.0):
    return [(c[0] + r * math.cos(a0 + TAU * k / n), c[1] + r * math.sin(a0 + TAU * k / n)) for k in range(n)]


def rrect(a0, a1, b0, b1, r, n=6):
    """Rounded rectangle, counter-clockwise. r may reach half the short side (a stadium): the arcs
    then meet and dedupe() merges the shared points (no 0.2 micron edges, which made the bevel
    modifier's overlap clamp shrink every chamfer to zero width)."""
    r = max(0.0, min(r, (a1 - a0) / 2, (b1 - b0) / 2))
    if r <= 1e-6:
        return [(a0, b0), (a1, b0), (a1, b1), (a0, b1)]
    out = []
    for ca, cb, s in ((a1 - r, b0 + r, -90), (a1 - r, b1 - r, 0), (a0 + r, b1 - r, 90), (a0 + r, b0 + r, 180)):
        out += arc((ca, cb), r, s, s + 90, n)
    return dedupe(out)


def stadium(a0, a1, bc, h, n=8):
    return rrect(a0, a1, bc - h / 2, bc + h / 2, h / 2, n)


def fillet_poly(pts, radii, n=6):
    """Round polygon corners with TRUE circular arcs. radii: {corner index: radius} or one number for
    every corner. A radius larger than the neighbouring edges allow is clamped."""
    m = len(pts)
    if not isinstance(radii, dict):
        radii = {i: float(radii) for i in range(m)}
    out = []
    for i in range(m):
        r = radii.get(i, 0.0)
        c = np.array(pts[i], float)
        if r <= 0:
            out.append(tuple(c))
            continue
        a, b = np.array(pts[i - 1], float), np.array(pts[(i + 1) % m], float)
        u, w = a - c, b - c
        lu, lw = np.linalg.norm(u), np.linalg.norm(w)
        u, w = u / lu, w / lw
        cosang = float(np.clip(u @ w, -1.0, 1.0))
        ang = math.acos(cosang)
        if ang < 1e-3 or abs(ang - math.pi) < 1e-3:
            out.append(tuple(c))
            continue
        t = r / math.tan(ang / 2)
        t = min(t, lu * 0.49, lw * 0.49)
        r = t * math.tan(ang / 2)
        p0, p1 = c + u * t, c + w * t
        bis = (u + w) / np.linalg.norm(u + w)
        centre = c + bis * (r / math.sin(ang / 2))
        a0 = math.atan2(p0[1] - centre[1], p0[0] - centre[0])
        a1 = math.atan2(p1[1] - centre[1], p1[0] - centre[0])
        d = (a1 - a0 + math.pi) % TAU - math.pi
        for k in range(n + 1):
            aa = a0 + d * k / n
            out.append((centre[0] + r * math.cos(aa), centre[1] + r * math.sin(aa)))
    return dedupe(out)


def rounded(pts, n=6):
    """fillet_poly() from points that carry their own radius: [(a, b), (a, b, r), ...] (r = 0 or no
    third value: a sharp corner). Saves counting corner indices in long outlines."""
    radii = {i: float(p[2]) for i, p in enumerate(pts) if len(p) > 2 and p[2] > 0}
    return fillet_poly([(p[0], p[1]) for p in pts], radii, n)


def chamfer_poly(pts, sizes):
    """Cut polygon corners with straight chamfers. sizes: {corner index: leg length} or a number."""
    m = len(pts)
    if not isinstance(sizes, dict):
        sizes = {i: float(sizes) for i in range(m)}
    out = []
    for i in range(m):
        s = sizes.get(i, 0.0)
        c = np.array(pts[i], float)
        if s <= 0:
            out.append(tuple(c))
            continue
        a, b = np.array(pts[i - 1], float), np.array(pts[(i + 1) % m], float)
        u, w = a - c, b - c
        lu, lw = np.linalg.norm(u), np.linalg.norm(w)
        out.append(tuple(c + u / lu * min(s, lu * 0.49)))
        out.append(tuple(c + w / lw * min(s, lw * 0.49)))
    return dedupe(out)


def offset_poly(pts, d, miter_limit=3.0):
    """Offset a simple polygon by d (positive = outward for a counter-clockwise polygon), mitred
    corners. Good for the small offsets of draft angles and clearances; not a general offsetter."""
    p = np.array(ccw(pts), float)
    m = len(p)
    out = []
    for i in range(m):
        a, c, b = p[i - 1], p[i], p[(i + 1) % m]
        e0, e1 = c - a, b - c
        n0 = np.array([e0[1], -e0[0]]) / np.linalg.norm(e0)
        n1 = np.array([e1[1], -e1[0]]) / np.linalg.norm(e1)
        nb = n0 + n1
        ln = np.linalg.norm(nb)
        if ln < 1e-9:
            out.append(tuple(c + n0 * d))
            continue
        nb /= ln
        k = d / max(float(nb @ n0), 1.0 / miter_limit)
        out.append(tuple(c + nb * k))
    return out


def resample(pts, n, closed=True):
    """n points evenly spaced by arc length along a polyline (closed by default)."""
    p = np.array(pts, float)
    if closed:
        p = np.vstack([p, p[:1]])
    seg = np.linalg.norm(np.diff(p, axis=0), axis=1)
    s = np.concatenate([[0], np.cumsum(seg)])
    t = np.linspace(0, s[-1], n, endpoint=not closed)
    return [tuple(v) for v in np.stack([np.interp(t, s, p[:, k]) for k in range(p.shape[1])], 1)]


def bezier(p0, p1, p2, p3, n):
    out = []
    for k in range(n + 1):
        t = k / n
        a = (1 - t) ** 3
        b = 3 * (1 - t) ** 2 * t
        c = 3 * (1 - t) * t * t
        d = t ** 3
        out.append((a * p0[0] + b * p1[0] + c * p2[0] + d * p3[0], a * p0[1] + b * p1[1] + c * p2[1] + d * p3[1]))
    return out


# ============================================================================= solids
# Axis conventions: prism(axis="x") takes (y, z) points and extrudes along x; "y" takes (x, z);
# "z" takes (x, y). lathe() revolves (t, r) round the chosen axis.


def _v3(axis, p, a):
    if axis == "x":
        return (a, p[0], p[1])
    if axis == "y":
        return (p[0], a, p[1])
    return (p[0], p[1], a)


def prism(name, pts, a0, a1, axis="z", scale_fn=None):
    """Polygon extruded from a0 to a1 along an axis. scale_fn(a) -> (sa, sb) scales the section about
    the origin at each end (use it for tapers and drafts: only the two end rings exist)."""
    pts = ccw(dedupe(pts))
    if axis == "y":
        pts = pts[::-1]       # keep outward normals after the (x, z) -> (x, y, z) mapping
    bm = bmesh.new()

    def ring(a):
        sa, sb = scale_fn(a) if scale_fn else (1.0, 1.0)
        return [bm.verts.new(_v3(axis, (p[0] * sa, p[1] * sb), a)) for p in pts]

    r0, r1 = ring(a0), ring(a1)
    bm.faces.new(r0[::-1])
    bm.faces.new(r1)
    n = len(pts)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((r0[i], r0[j], r1[j], r1[i]))
    return new_obj(name, bm)


def box(name, x0, x1, y0, y1, z0, z1):
    return prism(name, [(x0, y0), (x1, y0), (x1, y1), (x0, y1)], z0, z1, "z")


def lathe(name, prof, segs, axis="z", centre=(0.0, 0.0), a0=0.0, sweep=360.0):
    """Polygon prof of (t, r) revolved round an axis (t along it). Points with r = 0 become poles.
    axis z: centre (x, y); axis y: centre (x, z); axis x: centre (y, z). The profile is a CLOSED
    outline in the (t, r) half plane (r >= 0) and may be given in either winding."""
    prof = dedupe(prof)
    if area2(prof) < 0:
        prof = prof[::-1]
    bm = bmesh.new()
    full = abs(sweep - 360.0) < 1e-6
    n_ang = segs if full else segs + 1

    def point(t, r, ang):
        c, s = r * math.cos(ang), r * math.sin(ang)
        if axis == "z":
            return (centre[0] + c, centre[1] + s, t)
        if axis == "y":
            return (centre[0] + s, t, centre[1] + c)
        return (t, centre[0] + c, centre[1] + s)

    angs = [math.radians(a0) + math.radians(sweep) * k / segs for k in range(n_ang)]
    rings = []
    for t, r in prof:
        if r <= 1e-9:
            rings.append(bm.verts.new(point(t, 0.0, 0.0)))
        else:
            rings.append([bm.verts.new(point(t, r, a)) for a in angs])
    n = len(prof)
    for i in range(n):
        a, b = rings[i], rings[(i + 1) % n]
        for k in range(segs):
            kk = (k + 1) % n_ang
            if isinstance(a, list) and isinstance(b, list):
                f = (a[k], b[k], b[kk], a[kk])
            elif isinstance(a, list):
                f = (a[k], b, a[kk])
            elif isinstance(b, list):
                f = (a, b[k], b[kk])
            else:
                continue
            try:
                bm.faces.new(f)
            except ValueError:
                pass
    if not full:
        for k in (0, n_ang - 1):
            ring = []
            for rr in rings:
                v = rr[k] if isinstance(rr, list) else rr
                if not ring or ring[-1] is not v:
                    ring.append(v)
            if len(ring) >= 3:
                try:
                    bm.faces.new(ring)
                except ValueError:
                    pass
    return new_obj(name, bm)


def cylinder(name, r, a0, a1, segs, axis="z", centre=(0.0, 0.0)):
    return lathe(name, [(a0, 0.0), (a0, r), (a1, r), (a1, 0.0)], segs, axis, centre)


def loft(name, sections, cap=True, closed=True):
    """Skin through sections: [(a, [(u, v), ...]), ...] along z (a = z; u = x, v = y). Every section
    must have the same point count and start at corresponding points (resample() helps); the
    winding must agree. Caps the ends with n-gons."""
    bm = bmesh.new()
    rings = [[bm.verts.new((u, v, a)) for (u, v) in pts] for a, pts in sections]
    n = len(rings[0])
    for r0, r1 in zip(rings, rings[1:]):
        for i in range(n if closed else n - 1):
            j = (i + 1) % n
            bm.faces.new((r0[i], r0[j], r1[j], r1[i]))
    if cap and closed:
        bm.faces.new(rings[0][::-1])
        bm.faces.new(rings[-1])
    return new_obj(name, bm)


def sweep(name, path, profile, closed_path=False, up=(0.0, 0.0, 1.0), scale_fn=None):
    """Sweep a closed 2D profile [(u, v)] along a 3D polyline path. The profile's u axis follows
    the path side vector (path tangent x up), v the up vector. scale_fn(i, n) -> scale of the
    profile at path point i (tapers, weld ripples)."""
    P = [Vector(p) for p in path]
    upv = Vector(up)
    bm = bmesh.new()
    rings = []
    m = len(P)
    for i, p in enumerate(P):
        if closed_path:
            t = (P[(i + 1) % m] - P[i - 1])
        else:
            t = (P[min(i + 1, m - 1)] - P[max(i - 1, 0)])
        t.normalize()
        side = t.cross(upv)
        if side.length < 1e-6:
            side = t.orthogonal()
        side.normalize()
        vv = side.cross(t).normalized()
        s = scale_fn(i, m) if scale_fn else 1.0
        if isinstance(s, (int, float)):
            s = (s, s)
        rings.append([bm.verts.new(p + side * (u * s[0]) + vv * (v * s[1])) for (u, v) in profile])
    n = len(profile)
    for k in range(m if closed_path else m - 1):
        r0, r1 = rings[k], rings[(k + 1) % m]
        for i in range(n):
            j = (i + 1) % n
            bm.faces.new((r0[i], r0[j], r1[j], r1[i]))
    if not closed_path:
        bm.faces.new(rings[0][::-1])
        bm.faces.new(rings[-1])
    return new_obj(name, bm)


def uv_sphere(name, r, segs=32, rings=16, centre=(0, 0, 0)):
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=segs, v_segments=rings, radius=r)
    for v in bm.verts:
        v.co += Vector(centre)
    return new_obj(name, bm)


# ============================================================================= booleans


def boolean(target, cutters, op="DIFFERENCE", keep=False, solver="EXACT"):
    """Exact mesh boolean of target with each cutter in turn (cutters are removed unless keep)."""
    cutters = [c for c in (cutters if isinstance(cutters, (list, tuple)) else [cutters]) if c is not None]
    if not cutters:
        return target
    overlap = len(cutters) > 1           # joined cutters may overlap each other: self-intersection on
    if len(cutters) > 1 and op in ("UNION", "DIFFERENCE"):
        # one combined cutter is much faster than a chain for many small cuts
        tool = join([duplicate(c) if keep else c for c in cutters], "_cutters")
        cutters = [tool]
        keep = False
    for c in cutters:
        m = target.modifiers.new("b", "BOOLEAN")
        m.operation = op
        m.solver = solver
        m.object = c
        if solver == "EXACT":
            m.use_self = op == "UNION" or overlap
            m.use_hole_tolerant = False
        apply_mods(target)
    if not keep:
        remove(cutters)
    return tidy(target)


def tidy(o, dist=0.01):
    """Collapse the exact solver's slivers: edges shorter than dist (the quality gate's weld, 0.01 mm)
    are dissolved, so no triangle keeps two corners within the weld distance."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=dist * 0.5)
    bmesh.ops.dissolve_degenerate(bm, edges=bm.edges, dist=dist)
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
    bm.to_mesh(o.data)
    bm.free()
    o.data.update()
    return o


def union(name, objs):
    o = objs[0]
    o.name = name
    return boolean(o, list(objs[1:]), "UNION")


def intersect(name, objs):
    o = objs[0]
    o.name = name
    for c in objs[1:]:
        boolean(o, [c], "INTERSECT")
    return o


# ============================================================================= cleaning, bevels, normals


def clean(o, dissolve_deg=0.5, merge=1e-4):
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=merge)
    bmesh.ops.dissolve_degenerate(bm, edges=bm.edges, dist=merge)
    if dissolve_deg:
        bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(dissolve_deg), verts=bm.verts, edges=bm.edges,
                                 delimit={"NORMAL"})
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(o.data)
    bm.free()
    o.data.update()
    return o


def bevel(o, width, segments=3, angle=30.0, convex_only=False, profile=0.5, harden=True, weight_attr=None):
    """Bevel every edge sharper than angle (degrees). convex_only: concave edges stay sharp and split
    (the low-poly cage: the bake carries the fillet). harden: weighted normals by face strength,
    so flats stay flat up to the bevel and rounds stay round.

    With convex_only an edge is bevelled only if every edge its bevel would slide along is longer
    than 2 x width; the rest stay sharp and split. Blender clamps overlap with ONE limit for the
    whole mesh, so a single short neighbour (a loft tip, a slot corner) would otherwise shrink every
    chamfer to zero width and leave zero-area faces."""
    m = o.modifiers.new("bevel", "BEVEL")
    m.width = width
    m.segments = segments
    m.profile = profile
    if convex_only or weight_attr:
        bm = bmesh.new()
        bm.from_mesh(o.data)
        lay = bm.edges.layers.float.get("bevel_weight_edge") or bm.edges.layers.float.new("bevel_weight_edge")
        lim = math.radians(angle)
        sharp = []
        short = 2.0 * width if convex_only else 0.0
        for e in bm.edges:
            turn = len(e.link_faces) == 2 and e.calc_face_angle(0.0) > lim
            ok = turn and (e.is_convex or not convex_only)
            if ok and short > 0.0:
                ok = all(f is e or f.calc_length() > short for v in e.verts for f in v.link_edges)
            e[lay] = 1.0 if ok else 0.0
            sharp.append(bool(turn and not ok))
        bm.to_mesh(o.data)
        bm.free()
        a = o.data.attributes.get("sharp_edge") or o.data.attributes.new("sharp_edge", "BOOLEAN", "EDGE")
        a.data.foreach_set("value", sharp)
        m.limit_method = "WEIGHT"
    else:
        m.limit_method = "ANGLE"
        m.angle_limit = math.radians(angle)
    m.use_clamp_overlap = True
    m.miter_outer = "MITER_ARC" if segments > 1 else "MITER_SHARP"
    m.harden_normals = False
    o.data.polygons.foreach_set("use_smooth", [True] * len(o.data.polygons))
    if harden:
        m.face_strength_mode = "FSTR_ALL"
        wn = o.modifiers.new("weighted", "WEIGHTED_NORMAL")
        wn.mode = "FACE_AREA"
        wn.weight = 50
        wn.use_face_influence = True
        wn.keep_sharp = True
    apply_mods(o)
    return o


def weighted_normals(o, keep_sharp=True, angle=None):
    o.data.polygons.foreach_set("use_smooth", [True] * len(o.data.polygons))
    if angle is not None:
        bm = bmesh.new()
        bm.from_mesh(o.data)
        sharp = [bool(len(e.link_faces) == 2 and e.calc_face_angle(0.0) > math.radians(angle)) for e in bm.edges]
        bm.free()
        a = o.data.attributes.get("sharp_edge") or o.data.attributes.new("sharp_edge", "BOOLEAN", "EDGE")
        a.data.foreach_set("value", sharp)
    wn = o.modifiers.new("weighted", "WEIGHTED_NORMAL")
    wn.mode = "FACE_AREA"
    wn.weight = 50
    wn.keep_sharp = keep_sharp
    apply_mods(o)
    return o


def shade_smooth(o, smooth=True):
    o.data.polygons.foreach_set("use_smooth", [smooth] * len(o.data.polygons))
    o.data.update()
    return o


def _convex(f, tol=1e-4):
    """No corner of the face turns inward (vertices along a straight edge are allowed)."""
    n, v = f.normal, [x.co for x in f.verts]
    for i in range(len(v)):
        a, b = v[i] - v[i - 1], v[(i + 1) % len(v)] - v[i]
        if a.cross(b).dot(n) < -tol * a.length * b.length:
            return False
    return True


def split_long_faces(o, max_aspect=40.0, min_width=0.01):
    """Cut the long edges of thin faces so no triangle of theirs is longer than max_aspect x the face's
    width (2 x area / perimeter: a strip's height). Quads get the same cuts on both long edges and stay
    a strip of quads; an n-gon strip (a rail's side band with every slot's corners on one edge) gets
    vertices on its bare edge too, so the triangulation can join the two sides instead of fanning caps
    from two corners (round 1 review S5). An n-gon that is not convex (a frame round a window, joined up
    into a C by the dissolve) is triangulated first: the subdivision joins new vertices straight across
    it, which would close the window."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bent = [f for f in bm.faces if len(f.verts) > 4 and not _convex(f)]
    if bent:
        bmesh.ops.triangulate(bm, faces=bent, ngon_method="BEAUTY")
    cuts = {}
    for f in bm.faces:
        if len(f.verts) < 4:
            continue
        ln = [x.calc_length() for x in f.edges]
        width = 2.0 * f.calc_area() / max(sum(ln), 1e-12)
        if width <= min_width:
            continue                     # a degenerate face: cutting it would only multiply slivers
        lim = max_aspect * width
        for e, L in zip(f.edges, ln):
            if len(e.link_faces) != 2 or any(len(lf.verts) == 3 and lf.calc_area() < 1e-9 for lf in e.link_faces):
                continue                 # never cut an open, non-manifold or zero-area neighbour's edge
            n = int(math.ceil(L / lim)) - 1
            if n > 0:
                cuts[e] = max(cuts.get(e, 0), n)
    by_n = {}
    for e, n in cuts.items():
        by_n.setdefault(n, []).append(e)
    for n, es in by_n.items():
        bmesh.ops.subdivide_edges(bm, edges=es, cuts=n, use_grid_fill=False)
    bm.to_mesh(o.data)
    bm.free()
    o.data.update()
    return sum(cuts.values())


split_long_quads = split_long_faces


def beautify_planar(o, planar_deg=0.5):
    """Flip edges between two coplanar triangles to the better diagonal (shape unchanged)."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    lim = math.radians(planar_deg)
    es = [e for e in bm.edges if len(e.link_faces) == 2 and all(len(f.verts) == 3 for f in e.link_faces)
          and e.calc_face_angle(math.pi) < lim]
    if es:
        bmesh.ops.beautify_fill(bm, faces=list({f for e in es for f in e.link_faces}), edges=es)
    bm.to_mesh(o.data)
    bm.free()
    o.data.update()
    return len(es)


def triangulate(o):
    m = o.modifiers.new("tri", "TRIANGULATE")
    m.quad_method = "BEAUTY"
    m.ngon_method = "BEAUTY"
    m.keep_custom_normals = True
    apply_mods(o)
    return o


# ============================================================================= placement


def frame_matrix(at, z_axis, x_hint=(1.0, 0.0, 0.0)):
    """4x4 that maps the local frame (part +z = z_axis, +x as close to x_hint as possible) to at."""
    z = Vector(z_axis).normalized()
    x = Vector(x_hint)
    x = (x - z * x.dot(z))
    if x.length < 1e-6:
        x = z.orthogonal()
    x.normalize()
    y = z.cross(x)
    m = Matrix((x, y, z)).transposed().to_4x4()
    m.translation = Vector(at)
    return m


def place(o, at, z_axis=(0.0, 0.0, 1.0), x_hint=(1.0, 0.0, 0.0)):
    """Move a part built in its local frame so its origin lands on at and its +z points along z_axis
    (fasteners: z is the outward surface normal)."""
    o.data.transform(frame_matrix(at, z_axis, x_hint))
    o.data.update()
    return o


def transform(o, matrix):
    o.data.transform(matrix)
    o.data.update()
    return o


# ============================================================================= measurement and health


def arrays(o, world=True):
    me = o.data
    co = np.empty(len(me.vertices) * 3)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    if world:
        mw = np.array(o.matrix_world)
        co = co @ mw[:3, :3].T + mw[:3, 3]
    me.calc_loop_triangles()
    tri = np.empty(len(me.loop_triangles) * 3, dtype=np.int64)
    me.loop_triangles.foreach_get("vertices", tri)
    return co, tri.reshape(-1, 3)


def tri_count(o):
    return sum(len(p.vertices) - 2 for p in o.data.polygons)


def health(o, weld_mm=0.01, sliver_deg=1.0, min_area_mm2=1e-4):
    """Triangles, open and non-manifold edges after a weld, degenerate triangles and slivers, by gate
    v2's own definitions (v2/meshcheck.py: shortest edge under weld_mm or area under min_area_mm2;
    smallest angle under sliver_deg) and the sliver share. Coordinates are taken in Blender units = mm
    (call before to_metres, or pass the limits in units)."""
    co, tri = arrays(o, world=False)
    return meshcheck.summary(co, tri, weld_mm, min_area_mm2, sliver_deg)


def bbox(o):
    co, _ = arrays(o)
    if not len(co):
        return np.zeros(3), np.zeros(3)
    return co.min(0), co.max(0)

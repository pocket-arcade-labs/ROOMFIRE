"""
High-poly forms through signed distance fields (art pipeline v2, weapon-art plan step 2).

Why. The v1 builders extruded one side outline and bevelled convex edges only: no section or top
view forms, sharp concave joins, the "clean CAD toy" read. Here a body is (1) the intersection of
its side, top and section profiles, or a loft through measured sections, then (2) combined with
bosses, lugs and cuts as signed distance fields, where a concave join gets a true fillet of a
chosen radius and every machined edge a small edge break, and (3) meshed at 0.1 to 0.2 mm voxels.
The low poly stays scripted (chamfered cage, weighted normals, triangles by first-person
visibility, see lowpoly() and allocate()); the high poly only feeds the normal and mask bakes.

Units: millimetres (one Blender unit = 1 mm, the kit's frame; kit.core.to_metres() at the end).

Blender 5.3 geometry nodes used: Object Info, Mesh to SDF Grid, SDF Grid Boolean (Union and
Intersect read only the multi-input "Grid 2"; Difference subtracts every "Grid 2" input from
"Grid 1"), SDF Grid Offset (positive grows; OpenVDB tracks the interface, so a 3-voxel band
suffices), SDF Grid Mean / Median / Laplacian / Fillet, Grid to Mesh (threshold 0), and plain Math
nodes, which Blender 5 evaluates voxel by voxel on grid sockets.

How the fillets stay correct. Math nodes only see ACTIVE voxels: a level set's interior tiles come
out of a Math node as background (outside), so a Math-built grid on its own meshes with spurious
inner shells and breaks Offset (probe4 and probe5, scratchpad). Every blend is therefore folded back
into a proper level set:
  union fillet / chamfer / blend   the exact hg_sdf (Mercury) combinator from Math nodes, unioned
                                   (SDF Grid Boolean) with the hard union. The combinators are
                                   monotone and never exceed min(a, b), so wherever an input's
                                   interior was lost the hard union's interior wins, and near the
                                   join the combinator does: an exact radius-r arc for about one
                                   second (the masked closing took a minute and left a step).
  intersect fillet                 hard intersection, then an opening of radius r: EVERY convex
                                   edge of the result is rounded r (silhouette edges of a profile
                                   body: what a machined part shows).
  subtract fillet                  hard difference; an opening of radius r of the part's
                                   neighbourhood of the cutters rounds the rims (only within r + 2
                                   voxels of a cutter), the rest of the part is untouched.

    import hp_sdf as H
    body = H.mesh(H.profile_body("lower", side=SIDE, top=TOP, front=FRONT))
    hp = H.union(body, H.mesh(boss), fillet=2.5)        # 2.5 mm fillet where the boss meets the body
    hp = H.subtract(hp, H.mesh(pin_hole), fillet=0.3)   # 0.3 mm round on the hole's rim
    hp = H.edge_break(hp, 0.3)                          # every convex edge rounded 0.3 mm
    obj, info = H.to_mesh(hp, "lower_high", voxel=0.15)

Operations (all return a new expression; nothing is evaluated until to_mesh):
    mesh(obj | [objs])                       the SDF of closed meshes
    union(*e, fillet= | chamfer= | blend=)   concave fillet / 45 degree chamfer / smooth blend
                                             only where the inputs meet
    intersect(*e, fillet=)                   rounds every convex edge of the intersection
    subtract(a, *cutters, fillet=)           rounds the rim of the cut (and any convex edge
                                             within r + 2 voxels of a cutter)
    offset(e, d)                             grow (d > 0) or shrink
    fill_concave(e, r)                       closing: every concave edge gets radius r
    edge_break(e, r)                         opening: every convex edge gets radius r
    smooth(e, kind, iterations)              curvature smoothing (mean, median, laplacian, fillet)
to_mesh(e, name, voxel, adaptivity) evaluates the tree in one geometry-node graph and returns the
mesh object and {"seconds", "tris", "voxel", "band"}. The narrow band is widened automatically to
cover the largest blend radius (band_for).
"""
import math
import os
import sys
import time

import bmesh
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
from kit import core  # noqa: E402

DEFAULT_VOXEL = 0.15
BAND = 3


# ============================================================================= profile bodies


def _extent(*profiles):
    vals = [abs(v) for p in profiles if p for pt in p for v in pt]
    return (max(vals) if vals else 100.0) + 5.0


def profile_body(name, side=None, top=None, front=None, extent=None):
    """The intersection of up to three orthographic outlines, each extruded through the whole part:
    side (y, z) along x, top (y, x) along z, front (x, z) along y. Outlines in mm; any winding.
    This is how a receiver or a slide is first blocked out from a reference pack's three masks."""
    e = extent or _extent(side, top, front)
    parts = []
    if side:
        parts.append(core.prism(name + "_side", side, -e, e, "x"))
    if top:
        parts.append(core.prism(name + "_top", [(x, y) for (y, x) in top], -e, e, "z"))
    if front:
        parts.append(core.prism(name + "_front", front, -e, e, "y"))
    if not parts:
        raise ValueError("profile_body needs at least one outline")
    return core.intersect(name, parts) if len(parts) > 1 else core.clean(parts[0], dissolve_deg=0)


def _start_at_top(pts):
    """Rotate a closed (x, z) outline so it starts at its top-most point (ties: the one nearest x = 0)
    and runs counter-clockwise seen from +y, so lofted sections line up."""
    p = core.ccw(pts)
    i = max(range(len(p)), key=lambda k: (round(p[k][1], 4), -abs(p[k][0])))
    return p[i:] + p[:i]


def loft_y(name, stations, n=96, cap=True):
    """Skin through sections along y: stations = [(y, [(x, z), ...]), ...] in increasing y. Each
    section is resampled to n points by arc length from its top-most point, so sections with
    different point counts and corners still line up (corners between stations twist less if the
    sections share a corner count; give rounded sections for organic parts)."""
    bm = bmesh.new()
    rings = []
    for y, pts in stations:
        s = core.resample(_start_at_top(core.dedupe(pts)), n)
        rings.append([bm.verts.new((x, y, z)) for (x, z) in s])
    for r0, r1 in zip(rings, rings[1:]):
        for i in range(n):
            j = (i + 1) % n
            bm.faces.new((r0[i], r0[j], r1[j], r1[i]))
    if cap:
        bm.faces.new(rings[0][::-1])
        bm.faces.new(rings[-1])
    return core.new_obj(name, bm)


# ============================================================================= SDF expressions


class Expr:
    __slots__ = ("op", "args", "val")

    def __init__(self, op, args=(), val=None):
        self.op, self.args, self.val = op, tuple(args), val

    def __or__(self, o):
        return union(self, o)

    def __and__(self, o):
        return intersect(self, o)

    def __sub__(self, o):
        return subtract(self, o)

    def radius(self):
        """Largest blend radius in the tree (sets the narrow band the sources need)."""
        m = 0.0
        if self.op in ("union", "intersect", "difference") and self.val:
            m = max(v for v in self.val.values())
        return max([m] + [a.radius() for a in self.args if isinstance(a, Expr)])


def mesh(objs):
    """The SDF of closed meshes; several objects are joined before the conversion (overlapping
    closed shells come out as their union)."""
    objs = objs if isinstance(objs, (list, tuple)) else [objs]
    return Expr("mesh", (), tuple(objs))


def _blend(fillet=0.0, chamfer=0.0, blend=0.0):
    v = {k: float(x) for k, x in (("fillet", fillet), ("chamfer", chamfer), ("blend", blend)) if x and x > 0}
    if len(v) > 1:
        raise ValueError("one of fillet, chamfer, blend")
    return v


def union(*items, fillet=0.0, chamfer=0.0, blend=0.0):
    """Union. fillet r: a concave radius-r fillet where the inputs meet (exact circular arc when the
    surfaces meet at 90 degrees; nothing changes elsewhere). chamfer r: a 45 degree chamfer there
    instead. blend k: a polynomial smooth minimum (organic, for moulded and cast forms). Inputs
    fold left: union(a, b, c) fillets c against (a with b). Faces of two inputs that are COPLANAR
    and touching bulge by r (1 - 1/sqrt 2) under fillet: embed bosses into the body."""
    items = [i for i in items if i is not None]
    return items[0] if len(items) == 1 else Expr("union", items, _blend(fillet, chamfer, blend))


def intersect(*items, fillet=0.0):
    """Intersection. fillet r: every convex edge of the result rounded r (an opening of the hard
    intersection), so the silhouette edges of a profile body (side x top x section) and the
    outline corners each profile left sharp come out machined. Corners already filleted in 2D keep
    their larger radius."""
    items = [i for i in items if i is not None]
    return items[0] if len(items) == 1 else Expr("intersect", items, _blend(fillet))


def subtract(a, *cutters, fillet=0.0):
    """Difference. fillet r rounds the RIM of the cut (the convex edges where a cutter meets the
    body's surface: a hole's edge break, a port's rounded lip), and any other convex edge within
    r + 2 voxels of a cutter. Fillets INSIDE a pocket (floor to wall) come from the cutter's own
    rounded edges: round the cutter first (edge_break on the cutter's SDF or a bevelled cutter)."""
    cutters = [c for c in cutters if c is not None]
    if not cutters:
        return a
    return Expr("difference", [a] + cutters, _blend(fillet))


def offset(e, d):
    return Expr("offset", [e], float(d))


def fill_concave(e, r):
    """Morphological closing (OpenVDB interface tracking): grow by r, shrink by r. EVERY concave edge
    gets radius r (machined inside corners, 0.2 to 0.6 mm). For larger radii at chosen joins use
    union(..., fillet=r), which is exact, local and about 50 times faster."""
    return offset(offset(e, r), -r)


def edge_break(e, r):
    """Morphological opening (interface tracking): shrink by r, grow by r. Every convex edge becomes
    a radius-r round (the 0.2 to 0.5 mm edge break machined and forged edges have); features thinner
    than 2 r disappear."""
    return offset(offset(e, -r), r)


def smooth(e, kind="mean", iterations=1, width=1):
    return Expr("smooth", [e], (kind, int(iterations), int(width)))


# ============================================================================= evaluation


class _Builder:
    def __init__(self, voxel, band):
        self.voxel, self.band = voxel, band
        self.ng = bpy.data.node_groups.new("hp_sdf", "GeometryNodeTree")
        self.ng.interface.new_socket("Geometry", in_out="OUTPUT", socket_type="NodeSocketGeometry")
        self.N, self.L = self.ng.nodes, self.ng.links
        self.out = self.N.new("NodeGroupOutput")
        self.cache = {}
        self.bands = {}             # node name -> 'narrow' (BAND voxels) or 'mixed'; absent = the full band

    def m(self, op, x, y=None):
        """Voxel-wise math on grid sockets (Blender 5 evaluates Math nodes per voxel on grids)."""
        n = self.N.new("ShaderNodeMath")
        n.operation = op
        for k, v in enumerate((x, y)):
            if v is None:
                continue
            if isinstance(v, (int, float)):
                n.inputs[k].default_value = float(v)
            else:
                self.L.new(v, n.inputs[k])
        return n.outputs[0]

    def length2(self, u, v):
        return self.m("SQRT", self.m("ADD", self.m("MULTIPLY", u, u), self.m("MULTIPLY", v, v)))

    # hg_sdf (Mercury, MIT) combinators on two distance values a, b
    def round_union(self, a, b, r):
        u = self.m("MAXIMUM", self.m("SUBTRACT", r, a), 0.0)
        v = self.m("MAXIMUM", self.m("SUBTRACT", r, b), 0.0)
        return self.m("SUBTRACT", self.m("MAXIMUM", self.m("MINIMUM", a, b), r), self.length2(u, v))

    def chamfer_union(self, a, b, r):
        return self.m("MINIMUM", self.m("MINIMUM", a, b), self.m("MULTIPLY", self.m("SUBTRACT", self.m("ADD", a, b), r), math.sqrt(0.5)))

    def smooth_union(self, a, b, k):
        h = self.m("DIVIDE", self.m("MAXIMUM", self.m("SUBTRACT", k, self.m("ABSOLUTE", self.m("SUBTRACT", a, b))), 0.0), k)
        return self.m("SUBTRACT", self.m("MINIMUM", a, b), self.m("MULTIPLY", self.m("MULTIPLY", h, h), k * 0.25))

    def boolean(self, op, socks, base=None):
        """SDF Grid Boolean: UNION / INTERSECT of socks (multi-input Grid 2), or DIFFERENCE base minus
        socks. The result is a proper level set (interior tiles kept)."""
        n = self.N.new("GeometryNodeSDFGridBoolean")
        n.operation = op
        if base is not None:
            self.L.new(base, n.inputs[0])
        for s in socks:
            self.L.new(s, n.inputs[1])
        kinds = {self.bands.get(s.node.name, "wide") for s in list(socks) + ([base] if base is not None else [])}
        if kinds != {"wide"}:
            # a boolean of a narrow and a wide grid is neither: its inactive tiles carry two different
            # backgrounds, and an offset run on it grows islands ("droplets" on the first QD cup)
            self.bands[n.name] = "narrow" if kinds == {"narrow"} else "mixed"
        return n.outputs[0]

    def reband(self, sock, band):
        """The same level set on another band (a Grid to Mesh / Mesh to SDF round trip, exact to a
        small fraction of a voxel)."""
        g = self.N.new("GeometryNodeGridToMesh")
        g.inputs["Threshold"].default_value = 0.0
        self.L.new(sock, g.inputs[0])
        m = self.N.new("GeometryNodeMeshToSDFGrid")
        m.inputs["Voxel Size"].default_value = self.voxel
        m.inputs["Band Width"].default_value = band
        self.L.new(g.outputs[0], m.inputs["Mesh"])
        return m

    def narrow(self, sock):
        """Offsets cost in proportion to the band, and the band is wide wherever a blend needs it (an
        edge break on a 13-voxel band took 58 s): offsets run on a BAND-voxel copy."""
        kind = self.bands.get(sock.node.name, "wide")
        if kind == "narrow" or (self.band <= BAND and kind == "wide"):
            return sock
        m = self.reband(sock, BAND)
        self.bands[m.name] = "narrow"
        return m.outputs[0]

    def wide(self, sock):
        """Blends read distances out to their radius: a narrowed grid goes back to the full band."""
        return self.reband(sock, self.band).outputs[0] if sock.node.name in self.bands else sock

    def offset(self, sock, d):
        sock = self.narrow(sock)
        n = self.N.new("GeometryNodeSDFGridOffset")
        n.inputs["Distance"].default_value = d
        self.L.new(sock, n.inputs[0])
        if sock.node.name in self.bands:
            self.bands[n.name] = "narrow"
        return n.outputs[0]

    def opening(self, sock, r):
        return self.offset(self.offset(sock, -r), r)

    def union(self, socks, blend):
        if not blend:
            return self.boolean("UNION", socks)
        (how, r), = blend.items()
        fn = {"fillet": self.round_union, "chamfer": self.chamfer_union, "blend": self.smooth_union}[how]
        socks = [self.wide(s) for s in socks]
        acc = socks[0]
        for s in socks[1:]:
            # the Math-built blend loses interior tiles; the hard union restores them (see docstring)
            acc = self.boolean("UNION", [fn(acc, s, r), self.boolean("UNION", [acc, s])])
        return acc

    def emit(self, e):
        key = id(e)
        if key in self.cache:
            return self.cache[key]
        N, L = self.N, self.L
        if e.op == "mesh":
            socks = []
            for o in e.val:
                oi = N.new("GeometryNodeObjectInfo")
                oi.inputs["Object"].default_value = o
                oi.transform_space = "RELATIVE"
                socks.append(oi.outputs["Geometry"])
            if len(socks) > 1:
                j = N.new("GeometryNodeJoinGeometry")
                for s in socks:
                    L.new(s, j.inputs[0])
                geo = j.outputs[0]
            else:
                geo = socks[0]
            m = N.new("GeometryNodeMeshToSDFGrid")
            m.inputs["Voxel Size"].default_value = self.voxel
            m.inputs["Band Width"].default_value = self.band
            L.new(geo, m.inputs["Mesh"])
            out = m.outputs[0]
        elif e.op == "union":
            out = self.union([self.emit(a) for a in e.args], e.val)
        elif e.op == "intersect":
            out = self.boolean("INTERSECT", [self.emit(a) for a in e.args])
            if e.val:
                out = self.opening(out, e.val["fillet"])
        elif e.op == "difference":
            cuts = [self.emit(a) for a in e.args[1:]]
            out = self.boolean("DIFFERENCE", cuts, base=self.emit(e.args[0]))
            if e.val:
                # open only the part's neighbourhood of the cutters (an opening reads 2 r around a
                # point, so inside `near` it equals the opening of the whole part)
                r = e.val["fillet"]
                cut = cuts[0] if len(cuts) == 1 else self.boolean("UNION", cuts)
                near = self.offset(cut, r + 2 * self.voxel)
                local = self.boolean("INTERSECT", [out, self.offset(cut, 3 * r + 4 * self.voxel)])
                out = self.boolean("UNION", [self.opening(local, r), self.boolean("DIFFERENCE", [near], base=out)])
        elif e.op == "offset":
            out = self.offset(self.emit(e.args[0]), e.val)
        elif e.op == "smooth":
            kind, it, width = e.val
            idn = {"mean": "GeometryNodeSDFGridMean", "median": "GeometryNodeSDFGridMedian",
                   "laplacian": "GeometryNodeSDFGridLaplacian", "fillet": "GeometryNodeSDFGridFillet"}[kind]
            n = N.new(idn)
            L.new(self.emit(e.args[0]), n.inputs[0])
            n.inputs["Iterations"].default_value = it
            if "Width" in n.inputs:
                n.inputs["Width"].default_value = width
            out = n.outputs[0]
        else:
            raise ValueError(e.op)
        self.cache[key] = out
        return out


def band_for(e, voxel):
    """Narrow band (voxels) the sources need: the blend combinators read distances out to their
    radius, so the band must reach past it."""
    return max(BAND, int(math.ceil(e.radius() / voxel)) + 3)


def to_mesh(e, name, voxel=DEFAULT_VOXEL, adaptivity=0.0, band=None, keep_sources=False):
    """Evaluate an expression into a mesh object (mm). Returns (object, info)."""
    t0 = time.time()
    b = _Builder(voxel, band or band_for(e, voxel))
    g = b.N.new("GeometryNodeGridToMesh")
    g.inputs["Threshold"].default_value = 0.0
    g.inputs["Adaptivity"].default_value = adaptivity
    b.L.new(b.emit(e), g.inputs[0])
    b.L.new(g.outputs[0], b.out.inputs[0])
    host = bpy.data.objects.new(name, bpy.data.meshes.new(name))
    core.collection().objects.link(host)
    mod = host.modifiers.new("sdf", "NODES")
    mod.node_group = b.ng
    dg = bpy.context.evaluated_depsgraph_get()
    dg.update()
    me = bpy.data.meshes.new_from_object(host.evaluated_get(dg))
    host.modifiers.clear()
    old = host.data
    host.data = me
    bpy.data.meshes.remove(old)
    bpy.data.node_groups.remove(b.ng)
    me.name = name
    core.shade_smooth(host)
    if not keep_sources:
        _hide_sources(e)
    info = {"seconds": round(time.time() - t0, 2), "tris": core.tri_count(host), "voxel": voxel, "band": b.band}
    return host, info


def _hide_sources(e, seen=None):
    seen = seen if seen is not None else set()
    if id(e) in seen:
        return
    seen.add(id(e))
    if e.op == "mesh":
        for o in e.val:
            o.hide_render = True
            o.hide_viewport = True
    for a in e.args:
        if isinstance(a, Expr):
            _hide_sources(a, seen)


def sources(e, out=None):
    """Every source mesh object of an expression (to delete them after to_mesh)."""
    out = out if out is not None else []
    if e.op == "mesh":
        out += [o for o in e.val if o not in out]
    for a in e.args:
        if isinstance(a, Expr):
            sources(a, out)
    return out


def decimate_collapse(o, ratio=0.2):
    """Quadric edge collapse of an SDF high poly to ratio x its triangles. The SDF's dense flats cost
    nothing to collapse (zero quadric error) and the edge breaks keep their segments longest, so 0.2
    moves the surface by hundredths of a mm (measure it with surface_error). Use it on a whole high:
    the planar dissolve (decimate_planar) joins faces into ever larger n-gons and is quadratic on a
    multi-million-triangle receiver (round 1: still joining after 19 minutes)."""
    m = o.modifiers.new("dec", "DECIMATE")
    m.decimate_type = "COLLAPSE"
    m.ratio = ratio
    m.use_collapse_triangulate = True
    core.apply_mods(o)
    core.triangulate(o)
    return o


def decimate_planar(o, angle_deg=0.25):
    """Dissolve near-planar faces of an SDF mesh (flats come out as dense quads). Keeps edges and
    rounds; typically halves a machined part's high poly. Small parts only: quadratic on big flats
    (decimate_collapse for a whole receiver)."""
    m = o.modifiers.new("dec", "DECIMATE")
    m.decimate_type = "DISSOLVE"
    m.angle_limit = math.radians(angle_deg)
    m.delimit = {"NORMAL"}
    core.apply_mods(o)
    core.triangulate(o)
    return o


# ============================================================================= low poly


def lowpoly(objs, name, chamfer=0.6, angle=30.0, weld=1e-3, max_aspect=40.0, min_feature=0.06):
    """The scripted low-poly cage from hard-edged shells (the same profile code as the high poly at a
    lower segment count): one-segment chamfers on convex edges sharper than angle, concave edges kept
    sharp and split (the bake carries their fillets), weighted normals, triangulated. A chamfer strip
    0.6 mm wide and 100 mm long is two triangles with a 0.3 degree corner: every thin face's edges longer
    than max_aspect x its width are cut first (core.split_long_faces), features under min_feature mm
    (boolean strips and steps) are collapsed before the chamfer, and the triangulation flips
    edges between coplanar triangles to their better diagonal (core.beautify_planar), so slivers
    (smallest angle under 1 degree, v2/meshcheck.py) stay rare (round 1 review S5)."""
    o = core.join(objs, name) if isinstance(objs, (list, tuple)) else objs
    o.name = name
    core.clean(o, dissolve_deg=0.5, merge=weld)
    if min_feature:
        # the booleans leave strips and steps a few hundredths of a mm wide where two surfaces nearly
        # meet (a rail's base on the receiver's crown): under half a texel at 8 px/mm, they are slivers
        # and nothing else; collapsing them moves the surface by at most min_feature. Kept only when
        # the mesh stays closed (a collapse across a thin wall can open it).
        before = o.data.copy()
        h0 = core.health(o)
        core.tidy(o, dist=min_feature)
        h1 = core.health(o)
        if h1["open_edges"] + h1["nonmanifold_edges"] > h0["open_edges"] + h0["nonmanifold_edges"]:
            old_me = o.data
            o.data = before
            bpy.data.meshes.remove(old_me)
        else:
            bpy.data.meshes.remove(before)
    core.bevel(o, chamfer, 1, angle=angle, convex_only=True, harden=True)
    core.tidy(o)            # chamfers clamped on short edges leave zero-length edges: collapse them
    if max_aspect:
        core.split_long_faces(o, max_aspect)
    core.triangulate(o)
    if max_aspect:
        core.beautify_planar(o)
        core.weighted_normals(o, keep_sharp=True)
    return o


def allocate(weights, budget, floor=60, ceiling=None):
    """Share a triangle budget between parts in proportion to their first-person weight (screen
    area x attention, see fp_visibility()). floor: minimum per part. Returns {part: triangles}. When
    the floors alone exceed the budget it says so (the parts get their floors and the sum is over)."""
    names = list(weights)
    w = np.array([max(0.0, float(weights[n])) for n in names])
    out = {n: floor for n in names}
    left = budget - floor * len(names)
    if left < 0:
        print("[hp_sdf] WARNING allocate: %d parts x floor %d = %d triangles, over the budget %d" %
              (len(names), floor, floor * len(names), budget), flush=True)
    if left > 0 and w.sum() > 0:
        share = w / w.sum() * left
        for n, s in zip(names, share):
            out[n] += int(s)
    if ceiling:
        out = {n: min(v, ceiling.get(n, v)) for n, v in out.items()}
    return out


def fp_visibility(objs, eye, forward, up=(0.0, 0.0, 1.0), fov_deg=30.0, aspect=2340 / 1080, res=(234, 108)):
    """Screen share of each object seen from a first-person eye (rays through a res grid, nearest hit
    wins, so parts hidden behind others get nothing). Positions in the objects' frame; fov_deg is the
    vertical field of view (default the game's view-model camera, fp_camera.VIEW_MODEL_FOV 30; take the
    eye from the rig's hip pose: eye_from_rig()). Returns {object name: share of the screen}."""
    trees = []
    for o in objs:
        co, tri = core.arrays(o)
        trees.append(BVHTree.FromPolygons([tuple(v) for v in co], [tuple(t) for t in tri]))
    f = Vector(forward).normalized()
    r = f.cross(Vector(up)).normalized()
    u = r.cross(f)
    th = math.tan(math.radians(fov_deg) / 2)
    counts = np.zeros(len(objs))
    W, Hh = res
    E = Vector(eye)
    for j in range(Hh):
        for i in range(W):
            sx = ((i + 0.5) / W * 2 - 1) * th * aspect
            sy = (1 - (j + 0.5) / Hh * 2) * th
            d = (f + r * sx + u * sy).normalized()
            best, bi = 1e30, -1
            for k, t in enumerate(trees):
                hit = t.ray_cast(E, d)
                if hit[0] is not None and hit[3] < best:
                    best, bi = hit[3], k
            if bi >= 0:
                counts[bi] += 1
    total = W * Hh
    return {o.name: float(c / total) for o, c in zip(objs, counts)}


def eye_from_rig(rig, view="hip", aspect=2340 / 1080):
    """The game's camera in the pack frame (mm: x right, y forward, z up from the bore) from a rig.json
    pose: the weapon sits at R @ p + pos in camera space (Unity: x right, y up, z forward, metres;
    fp_camera's narrow-screen hip shift applied), so the camera is at -R^T pos in model space. Unity
    model space to the pack frame: (x, z, y - 0.035) x 1000. Returns (eye, forward, up)."""
    import fp_camera
    import muzzle_gate
    R = muzzle_gate.euler(*rig.get(view + "Rot", [0, 0, 0]))
    pos = np.array(rig[view], float)
    if view == "hip":
        pos = np.array(fp_camera.hip_on_screen(list(pos), aspect))
    e = -R.T @ pos
    f = R.T @ np.array([0.0, 0.0, 1.0])
    u = R.T @ np.array([0.0, 1.0, 0.0])
    to_pack = lambda v, point: (v[0] * 1000, v[2] * 1000, (v[1] - (0.035 if point else 0.0)) * 1000)
    return Vector(to_pack(e, True)), Vector(to_pack(f, False)).normalized(), Vector(to_pack(u, False)).normalized()


# ============================================================================= measurement


def surface_error(hp, reference, samples=20000, seed=0):
    """Distance (mm) from points on hp to the reference mesh: p50, p90, max. Use it to check that the
    SDF high poly still matches its hard-edged source (edge breaks and fillets move it by about
    r (1 - 1/sqrt(2)) at an edge, nothing on flats)."""
    co, tri = core.arrays(hp)
    rng = np.random.default_rng(seed)
    p = co[tri]
    area = np.linalg.norm(np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0]), axis=1) / 2
    pick = rng.choice(len(tri), size=min(samples, len(tri)), p=area / area.sum())
    a, b = rng.random(len(pick)), rng.random(len(pick))
    flip = a + b > 1
    a[flip], b[flip] = 1 - a[flip], 1 - b[flip]
    q = p[pick, 0] + (p[pick, 1] - p[pick, 0]) * a[:, None] + (p[pick, 2] - p[pick, 0]) * b[:, None]
    rco, rtri = core.arrays(reference)
    tree = BVHTree.FromPolygons([tuple(v) for v in rco], [tuple(t) for t in rtri])
    d = np.array([tree.find_nearest(Vector(v))[3] for v in q])
    return {"p50": float(np.percentile(d, 50)), "p90": float(np.percentile(d, 90)), "max": float(d.max())}

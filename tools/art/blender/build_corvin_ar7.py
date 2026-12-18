"""
CorvinAR7 (the rifle class: an M4-pattern 5.56 mm carbine, flat-top upper, free-float slotted handguard,
flip-up sights, 6-position stock), built in Blender from code as separate hard-surface parts. Backlog
item 8: the gold-standard weapon. No manufacturer names, roll marks, markings or logos (DECISIONS 41).

    python -I build_corvin_ar7.py <repo root> [--stage geo|full] [--size 4096] [--samples 16]
        [--out-root <dir>] [--no-render] [--review-samples 96] [--uv-angle 66] [--uv-margin 0.0007]
        [--save-blend]

geo   builds the high and low parts, unwraps, prints triangles and texel density per part and renders
      quick clay views into <out-root>/geo (minutes, for iterating on shapes; --no-render skips them,
      --save-blend keeps the scene as <out-root>/geo/geo.blend).
full  geo, then bakes the maps from the high poly, exports FBX + PNG + rig file into
      <out-root>/Assets/Roomfire/Art/Weapons/CorvinAR7 and renders the review turntables into
      <out-root>/docs/art/turntables (about an hour at 4096 on 4 cores).

Sources. Side silhouettes of the receiver set, grip, magazine and stock follow the public-domain
reference photograph traced into m4_trace.json (tools/art/ref_trace.py, scale from the rail slot
pitch; docs/art/reference/CREDITS.md), redrawn here as clean straight lines and arcs (the raw trace
steps in pixels, which is the stair-stepping the owner saw). The free-float handguard, flip-up sights,
low-profile front and the sight positions follow the configuration the previous generated asset had
(tools/art/weapons/CorvinAR7.json: rear aperture 30 mm behind the trigger, front post 338 mm ahead
of it, both 66.5 mm over the bore; aperture 11 / 5 mm, post 1.8 mm at the tip), so the sight picture
and the rig poses do not move. Widths and round parts are published dimensions of the real type.

Frame (the same as weapon_from_mesh.py, so the rig file and Unity need no change): metres, y forward
from the trigger blade, z up with the bore 35 mm over the origin, -x is the weapon's right. Numbers in
this file are millimetres with z measured from the bore (Z_BORE is added on the way to metres). The
FBX is written with y negated (DECISIONS 43): Unity reads it as +z forward, +x right, +y up.

Parts. Every part is its own object with its origin on its pivot, so backlog item 9 can move it:
the upper receiver is the LOD0 root "CorvinAR7_LOD0" and every other LOD0 part is its child. The rig
file lists them under "parts" (node name, finish, pivot in Unity model space, how it moves and how
far). LOD1 and LOD2 are single merged meshes (a view model never leaves LOD0).

High / low. Each part is built twice from the same code: the high with round 3-segment bevels on
every hard edge, 96-sided round parts and the small detail that only the normal map carries (stock
slots, serrations, screw slots); the low with a one-segment chamfer on every edge sharper than 30
degrees (inside corners stay sharp and split), and 12 to 32-sided round parts. Both carry
weighted normals by face strength (flats stay flat up to the bevel, rounds stay round). Every part is
one closed shell or several that do not touch face to face, and low and high enclose the same volume. The bake explodes the parts so a ray only meets its own high. Occlusion is baked on the
assembled low and packed into the green channel of the MetallicSmoothness map (URP Lit reads
occlusion from G; R metallic, A smoothness), so there is no separate occlusion map.

UVs. Smart-projected per part, islands averaged to one world scale, then the receiver and sight
parts (and the charging handle, which sits under the eye) scaled to twice the linear density of the
rest and everything packed together: about 100 px/cm on receiver and sights and 50 elsewhere at 4K.
Faces hidden at rest and in the moved states (magazine out, carrier and handle back) get a quarter;
faces only a moved part uncovers, and receiver faces turned down, get the 50 px/cm class.

Finishes come from weapon_from_mesh.PALETTE (read from that file, so the six weapons stay on one
palette, DECISIONS 68 to 72): coated metal dielectric, polymer matte, worn edges to bare metal on the
parts the hands reach, dust and grime in recesses, roughness variation at two scales.
"""
import ast
import functools
import json
import math
import os
import sys
import time

import bpy
import bmesh  # noqa: E402  (bmesh only exists once bpy is loaded)
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

print = functools.partial(print, flush=True)
T0 = time.time()

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import fp_camera  # noqa: E402  (the game's view-model camera and hip pose, shared with weapon_from_mesh)
args = sys.argv[1:]


def opt(flag, default):
    return args[args.index(flag) + 1] if flag in args else default


ROOT = os.path.abspath(args[0]) if args and not args[0].startswith("--") else os.getcwd()
STAGE = opt("--stage", "full")
SIZE = int(opt("--size", 4096))
SAMPLES = int(opt("--samples", 16))
OUT_ROOT = os.path.abspath(opt("--out-root", ROOT))
RENDER = "--no-render" not in args
REVIEW_SAMPLES = int(opt("--review-samples", 96))
NAME = "CorvinAR7"
TAG = "[%s]" % NAME
OUT_DIR = os.path.join(OUT_ROOT, "Assets", "Roomfire", "Art", "Weapons", NAME)
REVIEW_DIR = os.path.join(OUT_ROOT, "docs", "art", "turntables")
GEO_DIR = os.path.join(OUT_ROOT, "geo")
Z_BORE = 35.0            # the bore is 35 mm over the model origin (weapon_from_mesh.BORE_OVER_ORIGIN)


def log(*a):
    print(TAG, "%6.0fs" % (time.time() - T0), *a)


def M(mm):
    return mm / 1000.0


def W(x, y, z):
    """Millimetres (z from the bore) -> working-frame metres."""
    return (M(x), M(y), M(z + Z_BORE))


# ----------------------------------------------------------------------------- palette (one source)

def load_palette():
    src = open(os.path.join(HERE, "weapon_from_mesh.py")).read()
    for node in ast.parse(src).body:
        if isinstance(node, ast.Assign) and getattr(node.targets[0], "id", None) == "PALETTE":
            return ast.literal_eval(node.value)
    raise RuntimeError("PALETTE not found in weapon_from_mesh.py")


PALETTE = load_palette()
METAL_BARE = {"bare"}
EDGE_WEAR = 0.55

# ----------------------------------------------------------------------------- scene

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = SAMPLES
scene.unit_settings.system = "METRIC"
COLL = bpy.context.collection

TRACE = json.load(open(os.path.join(HERE, "m4_trace.json")))
LM = TRACE["landmarks"]
UR, UF = LM["upper_rear"][0], LM["upper_front"][0]            # -85.4, 114.7: the 200 mm upper
RT = 31.65                                                    # rail top over the bore (photo)
MUZZLE = LM["muzzle_tip"][0]                                  # 502.4
FH0 = LM["fh_rear"][0]                                        # 454.9, rear of the flash hider
PORT_Y0, PORT_Y1 = LM["port_rear_top"][0] - 1.0, LM["port_front_bottom"][0]
PORT_Z0, PORT_Z1 = LM["port_front_bottom"][1], LM["port_rear_top"][1]
HG0, HG1 = UF + 0.6, 370.5                                    # free-float handguard
REAR_AP = (-30.0, 66.5)                                       # aperture centre (y, z): the old asset's
FRONT_TIP = (338.0, 66.5)                                     # and its front post tip, unchanged
SEL = (-37.0, -32.0)                                          # selector axis (photo review F1)
TRIG_PIN = (12.0, -31.0)
HAMMER_PIN = (-6.3, -38.0)
TAKEDOWN = (-60.0, -20.0)
PIVOT_PIN = (109.0, -18.0)
MAG_REL = (LM["mag_release"][0], LM["mag_release"][1])
RIGHT = -1.0                                                  # the weapon's right is -x
FA_END = (RIGHT * 19.0, -60.0, 5.0)                           # forward-assist housing's rear face centre
FA_DIR = (RIGHT * 11.0, -22.0, 2.0)                           # its axis, pointing out of the housing


# ----------------------------------------------------------------------------- geometry primitives
# All return a new object in the working frame. Profiles are lists of (a, b) in mm.


def new_obj(name, bm):
    me = bpy.data.meshes.new(name)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    COLL.objects.link(o)
    return o


def ccw(pts):
    a = sum(pts[i][0] * pts[(i + 1) % len(pts)][1] - pts[(i + 1) % len(pts)][0] * pts[i][1] for i in range(len(pts)))
    return pts if a > 0 else pts[::-1]


def dedupe(pts, eps=0.02):
    out = []
    for p in pts:
        if not out or abs(p[0] - out[-1][0]) + abs(p[1] - out[-1][1]) > eps:
            out.append((float(p[0]), float(p[1])))
    if len(out) > 2 and abs(out[0][0] - out[-1][0]) + abs(out[0][1] - out[-1][1]) <= eps:
        out.pop()
    return out


def prism(name, pts, a0, a1, axis="x", taper=None):
    """Polygon pts extruded along an axis. axis x: pts are (y, z); y: (x, z); z: (x, y).
    taper(y, z) -> scale of the half width (optional, x-prisms only; must be linear in y and z)."""
    pts = ccw(dedupe(pts))
    bm = bmesh.new()

    def v(p, a):
        if axis == "x":
            return bm.verts.new(W(a, p[0], p[1]))
        if axis == "y":
            return bm.verts.new(W(p[0], a, p[1]))
        return bm.verts.new((M(p[0]), M(p[1]), M(a + Z_BORE)))

    r0 = [v(p, a0) for p in pts]
    r1 = [v(p, a1) for p in pts]
    bm.faces.new(r0[::-1])
    bm.faces.new(r1)
    n = len(pts)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((r0[i], r0[j], r1[j], r1[i]))
    if taper is not None:
        # The taper must be linear in (y, z): the caps then stay planar ngons and every side quad a
        # symmetric trapezoid. (Triangulating the concave caps first folded triangles over the
        # outline: inward-facing faces on the grip and stock that the bake could not hit.)
        for vv in bm.verts:
            y, z = vv.co.y * 1000.0, vv.co.z * 1000.0 - Z_BORE
            vv.co.x *= taper(y, z)
    return new_obj(name, bm)


def lathe(name, prof, segs, axis="y", centre=(0.0, 0.0), a0=0.0):
    """Closed polygon prof of (t, r) revolved round an axis through centre. axis y: centre (x, z);
    axis x: centre (y, z); axis z: centre (x, y). Points with r = 0 become poles."""
    prof = dedupe(prof)
    bm = bmesh.new()
    rings = []
    for t, r in prof:
        if r <= 1e-9:
            rings.append([None])
            continue
        ring = []
        for k in range(segs):
            a = a0 + 2 * math.pi * k / segs
            c, s = r * math.cos(a), r * math.sin(a)
            if axis == "y":
                p = W(centre[0] + c, t, centre[1] + s)
            elif axis == "x":
                p = W(t, centre[0] + c, centre[1] + s)
            else:
                p = (M(centre[0] + c), M(centre[1] + s), M(t + Z_BORE))
            ring.append(p)
        rings.append(ring)
    verts = []
    for ring in rings:
        if ring == [None]:
            verts.append(None)
        else:
            verts.append([bm.verts.new(p) for p in ring])
    for i, (t, r) in enumerate(prof):
        if verts[i] is None:
            t_, = [t]
            verts[i] = bm.verts.new(W(0, t, 0) if axis == "y" else W(t, 0, 0))
            if axis == "y":
                verts[i].co = W(centre[0], t, centre[1])
            elif axis == "x":
                verts[i].co = W(t, centre[0], centre[1])
            else:
                verts[i].co = (M(centre[0]), M(centre[1]), M(t + Z_BORE))
    n = len(prof)
    for i in range(n):
        a, b = verts[i], verts[(i + 1) % n]
        if isinstance(a, list) and isinstance(b, list):
            for k in range(segs):
                kk = (k + 1) % segs
                bm.faces.new((a[k], a[kk], b[kk], b[k]))
        elif isinstance(a, list):
            for k in range(segs):
                bm.faces.new((a[k], a[(k + 1) % segs], b))
        elif isinstance(b, list):
            for k in range(segs):
                bm.faces.new((a, b[(k + 1) % segs], b[k]))
    return new_obj(name, bm)


def cyl(name, r, a0, a1, segs, axis="y", centre=(0.0, 0.0)):
    return lathe(name, [(a0, 0), (a0, r), (a1, r), (a1, 0)], segs, axis, centre)


def orient(o, at, direction):
    """Move an object built round the bore line (y axis, x = z = 0 from the bore) so its +y axis points
    along direction and its origin lands on at (mm, z from the bore)."""
    d = Vector(direction).normalized()
    q = Vector((0.0, 1.0, 0.0)).rotation_difference(d)
    o.data.transform(Matrix.Translation(W(*at)) @ q.to_matrix().to_4x4() @ Matrix.Translation((0, 0, -M(Z_BORE))))
    return o


def box(name, x0, x1, y0, y1, z0, z1):
    return prism(name, [(y0, z0), (y1, z0), (y1, z1), (y0, z1)], x0, x1, "x")


def rrect(y0, y1, z0, z1, r, n=4):
    """Rounded rectangle outline (y, z)."""
    r = min(r, (y1 - y0) / 2, (z1 - z0) / 2)
    out = []
    for cy, cz, a in ((y1 - r, z0 + r, -90), (y1 - r, z1 - r, 0), (y0 + r, z1 - r, 90), (y0 + r, z0 + r, 180)):
        for k in range(n + 1):
            t = math.radians(a + 90.0 * k / n)
            out.append((cy + r * math.cos(t), cz + r * math.sin(t)))
    return out


def stadium(y0, y1, zc, h, n=6):
    return rrect(y0, y1, zc - h / 2, zc + h / 2, h / 2, n)


def fillet(pts, radii, n=3):
    """Round the corners of a polygon: radii maps corner index -> radius (mm)."""
    out = []
    m = len(pts)
    for i, p in enumerate(pts):
        r = radii.get(i, 0.0)
        if r <= 0:
            out.append(p)
            continue
        a, b = np.array(pts[i - 1], float), np.array(pts[(i + 1) % m], float)
        c = np.array(p, float)
        u, w = (a - c), (b - c)
        lu, lw = np.linalg.norm(u), np.linalg.norm(w)
        u, w = u / lu, w / lw
        ang = math.acos(max(-1.0, min(1.0, float(u @ w))))
        d = min(r / math.tan(ang / 2), lu * 0.45, lw * 0.45)
        p0, p1 = c + u * d, c + w * d
        for k in range(n + 1):
            t = k / n
            q = (1 - t) ** 2 * p0 + 2 * (1 - t) * t * c + t * t * p1      # quadratic: tangent at both ends
            out.append((float(q[0]), float(q[1])))
    return out


def chaikin(pts, it=1, keep=()):
    for _ in range(it):
        out = []
        m = len(pts)
        for i in range(m):
            p, q = np.array(pts[i]), np.array(pts[(i + 1) % m])
            if i in keep:
                out.append(tuple(p))
            out.append(tuple(0.75 * p + 0.25 * q))
            out.append(tuple(0.25 * p + 0.75 * q))
        pts = out
        keep = ()
    return pts


# ----------------------------------------------------------------------------- mesh operations


def apply_mods(o):
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
    old = o.data
    o.modifiers.clear()
    o.data = me
    bpy.data.meshes.remove(old)
    return o


def boolean(o, others, op="DIFFERENCE"):
    others = [c for c in others if c is not None]
    if not others:
        return o
    for c in others:
        m = o.modifiers.new("b", "BOOLEAN")
        m.operation = op
        m.solver = "EXACT"
        m.object = c
        apply_mods(o)
    for c in others:
        bpy.data.objects.remove(c, do_unlink=True)
    return o


def union(name, objs):
    o = objs[0]
    o.name = name
    return boolean(o, objs[1:], "UNION")


def join(objs, name):
    """Join meshes (no boolean): separate closed shells in one object, custom normals kept."""
    objs = [o for o in objs if o is not None]
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    if len(objs) > 1:
        bpy.ops.object.join()
    o = bpy.context.view_layer.objects.active
    o.name = name
    o.data.name = name
    return o


def clean(o, dissolve=True):
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
    bmesh.ops.dissolve_degenerate(bm, edges=bm.edges, dist=1e-6)
    if dissolve:
        bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(0.5), verts=bm.verts, edges=bm.edges)
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(o.data)
    bm.free()
    o.data.update()


def bevel(o, width, segs, harden=True, angle=30.0, convex_only=False):
    """Bevel every edge sharper than angle. convex_only (the low poly): inside corners (slot floors,
    pocket bottoms, where a boss meets a face) keep a sharp edge; the bake carries their fillet."""
    m = o.modifiers.new("bevel", "BEVEL")
    m.width = width
    m.segments = segs
    if convex_only:
        bm = bmesh.new()
        bm.from_mesh(o.data)
        lay = bm.edges.layers.float.get("bevel_weight_edge") or bm.edges.layers.float.new("bevel_weight_edge")
        lim = math.radians(angle)
        sharp = []
        for e in bm.edges:
            turn = len(e.link_faces) == 2 and e.calc_face_angle(0.0) > lim
            e[lay] = 1.0 if (turn and e.is_convex) else 0.0
            sharp.append(bool(turn and not e.is_convex))
        bm.to_mesh(o.data)
        bm.free()
        # Inside corners stay unbevelled, so they must be split: a smooth vertex normal averaged round
        # a 90 degree inside corner bends every face that touches it (fans in the normal map, smudges
        # in the render).
        a = o.data.attributes.get("sharp_edge") or o.data.attributes.new("sharp_edge", "BOOLEAN", "EDGE")
        a.data.foreach_set("value", sharp)
        m.limit_method = "WEIGHT"
    else:
        m.limit_method = "ANGLE"
        m.angle_limit = math.radians(angle)
    m.use_clamp_overlap = True
    m.miter_outer = "MITER_ARC" if segs > 1 else "MITER_SHARP"
    o.data.polygons.foreach_set("use_smooth", [True] * len(o.data.polygons))
    if harden:
        # Weighted normals by face strength instead of the bevel's own hardening: the original faces
        # are strong and the bevel's weak, so a flat keeps its own normal up to the bevel while a
        # round (tube, barrel, knob) stays smooth round its circumference. Hardening flattened every
        # facet of a round next to a bevelled end, which the bake then carried as 3 to 13 degree steps.
        m.face_strength_mode = "FSTR_ALL"
        wn = o.modifiers.new("weighted", "WEIGHTED_NORMAL")
        wn.mode = "FACE_AREA"
        wn.weight = 50
        wn.use_face_influence = True
        wn.keep_sharp = True
    apply_mods(o)


def triangulate(o):
    m = o.modifiers.new("tri", "TRIANGULATE")
    m.quad_method = "BEAUTY"
    m.ngon_method = "BEAUTY"
    m.keep_custom_normals = True
    apply_mods(o)


def tris(o):
    return sum(len(p.vertices) - 2 for p in o.data.polygons)


def health(o):
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bad = [e for e in bm.edges if len(e.link_faces) != 2]
    open_e = sum(1 for e in bad if len(e.link_faces) == 1)
    nonman = sum(1 for e in bad if len(e.link_faces) > 2)
    for e in bad[:4]:
        c = (e.verts[0].co + e.verts[1].co) / 2 * 1000.0
        log("   bad edge in %s at x %.2f y %.2f z %.2f mm (z from bore), %d faces" % (o.name, c.x, c.y, c.z - Z_BORE, len(e.link_faces)))
    bm.free()
    return open_e, nonman


# ============================================================================= the parts
# Each builder takes hi (high poly or low poly) and returns a list of shells (objects) for the part.
# Round parts: segs(n) picks the side count.


def S(hi, lo_n, hi_n=96):
    return hi_n if hi else lo_n


RAIL_PROFILE = [(-8.0, 22.2), (8.0, 22.2), (10.6, 23.9), (10.6, 25.6), (7.8, RT), (-7.8, RT), (-10.6, 25.6), (-10.6, 23.9)]


def rail_slots(y0, y1, phase, hi, top=RT, half=12.0):
    """Cross slots of a MIL-STD-1913 rail: 5.23 mm wide, 10.0 mm pitch, 3 mm deep."""
    cuts, y = [], phase
    while y < y0 + 1.5:
        y += 10.0
    while y + 5.23 < y1 - 1.5:
        cuts.append(box("slot", -half, half, y, y + 5.23, top - 3.0, top + 2.0))
        y += 10.0
    return cuts


def part_upper(hi):
    sect = [(-13.0, -14.6), (13.0, -14.6), (13.0, 9.0), (12.2, 13.5), (10.0, 18.0), (8.0, 22.2)] + \
           RAIL_PROFILE[2:4] + RAIL_PROFILE[4:6] + RAIL_PROFILE[6:8] + [(-8.0, 22.2), (-10.0, 18.0), (-12.2, 13.5), (-13.0, 9.0)]
    body = prism("upper", sect, UR, UF, "y")
    # Forward assist: a short round housing (14 mm) on the right rear, its axis about 26 degrees out
    # from the side and a little up, buried in the receiver at the front so the hi poly's bevel
    # fillets it into the side; the plunger button (separate shell) closes its rear end.
    fa = lathe("fa_housing", [(-24.0, 0), (-24.0, 7.0), (0.0, 7.0), (0.0, 0)], S(hi, 20), "y", (0.0, 0.0))
    orient(fa, FA_END, FA_DIR)
    # Brass deflector behind the port, rising from the side, front face square to the port.
    defl = prism("deflector", [(PORT_Y0 - 24, -1.0), (PORT_Y0 - 1.5, -1.0), (PORT_Y0 - 1.5, 17.5), (PORT_Y0 - 9.0, 17.5)],
                 RIGHT * 17.6, RIGHT * 11.0, "x")
    # Rear lug that carries the charging-handle latch shoulder.
    o = union("UpperReceiver", [body, fa, defl])
    cuts = [
        box("port", RIGHT * 20, RIGHT * 6.5, PORT_Y0, PORT_Y1, PORT_Z0, PORT_Z1),                # ejection port
        box("ch_channel", -6.4, 6.4, UR - 2, UR + 24, 19.6, 40),                                 # charging-handle channel
        box("ch_pocket", -20.5, 20.5, UR - 2, UR + 3.2, 19.6, 40),                               # seat for the T
    ]
    cuts += rail_slots(UR + 24, UF, -62.6, hi)
    if hi:
        # Left side flute and the forward-assist plunger seat; both shallow, normal-map only.
        cuts.append(prism("flute", stadium(UR + 30, UF - 26, -9.0, 3.4, 8), 12.2, 14.0, "x"))
    boolean(o, cuts)
    # Plunger: a flat 11 mm button with a rounded edge (the bevel), 3.5 mm proud of the housing.
    plunger = lathe("fa_plunger", [(-1.5, 0), (-1.5, 5.5), (3.5, 5.5), (3.5, 0)], S(hi, 20), "y", (0.0, 0.0))
    orient(plunger, FA_END, FA_DIR)
    return [o, plunger]


def part_lower(hi):
    # Lower receiver side outline (y, z from the bore), redrawn from the trace: buffer tower at the
    # rear top, grip tang, trigger-guard ears, magazine well with its flared mouth, pivot-pin lug.
    out = [(-89.5, -15.0), (-89.5, -31.0), (-84.5, -35.0), (-72.0, -38.6), (-66.2, -43.8), (-63.6, -50.0),
           (-64.4, -54.2), (-31.5, -54.2), (-30.8, -56.0), (-30.8, -66.0), (-26.0, -66.0), (-26.0, -57.0),
           (28.5, -57.0), (28.5, -75.4), (101.3, -75.4), (103.8, -70.0), (106.8, -68.2), (106.8, -65.6),
           (104.4, -63.0), (103.6, -59.5), (103.6, -37.2), (105.5, -33.0), (114.7, -25.4), (114.7, -15.0)]
    rad = {1: 3, 2: 4, 3: 6, 4: 6, 5: 3, 6: 1.5, 9: 1.0, 10: 1.0, 11: 1.0, 12: 1.0, 14: 1.0, 15: 1.5, 16: 1.5,
           17: 1.0, 18: 1.5, 19: 1.0, 20: 2, 21: 5, 22: 2, 23: 1.0}
    out = fillet(out, rad, 3 if hi else 2)

    body = prism("lower", out, -12.2, 12.2, "x")
    # The magazine well is wider than the receiver (13.4 against 12.2 mm).
    well = prism("magwell", [(28.5, -16.0), (28.5, -75.4), (101.3, -75.4), (103.8, -70.0), (106.8, -68.2), (106.8, -65.6),
                             (104.4, -63.0), (103.6, -59.5), (103.6, -37.2), (105.5, -33.0), (114.7, -25.4), (114.7, -16.0)],
                 -13.4, 13.4, "x")
    # Trigger guard: the bar under the opening, narrower than the receiver, with its two ears.
    guard = prism("guard", fillet([(-30.8, -64.0), (-27.0, -64.0), (-22.0, -76.0), (22.0, -76.0), (27.5, -70.0),
                                   (29.0, -60.0), (31.0, -60.0), (31.0, -76.0), (24.0, -81.0), (-17.0, -81.0),
                                   (-30.8, -78.5)], {1: 3, 2: 4, 3: 4, 4: 4, 7: 2, 8: 4, 9: 2, 10: 4}, 3 if hi else 2),
                  -5.8, 5.8, "x")
    tower = lathe("tower", [(-96.8, 0), (-96.8, 16.4), (-89.0, 16.4), (-88.0, 0)], S(hi, 28), "y", (0, 0))
    o = union("LowerReceiver", [body, well, guard, tower])
    # Fence round the magazine release (right) and bolt-catch boss (left).
    fence = prism("fence", fillet([(MAG_REL[0] - 9.5, MAG_REL[1] + 9.0), (MAG_REL[0] + 1.5, MAG_REL[1] + 9.0),
                                   (MAG_REL[0] + 1.5, MAG_REL[1] - 9.0), (MAG_REL[0] - 9.5, MAG_REL[1] - 9.0)],
                                  {0: 3, 1: 1, 2: 1, 3: 3}, 2), RIGHT * 14.6, RIGHT * 11.0, "x")
    boss = prism("bc_boss", fillet([(26.0, -11.0), (33.0, -14.0), (33.0, -30.0), (26.0, -30.0)], {1: 2, 2: 2, 3: 2}, 2),
                 11.5, 14.3, "x")
    boolean(o, [fence, boss], "UNION")
    cuts = [prism("guard_open", rrect(-25.5, 27.5, -75.6, -57.6, 6.0, 4 if hi else 3), -6.5, 6.5, "x"),
            prism("well", rrect(31.8, 103.0, -80, -14, 2.0, 2), -11.6, 11.6, "x")]           # magazine well opening
    boolean(o, cuts)
    shells = [o]
    # Pins and screws (separate shells), heads proud of both sides.
    for (py, pz), rr, h in ((PIVOT_PIN, 3.9, 1.2), (TAKEDOWN, 3.9, 1.2), (HAMMER_PIN, 2.4, 0.6), (TRIG_PIN, 2.4, 0.6)):
        for sx in (1, -1):
            x0 = sx * 13.0
            shells.append(cyl("pin", rr, min(x0, x0 + sx * (0.4 + h)), max(x0, x0 + sx * (0.4 + h)), S(hi, 8, 48), "x", (py, pz)))
    # Selector detent shaft end on the right, buffer-retainer and take-down detent are inside.
    shells.append(cyl("sel_shaft", 3.0, RIGHT * 14.2, RIGHT * 12.6, S(hi, 12, 48), "x", SEL))
    return shells


def part_grip(hi):
    g = [(-31.6, -54.6), (-64.1, -54.6), (-65.7, -63.3), (-81.5, -85.4), (-89.4, -98.1), (-111.5, -128.2),
         (-116.3, -135.3), (-116.3, -138.4), (-102.1, -143.2), (-92.6, -144.8), (-69.6, -151.1), (-64.1, -151.1),
         (-59.3, -147.9), (-60.4, -142.0), (-49.0, -115.5), (-44.3, -109.2),
         (-41.1, -107.6), (-34.8, -107.6), (-34.0, -105.2), (-36.4, -102.1), (-38.0, -97.3), (-31.6, -85.4),
         (-28.5, -82.3), (-25.0, -82.3), (-25.0, -78.3), (-30.9, -78.3)]
    g = chaikin(g, 1)          # one outline for low and high: two passes on the high moved its strap edges off the low's by more than the bake cage
    g = [(y, max(z, -151.4)) for y, z in g]

    # A2-type section: 30 mm wide at the back strap narrowing to about 25 at the front strap (a taper
    # linear in y and z, so the sides stay planar and low and high agree), its long edges rounded
    # with a 6 mm radius (BEVEL_OPTS: the low carries it in two segments, within the bake cage), which
    # makes the section an oval rather than a plank. u runs across the grip, back strap to front.
    return [prism("Grip", g, -15.0, 15.0, "x", taper=lambda y, z: 1.0 - 0.0026 * (0.910 * y - 0.414 * z + 50.0))]


def part_stock(hi):
    housing = lathe("housing", [(-247.5, 0), (-247.5, 18.0), (-138.0, 18.0), (-135.5, 16.8), (-135.5, 0)], S(hi, 32), "y", (0, 0))
    # Butt: the face leans 2.6 mm forward toward the toe, the heel (top rear) is rounded, the toe is
    # sloped up toward the front and pierced by the sling slot. The butt narrows toward the front and
    # toward the top (a taper linear in y and z keeps every face planar, so low and high still agree
    # for the bake): 39 mm at the toe, about 32 at the top front, into the 25 mm web under the tube.
    butt = prism("butt", fillet([(-272.1, 10.0), (-268.0, 20.6), (-250.0, 20.6), (-246.0, 17.0),
                                 (-246.0, -95.0), (-236.0, -101.8), (-232.0, -106.5), (-252.0, -111.5), (-264.0, -111.5),
                                 (-269.5, -106.0), (-270.89, -44.0)],
                                {0: 4, 1: 8, 3: 2, 5: 2, 6: 2, 7: 4, 8: 3, 9: 4}, 3 if hi else 2),
                 -19.5, 19.5, "x", taper=lambda y, z: 1.0 - 0.0040 * (y + 272.0) - 0.0006 * (z + 111.5))
    # Body under the tube: its lower edge one straight slope from the toe up to the front of the
    # housing (the 6-position stock's side silhouette), no step down at the butt.
    web = prism("web", fillet([(-247.0, -4.0), (-140.0, -4.0), (-134.0, -26.5), (-134.0, -46.7), (-137.7, -51.4),
                               (-150.0, -53.0), (-240.0, -97.0), (-247.0, -97.0)],
                              {1: 3, 2: 2, 3: 2, 4: 2, 5: 3}, 3 if hi else 2), -12.5, 12.5, "x")
    lug = prism("lug", fillet([(-136.0, -8.0), (-104.0, -8.0), (-104.0, -24.0), (-110.0, -27.0), (-136.0, -27.0)],
                              {1: 2, 2: 2, 3: 2}, 2), -9.0, 9.0, "x")
    o = union("Stock", [housing, butt, web, lug])
    cuts = [prism("sling", rrect(-262.0, -249.0, -106.0, -100.5, 2.7, 3 if hi else 2), -30, 30, "x")]
    if hi:
        for sx in (1, -1):                       # four slots per side on the housing (photo), baked only
            for k in range(4):
                y0 = -236.0 + k * 25.0
                cuts.append(prism("hs", stadium(y0, y0 + 20.0, 5.5, 4.2, 6), sx * 15.6, sx * 22.0, "x"))
        for k in range(22):                      # butt-plate serrations, 2 mm (smaller does not bake)
            z = -100.0 + 5.0 * k
            yf = -272.1 + 2.6 * (10.0 - z) / 116.0 if z < 10.0 else -272.1
            cuts.append(box("ser", -21, 21, yf - 1.0, yf + 0.8, z, z + 2.0))
    boolean(o, cuts)
    # Lock lever under the front of the body, hanging below the slope.
    lever = prism("lever", fillet([(-176.0, -62.0), (-171.0, -76.0), (-165.0, -76.5), (-150.0, -58.0), (-152.0, -50.0)],
                                  {1: 2, 2: 2, 3: 3}, 2), -4.0, 4.0, "x")
    return [o, lever]


def part_buffer(hi):
    tube = lathe("tube", [(-150.0, 0), (-150.0, 14.6), (-104.0, 14.6), (-104.0, 0)], S(hi, 28), "y", (0, 0))
    strip = box("strip", -4.2, 4.2, -148.0, -110.0, -16.8, -12.0)
    o = union("BufferTube", [tube, strip])
    nut = lathe("nut", [(-104.6, 0), (-104.6, 16.6), (-103.6, 17.8), (-97.8, 17.8), (-97.8, 0)], S(hi, 24), "y", (0, 0))
    notches = [box("n", -2.6, 2.6, -105.5, -101.0, 15.0, 20.0)]
    for a in (120, 240):
        n_ = box("n", -2.6, 2.6, -105.5, -101.0, 15.0, 20.0)
        n_.rotation_euler = (0, math.radians(a), 0)
        n_.location = Vector((0, 0, M(Z_BORE))) - Matrix.Rotation(math.radians(a), 3, "Y") @ Vector((0, 0, M(Z_BORE)))
        notches.append(n_)
    boolean(nut, notches)
    plate = lathe("plate", [(-97.8, 0), (-97.8, 18.4), (-96.6, 18.4), (-96.6, 0)], S(hi, 24), "y", (0, 0))
    # End plate with its sling loop under the tube.
    tab = prism("tab", fillet([(-6.0, -15.0), (6.0, -15.0), (6.0, -27.0), (3.0, -31.0), (-3.0, -31.0), (-6.0, -27.0)],
                              {2: 2, 3: 2, 4: 2, 5: 2}, 2), -97.9, -96.5, "y")
    boolean(tab, [prism("loop", rrect(-3.2, 3.2, -27.6, -21.0, 2.2, 3 if hi else 2), -99.0, -95.0, "y")])
    plate = union("plate", [plate, tab])
    # One shell: tube, nut and plate touch face to face, which the bake cannot tell apart.
    return [union("BufferTube", [o, nut, plate])]


def part_handguard(hi):
    # Free-float slotted handguard: an eight-sided tube section with the full-length top rail.
    # The rail is machined out of the top: the shoulders run straight into its sides (no dovetail
    # undercut, whose acute notch the bake could not resolve).
    sect = [(-12.0, -19.0), (12.0, -19.0), (19.6, -11.4), (19.6, 15.5), (15.0, 20.5), (10.6, 22.0)] + \
           RAIL_PROFILE[2:4] + RAIL_PROFILE[4:6] + RAIL_PROFILE[6:8] + [(-10.6, 22.0), (-15.0, 20.5), (-19.6, 15.5), (-19.6, -11.4)]
    o = prism("Handguard", sect, HG0, HG1, "y")
    cuts = rail_slots(HG0, HG1, -62.6, hi)
    # Two rows of five slots per side (the common slotted accessory pattern, 26 x 5.8 mm), pockets 3 mm deep.
    for sx in (1, -1):
        for zc in (12.0, 1.0):
            for k in range(5):
                y0 = 194.0 + k * 35.0
                cuts.append(prism("ml", stadium(y0, y0 + 26.0, zc, 5.8, 4 if hi else 2), sx * 16.6, sx * 25.0, "x"))
        if hi:
            # One row on each lower angled face too, as on the reference: shallow (1.2 mm), so the
            # normal map carries them on the flat low (no triangles).
            for k in range(5):
                y0 = 194.0 + k * 35.0
                c = prism("mla", stadium(y0, y0 + 26.0, 0.0, 4.6, 4), -1.2, 4.0, "x")
                c.data.transform(Matrix.Translation(W(sx * 15.8, 0.0, -15.2)) @ Matrix.Rotation(math.radians(45.0 if sx > 0 else 135.0), 4, "Y")
                                 @ Matrix.Translation((0, 0, -M(Z_BORE))))
                cuts.append(c)
    # Front face: a counterbore round the barrel.
    cuts.append(cyl("cb", 13.0, HG1 - 4.0, HG1 + 1.0, S(hi, 24), "y", (0, 0)))
    boolean(o, cuts)
    shells = [o]
    for sx in (1, -1):         # clamp screws at the rear, under the side flats
        for y in (HG0 + 9.0, HG0 + 21.0):
            shells.append(cyl("screw", 2.6, sx * 19.3, sx * 20.4, S(hi, 12, 48), "x", (y, -8.0)))
    return shells


def part_barrel(hi):
    # Barrel and A2 "birdcage" flash hider turned as one profile (one shell, nothing coplanar inside
    # the part for the bake to confuse): five slots closed at the bottom, bore 6.6 mm, 12 mm deep.
    prof = [(HG1 - 3.0, 0), (HG1 - 3.0, 8.0), (383.0, 8.0), (384.2, 7.1), (402.8, 7.1),
            (404.0, 7.9), (FH0 - 1.8, 7.9), (FH0 - 1.8, 9.6), (FH0, 9.6), (FH0 + 8.0, 10.6),
            (MUZZLE - 0.8, 10.6), (MUZZLE, 10.0), (MUZZLE, 6.6), (MUZZLE - 12.0, 6.6), (MUZZLE - 12.0, 0)]
    barrel = lathe("Barrel", prof, S(hi, 24), "y", (0, 0))
    cuts = []
    for a in (90, 30, 150, -30, 210):          # 90 = top; the bottom (270) stays closed
        c = box("fhs", -1.7, 1.7, MUZZLE - 18.0, MUZZLE + 2.0, 5.0, 14.0)
        rot = math.radians(a - 90)
        c.rotation_euler = (0, -rot, 0)
        c.location = Vector(W(0, 0, 0)) - Matrix.Rotation(-rot, 3, "Y") @ Vector(W(0, 0, 0))
        cuts.append(c)
    boolean(barrel, cuts)
    return [barrel]


def part_rear_sight(hi):
    ay, az = REAR_AP
    base = prism("base", fillet([(-46.0, 25.5), (-12.0, 25.5), (-12.0, 37.0), (-17.0, 41.5), (-41.0, 41.5), (-46.0, 35.0)],
                                {2: 2, 3: 3, 4: 3, 5: 2}, 2), -11.6, 11.6, "x")
    knob = cyl("knob", 5.0, RIGHT * 16.2, RIGHT * 11.0, S(hi, 16), "x", (-21.0, 34.0))
    hinge = cyl("hinge", 3.2, -12.8, 12.8, S(hi, 12), "x", (ay, 43.0))
    plate = box("plate", -9.2, 9.2, ay - 3.0, ay + 3.0, 41.0, 47.5)
    tower = prism("tower", [(-5.5, 46.0), (5.5, 46.0), (5.5, az), (-5.5, az)], ay - 1.5, ay + 1.5, "y")
    ring = cyl("ring", 5.5, ay - 1.5, ay + 1.5, S(hi, 24), "y", (0.0, az))
    ears = [prism("ear", fillet([(ay - 2.5, 41.5), (ay + 2.5, 41.5), (ay + 2.5, 70.5), (ay + 0.5, 72.5), (ay - 2.5, 72.5)],
                                {2: 1, 3: 1}, 2), sx * 7.0, sx * 9.2, "x") for sx in (1, -1)]
    o = union("RearSight", [base, plate, tower, ring] + ears + [hinge, knob])
    boolean(o, [cyl("ap", 2.5, ay - 4.0, ay + 4.0, S(hi, 16, 48), "y", (0.0, az))])
    return [o]


def part_front_sight(hi):
    py, tip = FRONT_TIP
    base = prism("base", fillet([(320.0, 25.5), (356.0, 25.5), (356.0, 36.0), (350.0, 41.5), (326.0, 41.5), (320.0, 35.0)],
                                {2: 2, 3: 3, 4: 3, 5: 2}, 2), -11.6, 11.6, "x")
    hinge = cyl("hinge", 3.2, -12.8, 12.8, S(hi, 12), "x", (py + 5.5, 41.0))
    frame = box("frame", -8.75, 8.75, py - 4.0, py + 4.0, 41.5, 47.0)
    ears = [prism("ear", fillet([(py - 3.5, 41.5), (py + 3.5, 41.5), (py + 3.5, 66.0), (py + 0.5, 68.0), (py - 3.5, 68.0)],
                                {2: 1.5, 3: 1, 4: 0.5}, 2), sx * 6.25, sx * 8.75, "x") for sx in (1, -1)]
    drum = cyl("drum", 2.9, 46.0, 52.0, S(hi, 16), "z", (0.0, py))
    # Post: square, 1.8 mm at the tip widening to 3.0 at the drum.
    post = prism("post", [(-1.5, py - 1.25), (1.5, py - 1.25), (1.5, py + 1.25), (-1.5, py + 1.25)], 51.0, tip, "z")
    for v in post.data.vertices:
        if v.co.z > M(Z_BORE + tip - 0.5):
            v.co.x *= 0.9 / 1.5
    o = union("FrontSight", [base, frame, drum, post] + ears + [hinge])
    return [o]


def part_magazine(hi):
    # Curved 30-round magazine: front and rear edges as smooth fits of the traced edges.
    rear = [(27.7, -62.0), (27.7, -81.5), (34.8, -84.0), (38.0, -104.4), (41.0, -121.0), (45.9, -140.8), (49.8, -155.1),
            (53.0, -168.5), (56.5, -180.0)]
    front = [(101.3, -62.0), (101.3, -76.0), (103.6, -98.1), (106.8, -116.0), (110.8, -131.0), (114.5, -145.0),
             (116.8, -156.0), (117.9, -166.0), (117.9, -172.0)]

    def smooth_edge(pts, n):
        z = np.array([p[1] for p in pts])
        y = np.array([p[0] for p in pts])
        sel = z < -78
        c = np.polyfit(z[sel], y[sel], 2)
        zz = np.linspace(-80.0, pts[-1][1], n)
        return [(pts[0][0], -62.0), (pts[1][0], -76.0)] + [(float(np.polyval(c, v)), float(v)) for v in zz]
    nseg = 14 if hi else 8
    r_e = smooth_edge(rear, nseg)
    f_e = smooth_edge(front, nseg)
    body = prism("body", f_e[::-1] + r_e, -11.2, 11.2, "x")
    # Floorplate: proud all round, tilted with the body's bottom.
    bot = [(r_e[-1][0] - 1.0, r_e[-1][1] + 6.0), (f_e[-1][0] + 1.5, f_e[-1][1] + 6.0), (f_e[-1][0] + 2.6, f_e[-1][1] + 1.0),
           (f_e[-1][0] + 1.5, f_e[-1][1] - 2.6), (r_e[-1][0] - 1.5, r_e[-1][1] - 2.6), (r_e[-1][0] - 2.4, r_e[-1][1] + 1.5)]
    plate = prism("plate", fillet(bot, {2: 1.2, 3: 1.2, 4: 1.2, 5: 1.2}, 2), -12.4, 12.4, "x")
    o = union("Magazine", [body, plate])
    shells = [o]
    # Two stiffening ribs per side, following the curve (fractions of the panel width from the front).
    for at in (0.34, 0.64):
        ctr = []
        for k in range(nseg):
            fy, fz = f_e[2 + k]
            ry, rz = r_e[2 + k]
            ctr.append((fy + (ry - fy) * at, (fz + rz) / 2))
        for sx in (1, -1):
            pts = [(y + 3.0, z) for y, z in ctr] + [(y - 3.0, z) for y, z in reversed(ctr)]
            shells.append(prism("rib", pts, sx * 10.9, sx * 11.75, "x"))
    return shells


# ----------------------------------------------------------------------------- moving parts


def part_bolt_carrier(hi):
    c = lathe("BoltCarrier", [(-20.0, 0), (-20.0, 9.4), (80.0, 9.4), (82.0, 8.4), (82.0, 0)], S(hi, 16), "y", (0, 0))
    bolt = lathe("bolt", [(80.0, 0), (80.0, 6.5), (98.5, 6.5), (99.5, 5.8), (99.5, 0)], S(hi, 12), "y", (0, 0))
    o = union("BoltCarrier", [c, bolt])
    cuts = [box("flat", RIGHT * 12, RIGHT * 7.4, 28.0, 78.0, -12.0, 12.0)]       # the cut the port shows
    if hi:
        for k in range(9):                                                        # forward-assist serrations
            cuts.append(box("fas", RIGHT * 12, RIGHT * 8.6, -10.0 + 3.2 * k, -8.8 + 3.2 * k, -6.0, 6.0))
    boolean(o, cuts)
    cam = cyl("cam", 2.6, 6.0, 12.0, S(hi, 12, 40), "z", (0.0, 55.0))
    key = box("key", -4.0, 4.0, 28.0, 66.0, 7.0, 14.5)
    return [o, cam, key]


def part_charging_handle(hi):
    # T handle at the back of the upper, shaft in the channel; the latch is on the left wing.
    shaft = box("shaft", -6.0, 6.0, UR - 6.0, UR + 120.0, 20.0, RT - 0.4)
    tee = prism("tee", fillet([(-6.0, UR - 6.0), (6.0, UR - 6.0), (19.0, UR - 4.0), (20.0, UR + 2.6), (-20.0, UR + 2.6),
                               (-19.0, UR - 4.0)], {1: 2, 2: 2, 3: 1.5, 4: 1.5, 5: 2, 0: 2}, 2), 20.2, RT - 0.4, "z")
    latch = prism("latch", fillet([(12.0, UR - 4.8), (20.0, UR - 3.6), (24.5, UR + 2.0), (24.0, UR + 4.4), (12.0, UR + 4.4)],
                                  {1: 2, 2: 2, 3: 1}, 2), 20.6, RT - 1.2, "z")
    o = union("ChargingHandle", [shaft, tee, latch])
    if hi:
        # Three grip grooves across the latch wing, 2.2 mm wide: narrower ones (0.9 mm) baked into
        # black specks right under the eye.
        boolean(o, [box("gs", 15.4 + 3.4 * k, 17.6 + 3.4 * k, UR - 8, UR + 6, RT - 2.1, RT + 1) for k in range(3)])
    return [o]


def part_trigger(hi):
    blade = [(14.0, -36.0), (14.0, -26.0), (7.0, -26.0), (-2.0, -40.0), (-2.5, -52.0), (-0.5, -58.0), (2.8, -63.5),
             (5.0, -67.6), (7.0, -67.0), (6.5, -62.5), (5.6, -57.0), (5.2, -50.0), (6.0, -44.0)]
    blade = fillet(blade, {3: 2, 4: 3, 5: 3, 6: 3, 7: 1.2, 8: 1.0, 9: 3, 10: 3, 11: 3}, 3 if hi else 2)
    o = prism("Trigger", blade, -3.2, 3.2, "x")
    return [o]


def part_selector(hi):
    sy, sz = SEL
    hub = cyl("hub", 6.0, 12.4, 14.6, S(hi, 14), "x", SEL)
    arm = prism("arm", fillet([(sy, sz + 2.6), (sy + 17.0, sz + 3.2), (sy + 20.5, sz + 1.2), (sy + 20.5, sz - 1.2),
                               (sy + 17.0, sz - 3.2), (sy, sz - 2.6)], {1: 1.5, 2: 1.2, 3: 1.2, 4: 1.5}, 2), 14.2, 16.2, "x")
    o = union("Selector", [hub, arm])
    return [o]


def part_dust_cover(hi):
    y0, y1, z0, z1 = PORT_Y0 + 0.8, PORT_Y1 - 0.8, PORT_Z0 - 2.4, PORT_Z1 - 0.6
    plate = prism("plate", fillet([(y0, z0), (y1, z0), (y1, z1), (y0, z1)], {0: 1, 1: 1, 2: 2, 3: 2}, 2),
                  RIGHT * 14.4, RIGHT * 13.1, "x")
    rib = prism("rib", rrect(y0 + 8.0, y1 - 8.0, (z0 + z1) / 2 - 1.3, (z0 + z1) / 2 + 1.3, 1.3, 2), RIGHT * 14.9, RIGHT * 13.8, "x")
    latch = box("latch", RIGHT * 15.2, RIGHT * 13.6, (y0 + y1) / 2 - 5.0, (y0 + y1) / 2 + 5.0, z0 + 1.0, z0 + 5.5)
    hinge = cyl("hinge", 1.6, PORT_Y0 - 1.0, PORT_Y1 + 1.0, S(hi, 12, 40), "y", (RIGHT * 14.0, PORT_Z0 - 3.4))
    o = union("DustCover", [plate, rib, latch, hinge])
    return [o]


def part_bolt_catch(hi):
    o = prism("BoltCatch", fillet([(20.0, -11.5), (25.5, -11.5), (25.5, -16.5), (23.5, -29.5), (16.5, -29.5), (18.0, -18.0)],
                                  {1: 1.5, 2: 1.5, 3: 1.5, 4: 1.5}, 2), 14.0, 15.8, "x")
    return [o]


def part_mag_release(hi):
    o = cyl("MagRelease", 4.9, RIGHT * 15.6, RIGHT * 12.4, S(hi, 12), "x", MAG_REL)
    return [o]


# name, builder, finish, density class (linear texel density relative to the 50 px/cm class: 2 = hot,
# receiver, sights and the charging handle under the eye; below 1 for parts away from the eye, which
# pays for 50 px/cm on what the moving parts uncover), bevel mm (hi, lo),
# wear boost, how it moves (item 9): (kind, pivot mm (x, y, z from bore), axis (working), travel).
PARTS = [
    ("receiver_upper", part_upper, "anod", 2, (0.8, 0.7), 1.0, None),
    ("receiver_lower", part_lower, "anod", 2, (0.8, 0.7), 1.0, None),
    ("grip", part_grip, "polymer", 1, (6.0, 6.0), 0.9, None),
    ("stock", part_stock, "polymer", 1, (1.6, 1.2), 0.8, None),
    ("buffer_tube", part_buffer, "anod", 1, (0.6, 0.5), 1.0, None),
    ("handguard", part_handguard, "anod_dark", 1, (0.8, 0.7), 0.8, None),
    ("barrel", part_barrel, "blued", 0.85, (0.5, 0.4), 1.0, None),
    ("sight_rear", part_rear_sight, "anod", 2, (0.5, 0.4), 0.5, None),
    ("sight_front", part_front_sight, "anod", 2, (0.4, 0.3), 0.5, None),
    ("magazine", part_magazine, "mag", 1, (1.0, 0.8), 0.45,
     ("slide", (0.0, 65.0, -40.0), (0.0, 0.0, -1.0), 0.15)),
    ("bolt_carrier", part_bolt_carrier, "bare", 1, (0.5, 0.4), 1.2,
     ("slide", (0.0, 0.0, 0.0), (0.0, -1.0, 0.0), 0.082)),
    ("charging_handle", part_charging_handle, "anod", 2, (0.6, 0.5), 1.5,
     ("slide", (0.0, UR, 25.0), (0.0, -1.0, 0.0), 0.080)),
    ("trigger", part_trigger, "steel", 0.85, (0.4, 0.3), 1.5,
     ("rotate", (0.0, TRIG_PIN[0], TRIG_PIN[1]), (1.0, 0.0, 0.0), 12.0)),
    ("selector", part_selector, "steel", 0.85, (0.4, 0.3), 1.5,
     ("rotate", (14.0, SEL[0], SEL[1]), (1.0, 0.0, 0.0), 90.0)),
    ("dust_cover", part_dust_cover, "steel", 1, (0.4, 0.3), 1.3,
     ("rotate", (RIGHT * 14.0, PORT_Y0, PORT_Z0 - 3.4), (0.0, 1.0, 0.0), 110.0)),
    ("bolt_catch", part_bolt_catch, "steel", 0.85, (0.4, 0.3), 1.5,
     ("rotate", (15.0, 23.0, -14.0), (1.0, 0.0, 0.0), 8.0)),
    ("mag_release", part_mag_release, "steel", 0.85, (0.4, 0.3), 1.6,
     ("slide", (RIGHT * 14.0, MAG_REL[0], MAG_REL[1]), (1.0, 0.0, 0.0), 0.003)),
]
NODE = {"receiver_upper": NAME + "_LOD0"}
NODE.update({p[0]: "".join(w.capitalize() for w in p[0].split("_")) for p in PARTS if p[0] != "receiver_upper"})

# Which way each moving part goes for a positive travel, as a test point that must move that way.
MOTION_CHECK = {"trigger": ((0.0, 3.0, -66.0), (0.0, -1.0, 0.0)),        # the blade tip goes back
                "selector": ((14.5, SEL[0] + 20.0, SEL[1]), (0.0, 0.0, 1.0)),   # safe (forward) to semi (up)
                "dust_cover": ((RIGHT * 14.0, 60.0, 8.0), (RIGHT * 1.0, 0.0, 0.0)),   # swings out and down
                "bolt_catch": ((15.0, 22.0, -13.0), (0.0, 0.0, 1.0))}               # the top lifts


# Bevel segments (high, low) and angle limit where the defaults (3, 1; 30 degrees) do not fit: the
# grip's 6 mm rounds go only on the long edges between the sides and the strap (the outline's own
# turns are left to the smooth normals; a 6 mm bevel there folded over at the narrow tangs).
BEVEL_OPTS = {"grip": ((6, 2), 80.0)}


def build(hi):
    out = []
    for name, fn, finish, dens, bev, wear, motion in PARTS:
        shells = fn(hi)
        segs, angle = BEVEL_OPTS.get(name, ((3, 1), 30.0))
        for s in shells:
            clean(s)
            bevel(s, M(bev[0] if hi else bev[1]), segs[0] if hi else segs[1], harden=True, angle=angle, convex_only=not hi)
            if not hi:
                triangulate(s)
        o = join(shells, ("%s_high" if hi else "%s_low") % name)
        o["part"] = name
        out.append(o)
    return out


# ============================================================================= build geometry

log("building low poly")
LOWS = build(False)
log("building high poly")
HIGHS = build(True)

# Separate shells must not share a vertex position, or the quality gate's 0.01 mm weld (and Unity's
# vertex welding) would join them into non-manifold edges. Nudge a part that touches another.
keys = {}
for i, o in enumerate(LOWS):
    co = np.empty(len(o.data.vertices) * 3)
    o.data.vertices.foreach_get("co", co)
    for k in set(map(tuple, np.round(co.reshape(-1, 3) / 1e-5).astype(np.int64))):
        keys.setdefault(k, set()).add(i)
clash = sorted({max(s) for s in keys.values() if len(s) > 1})
for i in clash:
    for o in (LOWS[i], HIGHS[i]):
        o.data.transform(Matrix.Translation((M(0.03), 0, 0)))
    log("nudged %s by 0.03 mm (touched another part)" % LOWS[i]["part"])

total = 0
for o in LOWS:
    t = tris(o)
    total += t
    oe, nm = health(o)
    log("%-16s low %6d tris  high %7d  open %d nonmanifold %d" % (o["part"], t, tris(HIGHS[LOWS.index(o)]), oe, nm))
log("LOD0 triangles: %d" % total)

# ----------------------------------------------------------------------------- UVs


def edit(objs, fn):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.select_all(action="SELECT")
    fn()
    bpy.ops.object.mode_set(mode="OBJECT")


def uv_area_ratio(o):
    """Mean px/cm at SIZE: sqrt(UV area x SIZE^2 / surface cm^2)."""
    me = o.data
    uv = np.empty(len(me.loops) * 2)
    me.uv_layers.active.data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 3, 2)
    e1, e2 = uv[:, 1] - uv[:, 0], uv[:, 2] - uv[:, 0]
    a_uv = np.abs(e1[:, 0] * e2[:, 1] - e1[:, 1] * e2[:, 0]).sum() / 2
    ar = np.empty(len(me.polygons))
    me.polygons.foreach_get("area", ar)
    return math.sqrt(a_uv * SIZE * SIZE / (ar.sum() * 1e4)), ar.sum() * 1e4


for o in LOWS:
    o.data.uv_layers.new(name="UVMap")
for o in LOWS:
    edit([o], lambda: bpy.ops.uv.smart_project(angle_limit=math.radians(float(opt("--uv-angle", 66))), island_margin=0.0, area_weight=0.0,
                                               correct_aspect=True, scale_to_bounds=False))
edit(LOWS, lambda: bpy.ops.uv.average_islands_scale(scale_uv=False, shear=False))
DENS = {p[0]: p[3] for p in PARTS}
for o in LOWS:
    k = DENS[o["part"]]
    if k != 1:
        uv = o.data.uv_layers.active.data
        a = np.empty(len(uv) * 2)
        uv.foreach_get("uv", a)
        uv.foreach_set("uv", a * float(k))       # islands overlap until packed; only their size matters


def islands(o):
    """UV islands of a mesh: lists of face indices joined across edges whose UVs agree."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    uvl = bm.loops.layers.uv.active
    parent = list(range(len(bm.faces)))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    for e in bm.edges:
        if len(e.link_faces) != 2:
            continue
        f0, f1 = e.link_faces
        uv = []
        for f in (f0, f1):
            d = {}
            for lp in f.loops:
                if lp.vert in e.verts:
                    d[lp.vert.index] = tuple(round(c, 6) for c in lp[uvl].uv)
            uv.append(d)
        if uv[0] == uv[1]:
            parent[find(f0.index)] = find(f1.index)
    groups = {}
    for f in bm.faces:
        groups.setdefault(find(f.index), []).append(f.index)
    bm.free()
    return list(groups.values())


# Faces nobody can see (inside the magazine well, the buffer tube inside the stock, the upper's floor on
# the lower, the carrier's far side) get a quarter of the linear density: rays from each face over its
# hemisphere, against every part except the dust cover (it opens, and the carrier then shows). The
# test runs over the moving parts' travel (rig "parts"), not only the rest pose: with the magazine
# out (reload) and with the carrier and charging handle back (cycling), so what backlog item 9 shows
# (the magazine's body and lips, the carrier through the port, the handle's shaft, the well) keeps
# 50 px/cm. A face seen only in a moved state gets that 50 px/cm class even on a receiver part.
MOTION_STATES = [{}, {"magazine": 1.0}, {"bolt_carrier": 1.0, "charging_handle": 1.0}]


def state_offsets(state):
    out = {}
    for name, fn, finish, dens, bev, wear, motion in PARTS:
        if name in state and motion and motion[0] == "slide":
            out[name] = Vector(motion[2]) * motion[3] * state[name]
    return out


def hidden_faces():
    n = 48
    g = math.pi * (3 - math.sqrt(5))
    dirs = [Vector((math.cos(g * i) * math.sqrt(1 - (1 - 2 * (i + 0.5) / n) ** 2),
                    math.sin(g * i) * math.sqrt(1 - (1 - 2 * (i + 0.5) / n) ** 2), 1 - 2 * (i + 0.5) / n)) for i in range(n)]
    seen = {o.name: [] for o in LOWS}
    for state in MOTION_STATES:
        off = state_offsets(state)
        occ = [o for o in LOWS if o["part"] != "dust_cover"]
        verts, polys = [], []
        for o in occ:
            base = len(verts)
            d = off.get(o["part"], Vector())
            verts += [v.co + d for v in o.data.vertices]
            polys += [[base + i for i in p.vertices] for p in o.data.polygons]
        tree = BVHTree.FromPolygons(verts, polys)
        for o in LOWS:
            d = off.get(o["part"], Vector())
            vis = np.zeros(len(o.data.polygons), dtype=bool)
            for p in o.data.polygons:
                c, nn = p.center + d, p.normal
                for dd in dirs:
                    if dd.dot(nn) < 0.05:
                        continue
                    if tree.ray_cast(c + nn * 2e-4 + dd * 1e-4, dd, 3.0)[0] is None:
                        vis[p.index] = True
                        break
            seen[o.name].append(vis)
    # (hidden at rest, hidden in every state)
    return {k: (~v[0], ~np.any(v, axis=0)) for k, v in seen.items()}


HIDDEN_SCALE = 0.25
REVEALED_STATIC = 0.35
MOVES = {p[0]: p[6] is not None for p in PARTS}
HID_ALL = hidden_faces()
HID = {k: v[0] for k, v in HID_ALL.items()}
for o in LOWS:
    hid_rest, hid_all = HID_ALL[o.name]
    ar = np.empty(len(o.data.polygons))
    o.data.polygons.foreach_get("area", ar)
    uv = o.data.uv_layers.active.data
    a = np.empty(len(uv) * 2)
    uv.foreach_get("uv", a)
    a = a.reshape(-1, 2)
    loop_start = np.empty(len(o.data.polygons), dtype=np.int64)
    o.data.polygons.foreach_get("loop_start", loop_start)
    shrunk, revealed, under = 0.0, 0.0, 0.0
    nz = np.empty(len(o.data.polygons) * 3)
    o.data.polygons.foreach_get("normal", nz)
    nz = nz.reshape(-1, 3)[:, 2]
    for isl in islands(o):
        isl = np.array(isl)
        if ar[isl][hid_all[isl]].sum() >= 0.9 * ar[isl].sum():
            k = HIDDEN_SCALE
            shrunk += ar[isl].sum()
        elif ar[isl][hid_rest[isl]].sum() >= 0.9 * ar[isl].sum() and DENS[o["part"]] > 1:
            # a moving part's faces that its own travel shows: 50 px/cm; a receiver's faces that only
            # a moved part uncovers (the magazine well, seen into during a reload): about 35.
            k = 1.0 / DENS[o["part"]] if MOVES[o["part"]] else REVEALED_STATIC
            revealed += ar[isl].sum()
        elif DENS[o["part"]] > 1 and not MOVES[o["part"]] and float((nz[isl] * ar[isl]).sum() / ar[isl].sum()) < -0.4:
            # a receiver or sight face turned down (the well's flared lip, the guard's underside): the
            # view model never shows it from below, so it is in the 50 px/cm class
            k = 1.0 / DENS[o["part"]]
            under += ar[isl].sum()
        else:
            continue
        lo = np.concatenate([np.arange(loop_start[f], loop_start[f] + 3) for f in isl])
        c = a[lo].mean(axis=0)
        a[lo] = c + (a[lo] - c) * k
    uv.foreach_set("uv", a.ravel())
    o["hidden_cm2"] = shrunk * 1e4
    log("%-16s hidden %.1f%%, seen only in motion %.1f%%, underside %.1f%% of %.1f cm2"
        % (o["part"], 100 * shrunk / ar.sum(), 100 * revealed / ar.sum(), 100 * under / ar.sum(), ar.sum() * 1e4))
edit(LOWS, lambda: bpy.ops.uv.pack_islands(rotate=True, rotate_method="ANY", scale=True, merge_overlap=False,
                                           margin_method="FRACTION", margin=float(opt("--uv-margin", 0.0007)), shape_method="CONCAVE"))
for o in LOWS:
    me = o.data
    uv = np.empty(len(me.loops) * 2)
    me.uv_layers.active.data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 3, 2)
    e1, e2 = uv[:, 1] - uv[:, 0], uv[:, 2] - uv[:, 0]
    a_uv = np.abs(e1[:, 0] * e2[:, 1] - e1[:, 1] * e2[:, 0]) / 2
    ar = np.empty(len(me.polygons))
    me.polygons.foreach_get("area", ar)
    dens = np.sqrt(a_uv * SIZE * SIZE / np.maximum(ar * 1e4, 1e-12))
    vis = ~HID[o.name]
    o["px_cm"] = float(np.median(dens[vis])) if vis.any() else 0.0
    o["uv_area"] = float(a_uv.sum())
    o["dens_all"], o["area_all"] = dens, ar
    log("%-16s %7.1f cm2  %6.1f px/cm visible median at %d, %d islands" % (o["part"], ar.sum() * 1e4, o["px_cm"], SIZE,
                                                                       len(islands(o))))
log("atlas used: %.1f%%" % (100 * sum(o["uv_area"] for o in LOWS)))
HOT_WORDS = ("sight", "receiver", "body", "slide")          # quality_gate.json texel_density.hot_regions


def class_median(hot):
    d, w = [], []
    for o in LOWS:
        if any(h in o["part"] for h in HOT_WORDS) != hot:
            continue
        d.append(o["dens_all"])
        w.append(o["area_all"])
    d, w = np.concatenate(d), np.concatenate(w)
    k = np.argsort(d)
    c = np.cumsum(w[k])
    return float(d[k][np.searchsorted(c, c[-1] / 2)])


log("texel density (the gate's area-weighted median, hidden faces included): hot %.1f px/cm, other %.1f px/cm"
    % (class_median(True), class_median(False)))

# ----------------------------------------------------------------------------- pivots: each part's origin on its pivot


def to_unity(v):
    return [round(-v[0], 5) + 0.0, round(v[2], 5) + 0.0, round(v[1], 5) + 0.0]     # + 0.0: no "-0.0" in the rig


def set_origin(o, p):
    o.data.transform(Matrix.Translation(-Vector(p)))
    o.location = Vector(p)


def rot(axis, deg):
    return np.array(Matrix.Rotation(math.radians(deg), 3, Vector(axis)))


RIG_PARTS = []
for o, h in zip(LOWS, HIGHS):
    name = o["part"]
    spec = next(p for p in PARTS if p[0] == name)
    entry = {"name": name, "node": NODE[name], "finish": spec[2]}
    motion = spec[6]
    if motion:
        kind, piv, axis, travel = motion
        pw = Vector(W(*piv))
        if kind == "rotate" and name in MOTION_CHECK:
            tp, want = MOTION_CHECK[name]
            q = np.array(W(*tp)) - np.array(pw)
            moved = rot(axis, travel) @ q - q
            if float(moved @ np.array(want)) < 0:
                axis = tuple(-a for a in axis)
        # Unity: positions and axes map as (-x, z, y).
        ua = [-axis[0], axis[2], axis[1]]
        entry.update({"pivot": to_unity(pw), "move": kind, "axis": [round(a, 4) + 0.0 for a in ua],
                      "travel": travel if kind == "rotate" else round(travel, 4)})
        # (-x, z, y) is a proper rotation of the frame, so Quaternion.AngleAxis(travel, axis) on the
        # Unity numbers turns the part the same way the working frame does.
        entry["units"] = "degrees" if kind == "rotate" else "metres"
        set_origin(o, pw)
    RIG_PARTS.append(entry)

# ----------------------------------------------------------------------------- quick review renders (geo)


def clay_render(objs, path_prefix, views=None):
    """Grey clay in Cycles (no GPU here), a key light and a soft world: shape and shading only."""
    os.makedirs(GEO_DIR, exist_ok=True)
    sc = scene
    clay = bpy.data.materials.get("clay") or bpy.data.materials.new("clay")
    clay.use_nodes = True
    bs = clay.node_tree.nodes["Principled BSDF"]
    bs.inputs["Base Color"].default_value = (0.18, 0.18, 0.19, 1)
    bs.inputs["Roughness"].default_value = 0.45
    bpy.context.view_layer.material_override = clay
    world = bpy.data.worlds.get("clayw") or bpy.data.worlds.new("clayw")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.5, 0.5, 0.52, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.6
    sc.world = world
    ld = bpy.data.lights.new("key", "AREA")
    ld.energy, ld.size = 60.0, 1.0
    key = bpy.data.objects.new("key", ld)
    COLL.objects.link(key)
    key.location = (-0.8, -0.4, 1.0)
    key.rotation_euler = (Vector((0, 0.1, 0)) - key.location).to_track_quat("-Z", "Y").to_euler()
    sc.cycles.samples = 12
    sc.cycles.use_denoising = True
    sc.render.resolution_x, sc.render.resolution_y = 1600, 900
    sc.render.image_settings.file_format = "JPEG"
    cd = bpy.data.cameras.new("cam")
    cd.lens = 55
    cam = bpy.data.objects.new("cam", cd)
    COLL.objects.link(cam)
    sc.camera = cam
    views = views or {"right": ((-1.6, 0.115, -0.03), (0, 0.115, -0.03)), "left": ((1.6, 0.115, -0.03), (0, 0.115, -0.03)),
                      "rear_top": ((-0.30, -0.55, 0.32), (0, 0.02, 0.04)), "eye": ((-0.10, -0.38, 0.17), (0, -0.02, 0.06)),
                      "front": ((-0.55, 0.75, 0.25), (0, 0.25, 0.03))}
    for v, (loc, tgt) in views.items():
        cam.location = loc
        cam.rotation_euler = (Vector(tgt) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
        sc.render.filepath = path_prefix + v + ".jpg"
        bpy.ops.render.render(write_still=True)
    bpy.data.objects.remove(cam)
    bpy.data.objects.remove(key)
    bpy.context.view_layer.material_override = None
    sc.cycles.samples = SAMPLES


if STAGE == "geo":
    os.makedirs(GEO_DIR, exist_ok=True)
    if "--save-blend" in args:
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(GEO_DIR, "geo.blend"))
    if not RENDER:
        sys.exit(0)
    for h in HIGHS:
        h.hide_render = True
    clay_render(LOWS, os.path.join(GEO_DIR, "low_"))
    for h in HIGHS:
        h.hide_render = False
    for o in LOWS:
        o.hide_render = True
    clay_render(HIGHS, os.path.join(GEO_DIR, "high_"))
    json.dump(RIG_PARTS, open(os.path.join(GEO_DIR, "parts.json"), "w"), indent=1)
    log("geo done")
    sys.exit(0)

# ============================================================================= materials (procedural, baked)

os.makedirs(OUT_DIR, exist_ok=True)
os.makedirs(REVIEW_DIR, exist_ok=True)


def make_material(cat):
    """weapon_from_mesh.make_material's finish model on a modelled high poly: the edge mask comes from
    Cycles' Bevel node (where a 1.5 mm rounded normal departs from the true one) instead of mesh
    curvature, convex and concave told apart by occlusion. Wear only on convex edges, more on the
    parts the hands reach (object property "wear"); grime and dust in recesses and on tops."""
    base, rough, bare, wear_max, finish_metal = PALETTE[cat]
    m = bpy.data.materials.new("%s_%s" % (NAME, cat))
    m.use_nodes = True
    nt = m.node_tree
    n, l = nt.nodes, nt.links
    n.clear()
    out = n.new("ShaderNodeOutputMaterial")
    bsdf = n.new("ShaderNodeBsdfPrincipled")
    emit = n.new("ShaderNodeEmission")
    emit.name = "BAKE_EMIT"
    emit_col = n.new("ShaderNodeEmission")
    emit_col.name = "BAKE_COLOR"
    tex = n.new("ShaderNodeTexCoord")
    geo = n.new("ShaderNodeNewGeometry")

    def noise(scale, detail=2.0, roughness=0.5, vector=None):
        t = n.new("ShaderNodeTexNoise")
        t.inputs["Scale"].default_value = scale
        t.inputs["Detail"].default_value = detail
        t.inputs["Roughness"].default_value = roughness
        l.new(vector or tex.outputs["Object"], t.inputs["Vector"])
        return t.outputs["Fac"]

    def ramp(value, lo, hi, to_lo=0.0, to_hi=1.0):
        r = n.new("ShaderNodeMapRange")
        r.interpolation_type = "SMOOTHSTEP" if lo < hi else "LINEAR"
        r.inputs["From Min"].default_value = lo
        r.inputs["From Max"].default_value = hi
        r.inputs["To Min"].default_value = to_lo
        r.inputs["To Max"].default_value = to_hi
        l.new(value, r.inputs["Value"])
        return r.outputs["Result"]

    def math2(op, a, b, clamp=False):
        x = n.new("ShaderNodeMath")
        x.operation = op
        x.use_clamp = clamp
        for sock, v in ((x.inputs[0], a), (x.inputs[1], b)):
            if isinstance(v, (int, float)):
                sock.default_value = v
            else:
                l.new(v, sock)
        return x.outputs[0]

    def mix_colour(fac, a, b, blend="MIX"):
        x = n.new("ShaderNodeMix")
        x.data_type = "RGBA"
        x.blend_type = blend
        for sock, v in ((x.inputs["Factor"], fac), (x.inputs[6], a), (x.inputs[7], b)):
            if isinstance(v, (int, float)):
                sock.default_value = v
            elif isinstance(v, tuple):
                sock.default_value = (*v, 1)
            else:
                l.new(v, sock)
        return x.outputs[2]

    def mix_value(fac, a, b):
        x = n.new("ShaderNodeMix")
        x.data_type = "FLOAT"
        for sock, v in ((x.inputs["Factor"], fac), (x.inputs[2], a), (x.inputs[3], b)):
            if isinstance(v, (int, float)):
                sock.default_value = v
            else:
                l.new(v, sock)
        return x.outputs[0]

    boost = n.new("ShaderNodeAttribute")
    boost.attribute_type = "OBJECT"
    boost.attribute_name = "wear"
    bev = n.new("ShaderNodeBevel")
    bev.inputs["Radius"].default_value = 0.0009           # half the old 1.5 mm: a thin line read as an outline
    bev.samples = 8
    dot = n.new("ShaderNodeVectorMath")
    dot.operation = "DOT_PRODUCT"
    l.new(bev.outputs["Normal"], dot.inputs[0])
    l.new(geo.outputs["Normal"], dot.inputs[1])
    edge = ramp(dot.outputs["Value"], 0.995, 0.90)            # 0 on flats, 1 on an edge's crest
    ao = n.new("ShaderNodeAmbientOcclusion")
    ao.inputs["Distance"].default_value = 0.006
    ao.samples = 8
    ao_far = n.new("ShaderNodeAmbientOcclusion")
    ao_far.inputs["Distance"].default_value = 0.02
    ao_far.samples = 8
    convex = math2("MULTIPLY", edge, ramp(ao.outputs["AO"], 0.80, 0.95))
    concave = math2("MULTIPLY", edge, ramp(ao.outputs["AO"], 0.90, 0.70))

    # Wear is patchy at the scale of a hand: large noise leaves most edges coated, and the parts the
    # hands and the magazine rub (object property "wear") lift it.
    gate = math2("MULTIPLY", ramp(noise(1.6, 2.0), 0.50, 0.66), ramp(noise(5.0, 2.0), 0.38, 0.60))
    amount = math2("MULTIPLY", math2("MULTIPLY", gate, boost.outputs["Fac"]), 1.0, clamp=True)
    line = math2("MULTIPLY", convex, ramp(noise(90.0, 6.0, 0.6), 0.42, 0.60))
    rub = math2("MULTIPLY", ramp(convex, 0.05, 0.6), ramp(noise(26.0, 5.0, 0.6), 0.35, 0.70))
    mp = n.new("ShaderNodeMapping")
    mp.inputs["Scale"].default_value = (520.0, 38.0, 520.0)
    mp.inputs["Rotation"].default_value = (0.35, 0.15, 0.6)
    l.new(tex.outputs["Object"], mp.inputs["Vector"])
    scratch = ramp(noise(1.0, 2.0, 0.5, mp.outputs["Vector"]), 0.78, 0.81, 0.0, 0.25)

    wear_line = math2("MULTIPLY", line, amount, clamp=True)
    wear_rub = math2("MULTIPLY", rub, amount, clamp=True)
    wear_metal = math2("MULTIPLY", math2("MAXIMUM", wear_line, math2("MULTIPLY", scratch, amount)),
                       wear_max * (1.0 if cat in METAL_BARE else EDGE_WEAR) * 0.8, clamp=True)

    cavity = math2("MAXIMUM", ramp(ao_far.outputs["AO"], 0.9, 0.45), concave)
    nsep = n.new("ShaderNodeSeparateXYZ")
    l.new(geo.outputs["Normal"], nsep.inputs[0])
    up = ramp(nsep.outputs["Z"], 0.15, 0.9, 0.2, 1.0)
    # Dust settles in the recesses; on open tops only a thin, sparse film (blotches on a machined
    # top read as clay near the camera).
    dust = math2("MULTIPLY", math2("MAXIMUM", math2("MULTIPLY", cavity, 0.9),
                                   math2("MULTIPLY", ramp(noise(34.0, 9.0, 0.6), 0.56, 0.78), math2("MULTIPLY", up, 0.45))),
                 1.0, clamp=True)

    mottle = noise(4.0, 3.0)
    col = n.new("ShaderNodeVectorMath")
    col.operation = "SCALE"
    col.inputs[0].default_value = base
    l.new(ramp(mottle, 0.3, 0.7, 0.88, 1.10), col.inputs["Scale"])
    c = mix_colour(math2("MULTIPLY", cavity, 0.55), col.outputs["Vector"], (0.5, 0.49, 0.47), "MULTIPLY")
    c = mix_colour(math2("MULTIPLY", dust, 0.20), c, (0.105, 0.10, 0.09))
    # Roughness varies finely (handling, machining) more than in broad patches.
    # Anodised aluminium shows more of it (handling marks, the anodising's own sheen) than phosphate
    # or polymer: without it, anodised, phosphate and polymer read as one grey near the camera.
    va = 1.6 if cat.startswith("anod") else 1.0
    rough_v = math2("ADD", rough, ramp(noise(18.0, 8.0, 0.65), 0.0, 1.0, -0.07 * va, 0.05 * va), clamp=True)
    rough_v = math2("ADD", rough_v, ramp(noise(140.0, 4.0, 0.6), 0.2, 0.8, -0.03 * va, 0.03 * va), clamp=True)
    rough_v = math2("ADD", rough_v, ramp(mottle, 0.0, 1.0, -0.04, 0.04), clamp=True)
    rough_v = math2("SUBTRACT", rough_v, math2("MULTIPLY", wear_rub, 0.16), clamp=True)
    rough_v = math2("ADD", rough_v, math2("MULTIPLY", dust, 0.16), clamp=True)

    if bare is not None:
        c = mix_colour(math2("MULTIPLY", wear_rub, 0.35 * (1.0 if cat in METAL_BARE else EDGE_WEAR)), c,
                       tuple(0.5 * (a + b) for a, b in zip(base, bare)))
        c = mix_colour(wear_metal, c, bare)
        if cat in METAL_BARE:
            metal = None
        else:
            metal = math2("MAXIMUM", ramp(wear_metal, 0.45 * EDGE_WEAR, 0.9 * EDGE_WEAR), finish_metal)
            metal = math2("MULTIPLY", metal, math2("SUBTRACT", 1.0, math2("MULTIPLY", dust, 0.10)), clamp=True)
        rough_v = mix_value(wear_metal, rough_v, 0.40)
    else:
        # Polymer burnishes on its edges instead; its moulded texture is in the roughness only (a
        # stipple in the normal map reads as lumps at 6 mm, the gate's window; the shader's
        # micro-detail normal carries the fine grain on the high tier).
        c = mix_colour(math2("MULTIPLY", wear_line, 0.3), c, tuple(min(1.0, v * 2.6 + 0.01) for v in base))
        metal = None
        if cat.startswith("polymer"):
            st = n.new("ShaderNodeTexVoronoi")
            st.inputs["Scale"].default_value = 900.0
            l.new(tex.outputs["Object"], st.inputs["Vector"])
            rough_v = math2("ADD", rough_v, ramp(st.outputs["Distance"], 0.0, 0.6, -0.04, 0.04), clamp=True)
    if metal is None:
        mv = n.new("ShaderNodeValue")
        mv.outputs[0].default_value = finish_metal
        metal = mv.outputs[0]
    l.new(c, bsdf.inputs["Base Color"])
    l.new(metal, bsdf.inputs["Metallic"])
    l.new(rough_v, bsdf.inputs["Roughness"])
    l.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    l.new(metal, emit.inputs["Color"])
    l.new(c, emit_col.inputs["Color"])
    return m


FINISH = {p[0]: p[2] for p in PARTS}
WEARB = {p[0]: p[5] for p in PARTS}
MATS = {cat: make_material(cat) for cat in sorted(set(FINISH.values()))}
for h in HIGHS:
    h.data.materials.clear()
    h.data.materials.append(MATS[FINISH[h["part"]]])
    h["wear"] = WEARB[h["part"]]

# ============================================================================= bake


def dup_joined(objs, name, offsets=None):
    copies = []
    for i, o in enumerate(objs):
        d = o.copy()
        d.data = o.data.copy()
        d.hide_render = False
        COLL.objects.link(d)
        if offsets is not None:
            d.location = d.location + offsets[i]
        copies.append(d)
    bpy.ops.object.select_all(action="DESELECT")
    for d in copies:
        d.select_set(True)
    bpy.context.view_layer.objects.active = copies[0]
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    bpy.ops.object.join()
    j = bpy.context.view_layer.objects.active
    j.name = name
    return j


def new_image(name, color_space, fill=(0, 0, 0, 1)):
    img = bpy.data.images.new(name, SIZE, SIZE, alpha=False, float_buffer=False)
    img.generated_color = fill
    img.colorspace_settings.name = color_space
    return img


bake_mat = bpy.data.materials.new("bake_target")
bake_mat.use_nodes = True
bake_node = bake_mat.node_tree.nodes.new("ShaderNodeTexImage")
bake_mat.node_tree.nodes.active = bake_node


def set_target(obj, img):
    bake_node.image = img
    obj.data.materials.clear()
    obj.data.materials.append(bake_mat)


def output_emission(node):
    for mat in MATS.values():
        nt = mat.node_tree
        out = next(x for x in nt.nodes if x.type == "OUTPUT_MATERIAL")
        srcn = nt.nodes[node].outputs[0] if node else next(x for x in nt.nodes if x.type == "BSDF_PRINCIPLED").outputs[0]
        nt.links.new(srcn, out.inputs["Surface"])


bake = scene.render.bake
bake.margin = 6
bake.margin_type = "EXTEND"
bake.use_clear = True

img_color = new_image(NAME + "_BaseColor", "sRGB")
img_rough = new_image(NAME + "_Rough", "Non-Color", (0.7, 0.7, 0.7, 1))
img_metal = new_image(NAME + "_Metal", "Non-Color")
img_ao = new_image(NAME + "_AO", "Non-Color", (1, 1, 1, 1))
img_normal = new_image(NAME + "_Normal", "Non-Color", (0.5, 0.5, 1, 1))

# Occlusion on the assembled low (contact shadow between parts, the port, the pockets).
assembled = dup_joined(LOWS, "bake_assembled")
set_target(assembled, img_ao)
scene.world = bpy.data.worlds.new("bake_world")
scene.world.light_settings.distance = 0.025
bpy.ops.object.select_all(action="DESELECT")
assembled.select_set(True)
bpy.context.view_layer.objects.active = assembled
for o in LOWS + HIGHS:
    o.hide_render = True
bake.use_selected_to_active = False
scene.cycles.samples = 64
log("baking occlusion")
bpy.ops.object.bake(type="AO")
bpy.data.objects.remove(assembled, do_unlink=True)

# Everything else from the high poly, exploded: each pair 0.6 m from the next, so a ray only meets
# its own part.
offs = [Vector((0.6 * (i + 1), 0, 0)) for i in range(len(LOWS))]
exploded = dup_joined(LOWS, "bake_low", offs)
for h, d in zip(HIGHS, offs):
    h.location = h.location + d
    h.hide_render = False
set_target(exploded, img_normal)


def run_bake(kind, img, samples, pass_filter=None):
    set_target(exploded, img)
    bpy.ops.object.select_all(action="DESELECT")
    for h in HIGHS:
        h.select_set(True)
    exploded.select_set(True)
    bpy.context.view_layer.objects.active = exploded
    bake.use_selected_to_active = True
    bake.cage_extrusion = M(0.6)
    bake.max_ray_distance = M(12.0)
    scene.cycles.samples = samples
    kw = {"type": kind}
    if pass_filter:
        kw["pass_filter"] = pass_filter
    log("baking", kind, img.name)
    bpy.ops.object.bake(**kw)


run_bake("NORMAL", img_normal, 4)
run_bake("ROUGHNESS", img_rough, SAMPLES)
output_emission("BAKE_COLOR")
run_bake("EMIT", img_color, SAMPLES)
output_emission("BAKE_EMIT")
run_bake("EMIT", img_metal, SAMPLES)
output_emission(None)
bpy.data.objects.remove(exploded, do_unlink=True)
for h, d in zip(HIGHS, offs):
    h.location = h.location - d


def pixels(img):
    a = np.empty(SIZE * SIZE * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(SIZE, SIZE, 4)


def save(img, path):
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()


# Bake health, as the gate counts it: surface whose encoded normal blue is under 0.63.
nz = pixels(img_normal)[:, :, 2]
bad_a, all_a = 0.0, 0.0
for o in LOWS:
    me = o.data
    uvd = np.empty(len(me.loops) * 2)
    me.uv_layers.active.data.foreach_get("uv", uvd)
    fuv = uvd.reshape(-1, 3, 2).mean(axis=1)
    ar = np.empty(len(me.polygons))
    me.polygons.foreach_get("area", ar)
    b = nz[np.clip((fuv[:, 1] * SIZE).astype(int), 0, SIZE - 1), np.clip((fuv[:, 0] * SIZE).astype(int), 0, SIZE - 1)] < 0.63
    bad_a += float((ar * b).sum())
    all_a += float(ar.sum())
    if b.any():
        log("  bake: %-16s %.2f%% of its surface bad" % (o["part"], 100 * float((ar * b).sum() / ar.sum())))
log("bake health by surface area: %.2f%% bad" % (100 * bad_a / all_a))

save(img_color, os.path.join(OUT_DIR, NAME + "_BaseColor.png"))
save(img_normal, os.path.join(OUT_DIR, NAME + "_Normal.png"))
ms = np.zeros((SIZE, SIZE, 4), dtype=np.float32)       # R metallic, G occlusion, B metallic, A smoothness
mt = pixels(img_metal)[..., 0]
ms[..., 0] = mt
ms[..., 1] = pixels(img_ao)[..., 0]
ms[..., 2] = mt
ms[..., 3] = 1.0 - pixels(img_rough)[..., 0]
img_ms = bpy.data.images.new(NAME + "_MetallicSmoothness", SIZE, SIZE, alpha=True)
img_ms.colorspace_settings.name = "Non-Color"
img_ms.pixels.foreach_set(ms.ravel())
save(img_ms, os.path.join(OUT_DIR, NAME + "_MetallicSmoothness.png"))
stale = os.path.join(OUT_DIR, NAME + "_Occlusion.png")
if os.path.isfile(stale):
    os.remove(stale)                    # occlusion now lives in the MetallicSmoothness green channel
log("maps saved; metallic > 0.5 on %.3f%% of the texels" % (100 * float((mt > 0.5).mean())))

# ============================================================================= final material, LODs, export

final = bpy.data.materials.new(NAME)
final.use_nodes = True
fnt = final.node_tree
fb = fnt.nodes["Principled BSDF"]


def tex_node(img):
    t = fnt.nodes.new("ShaderNodeTexImage")
    t.image = img
    return t


fnt.links.new(tex_node(img_color).outputs[0], fb.inputs["Base Color"])
fnt.links.new(tex_node(img_metal).outputs[0], fb.inputs["Metallic"])
fnt.links.new(tex_node(img_rough).outputs[0], fb.inputs["Roughness"])
nmap = fnt.nodes.new("ShaderNodeNormalMap")
fnt.links.new(tex_node(img_normal).outputs[0], nmap.inputs["Color"])
fnt.links.new(nmap.outputs[0], fb.inputs["Normal"])
for h in HIGHS:
    bpy.data.objects.remove(h, do_unlink=True)
for o in LOWS:
    o.data.materials.clear()
    o.data.materials.append(final)

root = next(o for o in LOWS if o["part"] == "receiver_upper")
for o in LOWS:
    o.name = NODE[o["part"]]
    o.data.name = o.name
for o in LOWS:
    if o is not root:
        o.parent = root
        o.matrix_parent_inverse = Matrix.Identity(4)

lods = []
for i, r in ((1, 0.5), (2, 0.22)):
    d = dup_joined(LOWS, "%s_LOD%d" % (NAME, i))
    d.parent = None
    dm = d.modifiers.new("dec", "DECIMATE")
    dm.ratio = r
    dm.use_collapse_triangulate = True
    apply_mods(d)
    d.data.name = d.name
    lods.append(d)
    log("%s triangles: %d" % (d.name, tris(d)))
lod0_tris = sum(tris(o) for o in LOWS)
log("LOD0 triangles (all parts): %d" % lod0_tris)
assert lod0_tris <= 15000, "LOD0 over the 15k triangle budget"


def mirror_y(objs):
    """Negate y (DECISIONS 43) keeping the custom normals: Mesh.transform with a negative scale does not
    carry them (measured up to 28 degrees off), so they are read before and written back mirrored."""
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
        if o.parent is not None or o.location.length > 0:
            o.location = (o.location.x, -o.location.y, o.location.z)


export_objs = LOWS + lods
mirror_y(export_objs)
bpy.ops.object.select_all(action="DESELECT")
for o in export_objs:
    o.select_set(True)
bpy.ops.export_scene.fbx(
    filepath=os.path.join(OUT_DIR, NAME + ".fbx"),
    use_selection=True,
    apply_scale_options="FBX_SCALE_UNITS",
    axis_forward="-Z",
    axis_up="Y",
    bake_space_transform=True,
    object_types={"MESH"},
    mesh_smooth_type="OFF",
    use_tspace=True,
    path_mode="STRIP",
    embed_textures=False,
)
mirror_y(export_objs)

# ----------------------------------------------------------------------------- rig file


def unity_pt(y, z, x=0.0):
    return [round(-M(x), 4) + 0.0, round(M(z + Z_BORE), 4) + 0.0, round(M(y), 4) + 0.0]


def unity_rot(euler):
    ex, ey, ez = (math.radians(v) for v in euler)
    rx = np.array([[1, 0, 0], [0, math.cos(ex), -math.sin(ex)], [0, math.sin(ex), math.cos(ex)]])
    ry = np.array([[math.cos(ey), 0, math.sin(ey)], [0, 1, 0], [-math.sin(ey), 0, math.cos(ey)]])
    rz = np.array([[math.cos(ez), -math.sin(ez), 0], [math.sin(ez), math.cos(ez), 0], [0, 0, 1]])
    return ry @ rx @ rz


allco = np.concatenate([np.array([o.matrix_world @ v.co for v in o.data.vertices]) for o in LOWS])
mn, mx = allco.min(0), allco.max(0)
# The hip pose from the config's hip_screen / hip_rot (or the long-gun target), solved as for every
# other weapon (fp_camera.hip_for); weapon_from_mesh --stage rig rewrites it without a rebuild.
with open(os.path.join(ROOT, "tools", "art", "weapons", NAME + ".json")) as _f:
    HIP, HIP_ROT = fp_camera.hip_for(json.load(_f))
rear, front = np.array(unity_pt(*REAR_AP)), np.array(unity_pt(*FRONT_TIP))
pitch = round(math.degrees(math.atan2(FRONT_TIP[1] - REAR_AP[1], FRONT_TIP[0] - REAR_AP[0])), 3)
AIM_ROT = [pitch, 0.0, 0.0]
aim = np.array([0.0, 0.0, 0.26]) - unity_rot(AIM_ROT) @ rear
port_c = ((PORT_Y0 + PORT_Y1) / 2, (PORT_Z0 + PORT_Z1) / 2)
rig = {"name": NAME, "muzzle": [0.0, M(Z_BORE), round(float(mx[1]), 4)],
       "lengthM": round(float(mx[1] - mn[1]), 4), "triangles": lod0_tris, "hip": HIP, "hipRot": HIP_ROT,
       "aim": [round(float(v), 4) + 0.0 for v in aim], "aimRot": [v + 0.0 for v in AIM_ROT],
       "eject": unity_pt(port_c[0], port_c[1], RIGHT * 15.0),
       "gripHand": unity_pt(-66.0, -96.5), "supportHand": unity_pt(229.0, -23.5),
       "rearSight": unity_pt(*REAR_AP), "frontSight": unity_pt(*FRONT_TIP),
       "parts": RIG_PARTS}
for e in rig["parts"]:
    e["triangles"] = tris(next(o for o in LOWS if o["part"] == e["name"]))
with open(os.path.join(OUT_DIR, NAME + ".rig.json"), "w") as f:
    json.dump(rig, f, indent=2)
log("rig:", json.dumps({k: v for k, v in rig.items() if k != "parts"}))

# ============================================================================= review renders
# weapon_from_mesh's studio rig and views, so the turntables compare one to one with the other weapons.

if RENDER:
    for o in lods:
        o.hide_render = True
    for o in LOWS:
        o.hide_render = False
    flip = bpy.data.objects.new("review_flip", None)
    COLL.objects.link(flip)
    root.parent = flip
    flip.scale = (-1, 1, 1)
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
    mxs = wn.new("ShaderNodeMixShader")
    wl.new(lp.outputs["Is Camera Ray"], mxs.inputs[0])
    wl.new(bg.outputs[0], mxs.inputs[1])
    wl.new(back.outputs[0], mxs.inputs[2])
    wl.new(mxs.outputs[0], wn["World Output"].inputs["Surface"])
    scene.world = world
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.exposure = -0.7
    for lk in ("AgX - Medium High Contrast", "Medium High Contrast"):
        try:
            scene.view_settings.look = lk
            break
        except TypeError:
            pass

    def look(o, loc, target):
        o.location = loc
        o.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()

    def area_light(loc, energy, size, target):
        ld = bpy.data.lights.new("l", "AREA")
        ld.energy, ld.size = energy, size
        lo = bpy.data.objects.new("l", ld)
        COLL.objects.link(lo)
        look(lo, loc, target)

    cy, cz = float(mn[1] + mx[1]) / 2, float(mn[2] + mx[2]) / 2
    target = (0, cy, cz)
    k = max(float(mx[1] - mn[1]) / 0.7745, 0.45)
    area_light((0.9 * k, cy - 0.58 * k, cz + 1.13 * k), 48 * k * k, 1.4 * k, target)
    area_light((-1.0 * k, cy + 0.32 * k, cz + 0.53 * k), 10 * k * k, 1.8 * k, target)
    area_light((0.1 * k, cy + 1.12 * k, cz + 0.63 * k), 45 * k * k, 0.6 * k, target)
    cd = bpy.data.cameras.new("cam")
    cd.lens = 55
    cam = bpy.data.objects.new("cam", cd)
    COLL.objects.link(cam)
    scene.camera = cam
    scene.render.resolution_x, scene.render.resolution_y = 2560, 1440
    scene.render.resolution_percentage = 100
    scene.cycles.samples = REVIEW_SAMPLES
    scene.cycles.use_denoising = True
    scene.render.image_settings.file_format = "JPEG"
    scene.render.image_settings.quality = 88
    views = {"right": (1.5 * k, cy, cz), "left_front": (-0.95 * k, cy + 0.87 * k, cz + 0.33 * k),
             "right_rear": (0.95 * k, cy - 0.93 * k, cz + 0.33 * k), "top": (0.02, cy, cz + 1.5 * k),
             "near": (0.13, -0.30, 0.20)}
    for vname, loc in views.items():
        look(cam, loc, target if vname != "near" else (0.0, -0.02, 0.06))
        scene.render.filepath = os.path.join(REVIEW_DIR, "%s_%s.jpg" % (NAME.lower(), vname))
        bpy.ops.render.render(write_still=True)

    def unity_pose(position, euler):
        swap = np.array([[1.0, 0, 0], [0, 0, 1], [0, 1, 0]])
        r = swap @ unity_rot(euler) @ swap
        return Matrix.Translation((swap @ np.array(position)).tolist()) @ Matrix([list(row) for row in r]).to_4x4()

    cam.data.sensor_fit = "VERTICAL"
    cam.data.angle_y = math.radians(fp_camera.VIEW_MODEL_FOV)
    cam.data.clip_start = 0.01
    scene.render.resolution_x, scene.render.resolution_y = fp_camera.REVIEW_SIZE
    for vname, position, euler in (("fp_hip", rig["hip"], rig["hipRot"]), ("fp_aim", rig["aim"], rig["aimRot"])):
        cam.matrix_world = unity_pose(position, euler).inverted() @ Matrix.Rotation(math.radians(90.0), 4, "X")
        scene.render.filepath = os.path.join(REVIEW_DIR, "%s_%s.jpg" % (NAME.lower(), vname))
        bpy.ops.render.render(write_still=True)

    cam.data.type = "ORTHO"
    span = float(mx[1] - mn[1]) * 1.22
    cam.data.ortho_scale = span
    cam.data.sensor_fit = "AUTO"
    scene.render.resolution_x, scene.render.resolution_y = 2400, 1100
    scene.render.film_transparent = True
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    ppm = 2400 / span
    sidecar = {}
    for side, sx in (("right", 1.0), ("left", -1.0)):
        look(cam, (1.5 * sx, cy, cz), target)
        path = os.path.join(REVIEW_DIR, "%s_ortho_%s.png" % (NAME.lower(), side))
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        sidecar[side] = {"image": os.path.basename(path),
                         "muzzle": [1200 + sx * (float(mx[1]) - cy) * ppm, 550 - (M(Z_BORE) - cz) * ppm],
                         "butt": [1200 + sx * (float(mn[1]) - cy) * ppm, 550 - (M(Z_BORE) - cz) * ppm],
                         "px_per_mm": ppm / 1000.0}
    with open(os.path.join(REVIEW_DIR, "%s_ortho.json" % NAME.lower()), "w") as f:
        json.dump(sidecar, f, indent=2)

log("done:", OUT_DIR)

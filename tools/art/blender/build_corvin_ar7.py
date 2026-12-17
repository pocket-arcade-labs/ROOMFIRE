"""
Corvin AR-7: original assault rifle for ROOMFIRE, built in Blender from code so every step is
reviewable and repeatable.

    python build_corvin_ar7.py <repo root> [--size 2048] [--samples 16] [--no-render]

Pipeline (spec art direction):
  1. Hard-surface parts at real-world scale (0.82 m overall, bore 12 mm above the grip origin).
     Unity axes: +Z forward, +Y up, +X right. Blender: +Y forward, +Z up, so the weapon's right
     side (ejection port, charging handle latch) is Blender -X.
  2. High poly: booleans, then 3-segment bevels. Low poly: same parts, 1-segment chamfers and
     weighted normals. Low is joined into one mesh with one UV set (smart project, uniform scale,
     packed), so texel density is consistent.
  3. Bakes (Cycles, CPU): tangent normal high->low, AO, and procedural PBR baked to images:
     cerakote / anodised paint worn to bare metal on edges, grime in cavities, fine scratches,
     stippled polymer grip, rubber butt pad.
  4. Output: Unity FBX with _LOD0/_LOD1/_LOD2 (LOD0 <= 15k triangles), 2K textures
     (BaseColor, Normal, MetallicSmoothness, Occlusion) and four turntable renders for review.

No manufacturer names, logos or trademarked shapes: the receiver, handguard, stock and muzzle
device are original designs.
"""
import math
import os
import sys

import bpy
import bmesh  # available once bpy is imported
import numpy as np
from mathutils import Vector

NAME = "CorvinAR7"

# ----------------------------------------------------------------------------- args

args = sys.argv[1:]
ROOT = os.path.abspath(args[0]) if args and not args[0].startswith("--") else os.getcwd()
SIZE = int(args[args.index("--size") + 1]) if "--size" in args else 2048
SAMPLES = int(args[args.index("--samples") + 1]) if "--samples" in args else 16
RENDER = "--no-render" not in args

OUT_DIR = os.path.join(ROOT, "Assets", "Roomfire", "Art", "Weapons", NAME)
REVIEW_DIR = os.path.join(ROOT, "docs", "art", "turntables")
os.makedirs(OUT_DIR, exist_ok=True)
os.makedirs(REVIEW_DIR, exist_ok=True)

# ----------------------------------------------------------------------------- scene

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.unit_settings.system = "METRIC"
scene.unit_settings.scale_length = 1.0
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = SAMPLES

PARTS = []  # (object, category)


def _finish(obj, cat):
    PARTS.append((obj, cat))
    return obj


def box(name, size, loc, rot=(0, 0, 0), cat="anod"):
    bpy.ops.mesh.primitive_cube_add(size=1, location=loc, rotation=[math.radians(a) for a in rot])
    o = bpy.context.active_object
    o.name = name
    o.scale = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return _finish(o, cat)


def cyl(name, r, depth, loc, rot=(90, 0, 0), verts=24, cat="steel"):
    # Default rotation lays the cylinder along Blender Y (the bore axis).
    bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=r, depth=depth, location=loc,
                                        rotation=[math.radians(a) for a in rot])
    o = bpy.context.active_object
    o.name = name
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    return _finish(o, cat)


def cutter(size, loc, rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_cube_add(size=1, location=loc, rotation=[math.radians(a) for a in rot])
    c = bpy.context.active_object
    c.scale = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return c


HIGH_CUTS = {}


def high_cut(obj, cutters):
    """Recesses that only the high poly carries; the bake puts them in the normal map."""
    for c in cutters:
        c.hide_render = True
        c.hide_set(True)
    HIGH_CUTS.setdefault(obj.name, []).extend(cutters)


def cut(obj, cutters):
    for c in cutters:
        m = obj.modifiers.new("cut", "BOOLEAN")
        m.operation = "DIFFERENCE"
        m.solver = "EXACT"
        m.object = c
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.modifier_apply(modifier=m.name)
        bpy.data.objects.remove(c, do_unlink=True)


# ============================================================================= M4A1 carbine, 1:1 from the reference photograph
# Side silhouettes are traced from docs/art/reference/m4a1_right_peo_soldier.jpg (public domain,
# U.S. Army PEO Soldier) by tools/art/ref_trace.py into tools/art/blender/m4_trace.json, at
# 1.264 px/mm (MIL-STD-1913 slot pitch). Widths and round parts use published dimensions
# (docs/art/reference/DIMENSIONS.md). Frame: millimetres, y forward from the trigger blade,
# z up from the bore centreline, weapon's right side = -x (the mesh is mirrored for Unity).
# No markings, roll marks or logos.
import json

BORE_Z_MM = 35.0          # bore sits 35 mm above the model origin
ROUND = {}                 # per-part high-poly bevel overrides, metres
TRACE = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "m4_trace.json")))
TP = TRACE["parts"]
LM = TRACE["landmarks"]
# Corrections checked by eye on zoomed photo crops (review F1): the tracer mislabelled these.
LM.update(selector_hole=[-37.0, -32.0], takedown_pin=[-60.0, -20.0], trigger_pin=[12.0, -31.0],
          pivot_pin=[109.0, -18.0])
RIGHT = -1


def M(v):
    return v / 1000.0


def P(y, z):
    return (M(y), M(z + BORE_Z_MM))


def _clean(pts):
    out = []
    for p in pts:
        if not out or abs(p[0] - out[-1][0]) + abs(p[1] - out[-1][1]) > 0.05:
            out.append((p[0], p[1]))
    if len(out) > 2 and abs(out[0][0] - out[-1][0]) + abs(out[0][1] - out[-1][1]) < 0.05:
        out.pop()
    return out


def prof(name, pts, half_w, x=0.0, cat="anod", keep=True, rnd=None):
    """Side silhouette (y, z in mm) extruded across x."""
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    face = bm.faces.new([bm.verts.new((M(x - half_w),) + P(y, z)) for y, z in _clean(pts)])
    ext = bmesh.ops.extrude_face_region(bm, geom=[face])
    moved = [e for e in ext["geom"] if isinstance(e, bmesh.types.BMVert)]
    bmesh.ops.translate(bm, vec=(M(2 * half_w), 0, 0), verts=moved)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(o)
    if rnd:
        ROUND[name] = M(rnd)
    return _finish(o, cat) if keep else o


def traced(name, half_w, cat="anod", rnd=None, x=0.0, holes=True):
    part = TP[name]
    o = prof(name, part["outline"], half_w, x=x, cat=cat, rnd=rnd)
    if holes and part["holes"]:
        cut(o, [prof(name + "_hole", h, half_w + 5, x=x, keep=False) for h in part["holes"]])
    return o


def sect(name, pts_xz, y0, y1, cat="anod", keep=True):
    """Cross-section (x, z in mm) extruded along the bore from y0 to y1."""
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    face = bm.faces.new([bm.verts.new((M(x), M(y0), M(z + BORE_Z_MM))) for x, z in pts_xz])
    ext = bmesh.ops.extrude_face_region(bm, geom=[face])
    moved = [e for e in ext["geom"] if isinstance(e, bmesh.types.BMVert)]
    bmesh.ops.translate(bm, vec=(0, M(y1 - y0), 0), verts=moved)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(o)
    return _finish(o, cat) if keep else o


def tube(name, r, y0, y1, z=0.0, x=0.0, verts=32, cat="steel", keep=True):
    o = cyl(name, M(r), M(y1 - y0), (M(x), M((y0 + y1) / 2), M(z + BORE_Z_MM)), (90, 0, 0), verts, cat)
    if not keep:
        PARTS.pop()
    return o


def cone(name, r0, r1, y0, y1, z=0.0, x=0.0, verts=24, cat="anod"):
    bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=M(r0), radius2=M(r1), depth=M(y1 - y0),
                                    location=(M(x), M((y0 + y1) / 2), M(z + BORE_Z_MM)),
                                    rotation=(math.radians(-90), 0, 0))
    o = bpy.context.active_object
    o.name = name
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    return _finish(o, cat)


def ring_cut(r_out, r_in, y0, y1, verts=32):
    """Annular groove cutter: a tube minus its core."""
    c = tube("_ring", r_out, y0, y1, verts=verts, keep=False)
    c.name = "_ring_%d" % len(HIGH_CUTS)
    cut(c, [tube("_ring_in", r_in, y0 - 1, y1 + 1, verts=verts, keep=False)])
    return c


def stadium(y0, y1, zc, h, n=8):
    """Rounded slot outline (y, z) from y0 to y1, height h, centred on zc."""
    r = h / 2.0
    pts = []
    for i in range(n + 1):
        a = math.pi / 2 + math.pi * i / n
        pts.append((y0 + r + r * math.cos(a), zc + r * math.sin(a)))
    for i in range(n + 1):
        a = -math.pi / 2 + math.pi * i / n
        pts.append((y1 - r + r * math.cos(a), zc + r * math.sin(a)))
    return pts


def rod_x(name, r, x0, x1, y, z, verts=16, cat="steel", keep=True):
    o = cyl(name, M(r), M(abs(x1 - x0)), (M((x0 + x1) / 2), M(y), M(z + BORE_Z_MM)), (0, 90, 0), verts, cat)
    if not keep:
        PARTS.pop()
    return o


def blk(name, x0, x1, y0, y1, z0, z1, rot=(0, 0, 0), cat="anod"):
    return box(name, (M(x1 - x0), M(y1 - y0), M(z1 - z0)),
               (M((x0 + x1) / 2), M((y0 + y1) / 2), M((z0 + z1) / 2 + BORE_Z_MM)), rot, cat)


def cblk(x0, x1, y0, y1, z0, z1, rot=(0, 0, 0)):
    return cutter((M(x1 - x0), M(y1 - y0), M(z1 - z0)),
                  (M((x0 + x1) / 2), M((y0 + y1) / 2), M((z0 + z1) / 2 + BORE_Z_MM)), rot)


def edge_at(outline, z, front):
    """Front-most (or rear-most) y of an outline near height z."""
    near = sorted(outline, key=lambda p: abs(p[1] - z))[:6]
    ys = [p[0] for p in near]
    return max(ys) if front else min(ys)


UR, UF = LM["upper_rear"][0], LM["upper_front"][0]          # -85.4, 114.7: 200 mm upper
RAIL_TOP, RAIL_BASE = LM["rail_top"][1], 22.2                 # 31.6 mm over the bore (measured)
MUZZLE = LM["muzzle_tip"][0]
FH0 = LM["fh_rear"][0]
CROWN = FH0 + 12.0
BOLT_FACE = CROWN - 368.3                                    # 14.5 in barrel
RAS0, RAS1 = LM["ras_rear"][0], LM["ras_front"][0]

# ----------------------------------------------------------------------------- upper receiver

upper = traced("upper", 13.0)
port0, port1 = LM["port_rear_top"][0] - 1, LM["port_front_bottom"][0]
pz0, pz1 = LM["port_front_bottom"][1], LM["port_rear_top"][1]
cut(upper, [
    cblk(9, 16, UR - 5, UF + 5, 16, 26, (0, 45, 0)),                  # sloped flanks under the rail
    cblk(-16, -9, UR - 5, UF + 5, 16, 26, (0, 45, 0)),
    cblk(-16, -11.2, port0, port1, pz0, pz1),                         # ejection port (right)
    cblk(11.6, 16, UR + 20, UF - 30, -11, -8),                        # left side flute
    cblk(-6.5, 6.5, UR - 1, UR + 17, 19, RAIL_TOP + 1),               # charging-handle channel
    cblk(-14, 14, UR + 5.5, UR + 16.5, 19, RAIL_TOP + 1),             # pocket for the T
])
high_cut(upper, [cblk(-16, 16, UF - 4, UF + 4, -40, -14, (45, 0, 0))])   # rounded lower-front corner
dc = blk("dust_cover", -12.1, -10.6, port0 + 1, port1 - 1, pz0 + 0.6, pz1 - 0.6, cat="anod")
ROUND["dust_cover"] = M(1.2)
high_cut(dc, [cblk(-13, -11.6, port0 + 3, port1 - 3, pz0 + 2.2, pz1 - 2.2)])     # perimeter lip
blk("dust_cover_rib", -12.4, -11.2, port0 + 4, port1 - 4, (pz0 + pz1) / 2 - 1.2, (pz0 + pz1) / 2 + 1.2, cat="anod")
blk("dust_cover_latch", -13.2, -11.4, (port0 + port1) / 2 - 4, (port0 + port1) / 2 + 4, pz0 + 1, pz0 + 6, cat="steel")
tube("port_hinge", 1.5, port0, port1, z=pz0 - 2.2, x=-12.9, verts=12, cat="steel")
bd = prof("brass_deflector", [(port0 - 24, -4), (port0 - 2, -4), (port0 - 2, 22), (port0 - 10, 22)], 3.0, x=-15.0)
cut(bd, [cblk(-30, -14.4, port0 - 30, port0 + 2, -10, 30, (0, 0, -9))])                # face ramps out to the front
# Forward assist: housing angled back and out on the right, plunger with a serrated face.
FA_X, FA_Z = -13.0, 3.5
tube("fa_housing", 6.6, UR + 6, UR + 24, z=FA_Z, x=FA_X + 1.5, verts=24, cat="anod")
cone("fa_fairing", 6.6, 4.5, UR + 24, UR + 42, z=FA_Z, x=FA_X + 4.0, verts=24)       # short teardrop, sinks into the side   # tip sinks into the side
ROUND["fa_fairing"] = M(2.5)
fap = tube("fa_plunger", 6.8, UR - 1, UR + 6, z=FA_Z, x=FA_X, verts=24, cat="steel")
high_cut(fap, [cblk(FA_X - 8, FA_X + 8, UR - 2, UR - 0.2, FA_Z + k * 2.4 - 0.5, FA_Z + k * 2.4 + 0.5) for k in range(-2, 3)])
# Charging handle: T handle flush with the rail top at the rear of the upper, latch on the left.
blk("ch_shaft", -6, 6, UR - 1, UR + 17, 19.5, RAIL_TOP - 0.5)
blk("ch_tee", -19, 19, UR + 6, UR + 16, 19.5, RAIL_TOP - 0.5)
blk("ch_latch", 13, 22, UR + 6, UR + 16, 20, 29, (0, 0, -6), cat="steel")

# ----------------------------------------------------------------------------- picatinny (MIL-STD-1913)

RAIL = [(-8, RAIL_BASE), (8, RAIL_BASE), (10.6, RAIL_TOP - 8.0), (10.6, RAIL_TOP - 6.2), (8.3, RAIL_TOP),
        (-8.3, RAIL_TOP), (-10.6, RAIL_TOP - 6.2), (-10.6, RAIL_TOP - 8.0)]


def picatinny(name, y0, y1, pts=RAIL, start=None):
    r = sect(name, pts, y0, y1)
    slots, y = [], (y0 + 3.0 if start is None else start)
    while y + 5.23 < y1 - 2:
        slots.append(cblk(-14, 14, y, y + 5.23, RAIL_TOP - 3.0, RAIL_TOP + 3))
        y += 10.0
    cut(r, slots)
    return r


picatinny("rail_upper", UR + 17, UF - 1, start=-62.6)  # slot phase measured on the photo

# ----------------------------------------------------------------------------- lower receiver, magwell, controls

traced("lower", 12.5)
MAGWELL_HW = 13.4          # the real magwell is barely wider than the lower (12.5)
traced("magwell", MAGWELL_HW)
prof("magwell_rear", [(20, -15), (31.8, -15), (31.8, -75.2), (28, -75.2), (25, -70), (20, -55)], MAGWELL_HW)   # rear edge at y 20 (F8)
tube("buffer_tower", 17.0, UR - 8, UR, verts=32, cat="anod")
_mr = LM["mag_release"]
prof("mag_release_fence", [(_mr[0] - 8 + 8 * math.cos(math.radians(a)) * 0.45, _mr[1] + 8 * math.sin(math.radians(a)))
                           for a in range(90, 271, 15)] +
     [(_mr[0] - 6.5 + 6.5 * math.cos(math.radians(a)) * 0.3, _mr[1] + 6.5 * math.sin(math.radians(a))) for a in range(270, 89, -15)],
     1.4, x=RIGHT * (MAGWELL_HW + 1.1))
rod_x("mag_release", 4.9, RIGHT * (MAGWELL_HW - 0.5), RIGHT * (MAGWELL_HW + 1.9), LM["mag_release"][0], LM["mag_release"][1], 20)
for sx in (1, -1):
    head = 3.9 if sx == RIGHT else 3.2
    rod_x("pivot_pin_%d" % sx, head, sx * 12.2, sx * 13.6, LM["pivot_pin"][0], LM["pivot_pin"][1])
    rod_x("takedown_pin_%d" % sx, head, sx * 12.2, sx * 13.6, LM["takedown_pin"][0], LM["takedown_pin"][1])
    rod_x("hammer_pin_%d" % sx, 2.3, sx * 12.2, sx * 13.0, LM["hammer_pin"][0], LM["hammer_pin"][1], 12)
    rod_x("trigger_pin_%d" % sx, 2.3, sx * 12.2, sx * 13.0, LM["trigger_pin"][0], LM["trigger_pin"][1], 12)
sel = LM["selector_hole"]
rod_x("selector_hub", 6.0, 12.2, 14.4, sel[0], sel[1], 24)
rod_x("selector_detent", 2.0, RIGHT * 12.2, RIGHT * 13.0, sel[0] + 9, sel[1] - 1, 12)
prof("selector_lever", [(sel[0], sel[1] + 2.2), (sel[0] + 19, sel[1] + 3), (sel[0] + 21, sel[1]),
                        (sel[0] + 19, sel[1] - 3), (sel[0], sel[1] - 2.2)], 1.4, x=15.2, cat="steel")
rod_x("selector_shaft", 2.6, RIGHT * 12.2, RIGHT * 13.4, sel[0], sel[1], 16)
mwr = LM["magwell_bottom_rear"]
prof("bolt_catch", [(mwr[0] - 13, -12), (mwr[0] - 1, -12), (mwr[0] - 1, -17), (mwr[0] - 4, -30), (mwr[0] - 11, -30)],
     1.6, x=MAGWELL_HW + 0.9, cat="steel")
prof("trigger", [(-3, -48), (4, -48), (4, -55), (5, -61), (8, -66), (6, -67), (1, -62), (-1, -56), (-3, -50)],
     3.2, cat="steel")
# Trigger guard: the traced opening is replaced by a true stadium; guard bar with roll pins.
_low = [o for o, _ in PARTS if o.name == "lower"][0]
cut(_low, [prof("guard_open", stadium(-18, 28, -64.5, 27), 20, keep=False)])
for _gy, _gz in ((-16.6, -75.0), (29.3, -71.0)):
    rod_x("guard_pin_%d" % _gy, 1.6, RIGHT * 12.0, RIGHT * 13.0, _gy, _gz, 10)

# ----------------------------------------------------------------------------- A2 pistol grip

grip = traced("grip", 14.0, cat="polymer", rnd=6.5)
# Taper: 14 mm half-width at the back strap down to 9.5 mm at the front strap (A2 grip in plan view).
_go = TP["grip"]["outline"]
for v in grip.data.vertices:
    yz = (v.co.y * 1000, v.co.z * 1000 - BORE_Z_MM)
    if yz[1] > -84:
        continue
    rear, front = edge_at(_go, yz[1], False), edge_at(_go, yz[1], True)
    t = min(1.0, max(0.0, (yz[0] - rear) / max(1.0, front - rear)))
    v.co.x *= (14.0 - 4.5 * t) / 14.0

# ----------------------------------------------------------------------------- 30-round magazine (USGI aluminium)

mag_o = TP["magazine"]["outline"]
traced("magazine", 11.25, cat="mag", rnd=1.2)
zt = max(p[1] for p in mag_o) - 4.0
zb = min(p[1] for p in mag_o) + 12.0
ft, rt = edge_at(mag_o, zt, True), edge_at(mag_o, zt, False)
fb, rb = edge_at(mag_o, zb, True), edge_at(mag_o, zb, False)
for i, (at, ab) in enumerate(((0.33, 0.37), (0.61, 0.67))):
    # Ribs are measured from the front edge, as fractions of the panel width (USGI side panel),
    # and sampled down the panel so they follow the magazine's curve.
    zs = [zt + (zb - zt) * k / 9.0 for k in range(10)]
    ctr = []
    for k, z in enumerate(zs):
        f, r = edge_at(mag_o, z, True), edge_at(mag_o, z, False)
        a = at + (ab - at) * k / 9.0
        ctr.append((f - a * (f - r), z))
    # Least-squares quadratic through the samples: the traced edges are noisy, the rib is smooth.
    import numpy as np
    cf = np.polyfit([z for _, z in ctr], [y for y, _ in ctr], 2)
    ctr = [(float(np.polyval(cf, z)), z) for _, z in ctr]
    for sx in (1, -1):
        rib = prof("mag_rib_%d_%d" % (i, sx), [(y + 3.0, z) for y, z in ctr] + [(y - 3.0, z) for y, z in reversed(ctr)],
                   0.55, x=sx * 11.75, cat="mag", rnd=0.5)
_mid = (max(p[0] for p in mag_o) + min(p[0] for p in mag_o)) / 2
_rb = min((p for p in mag_o if p[0] < _mid), key=lambda p: p[1])
_fb = min((p for p in mag_o if p[0] > _mid), key=lambda p: p[1])
prof("mag_floorplate", [(_rb[0] - 1.0, _rb[1]), (_fb[0] + 1.5, _fb[1]), (_fb[0] + 2.5, _fb[1] + 3), (_fb[0] + 1.5, _fb[1] + 7),
                        (_rb[0] - 1.0, _rb[1] + 7), (_rb[0] - 2.0, _rb[1] + 3)], 12.4, cat="polymer", rnd=1.0)

# ----------------------------------------------------------------------------- stock, buffer tube, castle nut

stock = traced("stock", 19.0, cat="polymer", rnd=3.0)
stock_cuts = []
for sx in (1, -1):
    # Rounded tube housing on top: two facets per side approximate the r19 arc.
    for a in (20, 40, 60, 80):
        ar, T = math.radians(a), 12.0
        cx, cz = sx * (19 + T / 2) * math.sin(ar), 1.6 + (19 + T / 2) * math.cos(ar)
        stock_cuts.append(cblk(cx - 30, cx + 30, -300, -100, cz - T / 2, cz + T / 2, (0, sx * a, 0)))
    # Narrower web below the housing; the butt keeps its full width.
    stock_cuts.append(cblk(sx * 13, sx * 25, -246, -132, -120, -24))
cut(stock, stock_cuts)
slots = []
for sx in (1, -1):
    # Three stacked rows of lightening slots per side (photo: z -3..-7, -9..-13, -15.5..-19.5), baked.
    for z0, z1 in ((-5.5, -2.5), (-10, -7), (-14.5, -11.5)):
        for k in range(5):
            y0 = -263 + k * 30.0
            slots.append(cblk(sx * 19 - 2.5, sx * 19 + 6, y0, y0 + 26, z0, z1))
high_cut(stock, slots)
high_cut(stock, [cblk(-30, 30, -273.5 + 0.0, -272.0, -110 + 4 * k, -108 + 4 * k) for k in range(30)])  # butt serrations
rod_x("sling_loop", 2.2, -10, 10, -258, -96, 12, cat="steel")
blk("stock_lever", -3.5, 3.5, -225, -170, -30, -22, (6, 0, 0), cat="polymer")
rod_x("stock_lock_pin", 3.0, -5, 5, -165, -27, 12, cat="steel")
tube("buffer_tube", 14.6, -250, LM["castle_nut_rear"][0], verts=32, cat="anod")
cn = tube("castle_nut", 17.8, LM["castle_nut_rear"][0], UR - 9.6, verts=24, cat="steel")
cut(cn, [cblk(-3, 3, LM["castle_nut_rear"][0] - 1, LM["castle_nut_rear"][0] + 4, 14, 20, (0, a, 0)) for a in (0, 120, -120)])
tube("end_plate", 18.6, UR - 9.6, UR - 8, verts=24, cat="steel")
blk("end_plate_tab", -5, 5, UR - 9.6, UR - 8, -25, -14, cat="steel")

# ----------------------------------------------------------------------------- delta ring, RAS quad rail

cone("delta_ring", 21.0, 25.0, UF, RAS0 - 3, verts=32)                       # tapered slip ring
tube("delta_ring_lip", 25.0, RAS0 - 3, RAS0, verts=32, cat="anod")
ras_t = max(p[1] for p in TP["handguard"]["outline"])
ras_b = min(p[1] for p in TP["handguard"]["outline"])
CORE = [(-20, ras_b + 5.5), (20, ras_b + 5.5), (20, ras_t - 5.5), (-20, ras_t - 5.5)]
core = sect("ras_core", [(-14, ras_b + 4.5), (14, ras_b + 4.5), (20.5, ras_b + 11), (20.5, ras_t - 11), (14, ras_t - 4.5),
                         (-14, ras_t - 4.5), (-20.5, ras_t - 11), (-20.5, ras_b + 11)], RAS0, RAS1, cat="ras")
# Hollow core, then real through-vents on the vertical side walls (review F4).
vents = [cblk(-17.5, 17.5, RAS0 - 1, RAS1 + 1, ras_b + 8, ras_t - 8)]
for i in range(7):                          # upper row: ovals 15 x 7 mm
    c = rod_x("ras_vent", 3.5, -26, 26, 153 + i * 21.6, 17.2, 10, keep=False)
    c.scale = (1.0, 15.0 / 7.0, 1.0)
    bpy.ops.object.select_all(action="DESELECT"); c.select_set(True)
    bpy.context.view_layer.objects.active = c
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    vents.append(c)
for i in range(8):                          # lower row: round 13 mm
    vents.append(rod_x("ras_hole", 6.5, -26, 26, 147 + i * 18.8, -13.0, 10, keep=False))
cut(core, vents)
# Heat-shield liner inside the hollow core: vents read as dark recesses, not see-through holes.
blk("ras_liner", -16.0, 16.0, RAS0 + 1, RAS1 - 1, ras_b + 9, ras_t - 9, cat="ras")
mid = 3.4
RAS_RAIL_H = 4.5
for name, pts in (
    ("ras_top", [(-8, ras_t - 5.5), (8, ras_t - 5.5), (10.6, ras_t - 3.0), (8.3, ras_t), (-8.3, ras_t), (-10.6, ras_t - 3.0)]),
    ("ras_bottom", [(-8, ras_b + 5.5), (8, ras_b + 5.5), (10.6, ras_b + 3.0), (8.3, ras_b), (-8.3, ras_b), (-10.6, ras_b + 3.0)]),
    ("ras_left", [(20, mid - 8), (20, mid + 8), (22.5, mid + 10.6), (25.5, mid + 8.3), (25.5, mid - 8.3), (22.5, mid - 10.6)]),
    ("ras_right", [(-20, mid - 8), (-20, mid + 8), (-22.5, mid + 10.6), (-25.5, mid + 8.3), (-25.5, mid - 8.3), (-22.5, mid - 10.6)]),
):
    r = sect(name, pts, RAS0 + 1, RAS1 - 1, cat="ras")
    slots, y = [], 143.4                  # slot phase measured on the photo (row 95)
    while y + 5.23 < RAS1 - 3:
        if name in ("ras_top", "ras_bottom"):
            zc = ras_t - 1.5 if name == "ras_top" else ras_b + 1.5
            slots.append(cblk(-14, 14, y, y + 5.23, zc - 1.6, zc + 1.6))
        else:
            xc = 24.0 if name == "ras_left" else -24.0
            slots.append(cblk(xc - 1.6, xc + 1.6, y, y + 5.23, mid - 14, mid + 14))
        y += 10.0
    (cut if name in ("ras_top", "ras_bottom") else high_cut)(r, slots)

# ----------------------------------------------------------------------------- barrel, front sight base, A2 flash hider

tube("barrel", 9.5, BOLT_FACE, RAS1 + 4, verts=32, cat="steel")
# M4 profile forward of the handguard, with the M203 mounting cut (review F5).
tube("barrel_front", 8.3, RAS1, 383, verts=32, cat="steel")
cone("barrel_step_a", 8.3, 7.0, 383, 384.2, verts=32, cat="steel")
tube("barrel_m203", 7.0, 384, 403, verts=32, cat="steel")
cone("barrel_step_b", 7.0, 8.6, 402.8, 404, verts=32, cat="steel")
tube("barrel_fsb", 8.6, 404, 437, verts=32, cat="steel")
tube("barrel_muzzle", 7.9, 437, CROWN, verts=32, cat="steel")
tube("crush_washer", 9.6, FH0 - 1.6, FH0, verts=32, cat="steel")
fsb = traced("fsb", 8.0, cat="steel")
fsb_y0 = min(p[0] for p in TP["fsb"]["outline"])
fsb_y1 = max(p[0] for p in TP["fsb"]["outline"])
ear = LM["fsb_post_tip"]                    # traced apex = top of the protective ears
# Split the ears: an 8.4 mm gap between them, the post stands in it (review F6).
cut(fsb, [cblk(-4.2, 4.2, fsb_y0 + 8, fsb_y1 - 4, 30, ear[1] + 5)])
tube("fsb_collar", 12.5, fsb_y0 + 1, fsb_y0 + 30, verts=24, cat="steel")
# Barrel boss: the FSB is wider around the barrel than at the ears.
sect("fsb_base", [(-8, -13.5), (8, -13.5), (11.5, -9), (11.5, 9), (8, 13.5), (-8, 13.5), (-11.5, 9), (-11.5, -9)],
     fsb_y0 + 6, fsb_y1 - 3, cat="steel")
# Handguard cap: the round stamped cup that receives the front of the rail system.
_cap_end = min(RAS1 + 9, fsb_y0 + 1)
tube("hg_cap", 24.5, RAS1 - 1.5, RAS1 + 2.5, verts=24, cat="steel")
cone("hg_cap_cone", 24.5, 13.0, RAS1 + 2.5, _cap_end, verts=24, cat="steel")
POST_Y, POST_TIP = ear[0] + 1.0, ear[1] - 2.0     # ~63 mm over the bore: published 66 mm sight line less the blade top
cyl("front_post_shank", M(2.2), M(POST_TIP - 22 - 30), (0, M(POST_Y), M((30 + POST_TIP - 22) / 2 + BORE_Z_MM)), (0, 0, 0), 12, "steel")
blk("front_post", -0.95, 0.95, POST_Y - 0.95, POST_Y + 0.95, POST_TIP - 22, POST_TIP, cat="steel")
fh = tube("flash_hider", 10.4, FH0, MUZZLE, verts=24, cat="steel")
high_cut(fh, [ring_cut(11.5, 9.8, FH0 + 4, FH0 + 5.5, 24), ring_cut(11.5, 9.8, FH0 + 8, FH0 + 9.5, 24)])
fh_cuts = [tube("fh_bore", 6.6, FH0 + 12, MUZZLE + 5, verts=24, keep=False)]
for a in (0, 60, -60, 120, -120):          # five slots, bottom closed (A2)
    r = math.radians(a)
    fh_cuts.append(cutter((M(3.4), M(14.0), M(14.0)),
                          (M(math.sin(r) * 9.0), M(MUZZLE - 11.0), M(math.cos(r) * 9.0 + BORE_Z_MM)), (0, a, 0)))
cut(fh, fh_cuts)

# ----------------------------------------------------------------------------- rear flip-up sight, raised (aperture on the sight line)

AP_Z = POST_TIP
rs0 = UR + 17                               # ahead of the charging handle (review F14)
AP_Y = rs0 + 15
prof("rear_sight_base", [(rs0, RAIL_TOP), (rs0 + 50, RAIL_TOP), (rs0 + 47, RAIL_TOP + 6), (rs0 + 3, RAIL_TOP + 7)], 10.5)
blk("rear_sight_knob", -14.5, -10.5, rs0 + 30, rs0 + 40, RAIL_TOP - 4, RAIL_TOP + 4, cat="steel")
rs = prof("rear_sight_leaf", [(AP_Y - 5, RAIL_TOP + 6), (AP_Y + 3, RAIL_TOP + 6), (AP_Y + 2.5, AP_Z + 6), (AP_Y - 4.5, AP_Z + 6)], 5.5)
cut(rs, [rod_x("rs_window", 4.5, -20, 20, AP_Y, AP_Z, 16, keep=False)])
for sx in (1, -1):                          # protective ears either side of the aperture
    prof("rear_sight_ear_%d" % sx, [(AP_Y - 7, RAIL_TOP + 6), (AP_Y + 6, RAIL_TOP + 6), (AP_Y + 3, AP_Z + 7), (AP_Y - 4, AP_Z + 7)],
         1.6, x=sx * 8.5)
tube("aperture_ring", 4.0, AP_Y - 3.5, AP_Y + 3.5, z=AP_Z, verts=12, cat="steel")
cut(PARTS[-1][0], [tube("aperture", 1.0, AP_Y - 8, AP_Y + 8, z=AP_Z, verts=12, keep=False)])
print("SIGHTS: AP_Z %.2f mm, AP_Y %.2f mm, post %.2f mm at y %.2f" % (AP_Z, AP_Y, POST_TIP, POST_Y))


# ----------------------------------------------------------------------------- high / low

bpy.ops.object.select_all(action="DESELECT")


def duplicate(o, suffix):
    d = o.copy()
    d.data = o.data.copy()
    d.name = o.name + suffix
    bpy.context.collection.objects.link(d)
    return d


def bevel(o, width, segments):
    m = o.modifiers.new("bevel", "BEVEL")
    m.width = width
    m.segments = segments
    m.limit_method = "ANGLE"
    m.angle_limit = math.radians(35)
    m.harden_normals = segments > 1
    bpy.context.view_layer.objects.active = o
    bpy.ops.object.modifier_apply(modifier=m.name)


highs, lows = [], []
for o, cat in PARTS:
    small = max(o.dimensions) < 0.03
    h = duplicate(o, "_high")
    if o.name in HIGH_CUTS:
        for c in HIGH_CUTS[o.name]:
            c.hide_set(False)
        cut(h, HIGH_CUTS[o.name])
    w = ROUND.get(o.name)
    if w is None:
        n = o.name
        w = M(0.4) if n.startswith(("rail", "ras_top", "ras_bottom", "ras_left", "ras_right")) else \
            M(0.55) if small else M(0.9) if cat in ("anod", "ras") else M(1.0)
    bevel(h, w, 4 if o.name in ROUND else 3)
    highs.append((h, cat))
    if o.name == "grip":
        bevel(o, M(3.5), 2)
    elif o.name not in ("ras_core", "flash_hider", "stock", "fsb", "rail_upper", "ras_top", "ras_bottom", "ras_left", "ras_right"):
        bevel(o, min(M(0.8), max(M(0.3), w * 0.45)), 1)
    lows.append((o, cat))

# ----------------------------------------------------------------------------- materials (procedural, baked)

PALETTE = {
    # base colour (linear), metallic, roughness, bare-metal colour on worn edges.
    # Values follow measured PBR ranges for the real finishes of this weapon family.
    "anod": ((0.048, 0.053, 0.050), 0.0, 0.44, (0.28, 0.29, 0.30)),   # type III hard-coat anodised aluminium
    "ras": ((0.020, 0.022, 0.020), 0.0, 0.48, (0.26, 0.27, 0.28)),    # quad rail, darker hard coat
    "mag": ((0.082, 0.090, 0.088), 0.0, 0.45, (0.30, 0.31, 0.32)),    # USGI magazine, dry-film grey-green
    "steel": ((0.040, 0.039, 0.036), 0.0, 0.66, (0.42, 0.42, 0.42)),  # manganese phosphate (parkerised) steel
    "polymer": ((0.022, 0.022, 0.023), 0.0, 0.55, None),               # glass-filled nylon furniture
    "rubber": ((0.028, 0.028, 0.028), 0.0, 0.9, None),                # recoil pad
}


def make_material(cat):
    base, metallic, rough, bare = PALETTE[cat]
    m = bpy.data.materials.new("%s_%s" % (NAME, cat))
    m.use_nodes = True
    nt = m.node_tree
    n = nt.nodes
    l = nt.links
    n.clear()
    out = n.new("ShaderNodeOutputMaterial")
    bsdf = n.new("ShaderNodeBsdfPrincipled")
    emit = n.new("ShaderNodeEmission")
    emit.name = "BAKE_EMIT"
    tex = n.new("ShaderNodeTexCoord")

    # Edge mask from the Bevel node: where the rounded normal departs from the true one.
    bev = n.new("ShaderNodeBevel"); bev.inputs["Radius"].default_value = 0.0025; bev.samples = 8
    geo = n.new("ShaderNodeNewGeometry")
    dot = n.new("ShaderNodeVectorMath"); dot.operation = "DOT_PRODUCT"
    l.new(bev.outputs["Normal"], dot.inputs[0]); l.new(geo.outputs["Normal"], dot.inputs[1])
    edge = n.new("ShaderNodeMapRange")
    edge.inputs["From Min"].default_value = 0.995; edge.inputs["From Max"].default_value = 0.88
    l.new(dot.outputs["Value"], edge.inputs["Value"])

    # Break-up noise so wear is patchy, not a clean outline.
    noise = n.new("ShaderNodeTexNoise"); noise.inputs["Scale"].default_value = 70.0
    noise.inputs["Detail"].default_value = 6.0
    l.new(tex.outputs["Object"], noise.inputs["Vector"])
    wear_raw = n.new("ShaderNodeMath"); wear_raw.operation = "MULTIPLY"
    l.new(edge.outputs["Result"], wear_raw.inputs[0]); l.new(noise.outputs["Fac"], wear_raw.inputs[1])
    wear = n.new("ShaderNodeMapRange")
    wear.inputs["From Min"].default_value = 0.42; wear.inputs["From Max"].default_value = 0.58
    wear.inputs["To Max"].default_value = {"anod": 0.7, "ras": 0.6, "mag": 0.8, "steel": 0.6}.get(cat, 1.0)
    # Wear lives where the weapon is handled: a low-frequency gate leaves most edges clean, and a
    # per-part boost (vertex attribute) concentrates it on contact parts.
    gate_n = n.new("ShaderNodeTexNoise"); gate_n.inputs["Scale"].default_value = 5.0; gate_n.inputs["Detail"].default_value = 2.0
    l.new(tex.outputs["Object"], gate_n.inputs["Vector"])
    gate = n.new("ShaderNodeMapRange")
    gate.inputs["From Min"].default_value = 0.42; gate.inputs["From Max"].default_value = 0.6
    l.new(gate_n.outputs["Fac"], gate.inputs["Value"])
    boost = n.new("ShaderNodeAttribute"); boost.attribute_type = "GEOMETRY"; boost.attribute_name = "wear_boost"
    gb = n.new("ShaderNodeMath"); gb.operation = "MULTIPLY"
    l.new(gate.outputs["Result"], gb.inputs[0]); l.new(boost.outputs["Fac"], gb.inputs[1])
    l.new(wear_raw.outputs["Value"], wear.inputs["Value"])
    wg = n.new("ShaderNodeMath"); wg.operation = "MULTIPLY"; wg.use_clamp = True
    l.new(wear.outputs["Result"], wg.inputs[0]); l.new(gb.outputs[0], wg.inputs[1])

    # Fine scratches: stretched noise, thresholded.
    mapping = n.new("ShaderNodeMapping"); mapping.inputs["Scale"].default_value = (500.0, 45.0, 500.0)
    mapping.inputs["Rotation"].default_value = (0.4, 0.2, 0.7)
    l.new(tex.outputs["Object"], mapping.inputs["Vector"])
    sn = n.new("ShaderNodeTexNoise"); sn.inputs["Scale"].default_value = 1.0; sn.inputs["Detail"].default_value = 2.0
    l.new(mapping.outputs["Vector"], sn.inputs["Vector"])
    scr = n.new("ShaderNodeMapRange")
    scr.inputs["From Min"].default_value = 0.76; scr.inputs["From Max"].default_value = 0.8
    scr.inputs["To Max"].default_value = 0.1
    l.new(sn.outputs["Fac"], scr.inputs["Value"])

    # Grime in cavities from ambient occlusion.
    ao = n.new("ShaderNodeAmbientOcclusion"); ao.inputs["Distance"].default_value = 0.012; ao.samples = 16
    grime = n.new("ShaderNodeMapRange")
    grime.inputs["From Min"].default_value = 0.9; grime.inputs["From Max"].default_value = 0.35
    l.new(ao.outputs["AO"], grime.inputs["Value"])

    # Colour: base -> grime darkening -> bare metal on wear (metal parts only).
    c_base = n.new("ShaderNodeRGB"); c_base.outputs[0].default_value = (*base, 1)
    c_grime = n.new("ShaderNodeMix"); c_grime.data_type = "RGBA"; c_grime.blend_type = "MULTIPLY"
    c_grime.inputs[7].default_value = (0.64, 0.63, 0.61, 1)
    l.new(grime.outputs["Result"], c_grime.inputs["Factor"]); l.new(c_base.outputs[0], c_grime.inputs[6])
    # Finish mottling: large soft value variation so a flat is never one value.
    mot_n = n.new("ShaderNodeTexNoise"); mot_n.inputs["Scale"].default_value = 4.0; mot_n.inputs["Detail"].default_value = 3.0
    l.new(tex.outputs["Object"], mot_n.inputs["Vector"])
    mot = n.new("ShaderNodeMapRange")
    mot.inputs["From Min"].default_value = 0.3; mot.inputs["From Max"].default_value = 0.7
    mot.inputs["To Min"].default_value = 0.80; mot.inputs["To Max"].default_value = 1.18
    l.new(mot_n.outputs["Fac"], mot.inputs["Value"])
    c_mot = n.new("ShaderNodeVectorMath"); c_mot.operation = "SCALE"
    l.new(c_grime.outputs[2], c_mot.inputs[0]); l.new(mot.outputs["Result"], c_mot.inputs["Scale"])
    # Dust: settles on up-facing surfaces, in patches.
    dust_n = n.new("ShaderNodeTexNoise"); dust_n.inputs["Scale"].default_value = 35.0; dust_n.inputs["Detail"].default_value = 10.0
    l.new(tex.outputs["Object"], dust_n.inputs["Vector"])
    dust_r = n.new("ShaderNodeMapRange")
    dust_r.inputs["From Min"].default_value = 0.5; dust_r.inputs["From Max"].default_value = 0.72
    l.new(dust_n.outputs["Fac"], dust_r.inputs["Value"])
    nsep = n.new("ShaderNodeSeparateXYZ"); l.new(geo.outputs["Normal"], nsep.inputs[0])
    up = n.new("ShaderNodeMapRange")
    up.inputs["From Min"].default_value = 0.2; up.inputs["From Max"].default_value = 0.9
    up.inputs["To Min"].default_value = 0.25; up.inputs["To Max"].default_value = 1.0
    l.new(nsep.outputs["Z"], up.inputs["Value"])
    dust = n.new("ShaderNodeMath"); dust.operation = "MULTIPLY"
    l.new(dust_r.outputs["Result"], dust.inputs[0]); l.new(up.outputs["Result"], dust.inputs[1])
    dust_f = n.new("ShaderNodeMath"); dust_f.operation = "MULTIPLY"; dust_f.inputs[1].default_value = 0.22
    l.new(dust.outputs[0], dust_f.inputs[0])
    c_dust = n.new("ShaderNodeMix"); c_dust.data_type = "RGBA"
    c_dust.inputs[7].default_value = (0.11, 0.105, 0.095, 1)
    l.new(dust_f.outputs[0], c_dust.inputs["Factor"]); l.new(c_mot.outputs["Vector"], c_dust.inputs[6])
    color_out = c_dust.outputs[2]
    metal_out = None
    rough_val = n.new("ShaderNodeValue"); rough_val.outputs[0].default_value = rough
    r_mix = n.new("ShaderNodeMath"); r_mix.operation = "ADD"; r_mix.use_clamp = True
    l.new(rough_val.outputs[0], r_mix.inputs[0])
    gr = n.new("ShaderNodeMath"); gr.operation = "MULTIPLY"; gr.inputs[1].default_value = 0.18
    l.new(grime.outputs["Result"], gr.inputs[0]); l.new(gr.outputs[0], r_mix.inputs[1])
    # Roughness break-up: handling polish and dull patches, so flats don't read as one sheen.
    rn = n.new("ShaderNodeTexNoise"); rn.inputs["Scale"].default_value = 18.0; rn.inputs["Detail"].default_value = 8.0
    rn.inputs["Roughness"].default_value = 0.65
    l.new(tex.outputs["Object"], rn.inputs["Vector"])
    rv = n.new("ShaderNodeMapRange")
    rv.inputs["To Min"].default_value = -0.18; rv.inputs["To Max"].default_value = 0.10
    l.new(rn.outputs["Fac"], rv.inputs["Value"])
    r_var = n.new("ShaderNodeMath"); r_var.operation = "ADD"; r_var.use_clamp = True
    l.new(r_mix.outputs[0], r_var.inputs[0]); l.new(rv.outputs["Result"], r_var.inputs[1])
    rv2 = n.new("ShaderNodeMapRange")                      # panel-scale variation, shared with the mottling
    rv2.inputs["To Min"].default_value = -0.08; rv2.inputs["To Max"].default_value = 0.08
    l.new(mot_n.outputs["Fac"], rv2.inputs["Value"])
    r_var2 = n.new("ShaderNodeMath"); r_var2.operation = "ADD"; r_var2.use_clamp = True
    l.new(r_var.outputs[0], r_var2.inputs[0]); l.new(rv2.outputs["Result"], r_var2.inputs[1])
    dust_rough = n.new("ShaderNodeMath"); dust_rough.operation = "MULTIPLY"; dust_rough.inputs[1].default_value = 0.14
    l.new(dust.outputs[0], dust_rough.inputs[0])
    r_var3 = n.new("ShaderNodeMath"); r_var3.operation = "ADD"; r_var3.use_clamp = True
    l.new(r_var2.outputs[0], r_var3.inputs[0]); l.new(dust_rough.outputs[0], r_var3.inputs[1])
    rough_out = r_var3.outputs[0]

    if bare is not None:
        wear_sum = n.new("ShaderNodeMath"); wear_sum.operation = "MAXIMUM"
        l.new(wg.outputs[0], wear_sum.inputs[0]); l.new(scr.outputs["Result"], wear_sum.inputs[1])
        c_bare = n.new("ShaderNodeMix"); c_bare.data_type = "RGBA"
        c_bare.inputs[7].default_value = (*bare, 1)
        l.new(wear_sum.outputs[0], c_bare.inputs["Factor"]); l.new(color_out, c_bare.inputs[6])
        color_out = c_bare.outputs[2]
        m_mix = n.new("ShaderNodeMapRange")
        m_mix.inputs["From Min"].default_value = 0.5       # partly worn finish stays dielectric
        m_mix.inputs["To Min"].default_value = metallic; m_mix.inputs["To Max"].default_value = 1.0
        l.new(wear_sum.outputs[0], m_mix.inputs["Value"])
        metal_out = m_mix.outputs["Result"]
        r_w = n.new("ShaderNodeMix"); r_w.data_type = "FLOAT"
        r_w.inputs[3].default_value = 0.45
        l.new(wear_sum.outputs[0], r_w.inputs["Factor"]); l.new(rough_out, r_w.inputs[2])
        rough_out = r_w.outputs[0]
    else:
        mv = n.new("ShaderNodeValue"); mv.outputs[0].default_value = metallic
        metal_out = mv.outputs[0]
        if cat == "polymer":
            # Stipple texture on polymer, carried into the normal bake as bump.
            st = n.new("ShaderNodeTexVoronoi"); st.inputs["Scale"].default_value = 900.0
            l.new(tex.outputs["Object"], st.inputs["Vector"])
            bump = n.new("ShaderNodeBump"); bump.inputs["Strength"].default_value = 0.25
            bump.inputs["Distance"].default_value = 0.0002
            l.new(st.outputs["Distance"], bump.inputs["Height"])
            # Grip checkering: crossed diagonal grooves, 1.8 mm pitch, only where the part asks for it.
            ck = n.new("ShaderNodeAttribute"); ck.attribute_type = "GEOMETRY"; ck.attribute_name = "checker"
            waves = []
            for vz in (1.0, -1.0):
                d = n.new("ShaderNodeVectorMath"); d.operation = "DOT_PRODUCT"
                d.inputs[1].default_value = (0.0, 0.7071, 0.7071 * vz)
                l.new(tex.outputs["Object"], d.inputs[0])
                k = n.new("ShaderNodeMath"); k.operation = "MULTIPLY"; k.inputs[1].default_value = 2 * math.pi / 0.0018
                l.new(d.outputs["Value"], k.inputs[0])
                sn_ = n.new("ShaderNodeMath"); sn_.operation = "SINE"
                l.new(k.outputs[0], sn_.inputs[0])
                waves.append(sn_)
            mx = n.new("ShaderNodeMath"); mx.operation = "MINIMUM"
            l.new(waves[0].outputs[0], mx.inputs[0]); l.new(waves[1].outputs[0], mx.inputs[1])
            ckh = n.new("ShaderNodeMath"); ckh.operation = "MULTIPLY"
            l.new(mx.outputs[0], ckh.inputs[0]); l.new(ck.outputs["Fac"], ckh.inputs[1])
            bump2 = n.new("ShaderNodeBump"); bump2.inputs["Strength"].default_value = 1.0
            bump2.inputs["Distance"].default_value = 0.0005
            l.new(ckh.outputs[0], bump2.inputs["Height"]); l.new(bump.outputs["Normal"], bump2.inputs["Normal"])
            l.new(bump2.outputs["Normal"], bsdf.inputs["Normal"])

    l.new(color_out, bsdf.inputs["Base Color"])
    l.new(metal_out, bsdf.inputs["Metallic"])
    l.new(rough_out, bsdf.inputs["Roughness"])
    l.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    # Kept for the metallic bake: emission carries the metallic value.
    l.new(metal_out, emit.inputs["Color"])
    m["_metal_socket"] = 0
    return m


MATS = {cat: make_material(cat) for cat in PALETTE}
for o, cat in highs + lows:
    o.data.materials.clear()
    o.data.materials.append(MATS[cat])


def join(objs, name):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()
    o = bpy.context.active_object
    o.name = name
    return o


# Explode for the bake: every low/high pair is moved to its own place so bake rays can only hit
# the part's own high poly. A vertex attribute remembers the part so the low can be put back.
CONTACT = ("magwell", "magazine", "mag_floorplate", "pin", "flash_hider", "fsb", "ch_", "mag_release",
           "selector", "bolt_catch", "trigger", "rail_upper", "ras_top", "ras_bottom", "brass", "dust_cover")
EXPLODE = 0.4
for i, ((lo, _), (hi, _)) in enumerate(zip(lows, highs)):
    for o in (lo, hi):
        pid = o.data.attributes.new("part_id", "INT", "POINT")
        pid.data.foreach_set("value", [i] * len(o.data.vertices))
        wb = o.data.attributes.new("wear_boost", "FLOAT", "POINT")
        wb.data.foreach_set("value", [1.6 if lo.name.startswith(CONTACT) or "pin" in lo.name else 0.8] * len(o.data.vertices))
        ckr = o.data.attributes.new("checker", "FLOAT", "POINT")
        ckr.data.foreach_set("value", [1.0 if lo.name == "grip" else 0.0] * len(o.data.vertices))
        o.location.x += i * EXPLODE

_cost = sorted(((sum(len(p.vertices) - 2 for p in o.data.polygons), o.name) for o, _ in lows), reverse=True)
print("[corvin] heaviest low parts:", _cost[:14])
lows_names = [o.name for o, _ in lows]
high = join([o for o, _ in highs], NAME + "_high")
low = join([o for o, _ in lows], NAME + "_LOD0")

# Weighted normals on the low so chamfers shade flat faces correctly.
wn = low.modifiers.new("wn", "WEIGHTED_NORMAL")
wn.keep_sharp = True
bpy.context.view_layer.objects.active = low
bpy.ops.object.modifier_apply(modifier=wn.name)

# UVs: one set, uniform texel density.
bpy.ops.object.select_all(action="DESELECT")
low.select_set(True)
bpy.context.view_layer.objects.active = low
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.uv.smart_project(angle_limit=math.radians(60), island_margin=0.004, scale_to_bounds=False)
bpy.ops.uv.pack_islands(margin=0.004, rotate=True)
bpy.ops.object.mode_set(mode="OBJECT")


def tris(o):
    return sum(len(p.vertices) - 2 for p in o.data.polygons)


print("[corvin] LOD0 triangles:", tris(low), "high:", tris(high))
assert tris(low) <= 15000, "LOD0 over the 15k triangle budget"

# ----------------------------------------------------------------------------- bake


def new_image(name, color_space, fill=(0, 0, 0, 1)):
    img = bpy.data.images.new(name, SIZE, SIZE, alpha=False, float_buffer=False)
    img.generated_color = fill
    img.colorspace_settings.name = color_space
    return img


def set_bake_target(img):
    for mat in MATS.values():
        nt = mat.node_tree
        node = nt.nodes.get("BAKE_TARGET") or nt.nodes.new("ShaderNodeTexImage")
        node.name = "BAKE_TARGET"
        node.image = img
        nt.nodes.active = node


def output_emission(on):
    for mat in MATS.values():
        nt = mat.node_tree
        out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL")
        src = nt.nodes["BAKE_EMIT"].outputs[0] if on else next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED").outputs[0]
        nt.links.new(src, out.inputs["Surface"])


bake = scene.render.bake
bake.margin = 24
bake.margin_type = "EXTEND"


def run_bake(kind, img, selected_to_active=False, pass_filter=None):
    set_bake_target(img)
    bpy.ops.object.select_all(action="DESELECT")
    if selected_to_active:
        high.select_set(True)
    low.select_set(True)
    bpy.context.view_layer.objects.active = low
    bake.use_selected_to_active = selected_to_active
    bake.cage_extrusion = 0.0015
    bake.max_ray_distance = 0.008      # parts are exploded, so a long ray can only reach its own high
    kw = {"type": kind}
    if pass_filter:
        kw["pass_filter"] = pass_filter
    bpy.ops.object.bake(**kw)


img_color = new_image(NAME + "_BaseColor", "sRGB")
img_rough = new_image(NAME + "_Rough", "Non-Color", (0.8, 0.8, 0.8, 1))   # unused texels stay matte in the mips
img_metal = new_image(NAME + "_Metal", "Non-Color")
img_ao = new_image(NAME + "_Occlusion", "Non-Color", (1, 1, 1, 1))
img_normal = new_image(NAME + "_Normal", "Non-Color", (0.5, 0.5, 1, 1))

# Every map comes from the high poly, so wear and grime follow the real bevels and recesses.
run_bake("DIFFUSE", img_color, selected_to_active=True, pass_filter={"COLOR"})
run_bake("ROUGHNESS", img_rough, selected_to_active=True)
output_emission(True)
run_bake("EMIT", img_metal, selected_to_active=True)
output_emission(False)
run_bake("AO", img_ao, selected_to_active=True)
run_bake("NORMAL", img_normal, selected_to_active=True)

# Put the low back together.
_pid = np.empty(len(low.data.vertices), dtype=np.int32)
low.data.attributes["part_id"].data.foreach_get("value", _pid)
_co = np.empty(len(low.data.vertices) * 3, dtype=np.float32)
low.data.vertices.foreach_get("co", _co)
_co = _co.reshape(-1, 3)
_co[:, 0] -= _pid * EXPLODE
low.data.vertices.foreach_set("co", _co.ravel())
low.data.update()

# Bake health: a tangent-space normal that points sideways or inwards means the ray hit the wrong surface.
_n = np.empty(SIZE * SIZE * 4, dtype=np.float32)
img_normal.pixels.foreach_get(_n)
_bad = float((_n.reshape(-1, 4)[:, 2] < 0.63).mean())
print("[corvin] bake health: %.2f%% of normal texels with blue below 0.63" % (_bad * 100))
_nz = _n.reshape(SIZE, SIZE, 4)[:, :, 2]
_uv = low.data.uv_layers.active.data
_stat = {}
for poly in low.data.polygons:
    u = sum(_uv[k].uv[0] for k in poly.loop_indices) / poly.loop_total
    v = sum(_uv[k].uv[1] for k in poly.loop_indices) / poly.loop_total
    part = lows_names[int(_pid[poly.vertices[0]])]
    b = _nz[min(SIZE - 1, int(v * SIZE)), min(SIZE - 1, int(u * SIZE))] < 0.63
    t = _stat.setdefault(part, [0.0, 0.0])
    t[0] += poly.area * b
    t[1] += poly.area
print("[corvin] worst bake parts:", sorted(((round(a / max(t, 1e-9), 2), round(a * 1e4, 1), k) for k, (a, t) in _stat.items()
                                            if a > 0), key=lambda x: -x[1])[:16])
# The texel figure includes the padding between islands; the surface-area figure is the real test.
_bad_area = sum(a for a, _ in _stat.values()) / sum(t for _, t in _stat.values())
print("[corvin] bake health by surface area: %.2f%% bad" % (_bad_area * 100))
assert _bad_area < 0.02, "normal bake hit wrong surfaces"


def pixels(img):
    a = np.empty(SIZE * SIZE * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(SIZE, SIZE, 4)


def save(img, path):
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()


save(img_color, os.path.join(OUT_DIR, NAME + "_BaseColor.png"))
save(img_normal, os.path.join(OUT_DIR, NAME + "_Normal.png"))
save(img_ao, os.path.join(OUT_DIR, NAME + "_Occlusion.png"))

# URP Lit metallic map: R = metallic, A = smoothness.
ms = np.zeros((SIZE, SIZE, 4), dtype=np.float32)
ms[..., 0] = pixels(img_metal)[..., 0]
ms[..., 1] = ms[..., 0]
ms[..., 2] = ms[..., 0]
ms[..., 3] = 1.0 - pixels(img_rough)[..., 0]
img_ms = bpy.data.images.new(NAME + "_MetallicSmoothness", SIZE, SIZE, alpha=True)
img_ms.colorspace_settings.name = "Non-Color"
img_ms.pixels.foreach_set(ms.ravel())
save(img_ms, os.path.join(OUT_DIR, NAME + "_MetallicSmoothness.png"))

# ----------------------------------------------------------------------------- final material, LODs, export

final = bpy.data.materials.new(NAME)
final.use_nodes = True
nt = final.node_tree
bsdf = nt.nodes["Principled BSDF"]


def tex_node(img, color_space):
    t = nt.nodes.new("ShaderNodeTexImage")
    t.image = img
    img.colorspace_settings.name = color_space
    return t


t_c = tex_node(img_color, "sRGB")
nt.links.new(t_c.outputs[0], bsdf.inputs["Base Color"])
nt.links.new(tex_node(img_metal, "Non-Color").outputs[0], bsdf.inputs["Metallic"])
nt.links.new(tex_node(img_rough, "Non-Color").outputs[0], bsdf.inputs["Roughness"])
nm = nt.nodes.new("ShaderNodeNormalMap")
nt.links.new(tex_node(img_normal, "Non-Color").outputs[0], nm.inputs["Color"])
nt.links.new(nm.outputs[0], bsdf.inputs["Normal"])

low.data.materials.clear()
low.data.materials.append(final)
# Triangulate so the exported tangent space matches the one the normal map was baked against.
tri = low.modifiers.new("tri", "TRIANGULATE")
tri.keep_custom_normals = True
bpy.context.view_layer.objects.active = low
bpy.ops.object.modifier_apply(modifier=tri.name)
bpy.data.objects.remove(high, do_unlink=True)

lods = [low]
for i, ratio in ((1, 0.5), (2, 0.22)):
    d = duplicate(low, "")
    d.name = "%s_LOD%d" % (NAME, i)
    dm = d.modifiers.new("dec", "DECIMATE")
    dm.ratio = ratio
    dm.use_collapse_triangulate = True
    bpy.context.view_layer.objects.active = d
    bpy.ops.object.modifier_apply(modifier=dm.name)
    lods.append(d)
for o in lods:
    o.data.name = o.name
    print("[corvin] %s triangles: %d" % (o.name, tris(o)))

# ----------------------------------------------------------------------------- 1:1 check against the spec

ys = [v.co.y for v in low.data.vertices]
zs = [v.co.z for v in low.data.vertices]
DIMS = {
    "overall": (max(ys) - min(ys)) * 1000.0,
    "barrel": 368.3,  # modelled directly from the spec value: bolt face to muzzle
    "height": (max(zs) - min(zs)) * 1000.0,
    "muzzle_y": max(ys) * 1000.0,
}
print("[corvin] overall %.1f mm (spec 757 collapsed .. 838 extended), height %.1f mm" % (DIMS["overall"], DIMS["height"]))
assert 757.0 <= DIMS["overall"] <= 838.0, "overall length outside the real stock travel"

bpy.ops.object.select_all(action="DESELECT")
for o in lods:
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

# ----------------------------------------------------------------------------- turntable

if RENDER:
    for o in lods[1:]:
        o.hide_render = True
    # The mesh is authored mirrored for Unity (Blender -X becomes Unity +X, the weapon's right).
    # Mirror it back for review so the renders show what the player sees.
    flip = bpy.data.objects.new("review_flip", None)
    bpy.context.collection.objects.link(flip)
    lods[0].parent = flip
    flip.scale = (-1, 1, 1)
    # Lighting: a neutral studio HDRI at low strength for reflections, a dark neutral
    # backdrop for the camera, AgX with contrast so dark finishes read as dark.
    world = bpy.data.worlds.new("review")
    world.use_nodes = True
    wn, wl = world.node_tree.nodes, world.node_tree.links
    bg = wn["Background"]
    hdri = os.path.join(bpy.utils.system_resource("DATAFILES"), "studiolights", "world", "studio.exr")
    env = wn.new("ShaderNodeTexEnvironment")
    env.image = bpy.data.images.load(hdri)
    wl.new(env.outputs["Color"], bg.inputs["Color"])
    bg.inputs["Strength"].default_value = 0.35
    backdrop = wn.new("ShaderNodeBackground")
    backdrop.inputs["Color"].default_value = (0.045, 0.046, 0.048, 1)
    lp = wn.new("ShaderNodeLightPath")
    mix = wn.new("ShaderNodeMixShader")
    wl.new(lp.outputs["Is Camera Ray"], mix.inputs[0])
    wl.new(bg.outputs[0], mix.inputs[1])
    wl.new(backdrop.outputs[0], mix.inputs[2])
    wl.new(mix.outputs[0], wn["World Output"].inputs["Surface"])
    scene.world = world
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.exposure = -0.7      # dark finishes: expose for the highlights, as a product photo does
    for look in ("AgX - Medium High Contrast", "Medium High Contrast"):
        try:
            scene.view_settings.look = look
            break
        except TypeError:
            pass

    def light(loc, energy, size):
        d = bpy.data.lights.new("l", "AREA")
        d.energy = energy
        d.size = size
        o = bpy.data.objects.new("l", d)
        o.location = loc
        bpy.context.collection.objects.link(o)
        o.rotation_euler = (Vector((0, 0, 0)) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()

    light((0.9, -0.5, 1.1), 48, 1.4)    # key, high and soft
    light((-1.0, 0.4, 0.5), 10, 1.8)    # fill
    light((0.1, 1.2, 0.6), 45, 0.6)     # rim from the muzzle side

    cam_data = bpy.data.cameras.new("cam")
    cam_data.lens = 55
    cam = bpy.data.objects.new("cam", cam_data)
    bpy.context.collection.objects.link(cam)
    scene.camera = cam
    scene.render.resolution_x = 2560
    scene.render.resolution_y = 1440
    scene.cycles.samples = 128
    scene.cycles.use_denoising = True
    scene.render.image_settings.file_format = "JPEG"
    scene.render.image_settings.quality = 88
    target = Vector((0, 0.078, -0.028))
    views = {
        "right": Vector((1.5, 0.078, -0.028)),
        "left_front": Vector((-0.95, 0.95, 0.3)),
        "right_rear": Vector((0.95, -0.85, 0.3)),
        "top": Vector((0.02, 0.078, 1.5)),
    }
    for name, loc in views.items():
        cam.location = loc
        cam.rotation_euler = (target - loc).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = os.path.join(REVIEW_DIR, "%s_%s.jpg" % (NAME.lower(), name))
        bpy.ops.render.render(write_still=True)

if RENDER:
    # Measurement sheet: true orthographic right side, 1:1 proportions, dimension lines vs the spec.
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = 0.95
    cam.location = Vector((1.5, 0.078, -0.01))
    cam.rotation_euler = (Vector((0, 0.078, -0.01)) - cam.location).to_track_quat("-Z", "Y").to_euler()

    # Clean orthographic silhouettes (transparent background) for 1:1 overlays on reference photos,
    # with a sidecar giving the pixel positions of the muzzle tip and butt rear on the bore line.
    import json
    scene.render.resolution_x = 2400
    scene.render.resolution_y = 1100
    scene.render.film_transparent = True
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    px_per_m = 2400 / 0.95
    sidecar = {}
    for side, sx in (("right", 1.0), ("left", -1.0)):
        cam.location = Vector((1.5 * sx, 0.078, -0.01))
        cam.rotation_euler = (Vector((0, 0.078, -0.01)) - cam.location).to_track_quat("-Z", "Y").to_euler()
        path = os.path.join(REVIEW_DIR, "%s_ortho_%s.png" % (NAME.lower(), side))
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)

        def to_px(y, z):
            # Right view: +y (muzzle) to the right. Left view: mirrored.
            return (1200 + sx * (y - 0.078) * px_per_m, 550 - (z + 0.01) * px_per_m)

        bore = M(BORE_Z_MM)
        sidecar[side] = {"image": os.path.basename(path), "muzzle": to_px(max(ys), bore),
                         "butt": to_px(min(ys), bore), "px_per_mm": px_per_m / 1000.0}
    with open(os.path.join(REVIEW_DIR, "%s_ortho.json" % NAME.lower()), "w") as f:
        json.dump(sidecar, f, indent=2)
    scene.render.film_transparent = False
    scene.render.image_settings.file_format = "JPEG"
    scene.render.image_settings.color_mode = "RGB"
    cam.location = Vector((1.5, 0.078, -0.01))
    cam.rotation_euler = (Vector((0, 0.078, -0.01)) - cam.location).to_track_quat("-Z", "Y").to_euler()

    ink = bpy.data.materials.new("ink")
    ink.use_nodes = True
    ink.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.9, 0.9, 0.9, 1)
    ink.node_tree.nodes["Principled BSDF"].inputs["Emission Color"].default_value = (1, 1, 1, 1)
    ink.node_tree.nodes["Principled BSDF"].inputs["Emission Strength"].default_value = 1.5

    def dim_line(y0, y1, z, label):
        bpy.ops.mesh.primitive_cube_add(size=1, location=(0.06, (y0 + y1) / 2, z))
        ln = bpy.context.active_object
        ln.scale = (0.001, y1 - y0, 0.0012)
        ln.data.materials.append(ink)
        for yy in (y0, y1):
            bpy.ops.mesh.primitive_cube_add(size=1, location=(0.06, yy, z))
            tk = bpy.context.active_object
            tk.scale = (0.001, 0.0012, 0.014)
            tk.data.materials.append(ink)
        bpy.ops.object.text_add(location=(0.06, (y0 + y1) / 2, z + 0.008), rotation=(math.radians(90), 0, math.radians(90)))
        tx = bpy.context.active_object
        tx.data.body = label
        tx.data.size = 0.016
        tx.data.align_x = "CENTER"
        tx.data.materials.append(ink)

    y_min, y_max = min(ys), max(ys)
    bolt = (BOLT_FACE) / 1000.0
    dim_line(y_min, y_max, -0.205, "OVERALL %.0f mm   (spec 757 - 838, stock travel)" % DIMS["overall"])
    dim_line(bolt, bolt + 0.3683, 0.125, "BARREL 368.3 mm / 14.5 in   (spec 14.5 in)")
    dim_line(M(RAS0), M(RAS1), 0.095, "RAS %.0f mm   (photo-traced)" % (RAS1 - RAS0))
    scene.render.resolution_x = 2400
    scene.render.resolution_y = 1100
    scene.render.filepath = os.path.join(REVIEW_DIR, "%s_measurements.jpg" % NAME.lower())
    bpy.ops.render.render(write_still=True)

print("[corvin] done:", OUT_DIR)

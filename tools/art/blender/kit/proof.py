"""
Proof parts for the kit and hp_sdf: real parts of the first two weapons, built with the library
and rendered for review (matcap for form, PBR studio for the finish). This is also the worked
example for the v2 weapon builders.

    <blender python> -I tools/art/blender/kit/proof.py <stage[,stage...]> <out dir> [--voxel 0.15]
        [--samples 48] [--size 1600x1000] [--views a,b] [--no-render] [--save-blend]

stages:
  receiver  M4-pattern lower and upper receivers (CorvinAR7 pack frame): magazine-well flare,
            forward-assist boss, brass deflector, mag-release fence, bolt-catch ears, trigger-guard
            ears, pins from the kit, rail from the kit, port
  slide     M9-pattern slide (WaspVK9 pack): open top, nose, 18 slanted serrations as geometry,
            rear and front sights, extractor, safety drum bore
  rail      MIL-STD-1913 rail section, accessory-slot panel, QD cup
  pins      the fastener set
  turned    castle nut, A2-pattern birdcage, barrel with launcher groove and crown, thread rings
  patterns  checkering, knurl, stipple and serration floaters
  sheet     bent shell with pressed rib, weld bead, rivet row; drafted moulded panel with parting
            line and stipple panel
  lowpoly   the lower receiver's low-poly cage (chamfered, weighted normals) with health numbers
  chain     the v2 chain on the receiver halves: lows to the allocated budget, UVs at 8 px/mm, the
            receiver highs (--highs <receiver.blend>) decimated, a bake scene and an FBX + rig for
            bake_masks.py, compose.py and gate v2 [--name CorvinAR7] [--budget 6000] [--atlas 4096]
            [--px-per-mm 8] [--decimate-ratio 0.2]

Frames: the receiver uses the CorvinAR7 pack frame (mm, x right, y forward, z up from the bore);
the slide the WaspVK9 pack frame converted to x right, y forward (X), z up from the bore.
"""
import json
import math
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))

import bpy  # noqa: E402
from mathutils import Matrix, Vector  # noqa: E402

bpy.ops.wm.read_factory_settings(use_empty=True)

import hp_sdf as H  # noqa: E402
from kit import core, fasteners, moulded, patterns, rails, review, sheet, turned  # noqa: E402

args = sys.argv[1:]


def opt(flag, default):
    return args[args.index(flag) + 1] if flag in args else default


STAGE_LIST = args[0].split(",")
STAGE = STAGE_LIST[0]
OUT = os.path.abspath(args[1])
VOXEL = float(opt("--voxel", 0.15))
SAMPLES = int(opt("--samples", 48))
VIEWS = opt("--views", "")
RENDER = "--no-render" not in args
SIZE = tuple(int(v) for v in opt("--size", "1600x1000").split("x"))
os.makedirs(OUT, exist_ok=True)
T0 = time.time()
STATS = {"stage": STAGE, "voxel": VOXEL, "parts": {}}


def log(*a):
    print("[proof %s %6.1fs]" % (STAGE, time.time() - T0), *a, flush=True)


def record(name, obj, info=None):
    h = core.health(obj)
    d = dict(h)
    if info:
        d.update(info)
    lo, hi = core.bbox(obj)
    d["bbox_mm"] = [[round(float(v), 2) for v in lo], [round(float(v), 2) for v in hi]]
    STATS["parts"][name] = d
    log(name, json.dumps(d))


def shots(objs, views, finish="anod_hardcoat", materials=None, prefix=None, size=(1600, 1000)):
    """views: [(name, target, direction, width_mm, ortho)] -> matcap and studio renders."""
    if not RENDER:
        return
    prefix = prefix or STAGE
    wanted = set(VIEWS.split(",")) if VIEWS else None
    if size == (1600, 1000):
        size = SIZE
    for name, target, direction, width, ortho in views:
        if wanted and name not in wanted:
            continue
        review.scene(*size, samples=SAMPLES)
        review.matcap(objs)
        review.camera(target, direction, width_mm=width, ortho=ortho, lens=60.0)
        review.render(os.path.join(OUT, "%s_%s_matcap.png" % (prefix, name)))
        review.scene(*size, samples=SAMPLES)
        review.studio(objs, finish, materials)
        review.camera(target, direction, width_mm=width, ortho=ortho, lens=60.0)
        review.render(os.path.join(OUT, "%s_%s_studio.png" % (prefix, name)))
        log("rendered", name)


def cyl_x(name, r, x0, x1, y, z, segs=64):
    """Cylinder along x through (y, z)."""
    return core.cylinder(name, r, x0, x1, segs, "x", (y, z))


def rbox(name, x0, x1, y0, y1, z0, z1, r, n=6):
    """Box with its four vertical (z) edges rounded r."""
    return core.prism(name, core.rrect(x0, x1, y0, y1, r, n), z0, z1, "z")


# ============================================================================= receiver (CorvinAR7)

PARTING = -10.6                     # upper / lower parting line over the bore (rectified photo)
TAKEDOWN = (-50.97, -16.1)          # (y, z) pin centres from the pack
PIVOT = (114.17, -15.28)
SELECTOR = (-30.14, -27.08)
HAMMER = (19.72, -24.79)
TRIGGER = (-0.83, -31.74)
MAG_REL = (35.14, -26.88)
TG_FRONT = (37.5, -70.4)            # trigger-guard front roll pin (photo)
BC_PIN = (-12.8, -15.5)             # bolt-catch roll pin axis (x, z), along y
W_FCG, W_MW, W_FLARE = 11.2, 13.2, 14.3   # half widths: fire-control section, magazine well, flare lip
LOWER_REAR, TOWER_FRONT = -81.3, -77.0
UPPER_REAR, UPPER_REAR_TOP, UPPER_FRONT = -77.0, -81.3, 114.72
RT = 31.65                          # rail top over the bore
FA_AXIS = (16.5, 12.5)              # forward-assist axis (x, z), parallel to y; the button stands to x 24
MOUTH = ((41.5, -67.9), (111.7, -57.4))   # magazine-well mouth line (y, z), rear to front


def lower_side(n=6, arc_n=16):
    a = math.degrees(math.asin((PARTING - PIVOT[1]) / 6.3))      # the lug circle meets the parting line
    lug = core.arc(PIVOT, 6.3, -112.0, a, arc_n)
    pts = [(LOWER_REAR, PARTING), (LOWER_REAR, -33.0, 1.0), (-73.0, -34.5, 4.0), (-64.0, -43.0, 4.0), (108.0, -43.0),
           (108.0, -22.0, 1.5)] + lug[:-1] + [(lug[-1][0], lug[-1][1], 1.0)]
    return core.rounded(pts, n)


def lower_top(n=4):
    half = [(-82.0, W_FCG), (24.0, W_FCG, 0.8), (24.0, W_MW, 0.8), (108.0, W_MW), (108.0, 6.3, 1.5), (122.0, 6.3)]
    return core.rounded(half + [(y, -x, *r) for (y, x, *r) in half[::-1]], n)


def mouth_frame():
    (y0, z0), (y1, z1) = MOUTH
    th = math.atan2(z1 - z0, y1 - y0)
    return Matrix.Translation((0.0, y0, z0)) @ Matrix.Rotation(th, 4, "X"), th


def magwell_shells(n=8):
    """The magazine well's flared section swept along the slanted mouth, and its side outline."""
    M, th = mouth_frame()
    sec = core.rounded([(-W_FLARE, 0.0, 0.7), (W_FLARE, 0.0, 0.7), (W_FLARE, 1.9, 1.4), (W_MW, 6.0, 4.5), (W_MW, 90.0),
                        (-W_MW, 90.0), (-W_MW, 6.0, 4.5), (-W_FLARE, 1.9, 1.4)], n)
    mw = core.transform(core.prism("mw_sec", sec, -12.0, 85.0, "y"), M)
    side = core.rounded([(33.6, -12.0), (108.0, -12.0), (108.0, -49.0, 5.0), (111.6, -55.8, 1.2), (113.0, -66.0), (33.6, -80.0)], n)
    return mw, core.prism("mw_side", side, -40, 40, "x"), th


def lower_receiver():
    """The lower receiver as one SDF expression (pins and controls are separate shells)."""
    body = H.intersect(H.mesh(core.prism("lw_side", lower_side(), -40, 40, "x")),
                       H.mesh(core.prism("lw_top", [(x, y) for (y, x) in lower_top()], -150, 60, "z")), fillet=1.0)
    # buffer tower: the ring the receiver extension threads into (its rear face is under the end plate)
    body = H.union(body, H.mesh(core.cylinder("tower", 17.5, LOWER_REAR, TOWER_FRONT, 128, "y")), fillet=1.2)

    # magazine well: the flared section swept along the slanted mouth, cut by the side outline
    mw, mw_side, _ = magwell_shells()
    block = H.intersect(H.mesh(mw), H.mesh(mw_side), fillet=0.8)
    lower = H.union(body, block)                     # plain: they share the magazine-well walls

    # trigger-guard ears: the front pair round the roll pin, the rear lug
    ear_f = core.prism("tg_ear_f", [(33.9, -62.0), (41.1, -62.0)] + core.arc(TG_FRONT, 3.6, 0.0, -180.0, 12), -6.8, 6.8, "x")
    ear_r = core.prism("tg_ear_r", core.rounded([(-21.5, -40.0), (-12.8, -40.0), (-12.8, -76.0, 3.0), (-21.5, -76.0, 3.0)]), -4.8, 4.8, "x")
    lower = H.union(lower, H.mesh(ear_f), H.mesh(ear_r), fillet=1.6)

    # cuts: magazine well with its mouth chamfer, fire-control pocket, trigger slot, buffer bore, the
    # gap between the guard ears, the magazine-release recess (right) and the bolt-catch recess (left)
    well = rbox("mw_cav", -11.45, 11.45, 36.6, 105.6, -95.0, 30.0, 2.5)
    M, th = mouth_frame()
    c = 1.25
    y0, y1 = (36.6 - MOUTH[0][0]) / math.cos(th), (105.6 - MOUTH[0][0]) / math.cos(th)
    funnel = core.loft("funnel", [(-6.0, core.rrect(-11.45 - c, 11.45 + c, y0 - c, y1 + c, 2.5 + c, 6)),
                                  (0.0, core.rrect(-11.45 - c, 11.45 + c, y0 - c, y1 + c, 2.5 + c, 6)),
                                  (c, core.rrect(-11.45, 11.45, y0, y1, 2.5, 6)), (6.0, core.rrect(-11.45, 11.45, y0, y1, 2.5, 6))])
    core.transform(funnel, M)
    fcg = H.edge_break(H.mesh(rbox("fcg", -8.1, 8.1, -47.0, 33.0, -38.5, 30.0, 2.0)), 1.2)
    slot = rbox("tslot", -3.4, 3.4, -6.0, 21.0, -60.0, -30.0, 1.4)
    buffer = core.cylinder("buffer", 14.6, -95.0, -76.5, 96, "y")
    ear_gap = core.box("ear_gap", -2.7, 2.7, 30.0, 45.0, -80.0, -61.0)
    rpocket = H.edge_break(H.mesh(core.box("rel_pocket", 12.2, 20.0, 23.0, 46.6, -39.4, -16.6)), 0.6)
    lpocket = H.edge_break(H.mesh(core.box("bc_pocket", -20.0, -12.2, 23.0, 36.0, -27.0, -12.2)), 0.6)
    lower = H.subtract(lower, H.mesh([well, funnel]), fcg, H.mesh([slot, buffer, ear_gap]), rpocket, lpocket)

    # bolt-catch ears on the left, either side of the catch, after the recess
    ears = [core.prism("bc_ear%d" % k, core.rounded([(-10.0, -19.6), (-16.4, -19.6, 3.8), (-16.4, -11.4, 3.8), (-10.0, -11.4)], 8),
                       y, y + 4.0, "y") for k, y in enumerate((19.0, 31.6))]
    lower = H.union(lower, H.mesh(ears), fillet=0.8)

    holes = [cyl_x("h_takedown", 3.2, -30, 30, *TAKEDOWN), cyl_x("h_pivot", 3.2, -30, 30, *PIVOT),
             cyl_x("h_hammer", 1.98, -30, 30, *HAMMER), cyl_x("h_trigger", 1.98, -30, 30, *TRIGGER),
             cyl_x("h_selector", 4.8, -30, 30, *SELECTOR), cyl_x("h_magrel", 4.4, 5.0, 30.0, *MAG_REL),
             cyl_x("h_tgpin", 1.62, -30, 30, *TG_FRONT), core.cylinder("h_bcpin", 1.62, 15.0, 40.0, 32, "y", BC_PIN)]
    lower = H.subtract(lower, H.mesh(holes))               # the 0.3 edge break rounds their rims
    return H.edge_break(lower, 0.3)


def upper_side(n=6, arc_n=12):
    pts = [(UPPER_REAR, PARTING), (107.17, PARTING, 1.5)] + core.arc(PIVOT, 7.0, 180.0, 270.0, arc_n)[1:] + \
          [(UPPER_FRONT, PIVOT[1] - 7.0), (UPPER_FRONT, 40.0), (UPPER_REAR_TOP, 40.0), (UPPER_REAR_TOP, 18.5), (UPPER_REAR, 18.5, 1.0)]
    return core.rounded(pts, n)


def upper_section(n=6):
    return core.rounded([(-13.0, PARTING), (13.0, PARTING), (13.0, 8.5, 3.0), (12.4, 13.2, 2.0), (10.2, 18.4, 1.5), (8.6, 21.4),
                         (-8.6, 21.4), (-10.2, 18.4, 1.5), (-12.4, 13.2, 2.0), (-13.0, 8.5, 3.0)], n)


FA_REAR, FA_TIP = -72.5, -9.5        # forward-assist fairing: rear face, nose tip (rectified photo)


def _taper(y, y0, y1, p):
    """1 before y0, a superellipse fall to 0 at y1 (round noses in side view)."""
    s = min(1.0, max(0.0, (y - y0) / (y1 - y0)))
    return (1.0 - s ** p) ** (1.0 / p)


def _taper_c2(y, y0, y1):
    """Like _taper(p 2.4) but curvature-continuous where the fall starts: s^2.4 has a curvature
    that jumps up from zero (a ring in every reflection, seen in the first fairing renders);
    s^3 (2.45 - 1.45 s) starts with zero curvature and follows the photo's outline as closely."""
    s = min(1.0, max(0.0, (y - y0) / (y1 - y0)))
    return max(0.0, 1.0 - s ** 3 * (2.45 - 1.45 * s)) ** (1.0 / 2.4)


def fa_bottom(y):
    """Where the fairing's flank meets the wall (z): a parabola through the photo's (-72.5, 0),
    (-60, -2.5), (-50, -4.5), (-35, -4), (-22, -2), (-14, 0.5) within 0.9 mm. Smooth, because a
    kinked table shows as creases down the flank."""
    return -4.5 + 0.006 * (y + 45.0) ** 2


def fa_section(y, n=16):
    """Forward-assist housing section (x, z) at y: a crown circle round the canted plunger axis and a
    straight flank from the receiver wall tangent to it (the teardrop the photo shows), closed inside
    the wall. The crown shrinks and the axis leans into the wall towards the blunt nose. The flank
    starts 2 mm inside the wall (x 11) so the loft's corner there never reaches the surface."""
    g = _taper_c2(y, -58.0, FA_TIP)
    ru = 0.3 + 7.0 * g
    cx, zc = 12.0 + 4.5 * g, 12.5 - 0.075 * (y - FA_REAR)      # the tip ends 0.7 inside the wall
    b = zc - (zc - fa_bottom(y)) * _taper(y, -30.0, FA_TIP, 3.0)
    px, pz = 11.0, b
    vx, vz = px - cx, pz - zc
    d = math.hypot(vx, vz)
    a0 = math.atan2(vz, vx) + (math.acos(min(1.0, ru / d)) if d > ru * 1.001 else 0.0)
    a0 = a0 if a0 > -math.pi else a0 + 2 * math.pi
    # the crown top (90 degrees) is always a sample: loft_y starts each ring at its top-most point,
    # and a top sample that changed index between stations sheared the rings (two creases round the
    # housing in the first close-ups)
    angs = [a0 + (math.pi / 2 - a0) * k / n for k in range(n)] + [math.pi / 2 + (math.pi / 2) * k / (n // 2) for k in range(n // 2 + 1)]
    arc = [(cx + ru * math.cos(a), zc + ru * math.sin(a)) for a in angs]
    return core.dedupe([(px, pz)] + arc + [(6.0, zc), (6.0, b)])


def fa_fairing(name="fa_fairing", stations=64, n=24, ring=128):
    ys = [FA_REAR + (FA_TIP - FA_REAR) * (1.0 - (1.0 - k / stations) ** 1.6) for k in range(stations + 1)]
    return H.loft_y(name, [(y, fa_section(y, n)) for y in ys], n=ring)


def deflector(name="deflector", n=6):
    """Brass deflector: a tent in side view at the wall (x 8) lofted to a smaller triangle on the
    outer face, which leans out towards the port (x 14.5 at the rear, 18.5 at the front). The loft
    sides are the lit 'roof' band of the photo, the outer face its dark triangle."""
    wall = core.rounded([(-0.5, 7.0, 1.0), (25.0, 7.0, 1.0), (25.0, 14.0, 2.0), (12.5, 28.5, 3.5), (6.5, 28.5, 3.0), (0.0, 22.0, 2.0)], n)
    face = core.rounded([(1.5, 8.5, 1.5), (21.5, 8.5, 1.0), (22.3, 9.3, 0.5), (11.3, 20.3, 1.5), (10.0, 20.3, 1.5), (2.0, 10.5, 1.2)], n)
    assert len(wall) == len(face)
    o = core.loft(name, [(8.0, wall), (14.5, face)])
    for v in o.data.vertices:                        # loft runs along z with (u, v) = (y, z): turn it to x
        a, u, w = v.co.z, v.co.x, v.co.y
        if a > 10.0:
            a = 14.5 + 4.0 * max(0.0, u) / 22.0
        v.co = (a, u, w)
    o.data.update()
    return o


def bolt_bore(name, y0, y1, n=48):
    """Bolt-carrier bore (r 10.5) opening through the upper's floor as a slot 18 wide: a closed bore
    would leave a 0.1 mm skin over the parting line (z -10.6), which the low poly's bevel clamp and
    the SDF both choke on."""
    a0 = math.degrees(math.atan2(-math.sqrt(10.5 ** 2 - 9.0 ** 2), 9.0))
    sec = [(9.0, -20.0)] + core.arc((0.0, 0.0), 10.5, a0, 180.0 - a0, n) + [(-9.0, -20.0)]
    return core.prism(name, sec, y0, y1, "y")


def upper_receiver():
    body = H.intersect(H.mesh(core.prism("up_sec", upper_section(), UPPER_REAR_TOP - 5, UPPER_FRONT + 5, "y")),
                       H.mesh(core.prism("up_side", upper_side(), -40, 40, "x")), fillet=0.8)
    rail = rails.picatinny(UPPER_REAR_TOP, UPPER_FRONT, phase=-19.78, top_z=RT, base_z=20.4, end_chamfer=1.0, name="up_rail", slots=False)
    up = H.union(body, H.mesh(rail), fillet=0.6)
    up = H.union(up, H.mesh(fa_fairing()), H.edge_break(H.mesh(deflector()), 0.6), fillet=2.4)
    # the front ears straddle the lower's pivot lug
    lug_slot = core.box("lug_slot", -6.6, 6.6, 104.0, 130.0, -40.0, PARTING + 0.4)
    bore = bolt_bore("bolt_bore", UPPER_REAR_TOP - 5, UPPER_FRONT + 5)
    slots = rails.picatinny_slot_cutters(UPPER_REAR_TOP, UPPER_FRONT, -19.78, RT)
    up = H.subtract(up, H.mesh([lug_slot, bore] + slots))
    port = core.prism("port", core.rrect(27.0, 101.0, 2.0, 15.0, 2.0, 6), 0.0, 25.0, "x")
    fa_bore = core.cylinder("fa_bore", 5.6, -80.0, -69.0, 64, "y", FA_AXIS)   # 3.5 deep: the axis cants down past it
    up = H.subtract(up, H.mesh([port, fa_bore]), fillet=0.6)
    up = H.subtract(up, H.mesh(cyl_x("h_pivot_u", 3.2, -30, 30, *PIVOT)))
    return H.edge_break(up, 0.28)


def receiver_parts():
    """Kit fasteners and controls where the reference photos have them."""
    out = []

    def put(o, y, z, x, normal=(1.0, 0.0, 0.0)):
        core.place(o, (x, y, z), normal, (0.0, 1.0, 0.0))
        out.append(o)
    put(fasteners.push_pin(name="takedown_pin", groove=(-9.0, 2.0, 0.6)), *TAKEDOWN, W_FCG)
    put(fasteners.push_pin(name="pivot_pin"), *PIVOT, 13.0)
    put(fasteners.pin(3.91, 22.7, proud=0.15, name="hammer_pin"), *HAMMER, W_FCG)
    put(fasteners.pin(3.91, 22.7, proud=0.15, name="trigger_pin", dimple=0.2), *TRIGGER, W_FCG)
    put(fasteners.pin(8.6, 4.0, proud=0.55, chamfer=0.6, name="selector_end"), *SELECTOR, W_FCG)
    put(core.lathe("mag_button", [(-6.0, 0.0), (-6.0, 4.3), (0.9, 4.3), (1.4, 3.8), (1.4, 0.0)], 64, "z"), *MAG_REL, 12.2)
    put(fasteners.roll_pin(3.18, 13.6, proud=0.1, name="tg_roll_pin"), *TG_FRONT, 6.8)
    bc = fasteners.roll_pin(3.18, 16.8, proud=0.1, name="bc_roll_pin")
    core.place(bc, (BC_PIN[0], 19.0, BC_PIN[1]), (0.0, -1.0, 0.0), (1.0, 0.0, 0.0))
    out.append(bc)
    # selector lever (left, on SAFE: pointing forward) and the forward-assist plunger
    lever = core.prism("selector_lever", core.stadium(SELECTOR[0] - 5.0, SELECTOR[0] + 16.0, SELECTOR[1], 7.0, 8), -13.6, -11.2, "x")
    core.bevel(lever, 0.35, 2, angle=30.0)
    hub = core.cylinder("selector_hub", 5.3, -14.2, -11.2, 48, "x", SELECTOR)
    core.bevel(hub, 0.4, 2, angle=30.0)
    fa_btn = core.lathe("fa_button", [(-62.0, 0.0), (-62.0, 5.3), (-74.1, 5.3), (-74.5, 4.9), (-74.6, 0.0)], 64, "y", FA_AXIS)
    out += [lever, hub, fa_btn]
    return out


def receiver_objects():
    lw, info_l = H.to_mesh(lower_receiver(), "lower_high", voxel=VOXEL)
    record("lower_high", lw, info_l)
    up, info_u = H.to_mesh(upper_receiver(), "upper_high", voxel=VOXEL)
    record("upper_high", up, info_u)
    parts = receiver_parts()
    for o in parts:
        o.data.polygons.foreach_set("use_smooth", [True] * len(o.data.polygons))
    pin_obj = core.join(parts, "receiver_parts")
    core.weighted_normals(pin_obj, angle=40.0)
    record("receiver_parts", pin_obj)
    return lw, up, pin_obj


RECEIVER_RIGHT = ((0.0, 15.0, -25.0), 215.0)     # target, ortho width: the board crops the photo to match


def stage_receiver():
    objs = receiver_objects()
    mats = {"receiver_parts": "phosphate"}
    (t, w) = RECEIVER_RIGHT
    views = [
        ("right", t, (1, 0, 0), w, True),
        ("left", t, (-1, 0, 0), w, True),
        ("fp_left", (-2.0, -20.0, 0.0), (-0.55, -0.75, 0.5), 150.0, False),
        ("flare", (6.0, 95.0, -60.0), (0.75, 0.45, -0.35), 55.0, False),
        ("fa_boss", (14.0, -55.0, 12.0), (0.85, -0.45, 0.35), 60.0, False),
        ("fence", (12.0, 38.0, -30.0), (0.9, 0.2, 0.0), 48.0, False),
        ("top_rear", (0.0, -40.0, 10.0), (-0.25, -0.6, 0.8), 95.0, False),
    ]
    shots(list(objs), views, "anod_hardcoat", mats)
    if "--save-blend" in args:
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, "receiver.blend"))


# ============================================================================= slide (WaspVK9)
# Pack frame X forward from the backstrap heel, Y right, Z up from the bore. Here y = X, x = Y.

SL_REAR, SL_FRONT = 19.5, 208.1
SL_BOTTOM = -13.9
SL_W = 27.0 / 2
SL_STEP = -1.9                       # top of the flat side face (the serrations run up to it)
SAFETY = (35.0, 3.1)                 # safety / decocker drum axis (y, z)


def slide_side():
    return core.rounded([(SL_REAR, SL_BOTTOM, 0.6), (SL_FRONT, SL_BOTTOM, 0.6), (SL_FRONT, 3.5, 2.0), (200.0, 9.4, 8.0),
                         (38.0, 9.6, 9.0), (21.0, 2.0, 3.0)], 8)


def slide_section():
    return core.rounded([(-SL_W, SL_BOTTOM), (SL_W, SL_BOTTOM), (SL_W, SL_STEP, 0.3), (SL_W - 0.6, SL_STEP + 0.5, 0.3),
                         (SL_W - 0.6, 4.0, 5.0), (8.0, 10.0, 3.0), (-8.0, 10.0, 3.0), (-SL_W + 0.6, 4.0, 5.0),
                         (-SL_W + 0.6, SL_STEP + 0.5, 0.3), (-SL_W, SL_STEP, 0.3)], 8)


def slide_top():
    half = [(SL_REAR - 2.0, SL_W + 1.0), (184.0, SL_W + 1.0, 10.0), (195.0, 9.75, 8.0), (SL_FRONT + 2.0, 9.75)]
    return core.rounded(half + [(y, -x, *r) for (y, x, *r) in half[::-1]], 8)


def slide():
    body = H.intersect(H.mesh(core.prism("sl_side", slide_side(), -30, 30, "x")),
                       H.mesh(core.prism("sl_sec", slide_section(), 0, 240, "y")),
                       H.mesh(core.prism("sl_top", [(x, y) for (y, x) in slide_top()], -40, 40, "z")), fillet=0.9)
    # open top: both walls drop to Z -2.1 between the breech end and the front bridge
    open_top = core.prism("open_top", core.rrect(94.0, 195.0, -2.1, 40.0, 3.0, 8), -30.0, 30.0, "x")
    bore = core.cylinder("sl_bore", 7.8, 92.0, 240.0, 96, "y")
    under = rbox("sl_under", -10.2, 10.2, 10.0, 230.0, -30.0, -5.5, 1.0)
    rails_cut = core.box("sl_rails", -12.3, 12.3, 10.0, 230.0, -30.0, -11.6)
    drum = cyl_x("drum_bore", 5.2, -30.0, 30.0, *SAFETY)
    ext_slot = core.prism("ext_slot", core.rrect(58.7, 92.3, 2.3, 6.4, 1.9, 6), 12.2, 20.0, "x")
    s = H.subtract(body, H.mesh([bore, under, rails_cut]))
    s = H.subtract(s, H.mesh([open_top, drum, ext_slot]), fillet=0.4)
    serr = [patterns.serration_cutters(52.0, 90.5, -13.4, -2.0, pitch=2.0, angle_deg=17.0, depth=0.55, x_face=side * SL_W,
                                       outward=side, count=18, name="_serr%d" % (side > 0)) for side in (1.0, -1.0)]
    s = H.subtract(s, H.mesh(serr))
    return H.edge_break(s, 0.22)


def slide_parts():
    rear = core.prism("rear_sight", core.rounded([(38.2, 8.4), (45.7, 8.4), (43.3, 13.6, 0.4), (40.3, 13.6, 0.4)], 3), -7.15, 7.15, "x")
    core.boolean(rear, [core.box("_notch", -1.6, 1.6, 30.0, 50.0, 11.4, 20.0)])
    blade = core.prism("front_sight", core.rounded([(197.9, 6.5), (206.5, 4.5), (203.6, 13.2, 0.5), (199.3, 13.2, 0.5)], 3), -1.6, 1.6, "x")
    extractor = core.prism("extractor", core.rrect(59.0, 92.0, 2.6, 6.1, 1.7, 6), SL_W - 1.4, SL_W - 0.25, "x")
    for o in (rear, blade, extractor):
        core.bevel(o, 0.25, 3, angle=30.0)
    # safety / decocker levers both sides: hub, arm and thumb paddle blended in the SDF
    levers = []
    for side in (1.0, -1.0):
        x0 = side * (SL_W - 0.6)
        hub = core.cylinder("lv_hub", 5.0, min(x0, x0 + side * 2.2), max(x0, x0 + side * 2.2), 64, "x", SAFETY)
        paddle = core.prism("lv_paddle", core.rrect(41.0, 51.3, -5.2, 1.1, 2.9, 8), min(x0 + side * 0.4, x0 + side * 3.0),
                            max(x0 + side * 0.4, x0 + side * 3.0), "x")
        arm = core.prism("lv_arm", [(35.0, 0.2), (43.0, -4.0), (44.5, 0.6), (36.0, 6.0)], min(x0, x0 + side * 2.0), max(x0, x0 + side * 2.0), "x")
        levers.append(H.edge_break(H.union(H.mesh(hub), H.mesh(paddle), H.mesh(arm), fillet=1.2), 0.3))
    return [rear, blade, extractor], H.union(*levers)


def stage_slide():
    hp, info = H.to_mesh(slide(), "slide_high", voxel=min(VOXEL, 0.12))
    record("slide_high", hp, info)
    shells, levers = slide_parts()
    ex = core.join(shells, "slide_parts")
    record("slide_parts", ex)
    lv, info = H.to_mesh(levers, "safety_levers", voxel=min(VOXEL, 0.1))
    record("safety_levers", lv, info)
    barrel = turned.barrel([(90.0, 7.6), (112.0, 7.6), (112.0, 7.25), (216.8, 7.25)], bore_d=9.0, crown="11deg", name="pistol_barrel")
    core.weighted_normals(barrel, angle=35.0)
    record("pistol_barrel", barrel)
    objs = [hp, ex, lv, barrel]
    mats = {"pistol_barrel": "phosphate", "slide_parts": "resin_coat", "safety_levers": "resin_coat"}
    views = [
        ("right", (0.0, 118.0, -2.0), (1, 0, 0), 205.0, True),
        ("serrations", (SL_W, 70.0, -6.0), (0.85, -0.4, 0.35), 52.0, False),
        ("fp_rear", (0.0, 70.0, 4.0), (-0.3, -0.85, 0.45), 110.0, False),
        ("nose", (0.0, 200.0, 0.0), (0.55, 0.65, 0.35), 50.0, False),
    ]
    shots(objs, views, "resin_coat", mats)


# ============================================================================= rail, pins, turned


def stage_rail():
    rail = rails.picatinny(-50.0, 50.0, top_z=0.0, base_z=-9.45, name="rail_lo")
    hp_rail, info = H.to_mesh(H.edge_break(H.mesh(rail), 0.2), "rail_high", voxel=min(VOXEL, 0.1))
    record("rail_high", hp_rail, info)
    panel = rails.slot_panel(n_slots=2, thickness=3.2, width=26.0)
    core.transform(panel, Matrix.Translation((40.0, 0.0, -2.0)))
    hp_panel, info = H.to_mesh(H.edge_break(H.mesh(panel), 0.25), "slot_panel_high", voxel=min(VOXEL, 0.12))
    record("slot_panel_high", hp_panel, info)
    plate = core.box("qd_plate", -14.0, 14.0, -14.0, 14.0, -6.0, 0.0)
    boss, cut = rails.qd_cup()
    qd = H.subtract(H.union(H.mesh(plate), H.mesh(boss), fillet=1.2), H.mesh(cut), fillet=0.3)
    hp_qd, info = H.to_mesh(H.edge_break(qd, 0.25), "qd_high", voxel=min(VOXEL, 0.12))
    core.transform(hp_qd, Matrix.Translation((80.0, 0.0, -2.0)))
    record("qd_high", hp_qd, info)
    objs = [hp_rail, hp_panel, hp_qd]
    views = [
        ("rail_end", (0.0, -45.0, -4.0), (0.55, -0.7, 0.45), 40.0, False),
        ("rail_front", (0.0, -60.0, -4.5), (0.0, -1.0, 0.0), 30.0, True),
        ("slot_panel", (40.0, 0.0, -2.0), (0.35, -0.5, 0.8), 60.0, False),
        ("qd", (80.0, 0.0, -1.0), (0.4, -0.55, 0.75), 34.0, False),
    ]
    shots(objs, views, "anod_hardcoat")


def stage_pins():
    items = fasteners.pin_set(spacing=13.0)
    for o in items:
        o.data.polygons.foreach_set("use_smooth", [True] * len(o.data.polygons))
        core.weighted_normals(o, angle=40.0)
        record(o.name, o)
    views = [("set", (71.5, 0.0, 0.0), (0.0, -0.55, 0.85), 165.0, True),
             ("heads", (71.5, 0.0, 0.0), (0.0, -1.0, 0.6), 165.0, True)]
    shots(items, views, "phosphate", size=(2000, 700))


def stage_turned():
    nut = turned.castle_nut()
    core.transform(nut, Matrix.Translation((0.0, -40.0, 0.0)))
    bc = turned.birdcage()
    core.transform(bc, Matrix.Translation((40.0, -24.0, 0.0)))
    br = turned.barrel([(0.0, 9.25), (24.0, 9.25), (24.0, 7.625), (46.0, 7.625), (46.0, 9.375), (70.0, 9.375), (70.0, 9.1), (86.0, 9.1)],
                       bore_d=5.7, crown="11deg", name="barrel_seg")
    core.transform(br, Matrix.Translation((80.0, -40.0, 0.0)))
    th = turned.thread_rings(12.7, 0.907, 0.0, 14.0)
    core.transform(th, Matrix.Translation((115.0, -10.0, 0.0)))
    objs = [nut, bc, br, th]
    for o in objs:
        record(o.name, o)
        core.weighted_normals(o, angle=35.0)
    mats = {"castle_nut": "anod_hardcoat"}
    views = [("all", (60.0, 0.0, 0.0), (0.25, -0.8, 0.55), 175.0, False),
             ("birdcage", (40.0, 2.0, 0.0), (0.45, 0.75, 0.45), 52.0, False),
             ("castle", (0.0, -40.0, 0.0), (0.35, -0.75, 0.5), 50.0, False)]
    shots(objs, views, "phosphate", mats)


def stage_patterns():
    pat = []
    o = patterns.floater_plane("checkering", patterns.checkering, core.rrect(0, 30, 0, 22, 3.0), res_mm=0.05, pitch=1.3, angle=90.0)
    pat.append(o)
    o = patterns.floater_cylinder("knurl", patterns.knurl, 6.0, 0.0, 24.0, -100, 100, res_mm=0.05, pitch=1.0)
    core.transform(o, Matrix.Translation((42.0, 0.0, 0.0)))
    pat.append(o)
    o = patterns.floater_plane("stipple", patterns.stipple, core.rrect(0, 30, 0, 22, 3.0), res_mm=0.05)
    core.transform(o, Matrix.Translation((56.0, 0.0, 0.0)))
    pat.append(o)
    o = patterns.floater_plane("serrations", patterns.serrations, core.rrect(0, 30, 0, 22, 1.0), res_mm=0.05, pitch=2.0, angle=17.0, depth=0.5)
    core.transform(o, Matrix.Translation((92.0, 0.0, 0.0)))
    pat.append(o)
    for o in pat:
        record(o.name, o)
    views = [("all", (61.0, 11.0, 0.0), (0.0, -0.5, 0.86), 130.0, True),
             ("close", (14.0, 10.0, 0.0), (0.3, -0.6, 0.75), 16.0, False)]
    shots(pat, views, "polymer_grip", size=(2000, 800))


def stage_sheet():
    shell = sheet.bent_shell([(-20.0, 0.0), (-20.0, 30.0), (20.0, 30.0), (20.0, 0.0)], 1.2, 0.0, 90.0, name="shell")
    rib = sheet.rib([(-14.0, 10.0, 30.0), (-14.0, 80.0, 30.0)], width=6.0, height=1.1, up=(0.0, 0.0, 1.0))
    rib2 = sheet.rib([(20.0, 10.0, 18.0), (20.0, 80.0, 18.0)], width=6.0, height=1.0, up=(1.0, 0.0, 0.0))
    s = H.union(H.mesh(shell), H.mesh(rib), H.mesh(rib2), fillet=0.8)
    spots = sheet.spot_welds(sheet.points_along([(6.0, 8.0, 30.0), (6.0, 82.0, 30.0)], 14.0), up=(0.0, 0.0, 1.0))
    s = H.subtract(s, H.mesh(spots))
    hp, info = H.to_mesh(H.edge_break(s, 0.25), "sheet_high", voxel=min(VOXEL, 0.12))
    record("sheet_high", hp, info)
    plate_a = core.box("plate_a", 40.0, 80.0, 0.0, 60.0, 0.0, 3.0)
    plate_b = core.box("plate_b", 58.5, 61.5, 0.0, 60.0, 3.0, 25.0)
    bead = sheet.weld_bead([(58.4, 2.0, 3.0), (58.4, 58.0, 3.0)], width=4.5, height=1.2, up=(-0.7071, 0.0, 0.7071))
    w = H.union(H.mesh(plate_a), H.mesh(plate_b), fillet=0.5)
    w = H.union(w, H.mesh(bead), blend=0.4)
    hp_w, info = H.to_mesh(H.edge_break(w, 0.2), "weld_high", voxel=min(VOXEL, 0.1))
    record("weld_high", hp_w, info)
    rv = sheet.rivet_row(sheet.points_along([(-20.0, 8.0, 15.0), (-20.0, 82.0, 15.0)], 16.0), up=(-1.0, 0.0, 0.0), d=4.5, head_h=1.3)
    record("rivets", rv)
    core.weighted_normals(rv, angle=40.0)
    panel_outline = core.fillet_poly([(0.0, 0.0), (36.0, 0.0), (40.0, 50.0), (4.0, 54.0)], 5.0, 8)
    grip = moulded.drafted("grip_panel", panel_outline, 6.0, 6.0, draft_deg=2.0, mid=0.0, face_round=2.5)
    pl = moulded.parting_line(panel_outline, mid=0.0)
    ej = moulded.ejector_marks([(-6.0, 14.0, 20.0), (-6.0, 26.0, 36.0)], up=(-1.0, 0.0, 0.0), d=3.0, depth=0.06)
    g = H.subtract(H.union(H.mesh(grip), H.mesh(pl)), H.mesh(ej))
    hp_g, info = H.to_mesh(g, "moulded_high", voxel=min(VOXEL, 0.1))
    core.transform(hp_g, Matrix.Translation((110.0, 0.0, 0.0)))
    record("moulded_high", hp_g, info)
    # the textured panel inside the face's smooth border: the face is the outline shrunk by the draft
    # and the face round; the floater sits 0.01 mm over it (local x -> part y, local y -> part z)
    face = core.offset_poly(panel_outline, -(6.0 * math.tan(math.radians(2.0)) + 2.5))
    st = patterns.floater_plane("grip_stipple", patterns.stipple, moulded.texture_panel_outline(face, 2.0), res_mm=0.05)
    core.place(st, (116.01, 0.0, 0.0), (1.0, 0.0, 0.0), (0.0, 1.0, 0.0))
    record("grip_stipple", st)
    objs = [hp, hp_w, rv, hp_g, st]
    mats = {"moulded_high": "polymer_grip", "grip_stipple": "polymer_grip", "rivets": "black_oxide"}
    views = [("all", (60.0, 40.0, 10.0), (0.45, -0.7, 0.55), 200.0, False),
             ("weld", (60.0, 30.0, 4.0), (-0.55, -0.55, 0.6), 40.0, False),
             ("moulded", (110.0, 27.0, 25.0), (0.9, -0.2, 0.35), 75.0, False),
             ("moulded_back", (110.0, 27.0, 25.0), (-0.9, -0.25, 0.3), 75.0, False)]
    shots(objs, views, "anod_hardcoat", mats)


def lower_low(q=1, chamfer=0.6):
    """q: the segment level (q 1 is the proof's original count; each step adds arc segments everywhere)."""
    body = H.profile_body("lw_lo", side=lower_side(1 + q, 3 + 3 * q), top=lower_top(1 + q))
    tower = core.cylinder("tower_lo", 17.5, LOWER_REAR, TOWER_FRONT, 12 * (q + 1), "y")
    mw, mw_side, _ = magwell_shells(1 + q)
    block = core.intersect("block_lo", [mw, mw_side])
    ear_f = core.prism("tg_ear_f_lo", [(33.9, -62.0), (41.1, -62.0)] + core.arc(TG_FRONT, 3.6, 0.0, -180.0, 3 + 3 * q), -6.8, 6.8, "x")
    ear_r = core.prism("tg_ear_r_lo", core.rounded([(-21.5, -40.0), (-12.8, -40.0), (-12.8, -76.0, 3.0), (-21.5, -76.0, 3.0)], 1 + q), -4.8, 4.8, "x")
    body = core.union("lower_low", [body, tower, block, ear_f, ear_r])
    core.boolean(body, [rbox("mw_cav_lo", -11.45, 11.45, 36.6, 105.6, -95.0, 30.0, 2.5, 1 + q), rbox("tslot_lo", -3.4, 3.4, -6.0, 21.0, -60.0, -30.0, 1.4, q),
                        core.box("ear_gap_lo", -2.7, 2.7, 30.0, 45.0, -80.0, -61.0)])
    return H.lowpoly(body, "lower_low", chamfer=chamfer)


def upper_low(q=1, chamfer=0.5):
    body = H.profile_body("up_lo", side=upper_side(1 + q, 2 + 2 * q), front=upper_section(1 + q))
    rail = rails.picatinny(UPPER_REAR_TOP, UPPER_FRONT, phase=-19.78, top_z=RT, base_z=20.4, end_chamfer=1.0, name="rail_lo", slots=False)
    fa = fa_fairing("fa_lo", stations=4 + 3 * q, n=2 + 2 * q, ring=8 + 8 * q)
    defl = deflector("defl_lo", n=q)
    body = core.union("upper_low", [body, rail, fa, defl])
    cuts = rails.picatinny_slot_cutters(UPPER_REAR_TOP, UPPER_FRONT, -19.78, RT)
    cuts += [core.box("lug_lo", -6.6, 6.6, 104.0, 130.0, -40.0, PARTING + 0.4), bolt_bore("bore_lo", -90.0, 125.0, 10 * q),
             core.prism("port_lo", core.rrect(27.0, 101.0, 2.0, 15.0, 2.0, 1 + q), 0.0, 25.0, "x")]
    core.boolean(body, cuts)
    return H.lowpoly(body, "upper_low", chamfer=chamfer)


def low_to_budget(build, budget, q_max=4):
    """The finest segment level whose low fits its triangle allocation (round 1 review M1: the
    allocation drives the segment counts instead of being reported next to them); when none fits, the
    level with the fewest triangles. Every level up to q_max is built: the count is not monotonic in q
    (the long-face split follows the faces' widths, which the segment counts change). A level whose
    low has open or non-manifold edges (a collapsed boolean strip can leave them) is not a candidate
    while a closed one exists."""
    best, tried = None, []

    def rank(q, n, closed):
        # closed before open; then under budget before over; then finer (under) or smaller (over)
        return (closed, n <= budget, q if n <= budget else -n)

    for q in range(1, q_max + 1):
        o = build(q)
        n = core.tri_count(o)
        h = core.health(o)
        closed = h["open_edges"] == 0 and h["nonmanifold_edges"] == 0
        tried.append((q, n) if closed else (q, n, "open %d, non-manifold %d" % (h["open_edges"], h["nonmanifold_edges"])))
        if best is None or rank(q, n, closed) > best[3]:
            if best is not None:
                core.remove([best[1]])
            best = (q, o, n, rank(q, n, closed))
        else:
            core.remove([o])
    return best[:3], tried


def stage_lowpoly():
    """The receivers' low poly from the same profile code as the high poly (fewer arc segments, exact
    booleans, no SDF): one-segment chamfers on convex edges, weighted normals; then the screen share
    each part gets from a first-person eye and the triangle split that follows from it."""
    lo, up = lower_low(), upper_low()
    record("lower_low", lo)
    record("upper_low", up)
    import fp_camera
    repo = os.path.abspath(os.path.join(HERE, "..", "..", "..", ".."))
    rig = json.load(open(os.path.join(repo, "Assets", "Roomfire", "Art", "Weapons", "CorvinAR7", "CorvinAR7.rig.json")))
    eye, fwd, upv = H.eye_from_rig(rig, "hip")
    target = eye + fwd * 300.0
    t = time.time()
    share = H.fp_visibility([lo, up], eye, fwd, upv, fov_deg=fp_camera.VIEW_MODEL_FOV)
    split = H.allocate(share, 6000, floor=300)
    STATS["fp_visibility"] = {"eye_mm": [round(v, 1) for v in eye], "forward": [round(v, 3) for v in fwd],
                              "fov_deg": fp_camera.VIEW_MODEL_FOV, "share": share, "seconds": round(time.time() - t, 2),
                              "allocate_6000": split}
    log("fp share", share, "split", split)
    views = [("left", RECEIVER_RIGHT[0], (-1, 0, 0), RECEIVER_RIGHT[1], True),
             ("fp_left", (-2.0, -20.0, 0.0), (-0.55, -0.75, 0.5), 150.0, False),
             ("fp_eye", tuple(target), tuple((eye - target).normalized()), 150.0, False)]
    shots([lo, up], views, "anod_hardcoat")


def stage_chain():
    """The v2 chain end to end on the two receiver halves (round 1 review M1). Takes the receiver
    stage's highs (--highs <receiver.blend> saved by `receiver ... --save-blend`); builds the lows at
    the finest segment level their share of the budget allows (fp_visibility from the game's hip
    camera, rig.json, then allocate()); lays the UVs out per part at the hero density (kit/uv.py);
    decimates the highs (decimate_collapse) and measures what that and the SDF cost against the hard
    source; writes <out>/chain/bake.blend (metres, the builders' working frame: -x right, y forward,
    z up, origin on the trigger blade) for bake_masks.py, and <out>/chain/root/Assets/Roomfire/Art/
    Weapons/<--name>/<name>.fbx and .rig.json (exported as the builders export) for gate v2."""
    import fp_camera
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(HERE)), "texture"))
    from kit import uv as kuv
    name = opt("--name", "CorvinAR7")
    budget = int(opt("--budget", 6000))
    size = int(opt("--atlas", 4096))
    repo = os.path.abspath(os.path.join(HERE, "..", "..", "..", ".."))
    rig_src = json.load(open(os.path.join(repo, "Assets", "Roomfire", "Art", "Weapons", "CorvinAR7", "CorvinAR7.rig.json")))
    highs_path = os.path.abspath(opt("--highs", os.path.join(OUT, "receiver.blend")))
    with bpy.data.libraries.load(highs_path, link=False) as (src, dst):
        dst.objects = [n for n in src.objects if n in ("lower_high", "upper_high")]
    highs = {}
    for o in dst.objects:
        core.collection().objects.link(o)
        highs[o.name] = o
    assert set(highs) == {"lower_high", "upper_high"}, "no receiver highs in %s" % highs_path
    STATS["highs"] = {k: core.tri_count(v) for k, v in highs.items()}
    # --- budget: screen share from the game's hip camera, then the finest lows that fit
    lo1, up1 = lower_low(1), upper_low(1)
    eye, fwd, upv = H.eye_from_rig(rig_src, "hip")
    t = time.time()
    share = H.fp_visibility([lo1, up1], eye, fwd, upv, fov_deg=fp_camera.VIEW_MODEL_FOV)
    vis_s = round(time.time() - t, 2)
    core.remove([lo1, up1])
    share = {"lower_low": share["lower_low"], "upper_low": share["upper_low"]}
    alloc = H.allocate(share, budget, floor=300)
    (ql, lo, nl), tl = low_to_budget(lambda q: lower_low(q), alloc["lower_low"])
    (qu, up, nu), tu = low_to_budget(lambda q: upper_low(q), alloc["upper_low"])
    STATS["budget"] = {"eye_mm": [round(v, 1) for v in eye], "forward": [round(v, 3) for v in fwd], "fov_deg": fp_camera.VIEW_MODEL_FOV,
                       "share": share, "fp_visibility_s": vis_s, "budget": budget, "allocate": alloc,
                       "lower": {"level": ql, "tris": nl, "tried": tl}, "upper": {"level": qu, "tris": nu, "tried": tu}}
    log("budget", json.dumps(STATS["budget"]))
    record("lower_low", lo)
    record("upper_low", up)
    lo["part"], up["part"] = "receiver_lower", "receiver_upper"
    # --- UVs: one atlas, hero density
    dens = float(opt("--px-per-mm", 8.0))
    STATS["uv"] = kuv.layout([(lo, dens), (up, dens)], size=size, margin_px=16)
    log("uv", json.dumps(STATS["uv"]))
    # --- highs: decimated on their flats; what the SDF and the decimation moved
    # the hard-edged source: the same shells and booleans with no chamfer at a fine segment level, so
    # high vs source is what the SDF's edge breaks and fillets moved (about r (1 - 1/sqrt 2) at an edge,
    # nothing on the flats) plus the source's own facets (under 0.03 mm at level 4)
    err = {}
    for key, low, src_build in (("lower_high", lo, lambda: lower_low(4, chamfer=0.0)),
                                ("upper_high", up, lambda: upper_low(4, chamfer=0.0))):
        h = highs[key]
        full = core.duplicate(h, key + "_full")
        src = src_build()
        t = time.time()
        H.decimate_collapse(h, ratio=float(opt("--decimate-ratio", 0.2)))
        t_dec = time.time() - t
        e_dec = H.surface_error(h, full, samples=20000)
        # from the source (and the low) to the high: where the source has surface, how far the high
        # moved it; the high's own extra detail (pockets, cavities the low leaves out) does not count
        e_src = H.surface_error(src, full, samples=20000)
        e_low = H.surface_error(low, full, samples=20000)
        err[key] = {"tris_full": core.tri_count(full), "tris": core.tri_count(h), "decimate_seconds": round(t_dec, 1),
                    "seconds": round(time.time() - t, 1),
                    "decimated_vs_full_mm": {k: round(v, 4) for k, v in e_dec.items()},
                    "source_to_high_mm": {k: round(v, 4) for k, v in e_src.items()},
                    "low_to_high_mm": {k: round(v, 4) for k, v in e_low.items()}}
        core.remove([full, src])
        h["part"] = low["part"]
        log("high", key, json.dumps(err[key]))
    STATS["highs_decimated"] = err
    # --- the bake scene: metres, the builders' working frame (x negated: -x right), z from the bore to
    # the trigger-blade origin (+35 mm), names with _low / _high
    to_work = Matrix.Translation((0.0, 0.0, 0.035)) @ Matrix.Scale(0.001, 4) @ Matrix.Scale(-1.0, 4, (1, 0, 0))
    out_objs = []
    for o, nm in ((lo, "receiver_lower_low"), (up, "receiver_upper_low"),
                  (highs["lower_high"], "receiver_lower_high"), (highs["upper_high"], "receiver_upper_high")):
        o.data.transform(to_work)
        o.data.flip_normals()
        o.data.update()
        if nm.endswith("_low"):
            core.weighted_normals(o, keep_sharp=True)
        o.name = nm
        out_objs.append(o)
    keep = set(out_objs)
    core.remove([o for o in bpy.data.objects if o not in keep])
    cdir = os.path.join(OUT, "chain")
    os.makedirs(cdir, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(cdir, "bake.blend"))
    # --- the game's files: LOD0 as the builders export it (mirror y, DECISIONS 43; FBX -Z forward, Y up)
    art = os.path.join(cdir, "root", "Assets", "Roomfire", "Art", "Weapons", name)
    os.makedirs(art, exist_ok=True)
    root_o, low_o = None, []
    for o in (up, lo):
        d = core.duplicate(o, "%s_LOD0" % name if o is up else "receiver_lower")
        d.data.transform(Matrix.Scale(-1.0, 4, (0, 1, 0)))
        d.data.flip_normals()
        d.data.update()
        core.weighted_normals(d, keep_sharp=True)
        low_o.append(d)
    root_o = low_o[0]
    low_o[1].parent = root_o
    low_o[1].matrix_parent_inverse = Matrix.Identity(4)
    bpy.ops.object.select_all(action="DESELECT")
    for d in low_o:
        d.select_set(True)
    bpy.context.view_layer.objects.active = root_o
    bpy.ops.export_scene.fbx(filepath=os.path.join(art, name + ".fbx"), use_selection=True, apply_scale_options="FBX_SCALE_UNITS",
                             axis_forward="-Z", axis_up="Y", bake_space_transform=True, object_types={"MESH"},
                             mesh_smooth_type="OFF", use_tspace=True, path_mode="STRIP", embed_textures=False)
    rig = {k: rig_src[k] for k in ("name", "muzzle", "lengthM", "hip", "hipRot", "aim", "aimRot", "eject", "rearSight", "frontSight")
           if k in rig_src}
    rig["triangles"] = nl + nu
    rig["parts"] = [{"name": "receiver_upper", "node": "%s_LOD0" % name}, {"name": "receiver_lower", "node": "receiver_lower"}]
    rig["note"] = "chain test asset (proof.py chain): the two receiver halves only, posed with CorvinAR7's hip and aim"
    json.dump(rig, open(os.path.join(art, name + ".rig.json"), "w"), indent=1)
    STATS["files"] = {"bake_blend": os.path.join(cdir, "bake.blend"), "fbx": os.path.join(art, name + ".fbx")}
    log("wrote", json.dumps(STATS["files"]))


STAGES = {"receiver": stage_receiver, "slide": stage_slide, "rail": stage_rail, "pins": stage_pins, "turned": stage_turned,
          "patterns": stage_patterns, "sheet": stage_sheet, "lowpoly": stage_lowpoly, "chain": stage_chain}
for STAGE in STAGE_LIST:
    if STAGE != STAGE_LIST[0]:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        review._LIGHTS.clear()
    T0 = time.time()
    STATS = {"stage": STAGE, "voxel": VOXEL, "parts": {}}
    STAGES[STAGE]()
    STATS["seconds"] = round(time.time() - T0, 1)
    json.dump(STATS, open(os.path.join(OUT, "%s_stats.json" % STAGE), "w"), indent=1)
    log("done")

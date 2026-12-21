"""
WaspVK9 v2 (the M9-pattern sidearm): every part as ONE hard solid at a segment level q, from which the
low poly (q = 1: kit.core exact booleans, chamfered by hp_sdf.lowpoly) and the high poly (q = 3: the
same booleans at the high's segment counts, then hp_sdf edge breaks, closings and the bake-only
details: serrations, grooves, recesses) both come, so low and high enclose the same volume up to the
edge breaks (foundation review round 2, M1: the chain test's low and high were two solids and 10.5 %
of its bake missed).

Frame: the part kit's, millimetres, x right (pack Y), y forward (pack X), z up from the bore (pack Z);
docs/art/reference/WaspVK9/dimensions.json gives every measure used here in the pack frame (X, Y, Z),
so a point (X, Z) of the pack's side view is (y, z) here. outlines.json (trace_outlines.py) holds the
side outlines the reference mask traced: frame, slide, hammer, trigger, floorplate.

Each PART entry: hard(q) -> object; high(obj) -> (hp_sdf expression, voxel mm, floaters); the low's
chamfer and bevel angle; the FBX node and its parent node; the UV density class. build.py runs them.
"""
import json
import math
import os

import bpy  # noqa: I001  (bpy first: the module provides bmesh)
import bmesh
import numpy as np
from mathutils import Matrix, Vector

import hp_sdf as H
from kit import core, fasteners, patterns

HERE = os.path.dirname(os.path.abspath(__file__))
OUTLINES = json.load(open(os.path.join(HERE, "outlines.json")))
OL = OUTLINES["parts"]

# ----------------------------------------------------------------------------- measures (pack frame, mm)
SL_W = 13.5               # slide half width (dimensions slide_width 27)
SL_B = -13.9              # slide bottom / frame parting line
SL_STEP = -1.9            # top of the slide's flat side face (serrations run to it)
SL_TOP = 9.62             # slide top (outlines.json slide_top)
WALL_TOP = 1.6            # top of the slide walls along the open top (rectified photo, front crop)
OPEN_TOP = (94.0, 195.0)  # open top X range
BORE_R = 7.8              # slide's barrel bore
SAFETY = (35.0, 3.1)      # lever drum axis (X, Z)
FR_W = 12.9               # frame half width above the grip (front mask, right side)
GRIP_W = 16.3             # grip frame half width under the panels
GUARD_W = 4.6             # trigger guard half width
PANEL_IN, PANEL_OUT = 15.0, 18.9   # grip panel inner (buried) and outer faces (|x|)
MAG_A = math.radians(17.0)         # magazine axis from vertical, top forward (parts.json)
MAG_O = (32.3, -116.4)             # magazine axis at the frame's bottom (X, Z): front 2 mm inside the front strap
MAG_HALF = (10.5, 16.0)            # magazine body half width (x) and half depth (fore-aft: a 29.7 mm round + walls)
MAG_TOP = -21.6                    # feed lips, levelled under the slide
SCREWS = [(44.5, -41.0), (27.0, -99.0)]   # grip screws (dimensions grip_screws)
MEDALLION = ((37.3, -61.2), 9.2)          # plain round medallion (no maker mark)
MAG_REL = (64.0, -55.9)                   # magazine release button axis (left side)
MAG_REL_R = (62.8, -55.3)                 # its opposite end seen on the right
TRIGGER_PIN = (90.6, -29.1)
SLIDE_STOP_PIVOT = (96.0, -19.9)
TAKEDOWN = (118.0, -20.9)
HAMMER_PIVOT = (28.0, -19.9)
GUIDE_Z = -20.15                          # recoil spring guide axis (recoil_guide_end Z -22.4..-17.9)


def S(q, lo, hi):
    """A segment count (or radius) for the low (q 1) or the high (q > 1)."""
    return lo if q <= 1 else hi


def R(q, r):
    """Small radii (under 1.5 mm) exist only at the high's level: the low gets its one-segment chamfer
    there, the high its SDF edge break (both a few tenths of a mm off the sharp corner)."""
    return r if (q > 1 or r >= 1.5) else 0.0


def ring(name, q):
    rings_ = [[(float(p[0]), float(p[1])) for p in r] for r in OL[name]["lo" if q <= 1 else "hi"]]
    if name == "frame" and q <= 1:
        # the trigger guard's opening: the traced low ring's 29 points showed as facets on the inner
        # curve in the trigger close-up (round 1 review); the high ring resampled to 48 even steps
        rings_[1] = resample([(float(p[0]), float(p[1])) for p in OL[name]["hi"][1]], 48)
    return rings_


def resample(pts, n):
    """A closed polyline at n points evenly spaced along its length."""
    p = np.asarray(pts, float)
    q = np.vstack([p, p[:1]])
    seg = np.linalg.norm(np.diff(q, axis=0), axis=1)
    t = np.concatenate([[0.0], np.cumsum(seg)])
    s_ = np.linspace(0.0, t[-1], n, endpoint=False)
    return [(float(np.interp(v, t, q[:, 0])), float(np.interp(v, t, q[:, 1]))) for v in s_]


def xprism(name, pts, x0, x1):
    return core.prism(name, pts, min(x0, x1), max(x0, x1), "x")


def side_solid(name, rings, x0, x1):
    """The outer ring extruded along x, its holes cut."""
    o = xprism(name, rings[0], x0, x1)
    if len(rings) > 1:
        core.boolean(o, [xprism("%s_hole%d" % (name, i), r, x0 - 1.0, x1 + 1.0) for i, r in enumerate(rings[1:])])
    return o


def mirror_x(o):
    o.data.transform(Matrix.Scale(-1.0, 4, (1, 0, 0)))
    o.data.flip_normals()
    o.data.update()
    return o


def both_sides(make, name):
    """make(side) builds the right (+x) shape for side=+1; the left is its mirror. Joined (two shells)."""
    r = make()
    l = mirror_x(core.duplicate(r, name + "_l"))
    return core.join([r, l], name)


def rrect4(a0, a1, b0, b1, radii, n):
    """Rounded rectangle with one radius per corner (a1 b0, a1 b1, a0 b1, a0 b0), n segments each, and
    the same point count whatever the radii (lofts pair sections point by point)."""
    out = []
    for (ca, cb, s), r in zip(((a1, b0, -90), (a1, b1, 0), (a0, b1, 90), (a0, b0, 180)), radii):
        r = max(1e-3, min(r, (a1 - a0) / 2 - 1e-3, (b1 - b0) / 2 - 1e-3))
        sa = ca - r if s in (-90, 0) else ca + r
        sb = cb + r if s in (-90, 180) else cb - r
        out += core.arc((sa, sb), r, s, s + 90, n)
    return out


def rod(name, p0, p1, r, segs):
    """A cylinder of radius r between two points (kit frame)."""
    p0, p1 = Vector(p0), Vector(p1)
    d = p1 - p0
    o = core.cylinder(name, r, 0.0, d.length, segs, "z")
    o.data.transform(core.frame_matrix(p0, d))
    o.data.update()
    return o


def x_at(rings_, z, side="min", xlim=(-1e9, 1e9)):
    """Where the outer ring crosses the height z: the smallest (side min) or largest X within xlim."""
    p = np.asarray(rings_[0])
    hits = []
    for a, b in zip(p, np.roll(p, -1, 0)):
        if (a[1] - z) * (b[1] - z) <= 0 and abs(b[1] - a[1]) > 1e-9:
            t = (z - a[1]) / (b[1] - a[1])
            x = a[0] + t * (b[0] - a[0])
            if xlim[0] <= x <= xlim[1]:
                hits.append(x)
    if not hits:
        raise ValueError("no crossing at z %.2f" % z)
    return min(hits) if side == "min" else max(hits)


def mag_matrix():
    """Magazine local frame (x lateral, y fore-aft v, z along the axis u, origin on the axis at the frame
    bottom) -> kit frame."""
    c, s = math.cos(MAG_A), math.sin(MAG_A)
    return Matrix(((1, 0, 0, 0), (0, c, s, MAG_O[0]), (0, -s, c, MAG_O[1]), (0, 0, 0, 1)))


def mag_section(q, grow=0.0):
    hx, hv = MAG_HALF
    return rrect4(-hx - grow, hx + grow, -hv - grow, hv + grow, (2.2 + grow, 7.5 + grow, 7.5 + grow, 2.2 + grow), S(q, 3, 12))


# ============================================================================= slide


def slide_section(q):
    n = S(q, 4, 14)
    # the step above the serrations: 0.6 mm in over 1.65 mm (20 deg). The 0.5 mm rise (50 deg) made a
    # 0.78 mm strip that was its own thin UV island, baked with a 12 deg tilt (gate v2 bake_error, round 1
    # review); at 20 deg the step stays smooth, joins the flank's island and still reads as a line
    return core.rounded([(-SL_W, -20.0), (SL_W, -20.0), (SL_W, SL_STEP), (SL_W - 0.6, SL_STEP + 1.65),
                         (SL_W - 0.6, 4.0, 5.0), (8.0, SL_TOP, 3.0), (-8.0, SL_TOP, 3.0), (-SL_W + 0.6, 4.0, 5.0),
                         (-SL_W + 0.6, SL_STEP + 1.65), (-SL_W, SL_STEP)], n)


def slide_plan(q):
    n = S(q, 3, 12)
    half = [(10.0, 14.6), (181.0, 14.6, 10.0), (192.6, 10.3, 10.0), (208.1, 8.85, 2.4)]
    right = [(w, X, *r) for (X, w, *r) in half]
    left = [(-w, X, *r) for (X, w, *r) in half[::-1]]
    return core.rounded(right + left, n)


def front_sight_profile(q):
    n = S(q, 2, 8)
    return core.rounded([(197.4, 8.4), (207.9, 8.4), (207.9, 9.8), (207.0, 11.2, R(q, 2.0)), (205.0, 12.6, R(q, 1.6)),
                         (203.6, 13.2, R(q, 0.6)), (199.3, 13.2, R(q, 0.4)), (197.9, 9.8)], n)


def lever_plate(q, grow=0.0, x0=12.5, x1=15.0, name="plate"):
    """Safety lever plate (right side): hub disc, web and the forward paddle (dimensions
    safety_lever_paddle X 41..51.3, Z -5.2..1.1), grown by `grow` for the slide's recess."""
    g = grow
    hub = core.cylinder(name + "_hub", 5.0 + g, x0, x1, S(q, 16, 64), "x", SAFETY)
    pad = xprism(name + "_pad", core.rrect(39.6 - g, 51.3 + g, -5.2 - g, 1.1 + g, 3.1 + g, S(q, 4, 12)), x0, x1)
    web = xprism(name + "_web", [(34.0, -1.6 - g), (40.5, -5.2 - g), (42.0, 1.1 + g), (36.0, 7.7 + g)], x0, x1)
    return core.union(name, [hub, pad, web])


def slide_hard(q):
    side = side_solid("sl_side", ring("slide", q), -20.0, 20.0)
    sec = core.prism("sl_sec", slide_section(q), -5.0, 230.0, "y")
    plan = core.prism("sl_plan", slide_plan(q), -30.0, 30.0, "z")
    body = core.intersect("slide", [side, sec, plan])
    core.boolean(body, [xprism("front_sight", front_sight_profile(q), -1.6, 1.6)], "UNION")
    cuts = [xprism("open_top", core.rrect(OPEN_TOP[0], OPEN_TOP[1], WALL_TOP, 30.0, 3.0, S(q, 3, 10)), -20.0, 20.0),
            core.cylinder("bore", BORE_R, 92.0, 215.0, S(q, 24, 112), "y"),
            core.cylinder("drum_r", 5.25, 10.2, 20.0, S(q, 16, 64), "x", SAFETY),
            core.cylinder("drum_l", 5.25, -20.0, -10.2, S(q, 16, 64), "x", SAFETY),
            lever_plate(q, 0.35, 12.3, 20.0, "recess_r"),
            mirror_x(lever_plate(q, 0.35, 12.3, 20.0, "recess_l")),
            xprism("ext_pocket", core.rrect(58.7, 92.3, 2.3, 6.4, 1.9, S(q, 3, 10)), 12.2, 20.0),
            xprism("stop_notch", core.rrect(99.5, 113.8, -15.0, -12.2, R(q, 0.8), S(q, 2, 6)), -20.0, -12.6)]
    core.boolean(body, cuts)
    return body


def slide_high(o):
    e = H.fill_concave(H.mesh(o), 0.5)
    e = H.edge_break(e, 0.3)
    # 20 grooves at 1.9 mm, slanted 17 deg tops forward: counted and measured on the DoD photo (a row
    # profile across the band gives a 15.7 px = 1.88 mm period; a groove leans 16.7 deg), round 1 review
    serr = [patterns.serration_cutters(52.0, 90.5, -13.4, SL_STEP - 0.1, pitch=1.9, angle_deg=17.0, depth=0.55,
                                       x_face=side * SL_W, outward=side, count=20, name="_serr%d" % (side > 0))
            for side in (1.0, -1.0)]
    for c in serr:
        # the cutters' tops reach past the step: stop them at the flat face (z <= SL_STEP). A vertex
        # clamp, not a boolean: the exact boolean of the joined V prisms against a box came out empty,
        # and with no cutter left the slide had no serrations at all.
        for v in c.data.vertices:
            v.co.z = min(v.co.z, SL_STEP - 0.05)
        c.data.update()
    dots = [rod("_fs_dot", (0.0, 197.6, 11.65), (0.0, 199.4, 11.65), 0.95, 32),      # front sight dot recess
            rod("_fire_dot_r", (SL_W + 0.4, 38.3, -9.9), (SL_W - 0.25, 38.3, -9.9), 1.5, 32),    # red fire dots, both
            rod("_fire_dot_l", (-SL_W - 0.4, 38.3, -9.9), (-SL_W + 0.25, 38.3, -9.9), 1.5, 32),  # sides (ambi safety)
            rod("_lci", (13.4, 52.0, 6.9), (11.0, 52.0, 6.9), 1.25, 32)]          # pin ahead of the lever
    e = H.subtract(e, H.mesh(serr), fillet=0.08)
    e = H.subtract(e, H.mesh(dots), fillet=0.1)
    return e, 0.1, []


def rear_sight_hard(q):
    prof = [(37.9, 8.6), (46.0, 8.6), (45.7, 9.8), (43.3, 13.6), (40.3, 13.6), (38.2, 9.8)]
    o = xprism("rear_sight", prof, -7.15, 7.15)
    core.boolean(o, [core.prism("_notch", core.rrect(-1.8, 1.8, 11.4, 20.0, R(q, 0.9), S(q, 2, 8)), 30.0, 50.0, "y")])
    return o


def rear_sight_high(o):
    dots = [rod("_rs_dot%d" % i, (sx * 4.4, 38.4, 11.9), (sx * 4.4, 40.6, 11.9), 0.95, 32) for i, sx in enumerate((1, -1))]
    return H.subtract(H.edge_break(H.mesh(o), 0.25), H.mesh(dots), fillet=0.1), 0.06, []


def extractor_hard(q):
    return xprism("extractor", core.rrect(59.0, 92.0, 2.6, 6.1, 1.7, S(q, 3, 10)), 11.9, 13.3)


def safety_hard(q):
    def make():
        plate = lever_plate(q, 0.0, 12.5, 15.0, "sf_plate")
        hub = core.cylinder("sf_hub", 5.0, 10.4, 14.9, S(q, 16, 64), "x", SAFETY)
        thumb = xprism("sf_thumb", core.rounded([(34.2, -1.4, R(q, 1.0)), (37.4, -4.9, R(q, 1.0)), (40.9, -4.9, R(q, 0.8)),
                                                 (40.9, 2.1, R(q, 0.8)), (36.4, 2.6, R(q, 1.0))], S(q, 2, 6)), 14.5, 17.0)
        # the paddle's thumb rest: a raised spoon over its front two thirds, so the lever reads as a swept
        # sculpted paddle, not a flat plate on a drum (round 1 review; the high softens it further)
        rest = xprism("sf_rest", core.rrect(43.0, 51.0, -4.6, 0.5, 2.5, S(q, 3, 10)), 14.5, 15.6)
        return core.union("safety_r", [plate, hub, thumb, rest])
    return both_sides(make, "safety")


def safety_high(o):
    # angled grip grooves on both thumb pieces
    cuts = []
    for side in (1.0, -1.0):
        for k in range(5):
            y = 35.6 + 1.15 * k
            cuts.append(rod("_sfg", (side * 17.3, y - 1.2, 2.8), (side * 17.3, y + 2.2, -5.5), 0.32, 16))
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.8), 0.5)
    return H.subtract(e, H.mesh(cuts), fillet=0.05), 0.06, []


# ============================================================================= barrel


def barrel_hard(q):
    c = R(q, 0.3)
    prof = [(92.0, 7.6 - c), (92.0 + c, 7.6), (112.0, 7.6), (115.5, 7.25), (216.8 - 0.5, 7.25), (216.8, 6.75),
            (216.8, 5.4), (215.9, 4.55), (200.0, 4.55), (199.0, 0.0), (103.0, 0.0), (102.0, 4.95), (92.0, 4.95)]
    o = core.lathe("barrel", prof, S(q, 32, 128), "y")     # 32 in the low: the crown's rim read faceted at 24
    # locking block under the chamber (hidden in battery, seen through the frame top at lock-back)
    lug = core.prism("lug", core.rrect(-6.0, 6.0, -11.6, -5.0, R(q, 1.0), S(q, 2, 6)), 98.0, 113.0, "y")
    core.boolean(o, [lug], "UNION")
    return o


def barrel_high(o):
    return H.edge_break(H.fill_concave(H.mesh(o), 0.4), 0.25), 0.08, []


# ============================================================================= hammer, trigger


HAMMER_ROOT_R = 14.0        # the hammer root's rear face: an arc about the pivot, close to the frame's rear edge


def pivot_arc(r, z0, z1, n=10, centre=None):
    """Points (X, Z) on the rear half of a circle of radius r about the hammer pivot, from height z0 to z1:
    a face on this arc turns into itself when the hammer rotates, so the slot behind it never opens."""
    cx, cz = centre or HAMMER_PIVOT
    return [(cx - math.sqrt(max(r * r - (z - cz) ** 2, 0.0)), z) for z in np.linspace(z0, z1, n)]


def hammer_hard(q):
    o = side_solid("hammer", ring("hammer", q), -3.3, 3.3)
    # the root fills the frame's hammer slot over the whole travel (round 1 review: decocking opened a
    # floorless pocket behind it): its rear face is an arc about the pivot, so turning the hammer slides
    # that face along itself and opens nothing behind it, and its bottom is deep enough (-16.2) that the
    # rear corner stays under the slot floor (-12.9) at +13.3 deg
    root = xprism("_hroot", [(21.0, -9.3), (22.2, -12.6), (22.2, -16.2)] + pivot_arc(HAMMER_ROOT_R, -16.2, -9.3, S(q, 6, 16)),
                  -3.3, 3.3)
    core.boolean(o, [root], "UNION")
    gap = core.offset_poly(OUTLINES["regions"]["slide"], 0.25)
    core.boolean(o, [xprism("_hgap", gap, -10.0, 10.0)])
    return o


def hammer_high(o):
    # serrated spur back (the thumb's purchase): grooves across, following the spur's rear edge
    cuts = []
    for k in range(7):
        a = math.radians(-60 + 18 * k)
        c = Vector((0.0, 15.2, 1.0))
        p = c + Vector((0.0, -4.1 * math.cos(a) - 0.0, 4.1 * math.sin(a)))
        cuts.append(rod("_hk", (-4.0, p.y, p.z), (4.0, p.y, p.z), 0.28, 12))
    e = H.edge_break(H.mesh(o), 0.35)
    return H.subtract(e, H.mesh(cuts), fillet=0.05), 0.06, []


def trigger_hard(q):
    o = side_solid("trigger", ring("trigger", q), -2.9, 2.9)
    root = xprism("_troot", [(85.2, -34.4), (94.6, -34.4), (94.6, -29.1), (87.4, -29.1)], -2.9, 2.9)
    hub = core.cylinder("_thub", 3.2, -2.9, 2.9, S(q, 12, 48), "x", TRIGGER_PIN)
    core.boolean(o, [root, hub], "UNION")
    return o


def trigger_high(o):
    return H.edge_break(H.mesh(o), 0.9), 0.06, []


# ============================================================================= frame


def grip_loft(q, rings_):
    """The grip frame: horizontal rounded-rectangle sections from the frame's top flare down past its
    bottom, back and front from the traced outline (0.4 mm proud, so the side prism trims a narrow
    strap face), the back corners rounded 7 mm and the front 5 mm."""
    zs = [-20.5, -23.0, -25.0, -27.0, -29.0, -31.5, -34.0, -38.0, -44.0, -49.5, -50.5, -56.0, -62.0, -66.0, -70.0,
          -76.0, -84.0, -92.0, -100.0, -106.0, -110.0, -113.5, -117.4]
    if q <= 1:
        zs = [-20.5, -24.0, -27.0, -30.0, -34.0, -42.0, -49.5, -50.5, -58.0, -66.0, -74.0, -86.0, -98.0, -108.0, -113.5, -117.4]
    n = S(q, 3, 12)
    secs = []
    for z in zs:
        zc = max(min(z, -20.6), -116.0)
        xb = x_at(rings_, zc, "min", (-5.0, 60.0)) - 0.4
        if z > -29.5:
            xb = max(xb, 14.0)
        if z >= -50.0:
            xf = 74.0
        elif z >= -66.0:
            xf = 71.0
        else:
            xf = x_at(rings_, zc, "max", (20.0, 80.0)) + 0.4
        t = min(max((z + 20.5) / -6.5, 0.0), 1.0)          # 0 at -20.5, 1 at -27
        w = FR_W + (GRIP_W - FR_W) * t
        secs.append((z, rrect4(-w, w, xb, xf, (7.0, 5.0, 5.0, 7.0), n)))
    return core.loft("grip_loft", secs)


def frame_hard(q):
    rr = ring("frame", q)
    side = side_solid("fr_side", rr, -25.0, 25.0)
    upper = xprism("fr_upper", [(-5.0, -5.0), (216.0, -5.0), (216.0, -33.95), (63.5, -33.95), (63.5, -28.0), (-5.0, -28.0)],
                   -FR_W, FR_W)
    # plan: the dust cover narrows ahead of X 182 to about 17.6 mm at its front (the top view's outline
    # beside the slide nose: +-12.3 at 186, 10.7 at 190, 9.4 at 200, 8.7 at 206; round 1 review), its
    # front corners rounded (in the high: in the low each extra plan point runs down the whole frame side)
    nose = [(FR_W, 181.0, 5.0), (10.4, 191.0, 6.0), (9.2, 204.0, 3.0), (8.6, 209.5, 2.5)]
    nose = [(x, y, r if q > 1 else 0.0) for x, y, r in nose]
    tang = core.prism("fr_tang", core.rounded([(5.0, -1.0), (FR_W, 7.0, 6.0)] + [(x, y, r) for x, y, r in nose]
                                              + [(-x, y, r) for x, y, r in nose[::-1]] + [(-FR_W, 7.0, 6.0),
                                              (-5.0, -1.0)], S(q, 3, 10)), -40.0, 0.0, "z")
    upper = core.intersect("fr_upper", [upper, tang])
    guard = xprism("fr_guard", [(66.0, -33.0), (140.0, -33.0), (140.0, -70.0), (66.0, -70.0)], -GUARD_W, GUARD_W)
    zones = core.union("fr_zones", [upper, grip_loft(q, rr), guard])
    body = core.intersect("frame", [side, zones])
    # recoil spring guide end, magazine release bezel (left), static
    adds = [core.cylinder("guide", 2.25, 128.0, 208.9, S(q, 12, 48), "y", (0.0, GUIDE_Z)),
            core.cylinder("bezel", 5.8, -17.0, -15.6, S(q, 16, 64), "x", MAG_REL)]
    core.boolean(body, adds, "UNION")
    m = mag_matrix()
    well = core.prism("mag_well", mag_section(q, 0.45), -12.0, 28.0, "z")
    well.data.transform(m)
    cuts = [well,
            core.box("hammer_slot", -3.65, 3.65, 8.0, 24.0, -12.9, 2.0),     # open behind: full cock swings the spur back
            core.box("trigger_slot", -3.2, 3.2, 84.2, 97.6, -34.6, -30.4),
            core.box("guide_channel", -7.6, 7.6, 125.0, 206.0, -23.6, -5.0),
            core.cylinder("bezel_hole", 3.9, -20.0, -14.5, S(q, 12, 48), "x", MAG_REL),
            core.cylinder("relhole_r", 5.2, 15.4, 20.0, S(q, 14, 56), "x", MAG_REL_R)]
    core.boolean(body, cuts)
    return body


def frame_high(o):
    rr = ring("frame", 3)
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.6), 0.5)
    cuts = []
    # front strap: vertical grooves along the strap (rectified photo, X 54..62 seen edge-on, Z -75..-115)
    zs = np.linspace(-72.0, -114.5, 12)
    path = [(x_at(rr, z, "max", (20.0, 80.0)), z) for z in zs]
    for k in range(-6, 7):
        xo = k * 1.45
        for (y0, z0), (y1, z1) in zip(path, path[1:]):
            cuts.append(rod("_fsg", (xo, y0 + 0.05, z0), (xo, y1 + 0.05, z1), 0.42, 10))
    # trigger guard front: horizontal finger grooves, pitch 0.9 (dimensions, Z -57.9..-44.4)
    for z in np.arange(-57.9, -44.3, 0.9):
        y = x_at(rr, z, "max", (100.0, 140.0))
        cuts.append(rod("_tgg", (-GUARD_W - 1.0, y + 0.08, z), (GUARD_W + 1.0, y + 0.08, z), 0.3, 10))
    # recoil guide: a seam round its end where it leaves the frame
    ring_cut = core.lathe("_guide_seam", [(207.6, 2.25), (207.6, 2.75), (208.0, 2.75), (208.0, 2.25)], 48, "y", (0.0, GUIDE_Z))
    e = H.subtract(e, H.mesh(cuts + [ring_cut]), fillet=0.08)
    return e, 0.12, []


# ============================================================================= grip panels, screws


def panel_outline(q):
    rr = ring("frame", 3)
    back = [(x_at(rr, z, "min", (-5.0, 60.0)) + 4.2, z) for z in (-44.0, -62.0, -86.0, -108.0)]
    pts = [(41.0, -27.0, 3.0), (63.2, -27.0, 2.0), (61.0, -44.0), (58.6, -62.0, 4.0), (53.8, -82.0, 10.0), (50.2, -100.0, 10.0),
           (46.6, -115.3, 2.5), (5.8, -115.3, 3.0)] + [(x, z, 8.0) for (x, z) in back[::-1]] + [(25.0, -36.0, 4.0), (30.5, -31.0, 4.0)]
    return core.rounded([(p[0], p[1], R(q, p[2]) if len(p) > 2 else 0.0) for p in pts], S(q, 3, 10))


def panel_hard(q, side, name):
    o = xprism(name, panel_outline(q), PANEL_IN, PANEL_OUT)
    cuts = [core.cylinder("_notch", 7.0, PANEL_IN - 1.0, PANEL_OUT + 1.0, S(q, 16, 64), "x", (63.2, -55.7))]
    cuts += [core.cylinder("_cbore", 4.35, PANEL_OUT - 1.6, PANEL_OUT + 1.0, S(q, 14, 56), "x", s) for s in SCREWS]
    core.boolean(o, cuts)
    if side < 0:
        mirror_x(o)
    return o


def field_outline():
    """The checkered field: the panel inset 2.6 mm (the smooth rim), in (X, Z)."""
    return core.offset_poly(panel_outline(3), -2.6)


def panel_high_fn(side):
    def high(o):
        sx = 1.0 if side > 0 else -1.0
        e = H.edge_break(H.mesh(o), 0.9)
        field = core.prism("_field", [(sx * 0 + p[0], p[1]) for p in field_outline()], PANEL_OUT - 0.45, PANEL_OUT + 2.0, "x")
        keep = [core.cylinder("_k_med", MEDALLION[1] + 1.3, PANEL_OUT - 1.0, PANEL_OUT + 3.0, 96, "x", MEDALLION[0])]
        keep += [core.cylinder("_k_scr", 5.1, PANEL_OUT - 1.0, PANEL_OUT + 3.0, 64, "x", s) for s in SCREWS]
        keep += [core.cylinder("_k_notch", 9.0, PANEL_OUT - 1.0, PANEL_OUT + 3.0, 64, "x", (63.2, -55.7))]
        # the kept islands (medallion, screws, the thumb notch) come off the field as SDFs: the exact
        # boolean of the field prism and the cylinders came out empty, which left the high without its
        # pocket and the checkering buried under the flat face (only the pyramid tips showed)
        # the medallion sits 0.3 mm under the panel face inside a 0.6 mm groove (the photo's is flush or
        # a little under, never proud; round 1 review: a raised plain disc read as a placeholder button)
        groove = core.lathe("_med_groove", [(PANEL_OUT - 0.6, MEDALLION[1]), (PANEL_OUT + 2.0, MEDALLION[1]),
                                            (PANEL_OUT + 2.0, MEDALLION[1] + 0.6), (PANEL_OUT - 0.6, MEDALLION[1] + 0.6)],
                            128, "x", MEDALLION[0])
        sink = core.cylinder("_med_sink", MEDALLION[1] + 0.05, PANEL_OUT - 0.3, PANEL_OUT + 2.0, 128, "x", MEDALLION[0])
        if sx < 0:
            mirror_x(field)
            mirror_x(groove)
            mirror_x(sink)
            for k in keep:
                mirror_x(k)
        e = H.subtract(e, H.subtract(H.mesh([field]), H.mesh(keep)), fillet=0.25)
        e = H.subtract(e, H.mesh([groove, sink]), fillet=0.1)
        fl = checker_floater(sx, "grip_%s" % ("r" if sx > 0 else "l"))
        return e, 0.1, [fl]
    return high


def checker_floater(sx, name):
    """Diamond checkering on the field, 1.37 mm pitch, long diamonds along the grip axis (measured on the
    DoD photo; dimensions grip_checkering_pitch): a displaced grid whose pyramid tops are the panel face and whose grooves reach the field
    pocket's floor 0.45 mm down (the high's pocket), so the nearest hit is always the checkering."""
    poly = np.asarray(field_outline())
    res = 0.07
    u0, v0 = poly.min(0)
    u1, v1 = poly.max(0)
    nx, ny = int((u1 - u0) / res) + 2, int((v1 - v0) / res) + 2
    U, V = np.meshgrid(u0 + np.arange(nx) * res, v0 + np.arange(ny) * res)
    # the DoD photo's lattice (FFT of the field under the medallion, round 1 review): two groove families
    # at 42 and 105 deg from the bore (pack X), 1.37 mm apart, so long diamonds whose axis is the grip's
    # (73.5 deg) and whose grooves cross at 63 deg; sharp pyramid points (flat 0.05 of the pitch)
    Hh = patterns.checkering(U, V, pitch=1.37, angle=63.0, depth=0.45, flat=0.05, rotate=73.5)
    cu, cv = (U[:-1, :-1] + U[1:, 1:]) / 2, (V[:-1, :-1] + V[1:, 1:]) / 2
    inside = patterns._inside(poly, cu, cv)
    (mx, mz), mr = MEDALLION
    inside &= (cu - mx) ** 2 + (cv - mz) ** 2 > (mr + 1.3) ** 2
    for (sxp, szp) in SCREWS:
        inside &= (cu - sxp) ** 2 + (cv - szp) ** 2 > 5.1 ** 2
    inside &= (cu - 63.2) ** 2 + (cv + 55.7) ** 2 > 9.0 ** 2
    P = np.dstack([sx * (PANEL_OUT + Hh), U, V])
    o = patterns._grid_mesh(name + "_checker_floater", P, inside)
    # _grid_mesh's winding over (u = X, v = Z) faces +x: right as built, the left side's mirror flips it
    if sx < 0:
        o.data.flip_normals()
    o["floater"] = True
    return o


def screws_hard(q):
    objs = []
    for side in (1.0, -1.0):
        for (y, z) in SCREWS:
            s = fasteners.screw(head_d=8.0, head_h=1.6, drive="slot", head="cheese", shank_len=1.2, seat=0.0,
                                edge=R(q, 0.3), segs=S(q, 12, 64), name="screw")
            # head axis +x on the right (seat on the counterbore floor), slot turned a little off vertical
            core.place(s, (side * (PANEL_OUT - 1.6), y, z), (side, 0.0, 0.0), (0.0, math.cos(0.5), math.sin(0.5)))
            objs.append(s)
    return core.join(objs, "screws")


# ============================================================================= small frame parts


def slide_stop_hard(q):
    n = S(q, 3, 10)
    body = xprism("ss_body", core.rounded([(58.0, -13.95), (97.4, -13.95, R(q, 1.0)), (100.4, -19.9, 4.0), (96.0, -24.3, 4.0),
                                           (88.0, -21.2, 6.0), (62.0, -18.8, 2.5), (57.0, -17.6, R(q, 1.0))], n), -15.15, -12.7)
    ledge = xprism("ss_ledge", core.rounded([(56.4, -14.6), (72.0, -14.6), (70.8, -12.9, R(q, 0.6)), (57.2, -12.9, R(q, 0.6))], n),
                   -15.15, -13.6)
    pin = core.cylinder("ss_pin", 2.2, -15.6, -12.5, S(q, 12, 48), "x", SLIDE_STOP_PIVOT)
    return core.union("slide_stop", [body, ledge, pin])


def mag_release_hard(q):
    btn = core.cylinder("mr_btn", 3.6, -20.2, -14.6, S(q, 16, 64), "x", MAG_REL)
    rim = core.cylinder("mr_rim", 4.9, 14.6, 16.0, S(q, 16, 64), "x", MAG_REL_R)
    shaft = rod("mr_shaft", (-15.0, MAG_REL[0], MAG_REL[1]), (15.0, MAG_REL_R[0], MAG_REL_R[1]), 2.4, S(q, 8, 24))
    return core.union("mag_release", [btn, rim, shaft])


def mag_release_high(o):
    slot = core.box("_mr_slot", 15.2, 17.0, MAG_REL_R[0] - 0.5, MAG_REL_R[0] + 0.5, MAG_REL_R[1] - 4.0, MAG_REL_R[1] + 4.0)
    # checkered button face: concentric rings read at this size
    rings_ = [core.lathe("_mr_ring%d" % k, [(-20.6, r), (-19.9, r), (-19.9, r + 0.35), (-20.6, r + 0.35)], 48, "x", MAG_REL)
              for k, r in enumerate((1.0, 2.1))]
    e = H.edge_break(H.mesh(o), 0.35)
    return H.subtract(e, H.mesh([slot] + rings_), fillet=0.05), 0.06, []


def takedown_lever_hard(q):
    body = xprism("td_body", core.rrect(112.0, 124.4, -26.4, -15.2, 4.2, S(q, 3, 10)), -14.5, -12.6)
    knob = core.cylinder("td_knob", 1.9, -15.6, -13.0, S(q, 10, 40), "x", (113.6, -25.0))
    return core.union("takedown_lever", [body, knob])


def takedown_button_hard(q):
    btn = core.cylinder("takedown_btn_r", 4.0, 12.4, 13.8, S(q, 14, 56), "x", (116.0, -19.5))
    # the takedown lever's right-hand end under the button: a flat oval 9.6 x 4.5 mm (DoD photo)
    oval = xprism("takedown_oval", core.rrect(115.8, 125.4, -29.4, -24.9, 2.2, S(q, 4, 12)), 12.4, 13.4)
    return core.union("takedown_btn_r", [btn, oval])


# The exposed trigger bar (right side), traced on the DoD photo (8.37 px/mm, round 1 review): a paddle with a
# big round front end, its straight top just under the slide, and the bar running back and down from its
# lower rear corner under the grip panel's front edge.
TRIGGER_BAR = [(80.0, -17.3, 3.0), (95.5, -16.6, 3.5), (99.0, -20.8, 3.5), (96.7, -25.3, 3.0), (83.0, -25.8, 2.0),
               (75.8, -27.0, 1.0), (66.0, -27.4), (66.0, -24.8), (75.0, -22.8, 2.0), (77.2, -19.5, 2.5)]


def trigger_bar_hard(q):
    pts = [(p[0], p[1], R(q, p[2]) if len(p) > 2 else 0.0) for p in TRIGGER_BAR]
    return xprism("trigger_bar", core.rounded(pts, S(q, 3, 10)), 12.4, 13.3)


def pins_hard(q):
    objs = [core.cylinder("pin_r", 1.4, 12.3, 13.15, S(q, 10, 40), "x", TRIGGER_PIN),
            core.cylinder("pin_l", 1.4, -13.15, -12.3, S(q, 10, 40), "x", TRIGGER_PIN),
            core.cylinder("hpin_r", 1.6, 12.3, 13.1, S(q, 10, 40), "x", HAMMER_PIVOT),
            core.cylinder("hpin_l", 1.6, -13.1, -12.3, S(q, 10, 40), "x", HAMMER_PIVOT)]
    return core.join(objs, "pins")


def lanyard_hard(q):
    ring_ = core.cylinder("ly_ring", 3.3, -12.4, -10.4, S(q, 14, 56), "x", (6.6, -119.6))
    core.boolean(ring_, [core.cylinder("_ly_hole", 1.6, -14.0, -9.0, S(q, 10, 40), "x", (6.6, -119.6))])
    tab = core.box("ly_tab", -12.4, -10.4, 5.2, 8.0, -117.0, -116.0)
    return core.union("lanyard_loop", [ring_, tab])


def small_high(r, voxel=0.06):
    def high(o):
        return H.edge_break(H.mesh(o), r), voxel, []
    return high


# ============================================================================= magazine


def magazine_hard(q):
    body = core.prism("mag_body", mag_section(q), -1.0, 104.0, "z")
    body.data.transform(mag_matrix())
    # level top (feed lips) under the top round
    core.boolean(body, [core.box("_mag_top", -20.0, 20.0, 0.0, 120.0, MAG_TOP, 10.0)])
    return body


def magazine_high(o):
    m = mag_matrix()
    holes = []
    for k, u in enumerate((22.0, 36.0, 50.0, 64.0, 78.0)):
        p0 = m @ Vector((0.0, -MAG_HALF[1] - 1.0, u))
        p1 = m @ Vector((0.0, -MAG_HALF[1] + 0.9, u))
        holes.append(rod("_wit%d" % k, p0, p1, 1.4, 24))
    e = H.edge_break(H.mesh(o), 0.4)
    return H.subtract(e, H.mesh(holes), fillet=0.1), 0.1, []


def mag_base_hard(q):
    side = side_solid("mb_side", ring("floorplate", q), -12.5, 12.5)
    plan = core.prism("mb_plan", core.rrect(-12.5, 12.5, 13.0, 57.6, 5.0, S(q, 3, 10)), -130.0, -110.0, "z")
    return core.intersect("mag_base", [side, plan])


def mag_round_hard(q):
    """The top round, a 9 x 19 mm cartridge lying in the feed lips (brass case, jacketed bullet)."""
    # case head 1.2 mm ahead of the body's back wall at the lips
    x0 = MAG_O[0] + math.tan(MAG_A) * (MAG_TOP - MAG_O[1]) - MAG_HALF[1] / math.cos(MAG_A) + 1.2
    prof = [(x0, 0.0), (x0, 4.75), (x0 + 0.8, 4.75), (x0 + 1.2, 4.3), (x0 + 1.9, 4.3), (x0 + 2.3, 4.85), (x0 + 19.1, 4.9),
            (x0 + 19.1, 4.52), (x0 + 22.0, 4.35), (x0 + 25.8, 3.2), (x0 + 28.6, 1.6), (x0 + 29.7, 0.0)]
    o = core.lathe("mag_round", prof, S(q, 16, 64), "y", (0.0, -19.6))
    return o


def mag_round_high(o):
    return H.edge_break(H.mesh(o), 0.15), 0.05, []


# ============================================================================= the part table


class Part:
    def __init__(self, name, node, hard, high, parent="WaspVK9_LOD0", chamfer=0.5, angle=30.0, density="hero",
                 sdf=True):
        self.name, self.node, self.hard, self.high, self.parent = name, node, hard, high, parent
        self.chamfer, self.angle, self.density, self.sdf = chamfer, angle, density, sdf


ROOT = "WaspVK9_LOD0"
PARTS = [
    Part("frame", ROOT, frame_hard, frame_high, parent=None, chamfer=0.5),
    Part("slide", "Slide", slide_hard, slide_high, chamfer=0.45),
    Part("rear_sight", "RearSight", rear_sight_hard, rear_sight_high, parent="Slide", chamfer=0.3),
    Part("extractor", "Extractor", extractor_hard, small_high(0.3), parent="Slide", chamfer=0.3),
    Part("safety", "Safety", safety_hard, safety_high, parent="Slide", chamfer=0.35),
    Part("barrel", "Barrel", barrel_hard, barrel_high, chamfer=0.3),
    Part("hammer", "Hammer", hammer_hard, hammer_high, chamfer=0.35),
    Part("trigger", "Trigger", trigger_hard, trigger_high, chamfer=0.6),
    Part("slide_stop", "SlideStop", slide_stop_hard, small_high(0.35), chamfer=0.35),
    Part("mag_release", "MagRelease", mag_release_hard, mag_release_high, chamfer=0.35),
    Part("grip_r", "GripR", lambda q: panel_hard(q, 1.0, "grip_r"), panel_high_fn(1.0), chamfer=0.6),
    Part("grip_l", "GripL", lambda q: panel_hard(q, -1.0, "grip_l"), panel_high_fn(-1.0), chamfer=0.6),
    Part("screw_grip", "GripScrews", screws_hard, None, chamfer=0.0, density="small", sdf=False),
    Part("takedown_lever", "TakedownLever", takedown_lever_hard, small_high(0.4), chamfer=0.35, density="small"),
    Part("takedown_btn_r", "TakedownButton", takedown_button_hard, small_high(0.45), chamfer=0.35, density="small"),
    Part("trigger_bar", "TriggerBar", trigger_bar_hard, small_high(0.3), chamfer=0.3, density="small"),
    Part("pins", "Pins", pins_hard, small_high(0.2, 0.05), chamfer=0.2, density="small"),
    Part("lanyard_loop", "LanyardLoop", lanyard_hard, small_high(0.35), chamfer=0.3, density="small"),
    Part("magazine", "Magazine", magazine_hard, magazine_high, chamfer=0.4, density="mag"),
    Part("mag_base", "MagBase", mag_base_hard, small_high(0.7, 0.08), parent="Magazine", chamfer=0.5, density="mag"),
    Part("mag_round", "MagRound", mag_round_hard, mag_round_high, parent="Magazine", chamfer=0.2, density="mag"),
]
BY_NAME = {p.name: p for p in PARTS}

# Moving parts (rig.json "parts"): pivot and axis in the pack frame (X, Y, Z mm) / pack axes; build.py
# turns them into Unity model space. travel in mm (slide) or degrees (rotate).
RIG = {
    "slide": {"move": "slide", "pivot": (92.0, 0.0, 0.0), "axis": (-1, 0, 0), "travel": 43.0,
              "note": "rest in battery; travel 43 mm to the slide-stop lock (dimensions slide_travel, low confidence); "
                      "RearSight, Extractor and Safety are its children"},
    "barrel": {"move": "slide", "pivot": (92.0, 0.0, 0.0), "axis": (-1, 0, 0), "travel": 8.0,
               "note": "moves with the slide for its first 8 mm (barrel_unlock_travel, estimate), then stays"},
    "hammer": {"move": "rotate", "pivot": (HAMMER_PIVOT[0], 0.0, HAMMER_PIVOT[1]), "axis": (0, 1, 0), "travel": 13.3,
               "note": "rest cocked (the DoD photo); +13.3 deg about +Y (pack right) swings the spur forward to the down "
                       "position the M9 photos show (spur hole 15.2,0.9 -> 20.0,4.3)"},
    "trigger": {"move": "rotate", "pivot": (TRIGGER_PIN[0], 0.0, TRIGGER_PIN[1]), "axis": (0, 1, 0), "travel": 12.0,
                "note": "rest single-action; +12 deg about +Y (pack right) swings the blade rearward"},
    "safety": {"move": "rotate", "pivot": (SAFETY[0], 0.0, SAFETY[1]), "axis": (0, 1, 0), "travel": 55.0,
               "note": "rest up (fire); 55 deg down = safe / decock; a child of Slide (pivot in model space at the slide's rest)"},
    "trigger_bar": {"move": "slide", "pivot": (88.0, 12.85, -22.0), "axis": (-1, 0, 0), "travel": 4.0,
                    "note": "rides back 4 mm with the trigger pull (parts.json trigger_bar)"},
    "slide_stop": {"move": "rotate", "pivot": (SLIDE_STOP_PIVOT[0], 0.0, SLIDE_STOP_PIVOT[1]), "axis": (0, 1, 0),
                   "travel": 5.0, "note": "rest down; 5 deg lifts the thumb ledge into the slide's notch (lock-back on empty)"},
    "mag_release": {"move": "slide", "pivot": (MAG_REL[0], -17.0, MAG_REL[1]), "axis": (0, 1, 0), "travel": 3.0,
                    "note": "pushed from the left toward +Y (pack right), 3 mm"},
    "magazine": {"move": "slide", "pivot": (MAG_O[0], 0.0, MAG_O[1]), "axis": (-math.sin(MAG_A), 0, -math.cos(MAG_A)),
                 "travel": 120.0, "note": "drops along its own axis, 17 deg from vertical (top forward); MagBase and MagRound "
                                          "are its children"},
}

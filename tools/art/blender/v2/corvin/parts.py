"""
CorvinAR7 (M4-pattern carbine) v2: every part as one feature recipe (recipe.py) in the reference
pack's frame (docs/art/reference/CorvinAR7: mm, x right, y forward along the bore, z up from it; origin
on the old build's trigger reference, the upper receiver's front face at y 114.72).

Each part says: its rig name (the game drives magazine, bolt_carrier, charging_handle, trigger,
bolt_catch, mag_release and dust_cover by name), the FBX node, the finish part (finishes.json
weapons.CorvinAR7.parts), the recipe, the high's edge break and voxel, the low's chamfer (0 on every part:
a 0.4 mm chamfer on the low cost 1.5 to 3 times the triangles; the high's edge breaks reach the
screen through the normal map), the triangle allocation the low's segment level is fitted to (about
55 % of the asset on what the first-person camera sees: upper receiver, charging handle, rear sight,
the rail and the handguard), and the motion (pack parts.json; build.py checks
each with a test point and writes it to the rig in the game's model space).

Shapes follow the pack: the side mask's per-part outlines (silhouette_side_parts.png, 0.25 mm/px) for
outlines, dimensions.json for the measured positions (pins, selector, controls, port, sights) and the
real type's published widths where the masks have none. Where the pack's numbers disagree with the
mask the mask wins, and the recipe's docstring says so.
"""
import math

from mathutils import Matrix

from recipe import Break, Close, Inter, Solid, Sub, Union, hi_only
from kit import core, fasteners, rails, turned

# ============================================================================= pack numbers (mm)

PARTING = -10.6                     # upper / lower parting line over the bore
TAKEDOWN = (-50.97, -16.1)          # (y, z)
PIVOT = (114.17, -15.28)
SELECTOR = (-30.14, -27.08)
HAMMER = (19.72, -24.79)
TRIGGER = (-0.83, -31.74)
MAG_REL = (35.14, -26.88)
TG_FRONT = (31.2, -73.4)            # trigger-guard front roll pin: behind the magazine's rear edge (mask)
BC_PIN = (-12.8, -15.5)             # bolt-catch roll pin axis (x, z), along y
# dust-cover hinge rod axis x: the pack's 12.8 is 0.2 mm inside the upper's wall (x 13), so the cover
# turned its 175 degrees would sit 2 mm inside the receiver; at 14.0 (1.2 mm off the pack, the gate
# allows 3) it hangs outside the wall and the magazine well (x 13.2) as on the photo
DC_HINGE_X = 14.0
W_FCG, W_MW, W_FLARE = 11.2, 13.2, 15.4   # flare: a 2.2 mm lip round the well's mouth (round 1 review)
# Edge breaks of the highs (round 1 review: the hip frame's highlight span was 10.6, the gate asks 12;
# a 0.3 mm round is a pixel at hip and the specular AA swallows it). Machined hard-coat edges carry a
# 0.4 to 0.6 mm break; the normal map carries them a little over that so they read on a phone.
EB_BODY, EB_SMALL = 0.6, 0.45
LOWER_REAR, TOWER_FRONT = -81.3, -77.0
UPPER_REAR, UPPER_REAR_TOP, UPPER_FRONT = -77.0, -81.3, 114.72
RAIL_REAR = -75.6                   # the receiver rail's rear end (mask: the ledge behind it is the charging handle)
RT = 31.65                          # rail top
RAIL_PHASE = -19.78
FA_AXIS = (16.5, 12.5)              # forward-assist axis (x, z), parallel to y
HG_Y = (115.32, 370.5)              # handguard
HG_HALF = 19.6
HG_BOTTOM = -19.0
MUZZLE_Y = 516.6
FH_Y = 468.0
SIGHT_Z = 66.5


def S(hi, n_hi, n_lo):
    return n_hi if hi else n_lo


def px(name, pts, x0, x1):
    """(y, z) outline extruded along x."""
    return core.prism(name, pts, x0, x1, "x")


def py(name, pts, y0, y1):
    """(x, z) outline extruded along y."""
    return core.prism(name, pts, y0, y1, "y")


def pz(name, pts_yx, z0, z1):
    """(y, x) outline extruded along z."""
    return core.prism(name, [(x, y) for (y, x) in pts_yx], z0, z1, "z")


def cyl_x(name, r, x0, x1, y, z, segs):
    return core.cylinder(name, r, x0, x1, segs, "x", (y, z))


def cyl_y(name, r, y0, y1, x, z, segs):
    return core.cylinder(name, r, y0, y1, segs, "y", (x, z))


def lathe_y(name, prof, segs, x=0.0, z=0.0, a0=0.0):
    """(y, r) closed outline revolved round the axis parallel to y through (x, z)."""
    return core.lathe(name, prof, segs, "y", (x, z), a0=a0)


def lathe_x(name, prof, segs, y=0.0, z=0.0):
    """(x, r) closed outline revolved round the axis parallel to x through (y, z)."""
    return core.lathe(name, prof, segs, "x", (y, z))


def rbox(name, x0, x1, y0, y1, z0, z1, r, n):
    """Box with its four z-parallel edges rounded r."""
    return core.prism(name, core.rrect(x0, x1, y0, y1, r, n), z0, z1, "z")


def turn(o, deg, axis, about):
    """Rotate an object's mesh by deg about an axis ("X", "Y", "Z") through a point."""
    m = Matrix.Translation(about) @ Matrix.Rotation(math.radians(deg), 4, axis) @ Matrix.Translation([-v for v in about])
    o.data.transform(m)
    o.data.update()
    return o


# ============================================================================= upper receiver


def upper_side(n, arc_n):
    pts = [(UPPER_REAR, PARTING), (107.17, PARTING, 1.5)] + core.arc(PIVOT, 7.0, 180.0, 270.0, arc_n)[1:] + \
          [(UPPER_FRONT, PIVOT[1] - 7.0), (UPPER_FRONT, 40.0), (UPPER_REAR_TOP, 40.0), (UPPER_REAR_TOP, 18.5), (UPPER_REAR, 18.5, 1.0)]
    return core.rounded(pts, n)


def upper_section(n):
    return core.rounded([(-13.0, PARTING), (13.0, PARTING), (13.0, 8.5, 3.0), (12.4, 13.2, 2.0), (10.2, 18.4, 1.5), (8.6, 21.4),
                         (-8.6, 21.4), (-10.2, 18.4, 1.5), (-12.4, 13.2, 2.0), (-13.0, 8.5, 3.0)], n)


FA_REAR, FA_TIP = -72.5, -9.5


def _taper(y, y0, y1, p):
    s = min(1.0, max(0.0, (y - y0) / (y1 - y0)))
    return (1.0 - s ** p) ** (1.0 / p)


def _taper_c2(y, y0, y1):
    s = min(1.0, max(0.0, (y - y0) / (y1 - y0)))
    return max(0.0, 1.0 - s ** 3 * (2.45 - 1.45 * s)) ** (1.0 / 2.4)


def fa_bottom(y):
    return -4.5 + 0.006 * (y + 45.0) ** 2


def fa_section(y, n):
    """Forward-assist housing section (x, z) at y (proof.py, measured on the rectified photo)."""
    g = _taper_c2(y, -58.0, FA_TIP)
    ru = 0.3 + 7.0 * g
    cx, zc = 12.0 + 4.5 * g, 12.5 - 0.075 * (y - FA_REAR)
    b = zc - (zc - fa_bottom(y)) * _taper(y, -30.0, FA_TIP, 3.0)
    px_, pz_ = 11.0, b
    vx, vz = px_ - cx, pz_ - zc
    d = math.hypot(vx, vz)
    a0 = math.atan2(vz, vx) + (math.acos(min(1.0, ru / d)) if d > ru * 1.001 else 0.0)
    a0 = a0 if a0 > -math.pi else a0 + 2 * math.pi
    angs = [a0 + (math.pi / 2 - a0) * k / n for k in range(n)] + [math.pi / 2 + (math.pi / 2) * k / (n // 2) for k in range(n // 2 + 1)]
    arc = [(cx + ru * math.cos(a), zc + ru * math.sin(a)) for a in angs]
    return core.dedupe([(px_, pz_)] + arc + [(6.0, zc), (6.0, b)])


def fa_fairing(name, stations, n, ring):
    import hp_sdf as H
    ys = [FA_REAR + (FA_TIP - FA_REAR) * (1.0 - (1.0 - k / stations) ** 1.6) for k in range(stations + 1)]
    return H.loft_y(name, [(y, fa_section(y, n)) for y in ys], n=ring)


def deflector(name, n):
    """Brass deflector: a tent at the wall (x 8) lofted to a smaller triangle leaning out to the port."""
    wall = core.rounded([(-0.5, 7.0, 1.0), (25.0, 7.0, 1.0), (25.0, 14.0, 2.0), (12.5, 28.5, 3.5), (6.5, 28.5, 3.0), (0.0, 22.0, 2.0)], n)
    face = core.rounded([(1.5, 8.5, 1.5), (21.5, 8.5, 1.0), (22.3, 9.3, 0.5), (11.3, 20.3, 1.5), (10.0, 20.3, 1.5), (2.0, 10.5, 1.2)], n)
    o = core.loft(name, [(8.0, wall), (14.5, face)])
    for v in o.data.vertices:
        a, u, w = v.co.z, v.co.x, v.co.y
        if a > 10.0:
            a = 14.5 + 4.0 * max(0.0, u) / 22.0
        v.co = (a, u, w)
    o.data.update()
    return o


def bolt_bore(name, y0, y1, n):
    a0 = math.degrees(math.atan2(-math.sqrt(10.5 ** 2 - 9.0 ** 2), 9.0))
    sec = [(9.0, -20.0)] + core.arc((0.0, 0.0), 10.5, a0, 180.0 - a0, n) + [(-9.0, -20.0)]
    return core.prism(name, sec, y0, y1, "y")


def upper_recipe(L):
    """L: the low's segment level (1 coarse .. 4 fine)."""
    def body(hi):
        return core.intersect("up_body", [py("up_sec", upper_section(S(hi, 6, L)), UPPER_REAR_TOP - 5, UPPER_FRONT + 5),
                                          px("up_side", upper_side(S(hi, 6, L), S(hi, 12, 1 + L)), -40, 40)])
    rail = Solid("up_rail", lambda hi: rails.picatinny(RAIL_REAR, UPPER_FRONT, phase=RAIL_PHASE, top_z=RT, base_z=20.4, end_chamfer=1.0,
                                                       name="up_rail", slots=False))
    fa = Solid("fa", lambda hi: fa_fairing("fa", S(hi, 64, 3 + 2 * L), S(hi, 16, 2 + L), S(hi, 128, 8 + 4 * L)))
    defl = Solid("defl", lambda hi: deflector("defl", S(hi, 8, 2)))
    lug_slot = Solid("lug_slot", lambda hi: core.box("lug_slot", -6.6, 6.6, 104.0, 130.0, -40.0, PARTING + 0.4))
    bore = Solid("bore", lambda hi: bolt_bore("bore", UPPER_REAR_TOP - 5, UPPER_FRONT + 5, S(hi, 48, 6 + 2 * L)))
    slots = Solid("slots", lambda hi: rails.picatinny_slot_cutters(RAIL_REAR, UPPER_FRONT, RAIL_PHASE, RT))
    # the charging handle's T nests in a notch at the rear: the receiver's ears either side of it
    notch = Solid("ch_notch", lambda hi: rbox("ch_notch", -9.7, 9.7, UPPER_REAR_TOP - 3, RAIL_REAR + 0.3, 12.0, 40.0, 1.2, S(hi, 4, 1)))
    port = Solid("port", lambda hi: px("port", core.rrect(27.0, 101.0, 2.0, 15.0, 2.0, S(hi, 6, 1)), 0.0, 25.0))
    fa_bore = Solid("fa_bore", lambda hi: cyl_y("fa_bore", 5.6, -80.0, -69.0, FA_AXIS[0], FA_AXIS[1], S(hi, 64, 6 + 2 * L)))
    # hinge lugs for the dust cover rod under the port (fore and aft of the cover)
    hinge = Solid("hinge", lambda hi: [cyl_y("hinge%d" % k, 1.9, y0, y1, DC_HINGE_X, 0.0, S(hi, 24, 6)) for k, (y0, y1) in
                                       enumerate(((21.5, 25.2), (103.3, 107.0)))])
    rod = hi_only(Solid("rod", lambda hi: cyl_y("rod", 1.0, 20.5, 108.0, DC_HINGE_X, 0.0, 24)))
    pivot_hole = hi_only(Solid("pivot_hole", lambda hi: cyl_x("pivot_hole", 3.2, -30, 30, PIVOT[0], PIVOT[1], 48)))
    tree = Union(Solid("up_body", body), rail, fillet=0.6)
    tree = Union(tree, fa, Break(defl, 1.2), fillet=2.4)
    tree = Union(tree, hinge, fillet=0.5)
    tree = Sub(tree, lug_slot, bore, slots, notch)
    tree = Sub(tree, port, fa_bore, fillet=0.6)
    tree = Sub(tree, pivot_hole)
    tree = Union(tree, rod)
    return Break(tree, EB_BODY)


# ============================================================================= lower receiver


def lower_side(n, arc_n):
    """Side outline: the buffer-tower ring at the rear, the grip seat (z -42) and the trigger-housing
    walls down to the guard opening (z -51), the pivot lug at the front (mask)."""
    a = math.degrees(math.asin((PARTING - PIVOT[1]) / 6.3))
    lug = core.arc(PIVOT, 6.3, -86.0, a, arc_n)
    pts = [(LOWER_REAR, PARTING), (LOWER_REAR, -33.4, 1.0), (-72.0, -35.2, 5.0), (-62.0, -42.0, 4.0), (-14.6, -42.0, 0.6),
           (-14.6, -51.0, 0.8), (27.0, -51.0, 1.5), (30.0, -40.0), (107.4, -40.0), (107.4, -34.0, 1.0), (112.4, -30.2, 2.0),
           (114.6, -27.6, 1.0), (114.6, -21.6)] + lug[1:-1] + \
          [(lug[-1][0], lug[-1][1], 1.0)]
    return core.rounded(pts, n)


def lower_top(n):
    half = [(-82.0, W_FCG), (24.0, W_FCG, 0.8), (24.0, W_MW, 0.8), (108.0, W_MW), (108.0, 6.3, 1.5), (121.0, 6.3)]
    return core.rounded(half + [(y, -x, *r) for (y, x, *r) in half[::-1]], n)


def magwell_side(n):
    """The magazine well's side outline (mask: the mouth is level at z -63.9, the front flare's corner
    at (111.7, -57.3))."""
    return core.rounded([(25.0, -38.0), (25.0, -50.6, 1.5), (30.4, -53.1, 3.0), (35.4, -59.0, 3.0), (36.1, -63.9, 0.8),
                         (109.4, -63.9, 1.2), (111.7, -58.6, 1.5), (111.9, -56.1, 1.2), (109.1, -53.9, 2.0),
                         (107.4, -33.1, 2.0), (110.0, -31.0), (110.0, -25.0), (25.0, -25.0)], n)


def magwell_section(n):
    """Section (x, z offset from the mouth): the flare lip at the mouth, the walls above."""
    return core.rounded([(-W_FLARE, -64.5), (W_FLARE, -64.5), (W_FLARE, -62.4, 1.2), (W_MW + 0.4, -59.0, 2.0), (W_MW, -55.0, 4.0), (W_MW, -20.0),
                         (-W_MW, -20.0), (-W_MW, -55.0, 4.0), (-W_MW - 0.4, -59.0, 2.0), (-W_FLARE, -62.4, 1.2)], n)


def guard_side(n):
    """Trigger guard (y, z): the rear hook down to the grip's front strap, the bar (bottom -77.9, top
    -71.7) and the front ear up to the magazine well; less the finger opening (mask: rear arc to y
    -13.9 at z -60, front following the magazine well's rear edge)."""
    return core.rounded([(-17.0, -44.0), (-17.0, -68.0, 3.0), (-19.6, -77.9, 1.5), (33.0, -77.9, 3.0), (37.4, -73.5, 2.5), (37.4, -58.0),
                         (33.0, -44.0)], n)


def guard_opening(n):
    return core.rounded([(-9.5, -50.4), (24.0, -50.4, 2.0), (30.4, -53.1, 3.0), (34.6, -57.0, 2.5), (35.6, -61.0, 2.5), (35.0, -66.0, 2.0),
                         (31.0, -71.7, 2.0), (-3.0, -71.7, 2.0), (-5.9, -70.0, 2.5), (-11.4, -65.2, 3.0), (-13.9, -60.0, 3.0),
                         (-13.1, -55.0, 2.5), (-9.9, -52.0, 1.5)], n)


def fence_outline(n):
    """Magazine-release fence: a crescent rib round the button's lower half (right side)."""
    c = MAG_REL
    outer = core.arc(c, 9.4, 150.0, 390.0, max(4, 3 * n))
    inner = core.arc(c, 5.6, 390.0, 150.0, max(4, 3 * n))
    return core.dedupe(outer + inner)


def lower_recipe(L):
    def body(hi):
        return core.intersect("lw_body", [px("lw_side", lower_side(S(hi, 6, L), S(hi, 16, 2 + L)), -40, 40),
                                          pz("lw_top", lower_top(S(hi, 4, 1)), -150, 60)])
    tower = Solid("tower", lambda hi: cyl_y("tower", 17.5, LOWER_REAR, TOWER_FRONT, 0.0, 0.0, S(hi, 128, 8 + 4 * L)))
    mw = Solid("mw", lambda hi: core.intersect("mw", [py("mw_sec", magwell_section(S(hi, 8, L)), 20.0, 114.0),
                                                      px("mw_side", magwell_side(S(hi, 8, L)), -30, 30)]))
    guard = Solid("guard", lambda hi: px("guard", guard_side(S(hi, 6, L)), -6.3, 6.3))
    opening = Solid("opening", lambda hi: px("opening", guard_opening(S(hi, 6, L)), -20.0, 20.0))
    fence = Solid("fence", lambda hi: px("fence", fence_outline(S(hi, 6, L)), W_FCG - 0.5, W_FCG + 2.8))
    ears = Solid("bc_ears", lambda hi: [core.prism("bc_ear%d" % k, core.rounded([(-10.0, -19.6), (-16.4, -19.6, 3.8), (-16.4, -11.4, 3.8),
                                                                                  (-10.0, -11.4)], S(hi, 8, 1)), y, y + 4.0, "y")
                                        for k, y in enumerate((19.0, 31.6))])
    well = Solid("well", lambda hi: rbox("well", -11.45, 11.45, 38.0, 105.6, -70.0, 30.0, 2.5, S(hi, 6, 1)))
    funnel = Solid("funnel", lambda hi: core.loft("funnel", [(-70.0, core.rrect(-12.9, 12.9, 36.8, 106.8, 3.6, S(hi, 6, 1))),
                                                             (-63.9, core.rrect(-12.9, 12.9, 36.8, 106.8, 3.6, S(hi, 6, 1))),
                                                             (-62.4, core.rrect(-11.45, 11.45, 38.0, 105.6, 2.5, S(hi, 6, 1))),
                                                             (-55.0, core.rrect(-11.45, 11.45, 38.0, 105.6, 2.5, S(hi, 6, 1)))]))
    tslot = Solid("tslot", lambda hi: rbox("tslot", -3.4, 3.4, -6.0, 10.0, -60.0, -36.0, 1.2, S(hi, 4, 1)))
    rpocket = hi_only(Solid("rel_pocket", lambda hi: cyl_x("rel_pocket", 5.0, W_FCG - 0.6, 20.0, MAG_REL[0], MAG_REL[1], 64)))
    # pin ends where nothing of the pins part covers them (the right side; the hip camera does not see it)
    def right_pins(hi):
        out = []
        for (y, z), r, proud in ((TAKEDOWN, 3.17, 0.3), (PIVOT, 3.17, 0.3), (HAMMER, 1.95, 0.15), (TRIGGER, 1.95, 0.15)):
            out.append(cyl_x("rp", r, 0.0, W_FCG + proud, y, z, 32))
        out.append(cyl_x("tg_pin", 1.59, 0.0, 6.45, TG_FRONT[0], TG_FRONT[1], 24))
        out.append(cyl_x("tg_pin_l", 1.59, -6.45, 0.0, TG_FRONT[0], TG_FRONT[1], 24))
        return out
    pins = hi_only(Solid("right_pins", right_pins))
    tree = Union(Solid("lw_body", body), tower, fillet=1.2)
    tree = Union(tree, mw)
    tree = Union(tree, guard, fillet=1.6)
    tree = Union(tree, fence, fillet=0.8)
    tree = Sub(tree, well, funnel, tslot, opening, rpocket)
    tree = Union(tree, ears, fillet=0.8)
    tree = Union(tree, pins)
    return Break(tree, EB_BODY)


# ============================================================================= pins, screws, forward assist (black oxide)


def pins_recipe(L):
    def heads(hi):
        out = []
        for (y, z), x0, tag in ((TAKEDOWN, -W_FCG, "takedown"), (PIVOT, -13.0, "pivot")):
            if hi:
                o = fasteners.push_pin(name=tag, groove=None, length=4.0)
                core.place(o, (x0, y, z), (-1.0, 0.0, 0.0), (0.0, 1.0, 0.0))
            else:
                # the high's 6.35 shank 3.9 mm in: the low's inner end matches it (an inner face short of the
                # shank cast its cage rays from inside the high and baked inverted)
                o = lathe_x(tag, [(x0 + 3.9, 0.0), (x0 + 3.9, 3.175), (x0 - 0.1, 3.175), (x0 - 0.1, 4.7), (x0 - 1.25, 4.7),
                                  (x0 - 1.6, 4.2), (x0 - 1.6, 0.0)], 24, y, z)
            out.append(o)
        for (y, z), tag in ((HAMMER, "hammer"), (TRIGGER, "trigger_pin")):
            if hi:
                o = fasteners.pin(3.91, 4.0, proud=0.3, name=tag, dimple=0.2 if tag == "trigger_pin" else 0.0)
                core.place(o, (-W_FCG, y, z), (-1.0, 0.0, 0.0), (0.0, 1.0, 0.0))
            else:
                o = lathe_x(tag, [(-W_FCG + 3.7, 0.0), (-W_FCG + 3.7, 1.95), (-W_FCG - 0.3, 1.95), (-W_FCG - 0.3, 0.0)], 16, y, z)
            out.append(o)
        # the selector shaft's end on the right (static: nothing in the game turns the selector)
        out.append(lathe_x("sel_end", [(W_FCG - 0.4, 0.0), (W_FCG - 0.4, 4.3), (W_FCG + 0.35, 4.3), (W_FCG + 0.55, 4.1), (W_FCG + 0.55, 0.0)],
                           S(hi, 48, 20), SELECTOR[0], SELECTOR[1]))
        # forward assist button: the plunger's round face on the right side
        fa = lathe_y("fa_button", [(-62.0, 0.0), (-62.0, 5.3), (-75.6, 5.3), (-76.2, 4.7), (-76.4, 2.4), (-76.0, 0.0)], S(hi, 64, 24),
                     FA_AXIS[0], FA_AXIS[1])
        out.append(fa)
        return out
    serr = hi_only(Solid("fa_serr", lambda hi: [lathe_y("fa_g%d" % k, [(y, 4.75), (y + 0.7, 4.75), (y + 0.7, 6.5), (y, 6.5)], 64,
                                                        FA_AXIS[0], FA_AXIS[1]) for k, y in enumerate((-75.0, -73.8, -72.6))]))
    return Sub(Solid("pins", heads), serr)


# ============================================================================= controls


def selector_recipe(L):
    """Selector at SAFE: the paddle points aft, the short pointer forward (pack: SAFE 0 = lever aft)."""
    y, z = SELECTOR

    def lever(hi):
        paddle = core.rounded([(y + 6.0, z + 2.2, 1.5), (y + 3.0, z + 3.6), (y - 14.0, z + 3.8, 2.0), (y - 18.5, z + 2.6, 2.8),
                               (y - 18.5, z - 2.6, 2.8), (y - 14.0, z - 3.6, 2.0), (y + 3.0, z - 3.6), (y + 6.0, z - 2.2, 1.5)], S(hi, 6, 1))
        o = px("paddle", paddle, -14.4, -12.4)
        hub = cyl_x("hub", 5.2, -14.2, -W_FCG + 0.2, y, z, S(hi, 48, 10))
        tip = px("pointer", [(y + 5.0, z - 1.3), (y + 9.2, z - 0.4), (y + 9.2, z + 0.4), (y + 5.0, z + 1.3)], -13.6, -12.4)
        # the shaft's end on the right is in pins_screws: the Selector node stays on the left, where its
        # pivot is (WeaponSocketTests: a sided part's bounds centre within 5 mm of its pivot's x)
        return [o, hub, tip]
    ridges = hi_only(Solid("sel_ridges", lambda hi: [px("rg%d" % k, core.rounded([(y - 8.0 - 2.2 * k, z - 3.0), (y - 7.2 - 2.2 * k, z - 3.0),
                                                                                  (y - 7.2 - 2.2 * k, z + 3.0), (y - 8.0 - 2.2 * k, z + 3.0)], 2),
                                                        -14.7, -14.2) for k in range(4)]))
    return Break(Union(Solid("selector", lever), ridges, fillet=0.25), 0.2)


def trigger_recipe(L):
    """Trigger blade (mask: label 3, the blade from the lower's bottom at z -50.6 to its tip at
    (0.1, -72.1), curving forward) on its pivot boss and tail inside the lower."""
    def blade(hi):
        pts = [(-3.0, -28.0), (8.5, -28.0, 2.0), (8.5, -36.0, 2.0), (5.4, -50.6, 3.0), (2.4, -54.6, 4.0), (0.6, -59.5, 6.0), (0.7, -64.5, 4.0),
               (1.9, -68.6, 2.5), (1.6, -71.4, 1.2), (0.0, -72.1, 0.9), (-1.6, -70.8, 1.5), (-3.2, -66.8, 4.0), (-4.1, -61.0, 4.0), (-4.1, -50.6),
               (-4.5, -38.0), (-4.0, -34.0, 2.0)]
        o = px("blade", core.rounded(pts, S(hi, 6, 1)), -3.0, 3.0)
        boss = cyl_x("boss", 3.9, -3.0, 3.0, TRIGGER[0], TRIGGER[1], S(hi, 32, 8))
        return [o, boss]
    grooves = hi_only(Solid("trg_grooves", lambda hi: [core.box("tg%d" % k, -3.5, 3.5, -4.6 + 0.0, 1.2, -57.0 - 2.4 * k, -56.4 - 2.4 * k)
                                                       for k in range(4)]))
    return Break(Sub(Solid("trigger", blade), grooves, fillet=0.15), 0.25)


def mag_release_recipe(L):
    y, z = MAG_REL
    def button(hi):
        return lathe_x("mag_button", [(W_FCG - 1.0, 0.0), (W_FCG - 1.0, 4.3), (W_FCG + 2.0, 4.3), (W_FCG + 2.6, 3.7), (W_FCG + 2.6, 0.0)],
                       S(hi, 64, 10), y, z)
    # the button's face: shallow cross-hatched grip as rings (bake detail)
    rings = hi_only(Solid("mr_rings", lambda hi: [lathe_x("mr%d" % k, [(W_FCG + 2.45, rr - 0.25), (W_FCG + 2.45, rr + 0.25), (W_FCG + 3.0, rr + 0.25),
                                                                       (W_FCG + 3.0, rr - 0.25)], 48, y, z) for k, rr in enumerate((1.2, 2.4))]))
    return Break(Sub(Solid("mag_release", button), rings), 0.2)


def bolt_catch_recipe(L):
    """Bolt catch on the left between its ears (y 23..31.6): the paddle's lower pad (pressed to drop the
    carrier) and the upper tab (pressed to lock it back)."""
    def catch(hi):
        side = core.rounded([(24.0, -6.0, 1.0), (30.6, -6.0, 1.0), (30.6, -16.5, 1.0), (31.6, -20.0, 1.5), (31.6, -25.5, 2.5), (23.0, -25.5, 2.5),
                             (23.0, -20.0, 1.5), (24.0, -16.5, 1.0)], S(hi, 6, 1))
        o = px("catch", side, -15.6, -12.6)
        pad = px("pad", core.rounded([(23.0, -20.0), (31.6, -20.0), (31.6, -25.5, 2.5), (23.0, -25.5, 2.5)], S(hi, 6, 1)), -16.8, -14.6)
        return [o, pad]
    serr = hi_only(Solid("bc_serr", lambda hi: [core.box("bs%d" % k, -17.3, -16.5, 23.5, 31.2, -24.6 + 1.3 * k, -24.1 + 1.3 * k) for k in range(4)]))
    return Break(Sub(Union(Solid("bolt_catch", catch)), serr, fillet=0.15), 0.25)


def charging_handle_recipe(L):
    """Charging handle at rest: the T behind the upper's rear face (its arms hang either side of the
    castle nut, mask: nothing above z 17.1 behind y -84), its body in the upper's notch (top 19.8: the
    mask's ledge), the latch on the left reaching x -21 (pack)."""
    def t(hi):
        n = S(hi, 6, L)
        sec = core.rounded([(-15.0, 19.8, 3.0), (15.0, 19.8, 3.0), (17.2, 16.6, 2.0), (16.0, 11.2, 2.5), (11.6, 11.0, 2.0), (9.8, 17.7, 1.0),
                            (-9.8, 17.7, 1.0), (-11.6, 11.0, 2.0), (-16.0, 11.2, 2.5), (-17.2, 16.6, 2.0)], n)
        T = py("ch_t", sec, -84.0, -81.4)
        body = rbox("ch_body", -9.4, 9.4, -82.0, -75.9, 12.4, 19.8, 1.0, S(hi, 4, 1))
        shaft = core.box("ch_shaft", -4.0, 4.0, -76.5, 5.0, 13.0, 18.5)
        latch = py("ch_latch", core.rounded([(-21.0, 18.8, 1.5), (-15.5, 19.3), (-14.0, 13.5), (-19.5, 12.6, 1.5)], n), -84.0, -79.0)
        return [T, body, shaft, latch]
    grip = hi_only(Solid("ch_grip", lambda hi: [core.box("chg%d" % k, -16.5 + 1.6 * k if k < 3 else 13.3 + 1.6 * (k - 3), -16.0 + 1.6 * k if k < 3 else 13.8 + 1.6 * (k - 3),
                                                         -84.6, -81.0, 12.0, 21.0) for k in range(5)]))
    return Break(Sub(Solid("charging_handle", t), grip, fillet=0.2), EB_SMALL)


def dust_cover_recipe(L):
    """Dust cover, closed: a sheet following the upper's section 0.3 mm off it, from the hinge rod
    (x 14.0, z 0) to z 16, y 25.5..103 (pack); the latch bump near the rear and a pressed rib."""
    def cover(hi):
        n = S(hi, 6, 1)
        outer = [(12.9, 0.0), (14.6, 0.6, 1.0), (14.6, 8.5, 3.0), (13.9, 13.6, 2.0), (12.6, 16.0, 1.0), (11.9, 16.2)]
        inner = [(11.6, 15.6), (12.3, 14.4, 1.0), (13.3, 12.4, 2.0), (13.4, 8.5, 2.0), (13.4, 2.0), (12.9, 1.2)]
        sec = core.rounded(outer + inner, n)
        o = py("cover", sec, 25.5, 103.0)
        knuckle = cyl_y("knuckle", 1.9, 25.5, 103.0, DC_HINGE_X, 0.0, S(hi, 24, 6))
        # the latch: a round stud standing out of the cover near its rear edge
        latch = cyl_x("latch", 2.3, 13.6, 16.2, 31.0, 10.4, S(hi, 32, 10))
        return [o, knuckle, latch]
    # the pressed stiffening panel: a raised field with a rib along its middle
    rib = hi_only(Solid("dc_rib", lambda hi: [rbox("dc_panel", 14.2, 15.0, 41.0, 98.0, 3.0, 9.2, 1.5, 6),
                                              rbox("dc_rib", 14.6, 15.4, 44.0, 95.0, 5.4, 6.8, 0.7, 4)]))
    rod_hole = hi_only(Solid("dc_rod", lambda hi: cyl_y("dc_rod", 1.0, 20.0, 110.0, DC_HINGE_X, 0.0, 24)))
    return Break(Sub(Union(Solid("dust_cover", cover), rib, fillet=0.6), rod_hole), 0.25)


def bolt_carrier_recipe(L):
    """Bolt carrier group in battery: carrier r 9.9 in the r 10.5 bore, the bolt's head forward of it,
    the extractor on the right; what the open port shows."""
    def bcg(hi):
        s = S(hi, 64, 8)
        carrier = lathe_y("carrier", [(-70.0, 0.0), (-70.0, 9.4), (-69.4, 9.9), (66.0, 9.9), (66.6, 9.3), (72.0, 9.3), (72.0, 0.0)], s)
        bolt = lathe_y("bolt", [(72.0, 0.0), (72.0, 7.4), (97.0, 7.4), (97.6, 6.8), (97.6, 0.0)], S(hi, 48, 8))
        extractor = core.box("extractor", 6.0, 8.6, 80.0, 97.0, -2.4, 2.4)
        return [carrier, bolt, extractor]
    cuts = hi_only(Solid("bcg_cuts", lambda hi: [core.box("fa_serr%d" % k, 8.9, 12.0, -60.0 + 1.6 * k, -59.2 + 1.6 * k, -2.0, 9.0) for k in range(12)] +
                         [core.box("port_flat", 9.3, 12.0, 20.0, 60.0, -3.0, 6.0)]))
    return Break(Sub(Solid("bolt_carrier", bcg), cuts, fillet=0.2), 0.25)


# ============================================================================= grip, stock, buffer tube


def grip_side(n):
    """A2-pattern grip, side outline (mask label 2 less the guard's rear hook)."""
    return core.rounded([(-61.9, -41.5), (-14.6, -41.5), (-14.6, -62.0, 2.0), (-17.2, -73.5, 3.0), (-20.6, -79.8, 2.0), (-25.4, -80.9, 2.0),
                         (-30.8, -90.0, 3.5), (-27.6, -96.0, 3.0), (-27.6, -100.4, 1.5), (-30.4, -102.9, 1.5), (-37.6, -103.6, 3.0),
                         (-43.4, -111.4, 6.0), (-53.1, -129.4, 3.0), (-50.8, -135.4, 3.0), (-53.6, -143.4, 3.0), (-59.9, -144.7, 4.0),
                         (-79.9, -141.6, 15.0), (-101.4, -135.4, 6.0), (-107.2, -129.0, 4.0), (-107.4, -126.9, 6.0),
                         (-59.6, -58.4, 6.0), (-58.6, -47.1, 3.0), (-61.9, -41.5)], n)


GRIP_TILT = math.radians(27.0)          # the grip's axis from vertical (front strap 29.7 degrees, pack)
GRIP_C = (-62.0, -92.0)                  # a point on the grip's axis (y, z)


def _line_hits(poly, p, d):
    """Parameters t where p + t d crosses the closed polygon's edges (2D)."""
    out = []
    for i in range(len(poly)):
        a, b = poly[i], poly[(i + 1) % len(poly)]
        ex, ez = b[0] - a[0], b[1] - a[1]
        det = -d[0] * ez + ex * d[1]
        if abs(det) < 1e-12:
            continue
        qx, qz = a[0] - p[0], a[1] - p[1]
        t = (-qx * ez + ex * qz) / det
        u = (d[0] * qz - d[1] * qx) / det
        if 0.0 <= u <= 1.0:
            out.append(t)
    return out


def grip_body(hi, L=4):
    """A2 grip: sections across the slanted axis fitted to the side outline at each station (round
    front strap, fuller back strap, 22.4 wide), lofted, then cut by the side outline itself. The low's
    stations and corner rounds follow its level (round 1 review: 6 stations and square corners made
    a 240-triangle grip with dents)."""
    n = S(hi, 8, 1 + L // 2)
    side_pts = grip_side(n)
    av = (math.sin(GRIP_TILT), math.cos(GRIP_TILT))          # axis, up and forward (y, z)
    wv = (math.cos(GRIP_TILT), -math.sin(GRIP_TILT))         # across, toward the front strap
    rel = [((q[0] - GRIP_C[0]) * av[0] + (q[1] - GRIP_C[1]) * av[1], (q[0] - GRIP_C[0]) * wv[0] + (q[1] - GRIP_C[1]) * wv[1])
           for q in side_pts]
    u0, u1 = min(r[0] for r in rel) - 1.0, max(r[0] for r in rel) + 1.0
    stations = S(hi, 40, 6 + 4 * L)
    us = [u0 + (u1 - u0) * k / (stations - 1) for k in range(stations)]
    slab = 0.5 * (u1 - u0) / (stations - 1) + 0.5
    secs = []
    for u in us:
        ws = [r[1] for r in rel if abs(r[0] - u) <= slab]
        for du in (-slab, 0.0, slab):
            p = (GRIP_C[0] + av[0] * (u + du), GRIP_C[1] + av[1] * (u + du))
            ws += _line_hits(side_pts, p, wv)
        if len(ws) < 2:
            continue
        w0, w1 = min(ws) - 0.4, max(ws) + 0.4
        depth = w1 - w0
        hw = 11.2 if u > 30 else 11.6 if u > -40 else 10.6
        rf = min(7.5, depth * 0.3, hw - 0.5)
        rb = min(9.0, depth * 0.35, hw - 0.5)
        secs.append((u, core.rounded([(-hw, w0, rb), (hw, w0, rb), (hw, w1, rf), (-hw, w1, rf)], S(hi, 8, 1 + L // 2))))
    o = core.loft("grip_loft", secs)
    m = Matrix(((1.0, 0.0, 0.0, 0.0), (0.0, wv[0], av[0], GRIP_C[0]), (0.0, wv[1], av[1], GRIP_C[1]), (0.0, 0.0, 0.0, 1.0)))
    o.data.transform(m)
    o.data.update()
    side = px("g_side", side_pts, -20.0, 20.0)
    return core.intersect("grip", [o, side])


def grip_checker(sgn):
    """A2 side checkering: V grooves at +-45 degrees to the grip's axis, 1.4 mm pitch, 0.45 mm deep,
    on both side panels (bake detail; the panel's outline is the intersection below)."""
    out = []
    av = (math.sin(GRIP_TILT), math.cos(GRIP_TILT))
    wv = (math.cos(GRIP_TILT), -math.sin(GRIP_TILT))
    d = (av[0] + sgn * wv[0], av[1] + sgn * wv[1])
    ln = math.hypot(*d)
    d = (d[0] / ln, d[1] / ln)
    nrm = (-d[1], d[0])
    for k in range(-26, 27):
        c = (GRIP_C[0] + nrm[0] * 1.4 * k, GRIP_C[1] + nrm[1] * 1.4 * k)
        a, b = (c[0] - d[0] * 60, c[1] - d[1] * 60), (c[0] + d[0] * 60, c[1] + d[1] * 60)
        w = 0.28
        q = [(a[0] - nrm[0] * w, a[1] - nrm[1] * w), (b[0] - nrm[0] * w, b[1] - nrm[1] * w),
             (b[0] + nrm[0] * w, b[1] + nrm[1] * w), (a[0] + nrm[0] * w, a[1] + nrm[1] * w)]
        for x0, x1 in ((10.75, 15.0), (-15.0, -10.75)):
            out.append(px("gk", q, x0, x1))
    return out


def grip_panel(hi):
    """The checkered field: the grip's side between the guard's hook and the bottom, short of the
    front and back straps (the panel on the A2's sides, photo)."""
    pts = core.rounded([(-24.0, -50.0, 3.0), (-36.0, -50.0, 3.0), (-52.0, -60.0, 4.0), (-96.0, -128.0, 5.0), (-84.0, -136.0, 5.0),
                        (-62.0, -136.0, 5.0), (-49.0, -124.0, 4.0), (-35.0, -96.0, 4.0), (-28.0, -78.0, 4.0)], 4)
    return px("g_panel", pts, -20.0, 20.0)


def grip_recipe(L):
    body = Solid("grip", lambda hi: grip_body(hi, L))
    # one cutter per groove direction (the two sets cross: one exact union of both would be slow)
    chk = [hi_only(Inter(Solid("g_checker%d" % (k + 1), lambda hi, sg=sg: grip_checker(sg)), Solid("g_panel%d" % (k + 1), grip_panel)))
           for k, sg in enumerate((-1, 1))]
    return Break(Sub(Break(body, 1.8), *chk, fillet=0.12), 0.15)


def stock_side(n):
    """6-position stock at rest (2 clicks out): mask label 8, its jitter smoothed."""
    return core.rounded([(-303.9, 14.0, 4.0), (-300.6, -37.0, 30.0), (-296.0, -74.0, 20.0), (-290.1, -101.9, 3.0), (-286.6, -106.6, 2.0),
                         (-268.6, -108.4, 6.0), (-256.9, -105.6, 2.0), (-258.0, -101.0, 2.0), (-266.0, -95.6, 2.0), (-271.6, -90.1, 1.0),
                         (-247.1, -58.6, 1.5), (-243.6, -71.4, 2.0), (-237.9, -72.4, 2.0), (-203.1, -48.6, 3.0), (-196.6, -48.9, 0.5),
                         (-196.1, -55.4, 1.0), (-192.6, -57.1, 1.5), (-185.4, -56.4, 1.0), (-184.4, -48.9, 0.5), (-166.6, -48.9, 1.0),
                         (-163.0, -42.0, 1.5), (-162.9, -24.4, 1.5), (-129.1, -24.4, 1.0), (-129.1, 15.9, 1.0), (-133.0, 17.5, 3.0),
                         (-283.0, 18.8, 8.0), (-299.1, 21.4, 2.0)], n)


def stock_top(n):
    """Top view half-widths: the tube housing 36 wide, the butt 41 (published stock widths; the pack
    gives no top view)."""
    half = [(-306.0, 20.5), (-270.0, 20.5, 8.0), (-240.0, 18.0, 20.0), (-127.0, 18.0)]
    return core.rounded(half + [(y, -x, *r) for (y, x, *r) in half[::-1]], n)


def stock_recipe(L):
    def body(hi):
        n = S(hi, 8, 1)
        side = px("st_side", stock_side(n), -30, 30)
        top = pz("st_top", stock_top(S(hi, 6, 1)), -130, 40)
        return core.intersect("stock", [side, top])
    bore = Solid("st_bore", lambda hi: cyl_y("st_bore", 14.75, -200.0, -128.0, 0.0, 0.0, S(hi, 64, 8 + 2 * L)))
    sling = Solid("st_sling", lambda hi: px("st_sling", core.rounded([(-285.0, -23.4, 2.5), (-252.5, -23.4, 2.5), (-252.5, -29.0, 2.5),
                                                                      (-285.0, -29.0, 2.5)], S(hi, 6, 1)), -30, 30))
    butt_pad = hi_only(Solid("st_pad", lambda hi: [core.box("pd%d" % k, -21.5, 21.5, -305.0, -303.4, 10.0 - 4.0 * k, 11.6 - 4.0 * k)
                                                   for k in range(28)]))
    # the position lock's lever under the tube housing (round 1 review: the stock read as a slab)
    lever = Solid("st_lever", lambda hi: [rbox("st_lever", -4.2, 4.2, -161.0, -139.0, -28.6, -23.0, 2.0, S(hi, 6, 1)),
                                          cyl_x("st_lever_pin", 2.2, -5.0, 5.0, -141.5, -26.0, S(hi, 24, 8))])
    # the cheek weld's flat and the housing's side panels (shallow, bake detail)
    flats = hi_only(Solid("st_flats", lambda hi: [px("st_cheek%d" % k, core.rounded([(-236.0, 15.0, 3.0), (-172.0, 15.0, 3.0), (-172.0, 3.0, 3.0),
                                                                                    (-236.0, 3.0, 3.0)], 4), x0, x1)
                                                  for k, (x0, x1) in enumerate(((17.3, 30.0), (-30.0, -17.3)))]))
    tree = Sub(Union(Solid("stock", body), lever, fillet=1.0), bore, sling, butt_pad, flats)
    return Break(Close(tree, 1.0), 2.0)


def buffer_recipe(L):
    """Receiver extension (OD 29.16) with its bottom key and the stock's position holes, the end plate
    and the castle nut (OD 35, y -95.5..-84)."""
    def parts(hi):
        # tube and bottom key in one section, so low and high meet the key at the same points; it runs
        # on through the castle nut into the end plate (a tube ending at the nut left two faces 0.5 mm
        # apart there, and their cage rays hit each other's backs)
        zk = -math.sqrt(14.58 ** 2 - 4.2 ** 2)
        a0 = math.degrees(math.atan2(zk, 4.2))
        sec = core.arc((0.0, 0.0), 14.58, a0, 180.0 - a0, S(hi, 96, 9 + 2 * L)) + [(-4.2, -16.6, 0.8), (4.2, -16.6, 0.8)]
        tube = py("tube", core.rounded(sec, S(hi, 6, 1)), -250.0, -83.0)
        plate = lathe_y("plate", [(-84.3, 0.0), (-84.3, 16.6), (-84.0, 17.0), (-82.5, 17.4), (-81.3, 17.4), (-81.3, 0.0)], S(hi, 96, 12))
        tab = py("plate_tab", core.rounded([(-6.0, -12.0), (6.0, -12.0), (6.0, -21.0, 3.0), (-6.0, -21.0, 3.0)], S(hi, 4, 1)), -84.0, -81.6)
        prof = [(-95.5, 0.0), (-95.5, 16.9), (-94.9, 17.5), (-84.6, 17.5), (-84.0, 16.9), (-84.0, 0.0)]
        nut = lathe_y("nut", prof, S(hi, 128, 12))
        return [tube, plate, tab, nut]
    def notches(hi):
        out = []
        for k in range(3):
            c = core.box("notch", -2.8, 2.8, -96.5, -86.5, 15.4, 19.0)
            turn(c, 120.0 * k + 30.0, "Y", (0.0, 0.0, 0.0))
            out.append(c)
        return out
    holes = hi_only(Solid("pos_holes", lambda hi: [core.cylinder("ph%d" % k, 1.6, -18.0, -15.0, 24, "z", (0.0, -146.0 - 16.5 * k)) for k in range(6)]))
    return Break(Sub(Solid("buffer", parts), Solid("notches", notches), holes), EB_SMALL)


# ============================================================================= handguard, barrel, muzzle


def hg_section(n, inset=0.0):
    """Handguard section under the rail (x, z): flat sides, chamfered bottom corners and top shoulders."""
    h = HG_HALF - inset
    return core.rounded([(-h + 6.0, HG_BOTTOM + inset, 3.0), (h - 6.0, HG_BOTTOM + inset, 3.0), (h, -13.0 + inset * 0.4, 3.0), (h, 15.5, 3.0),
                         (12.5 - inset * 0.4, 23.6 - inset, 3.0), (-12.5 + inset * 0.4, 23.6 - inset, 3.0), (-h, 15.5, 3.0),
                         (-h, -13.0 + inset * 0.4, 3.0)], n)


HG_SLOTS = [142.9 + 40.0 * k for k in range(6)]


def handguard_recipe(L):
    y0, y1 = HG_Y

    def shell(hi):
        n = S(hi, 6, L)
        o = py("hg_out", hg_section(n), y0, y1)
        rail = rails.picatinny(y0, y1, phase=RAIL_PHASE, top_z=RT, base_z=23.0, end_chamfer=1.0, name="hg_rail", slots=False)
        return [o, rail]
    bore = Solid("hg_bore", lambda hi: py("hg_in", hg_section(S(hi, 6, max(1, L - 1)), 2.6), y0 - 5.0, y1 + 5.0))
    slots = Solid("hg_slots", lambda hi: rails.picatinny_slot_cutters(y0, y1, RAIL_PHASE, RT))

    def side_slots(hi):
        out = []
        for sx in (-1, 1):
            for yc in HG_SLOTS:
                c = core.prism("ss", core.rrect(yc - 16.0, yc + 16.0, -1.5, 5.5, 2.38, S(hi, 6, L)), 0.0, 8.0, "x")
                if sx > 0:
                    c.data.transform(Matrix.Translation((HG_HALF - 4.0, 0.0, 0.0)))
                else:
                    c.data.transform(Matrix.Translation((-HG_HALF - 4.0, 0.0, 0.0)))
                out.append(c)
        return out
    bottom = hi_only(Solid("hg_bottom", lambda hi: [core.prism("bs", core.rrect(-3.5, 3.5, yc - 16.0, yc + 16.0, 2.38, 6), HG_BOTTOM - 1.0,
                                                               HG_BOTTOM + 1.0, "z") for yc in HG_SLOTS[1:-1]]))
    tree = Union(Solid("hg_shell", shell), fillet=0.6)
    tree = Sub(tree, bore, slots)
    tree = Sub(tree, Solid("hg_side_slots", side_slots), bottom, fillet=0.8)
    return Break(tree, EB_BODY)


def flash_hider(hi, L):
    """A2-pattern flash hider 468..516.6 (pack): collar, body OD 21.9, the muzzle face's chamfer from
    514.5, the bore opening from the barrel's to 12.4 under the slots; five slots 2.4 x 20.5 at 60
    degree spacing, six o'clock closed (the kit's birdcage left open edges at every segment count)."""
    prof = [(FH_Y, 3.1), (FH_Y, 9.7), (FH_Y + 0.4, 10.1), (FH_Y + 5.6, 10.1), (FH_Y + 6.2, 10.95), (514.5, 10.95), (MUZZLE_Y, 9.9),
            (MUZZLE_Y, 7.0), (MUZZLE_Y - 0.6, 6.2), (FH_Y + 12.0, 6.2), (FH_Y + 8.0, 3.1)]
    o = lathe_y("flash_hider", prof, S(hi, 120, 18), a0=90.0)
    cuts = []
    for k in range(6):
        if k == 3:
            continue
        st = core.stadium(MUZZLE_Y - 4.0 - 20.5, MUZZLE_Y - 4.0, 0.0, 2.4, S(hi, 8, 2))
        c = core.prism("fh_slot", [(x, y) for (y, x) in st], 4.0, 13.0, "z")
        turn(c, -60.0 * k, "Y", (0.0, 0.0, 0.0))
        cuts.append(c)
    core.boolean(o, cuts)
    return o


def barrel_recipe(L):
    """Barrel from inside the upper to the flash hider (pack diameters), launcher groove, gas block and
    tube under the handguard; A2-pattern flash hider 468..516.6 with five slots, bottom closed."""
    def barrel(hi):
        s = S(hi, 96, 8 + 2 * L)
        prof = [(100.0, 2.85), (100.0, 9.5), (370.0, 9.4), (386.4, 9.25), (387.0, 8.6), (387.6, 7.62), (408.4, 7.62), (409.0, 8.6), (409.6, 9.37),
                (440.0, 9.25), (462.0, 9.1), (462.6, 8.0), (468.4, 8.0), (468.4, 2.85)]
        b = lathe_y("barrel", prof, s)
        gas = rbox("gas_block", -10.0, 10.0, 296.0, 318.0, -2.0, 19.0, 3.0, S(hi, 4, 1))
        tube = cyl_y("gas_tube", 2.4, 118.0, 300.0, 0.0, 15.5, S(hi, 16, 6))
        return [b, gas, tube, flash_hider(hi, L)]
    return Break(Solid("barrel", barrel), 0.4)


# ============================================================================= sights


def _rail_clamp(name, y0, y1, top, hi):
    """A sight base on the rail: a body over the rail with jaws hooking under the dovetail and recoil
    lugs in the slots (mask: base teeth in the slots)."""
    n = S(hi, 4, 1)
    sec = [(-12.0, top), (12.0, top), (12.0, 27.6, 1.0), (10.1, 26.4), (10.1, 25.2), (11.4, 24.3, 0.6), (11.4, 23.0), (-11.4, 23.0),
           (-11.4, 24.3, 0.6), (-10.1, 25.2), (-10.1, 26.4), (-12.0, 27.6, 1.0)]
    return py(name, core.rounded(sec, n), y0, y1)


def sight_rear_recipe(L):
    """Folding rear sight, deployed (mask label 12): base y -45.9..-11.9 on the receiver rail, the
    aperture leaf y -32.6..-27.4 up to z 72.4, the aperture at (-30, 66.5) between protective ears,
    windage knob on the right."""
    def parts(hi):
        n = S(hi, 6, L)
        base_side = px("rs_side", core.rounded([(-45.9, 24.0), (-11.9, 24.0), (-11.9, 36.9, 1.0), (-16.9, 41.4, 1.5), (-40.9, 41.4, 1.5),
                                                (-45.9, 34.9, 1.0)], n), -13, 13)
        base = core.intersect("rs_base", [base_side, _rail_clamp("rs_clamp", -46.5, -11.3, 41.6, hi)])
        lugs = [core.box("rs_lug%d" % k, -8.5, 8.5, c - 2.4, c + 2.4, RT - 2.2, RT + 0.5) for k, c in enumerate((-39.78, -29.78, -19.78))]
        leaf = py("rs_leaf", core.rounded([(-9.6, 41.0), (9.6, 41.0), (8.2, 60.0, 4.0), (7.4, 72.4, 1.5), (3.6, 72.4, 0.8), (3.6, 57.6, 1.0),
                                           (-3.6, 57.6, 1.0), (-3.6, 72.4, 0.8), (-7.4, 72.4, 1.5), (-8.2, 60.0, 4.0)], n), -32.6, -27.4)
        ring = lathe_y("rs_ring", [(-31.8, 0.0), (-31.8, 3.5), (-28.2, 3.5), (-28.2, 0.0)], S(hi, 48, 8 + 4 * L), 0.0, SIGHT_Z)
        stem = core.box("rs_stem", -1.6, 1.6, -31.8, -28.2, 57.0, 63.6)
        knob = lathe_x("rs_knob", [(10.0, 0.0), (10.0, 5.0), (14.6, 5.0), (15.2, 4.4), (15.2, 0.0)], S(hi, 48, 8 + 2 * L), -30.0, 47.0)
        hinge = cyl_x("rs_hinge", 3.0, -10.8, 10.8, -30.0, 43.0, S(hi, 32, 8))
        return [base, leaf, ring, stem, knob, hinge] + lugs
    # the large (close-quarters) aperture of the dual-aperture leaf: 5.2 mm, what a game's aim view reads
    aperture = Solid("rs_aperture", lambda hi: cyl_y("rs_ap", 2.6, -40.0, -20.0, 0.0, SIGHT_Z, S(hi, 48, 8 + 4 * L)))
    knurl = hi_only(Solid("rs_knurl", lambda hi: [turn(core.box("kn", 14.0, 16.0, -30.25, -29.75, 51.0, 54.0), 360.0 * k / 24, "X", (0.0, -30.0, 47.0))
                                                  for k in range(24)]))
    return Break(Sub(Solid("sight_rear", parts), aperture, knurl, fillet=0.3), EB_SMALL)


def sight_front_recipe(L):
    """Folding front sight, deployed (mask label 13): base y 320.1..356.1 on the handguard rail, the
    leaf y 334.3..341.4 up to z 67.9 with ears either side of the post, its tip at (338, 66.5)."""
    def parts(hi):
        n = S(hi, 6, L)
        base_side = px("fs_side", core.rounded([(320.1, 24.0), (356.1, 24.0), (356.1, 35.9, 1.0), (350.1, 41.4, 1.5), (326.1, 41.4, 1.5),
                                                (320.1, 34.9, 1.0)], n), -13, 13)
        base = core.intersect("fs_base", [base_side, _rail_clamp("fs_clamp", 319.5, 356.7, 41.6, hi)])
        lugs = [core.box("fs_lug%d" % k, -8.5, 8.5, c - 2.4, c + 2.4, RT - 2.2, RT + 0.5) for k, c in enumerate((330.22, 340.22, 350.22))]
        leaf = py("fs_leaf", core.rounded([(-10.0, 41.0), (10.0, 41.0), (8.4, 56.0, 4.0), (7.8, 67.9, 1.5), (4.2, 67.9, 0.8), (4.2, 52.0, 1.5),
                                           (-4.2, 52.0, 1.5), (-4.2, 67.9, 0.8), (-7.8, 67.9, 1.5), (-8.4, 56.0, 4.0)], n), 334.3, 341.4)
        post = core.intersect("fs_post", [py("fs_post_s", core.rounded([(-1.3, 50.0), (1.3, 50.0), (1.3, 64.8, 0.5), (0.0, SIGHT_Z), (-1.3, 64.8, 0.5)],
                                                                        S(hi, 4, 1)), 336.6, 339.4),
                                          px("fs_post_p", [(336.6, 49.0), (339.4, 49.0), (339.4, 67.0), (336.6, 67.0)], -2, 2)])
        hinge = cyl_x("fs_hinge", 3.0, -10.8, 10.8, 343.5, 41.0 + 2.6, S(hi, 32, 8))
        return [base, leaf, post, hinge] + lugs
    return Break(Solid("sight_front", parts), EB_SMALL)


# ============================================================================= magazine


MAG_REAR = [(38.5, -22.0), (38.5, -62.5), (35.2, -65.6), (37.4, -80.0), (43.4, -100.0), (47.9, -120.0), (54.1, -140.0), (60.6, -160.0), (66.0, -175.0)]
MAG_FRONT = [(105.1, -22.0), (105.1, -63.0), (108.9, -66.0), (107.1, -80.0), (111.4, -100.0), (117.4, -120.0), (124.6, -140.0), (130.4, -156.0)]


MAG_TOP = -19.5                      # the body's top (the walls run up into the feed lips), the round's axis
MAG_FLOOR = [(63.0, -170.0, 2.0), (133.5, -151.0, 2.0), (133.0, -161.0, 2.0), (120.9, -171.1, 3.0), (92.9, -178.1, 6.0),
             (72.4, -183.5, 3.0), (66.0, -181.0, 2.0)]


def mag_side(n):
    """Body side outline (pack magazine_edges); the floorplate is its own prism over the bottom."""
    rear = [(p[0], p[1], 2.0) for p in MAG_REAR[1:-1]]
    front = [(p[0], p[1], 2.0) for p in MAG_FRONT[1:-1]][::-1]
    pts = [(38.5, MAG_TOP)] + rear + [(MAG_REAR[-1][0], MAG_REAR[-1][1], 3.0), (MAG_FRONT[-1][0], MAG_FRONT[-1][1], 3.0)] + \
        front + [(105.1, MAG_TOP)]
    return core.rounded(pts, n)


def magazine_recipe(L):
    """30-round magazine: the body's side outline (pack magazine_edges) 22.4 wide with rounded
    corners, the floorplate (z -183.5), the top round inside the well on the walls' top (z -19.5,
    where the feed lips are: a 2 mm band round a lip block was all edge break and baked as a skew)."""
    def body(hi):
        n = S(hi, 6, 1)
        rnd = lathe_y("m_round", [(42.0, 0.0), (42.0, 4.6), (90.0, 4.6), (96.0, 3.0), (104.0, 1.2), (104.5, 0.0)], S(hi, 32, 8), 0.0, MAG_TOP)
        side = px("m_side", mag_side(n), -11.2, 11.2)
        # floorplate: the body's bottom end grown 1 mm all round, in the low too (round 1 review: the
        # plate's lip and tabs read in the reload view)
        fp = px("m_floor", core.rounded(MAG_FLOOR, S(hi, 6, 2)), -12.2, 12.2)
        return [side, fp, rnd]

    def ribs(hi):
        # the stamped side ribs (round 1 review: three a side, 0.8 mm proud, following the body's curve),
        # in the low as well so the silhouette and the bake carry them
        out = []
        for k in range(3):
            q = core.rounded([(52.0 + 9.0 * k, -68.0, 1.5), (56.0 + 9.0 * k, -68.0, 1.5), (73.0 + 10.0 * k, -152.0, 1.5),
                              (69.0 + 10.0 * k, -152.0, 1.5)], S(hi, 4, 1))
            for x0, x1 in ((10.9, 12.0), (-12.0, -10.9)):
                out.append(px("rib%d" % k, q, x0, x1))
        return out
    return Break(Union(Solid("magazine", body), Solid("m_ribs", ribs), fillet=0.8), 0.6)


# ============================================================================= the part table


class Part:
    def __init__(self, name, node, recipe, tris, chamfer=0.5, voxel=0.15, motion=None, keep_sharp=None, density=4.5, angle=30.0):
        self.name, self.node, self.recipe, self.tris, self.angle = name, node, recipe, tris, angle
        self.chamfer, self.voxel, self.motion, self.keep_sharp, self.density = chamfer, voxel, motion, keep_sharp, density


def rail_teeth(slots_y0, slots_y1, floor_z):
    """Edges on a rail's top over its slots stay sharp in the low (the bake rounds them)."""
    def f(a, b):
        return a[2] >= floor_z - 0.05 and b[2] >= floor_z - 0.05 and slots_y0 <= a[1] <= slots_y1 and slots_y0 <= b[1] <= slots_y1
    return f


def motion(kind, pivot, axis, travel, units, **kw):
    d = {"kind": kind, "pivot": pivot, "axis": axis, "travel": travel, "units": units}
    d.update(kw)
    return d


PARTS = [
    Part("receiver_upper", "CorvinAR7_LOD0", upper_recipe, 3400, chamfer=0.0, voxel=0.14, density=8.0,
         keep_sharp=rail_teeth(RAIL_REAR, UPPER_FRONT, RT - 3.0)),
    Part("receiver_lower", "ReceiverLower", lower_recipe, 1300, chamfer=0.0, voxel=0.14, density=7.0),
    Part("pins_screws", "Pins", pins_recipe, 900, chamfer=0.0, voxel=0.06, density=8.0),
    Part("handguard", "Handguard", handguard_recipe, 3400, chamfer=0.0, voxel=0.15, density=6.0,
         keep_sharp=rail_teeth(HG_Y[0], HG_Y[1], RT - 3.0)),
    Part("barrel", "Barrel", barrel_recipe, 1300, angle=40.0, chamfer=0.0, voxel=0.12, density=6.6),
    Part("charging_handle", "ChargingHandle", charging_handle_recipe, 650, chamfer=0.0, voxel=0.1, density=8.0,
         motion=motion("slide", [0.0, -85.0, 25.0], [0.0, -1.0, 0.0], 80.0, "mm", locked=None)),
    Part("sight_rear", "SightRear", sight_rear_recipe, 1300, chamfer=0.0, voxel=0.1, density=8.0,
         motion=motion("rotate", [0.0, -30.0, 43.0], [-1.0, 0.0, 0.0], 90.0, "deg", test=([0.0, -30.0, 70.0], "forward"))),
    Part("sight_front", "SightFront", sight_front_recipe, 800, chamfer=0.0, voxel=0.1, density=7.0,
         motion=motion("rotate", [0.0, 343.5, 41.0], [1.0, 0.0, 0.0], 90.0, "deg", test=([0.0, 338.0, 66.0], "aft"))),
    Part("magazine", "Magazine", magazine_recipe, 700, chamfer=0.0, voxel=0.15, density=4.5,
         motion=motion("slide", [0.0, 71.0, -64.0], [0.0, 0.0, -1.0], 150.0, "mm")),
    Part("grip", "Grip", grip_recipe, 1000, chamfer=0.0, voxel=0.1, density=5.0),
    Part("stock", "Stock", stock_recipe, 800, chamfer=0.0, voxel=0.2, density=3.0,
         motion=motion("slide", [0.0, -200.0, 0.0], [0.0, -1.0, 0.0], 82.6, "mm", rest_mm=33.0)),
    Part("buffer_tube", "BufferTube", buffer_recipe, 600, angle=40.0, chamfer=0.0, voxel=0.15, density=4.0),
    Part("bolt_carrier", "BoltCarrier", bolt_carrier_recipe, 260, angle=50.0, chamfer=0.0, voxel=0.12, density=5.0,
         motion=motion("slide", [0.0, 0.0, 0.0], [0.0, -1.0, 0.0], 82.0, "mm", locked_mm=70.0)),
    Part("dust_cover", "DustCover", dust_cover_recipe, 450, chamfer=0.0, voxel=0.08, density=6.0,
         motion=motion("rotate", [DC_HINGE_X, 64.0, 0.0], [0.0, 1.0, 0.0], 175.0, "deg", test=([14.2, 64.0, 16.0], "out_then_down"))),
    Part("trigger", "Trigger", trigger_recipe, 140, chamfer=0.0, voxel=0.08, density=8.0,
         motion=motion("rotate", [0.0, -0.83, -31.74], [-1.0, 0.0, 0.0], 12.0, "deg", test=([0.0, 0.0, -70.0], "aft"))),
    Part("selector", "Selector", selector_recipe, 220, chamfer=0.0, voxel=0.08, density=8.0,
         motion=motion("rotate", [-13.5, -30.14, -27.08], [1.0, 0.0, 0.0], 180.0, "deg", test=([-13.5, -46.0, -27.08], "forward at AUTO (down at SEMI, 90)"),
                       states={"SAFE": 0, "SEMI": 90, "AUTO": 180})),
    Part("mag_release", "MagRelease", mag_release_recipe, 80, chamfer=0.0, voxel=0.08, density=6.0,
         motion=motion("slide", [14.0, 35.14, -26.88], [-1.0, 0.0, 0.0], 3.0, "mm")),
    Part("bolt_catch", "BoltCatch", bolt_catch_recipe, 120, chamfer=0.0, voxel=0.08, density=8.0,
         motion=motion("rotate", [-15.0, 23.0, -14.0], [1.0, 0.0, 0.0], 8.0, "deg")),
]

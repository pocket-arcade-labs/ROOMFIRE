"""
MorrowM60R v2 (the M60-pattern general-purpose machine gun): every part as one hard solid at a segment
level q, from which the low poly (q = 1) and the high poly (q = 3) both come (partkit.py, partbuild.py).

Frame: the part kit's, millimetres, x right, y forward (pack X, 0 at the butt), z up from the bore.
Measures: docs/art/reference/MorrowM60R/dimensions.json and the public-domain USAF photo it was measured
on (left side, 2.44 px/mm at full size); every (X, Z) below was read off that photo with the pack's
registration. The right side (cocking handle, trigger guard, folded carrying handle, link opening) was
read off the public-domain US Navy photo, scaled by the rivets both photos show. Widths: the forearm's
and the shield's from the Navy photo's view of their front end, the rest from the pack's table. Set up as
the game shows it: rear sight leaf raised, carrying handle folded to the right (the manual asks for it
when the sight is used), bipod folded back, a 75-round bandoleer on the hanger with its belt in the tray.
"""
import math

import numpy as np

import hp_sdf as H
import partkit as PK
from kit import core
from partkit import R, S, both_sides, curve, rod, rrect4, small_high, xprism, yloft

# ----------------------------------------------------------------------------- measures (pack frame, mm)
MUZZLE = 1105.0
SIGHT_Z = 84.5
APERTURE_X, APERTURE = 434.6, 4.6           # the slide's rear face, the peep's radius (a real one is finer: opened up for a phone)
POST_X = 990.2
RW = 22.0                                   # receiver half width
GAS_Z = -29.0                               # gas cylinder axis
HINGE = (412.6, 35.4)                       # the feed cover's pin
LEAF = (438.4, 45.0)                        # the sight leaf's pin
TRIGGER_PIVOT = (362.0, -50.0)
SHIELD_C, SHIELD_R = 1.5, 25.5              # barrel shield: axis height, radius
SLOTS = [527.0 + 15.24 * k for k in range(12)]
PIVOT = (1008.6, -52.4)                     # bipod legs
BOLT_TRAVEL = 100.0
PITCH = 15.2                                # belt pitch

STOCK_TOP = curve([(-4.0, 56.9), (14.0, 56.8), (22.0, 57.0), (38.0, 55.2), (62.0, 48.6), (80.0, 42.6), (90.4, 41.0), (90.6, 9.6), (148.0, 9.0)])
STOCK_BOT = curve([(-4.0, -95.6), (28.0, -95.6), (38.0, -95.6), (48.0, -95.2), (62.0, -90.6), (80.0, -79.6), (100.0, -65.4), (116.0, -53.8),
                   (125.0, -49.6), (136.0, -48.4), (148.0, -46.6)])
STOCK_W = curve([(-4.0, 24.8), (40.0, 25.0), (148.0, 24.6)])
STOCK_RT = curve([(-4.0, 13.0), (60.0, 15.0), (84.0, 14.0), (90.4, 14.0), (90.6, 2.2), (148.0, 2.2)])
# the seam between the steel butt plate and the polymer, top to bottom, and the plate's own outline behind it
SEAM = [(13.6, 60.0), (13.8, 50.0), (16.6, 30.0), (20.6, 0.0), (25.6, -35.0), (30.4, -65.0), (34.4, -88.0), (36.0, -100.0)]
PLATE = [(13.6, 60.0), (9.0, 56.6, 3.0), (3.4, 53.6, 4.0), (1.6, 47.0, 4.0), (2.6, 40.0), (5.4, 20.0), (8.4, 1.0), (12.2, -24.0), (16.2, -50.0), (19.6, -73.0),
         (22.4, -86.0, 5.0), (28.0, -93.4, 5.0), (36.0, -100.0)]
PANEL = [(17.6, 37.4), (74.0, 24.6), (78.0, 7.2), (137.6, 6.4), (138.0, -45.0), (98.6, -45.0), (50.0, -80.6), (34.6, -80.6)]


# ============================================================================= stock


def stock_section(y, q, grow=0.0):
    w, t, b, r = STOCK_W(y) + grow, STOCK_TOP(y) + grow, STOCK_BOT(y) - grow, STOCK_RT(y)
    return rrect4(-w, w, b, t, (10.0, r, r, 10.0), S(q, 3, 14))


def stock_loft(name, q, lows, grow=0.0):
    ys = lows if q <= 1 else sorted(set(np.arange(lows[0], lows[-1] + 1e-6, 2.0).round(3).tolist()) | set(lows))
    return yloft(name, [(y, stock_section(y, q, grow)) for y in ys])


def stock_hard(q):
    o = stock_loft("stock", q, [6.0, 30.0, 48.0, 62.0, 80.0, 90.4, 90.6, 100.0, 118.0, 134.0, 148.0])
    back = xprism("_plateside", [(-20.0, 60.0)] + [(y + 0.25, z) for y, z in SEAM] + [(-20.0, -100.0)], -40.0, 40.0)
    core.boolean(o, [back])
    lip = xprism("_lip", core.rounded([(140.0, -38.8), (157.0, -38.8), (156.0, -41.0, 2.0), (150.0, -45.8, 4.0), (140.0, -47.0)], S(q, 2, 8)), -20.0, 20.0)
    core.boolean(o, [lip], "UNION")
    return o


def panel_cuts(outline, half, depth, pitch, land, z_top, count, y0, y1):
    """The grooves of a ribbed panel on both sides: boxes `pitch` apart that leave ribs `land` wide, cut
    `depth` deep, inside the outline."""
    out = []
    for sgn in (1.0, -1.0):
        a, b = sorted((sgn * (half - depth), sgn * (half + 6.0)))
        comb = [core.box("_g", a, b, y0, y1, z_top - pitch * (k + 1) + land, z_top - pitch * k) for k in range(count)]
        out.append(H.intersect(H.mesh([xprism("_pan", core.rounded(outline, 6), a - 1.0, b + 1.0)]), H.mesh(comb)))
    return out


def stud(x, y, z, r, proud, slot=None, sgn=1.0):
    """(solid, cutter) of a screw or rivet head on a side face at x (positive side): flat head r, chamfered."""
    a = [(x - 2.0, 0.0), (x - 2.0, r), (x + proud - 0.35, r), (x + proud, r - 0.35), (x + proud, 0.0)]
    head = core.lathe("_stud", [(sgn * p, q_) for p, q_ in a], 40, "x", (y, z))
    if slot is None:
        return head, None
    c = core.box("_slot", -0.6, 0.6, -r - 1.0, r + 1.0, -1.1, 3.0)
    c.data.transform(core.Matrix.Translation((sgn * (x + proud), y, z)) @ core.Matrix.Rotation(math.radians(slot), 4, "X") @ core.Matrix.Rotation(math.radians(90.0 * sgn), 4, "Y"))
    return head, c


def stock_high(o):
    e = H.edge_break(H.mesh(o), 0.9)
    e = H.subtract(e, *panel_cuts(PANEL, 25.0, 1.1, 5.15, 2.0, 37.0, 23, 10.0, 142.0), fillet=0.5)
    heads, slots, rings = [], [], []
    for sgn in (1.0, -1.0):
        for k, (y, z) in enumerate(((51.0, 1.0), (72.0, -11.0), (92.0, 0.0), (112.0, 0.0), (133.0, -2.0))):
            h, c = stud(24.9, y, z, 4.9, 0.5, 20.0 + 47.0 * k, sgn)
            heads.append(h)
            slots.append(c)
            a, b = sorted((sgn * 24.0, sgn * 27.0))
            rings.append(core.lathe("_ring", [(a, 4.9), (b, 4.9), (b, 5.7), (a, 5.7)], 48, "x", (y, z)))
    e = H.union(e, H.mesh(heads))
    front = [core.box("_seam", -30.0, 30.0, 138.9, 139.6, -60.0, 20.0)]
    shell = H.subtract(H.mesh(front), H.offset(H.mesh(core.duplicate(o, "_stock_in")), -0.5))
    return H.subtract(H.subtract(e, H.mesh(slots + rings), fillet=0.12), shell), 0.24, []


def plate_hard(q):
    o = stock_loft("buttplate", q, [-3.0, 20.0, 46.0], grow=0.2)
    ring = core.rounded(PLATE, S(q, 2, 8)) + SEAM[::-1][1:-1]
    return core.intersect("buttplate", [o, xprism("_ring", ring, -40.0, 40.0)])


def plate_high(o):
    return H.edge_break(H.mesh(o), 1.2), 0.24, []


def rest_hard(q):
    """The shoulder rest: folded down behind the plate, its hinge and strap over the comb."""
    n = S(q, 2, 8)
    flap = xprism("shoulder_rest", core.rounded([(7.4, 16.0), (4.6, 16.0), (9.2, -22.0), (13.4, -50.0), (15.0, -62.0, 8.0), (14.6, -78.0, 6.0), (19.4, -87.0), (22.0, -86.0),
                                                 (18.6, -74.0), (16.4, -50.0), (12.4, -24.0)], n), -17.0, 17.0)
    leaf = xprism("_leaf", [(8.0, 57.4), (22.0, 60.2), (34.0, 63.6), (34.4, 61.8), (24.0, 58.4), (8.4, 55.6)], -13.0, 13.0)
    strap = xprism("_strap", [(24.0, 58.4), (40.0, 56.7), (62.6, 50.6), (62.0, 48.0), (40.0, 54.4), (24.0, 56.0)], -10.5, 10.5)
    barrel = core.cylinder("_hb", 2.8, -15.0, 15.0, S(q, 8, 40), "x", (24.6, 58.4))
    heads = [rod("_rs%d" % k, (0.0, y, z), (0.0, y + 0.5, z + 1.7), 4.2, S(q, 8, 40)) for k, (y, z) in enumerate(((37.6, 56.4), (54.4, 52.0)))]
    return core.join([flap, leaf, strap, barrel] + heads, "shoulder_rest")


def tunnel_section(q, grow=0.0):
    w = 19.5 + grow
    return rrect4(-w, w, 6.6, 41.0 + grow, (0.4, 17.0, 17.0, 0.4), S(q, 4, 28))


def tunnel_hard(q):
    """The round-topped housing behind the feed cover, collared at both ends."""
    st = [(82.6, 0.9), (92.0, 0.9), (92.2, 0.0), (212.0, 0.0), (212.2, 1.0), (221.6, 1.0)]
    o = yloft("tunnel", [(y, tunnel_section(q, g)) for y, g in st])
    tab = xprism("_tab", core.rounded([(217.0, 40.6), (217.0, 43.0), (228.6, 45.2, 1.0), (229.0, 43.4), (221.6, 41.0)], 2), -7.0, 7.0)
    return core.join([o, tab], "tunnel")


def tunnel_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.5), 0.6)
    heads = [stud(19.4, y, 18.0, 2.6, 0.7, None, s)[0] for y in (143.0, 209.0) for s in (1.0, -1.0)]
    cuts = [core.cylinder("_th", 3.3, -30.0, -10.0, 40, "x", (109.0, 22.0)), core.box("_tl", -30.0, 30.0, 100.0, 211.0, 12.2, 12.9)]
    return H.subtract(H.union(e, H.mesh(heads)), H.intersect(H.mesh(cuts), H.subtract(H.mesh([core.box("_all", -40.0, 40.0, 80.0, 230.0, 0.0, 60.0)]),
                                                                                    H.offset(H.mesh(core.duplicate(o, "_tun_in")), -1.4))), fillet=0.15), 0.2, []


# ============================================================================= receiver


def receiver_hard(q):
    o = core.prism("receiver", [(RW, -39.6), (RW, 2.0), (18.4, 9.6), (-18.4, 9.6), (-RW, 2.0), (-RW, -39.6)], 147.4, 440.0, "y")
    trunnion = core.prism("_tr", [(24.0, -41.8), (24.0, 13.0), (20.4, 19.8), (-20.4, 19.8), (-24.0, 13.0), (-24.0, -41.8)], 404.0, 441.0, "y")
    bridge = core.box("_br", -19.0, 19.0, 430.0, 455.4, 6.0, 19.8)
    lug = xprism("_lug", core.rounded([(424.0, -41.0), (424.0, -52.0), (428.0, -58.2, 3.0), (436.6, -58.2, 4.0), (438.4, -50.0, 2.0), (438.4, -41.0)], S(q, 2, 8)), -7.0, 7.0)
    latch = core.box("_lt", -7.0, 7.0, 180.4, 216.0, -42.8, -39.0)
    ears = both_sides(lambda: xprism("_ear", core.rounded([(404.4, 18.0), (404.4, 39.0, 3.0), (409.0, 45.4, 4.0), (424.6, 46.6, 1.6), (426.0, 40.0), (426.0, 18.0)], S(q, 2, 8)), 17.4, 23.6), "_ears")
    core.boolean(o, [trunnion], "UNION")
    core.boolean(o, [bridge], "UNION")
    core.boolean(o, [lug], "UNION")
    core.boolean(o, [latch], "UNION")
    core.boolean(o, [ears], "UNION")
    core.boolean(o, [core.box("_bay", -12.6, 12.6, 236.0, 403.0, -13.0, 20.0),
                     core.cylinder("_pin", 3.4, -8.0, 8.0, S(q, 10, 40), "x", (431.6, -52.6))])
    return o


def receiver_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.6), 0.5)
    heads, cuts = [], []
    for sgn in (1.0, -1.0):
        for y in (207.0, 286.4, 371.0):
            heads.append(stud(RW, y, -9.4, 2.7, 0.8, None, sgn)[0])
        for k, (y, z) in enumerate(((422.6, 0.0), (420.0, -16.0), (429.0, -16.0))):
            h, c = stud(24.0, y, z, 3.2, 0.9, 25.0 + 50.0 * k, sgn)
            heads.append(h)
            cuts.append(c)
        a, b = sorted((sgn * (RW - 1.1), sgn * (RW + 4.0)))
        cuts += [core.box("_ledge", a, b, 140.0, 404.0, -4.8, -3.4), core.box("_ledge2", a, b, 140.0, 404.0, -1.7, -1.0)]
        cuts += [core.box("_fl", *sorted((sgn * (RW - 0.6), sgn * (RW + 4.0))), 140.0, 402.0, -31.0, -30.3)]
    cuts += [core.cylinder("_h1", 1.8, -30.0, -18.0, 32, "x", (306.6, -10.2)), core.cylinder("_h2", 1.8, -30.0, -18.0, 32, "x", (307.0, -24.6))]
    # right side: the cocking handle's way, the buffer's catch and two pins under the cover
    rail = xprism("_rail", core.rounded([(213.0, -17.0, 6.0), (213.0, -30.0, 6.0), (404.0, -30.0), (404.0, -17.0)], 8), 20.0, RW + 1.3)
    cuts += [core.box("_way", RW - 1.4, RW + 4.0, 222.0, 404.0, -25.4, -21.8), core.cylinder("_p1", 1.7, 18.0, 30.0, 32, "x", (302.0, 3.4)), core.cylinder("_p2", 1.7, 18.0, 30.0, 32, "x", (311.0, 4.6)),
             core.box("_nick", RW - 1.0, RW + 3.0, 186.4, 187.6, -15.0, -4.0)]
    button, slot = stud(RW, 174.0, -8.6, 4.4, 1.2, 12.0, 1.0)
    e = H.union(e, H.mesh(heads + [button]), H.edge_break(H.mesh([rail]), 0.4))
    # bottom: the seams of the channel's two lips
    cuts += [slot, core.box("_bs", -14.6, -14.0, 220.0, 330.0, -45.0, -38.9), core.box("_bs2", 14.0, 14.6, 220.0, 330.0, -45.0, -38.9)]
    return H.subtract(e, H.mesh(cuts), fillet=0.14), 0.2, []


def bolt_hard(q):
    """The bolt, held back on the sear: it fires from the open position."""
    o = core.lathe("bolt_carrier", [(204.0, 0.0), (204.0, 10.4), (206.0, 11.8), (296.0, 11.8), (298.0, 10.4), (298.0, 4.8), (297.0, 4.6), (297.0, 0.0)], S(q, 16, 80), "y")
    lug = core.box("_roller", -5.0, 5.0, 214.0, 232.0, 8.0, 17.6)
    core.boolean(o, [core.box("_flat", -3.0, 3.0, 236.0, 300.0, 9.0, 20.0)])
    return core.join([o, lug], "bolt_carrier")


def handle_hard(q):
    """The cocking handle on the right: its slide and the bent finger piece."""
    n = S(q, 2, 8)
    base = xprism("charging_handle", core.rounded([(398.0, -30.0, 2.0), (421.0, -30.0, 2.0), (421.0, -17.4, 2.0), (398.0, -17.4, 2.0)], n), RW + 0.4, 30.0)
    arm = core.sweep("_arm", [(26.0, 414.0, -25.0), (33.0, 410.0, -21.6), (39.6, 400.0, -13.4), (45.0, 387.6, -4.0)], core.circle((0.0, 0.0), 5.2, S(q, 8, 40)))
    end = core.uv_sphere("_end", 5.9, S(q, 8, 40), S(q, 4, 20), (45.2, 387.0, -3.6))
    return core.join([base, arm, end], "charging_handle")


# ============================================================================= grip, trigger group

GRIP_REAR = curve([(-140.0, 283.0), (-118.0, 283.0), (-107.0, 287.0), (-95.0, 294.0), (-85.0, 300.0), (-75.0, 300.8), (-66.0, 298.0), (-60.0, 290.0), (-54.0, 284.0)])
GRIP_FRONT = curve([(-140.0, 331.0), (-128.0, 331.4), (-120.0, 328.6), (-110.0, 329.6), (-100.0, 335.4), (-86.0, 345.0), (-78.0, 350.0), (-66.0, 352.0), (-54.0, 352.0)])
GRIP_W = curve([(-140.0, 15.6), (-124.0, 16.6), (-105.0, 16.0), (-85.0, 15.2), (-54.0, 14.6)])


def grip_hard(q):
    zs = [-140.0, -126.0, -118.0, -108.0, -97.0, -86.0, -76.0, -66.0, -58.0] if q <= 1 else np.arange(-140.0, -57.9, 1.0).round(2).tolist()
    n = S(q, 3, 14)
    o = core.loft("grip", [(z, rrect4(-GRIP_W(z), GRIP_W(z), GRIP_REAR(z), GRIP_FRONT(z), (9.0, 9.0, 9.0, 9.0), n)) for z in zs])
    foot = xprism("_foot", core.rounded([(276.0, -50.0), (276.0, -124.0), (285.0, -127.4, 5.0), (291.0, -131.6, 8.0), (311.0, -136.4), (322.0, -137.6, 5.0), (331.0, -134.6, 4.0),
                                         (340.0, -130.0), (360.0, -100.0), (360.0, -50.0)], S(q, 2, 8)), -30.0, 30.0)
    core.intersect("grip", [o, foot])
    top = xprism("_top", core.rounded([(274.0, -39.8), (274.0, -50.0, 3.0), (279.0, -57.6, 4.0), (290.0, -60.4, 3.0), (300.0, -64.0), (352.0, -64.0), (352.0, -39.8)], S(q, 2, 8)), -14.6, 14.6)
    core.boolean(o, [top], "UNION")
    return o


def grip_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 2.0), 1.2)
    comb = [core.box("_rib", -40.0, 40.0, 270.0, 360.0, z, z + 2.0) for z in np.arange(-126.4, -80.0, 5.15)]
    for b in comb:              # the ribs lean a little, down to the front, as on the photo
        b.data.transform(core.Matrix.Translation((0, 310.0, -103.0)) @ core.Matrix.Rotation(math.radians(-3.0), 4, "X") @ core.Matrix.Translation((0, -310.0, 103.0)))
    shell = H.subtract(H.mesh(comb), H.offset(H.mesh(core.duplicate(o, "_grip_in")), -0.9))
    e = H.subtract(e, shell, fillet=0.45)
    h1, c1 = stud(14.6, 310.0, -50.0, 8.2, 0.7, 98.0, -1.0)
    h2, _ = stud(14.6, 330.4, -46.0, 4.0, 1.4, None, 1.0)
    h3, _ = stud(14.6, 330.4, -46.0, 2.6, 1.0, None, -1.0)
    seat = core.lathe("_seat", [(-18.0, 8.2), (-13.8, 8.2), (-13.8, 9.0), (-18.0, 9.0)], 64, "x", (310.0, -50.0))
    return H.subtract(H.union(e, H.mesh([h1, h2, h3])), H.mesh([c1, seat]), fillet=0.12), 0.2, []


def housing_hard(q):
    n = S(q, 2, 10)
    o = xprism("housing", core.rounded([(350.0, -39.8), (350.0, -54.6), (403.0, -54.6), (404.0, -62.6, 2.0), (414.0, -62.8, 4.0), (422.6, -57.6, 5.0), (425.6, -45.0, 3.0), (425.6, -39.8)], n), -13.8, 13.8)
    loop = xprism("_loop", core.rounded([(409.4, -58.0), (408.6, -73.0, 9.0), (400.6, -87.0, 12.0), (380.0, -92.8, 16.0), (357.0, -91.4, 8.0), (344.0, -83.0), (348.0, -79.0), (359.0, -87.4, 6.0),
                                         (379.6, -88.8, 12.0), (397.4, -83.4, 9.0), (404.4, -71.6, 7.0), (404.8, -58.0)], n), -5.6, 5.6)
    core.boolean(o, [loop], "UNION")
    return o


def housing_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.8), 0.8)
    heads = [stud(13.8, 413.4, -47.0, 3.4, 1.2, None, s)[0] for s in (1.0, -1.0)]
    safety = [stud(13.8, 344.0, -47.6, 3.0, 2.4, None, s)[0] for s in (1.0, -1.0)]
    return H.union(e, H.mesh(heads + safety)), 0.18, []


def trigger_hard(q):
    return xprism("trigger", core.rounded([(357.0, -50.0), (371.0, -50.0), (370.4, -62.0, 10.0), (372.6, -73.4, 9.0), (384.0, -84.0, 1.2), (381.4, -86.0, 1.2), (366.0, -79.6, 12.0), (359.4, -66.0, 10.0)], S(q, 3, 12)), -4.4, 4.4)


# ============================================================================= feed cover, tray, hanger

#            y     wR    zs    cR    zt    cL    zf    wL    zb
COVER = [(222.0, 20.4, 28.0, 10.0, 39.4, -10.0, 39.0, 20.4, 10.4),
         (240.0, 21.2, 30.0, 10.0, 40.8, -10.0, 40.4, 21.2, 9.6),
         (290.0, 25.0, 33.0, 12.0, 43.4, -10.6, 41.6, 25.4, 6.6),
         (312.0, 27.0, 35.0, 13.0, 45.2, -11.0, 41.8, 28.0, 6.6),
         (318.0, 27.0, 35.4, 13.0, 49.4, -11.0, 42.0, 28.0, 6.6),
         (351.0, 27.0, 36.0, 13.6, 50.6, -11.6, 42.2, 28.0, 6.6),
         (359.0, 27.0, 36.4, 14.0, 53.4, -15.6, 43.4, 28.0, 6.6),
         (366.0, 27.0, 36.8, 14.0, 55.0, -19.0, 45.4, 28.0, 6.6),
         (377.0, 27.0, 36.8, 14.4, 52.2, -20.0, 46.0, 28.0, 6.6),
         (390.0, 27.0, 36.6, 15.0, 50.2, -20.4, 45.4, 28.0, 6.6),
         (402.6, 27.0, 36.0, 15.0, 48.6, -20.4, 44.0, 28.0, 6.6)]


def cover_hard(q):
    secs = []
    for y, wr, zs, cr, zt, cl, zf, wl, zb in COVER:
        secs.append((y, [(wr, zb), (wr, zs), (cr, zt), (cl, zt), (cl - 1.2, zf), (-wl, zf - 1.4), (-wl, zb)]))
    o = yloft("feed_cover", secs)
    core.boolean(o, [core.box("_left", -60.0, -2.0, 296.4, 420.0, -10.0, 29.6), core.box("_mid", -3.0, 60.0, 328.0, 420.0, -10.0, 29.6),
                     core.box("_in", -18.4, 18.4, 226.0, 296.0, 0.0, 34.0), core.box("_in2", -1.0, 24.0, 290.0, 330.0, 0.0, 29.6)])
    nose = xprism("_nose", core.rounded([(400.0, 29.8), (400.0, 46.0), (405.0, 46.4, 3.0), (413.0, 42.6, 5.0), (419.0, 35.4, 5.0), (413.0, 28.6, 5.0), (406.0, 28.8)], S(q, 2, 8)), -16.6, 16.6)
    pin = core.lathe("_pin", [(-27.6, 0.0), (-27.6, 5.4), (-26.8, 6.2), (-24.0, 6.2), (-24.0, 4.6), (24.0, 4.6), (24.0, 6.2), (28.4, 6.2), (29.2, 5.4), (29.2, 0.0)], S(q, 12, 56), "x", HINGE)
    return core.join([core.union("feed_cover", [o, nose]), pin], "feed_cover")


def cover_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 1.6), 1.0)
    # the pressed ribs on the left flange, the latch on the right, the spot welds along the skirt
    adds = [xprism("_pr", [(328.0, 41.0), (331.4, 48.8), (335.0, 48.8), (333.0, 41.0)], -16.0, -9.0)]
    heads = [stud(25.0 if y > 262 else 22.6, y, z, 2.0, 1.4 if s < 0 else 0.7, None, s)[0] for y, z in ((250.0, 14.5), (269.0, 11.6), (284.0, 10.6)) for s in (1.0, -1.0)]
    latch = [xprism("_lv", core.rounded([(279.0, 22.0, 3.0), (287.6, 22.0, 3.0), (289.0, 33.0, 3.0), (280.4, 33.0, 3.0)], 6), 22.0, 27.4), core.cylinder("_lp", 2.6, 20.0, 28.4, 32, "x", (284.4, 30.0))]
    e = H.union(e, H.edge_break(H.mesh(adds + latch), 0.7), H.mesh(heads), fillet=0.5)
    return e, 0.2, []


def plate_feed_hard(q):
    """The feed cover's inner plate: its notched edge shows under the cover on the left."""
    o = core.box("feed_plate", -27.0, 20.0, 299.6, 400.6, 23.0, 30.0)
    core.boolean(o, [core.box("_n1", -40.0, -24.6, 312.6, 314.0, 20.0, 29.0), core.box("_n2", -40.0, -24.6, 356.0, 369.0, 20.0, 26.0), core.box("_n3", -40.0, -24.6, 387.6, 389.0, 20.0, 29.0),
                     core.box("_ch", -22.0, 14.0, 330.0, 402.0, 20.0, 26.4)])
    return o


def tray_hard(q):
    n = S(q, 3, 10)
    floor = core.box("tray", -46.0, 21.6, 325.0, 406.0, 1.4, 7.0)
    core.boolean(floor, [core.box("_slot", -7.6, 7.6, 336.0, 420.0, -5.0, 12.0)])

    def post(y0, y1):
        return core.prism("_post", core.rounded([(-20.0, -2.0), (-20.0, 19.8), (-46.0, 19.8, 2.0), (-46.0, 4.0, 6.0), (-40.0, -2.0)], n), y0, y1, "y")
    ridges = [core.box("_r%d" % k, -45.0, -14.0, y - 1.5, y + 1.5, 6.0, 9.0) for k, y in enumerate((340.6, 368.6))]
    # the hanger: a plate with keyholes under a lip that rolls out under the belt
    plate = xprism("_plate", core.rounded([(326.0, -9.0), (326.0, -36.0, 2.0), (337.0, -42.6), (337.0, -51.0), (328.4, -52.6, 2.0), (328.4, -101.0, 4.0), (403.0, -101.4, 4.0), (403.6, -52.6, 2.0),
                                          (391.0, -51.0), (391.0, -42.6), (402.6, -36.0, 2.0), (402.6, -9.0)], S(q, 1, 6)), -48.0, -46.0)
    prof = [(-46.0, -11.0), (-48.0, -11.0), (-50.8, -8.0), (-51.2, -4.4), (-49.6, -1.2), (-46.0, 1.4), (-42.0, 1.4), (-42.0, -0.6), (-45.4, -0.8), (-47.8, -3.2), (-48.6, -5.0), (-48.2, -7.4)]
    lip = core.prism("_lipb", prof, 321.6, 407.0, "y")
    trim = xprism("_trim", core.rounded([(326.0, -14.0), (321.4, -8.6, 2.0), (323.4, -3.4, 4.0), (329.0, 2.0), (399.0, 2.0), (404.6, -3.0, 4.0), (407.2, -9.4, 2.0), (402.6, -14.0)], n), -60.0, -40.0)
    lip = core.intersect("_lipb", [lip, trim])
    return core.join([core.union("tray", [floor, post(314.6, 326.2), post(405.0, 414.4)] + ridges), plate, lip], "tray")


def tray_high(o):
    e = H.edge_break(H.mesh(o), 0.4)
    cuts = [core.box("_crease", -50.0, -47.6, 370.6, 371.4, -98.0, -12.0), core.box("_crease2", -50.0, -47.6, 375.6, 376.4, -98.0, -12.0)]
    dim = [core.uv_sphere("_d", 2.2, 24, 12, (-49.4, y, z)) for y, z in ((347.0, -66.0), (357.6, -66.4), (347.0, -85.0))]
    return H.subtract(e, H.mesh(cuts + dim), fillet=0.2), 0.16, []


# ============================================================================= bandoleer and belt

BAG = (-92.4, 365.0)                        # centre in plan (x, y)
BELT = [(1.0, 13.6), (-14.2, 13.9), (-29.4, 14.2), (-44.5, 14.5), (-59.2, 10.8), (-70.6, 0.9), (-75.6, -13.4), (-76.4, -28.6)]


def bag_section(z, q, grow=0.0):
    hx = curve([(-152.0, 38.0), (-146.0, 41.0), (-90.0, 43.0), (-30.0, 41.8), (-12.0, 40.0)])(z) + grow
    hy = curve([(-152.0, 38.6), (-146.0, 41.0), (-90.0, 42.4), (-30.0, 41.4), (-12.0, 40.0)])(z) + grow
    return rrect4(BAG[0] - hx, BAG[0] + hx, BAG[1] - hy, BAG[1] + hy, (11.0, 11.0, 11.0, 11.0), S(q, 2, 14))


def bag_hard(q):
    zs = [-152.0, -146.0, -90.0, -38.0, -37.8, -16.0, -12.0] if q <= 1 else np.arange(-152.0, -11.9, 2.0).round(2).tolist() + [-37.8]
    o = core.loft("magazine", [(z, bag_section(z, q, 1.3 if z > -37.9 else 0.0)) for z in sorted(zs)])
    core.boolean(o, [core.box("_mouth", -86.0, -58.0, 328.0, 402.0, -34.0, 0.0)])
    return o


def bag_high(o):
    e = H.edge_break(H.mesh(o), 1.6)
    hx, hy = 43.2, 42.8
    adds = []
    # two webbing straps round the bag, the flap's snap, the seams of the corners
    for y in (345.0, 385.0):
        strap = core.box("_web", BAG[0] - hx - 3.0, BAG[0] + hx + 3.0, y - 9.0, y + 9.0, -156.0, -20.0)
        adds.append(H.intersect(H.mesh([strap]), H.offset(H.mesh(core.duplicate(o, "_bag_o")), 1.0)))
    snap = core.lathe("_snap", [(BAG[0] - hx - 2.6, 0.0), (BAG[0] - hx - 2.6, 4.0), (BAG[0] - hx - 1.6, 6.0), (BAG[0] - hx + 4.0, 6.0), (BAG[0] - hx + 4.0, 0.0)], 40, "x", (365.0, -30.0))
    e = H.union(e, *adds, H.mesh([snap]), fillet=0.4)
    rows = []                  # stitch rows: a shallow gutter 3 mm inside each edge of the flap and of the straps
    for z in (-34.4,):
        rows.append(core.box("_st", -160.0, -20.0, 300.0, 420.0, z - 0.35, z + 0.35))
    for y in (337.6, 352.4, 377.6, 392.4):
        rows.append(core.box("_st", -160.0, -20.0, y - 0.35, y + 0.35, -152.0, -22.0))
    gut = H.subtract(H.mesh(rows), H.offset(H.mesh(core.duplicate(o, "_bag_i")), 0.35))
    return H.smooth(H.subtract(e, gut), iterations=1), 0.3, []


CASE = [(0.0, 0.0), (0.0, 5.9), (1.3, 6.0), (1.7, 5.3), (3.2, 5.3), (4.2, 5.95), (39.0, 5.75), (43.4, 4.4), (51.2, 4.35), (51.2, 0.0)]
CASE_LOW = [(0.0, 0.0), (0.0, 6.0), (39.0, 5.8), (43.4, 4.4), (51.2, 4.4), (51.2, 0.0)]
BULLET = [(50.4, 0.0), (50.4, 3.9), (57.0, 3.85), (62.0, 3.1), (67.0, 1.8), (70.4, 0.6), (71.0, 0.0)]
BULLET_LOW = [(50.4, 0.0), (50.4, 3.95), (57.0, 3.9), (64.6, 2.5), (71.0, 0.0)]
BASE_Y = 331.4


def belt_solids(name, prof, q, segs):
    out = []
    for k, (x, z) in enumerate(BELT):
        o = core.lathe("_%s%d" % (name, k), prof, segs, "y")
        o.data.transform(core.Matrix.Translation((x, BASE_Y, z)))
        out.append(o)
    return core.join(out, name)


def cases_hard(q):
    return belt_solids("cases", S(q, CASE_LOW, CASE), q, S(q, 9, 48))


def bullets_hard(q):
    return belt_solids("bullets", S(q, BULLET_LOW, BULLET), q, S(q, 7, 40))


def links_hard(q):
    """The belt's links: a wide loop round each case, a tab across to a narrow loop round the next."""
    out = []
    n = S(q, 9, 48)
    for k, (x, z) in enumerate(BELT):
        for y0, y1 in ((343.6, 356.4), (359.4, 365.6)):
            if y0 > 350.0 and k == 0:
                continue
            out.append(core.lathe("_lk", [(y0, 5.6), (y0, 6.75), (y1, 6.75), (y1, 5.6)], n, "y", (x, z)))
        if k + 1 < len(BELT):                  # the tab: from the top of this case's loop to the next one's
            nx, nz = BELT[k + 1]
            d = math.hypot(nx - x, nz - z)
            ux, uz = (nx - x) / d, (nz - z) / d
            px, pz = -uz, ux                   # square to the belt; the belt runs left, so its outer side is -p
            quad = [(x + ux * a - px * h, z + uz * a - pz * h) for a, h in ((1.0, 6.7), (d - 1.0, 6.7), (d - 1.0, 5.4), (1.0, 5.4))]
            out.append(core.prism("_tab", quad, 350.0, 363.6, "y"))
    return core.join(out, "links")


# ============================================================================= rear sight


def rear_sight_hard(q):
    n = S(q, 2, 8)
    base = xprism("rear_sight", core.rounded([(419.6, 19.0), (419.6, 24.0, 1.2), (424.0, 26.4), (452.0, 26.4, 1.2), (459.0, 24.6, 1.2), (459.0, 19.0)], n), -13.6, 13.6)

    def ear():
        return xprism("_ear", core.rounded([(430.4, 24.0), (433.0, 34.0, 4.0), (429.8, 43.0, 4.0), (432.4, 51.0, 4.0), (441.0, 52.8, 5.0), (447.4, 47.0, 4.0), (448.8, 38.0), (447.4, 30.0, 3.0), (452.0, 24.0)], n), 10.9, 14.2)
    pin = core.lathe("_lp", [(-15.8, 0.0), (-15.8, 4.4), (-14.0, 4.8), (-14.0, 2.6), (14.0, 2.6), (14.0, 4.8), (17.4, 4.4), (17.4, 0.0)], S(q, 10, 48), "x", LEAF)
    spring = core.join([core.box("_sp", -5.0, 5.0, 441.0, 452.8, 26.0, 29.4)], "_sp")
    return core.join([core.union("rear_sight", [base, both_sides(ear, "_ears"), spring]), pin], "rear_sight")


def leaf_hard(q):
    """The leaf, raised: a frame round one long window, its foot between the ears."""
    y0, y1 = LEAF[0] - 2.2, LEAF[0] + 2.2
    o = core.prism("leaf", core.rounded([(-10.4, 40.6, 2.0), (10.4, 40.6, 2.0), (10.4, 106.4, 2.0), (-10.4, 106.4, 2.0)], S(q, 2, 8)), y0, y1, "y")
    core.boolean(o, [core.prism("_win", core.rounded([(-6.2, 55.0, 1.6), (6.2, 55.0, 1.6), (6.2, 102.8, 1.6), (-6.2, 102.8, 1.6)], S(q, 2, 8)), y0 - 3.0, y1 + 3.0, "y")])
    return o


def leaf_high(o):
    e = H.edge_break(H.mesh(o), 0.4)
    cuts = []                                  # the range marks on both rails, longer at every other hundred
    for k in range(9):
        z = 57.6 + 5.0 * k
        for sgn in (1.0, -1.0):
            a, b = sorted((sgn * 10.6, sgn * (7.4 if k % 2 == 0 else 8.6)))
            cuts.append(core.box("_rm", a, b, LEAF[0] - 3.0, LEAF[0] - 1.95, z - 0.22, z + 0.22))
    return H.subtract(e, H.mesh(cuts), fillet=0.05), 0.09, []


def slide_hard(q):
    """The slide on the leaf with the peep, and its two knobs."""
    y0 = APERTURE_X
    o = core.prism("slide", core.rounded([(-12.6, 74.6, 2.0), (12.6, 74.6, 2.0), (12.6, 86.4, 2.0), (6.4, 88.0), (4.6, 91.6, 2.4), (-4.6, 91.6, 2.4), (-6.4, 88.0), (-12.6, 86.4, 2.0)], S(q, 2, 8)), y0, y0 + 8.0, "y")
    knobs = both_sides(lambda: core.lathe("_kn", [(12.0, 0.0), (12.0, 5.2), (13.4, 6.2), (17.6, 6.2), (18.4, 5.4), (18.4, 0.0)], S(q, 12, 56), "x", (y0 + 4.0, 80.4)), "_knobs")
    o = core.union("slide", [o, knobs])
    core.boolean(o, [core.lathe("_peep", [(y0 - 1.0, 0.0), (y0 - 1.0, 6.0), (y0 + 2.6, APERTURE), (y0 + 5.0, APERTURE), (y0 + 9.0, 5.6), (y0 + 9.0, 0.0)], S(q, 20, 96), "y", (0.0, SIGHT_Z))])
    return o


def slide_high(o):
    e = H.edge_break(H.mesh(o), 0.3)
    cuts = []
    for sgn in (1.0, -1.0):                    # knurled knobs
        for k in range(30):
            a = 2 * math.pi * k / 30
            c, s = math.cos(a), math.sin(a)
            x0, x1 = sorted((sgn * 13.8, sgn * 17.4))
            cuts.append(rod("_kn", (x0, APERTURE_X + 4.0 + 6.4 * c, 80.4 + 6.4 * s), (x1, APERTURE_X + 4.0 + 6.4 * c, 80.4 + 6.4 * s), 0.42, 8))
    return H.subtract(e, H.mesh(cuts), fillet=0.06), 0.09, []


# ============================================================================= forearm, liner, shield


def fore_section(grow=0.0):
    g = grow
    right = [(26.0 + g, -14.0), (26.0 + g, -38.0), (23.6 + g, -47.0), (14.6 + g, -60.4 - g), (12.0, -62.2 - g)]
    return right + [(-x, z) for x, z in right[::-1]]


def forearm_hard(q):
    return core.prism("forearm", fore_section(), 449.4, 703.8, "y")


def forearm_high(o):
    e = H.edge_break(H.mesh(o), 2.2)
    comb = []
    for k in range(31):                        # ribs round the sides and the bottom, 8.1 mm apart
        y = 453.6 + 8.1 * k
        if y + 4.4 < 703.0:
            comb.append(core.box("_fg", -40.0, 40.0, y, y + 4.4, -80.0, -19.4))
    shell = H.subtract(H.mesh(comb), H.offset(H.mesh(core.duplicate(o, "_fore_in")), -1.5))
    e = H.subtract(e, shell, fillet=0.7)
    heads, slots = [], []
    for sgn in (1.0, -1.0):
        for k, y in enumerate((506.6, 542.6, 606.4)):
            h, c = stud(26.0, y, -16.6, 2.7, 0.6, 30.0 * k, sgn)
            heads.append(h)
            slots.append(c)
    return H.subtract(H.union(e, H.mesh(heads)), H.mesh(slots), fillet=0.1), 0.22, []


def liner_hard(q):
    """The steel in the forearm: two rails a side, the end plates, the plain part of the barrel's shroud."""
    rail = both_sides(lambda: core.prism("_rl", [(20.0, -14.6), (26.6, -14.6), (27.4, -13.6), (27.4, -10.6), (26.2, -9.4), (27.4, -8.4), (27.4, -4.6), (26.0, -3.0), (20.0, -3.0)], 438.4, 703.6, "y"), "_rails")
    top = core.box("_topp", -24.0, 24.0, 440.0, 711.0, -14.0, -5.0)
    ends = []
    for y0, y1, zt in ((441.0, 449.6, -14.0), (703.6, 712.4, -3.4)):
        s = fore_section(0.7)
        s = [(x, zt if z == -14.0 else z) for x, z in s]
        ends.append(core.prism("_end", s, y0, y1, "y"))
    core.boolean(ends[1], [core.cylinder("_gh", 9.6, 700.0, 720.0, S(q, 14, 64), "y", (0.0, GAS_Z)), core.box("_bore", -15.0, 15.0, 700.0, 720.0, -12.0, 0.0)])
    shroud = core.lathe("_shroud", [(433.0, 0.0), (433.0, 23.6), (506.4, 23.6), (506.4, 0.0)], S(q, 24, 112), "y", (0.0, SHIELD_C))
    return core.join([core.union("liner", [top, rail]), core.union("_e", ends) if False else core.join(ends, "_ends"), shroud], "liner")


def liner_high(o):
    e = H.edge_break(H.mesh(o), 0.5)
    heads = []
    for sgn in (1.0, -1.0):
        for y, z in ((445.2, -24.0), (445.6, -46.0), (708.0, -16.0), (708.0, -46.0)):
            heads.append(stud(26.0 if z > -40 else 24.0, y, z, 2.4, 1.4 if z > -40 else 1.2, None, sgn)[0])
    cuts = [core.cylinder("_v%d" % k, 3.6, 710.4, 716.0, 40, "y", (x, -53.6)) for k, x in enumerate((-9.0, 9.0))] + [core.box("_vs", -1.4, 1.4, 710.4, 716.0, -58.0, -49.0)]
    return H.subtract(H.union(e, H.mesh(heads)), H.mesh(cuts), fillet=0.15), 0.2, []


def shield_section(q, r, foot):
    a0 = math.degrees(math.asin((foot - SHIELD_C) / r))
    lo = [a0, 10.0, 32.0, 52.0, 72.0, 90.0]
    ang = lo + [180.0 - a for a in lo[::-1][1:]] if q <= 1 else np.linspace(a0, 180.0 - a0, 97).tolist()
    return [(r * math.cos(math.radians(a)), SHIELD_C + r * math.sin(math.radians(a))) for a in ang]


def shield_hard(q):
    """The slotted sheet over the barrel: twelve slots a side, a closed strip along the crest."""
    outer = shield_section(q, SHIELD_R, -3.2)
    inner = shield_section(q, SHIELD_R - 1.6, -3.2)
    o = core.prism("shield", outer + inner[::-1], 506.2, 712.6, "y")
    cuts = []
    for y in SLOTS:
        pts = core.rounded([(y - 3.3, 7.0, 3.2), (y + 3.3, 7.0, 3.2), (y + 3.3, 25.6, R(q, 1.4)), (y - 3.3, 25.6, R(q, 1.4))], S(q, 1, 8))
        cuts += [xprism("_s", pts, 6.6, 40.0), xprism("_s", pts, -40.0, -6.6)]
    core.boolean(o, cuts)
    # the rear edge slopes up to the full height
    core.boolean(o, [xprism("_slope", [(500.0, 40.0), (500.0, 24.4), (507.0, 24.9), (513.0, 25.4), (520.0, 28.0), (520.0, 40.0)], -12.0, 12.0)])
    return o


def shield_high(o):
    e = H.edge_break(H.mesh(o), 0.35)
    heads = [stud(24.6, 707.4, 6.4, 2.2, 1.4, None, s)[0] for s in (1.0, -1.0)]
    return H.union(e, H.mesh(heads)), 0.14, []


def swivel_hard(q):
    """The sling loop's plate on the forearm's left, and the loop."""
    c, a = (675.6, -37.6), math.radians(-37.0)

    def turn(p):
        return (c[0] + p[0] * math.cos(a) - p[1] * math.sin(a), c[1] + p[0] * math.sin(a) + p[1] * math.cos(a))
    plate = xprism("swivel", core.rounded([turn(p) + (1.6,) for p in ((-15.0, -8.6), (20.4, -8.6), (20.4, 8.0), (-15.0, 8.0))], S(q, 1, 6)), -28.6, -25.0)
    path = [(-29.6, 658.8, -36.2), (-31.0, 647.4, -38.8), (-31.4, 643.8, -34.6), (-31.4, 645.6, -30.6), (-31.4, 667.0, -12.4), (-31.4, 672.6, -10.6), (-31.4, 676.4, -14.0), (-30.6, 674.4, -20.0), (-29.6, 669.4, -26.4)]
    loop = core.sweep("_lp", path, core.circle((0.0, 0.0), 1.9, S(q, 5, 20)), up=(1.0, 0.0, 0.0))
    heads = [core.lathe("_sh%d" % k, [(-28.0, 0.0), (-28.0, 4.0), (-29.8, 4.0), (-30.3, 3.4), (-30.3, 0.0)], S(q, 8, 44), "x", p) for k, p in enumerate(((674.0, -35.4), (687.6, -48.6)))]
    return core.join([plate, loop] + heads, "swivel")


def swivel_high(o):
    e = H.edge_break(H.mesh(o), 0.4)
    cuts = []
    for (y, z), t in (((674.0, -35.4), 28.0), ((687.6, -48.6), 88.0)):
        b = core.box("_ss", -31.4, -29.3, -5.0, 5.0, -0.55, 0.55)
        b.data.transform(core.Matrix.Translation((0.0, y, z)) @ core.Matrix.Rotation(math.radians(t), 4, "X"))
        cuts.append(b)
    return H.subtract(e, H.mesh(cuts), fillet=0.08), 0.11, []


# ============================================================================= barrel, gas system, muzzle


def barrel_hard(q):
    sg = S(q, 20, 112)
    o = core.lathe("barrel", [(500.0, 0.0), (500.0, 12.2), (812.4, 12.2), (813.0, 10.9), (956.0, 10.7), (956.4, 11.9), (997.6, 11.9), (997.6, 0.0)], sg, "y")
    parts = [o]
    for y0, y1 in ((813.4, 829.0), (863.6, 880.6)):
        parts.append(core.lathe("_cl", [(y0, 10.0), (y0, 13.4), (y1, 13.4), (y1, 10.0)], S(q, 16, 80), "y"))
        parts.append(core.prism("_cb", core.rounded([(-4.6, 11.0), (4.6, 11.0), (4.6, 16.8, 2.0), (-4.6, 16.8, 2.0)], S(q, 1, 6)), y0 + 1.6, y1 - 1.8, "y"))
        parts.append(core.box("_cw", -6.0, 6.0, y0 + 0.8, y1 - 0.8, -17.0, -11.0))
    return core.join(parts, "barrel")


def barrel_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.6), 0.4)
    cuts = [core.cylinder("_b%d" % k, 1.3, -20.0, -4.0, 28, "x", p) for k, p in enumerate(((821.6, 9.6), (872.4, 10.4), (963.4, 7.6), (988.6, 8.0)))]
    cuts += [core.cylinder("_t%d" % k, 1.6, 15.8, 20.0, 28, "z", (0.0, y)) for k, y in enumerate((821.0, 872.0))]
    return H.subtract(e, H.mesh(cuts), fillet=0.12), 0.18, []


def gas_hard(q):
    sg = S(q, 18, 104)
    prof = [(705.0, 0.0), (705.0, 8.6), (716.4, 8.6), (716.6, 10.0), (726.6, 10.0), (727.0, 11.9), (732.4, 11.9), (732.8, 15.0), (741.0, 15.0), (741.6, 13.6), (884.0, 13.6), (884.4, 15.4),
            (892.0, 15.4), (892.6, 10.3), (950.4, 10.3), (952.2, 9.2), (952.2, 5.0), (944.0, 5.0), (944.0, 0.0)]
    if q <= 1:
        prof = [(705.0, 0.0), (705.0, 9.6), (727.0, 9.6), (727.0, 11.9), (732.6, 11.9), (732.6, 15.0), (741.4, 14.8), (741.4, 13.6), (884.2, 13.6), (884.2, 15.4), (892.2, 15.2), (892.2, 10.3),
                (950.4, 10.3), (952.2, 9.2), (952.2, 5.0), (946.0, 0.0)]
    o = core.lathe("gas", prof, sg, "y", (0.0, GAS_Z))
    post = core.lathe("_post", [(-57.6, 0.0), (-57.6, 7.8), (-56.8, 8.6), (-52.6, 8.6), (-52.0, 7.6), (-36.0, 7.6), (-36.0, 0.0)], S(q, 12, 64), "z", (0.0, 819.0))
    return core.join([o, post], "gas")


def gas_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.6), 0.4)
    cuts = []
    for y0, y1, r in ((733.4, 740.4, 15.0), (885.0, 891.4, 15.4)):         # the two knurled nuts
        for k in range(54):
            a = 2 * math.pi * k / 54
            cuts.append(rod("_gk", (r * 1.01 * math.cos(a), y0, GAS_Z + r * 1.01 * math.sin(a)), (r * 1.01 * math.cos(a), y1, GAS_Z + r * 1.01 * math.sin(a)), 0.5, 8))
    cuts += [core.cylinder("_g%d" % k, 1.5, -20.0, -8.0, 24, "x", (757.4, z)) for k, z in enumerate((-31.0, -37.0))]
    # the lock wire from the nut to the front clamp, twisted
    wire = []
    p0, p1 = np.array([-12.6, 757.4, -36.6]), np.array([-9.0, 812.0, -14.4])
    for k in range(14):
        a, b = p0 + (p1 - p0) * k / 14, p0 + (p1 - p0) * (k + 1) / 14
        off = 13.0 * np.array([math.cos(math.radians(205.0 - 50.0 * k / 14)), 0.0, 0.0])
        a[0] = -math.sqrt(max(1.0, 13.9 ** 2 - (a[2] - GAS_Z) ** 2))
        b[0] = -math.sqrt(max(1.0, 13.9 ** 2 - (b[2] - GAS_Z) ** 2))
        wire.append(rod("_w", tuple(a), tuple(b), 0.62, 10))
        del off
    return H.union(H.subtract(e, H.mesh(cuts), fillet=0.08), H.mesh(wire)), 0.16, []


def hider_hard(q):
    prof = [(1018.4, 0.0), (1018.4, 12.2), (1085.0, 12.3), (1103.6, 8.9), (1105.0, 7.6), (1105.0, 5.4), (1097.0, 5.4), (1092.0, 7.8), (1036.0, 7.8), (1034.0, 3.9), (1026.0, 3.9), (1026.0, 0.0)]
    o = core.lathe("flash_hider", prof, S(q, 25, 120), "y")
    half = [(1031.0, 0.0), (1036.0, 3.4), (1046.0, 5.5), (1056.0, 6.1), (1078.0, 6.1), (1089.0, 5.2), (1098.0, 2.8), (1103.0, 0.0)] if q > 1 else [(1031.0, 0.0), (1041.0, 4.8), (1054.0, 6.1), (1080.0, 6.1), (1094.0, 4.0), (1103.0, 0.0)]
    lens = half + [(y, -t) for y, t in half[1:-1][::-1]]
    cuts = []
    for a in (180.0, 108.0, 36.0, -36.0, -108.0):
        s = core.prism("_slot", [(t, y) for y, t in lens], 3.0, 20.0, "z")
        s.data.transform(core.Matrix.Rotation(math.radians(a - 90.0), 4, "Y").inverted())
        cuts.append(s)
    core.boolean(o, cuts)
    return o


def hider_high(o):
    return H.edge_break(H.mesh(o), 0.45), 0.14, []


def front_sight_hard(q):
    n = S(q, 2, 10)
    o = xprism("front_sight", core.rounded([(956.8, 8.0), (957.4, 17.0, 4.0), (981.4, 76.6), (995.0, 76.6), (997.2, 74.0, 1.0), (995.6, 8.0)], n), -2.7, 2.7)
    win = xprism("_win", core.rounded([(965.0, 15.4, 2.0), (981.8, 57.4, 4.0), (985.4, 61.0, 2.6), (989.2, 57.4, 3.0), (987.4, 28.0), (986.4, 15.4, 2.0)], n), -10.0, 10.0)
    core.boolean(o, [win])
    head = xprism("_head", [(981.0, 75.0), (982.6, 79.6), (988.6, 79.6), (995.6, 79.6), (997.2, 75.0)], -2.7, 2.7)
    post = xprism("_postb", [(988.8, 79.0), (POST_X - 0.8, SIGHT_Z), (POST_X + 1.0, SIGHT_Z), (996.2, 80.6), (996.2, 79.0)], -1.2, 1.2)
    core.boolean(o, [head], "UNION")
    core.boolean(o, [post], "UNION")
    return o


# ============================================================================= bipod


def yoke_hard(q):
    n = S(q, 2, 8)
    ring = core.lathe("yoke", [(997.4, 10.0), (997.4, 13.4), (998.4, 14.4), (1017.4, 14.4), (1018.4, 13.4), (1018.4, 10.0)], S(q, 20, 104), "y")
    body = xprism("_body", core.rounded([(979.6, -9.0), (978.0, -15.0, 2.0), (984.0, -20.0, 3.0), (988.0, -26.0), (987.6, -45.4, 1.6), (993.0, -46.6), (993.6, -56.0, 6.0), (1000.0, -63.0, 8.0),
                                         (1012.0, -63.0, 8.0), (1018.6, -54.0, 6.0), (1017.6, -9.0)], n), -9.0, 9.0)
    return core.union("yoke", [ring, body])


def yoke_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.8), 0.6)
    return H.subtract(e, H.mesh([core.box("_ys", -20.0, 20.0, 988.0, 1018.0, -24.4, -23.6)]), fillet=0.15), 0.18, []


LEG_X, LEG_Z = 19.2, -53.0


def legs_hard(q):
    """Both legs folded back along the gas cylinder: the head on its screw, the tube, the extension with
    its foot, and the perforated sheet that stands up beside the cylinder."""
    n = S(q, 2, 8)

    def leg():
        head = xprism("_hd", core.rounded([(984.0, -47.0, 3.0), (998.0, -43.0, 6.0), (1010.0, -41.8, 9.0), (1019.6, -52.0, 9.0), (1010.0, -63.0, 9.0), (998.0, -61.4, 6.0), (984.0, -59.0, 3.0)], n), 9.4, 16.4)
        screw = core.lathe("_sc", [(16.0, 0.0), (16.0, 9.2), (18.8, 9.2), (19.8, 8.0), (19.8, 0.0)], S(q, 14, 64), "x", PIVOT)
        neck = core.lathe("_nk", [(972.0, 0.0), (972.0, 7.2), (990.0, 7.2), (992.0, 5.6), (992.0, 0.0)], S(q, 9, 56), "y", (LEG_X - 3.4, LEG_Z))
        tube = core.lathe("_tb", [(776.0, 0.0), (776.0, 7.0), (779.0, 7.0), (779.0, 6.2), (974.0, 6.2), (974.0, 0.0)], S(q, 9, 56), "y", (LEG_X, LEG_Z))
        ext = core.lathe("_ex", [(753.0, 0.0), (753.0, 4.7), (777.0, 4.7), (777.0, 0.0)], S(q, 8, 48), "y", (LEG_X, LEG_Z))
        foot = core.prism("_ft", core.rounded([(LEG_X - 14.0, LEG_Z - 11.0, 3.0), (LEG_X + 14.0, LEG_Z - 11.0, 3.0), (LEG_X + 14.0, LEG_Z + 11.0, 3.0), (LEG_X - 14.0, LEG_Z + 11.0, 3.0)], n), 747.6, 753.6, "y")
        t = 1.7
        sec = [(24.6, -50.0), (21.4, -31.0), (18.2, -8.6), (18.2 - t, -8.6), (21.4 - t, -31.4), (24.6 - 2 * t, -50.0)]
        sheet = core.prism("_sh", sec, 781.0, 985.0, "y")
        outline = xprism("_so", core.rounded([(781.0, -56.0), (985.0, -56.0), (985.0, -8.0, 20.0), (781.0, -8.0, 20.0)], S(q, 3, 14)), 0.0, 40.0)
        sheet = core.intersect("_sh", [sheet, outline])
        knob = core.lathe("_kb", [(23.0, 0.0), (23.0, 5.0), (27.0, 5.0), (27.6, 4.2), (27.6, 0.0)], S(q, 8, 48), "x", (812.0, -44.0))
        return core.join([head, screw, neck, tube, ext, foot, sheet, knob], "_leg")
    return both_sides(leg, "legs")


HOLES_UP = [(796.0 + 15.6 * k, -17.4) for k in range(12)]
HOLES_LOW = [(827.4 + 15.6 * k, -39.6) for k in range(9)]


def legs_high(o):
    e = H.edge_break(H.mesh(o), 0.45)
    cuts = []
    for sgn in (1.0, -1.0):
        for (y, z), x in [(p, 19.5) for p in HOLES_UP] + [(p, 22.9) for p in HOLES_LOW]:
            a, b = sorted((sgn * (x - 1.35), sgn * (x + 6.0)))
            cuts.append(core.cylinder("_ho", 4.2, a, b, 32, "x", (y, z)))
        s = core.box("_ls", -0.7, 0.7, -10.0, 10.0, -1.4, 3.0)
        s.data.transform(core.Matrix.Translation((sgn * 19.8, PIVOT[0], PIVOT[1])) @ core.Matrix.Rotation(math.radians(86.0), 4, "X") @ core.Matrix.Rotation(math.radians(90.0 * sgn), 4, "Y"))
        cuts.append(s)
    return H.subtract(e, H.mesh(cuts), fillet=0.12), 0.18, []


# ============================================================================= carrying handle

FOLD = math.radians(112.0)                  # folded to the right about its pivot


def folded(y, h, side=0.0):
    """A point h above the pivot when the handle stands, `side` to the right of it, after folding."""
    return (h * math.sin(FOLD) + side * math.cos(FOLD), y, 33.0 + h * math.cos(FOLD) - side * math.sin(FOLD))


def carry_hard(q):
    n = S(q, 2, 8)
    block = xprism("carry_handle", core.rounded([(483.8, 20.0), (483.6, 31.0), (485.4, 38.4, 2.0), (502.0, 38.4, 2.0), (504.0, 33.0), (504.0, 20.0)], n), -9.0, 9.0)
    screw = core.lathe("_cs", [(-27.6, 0.0), (-27.6, 6.0), (-26.6, 7.0), (-20.0, 7.0), (-20.0, 0.0)], S(q, 12, 56), "x", (492.8, 17.2))
    path = [folded(y, h) for y, h in ((502.0, 0.0), (519.0, 0.0), (527.0, 5.4), (556.0, 5.4), (564.4, 9.4), (567.6, 18.0), (567.6, 54.0), (564.4, 60.4), (556.0, 62.6), (546.0, 62.6))]
    arm = core.sweep("_ca", path, core.circle((0.0, 0.0), 4.0, S(q, 6, 32)), up=(math.cos(FOLD), 0.0, -math.sin(FOLD)))
    return core.join([block, screw, arm], "carry_handle")


def carry_grip_hard(q):
    cx, _, cz = folded(0.0, 62.6)
    prof = [(456.6, 0.0), (456.6, 6.6), (458.4, 7.7), (548.4, 7.7), (550.2, 6.6), (550.2, 0.0)]
    return core.lathe("carry_grip", prof, S(q, 10, 64), "y", (cx, cz))


def carry_grip_high(o):
    e = H.edge_break(H.mesh(o), 0.8)
    cuts = []                                  # finger grooves on the inner side
    for k in range(4):
        p = folded(470.0 + 22.8 * k, 62.6 - 26.0)
        cuts.append(rod("_fg", tuple(np.array(p) - np.array([30.0 * math.cos(FOLD), 0, -30.0 * math.sin(FOLD)])), tuple(np.array(p) + np.array([30.0 * math.cos(FOLD), 0, -30.0 * math.sin(FOLD)])), 20.2, 64))
    return H.subtract(e, H.mesh(cuts), fillet=1.0), 0.16, []


# ============================================================================= the part table

ROOT = "MorrowM60R_LOD0"


def Part(name, node, hard, high, parent=ROOT, **kw):
    return PK.Part(name, node, hard, high, parent, **kw)


PARTS = [
    Part("receiver", ROOT, receiver_hard, receiver_high, parent=None, chamfer=0.6),
    Part("stock", "Stock", stock_hard, stock_high, chamfer=0.0, density="low"),
    Part("buttplate", "ButtPlate", plate_hard, plate_high, chamfer=0.8, density="low", angle=40.0),
    Part("shoulder_rest", "ShoulderRest", rest_hard, small_high(0.5, 0.16), chamfer=0.0, density="low"),
    Part("tunnel", "BufferHousing", tunnel_hard, tunnel_high, chamfer=0.0, density="mid"),
    Part("feed_cover", "FeedCover", cover_hard, cover_high, chamfer=0.7),
    Part("feed_plate", "FeedPlate", plate_feed_hard, small_high(0.4, 0.14), parent="FeedCover", chamfer=0.4, density="mid"),
    Part("tray", "FeedTray", tray_hard, tray_high, chamfer=0.0, density="mid"),
    Part("bolt_carrier", "Bolt", bolt_hard, small_high(0.5, 0.14), chamfer=0.0, density="low"),
    Part("charging_handle", "CockingHandle", handle_hard, small_high(0.7, 0.14), chamfer=0.0, density="low"),
    Part("magazine", "Bandoleer", bag_hard, bag_high, chamfer=0.0, density="low"),
    Part("cases", "BeltCases", cases_hard, small_high(0.15, 0.09), parent="Bandoleer", chamfer=0.0, density="mid"),
    Part("bullets", "BeltBullets", bullets_hard, None, parent="Bandoleer", chamfer=0.0, density="mid", sdf=False),
    Part("links", "BeltLinks", links_hard, small_high(0.2, 0.09), parent="Bandoleer", chamfer=0.0, density="mid"),
    Part("grip", "PistolGrip", grip_hard, grip_high, chamfer=0.0, density="low"),
    Part("housing", "TriggerHousing", housing_hard, housing_high, chamfer=0.6, density="low"),
    Part("trigger", "Trigger", trigger_hard, small_high(1.0), chamfer=0.6, density="low"),
    Part("rear_sight", "RearSight", rear_sight_hard, small_high(0.5, 0.12), chamfer=0.4),
    Part("leaf", "SightLeaf", leaf_hard, leaf_high, chamfer=0.3),
    Part("slide", "SightSlide", slide_hard, slide_high, chamfer=0.3),
    Part("forearm", "Forearm", forearm_hard, forearm_high, chamfer=0.0, density="mid"),
    Part("liner", "ForearmLiner", liner_hard, liner_high, chamfer=0.0, density="mid"),
    Part("shield", "BarrelShield", shield_hard, shield_high, chamfer=0.0),
    Part("swivel", "SlingSwivel", swivel_hard, swivel_high, chamfer=0.0, density="low"),
    Part("barrel", "Barrel", barrel_hard, barrel_high, chamfer=0.0, density="mid"),
    Part("gas", "GasCylinder", gas_hard, gas_high, chamfer=0.0, density="low"),
    Part("flash_hider", "FlashHider", hider_hard, hider_high, chamfer=0.0, density="mid"),
    Part("front_sight", "FrontSight", front_sight_hard, small_high(0.35, 0.09), chamfer=0.3, density="mid"),
    Part("yoke", "BipodYoke", yoke_hard, yoke_high, chamfer=0.0, density="mid"),
    Part("legs", "BipodLegs", legs_hard, legs_high, chamfer=0.0, density="low"),
    Part("carry_handle", "CarryHandle", carry_hard, small_high(0.7, 0.16), chamfer=0.0, density="mid"),
    Part("carry_grip", "CarryGrip", carry_grip_hard, carry_grip_high, parent="CarryHandle", chamfer=0.0, density="mid"),
]
BY_NAME = {p.name: p for p in PARTS}

# Moving parts (rig.json "parts"): pivot and axis in the pack frame (X, Y, Z mm) / pack axes; partbuild.py
# turns them into Unity model space. travel in mm (slide) or degrees (rotate).
RIG = {
    "bolt_carrier": {"move": "slide", "pivot": (250.0, 0.0, 0.0), "axis": (1, 0, 0), "travel": BOLT_TRAVEL,
                     "note": "fires from the open bolt: at rest it is held back, a shot runs it forward and back, the last one leaves it forward"},
    "feed_cover": {"move": "rotate", "pivot": (HINGE[0], 0.0, HINGE[1]), "axis": (0, 1, 0), "travel": 78.0,
                   "note": "+78 deg about +Y (pack right) lifts the cover's rear end; open while the belt is changed"},
    "trigger": {"move": "rotate", "pivot": (TRIGGER_PIVOT[0], 0.0, TRIGGER_PIVOT[1]), "axis": (0, 1, 0), "travel": 9.0,
                "note": "+9 deg about +Y (pack right) swings the blade rearward"},
    "magazine": {"move": "slide", "pivot": (365.0, -92.0, -30.0), "axis": (0, -1, 0), "travel": 125.0,
                 "note": "the bandoleer off its hanger, straight out to the left with the belt, over the tray's lip"},
}

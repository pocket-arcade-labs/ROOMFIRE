"""
Bastion12 v2 (the 590A1-pattern pump shotgun): every part as one hard solid at a segment level q, from
which the low poly (q = 1) and the high poly (q = 3) both come (partkit.py, partbuild.py).

Frame: the part kit's, millimetres, x right, y forward (pack X, 0 at the butt), z up from the bore.
Measures: docs/art/reference/Bastion12/dimensions.json and the public-domain PEO photo it was measured
on (left side, 3.667 px/mm at full size); every (X, Z) below was read off that photo at full size with
the pack's registration. The photo shows no top and no right side: widths come from the pack's width
table, the ejection port, the bolt and the ghost-ring sights from the game configuration
(tools/art/weapons/Bastion12.json). The heat shield's holes are three rows of 18: the side row is seen,
the top row shows as a 16.9 mm ripple in the shield's top edge.
"""
import math

import numpy as np

import hp_sdf as H
import partkit as PK
from kit import core, fasteners
from partkit import R, S, both_sides, curve, mirror_x, rod, small_high, xprism, yloft

# ----------------------------------------------------------------------------- measures (pack frame, mm)
RX0, RX1 = 313.6, 515.0        # receiver rear (at its top) and front
RW = 17.5                      # receiver half width
REC_BOTTOM = -35.6             # bottom of the receiver's sides; the magazine housing and the guard hang below
TUBE_Z = -29.5                 # magazine tube axis
BARREL_R = 12.25
BORE_R = 9.25
MUZZLE = 1041.0
PORT = (424.0, 496.0, -9.2, 6.8)            # ejection port, right side only
LOAD = (421.0, 494.5)                       # loading port, underside
SHIELD = (517.0, 873.5)
SHIELD_R = 15.0
HOLES = [830.6 - 16.79 * k for k in range(18)]
REAR_SIGHT_X, FRONT_SIGHT_X, SIGHT_Z = 392.0, 1012.0, 29.7
TRIGGER_PIVOT = (366.0, -38.0)
FOREND = (616.0, 826.2)
RIB0, RIB_PITCH, RIBS = 667.3, 6.6, 17      # first crest, pitch, count
FOREND_TRAVEL = 96.0
BOLT_TRAVEL = 78.0             # the forend's stroke is longer: the bolt's last part runs behind the port's edge

REC_TOP = curve([(300.0, -7.6), (313.6, -3.0), (325.0, 1.0), (335.0, 4.4), (345.0, 7.2), (357.0, 9.8), (370.0, 11.8),
                 (385.0, 13.3), (402.0, 14.2), (420.0, 14.5), (516.0, 14.5)])
STOCK_TOP = curve([(-6.0, -46.0), (12.0, -42.6), (35.0, -39.6), (100.0, -34.2), (170.0, -29.2), (215.0, -26.1), (231.0, -25.2),
                   (237.0, -25.4), (241.5, -27.0), (246.0, -29.3), (251.0, -30.3), (257.0, -29.9), (264.0, -27.8),
                   (275.0, -22.6), (290.0, -14.1), (304.0, -6.9), (313.6, -3.1), (324.0, 0.6)])
STOCK_BOT = curve([(-6.0, -171.0), (16.0, -164.6), (30.0, -159.8), (80.0, -139.1), (150.0, -112.6), (195.0, -95.8),
                   (209.0, -89.8), (215.0, -88.4), (220.0, -90.0), (228.0, -95.4), (240.0, -100.2), (252.0, -102.9),
                   (259.0, -103.4), (262.0, -102.4), (264.5, -97.5), (267.0, -91.0), (270.0, -84.6), (277.0, -73.6),
                   (287.0, -62.6), (298.0, -55.0), (310.0, -50.6), (324.0, -47.6)])
STOCK_W = curve([(-6.0, 21.8), (30.0, 21.6), (100.0, 20.4), (160.0, 19.2), (205.0, 18.2), (225.0, 17.4), (245.0, 17.0),
                 (262.0, 16.7), (277.0, 16.2), (290.0, 16.3), (304.0, 17.0), (314.0, 17.5), (324.0, 17.5)])
STOCK_N_TOP = curve([(-6.0, 2.7), (180.0, 2.6), (232.0, 2.3), (260.0, 2.2), (300.0, 2.4), (324.0, 2.7)])
STOCK_N_BOT = curve([(-6.0, 2.7), (180.0, 2.4), (212.0, 2.3), (222.0, 3.0), (232.0, 4.6), (250.0, 4.6), (259.0, 3.4),
                     (264.0, 2.3), (275.0, 2.1), (300.0, 2.4), (324.0, 3.0)])
# the seam between the rubber pad and the stock, top to bottom
PAD_LINE = [(37.5, -30.0), (35.6, -39.5), (30.0, -60.0), (25.4, -90.0), (23.6, -115.0), (24.8, -148.0), (28.0, -160.0),
            (32.0, -174.0)]
# the pad's own outline behind the seam (the butt's rear face and its rounded heel and toe)
PAD_BACK = [(37.5, -20.0), (12.6, -20.0), (12.6, -42.7, 5.0), (8.6, -45.5, 5.0), (6.2, -80.0), (1.8, -128.0), (0.0, -150.0),
            (0.6, -167.8, 12.0), (14.0, -167.4), (32.0, -174.0)]


def superellipse(w, zt, zb, nt, nb, n):
    """Section of the stock and the forend: half width w, from zb to zt, exponents of the upper and
    the lower half; n points, counter-clockwise from the right."""
    zc, h = (zt + zb) / 2.0, (zt - zb) / 2.0
    out = []
    for k in range(n):
        a = 2 * math.pi * k / n
        c, s = math.cos(a), math.sin(a)
        e = 2.0 / (nt if s >= 0 else nb)
        out.append((w * math.copysign(abs(c) ** e, c), zc + h * math.copysign(abs(s) ** e, s)))
    return out


def stations(q, lows, step, dense=()):
    """The low's section positions, or the high's: every `step` mm, and 0.5 mm apart inside `dense`."""
    if q <= 1:
        return lows
    out = set(np.arange(lows[0], lows[-1] + 1e-6, step).round(3).tolist()) | {lows[0], lows[-1]}
    for a, b in dense:
        out |= set(np.arange(a, b + 1e-6, 0.5).round(3).tolist())
    return sorted(out)


# ============================================================================= receiver


def rec_section(top, q):
    """Receiver cross-section: flat sides, a broad shoulder into a nearly flat top, the lower edges
    leaning in to the bottom."""
    n = S(q, 4, 14)
    rx, rz = 9.5, 8.6
    arc = [(RW - rx + rx * math.cos(a), top - rz + rz * math.sin(a)) for a in np.linspace(0.0, math.pi / 2, n + 1)]
    return [(-15.7, REC_BOTTOM), (15.7, REC_BOTTOM), (RW, -31.0)] + arc + [(-x, z) for x, z in arc[::-1]] + [(-RW, -31.0)]


def receiver_hard(q):
    xs = stations(q, [300.0, 316.0, 328.0, 340.0, 353.0, 367.0, 384.0, 404.0, RX1], 2.0)
    o = yloft("receiver", [(x, rec_section(REC_TOP(x), q)) for x in xs])
    # the magazine housing at the front of the underside, its rear edge raked down from the loading port
    lobe = core.cylinder("_lobe", 16.3, 480.0, RX1, S(q, 28, 112), "y", (0.0, TUBE_Z))
    rake = xprism("_rake", [(470.0, -30.0), (489.0, -30.0), (489.0, -35.8), (492.6, -38.2), (497.0, -48.0), (470.0, -48.0)], -30.0, 30.0)
    core.boolean(lobe, [rake])
    core.boolean(o, [lobe], "UNION")
    rear = xprism("_rear", [(280.0, 40.0), (307.2, 40.0), (322.9, -65.0), (280.0, -65.0)], -30.0, 30.0)
    cuts = [rear,
            core.box("_load", -13.8, 13.8, LOAD[0], LOAD[1], -60.0, 6.5),
            core.box("_boltway", -13.5, 13.5, 392.0, 505.0, -16.0, 6.5),
            xprism("_port", core.rrect(PORT[0], PORT[1], PORT[2], PORT[3], 3.0, S(q, 3, 10)), 10.0, 30.0)]
    core.boolean(o, cuts)
    return o


def ring_groove(name, side, at, r, w=0.5, depth=0.45, segs=64):
    """The seam round a flush pin on a side face (bake only)."""
    x = side * RW
    lo, hi = sorted((x - side * depth, x + side * 1.0))
    return core.lathe(name, [(lo, r - w / 2), (hi, r - w / 2), (hi, r + w / 2), (lo, r + w / 2)], segs, "x", at)


def receiver_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.6), 0.5)
    cuts = []
    for side in (1.0, -1.0):
        cuts += [ring_groove("_pin1", side, (357.5, -4.3), 3.1), ring_groove("_pin2", side, (344.0, -21.0), 2.35),
                 core.cylinder("_pin2h", 0.95, *sorted((side * (RW - 0.9), side * (RW + 1.0))), 32, "x", (344.0, -21.0))]
    # the ejector screw, left side only: a counterbore with a slotted head in it
    cuts += [core.lathe("_ej", [(-RW - 1.0, 0.0), (-RW - 1.0, 2.1), (-RW + 0.6, 2.1), (-RW + 0.55, 0.0)], 40, "x", (460.5, 1.5)),
             core.box("_ejs", -RW, -RW + 0.95, 458.4, 462.6, 1.25, 1.75)]
    # filler screws in the drilled and tapped sight holes ahead of the rear sight
    for x in (430.0, 452.0):
        cuts += [core.lathe("_fill", [(14.05, 2.1), (16.0, 2.1), (16.0, 2.6), (14.05, 2.6)], 48, "z", (0.0, x)),
                 core.box("_fills", -1.9, 1.9, x - 0.4, x + 0.4, 13.8, 16.0)]
    # the red dot the button uncovers when it is pushed forward to fire
    z = REC_TOP(321.0)
    cuts.append(rod("_red", (0.0, 321.0 - 0.32 * 0.4, z - 0.4), (0.0, 321.0 + 0.32 * 3.0, z + 3.0), 1.7, 40))
    # the safety's slot: a seam round the button
    seat = core.prism("_sseat", core.rrect(-6.75, 6.75, 324.6, 349.4, 2.9, 10), -20.0, 20.0, "z")
    inner = core.prism("_sseati", core.rrect(-6.25, 6.25, 325.1, 348.9, 2.4, 10), -21.0, 21.0, "z")
    core.boolean(seat, [inner])
    e = H.subtract(e, H.subtract(H.mesh([seat]), H.offset(H.mesh(core.duplicate(o, "_rec_in")), -0.6)), fillet=0.1)
    return H.subtract(e, H.mesh(cuts), fillet=0.1), 0.2, []


# ============================================================================= trigger housing and guard


def housing_hard(q):
    n = S(q, 5, 12)
    outer = core.rounded([(318.2, -34.0), (416.8, -34.0), (418.6, -37.4), (424.6, -46.6, 1.6), (412.6, -47.4, 6.0), (403.6, -53.0, 8.0),
                          (397.8, -62.0, 8.0), (392.0, -69.4, 8.0), (380.0, -72.6, 12.0), (361.0, -73.9, 14.0), (351.2, -71.6, 8.0),
                          (346.3, -64.4, 8.0), (345.4, -57.6, 8.0), (345.8, -51.6, 5.0), (342.6, -47.1, 3.0), (320.2, -47.1)], n)
    hole = core.rounded([(353.4, -47.2, 1.6), (390.4, -47.2, 3.0), (395.2, -52.6, 4.0), (394.4, -59.0, 5.0), (390.2, -64.8, 6.0),
                         (381.6, -66.9, 8.0), (360.4, -68.5, 14.0), (352.6, -67.0, 5.0), (349.1, -61.8, 6.0), (349.4, -54.6, 6.0)], n)
    side = PK.side_solid("housing", [outer, hole], -14.0, 14.0)
    body = core.box("_hbox", -12.4, 12.4, 310.0, 430.0, -46.9, -30.0)
    flare = core.loft("_hflare", [(z, [(-w, 330.0), (w, 330.0), (w, 430.0), (-w, 430.0)]) for z, w in
                                  ((-80.0, 5.9), (-60.0, 6.2), (-54.0, 6.6), (-50.0, 8.2), (-46.0, 11.4))])
    core.intersect("housing", [side, core.union("_hzones", [body, flare])])
    slot = core.box("_tslot", -4.3, 4.3, 350.6, 371.0, -60.0, -40.0)
    mask = xprism("_tmask", [(340.0, -47.6), (380.0, -47.6), (380.0, -30.0), (340.0, -30.0)], -10.0, 10.0)
    core.boolean(side, [core.intersect("_tslot", [slot, mask])])
    return side


def housing_high(o):
    return H.edge_break(H.fill_concave(H.mesh(o), 1.0), 0.8), 0.2, []


def trigger_hard(q):
    n = S(q, 4, 12)
    pts = [(353.6, -40.4), (366.4, -40.4), (366.2, -43.6, 2.0), (360.9, -46.6, 5.0), (357.6, -52.0, 8.0), (357.1, -57.4, 8.0),
           (358.8, -62.8, 8.0), (362.0, -66.9, 0.6), (360.4, -68.0, 0.8), (355.8, -63.6, 8.0), (353.0, -57.8, 8.0), (352.5, -51.6, 8.0)]
    return xprism("trigger", core.rounded([(p[0], p[1], R(q, p[2]) if len(p) > 2 else 0.0) for p in pts], n), -3.7, 3.7)


def release_hard(q):
    """The action release behind the guard, left side: the end of the lever the thumb or finger pushes."""
    return xprism("release", core.rounded([(334.6, -38.0, R(q, 0.8)), (343.6, -38.0, R(q, 0.8)), (343.6, -42.0, 1.6), (339.6, -43.8, 1.6),
                                           (334.6, -42.2, R(q, 1.0))][::-1], S(q, 3, 8)), -15.4, -11.8)


def safety_hard(q):
    """The tang safety: a ribbed button that follows the receiver's top line."""
    xs = [326.2, 328.6, 333.0, 338.0, 343.0, 346.6, 348.6]
    up = [(x, REC_TOP(x) + d) for x, d in zip(xs, (0.3, 1.6, 2.0, 1.9, 1.6, 1.2, 0.3))]
    side = xprism("safety", up[::-1] + [(326.2, REC_TOP(326.2) - 2.0), (348.6, REC_TOP(348.6) - 2.0)], -8.0, 8.0)
    plan = core.prism("_splan", core.rrect(-6.2, 6.2, 325.2, 348.8, 2.4, S(q, 3, 10)), -20.0, 30.0, "z")
    return core.intersect("safety", [side, plan])


def safety_high(o):
    e = H.edge_break(H.mesh(o), 0.45)
    cuts = [rod("_sr%d" % k, (-9.0, x, REC_TOP(x) + d), (9.0, x, REC_TOP(x) + d), 0.62, 16)
            for k, (x, d) in enumerate(((331.0, 2.15), (333.8, 2.2), (336.6, 2.15), (339.4, 2.05), (342.2, 1.85), (345.0, 1.6)))]
    return H.subtract(e, H.mesh(cuts), fillet=0.1), 0.08, []


# ============================================================================= bolt, elevator


def bolt_hard(q):
    o = core.prism("bolt", core.rounded([(-12.0, -8.4), (13.0, -8.4, 1.6), (13.0, 2.2, 4.0), (9.0, 6.0, 2.0), (-12.0, 6.0)], S(q, 3, 10)),
                   425.0, 495.0, "y")
    claw = xprism("_claw", core.rounded([(452.0, -4.4), (494.2, -4.4, R(q, 0.8)), (494.2, -0.4, R(q, 0.8)), (456.0, -0.4, 1.6)], S(q, 2, 6)), 10.0, 13.7)
    core.boolean(o, [claw], "UNION")
    return o


def bolt_high(o):
    """The extractor's cut round the claw, its pin and a gas flute behind it."""
    e = H.edge_break(H.mesh(o), 0.35)
    ring = xprism("_seat", core.rounded([(451.2, -5.2), (497.0, -5.2), (497.0, 0.4), (455.2, 0.4, 2.0)], 6), 12.45, 14.0)
    keep = xprism("_keep", core.rounded([(452.0, -4.4), (498.0, -4.4), (498.0, -0.4), (456.0, -0.4, 1.6)], 6), 10.0, 15.0)
    core.boolean(ring, [keep])
    flute = xprism("_flute", core.rrect(430.0, 446.0, -5.0, 0.6, 1.8, 8), 12.35, 14.0)
    pin = core.lathe("_epin", [(13.35, 0.0), (15.0, 0.0), (15.0, 1.1), (13.35, 1.1)], 32, "x", (468.0, -2.4))
    return H.subtract(e, H.mesh([ring, flute, pin]), fillet=0.12), 0.12, []


def elevator_hard(q):
    """The shell elevator, closing the loading port from below: a trough whose walls drop towards the
    front, as the photo shows it through the port."""
    o = xprism("elevator", core.rounded([(423.6, -36.8), (440.0, -37.0), (494.0, -41.2), (494.4, -46.2, 1.0), (425.2, -46.2, 1.0)], S(q, 2, 6)), -12.6, 12.6)
    core.boolean(o, [core.cylinder("_cup", 11.0, 445.0, 520.0, S(q, 20, 72), "y", (0.0, -33.6)),
                     core.prism("_fork", core.rrect(-4.6, 4.6, 480.0, 512.0, 4.0, S(q, 3, 10)), -60.0, -20.0, "z")])
    return o


# ============================================================================= barrel, shield


def barrel_hard(q):
    c = 0.7
    prof = [(498.0, 10.3), (498.0, 12.9), (527.6, 12.9), (528.2, BARREL_R), (MUZZLE - c, BARREL_R), (MUZZLE, BARREL_R - c), (MUZZLE, BORE_R + 0.5),
            (MUZZLE - 0.5, BORE_R), (MUZZLE - 90.0, BORE_R), (MUZZLE - 91.0, 0.0), (512.0, 0.0), (511.0, 10.3)]
    return core.lathe("barrel", prof, S(q, 30, 144), "y")


def barrel_high(o):
    return H.edge_break(H.mesh(o), 0.3), 0.2, []


def shield_hard(q):
    """The perforated heat shield: a bent sheet over the barrel, its lower corners rounded, and the
    bracket at its front whose two plates hang down to the clamp."""
    n = S(q, 14, 72)
    a0 = math.asin(2.8 / SHIELD_R)
    ri = SHIELD_R - 1.3
    b0 = math.asin(2.8 / ri)
    out = [(SHIELD_R * math.cos(a), SHIELD_R * math.sin(a)) for a in np.linspace(a0, math.pi - a0, n + 1)]
    inn = [(ri * math.cos(a), ri * math.sin(a)) for a in np.linspace(math.pi - b0, b0, n + 1)]
    o = core.prism("shield", out + inn, SHIELD[0], SHIELD[1], "y")
    core.intersect("shield", [o, xprism("_scorner", core.rounded([(SHIELD[0], 40.0), (SHIELD[0], 2.8, 4.0), (SHIELD[1], 2.8, 4.0), (SHIELD[1], 40.0)],
                                                                 S(q, 3, 10)), -30.0, 30.0)])
    segs = S(q, 10, 48)
    cuts = []
    for x in HOLES:
        for a in (math.radians(38.0), math.radians(90.0), math.radians(142.0)):
            d = (math.cos(a), math.sin(a))
            cuts.append(rod("_vent", (d[0] * 12.6, x, d[1] * 12.6), (d[0] * 17.0, x, d[1] * 17.0), 3.15, segs))
    core.boolean(o, [core.join(cuts, "_vents")])
    return o


def shield_high(o):
    e = H.edge_break(H.mesh(o), 0.3)
    welds = []                      # the spot welds of the clamp and of the rear stop, just felt under the finish
    for side in (1.0, -1.0):
        for x in (523.6, 852.4, 867.0):
            a = math.radians(38.0)
            c = (side * math.cos(a), math.sin(a))
            o2 = core.lathe("_weld", [(14.8, 1.45), (16.0, 1.45), (16.0, 2.05), (14.8, 2.05)], 40, "z")
            core.place(o2, (0.0, x, 0.0), (c[0], 0.0, c[1]))
            welds.append(o2)
    return H.subtract(e, H.mesh(welds), fillet=0.1), 0.17, []


def clamp_hard(q):
    n = S(q, 3, 10)

    def plate():
        up = xprism("_cplate", [(846.8, 4.4), (846.8, -4.6), (873.6, -4.6), (873.6, 4.4)], 13.0, 14.0)
        low = xprism("_cplate2", core.rounded([(846.8, -3.4), (846.8, -14.6, 2.6), (873.6, -14.6, 2.6), (873.6, -3.4)], n), 13.0, 14.8)
        return core.union("_cplate", [up, low])
    o = both_sides(plate, "clamp")
    # the block between the plates and the flat spring under the barrel
    block = core.box("_cblock", -13.4, 13.4, 848.0, 871.6, -14.2, -12.9)
    spring = xprism("_cspring", [(838.6, -16.2), (838.6, -14.6), (846.6, -10.6), (873.0, -10.4), (880.4, -12.6), (890.0, -12.8), (890.0, -14.8),
                                 (879.6, -14.6), (872.4, -12.6), (847.4, -12.8)], -6.0, 6.0)
    return core.join([o, block, spring], "clamp")


def screws_hard(q):
    objs = []
    for side in (1.0, -1.0):
        for x in (852.0, 866.9):
            s = fasteners.screw(head_d=5.7, head_h=2.4, drive="hex", head="socket", drive_size=2.4, shank_len=1.0, seat=0.0, edge=R(q, 0.3),
                                segs=S(q, 9, 64), name="screw")
            core.place(s, (side * 14.8, x, -9.7), (side, 0.0, 0.0), (0.0, 1.0, 0.0))
            objs.append(s)
    return core.join(objs, "screws")


# ============================================================================= magazine tube, rings, cap


def tube_hard(q):
    return core.cylinder("tube", 12.7, 496.0, 1012.0, S(q, 26, 128), "y", (0.0, TUBE_Z))


def ring_section(r, half, top, q):
    """A barrel lug: a ring round the magazine tube whose sides run straight up to the barrel."""
    n = S(q, 9, 40)
    arc = [(r * math.cos(a), TUBE_Z + r * math.sin(a)) for a in np.linspace(math.pi, 2 * math.pi, 2 * n + 1)]
    return arc + [(half + 0.4, -14.0), (half, top), (-half, top), (-half - 0.4, -14.0)]


def lugs_hard(q):
    rear = core.prism("lugs", ring_section(14.0, 12.6, -5.4, q), 888.6, 912.6, "y")
    lug = xprism("_blug", core.rounded([(888.9, -40.0), (889.4, -44.2), (896.4, -57.0, R(q, 0.8)), (900.3, -57.0), (900.3, -53.0), (910.6, -53.4, R(q, 0.8)),
                                        (912.2, -50.6), (912.2, -40.0)], S(q, 2, 6)), -5.0, 5.0)
    rear = core.union("lugs", [rear, lug])
    core.boolean(rear, [core.box("_bn1", 4.0, 8.0, 906.7, 909.7, -49.0, -46.0), core.box("_bn2", -8.0, -4.0, 906.7, 909.7, -49.0, -46.0)])
    front = core.prism("_front", ring_section(16.1, 12.7, -3.5, q), 992.0, 1010.9, "y")
    return core.join([rear, front], "lugs")


CAP = [(1010.9, 0.0), (1010.9, 15.6), (1012.4, 16.3), (1026.4, 16.3), (1027.6, 15.6), (1031.4, 12.5), (1037.2, 12.0), (1040.0, 9.8),
       (1041.0, 7.2), (1041.0, 3.4), (1042.5, 3.4), (1042.5, 4.4), (1043.1, 4.7), (1049.7, 4.7), (1051.4, 3.2), (1051.4, 0.0)]


def cap_hard(q):
    o = core.lathe("cap", CAP, S(q, 24, 144), "y", (0.0, TUBE_Z))
    core.boolean(o, [core.cylinder("_swivel", 1.8, -8.0, 8.0, S(q, 10, 40), "x", (1047.4, TUBE_Z))])
    return o


def cap_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.4), 0.3)
    cuts = []
    n = 64
    for k in range(n):                    # the straight knurl
        a = 2 * math.pi * k / n
        c, s = math.cos(a), math.sin(a)
        cuts.append(rod("_kn", (16.55 * c, 1013.8, TUBE_Z + 16.55 * s), (16.55 * c, 1023.8, TUBE_Z + 16.55 * s), 0.62, 10))
    for k in range(40):                   # the detent teeth against the front ring
        a = 2 * math.pi * k / 40
        c, s = math.cos(a), math.sin(a)
        cuts.append(rod("_dt", (14.6 * c, 1011.0, TUBE_Z + 14.6 * s), (17.4 * c, 1011.0, TUBE_Z + 17.4 * s), 0.6, 8))
    return H.subtract(e, H.mesh(cuts), fillet=0.06), 0.11, []


# ============================================================================= forend and action bars


FT = curve([(616.0, -13.6), (617.4, -11.4), (620.0, -9.8), (624.0, -9.4), (648.0, -9.4), (651.0, -7.5), (660.0, -7.2), (776.0, -6.4),
            (802.0, -6.9), (816.0, -8.2), (822.0, -9.6), (825.0, -11.0), (826.2, -13.4)])
FB = curve([(616.0, -43.0), (617.4, -46.4), (620.0, -50.0), (624.0, -53.0), (629.0, -54.2), (648.0, -54.4), (776.0, -54.4), (802.0, -53.8),
            (816.0, -52.8), (822.0, -51.8), (825.0, -50.4), (826.2, -48.0)])
FW = curve([(616.0, 19.4), (617.4, 21.4), (620.0, 22.8), (624.0, 23.5), (776.0, 23.8), (802.0, 23.5), (816.0, 22.7), (822.0, 21.8),
            (825.0, 20.6), (826.2, 18.8)])
RIB_DEPTH = 3.2


def rib_cut(x):
    """Depth under the crest line at x: rounded crests, sharp valleys."""
    if not RIB0 - RIB_PITCH / 2 <= x <= RIB0 + RIB_PITCH * (RIBS - 0.5):
        return 0.0
    t = (x - RIB0) / RIB_PITCH
    return RIB_DEPTH * (1.0 - abs(math.cos(math.pi * t)))


def forend_section(x, q, sink=0.0):
    return superellipse(FW(x) - sink, FT(x) - sink, FB(x) + sink, 2.6, 2.25, S(q, 18, 120))


def forend_hard(q):
    v0 = RIB0 - RIB_PITCH / 2
    if q <= 1:
        sec = [(616.0, 0.0), (618.0, 0.0), (622.0, 0.0), (647.5, 0.0), (651.5, 0.0), (v0 - 1.3, 0.0)]
        for k in range(RIBS):
            c = RIB0 + k * RIB_PITCH
            sec += [(c - RIB_PITCH / 2, RIB_DEPTH - 0.3), (c - 1.0, 0.15), (c + 1.0, 0.15)]
        end = RIB0 + (RIBS - 0.5) * RIB_PITCH
        sec += [(end, RIB_DEPTH - 0.3), (end + 1.3, 0.0), (802.0, 0.0), (816.0, 0.0), (823.0, 0.0), (826.2, 0.0)]
    else:
        xs = sorted(set(np.arange(616.0, 826.2, 0.3).round(3).tolist()) | {826.2})
        lead = 1.3
        sec = []
        for x in xs:
            d = rib_cut(x)
            if v0 - lead < x < v0:
                d = RIB_DEPTH * (x - (v0 - lead)) / lead
            end = RIB0 + (RIBS - 0.5) * RIB_PITCH
            if end < x < end + lead:
                d = RIB_DEPTH * (1.0 - (x - end) / lead)
            sec.append((x, d))
    o = yloft("forend", [(x, forend_section(x, q, d)) for x, d in sec])
    # the channel the barrel lies in, open at the top
    core.boolean(o, [core.cylinder("_chan", 13.7, 600.0, 840.0, S(q, 24, 112), "y")])
    return o


def forend_high(o):
    return H.edge_break(H.fill_concave(H.mesh(o), 0.55), 0.5), 0.22, []


def bars_hard(q):
    """Both action bars, the steel tube nut they are brazed to showing ahead of the forend."""
    def bar():
        return core.box("_bar", 11.7, 14.5, 500.0, 636.0, -17.6, -10.2)
    o = both_sides(bar, "bars")
    nut = core.lathe("_nut", [(822.0, 0.0), (822.0, 18.4), (827.4, 18.4), (828.0, 17.8), (830.8, 17.4), (831.6, 16.6), (831.6, 0.0)], S(q, 24, 112), "y",
                     (0.0, -30.4))
    core.boolean(nut, [core.cylinder("_nchan", 13.7, 800.0, 850.0, S(q, 24, 112), "y")])
    return core.join([o, nut], "bars")


# ============================================================================= stock, pad, stud


STOCK_LOW = [16.0, 40.0, 72.0, 112.0, 156.0, 192.0, 207.0, 215.0, 221.0, 228.0, 234.0, 240.0, 247.0, 254.0, 259.5, 262.0, 264.5, 267.5, 271.5,
             277.0, 285.0, 295.0, 306.0, 324.0]


def butt_loft(name, q, lows):
    xs = stations(q, lows, 2.0, ((225.0, 252.0), (256.0, 274.0)) if lows[-1] > 200 else ())
    return yloft(name, [(x, superellipse(STOCK_W(x), STOCK_TOP(x), STOCK_BOT(x), STOCK_N_TOP(x), STOCK_N_BOT(x), S(q, 18, 112))) for x in xs])


def stock_hard(q):
    o = butt_loft("stock", q, STOCK_LOW)
    back = xprism("_padside", [(-20.0, 0.0)] + [(x + 0.25, z) for x, z in PAD_LINE] + [(-20.0, -190.0)], -40.0, 40.0)
    front = xprism("_recside", [(340.0, 40.0), (306.9, 40.0), (322.6, -65.0), (340.0, -65.0)], -40.0, 40.0)
    core.boolean(o, [back, front])
    return o


GRIP_PANEL = [(309.6, -9.5, 3.0), (307.6, -31.0, 5.0), (297.0, -39.6, 14.0), (283.0, -51.2, 14.0), (269.0, -66.0, 14.0), (259.4, -80.6, 6.0),
              (253.6, -87.0, 5.0), (234.0, -84.0, 10.0), (214.6, -81.6, 6.0), (212.0, -75.6, 6.0), (221.0, -61.0, 14.0), (234.0, -47.6, 14.0),
              (251.0, -36.6, 14.0), (268.0, -29.4, 14.0), (290.0, -17.6, 14.0)]


def stock_high(o):
    e = H.edge_break(H.mesh(o), 0.8)
    # the grip panel's border, a moulded groove on both sides, and the grip cap's line under it
    line = core.rounded(GRIP_PANEL, 14)
    band = xprism("_panel", line, -40.0, 40.0)
    core.boolean(band, [xprism("_panel_in", core.offset_poly(line, -1.5), -50.0, 50.0), core.box("_mid", -5.0, 5.0, 180.0, 330.0, -120.0, 20.0)])
    cap = xprism("_capline", [(214.0, -89.2), (263.4, -100.4), (263.4, -101.9), (214.0, -90.7)], -40.0, 40.0)
    shell = H.subtract(H.mesh([band, cap]), H.offset(H.mesh(core.duplicate(o, "_stock_in")), -0.7))
    return H.subtract(e, shell, fillet=0.45), 0.3, []


def pad_hard(q):
    o = butt_loft("pad", q, [-6.0, 6.0, 20.0, 44.0])
    ring = core.rounded(PAD_BACK, S(q, 4, 12)) + PAD_LINE[::-1][1:]
    return core.intersect("pad", [o, xprism("_padring", ring, -40.0, 40.0)])


def pad_high(o):
    e = H.edge_break(H.mesh(o), 1.4)
    # the butt face's moulded grooves
    cuts = []
    for k in range(17):
        z = -52.0 - 6.6 * k
        x = float(np.interp(-z, [42.7, 80.0, 128.0, 150.0, 167.0], [9.4, 6.2, 1.8, 0.0, 0.8]))
        cuts.append(rod("_pg", (-30.0, x - 0.5, z), (30.0, x - 0.5, z), 1.0, 14))
    return H.subtract(e, H.mesh(cuts), fillet=0.3), 0.3, []


def stud_hard(q):
    o = core.cylinder("stud", 4.7, -4.6, 4.6, S(q, 14, 56), "x", (80.4, -141.4))
    neck = core.cylinder("_neck", 3.4, 0.0, 9.0, S(q, 12, 40), "z")
    core.place(neck, (0.0, 80.2, -142.0), (0.0, -0.36, 0.93))
    core.boolean(o, [neck], "UNION")
    core.boolean(o, [core.cylinder("_hole", 2.0, -8.0, 8.0, S(q, 10, 40), "x", (80.6, -142.2))])
    return o


# ============================================================================= sights


def rear_sight_hard(q):
    n = S(q, 3, 10)
    base = xprism("rear_sight", core.rounded([(370.4, 11.0), (370.4, 17.4, R(q, 1.0)), (374.0, 19.4, R(q, 1.0)), (410.0, 19.4, R(q, 1.0)), (413.8, 17.6, R(q, 1.0)),
                                              (413.8, 13.0)], n), -7.6, 7.6)

    def ear():
        return xprism("_ear", core.rounded([(378.8, 16.0), (383.4, 37.4, 1.8), (400.6, 37.4, 1.8), (406.6, 16.0)], n),
                      7.0, 9.5)
    ears = both_sides(ear, "_ears")
    o = core.union("rear_sight", [base, ears])
    return o


def rear_sight_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.5), 0.35)
    # two hold-down screws in the base, and the windage scale's ticks on its rear slope
    cuts = []
    for x in (376.6, 407.6):
        cuts += [core.lathe("_bs", [(18.7, 0.0), (21.0, 0.0), (21.0, 2.6), (18.7, 2.6)], 48, "z", (0.0, x)),
                 core.box("_bss", -2.2, 2.2, x - 0.45, x + 0.45, 17.8, 21.0)]
    return H.subtract(e, H.mesh(cuts), fillet=0.1), 0.1, []


def aperture_hard(q):
    """The ghost ring on its post, with the windage screw through the right ear."""
    ring = core.lathe("aperture", [(390.7, 3.2), (390.7, 5.5), (393.3, 5.5), (393.3, 3.2)], S(q, 24, 96), "y", (0.0, SIGHT_Z))
    post = core.prism("_post", [(-3.0, 18.6), (3.0, 18.6), (2.2, 25.4), (-2.2, 25.4)], 390.2, 393.8, "y")
    o = core.union("aperture", [ring, post])
    slide = core.box("_carrier", -6.9, 6.9, 387.6, 396.4, 18.6, 21.6)
    knob = core.lathe("_wind", [(9.3, 0.0), (9.3, 3.1), (11.4, 3.1), (11.8, 2.7), (11.8, 0.0)], S(q, 14, 56), "x", (392.0, 23.4))
    core.boolean(knob, [core.box("_wslot", 11.2, 13.0, 388.0, 396.0, 23.0, 23.8)])
    return core.join([o, slide, knob], "aperture")


def front_sight_hard(q):
    n = S(q, 3, 10)
    ramp = xprism("front_sight", core.rounded([(996.8, 9.0), (996.8, 13.8, R(q, 0.8)), (1003.0, 17.6, R(q, 1.0)), (1022.7, 17.6), (1026.0, 13.4, R(q, 0.8)),
                                               (1026.0, 9.0)], n), -4.2, 4.2)
    blade = xprism("_blade", core.rounded([(1004.6, 16.6), (1006.2, 19.0), (1010.4, SIGHT_Z), (1014.0, SIGHT_Z, R(q, 0.5)), (1022.6, 17.7), (1022.6, 16.6)], n), -1.4, 1.4)
    return core.union("front_sight", [ramp, blade])


def front_sight_high(o):
    dot = rod("_fdot", (0.0, 1006.4, 28.1), (0.0, 1009.75, 26.8), 1.0, 40)
    pin = rod("_fpin", (-6.0, 1015.6, 15.4), (6.0, 1015.6, 15.4), 0.95, 32)
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.4), 0.22)
    pin_seam = H.subtract(H.mesh([pin]), H.mesh([rod("_fpin2", (-4.05, 1015.6, 15.4), (4.05, 1015.6, 15.4), 2.0, 32)]))
    return H.subtract(H.subtract(e, H.mesh([dot]), fillet=0.08), pin_seam), 0.05, []


# ============================================================================= the part table

ROOT = "Bastion12_LOD0"


def Part(name, node, hard, high, parent=ROOT, **kw):
    return PK.Part(name, node, hard, high, parent, **kw)


PARTS = [
    Part("receiver", ROOT, receiver_hard, receiver_high, parent=None, chamfer=0.6),
    Part("housing", "TriggerHousing", housing_hard, housing_high, chamfer=0.7, density="mid"),
    Part("trigger", "Trigger", trigger_hard, small_high(0.9), chamfer=0.7, density="mid"),
    Part("release", "ActionRelease", release_hard, small_high(0.4), chamfer=0.4, density="mid"),
    Part("safety", "Safety", safety_hard, safety_high, chamfer=0.2, angle=40.0),
    Part("bolt", "Bolt", bolt_hard, bolt_high, chamfer=0.4, density="mid"),
    Part("elevator", "Elevator", elevator_hard, small_high(0.4, 0.16), chamfer=0.4, density="low"),
    Part("barrel", "Barrel", barrel_hard, barrel_high, chamfer=0.0, density="mid"),
    Part("shield", "HeatShield", shield_hard, shield_high, chamfer=0.0, density="mid"),
    Part("clamp", "ShieldClamp", clamp_hard, small_high(0.4, 0.15), chamfer=0.4, density="mid"),
    Part("screws", "ClampScrews", screws_hard, None, chamfer=0.0, density="mid", sdf=False),
    Part("tube", "MagazineTube", tube_hard, None, chamfer=0.0, density="low", sdf=False),
    Part("lugs", "BarrelLugs", lugs_hard, small_high(0.5, 0.18), chamfer=0.5, density="mid"),
    Part("cap", "MagazineCap", cap_hard, cap_high, chamfer=0.0, density="mid"),
    Part("forend", "Forend", forend_hard, forend_high, chamfer=0.0, density="mid"),
    Part("bars", "ActionBars", bars_hard, small_high(0.35, 0.18), parent="Forend", chamfer=0.0, density="mid"),
    Part("stock", "Stock", stock_hard, stock_high, chamfer=0.0, density="low"),
    Part("pad", "RecoilPad", pad_hard, pad_high, chamfer=0.0, density="low"),
    Part("stud", "SlingStud", stud_hard, small_high(0.5, 0.08), chamfer=0.4, density="low"),
    Part("rear_sight", "RearSight", rear_sight_hard, rear_sight_high, chamfer=0.4),
    Part("aperture", "Aperture", aperture_hard, small_high(0.25, 0.05), chamfer=0.3),
    Part("front_sight", "FrontSight", front_sight_hard, front_sight_high, chamfer=0.3),
]
BY_NAME = {p.name: p for p in PARTS}

# Moving parts (rig.json "parts"): pivot and axis in the pack frame (X, Y, Z mm) / pack axes; partbuild.py
# turns them into Unity model space. travel in mm (slide) or degrees (rotate).
RIG = {
    "forend": {"move": "slide", "pivot": (720.0, 0.0, -30.4), "axis": (-1, 0, 0), "travel": FOREND_TRAVEL,
               "note": "rest forward, action closed; back to open. ActionBars is its child"},
    "bolt": {"move": "slide", "pivot": (460.0, 0.0, 0.0), "axis": (-1, 0, 0), "travel": BOLT_TRAVEL,
             "note": "runs with the forend: port closed at rest, open with the forend back"},
    "trigger": {"move": "rotate", "pivot": (TRIGGER_PIVOT[0], 0.0, TRIGGER_PIVOT[1]), "axis": (0, 1, 0), "travel": 9.0,
                "note": "+9 deg about +Y (pack right) swings the blade rearward"},
    "elevator": {"move": "rotate", "pivot": (423.0, 0.0, -34.0), "axis": (0, 1, 0), "travel": -16.0,
                 "note": "rest closing the loading port; -16 deg lifts its front to present a shell"},
    "safety": {"move": "slide", "pivot": (337.0, 0.0, 6.0), "axis": (-0.95, 0, -0.31), "travel": 6.0,
               "note": "rest forward (fire); back along the tang = safe"},
    "release": {"move": "rotate", "pivot": (352.0, 0.0, -36.0), "axis": (0, 1, 0), "travel": -8.0,
                "note": "the action release, pushed forward and up"},
}

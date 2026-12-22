"""
TallowDMR v2 (the M14-pattern marksman rifle, walnut stock): every part as one hard solid at a segment
level q, from which the low poly (q = 1) and the high poly (q = 3) both come (partkit.py, partbuild.py).

Frame: the part kit's, millimetres, x right, y forward (pack X, 0 at the butt), z up from the bore.
Measures: docs/art/reference/TallowDMR/dimensions.json and the public-domain USMC photo it was measured on
(right side, 3.21 px/mm at full size); every (X, Z) below was read off that photo at full size with the
pack's registration. The left side (elevation knob, bolt lock, scope mount groove) was read off the
Swedish Army Museum's public-domain photo of the same rifle. No photo shows the top: widths come from the
pack's width table and the rifle's known build. The rear aperture is wound up a few clicks, so the sight
line clears the sight's ears and lies level with the front blade.
"""
import math

import numpy as np

import hp_sdf as H
import partkit as PK
from kit import core, fasteners
from partkit import R, S, both_sides, curve, rod, small_high, xprism, yloft

# ----------------------------------------------------------------------------- measures (pack frame, mm)
MUZZLE = 1121.0
SIGHT_Z = 31.0
APERTURE_X, APERTURE = 345.2, 2.6           # the disc's rear face, the hole's radius
POST_X = 1027.0
RW = 15.6                                   # receiver half width
BOLT_TRAVEL = 70.0                          # bolt and operating rod: the full body stops under the rear sight
KNOB = (342.0, 14.3)                        # the sight's knobs
TRIGGER_PIVOT = (331.0, -58.0)
GAS_Z = -22.8                               # gas cylinder axis
GUARD_W = 6.6
MAG = [(396.4, -24.0), (468.6, -24.0), (478.9, -146.9), (403.6, -155.0)]     # side outline: rear top, front top, front and rear bottom
MAG_AXIS = (0.0705, -0.9975)
HG = (490.0, 813.0)                         # wooden handguard

STOCK_TOP = curve([(-4.0, -42.6), (8.0, -39.0), (18.0, -37.8), (50.0, -36.0), (100.0, -34.6), (150.0, -33.4), (205.0, -32.6), (212.0, -33.4),
                   (220.0, -36.5), (228.0, -39.2), (235.0, -40.0), (242.0, -38.7), (250.0, -35.0), (258.0, -30.4), (270.0, -23.5),
                   (280.0, -18.4), (288.0, -14.9), (293.0, -14.8), (300.0, -15.6), (489.0, -15.6), (490.4, -6.3), (809.0, -6.3)])
STOCK_BOT = curve([(-4.0, -166.0), (12.0, -161.0), (22.0, -159.6), (50.0, -151.0), (72.0, -144.0), (100.0, -134.0), (140.0, -120.0),
                   (165.0, -110.8), (178.0, -106.0), (187.0, -103.8), (195.0, -104.0), (210.0, -106.5), (225.0, -108.5), (234.0, -108.7),
                   (239.5, -107.4), (243.0, -101.0), (248.0, -91.6), (254.0, -83.5), (262.0, -76.0), (270.0, -71.0), (280.0, -67.4),
                   (290.0, -65.0), (300.0, -63.4), (315.0, -62.5), (340.0, -62.0), (380.0, -61.0), (410.0, -60.0), (430.0, -58.5),
                   (450.0, -56.0), (470.0, -52.9), (500.0, -49.0), (520.0, -45.8), (540.0, -44.0), (580.0, -42.8), (640.0, -42.3),
                   (716.0, -41.5), (761.0, -40.6), (809.0, -39.5)])
STOCK_W = curve([(-4.0, 21.6), (30.0, 22.0), (100.0, 21.2), (160.0, 20.2), (205.0, 19.0), (225.0, 18.2), (245.0, 18.0), (262.0, 18.4),
                 (280.0, 19.4), (300.0, 20.8), (330.0, 21.6), (440.0, 21.8), (490.0, 21.4), (560.0, 20.6), (700.0, 19.8), (809.0, 19.2)])
STOCK_N_TOP = curve([(-4.0, 2.5), (180.0, 2.5), (232.0, 2.25), (262.0, 2.3), (284.0, 3.2), (300.0, 5.5), (809.0, 6.0)])
STOCK_N_BOT = curve([(-4.0, 2.4), (180.0, 2.3), (215.0, 2.4), (232.0, 3.2), (240.0, 3.0), (250.0, 2.3), (275.0, 2.3), (300.0, 2.9),
                     (330.0, 3.2), (470.0, 3.0), (520.0, 2.4), (809.0, 2.3)])
# the seam between the butt plate and the wood, top to bottom, and the plate's own outline behind it
SEAM = [(6.0, -30.0), (6.0, -42.0), (6.5, -70.0), (8.0, -100.0), (10.0, -130.0), (13.0, -150.0), (17.5, -165.0)]
PLATE = [(6.0, -30.0), (4.6, -38.0), (2.2, -45.0, 6.0), (0.9, -62.0), (0.9, -84.0), (2.4, -110.0), (5.6, -137.0), (10.0, -150.6, 8.0),
         (17.5, -162.0)]


def superellipse(w, zt, zb, nt, nb, n):
    """Section of the stock: half width w, from zb to zt, exponents of the upper and the lower half; n
    points, counter-clockwise from the right."""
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


# ============================================================================= stock, butt plate


STOCK_LOW = [5.0, 40.0, 100.0, 160.0, 188.0, 204.0, 212.0, 220.0, 228.0, 235.0, 240.5, 244.0, 249.0, 256.0, 265.0, 276.0, 288.0, 300.0,
             340.0, 430.0, 472.0, 489.0, 490.4, 512.0, 540.0, 640.0, 809.0]


def stock_section(x, q, grow=0.0):
    return superellipse(STOCK_W(x) + grow, STOCK_TOP(x) + grow, STOCK_BOT(x) - grow, STOCK_N_TOP(x), STOCK_N_BOT(x), S(q, 18, 112))


def stock_loft(name, q, lows, grow=0.0):
    xs = stations(q, lows, 2.0, ((206.0, 254.0), (486.0, 494.0)) if lows[-1] > 200 else ())
    return yloft(name, [(x, stock_section(x, q, grow)) for x in xs])


def stock_hard(q):
    o = stock_loft("stock", q, STOCK_LOW)
    n = S(q, 2, 8)
    back = xprism("_plateside", [(-20.0, 0.0)] + [(x + 0.25, z) for x, z in SEAM] + [(-20.0, -190.0)], -40.0, 40.0)
    cuts = [back,
            # the right side's edge steps down for the operating rod and its spring's housing
            xprism("_rodway", [(452.0, 0.0), (452.0, -17.9), (497.0, -17.9), (497.0, -9.9), (626.6, -9.9, R(q, 2.0)), (626.6, 0.0)], 10.0, 40.0),
            # the receiver's bed, dark round its edges, and the magazine well
            core.box("_bed", -RW - 0.5, RW + 0.5, 291.0, 489.0, -28.0, 0.0),
            core.box("_well", -13.8, 13.8, 395.0, 474.5, -75.0, -20.0),
            # the relief for the selector's boss
            core.cylinder("_boss", 7.5, 14.0, 40.0, S(q, 14, 64), "x", (321.0, -21.0)),
            # the front swivel's plate
            core.prism("_swplate", core.rrect(-7.4, 7.4, 717.6, 761.0, 3.0, n), -60.0, -39.0, "z")]
    core.boolean(o, cuts)
    return o


def stock_high(o):
    return H.edge_break(H.mesh(o), 0.9), 0.3, []


def plate_hard(q):
    """The steel butt plate and its tang over the comb."""
    o = stock_loft("buttplate", q, [-4.0, 4.0, 12.0, 24.0])
    ring = core.rounded(PLATE, S(q, 3, 10)) + SEAM[::-1][1:]
    o = core.intersect("buttplate", [o, xprism("_ring", ring, -40.0, 40.0)])
    tang = stock_loft("_tang", q, [2.6, 8.0, 18.0, 38.0], grow=0.8)
    plan = core.prism("_tplan", core.rounded([(-8.6, 3.0), (8.6, 3.0), (8.6, 37.0, 6.0), (-8.6, 37.0, 6.0)], S(q, 4, 12)), -48.0, 0.0, "z")
    tang = core.intersect("_tang", [tang, plan, xprism("_tslab", [(2.6, -45.0), (38.0, -40.5), (38.0, 0.0), (2.6, 0.0)], -10.0, 10.0)])
    return core.join([o, tang], "buttplate")


def plate_high(o):
    e = H.edge_break(H.mesh(o), 1.0)
    # the hinge of the shoulder rest across the plate, and the tang's screw
    cuts = [rod("_hinge", (-30.0, 0.4, -60.0), (30.0, 0.4, -60.0), 0.7, 14),
            core.lathe("_ts", [(-39.2, 2.7), (-30.0, 2.7), (-30.0, 3.3), (-39.2, 3.3)], 48, "z", (0.0, 27.0)),
            core.box("_tss", -2.6, 2.6, 26.5, 27.5, -37.6, -30.0)]
    return H.subtract(e, H.mesh(cuts), fillet=0.12), 0.2, []


def swivels_hard(q):
    n = S(q, 4, 12)
    # rear: the bracket and its loop, turned sideways as on the photo
    rear = xprism("swivels", core.rounded([(73.0, -138.6, 3.0), (71.8, -146.0, 5.0), (79.4, -155.0, 4.0), (92.6, -155.2, 2.6), (92.4, -150.4, 6.0),
                                           (86.0, -142.4, 3.0), (82.0, -137.2, 2.0)], n), -2.4, 2.4)
    hole = xprism("_h", core.rounded([(75.6, -145.6, 2.6), (81.2, -151.2, 2.6), (88.6, -151.2, 2.6), (83.0, -145.2, 2.6)], n), -4.0, 4.0)
    core.boolean(rear, [hole])
    foot = core.box("_foot", -5.0, 5.0, 73.4, 84.4, -142.6, -135.4)
    # front: the plate let into the forend and the loop, seen on its edge
    plate = core.prism("_plate", core.rrect(-7.0, 7.0, 718.0, 760.6, 2.8, S(q, 2, 8)), -41.0, -38.4, "z")
    ear = xprism("_ear", core.rounded([(719.0, -40.0), (718.6, -44.0, 3.0), (726.6, -44.0, 3.0), (727.0, -40.0)], n), -4.2, 4.2)
    loop = core.prism("_loop", core.rounded([(-15.0, -41.6, 3.0), (15.0, -41.6, 3.0), (15.0, -60.0, 5.0), (-15.0, -60.0, 5.0)], n), 720.4, 724.8, "y")
    core.boolean(loop, [core.prism("_lh", core.rounded([(-11.4, -45.0, 2.0), (11.4, -45.0, 2.0), (11.4, -56.4, 3.0), (-11.4, -56.4, 3.0)], n), 710.0, 735.0, "y")])
    return core.join([rear, foot, plate, ear, loop], "swivels")


def escutcheon_hard(q):
    """The stock liner's screws, flush with the wood, a pair of spanner holes in each."""
    def one():
        x = STOCK_W(371.7) - 0.15
        o = core.lathe("_esc", [(x - 2.0, 0.0), (x - 2.0, 5.9), (x + 0.1, 5.9), (x + 0.35, 5.5), (x + 0.35, 0.0)], S(q, 16, 64), "x", (371.7, -36.5))
        core.boolean(o, [core.cylinder("_e1", 1.1, x - 0.7, x + 2.0, S(q, 6, 24), "x", (375.3, -34.6)),
                         core.cylinder("_e2", 1.1, x - 0.7, x + 2.0, S(q, 6, 24), "x", (368.1, -38.4))])
        return o
    return both_sides(one, "escutcheon")


# ============================================================================= receiver


REC_SIDE = [(293.0, -18.0), (292.6, -15.0), (298.2, 0.4, R(3, 0.8)), (310.0, 1.5), (321.0, 3.4), (327.0, 5.4), (352.0, 5.6), (353.0, 17.4),
            (359.0, 16.3), (366.0, 15.2), (377.0, 14.9), (397.0, 14.9), (397.0, 5.0), (431.0, 5.0), (444.0, 9.0), (453.0, 12.0), (463.0, 14.0),
            (472.0, 14.7), (490.0, 14.7), (491.4, 13.4), (491.4, -17.8), (293.0, -18.0)]


def receiver_hard(q):
    n = S(q, 4, 16)
    side = xprism("receiver", [p[:2] for p in REC_SIDE[:-1]], -20.0, 20.0)
    front = core.prism("_front", core.rounded([(-RW, -18.0), (RW, -18.0), (RW, 14.8, 9.0), (-RW, 14.8, 9.0)], n), 280.0, 500.0, "y")
    o = core.intersect("receiver", [side, front])
    # the right side's lower rail and the block of the selector's lock behind it
    rail = xprism("_rail", core.rounded([(299.8, -7.2), (299.8, -17.6), (312.4, -17.6), (314.6, -15.0), (449.0, -15.0), (456.0, -16.8), (464.0, -17.8),
                                         (494.0, -17.8), (494.0, -10.0), (331.0, -10.4), (326.4, -7.2)], 2), 10.0, 17.7)
    ledge = xprism("_ledge", [(334.0, 0.2), (446.0, 0.2), (446.0, -3.6), (334.0, -3.6)], 10.0, 17.2)
    boss = core.lathe("_boss", [(12.0, 0.0), (12.0, 6.3), (20.6, 6.3), (21.4, 5.5), (21.4, 0.0)], S(q, 16, 72), "x", (321.0, -21.0))
    core.boolean(o, [rail], "UNION")
    core.boolean(o, [ledge], "UNION")
    core.boolean(o, [boss], "UNION")
    sg = S(q, 18, 96)
    cuts = [core.cylinder("_boltway", 9.8, 331.0, 500.0, sg, "y", (0.0, -0.2)),        # the heel behind it stays closed
            # the action's opening: down to the rail on the right, a wall left standing on the left
            xprism("_open", [(397.0, 40.0), (397.0, 0.2), (446.6, 0.2), (446.6, 40.0)], -10.4, 40.0),
            # under the bridge, right side: the raceway the bolt's tail shows through
            xprism("_race", core.rounded([(355.0, 0.2), (388.0, 0.2), (388.0, 4.6, 2.4), (384.6, 7.4, 2.4), (359.0, 7.4, 3.0), (355.0, 3.4, 2.0)], S(q, 2, 8)), 2.0, 40.0),
            # the bolt lock's seat, left side
            core.box("_lockway", -20.0, -11.6, 377.4, 406.0, -40.0, -1.6)]
    core.boolean(o, cuts)
    return o


def receiver_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.6), 0.5)
    x = -RW
    cuts = [# left: the scope mount's groove, its screw hole and the relief above it, the pad's two shoulders
            core.box("_grv", x - 1.0, x + 1.2, 417.0, 484.0, -13.2, -11.0),
            core.cylinder("_mnt", 2.3, x - 1.0, x + 6.0, 40, "x", (452.0, -1.4)),
            core.prism("_mrel", core.rrect(449.8, 454.2, 3.6, 12.6, 1.6, 8), x - 1.0, x + 1.0, "x"),
            core.box("_sh1", x - 1.0, x + 0.45, 461.2, 484.6, -10.0, 16.0),
            core.box("_sh2", x - 1.0, x + 0.45, 417.0, 442.8, -10.0, 16.0),
            # right: the selector shaft's hole
            core.cylinder("_sel", 1.5, 19.0, 24.0, 28, "x", (320.4, -20.2)),
            # right: the pin of the connector's lock
            core.lathe("_lock", [(16.6, 2.5), (19.0, 2.5), (19.0, 3.2), (16.6, 3.2)], 44, "x", (322.6, -11.2)),
            # the heel's edge line
            xprism("_heel", [(299.6, 6.0), (300.5, 6.0), (300.5, 0.3), (299.6, 0.2)], -20.0, 20.0)]
    return H.subtract(e, H.mesh(cuts), fillet=0.14), 0.18, []


def lock_hard(q):
    """The bolt lock on the left: the lever between its two ears."""
    ears = [core.cylinder("_lk%d" % k, 5.6, a, b, S(q, 12, 48), "y", (-14.2, -7.6)) for k, (a, b) in enumerate(((378.0, 383.6), (399.8, 405.4)))]
    lever = core.prism("lock", core.rounded([(-19.4, -14.6, 1.5), (-10.0, -14.6), (-10.0, -2.4), (-17.4, -2.4, 1.8), (-18.6, -8.0, 4.0)], S(q, 2, 8)), 384.0, 399.4, "y")
    return core.join([lever] + ears, "lock")


def lock_high(o):
    e = H.edge_break(H.mesh(o), 0.5)
    cuts = [rod("_lr%d" % k, (-20.4, 386.0 + 2.2 * k, -20.0), (-20.4, 386.0 + 2.2 * k, 0.0), 0.9, 10) for k in range(6)]
    return H.subtract(e, H.mesh(cuts), fillet=0.1), 0.1, []


def guide_hard(q):
    """The clip guide on the bridge."""
    o = xprism("guide", [(376.8, 13.0), (376.8, 19.6), (378.4, 21.2), (396.4, 21.2), (397.4, 20.2), (397.4, 13.0)], -14.4, 14.4)
    lip = xprism("_lip", [(396.8, 8.4), (396.8, 18.6), (400.4, 18.6), (400.4, 8.4)], -12.6, 12.6)
    o = core.union("guide", [o, lip])
    core.boolean(o, [core.box("_slot", -7.6, 7.6, 385.0, 393.4, 12.0, 30.0), core.box("_mouth", -5.4, 5.4, 392.0, 402.0, 15.6, 30.0)])
    return o


# ============================================================================= bolt and operating rod


def bolt_hard(q):
    sg = S(q, 20, 96)
    o = core.lathe("bolt_carrier", [(372.0, 0.0), (372.0, 7.8), (373.4, 9.2), (469.6, 9.2), (471.0, 8.0), (471.0, 0.0)], sg, "y")
    core.boolean(o, [core.box("_flat", -3.6, 12.0, 396.0, 446.0, 7.4, 20.0),            # the relief along the top
                     core.box("_tail", -12.0, 12.0, 360.0, 400.0, 0.2, 20.0)])          # the tail, low enough to run under the heel
    lug = core.lathe("_roller", [(-3.4, 0.0), (-3.4, 4.6), (4.6, 4.6), (5.2, 4.0), (5.2, 0.0)], S(q, 12, 48), "z", (12.6, 455.4))
    arm = core.box("_arm", 4.0, 13.0, 451.0, 460.0, -3.0, 3.0)
    return core.join([o, lug, arm], "bolt_carrier")


def bolt_high(o):
    e = H.edge_break(H.mesh(o), 0.35)
    cuts = [core.box("_ext", -9.6, -4.0, 440.0, 474.0, 5.6, 6.3)]
    return H.subtract(e, H.mesh(cuts), fillet=0.1), 0.12, []


HUMP = [(444.6, -9.3), (444.6, 1.4), (453.0, 1.4, 2.0), (459.0, 2.3, 3.0), (464.6, 6.0, 4.0), (468.6, 11.4, 4.0), (473.0, 14.8, 3.0), (488.0, 14.8, R(3, 1.0)),
        (490.2, 12.8), (490.6, 6.4), (492.4, 3.2, 1.6), (496.0, 1.3), (500.0, 1.3), (500.0, -9.5), (484.4, -9.5)]


def oprod_hard(q):
    """The operating rod: the handle, the hump that carries the bolt's roller and the bar beside the barrel,
    bending in under the handguard at its front."""
    n = S(q, 3, 10)
    side = xprism("oprod", core.rounded([(p[0], p[1], R(q, p[2]) if len(p) > 2 else 0.0) for p in HUMP], n), 0.0, 40.0)
    sec = core.prism("_osec", core.rounded([(16.0, -9.6), (20.6, -9.6), (20.6, 7.0, 6.0), (15.0, 15.0, 4.0), (8.6, 15.0), (8.6, 13.2), (13.4, 13.0, 3.0), (16.0, 8.4, 4.0)], n),
                     440.0, 502.0, "y")
    core.intersect("oprod", [side, sec])
    bar = yloft("_bar", [(x, [(a, zb), (b, zb), (b, zt), (a, zt)]) for x, a, b, zb, zt in
                         ((492.0, 15.4, 20.2, -9.5, 1.2), (600.0, 15.2, 19.8, -9.5, 1.2), (610.6, 14.0, 19.6, -9.5, 1.2), (624.4, 9.0, 17.0, -9.4, -3.0))])
    core.boolean(side, [bar], "UNION")

    def sheet(x, x0, x1, z0, z1):
        return (x, core.rrect(x0, x1, z0, z1, min(1.8, (x1 - x0) / 2 - 0.2), S(q, 2, 8)))
    handle = core.loft("_handle", [sheet(17.0, 438.0, 452.0, -9.2, 1.6), sheet(20.6, 437.6, 449.0, -10.6, 3.2), sheet(25.0, 436.6, 446.0, -12.6, 4.2),
                                   sheet(30.0, 434.0, 442.0, -12.8, 4.2), sheet(33.4, 431.4, 438.0, -11.4, 3.0)])
    # core.loft stacks sections along z; stand it on the rifle's right side
    handle.data.transform(core.Matrix(((0, 0, 1, 0), (1, 0, 0, 0), (0, 1, 0, 0), (0, 0, 0, 1))))
    handle.data.update()
    core.boolean(side, [handle], "UNION")
    return side


def oprod_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.8), 0.6)
    slot = xprism("_oslot", core.rrect(497.0, 608.0, -6.4, -5.6, 0.3, 4), 19.6, 24.0)
    return H.subtract(e, H.mesh([slot]), fillet=0.1), 0.16, []


# ============================================================================= rear sight


def ear_outline(q):
    arc = [(342.0 + 10.3 * math.cos(a), 18.3 + 10.3 * math.sin(a)) for a in np.linspace(0.0, math.pi, S(q, 9, 40) + 1)]
    return [(331.0, 4.0), (354.0, 4.0)] + arc


def rear_sight_hard(q):
    base = core.box("rear_sight", -13.6, 13.6, 330.6, 354.0, 3.0, 9.4)

    def ear():
        return xprism("_ear", ear_outline(q), 7.4, 11.9)
    ears = both_sides(ear, "_ears")
    cover = xprism("_cover", [(350.6, 9.0), (350.6, 18.2), (355.0, 17.8), (360.6, 16.2), (367.0, 15.4), (367.0, 9.0)], -8.0, 8.0)
    return core.union("rear_sight", [base, ears, cover])


def rear_sight_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.5), 0.5)
    cuts = []
    for k in range(9):              # the windage scale on the base's rear edge
        x = -6.4 + 1.6 * k
        cuts.append(rod("_ws", (x, 330.4, 5.4 if k != 4 else 4.2), (x, 330.4, 9.2), 0.24, 8))
    return H.subtract(e, H.mesh(cuts), fillet=0.05), 0.11, []


def knobs_hard(q):
    sg = S(q, 26, 128)
    right = core.lathe("knobs", [(12.4, 0.0), (12.4, 8.4), (13.2, 9.4), (20.2, 9.4), (21.0, 8.6), (21.0, 6.4), (20.0, 6.0), (20.0, 3.8), (22.4, 3.8), (22.9, 3.3), (22.9, 0.0)],
                       sg, "x", KNOB)
    left = core.lathe("_kl", [(-23.0, 0.0), (-23.0, 3.2), (-20.4, 3.6), (-20.4, 5.6), (-22.0, 6.2), (-22.0, 9.2), (-21.2, 10.0), (-13.4, 10.0), (-12.4, 9.0), (-12.4, 0.0)],
                      sg, "x", (KNOB[0], 16.0))
    return core.join([right, left], "knobs")


def knobs_high(o):
    e = H.edge_break(H.mesh(o), 0.3)
    cuts = []
    for sgn, r, z in ((1.0, 9.4, KNOB[1]), (-1.0, 10.0, 16.0)):
        for k in range(60):
            a = 2 * math.pi * k / 60
            c, s = math.cos(a), math.sin(a)
            x0, x1 = sorted((sgn * 13.6, sgn * 20.0))
            cuts.append(rod("_kn", (x0, KNOB[0] + (r + 0.2) * c, z + (r + 0.2) * s), (x1, KNOB[0] + (r + 0.2) * c, z + (r + 0.2) * s), 0.42, 8))
    cuts += [core.box("_ks", 22.0, 24.0, KNOB[0] - 4.0, KNOB[0] + 4.0, KNOB[1] - 0.6, KNOB[1] + 0.6), core.box("_ks2", -24.0, -22.2, KNOB[0] - 4.0, KNOB[0] + 4.0, 15.4, 16.6)]
    return H.subtract(e, H.mesh(cuts), fillet=0.06), 0.1, []


def aperture_hard(q):
    """The aperture's disc on its arm, and the toothed arc that runs down into the base in front of it."""
    x = APERTURE_X
    disc = core.lathe("aperture", [(x, APERTURE), (x, 6.4), (x + 3.0, 6.4), (x + 3.0, APERTURE + 0.9)], S(q, 28, 112), "y", (0.0, SIGHT_Z))
    arm = xprism("_arm", [(x + 0.2, 9.0), (x + 0.2, 26.8), (x + 2.8, 26.8), (x + 5.4, 23.0), (x + 9.8, 18.4), (x + 8.0, 16.6), (x + 3.4, 20.8), (x + 3.4, 9.0)], -4.7, 4.7)
    return core.union("aperture", [disc, arm])


# ============================================================================= magazine, guard, trigger, catch


def magazine_hard(q):
    n = S(q, 2, 8)
    side = xprism("magazine", core.rounded([MAG[0], MAG[1] + (R(q, 3.0),), MAG[2] + (R(q, 1.2),), MAG[3] + (R(q, 1.2),)], n), -20.0, 20.0)
    ax = MAG_AXIS
    ln = math.hypot(*ax)
    fwd = (-ax[1] / ln, ax[0] / ln)

    def at(d, s, off):                 # d along the axis from the rear top, s forward
        return (off, MAG[0][0] + ax[0] * d + fwd[0] * s, MAG[0][1] + ax[1] * d + fwd[1] * s)
    ring = [(-12.9, 1.2), (-11.6, 0.0), (11.6, 0.0), (12.9, 1.2), (12.9, 66.0), (10.8, 74.0), (8.0, 76.2), (-8.0, 76.2), (-10.8, 74.0), (-12.9, 66.0)]
    body = core.loft("_mbody", [(0.0, ring), (150.0, ring)])
    # stand the plan section on the magazine's axis: local x stays x, local y runs forward, local z runs down the axis
    o0 = at(-4.0, -1.0, 0.0)
    m = core.Matrix(((1, 0, 0, o0[0]), (0, fwd[0], ax[0] / ln, o0[1]), (0, fwd[1], ax[1] / ln, o0[2]), (0, 0, 0, 1)))
    body.data.transform(m)
    body.data.flip_normals()
    body.data.update()
    core.intersect("magazine", [side, body])
    core.boolean(side, [core.box("_lips", -6.2, 6.2, 390.0, 466.0, -29.0, -20.0)])
    return side


def magazine_high(o):
    e = H.edge_break(H.mesh(o), 0.7)
    ax, fwd = MAG_AXIS, (-MAG_AXIS[1], MAG_AXIS[0])

    def pt(d, s):
        return (MAG[0][0] + ax[0] * d + fwd[0] * s, MAG[0][1] + ax[1] * d + fwd[1] * s)

    def strip(s0, s1, d0, d1):
        return [pt(d0, s0), pt(d0, s1), pt(d1, s1), pt(d1, s0)]
    cuts = []
    for sgn in (1.0, -1.0):
        a, b = sorted((sgn * 12.35, sgn * 15.0))
        cuts += [xprism("_ch", strip(5.6, 9.4, 8.0, 150.0), a, b), xprism("_ch2", strip(49.4, 54.0, 8.0, 150.0), a, b)]
    # the floor plate's seam
    cuts.append(xprism("_floor", strip(-4.0, 80.0, 126.4, 127.0), -14.0, 14.0))
    shell = H.subtract(H.mesh([cuts[-1]]), H.offset(H.mesh(core.duplicate(o, "_mag_in")), -0.5))
    return H.subtract(H.subtract(e, H.mesh(cuts[:-1]), fillet=0.7), shell), 0.2, []


def round_hard(q):
    """The top cartridge between the lips (seen when the magazine is out)."""
    prof = [(0.0, 0.0), (0.0, 6.0), (1.2, 6.0), (1.6, 5.2), (3.2, 5.2), (4.0, 5.9), (38.0, 5.75), (42.4, 4.4), (49.0, 4.35), (55.0, 4.0), (64.0, 2.4), (70.0, 0.5), (70.0, 0.0)]
    o = core.lathe("round", prof, S(q, 12, 48), "y")
    o.data.transform(core.Matrix.Translation((2.0, 398.0, -25.2)))
    return o


def guard_hard(q):
    n = S(q, 5, 14)
    outer = core.rounded([(303.0, -62.0), (303.2, -78.0, 10.0), (309.0, -88.0, 12.0), (321.0, -92.9, 14.0), (335.0, -92.4, 12.0), (345.0, -86.2, 12.0), (350.0, -80.4),
                          (355.0, -79.6, 5.0), (359.0, -74.0, 5.0), (359.0, -62.0)], n)
    inner = core.rounded([(307.8, -60.0), (307.8, -77.0, 9.0), (313.0, -86.0, 10.0), (322.0, -90.8, 12.0), (334.0, -90.2, 10.0), (341.0, -85.4, 10.0), (345.2, -77.0, 8.0), (345.8, -60.0)], n)
    eye = core.circle((353.0, -72.8), 4.4, S(q, 12, 40))
    o = PK.side_solid("guard", [outer, inner, eye], -GUARD_W, GUARD_W)
    plate = core.box("_gp", -9.4, 9.4, 297.0, 384.0, -63.8, -58.0)
    core.boolean(plate, [core.box("_gps", -4.0, 4.0, 316.0, 340.0, -70.0, -50.0)])
    return core.join([o, plate], "guard")


def trigger_hard(q):
    n = S(q, 4, 12)
    pts = [(322.6, -56.0), (337.0, -56.0), (337.0, -61.6, 1.0), (329.0, -65.0, 8.0), (323.2, -71.0, 8.0), (321.2, -77.0, 8.0), (321.9, -81.0, 8.0),
           (324.2, -85.0, 0.8), (321.6, -85.6, 0.8), (319.3, -81.0, 8.0), (318.3, -76.0, 8.0), (319.6, -69.0, 8.0)]
    return xprism("trigger", core.rounded([(p[0], p[1], R(q, p[2]) if len(p) > 2 else 0.0) for p in pts], n), -4.2, 4.2)


def catch_hard(q):
    """The magazine catch behind the well and its lever."""
    block = xprism("mag_release", core.rounded([(381.4, -59.6), (381.8, -62.4), (386.0, -65.8), (398.0, -66.0), (402.4, -62.6), (402.6, -59.6)], 2), -8.6, 8.6)
    lever = xprism("_lv", core.rounded([(391.0, -62.0), (390.6, -70.0), (389.2, -78.4, R(q, 1.2)), (393.6, -78.9, R(q, 1.2)), (395.2, -70.0), (395.4, -62.0)], S(q, 2, 6)), -5.2, 5.2)
    return core.union("mag_release", [block, lever])


# ============================================================================= handguard, bands


HG_TOP = curve([(488.0, 14.6), (520.0, 15.2), (600.0, 15.6), (700.0, 16.0), (780.0, 15.8), (813.0, 15.0)])
HG_W = curve([(488.0, 16.4), (560.0, 16.9), (700.0, 17.2), (813.0, 16.8)])


def hg_section(x, q, grow=0.0, z0=-6.0):
    """The handguard: straight sides into a round top."""
    w, t = HG_W(x) + grow, HG_TOP(x) + grow
    n = S(q, 12, 72)
    out = []
    for k in range(n + 1):
        a = math.pi * k / n
        c, s = math.cos(a), math.sin(a)
        out.append((w * math.copysign(abs(c) ** (2 / 2.5), c), z0 + (t - z0) * abs(s) ** (2 / 2.5)))
    return out


def handguard_hard(q):
    xs = stations(q, [HG[0], 560.0, 640.0, 740.0, HG[1]], 4.0)
    o = yloft("handguard", [(x, hg_section(x, q)) for x in xs])
    core.boolean(o, [xprism("_rodway", core.rounded([(480.0, 1.8), (621.0, 1.8, R(q, 3.0)), (627.0, -3.0, R(q, 3.0)), (627.0, -12.0), (480.0, -12.0)], S(q, 2, 6)), 8.0, 40.0)])
    return o


def handguard_high(o):
    return H.edge_break(H.mesh(o), 0.8), 0.25, []


def bands_hard(q):
    """The handguard's rear clip, the front band over its end and the ferrule on the forend."""
    clip = yloft("bands", [(x, hg_section(x, q, 0.5, 1.8)) for x in (498.6, 508.0)])
    n = S(q, 4, 14)
    band = core.prism("_band", core.rounded([(-17.6, -6.4), (17.6, -6.4), (17.6, 15.6, 11.0), (-17.6, 15.6, 11.0)], n), 812.8, 821.4, "y")
    ferr = yloft("_ferr", [(x, superellipse(18.9, -6.6, zb, 6.0, 2.4, S(q, 18, 96))) for x, zb in ((808.6, -38.4), (820.6, -38.6))])
    lip = core.prism("_lip", core.rounded([(-9.0, -34.0), (9.0, -34.0), (9.0, -39.8, 3.0), (-9.0, -39.8, 3.0)], n), 812.6, 820.0, "y")
    return core.join([clip, band, core.union("_f", [ferr, lip])], "bands")


def bands_high(o):
    return H.edge_break(H.mesh(o), 0.9), 0.2, []


# ============================================================================= barrel, gas system, muzzle


def barrel_hard(q):
    prof = [(806.0, 0.0), (806.0, 7.7), (859.4, 7.7), (859.6, 7.2), (884.0, 7.1), (1008.0, 7.0), (1008.0, 0.0)]
    return core.lathe("barrel", prof, S(q, 22, 112), "y")


def gas_hard(q):
    sg = S(q, 20, 96)
    n = S(q, 8, 32)

    def figure8(r1, r2, web):
        """A ring round the barrel and one round the gas cylinder, joined by a web."""
        up = [(r1 * math.cos(a), r1 * math.sin(a)) for a in np.linspace(-math.acos(web / r1), math.pi + math.acos(web / r1), 2 * n + 1)]
        low = [(r2 * math.cos(a), GAS_Z + r2 * math.sin(a)) for a in np.linspace(math.pi - math.acos(web / r2), 2 * math.pi + math.acos(web / r2), 2 * n + 1)]
        return up + low
    tube = core.cylinder("gas", 8.2, 818.0, 866.0, sg, "y", (0.0, GAS_Z))
    ring = core.prism("_ring", figure8(9.0, 8.4, 6.4), 820.8, 831.8, "y")
    front = core.prism("_front", figure8(9.6, 8.5, 7.2), 858.8, 874.2, "y")
    o = core.union("gas", [tube, ring, front])
    valve = core.lathe("_valve", [(5.0, 0.0), (5.0, 4.7), (10.2, 4.7), (10.8, 4.1), (10.8, 0.0)], S(q, 14, 56), "x", (827.4, -11.6))
    knob = core.lathe("_vk", [(-9.6, 0.0), (-9.6, 1.8), (-9.0, 2.2), (-5.0, 2.2), (-5.0, 0.0)], S(q, 10, 40), "x", (827.4, -11.6))
    return core.join([o, valve, knob], "gas")


def gas_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.8), 0.5)
    cuts = [core.box("_vs", 9.6, 13.0, 826.8, 828.0, -16.0, -7.0), core.lathe("_g1", [(857.0, 8.0), (857.0, 9.2), (857.6, 9.2), (857.6, 8.0)], 96, "y", (0.0, GAS_Z))]
    return H.subtract(e, H.mesh(cuts), fillet=0.15), 0.16, []


def gaslock_hard(q):
    n = S(q, 8, 32)
    up = [(9.7 * math.cos(a), 9.7 * math.sin(a)) for a in np.linspace(-math.acos(7.4 / 9.7), math.pi + math.acos(7.4 / 9.7), 2 * n + 1)]
    low = [(8.8 * math.cos(a), GAS_Z + 8.8 * math.sin(a)) for a in np.linspace(math.pi - math.acos(7.4 / 8.8), 2 * math.pi + math.acos(7.4 / 8.8), 2 * n + 1)]
    o = core.prism("gaslock", up + low, 874.8, 883.6, "y")
    plug = core.lathe("_plug", [(880.0, 0.0), (880.0, 5.2), (885.4, 5.2), (885.6, 5.8), (901.2, 5.8), (901.8, 5.0), (901.8, 0.0)], S(q, 16, 80), "y", (0.0, GAS_Z))
    end = core.box("_pe", -4.7, 4.7, 900.0, 907.4, GAS_Z - 4.9, GAS_Z + 4.9)
    core.boolean(end, [core.box("_pes", -1.6, 1.6, 902.6, 910.0, GAS_Z - 9.0, GAS_Z + 9.0)])
    return core.join([o, plug, end], "gaslock")


def gaslock_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.6), 0.4)
    cuts = []
    for sgn in (1.0, -1.0):          # the plug's cross knurl
        for k in range(26):
            a0 = 2 * math.pi * k / 26
            pts = [(6.0 * math.cos(a0 + sgn * t), 886.4 + 14.0 * u, GAS_Z + 6.0 * math.sin(a0 + sgn * t)) for u, t in ((0.0, 0.0), (0.33, 0.36), (0.67, 0.72), (1.0, 1.08))]
            cuts += [rod("_pk", pts[i], pts[i + 1], 0.34, 6) for i in range(3)]
    return H.subtract(e, H.mesh(cuts), fillet=0.05), 0.11, []


def suppressor_hard(q):
    sg = S(q, 26, 120)
    prof = [(1006.0, 0.0), (1006.0, 8.4), (1007.0, 9.3), (1018.4, 9.3), (1019.0, 8.9), (1037.0, 8.9), (1038.0, 9.1), (1119.0, 9.1), (1121.0, 7.3), (1121.0, 5.4),
            (1112.0, 5.4), (1040.0, 5.4), (1039.0, 3.9), (1024.0, 3.9), (1024.0, 0.0)]
    o = core.lathe("suppressor", prof, sg, "y")
    cuts = []
    for a in (90.0, 30.0, -30.0, 150.0, 210.0):
        s = xprism("_slot", core.rounded([(1045.0, 3.0), (1052.0, 12.0), (1110.0, 12.0), (1117.0, 3.0)], 2), -1.7, 1.7)
        s.data.transform(core.Matrix.Rotation(math.radians(a - 90.0), 4, "Y").inverted())
        cuts.append(s)
    core.boolean(o, [core.join(cuts, "_slots")])
    n = S(q, 3, 10)
    # the front sight's bridge over the castle nut, and the lug under it
    top = xprism("_top", core.rounded([(1017.6, 6.0), (1017.6, 13.6), (1019.4, 14.4), (1019.4, 20.4), (1037.6, 20.4), (1037.6, 14.2), (1038.4, 13.6), (1038.4, 6.0)], 1), -8.2, 8.2)
    low = xprism("_low", [(1015.2, -6.0), (1015.2, -12.8), (1038.4, -12.8), (1038.4, -6.0)], -7.4, 7.4)
    lug = xprism("_lug", core.rounded([(1016.8, -11.0), (1016.8, -15.6, R(q, 1.0)), (1019.0, -18.0, R(q, 1.0)), (1016.0, -20.0, R(q, 1.0)), (1016.0, -23.2), (1031.8, -23.2), (1031.8, -11.0)], n), -4.6, 4.6)
    bridge = core.union("_bridge", [top, low, lug])
    core.boolean(bridge, [core.box("_gap", -20.0, 20.0, 1023.4, 1034.2, -9.9, 9.9)])
    core.boolean(o, [bridge], "UNION")
    return o


def suppressor_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.5), 0.4)
    cuts = [core.lathe("_sg", [(1012.6, 8.9), (1012.6, 11.0), (1013.2, 11.0), (1013.2, 8.9)], 96, "y")]
    return H.subtract(e, H.mesh(cuts), fillet=0.1), 0.16, []


def nut_hard(q):
    """The castle nut that holds the suppressor, in its window."""
    return core.lathe("nut", [(1023.8, 0.0), (1023.8, 8.8), (1024.4, 9.4), (1033.2, 9.4), (1033.8, 8.8), (1033.8, 0.0)], S(q, 22, 112), "y")


def nut_high(o):
    e = H.edge_break(H.mesh(o), 0.3)
    cuts = []
    for sgn in (1.0, -1.0):
        for k in range(34):
            a0 = 2 * math.pi * k / 34
            pts = [(9.6 * math.cos(a0 + sgn * t), 1024.6 + 8.4 * u, 9.6 * math.sin(a0 + sgn * t)) for u, t in ((0.0, 0.0), (0.5, 0.42), (1.0, 0.84))]
            cuts += [rod("_nk", pts[i], pts[i + 1], 0.42, 6) for i in range(2)]
    return H.subtract(e, H.mesh(cuts), fillet=0.05), 0.11, []


def front_sight_hard(q):
    """The dovetailed front sight: the blade between two ears that lean outwards."""
    n = S(q, 3, 12)
    base = xprism("front_sight", core.rounded([(1020.6, 19.6), (1020.6, 21.6), (1036.6, 21.6), (1036.6, 19.6)], 1), -7.0, 7.0)

    def ear():
        side = xprism("_ear", core.rounded([(1021.2, 20.4), (1021.2, 27.0), (1023.2, 31.0, 3.0), (1028.0, 32.4, 5.0), (1034.2, 32.0, 2.4), (1035.2, 28.0), (1035.6, 20.4)], n), 0.0, 14.0)
        lean = core.prism("_lean", [(4.6, 20.0), (7.0, 20.0), (8.9, 33.0), (6.9, 33.0)], 1015.0, 1040.0, "y")
        return core.intersect("_ear", [side, lean])
    ears = both_sides(ear, "_ears")
    blade = xprism("_blade", core.rounded([(1024.6, 20.6), (POST_X, SIGHT_Z), (POST_X + 3.4, SIGHT_Z), (1033.6, 20.6)], 1), -1.05, 1.05)
    return core.union("front_sight", [base, ears, blade])


def front_sight_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.3), 0.3)
    return e, 0.07, []


# ============================================================================= the part table

ROOT = "TallowDMR_LOD0"


def Part(name, node, hard, high, parent=ROOT, **kw):
    return PK.Part(name, node, hard, high, parent, **kw)


PARTS = [
    Part("receiver", ROOT, receiver_hard, receiver_high, parent=None, chamfer=0.6),
    Part("stock", "Stock", stock_hard, stock_high, chamfer=0.0, density="mid"),
    Part("buttplate", "ButtPlate", plate_hard, plate_high, chamfer=0.0, density="low"),
    Part("swivels", "SlingSwivels", swivels_hard, small_high(1.1, 0.12), chamfer=0.8, density="low"),
    Part("escutcheon", "LinerScrews", escutcheon_hard, None, chamfer=0.0, density="low", sdf=False),
    Part("lock", "BoltLock", lock_hard, lock_high, chamfer=0.4, density="mid"),
    Part("guide", "ClipGuide", guide_hard, small_high(0.5, 0.1), chamfer=0.4),
    Part("bolt_carrier", "Bolt", bolt_hard, bolt_high, chamfer=0.3),
    Part("oprod", "OperatingRod", oprod_hard, oprod_high, parent="Bolt", chamfer=0.6, density="mid"),
    Part("rear_sight", "RearSight", rear_sight_hard, rear_sight_high, chamfer=0.5),
    Part("knobs", "SightKnobs", knobs_hard, knobs_high, chamfer=0.3),
    Part("aperture", "Aperture", aperture_hard, small_high(0.25, 0.06), chamfer=0.3),
    Part("magazine", "Magazine", magazine_hard, magazine_high, chamfer=0.5, density="mid"),
    Part("round", "TopRound", round_hard, None, parent="Magazine", chamfer=0.0, density="low", sdf=False),
    Part("guard", "TriggerGuard", guard_hard, small_high(0.7, 0.18), chamfer=0.5, density="low"),
    Part("trigger", "Trigger", trigger_hard, small_high(0.8), chamfer=0.6, density="low"),
    Part("mag_release", "MagazineCatch", catch_hard, small_high(0.5, 0.12), chamfer=0.4, density="low"),
    Part("handguard", "Handguard", handguard_hard, handguard_high, chamfer=0.0),
    Part("bands", "Bands", bands_hard, bands_high, chamfer=0.4, angle=40.0),
    Part("barrel", "Barrel", barrel_hard, None, chamfer=0.0, density="mid", sdf=False),
    Part("gas", "GasCylinder", gas_hard, gas_high, chamfer=0.4, density="mid"),
    Part("gaslock", "GasCylinderLock", gaslock_hard, gaslock_high, chamfer=0.3, density="mid"),
    Part("suppressor", "FlashSuppressor", suppressor_hard, suppressor_high, chamfer=0.35, density="mid"),
    Part("nut", "CastleNut", nut_hard, nut_high, chamfer=0.0, density="mid"),
    Part("front_sight", "FrontSight", front_sight_hard, front_sight_high, chamfer=0.25),
]
BY_NAME = {p.name: p for p in PARTS}

# Moving parts (rig.json "parts"): pivot and axis in the pack frame (X, Y, Z mm) / pack axes; partbuild.py
# turns them into Unity model space. travel in mm (slide) or degrees (rotate).
RIG = {
    "bolt_carrier": {"move": "slide", "pivot": (440.0, 0.0, 0.0), "axis": (-1, 0, 0), "travel": BOLT_TRAVEL,
                     "note": "the bolt; the operating rod and its handle are its child and run with it on every shot"},
    "trigger": {"move": "rotate", "pivot": (TRIGGER_PIVOT[0], 0.0, TRIGGER_PIVOT[1]), "axis": (0, 1, 0), "travel": 8.0,
                "note": "+8 deg about +Y (pack right) swings the blade rearward"},
    "magazine": {"move": "slide", "pivot": (433.0, 0.0, -40.0), "axis": (MAG_AXIS[0], 0, MAG_AXIS[1]), "travel": 140.0,
                 "note": "straight down along its own rake"},
    "mag_release": {"move": "rotate", "pivot": (396.0, 0.0, -60.0), "axis": (0, 1, 0), "travel": 14.0, "note": "the lever pushed forward to free the magazine"},
}

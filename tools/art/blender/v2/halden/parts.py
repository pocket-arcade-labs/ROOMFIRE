"""
HaldenPDW4 v2 (the MP5A3-pattern submachine gun): every part as one hard solid at a segment level q, from
which the low poly (q = 1) and the high poly (q = 3) both come (partkit.py, partbuild.py).

Frame: the part kit's, millimetres, x right, y forward (pack X, 0 at the butt), z up from the bore.
Measures: docs/art/reference/HaldenPDW4/dimensions.json and the right-side photo it was measured on; every
(X, Z) below was read off that photo with the pack's registration (0.59 mm a source pixel, soft edges about
+-1 mm). The left side (cocking handle, slot, latch side of the magazine well) and the trigger group's
details are from the pack's two other photos. No photo shows the gun from the front or from above: widths
come from the pack's width table. The slotted flash hider over the three-lug muzzle is not in the photos: a
real accessory of that barrel, there since DECISIONS 105's review so the muzzle shows past the hand at the hip.
"""
import math

import numpy as np

import hp_sdf as H
import partkit as PK
from kit import core
from partkit import R, S, both_sides, curve, rod, small_high, xprism, yloft

# ----------------------------------------------------------------------------- measures (pack frame, mm)
REC0, REC1 = 256.0, 480.0      # receiver: rear (inside the end cap) and front
TUBE_Z, TUBE_R = 29.0, 8.5     # cocking tube
BARREL_END = 676.0             # the bare muzzle of the photo, inside the flash hider
MUZZLE = 735.0                 # the flash hider's face
PORT = (383.0, 421.0, 12.6, 30.0)
SIGHT_Z = 54.3
DRUM_X, POST_X = 293.6, 630.5
TRIGGER_PIVOT = (343.0, -52.0)
BOLT_TRAVEL = 74.0
CHARGE_X, CHARGE_TRAVEL = 548.0, 60.0      # the two photos put it at 542 (right) and 554 (left)
SELECTOR = (328.4, -36.0)
MAG_AXIS = (0.375, -0.927)     # the direction the magazine leaves in (X, Z), 22 degrees from the vertical


def half(points):
    """A closed section from its right half, listed from the top centre down to the bottom centre."""
    right = [(x, z) for x, z in points]
    left = [(-x, z) for x, z in points if x > 1e-6]
    return right + left[::-1]


# ============================================================================= receiver

# the pressed section: rounded top channel, the claw-mount recess, the shoulder, the flat side, the groove
# the stock's strut runs in, the rolled lower edge
SEC_A = [(0.0, 39.8), (5.4, 39.5), (8.6, 38.5), (11.0, 36.6), (12.3, 33.9), (12.3, 33.2), (10.9, 32.4), (10.9, 26.9), (12.9, 25.5),
         (14.9, 23.7), (15.9, 21.4), (16.0, 11.0), (15.6, 9.8), (12.7, 9.0), (12.7, 1.3), (15.6, 0.4), (16.4, -2.2), (16.4, -8.0),
         (15.0, -11.6), (12.0, -13.5), (0.0, -13.6)]
# the same without the groove (ahead of X 422)
SEC_F = SEC_A[:12] + [(16.1, 9.8), (16.2, 8.6), (16.3, 1.6), (16.35, 0.4)] + SEC_A[16:]
# the barrel trunnion's sleeve
SEC_T = [(0.0, 39.8), (5.4, 39.5), (8.6, 38.5), (11.0, 36.6), (12.3, 33.9), (12.3, 33.0), (11.7, 31.6), (11.7, 27.2), (12.9, 25.5),
         (15.0, 23.4), (16.6, 20.4), (17.7, 12.0), (17.9, 10.0), (18.0, 8.0), (18.0, 1.4), (17.8, -1.0), (17.4, -4.4), (15.9, -9.4),
         (12.4, -14.6), (7.4, -17.6), (0.0, -18.4)]


def receiver_hard(q):
    secs = [(REC0, SEC_A), (421.6, SEC_A), (422.4, SEC_F), (445.0, SEC_F), (449.6, SEC_T), (REC1, SEC_T)]
    o = yloft("receiver", [(y, half(s)) for y, s in secs])
    n = S(q, 3, 10)
    # the claw-mount lugs in the recess, and the rib on top
    lugs = []
    for a, b in ((361.0, 378.0), (431.4, 457.6)):
        lugs += [core.box("_lugR", 9.0, 12.6, a, b, 27.2, 33.0), core.box("_lugL", -12.6, -9.0, a, b, 27.2, 33.0)]
    lugs.append(core.prism("_rib", core.rrect(-4.2, 4.2, 358.4, 379.6, 1.6, n), 37.0, 41.0, "z"))
    core.boolean(o, [core.join(lugs, "_lugs")], "UNION")
    # the magazine well and its flared lip, down along the magazine's own rake
    well = xprism("_well", [(402.6, -10.0), (444.0, -10.0), (444.2, -16.0), (446.2, -44.6), (411.0, -57.6)], -14.4, 14.4)
    lip = xprism("_lip", [(446.0, -43.0), (447.7, -45.6), (446.6, -47.2), (413.2, -59.6), (411.2, -58.9), (411.0, -55.9)], -15.8, 15.8)
    core.boolean(o, [core.union("_well", [well, lip])], "UNION")
    # inside: the bolt's way behind the port, the port itself, the magazine's shaft
    way = half([(0.0, 38.0), (6.4, 37.8), (9.4, 36.0), (10.6, 33.6), (9.4, 32.2), (9.4, 27.4), (11.6, 25.2), (13.6, 22.8), (14.4, 20.8),
                (14.4, 11.4), (0.0, 11.3)])
    shaft = xprism("_shaft", [(405.4, 12.0), (438.2, 12.0), (438.2, -20.0), (450.6, -70.0), (416.8, -70.0), (405.4, -20.0)], -12.4, 12.4)
    core.boolean(o, [core.prism("_way", way, 318.0, 444.0, "y"), shaft,
                     xprism("_port", core.rrect(PORT[0], PORT[1], PORT[2], PORT[3], 4.6, S(q, 4, 12)), 8.0, 24.0)])
    return o


def receiver_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.7), 0.55)
    adds, cuts = [], []
    for side in (1.0, -1.0):
        for x, z, r, h in ((355.6, 18.0, 2.1, 0.55), (371.0, 18.0, 2.1, 0.55)):      # the rivets of the ejector's plate
            adds.append(core.lathe("_rivet", [(side * 15.0, 0.0), (side * 15.0, r), (side * (16.0 + 0.3 * h), r), (side * (16.0 + h), 0.6 * r),
                                              (side * (16.0 + h), 0.0)], 40, "x", (x, z)))
        # the trunnion's pin in its dimple, the hole ahead of it, a spot weld
        cuts.append(core.lathe("_dim", [(side * 17.2, 0.0), (side * 17.2, 2.6), (side * 19.0, 4.2), (side * 19.0, 0.0)], 48, "x", (441.6, 4.2)))
        adds.append(core.lathe("_pin", [(side * 14.0, 0.0), (side * 14.0, 2.3), (side * 17.3, 2.3), (side * 18.2, 1.4), (side * 18.2, 0.0)], 40, "x", (441.6, 4.2)))
        cuts.append(xprism("_hole", core.stadium(-2.7, 2.7, 0.0, 4.6, 12), side * 12.0, side * 20.0))
        cuts[-1].data.transform(core.frame_matrix((0.0, 473.0, -9.0), (0.0, 0.0, 1.0)))
        cuts.append(core.lathe("_weld", [(side * 16.55, 1.9), (side * 19.0, 1.9), (side * 19.0, 2.5), (side * 16.55, 2.5)], 40, "x", (470.0, 16.2)))
        # the magazine well's pressed panel
        cuts.append(xprism("_panel", core.rounded([(410.4, -20.0, 3.0), (437.6, -20.0, 3.0), (438.4, -37.4, 4.0), (419.0, -44.0, 4.0)], 10),
                           side * 13.6, side * 20.0))
    return H.subtract(H.union(e, H.mesh(adds), fillet=0.5), H.edge_break(H.mesh(cuts), 0.3), fillet=0.55), 0.2, []


# ============================================================================= end cap, stock


def endcap_hard(q):
    n = S(q, 3, 10)
    upper = xprism("endcap", core.rounded([(212.0, 4.0), (212.0, 18.2), (225.4, 41.3, R(q, 1.2)), (257.6, 41.6), (257.6, 4.0)], n), -22.0, 22.0)
    arch = core.prism("_arch", core.rounded([(0.0, 41.6), (9.6, 41.6, 9.0), (14.6, 32.0, 8.0), (17.8, 23.0, 5.0), (18.0, 0.0), (-18.0, 0.0),
                                             (-17.8, 23.0, 5.0), (-14.6, 32.0, 8.0), (-9.6, 41.6, 9.0)], S(q, 5, 20)), 200.0, 270.0, "y")
    core.intersect("endcap", [upper, arch])
    cut = [core.prism("_rec%d" % s, [(s * 14.2, 238.2), (s * 14.2, 256.0), (s * 24.0, 256.0), (s * 24.0, 233.0)], 18.8, 31.4, "z") for s in (1, -1)]
    core.boolean(upper, cut)
    low = core.prism("_low", core.rounded([(-20.6, -12.6, 3.0), (20.6, -12.6, 3.0), (20.6, 9.8, 2.0), (-20.6, 9.8, 2.0)], n), 211.0, 258.0, "y")
    lug = xprism("_lug", core.rounded([(212.0, -9.0), (257.2, -9.0), (256.8, -33.0, 1.6), (225.6, -33.2, 3.0), (212.0, -12.8)], n), -12.6, 12.6)
    core.boolean(upper, [low, lug], "UNION")
    core.boolean(upper, [core.lathe("_tube", [(186.4, 0.0), (186.4, 9.0), (190.4, 13.0), (213.0, 13.0), (213.0, 0.0)] if q <= 1 else
                                    [(186.4, 0.0), (186.4, 9.0)] + [(190.4 - 4.0 * math.cos(a), 9.0 + 4.0 * math.sin(a)) for a in np.linspace(0.1, math.pi / 2, 12)] + [(213.0, 13.0), (213.0, 0.0)],
                                    S(q, 18, 96), "y", (0.0, 2.0))], "UNION")
    return upper


def endcap_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.7), 0.6)
    # the seam between the cap and its strut housing
    seam = [core.box("_s%d" % s, *sorted((s * 17.4, s * 24.0)), 225.0, 225.6, -14.0, 24.0) for s in (1, -1)]
    return H.subtract(e, H.mesh(seam), fillet=0.15), 0.22, []


def lever_hard(q):
    """The lever that lets the stock slide, under the end cap."""
    return xprism("lever", core.rounded([(205.2, -9.6), (213.0, -9.6), (221.4, -26.0, 3.0), (222.4, -34.0, 3.0), (218.6, -37.4, 3.0), (209.0, -37.4, 3.0),
                                         (205.4, -31.0, 3.0)], S(q, 3, 10)), -8.6, 8.6)


def lever_high(o):
    e = H.edge_break(H.mesh(o), 0.9)
    cuts = [rod("_g%d" % k, (-12.0, 205.0, z), (12.0, 205.0, z), 0.55, 14) for k, z in enumerate((-25.6, -28.0, -30.4))]
    return H.subtract(e, H.mesh(cuts), fillet=0.15), 0.15, []


def struts_hard(q):
    def strut():
        return core.prism("_strut", core.rounded([(16.2, -10.4, R(q, 1.2)), (19.6, -10.4, R(q, 1.2)), (19.6, 7.5, R(q, 1.2)), (16.2, 7.5, R(q, 1.2))], S(q, 1, 8)),
                          30.0, 236.0, "y")
    return both_sides(strut, "struts")


def butt_hard(q):
    n = S(q, 3, 12)
    side = core.rounded([(7.6, 18.6, 4.0), (18.6, 25.4, 5.0), (36.0, 20.6, 8.0), (36.0, -12.0, 3.0), (29.4, -20.0, 8.0), (30.4, -34.0, 14.0), (26.6, -55.0, 14.0),
                         (21.6, -80.0, 8.0), (16.6, -92.0, 7.0), (6.0, -92.2, 7.0), (-0.6, -80.0, 10.0), (3.8, -58.0, 14.0), (7.0, -30.0, 14.0), (6.2, 10.0, 8.0)], n)
    front = core.rounded([(-14.0, 26.0, 5.0), (-21.4, 18.0, 6.0), (-21.4, -10.0, 8.0), (-15.6, -26.0, 14.0), (-14.0, -60.0, 14.0), (-13.0, -94.0, 9.0),
                          (13.0, -94.0, 9.0), (14.0, -60.0, 14.0), (15.6, -26.0, 14.0), (21.4, -10.0, 8.0), (21.4, 18.0, 6.0), (14.0, 26.0, 5.0)], n)
    o = H.profile_body("butt", side=side, front=front)
    web = xprism("_web", core.rounded([(28.0, 21.0), (47.4, 18.2, 2.4), (51.4, 7.4, 2.0), (49.4, -9.6, 2.0), (36.4, -10.2, 4.0), (33.0, -26.0, 4.0), (24.0, -34.0)], n), -13.2, 13.2)
    eye = core.rounded([(40.2, 7.2, 2.0), (47.0, 7.2, 1.5), (45.4, 14.0, 3.0), (40.2, 14.0, 3.0)], n)
    core.boolean(web, [xprism("_eye1", eye, 5.0, 20.0), xprism("_eye2", eye, -20.0, -5.0)])
    core.boolean(o, [web], "UNION")
    return o


def butt_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 1.6), 1.5)
    # the rubber face's moulded grooves
    cuts = []
    for k in range(13):
        z = -20.0 - 5.0 * k
        x = float(np.interp(-z, [10.0, 30.0, 58.0, 80.0, 92.0], [6.3, 6.6, 4.2, 0.2, 3.0]))
        cuts.append(rod("_bg", (-30.0, x - 0.4, z), (30.0, x - 0.4, z), 0.9, 14))
    return H.subtract(e, H.mesh(cuts), fillet=0.3), 0.3, []


# ============================================================================= trigger group: housing, grip, guard

# the grip's slices, foot to top: rear point, front point (X, Z) and half width. They turn from the foot's
# rake to level, so the foot is a slice of its own and no plane has to cut across the loft
GRIP = [((239.4, -129.4), (287.0, -157.6), 16.0), ((247.8, -115.6), (290.6, -142.0), 15.9), ((257.2, -101.2), (297.4, -126.8), 15.6), ((266.6, -86.6), (304.4, -111.0), 15.3),
        ((274.4, -74.8), (311.8, -97.2), 15.0), ((280.6, -65.4), (317.6, -86.0), 14.9), ((283.6, -57.4), (322.4, -72.0), 15.0), ((282.4, -50.0), (327.6, -58.6), 15.2),
        ((277.8, -42.4), (338.0, -46.0), 15.4), ((270.0, -37.4), (344.0, -38.0), 15.6)]


def grip_loft(q):
    """Skin through the grip's slices: fuller at the back of the hand, narrower at the finger side."""
    n = S(q, 16, 96)
    t = np.arange(len(GRIP), dtype=float)
    cols = [curve([(a, v) for a, v in zip(t, col)]) for col in
            ([g[0][0] for g in GRIP], [g[0][1] for g in GRIP], [g[1][0] for g in GRIP], [g[1][1] for g in GRIP], [g[2] for g in GRIP])]
    verts, faces = [], []
    levels = t if q <= 1 else np.linspace(0.0, t[-1], 72)
    for lv in levels:
        xr, zr, xf, zf, w = (c(lv) for c in cols)
        for k in range(n):
            a = 2 * math.pi * k / n
            ca, sa = math.cos(a), math.sin(a)
            u = math.copysign(abs(sa) ** (2.0 / (2.1 if sa > 0 else 2.7)), sa)          # -1 rear .. +1 front
            x = w * math.copysign(abs(ca) ** (2.0 / 2.7), ca) * (1.0 - 0.10 * max(sa, 0.0))
            verts.append((x, xr + (xf - xr) * (u + 1.0) / 2.0, zr + (zf - zr) * (u + 1.0) / 2.0))
    m = len(levels)
    for i in range(m - 1):
        for k in range(n):
            j = (k + 1) % n
            faces.append((i * n + k, i * n + j, (i + 1) * n + j, (i + 1) * n + k))
    faces.append(tuple(range(n))[::-1])
    faces.append(tuple(range((m - 1) * n, m * n)))
    o = core.from_pydata("_grip", verts, faces)
    core.clean(o, dissolve_deg=0.0)
    return o


def lower_hard(q):
    n = S(q, 3, 12)
    box = xprism("lower", core.rounded([(257.4, -13.4), (402.6, -13.4), (411.0, -58.4, R(q, 1.2)), (405.0, -60.4), (297.0, -60.0, 6.0), (287.6, -53.4, 8.0),
                                        (280.4, -40.6, 8.0), (270.0, -36.4, 6.0), (257.4, -35.8, R(q, 1.0))], n), -16.6, 16.6)
    toe = core.prism("_toe", core.rrect(-9.6, 9.6, 278.0, 290.6, 3.0, S(q, 3, 10)), -153.6, -148.4, "z")
    grip = core.union("_grip", [grip_loft(q), toe])
    guard = core.rounded([(306.0, -62.0), (314.0, -95.8, 4.0), (322.4, -94.4, 6.0), (334.6, -100.2, 7.0), (364.4, -100.3, 7.0), (371.8, -97.0, 6.0), (375.4, -90.4, 6.0),
                          (383.8, -69.4, 7.0), (388.8, -63.6, 6.0), (398.0, -59.0), (398.0, -50.0), (306.0, -50.0)], n)
    hole = core.rounded([(327.0, -61.8, 3.0), (376.6, -61.8, 3.0), (379.0, -67.4, 3.0), (370.2, -92.2, 4.0), (363.6, -96.0, 5.0), (335.0, -96.0, 5.0),
                         (322.0, -89.6, 3.0), (320.4, -84.0, 3.0)], n)
    band = PK.side_solid("_guard", [guard, hole], -5.2, 5.2)
    core.boolean(box, [grip, band], "UNION")
    # the button's recess on the right, open to the front; the trigger's slot
    pocket = xprism("_pocket", core.rounded([(393.4, -28.0, 2.5), (420.0, -28.0), (420.0, -50.0), (407.0, -49.6, 5.0), (399.4, -46.6, 6.0), (393.4, -41.4, 5.0)], n), 12.6, 22.0)
    core.boolean(box, [pocket, core.box("_tslot", -4.4, 4.4, 334.0, 353.4, -66.0, -48.0)])
    return box


def lower_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 1.3), 0.9)
    seam = []
    for s in (1, -1):               # the moulding line at the front of the side plate
        seam.append(core.box("_sm%d" % s, *sorted((s * 16.25, s * 22.0)), 383.0, 383.7, -62.0, -10.0))
    return H.subtract(e, H.mesh(seam), fillet=0.2), 0.25, []


def trigger_hard(q):
    n = S(q, 4, 12)
    pts = [(337.0, -50.0), (351.6, -50.0), (351.2, -61.0, 5.0), (346.6, -69.6, 8.0), (345.2, -77.6, 10.0), (346.8, -85.6, 8.0), (351.0, -91.6, 0.7), (349.2, -93.0, 0.7),
           (342.6, -87.2, 8.0), (338.7, -77.6, 10.0), (338.0, -67.0, 10.0)]
    return xprism("trigger", core.rounded([(p[0], p[1], R(q, p[2]) if len(p) > 2 else 0.0) for p in pts], n), -3.8, 3.8)


def selector_outline(q, grow=0.0):
    """The lever's drop shape: round the pivot, tapering to its tip up and back."""
    (cx, cz), r0 = (SELECTOR[0], SELECTOR[1] - 0.8), 8.7 + grow
    (tx, tz), r1 = (313.0, -18.4), 3.3 + grow
    d = math.hypot(tx - cx, tz - cz)
    base = math.atan2(tz - cz, tx - cx)
    off = math.acos((r0 - r1) / d)
    n0, n1 = S(q, 12, 48), S(q, 4, 16)
    big = [(cx + r0 * math.cos(a), cz + r0 * math.sin(a)) for a in np.linspace(base + off, base + 2 * math.pi - off, n0 + 1)]
    tip = [(tx + r1 * math.cos(a), tz + r1 * math.sin(a)) for a in np.linspace(base - off, base + off, n1 + 1)]
    return big + tip


def selector_hard(q):
    def one():
        body = xprism("_sel", selector_outline(q), 16.8, 22.4)
        hub = core.cylinder("_hub", 6.0, 14.0, 17.4, S(q, 12, 48), "x", SELECTOR)
        return core.union("_sel", [body, hub])
    return both_sides(one, "selector")


def selector_high(o):
    e = H.edge_break(H.mesh(o), 1.3)
    a = math.atan2(-18.4 - SELECTOR[1] + 0.8, 313.0 - SELECTOR[0]) + math.pi       # the index line, away from the tip
    line = []
    for s in (1, -1):
        p = [(SELECTOR[0] + r * math.cos(a + 0.42), SELECTOR[1] - 0.8 + r * math.sin(a + 0.42)) for r in (1.0, 7.4)]
        line.append(rod("_ix%d" % s, (s * 22.6, p[0][0], p[0][1]), (s * 22.6, p[1][0], p[1][1]), 0.6, 16))
    return H.subtract(e, H.mesh(line), fillet=0.08), 0.1, []


def pins_hard(q):
    """The two push pins that hold the trigger group, seen on both sides."""
    objs = []
    for s in (1, -1):
        objs.append(core.lathe("_rp", [(s * 12.0, 0.0), (s * 12.0, 7.3), (s * 13.6, 7.3), (s * 14.0, 6.8), (s * 14.0, 4.6), (s * 14.9, 4.4), (s * 15.4, 3.9), (s * 15.4, 0.0)],
                               S(q, 14, 64), "x", (245.0, -22.4)))
        objs.append(core.lathe("_fp", [(s * 15.0, 0.0), (s * 15.0, 3.7), (s * 17.5, 3.7), (s * 18.0, 3.2), (s * 18.0, 0.0)], S(q, 12, 56), "x", (401.2, -53.6)))
    return core.join(objs, "pins")


def pins_high(o):
    e = H.edge_break(H.mesh(o), 0.25)
    cuts = []
    for s in (1, -1):               # the spring's slot across each head and its hollow centre
        cuts += [core.cylinder("_c1", 1.7, *sorted((s * 14.2, s * 17.0)), 32, "x", (245.0, -22.4)), core.cylinder("_c2", 1.4, *sorted((s * 16.6, s * 20.0)), 32, "x", (401.2, -53.6)),
                 rod("_c3", (s * 15.6, 245.0, -22.4), (s * 15.6, 251.0, -25.6), 0.75, 16), rod("_c4", (s * 18.2, 401.2, -53.6), (s * 18.2, 406.0, -56.4), 0.65, 16)]
    return H.subtract(e, H.mesh(cuts), fillet=0.1), 0.09, []


def button_hard(q):
    """The magazine release button, right side."""
    return core.lathe("button", [(9.0, 0.0), (9.0, 5.3), (17.7, 5.3), (18.3, 4.7), (18.3, 0.0)], S(q, 16, 72), "x", (401.8, -37.0))


def button_high(o):
    e = H.edge_break(H.mesh(o), 0.2)
    rings = [core.lathe("_br%d" % k, [(18.05, r - 0.28), (19.0, r - 0.28), (19.0, r + 0.28), (18.05, r + 0.28)], 64, "x", (401.8, -37.0)) for k, r in enumerate((1.9, 3.0, 4.1))]
    return H.subtract(e, H.mesh(rings + [core.cylinder("_bh", 0.8, 16.0, 20.0, 24, "x", (401.8, -37.0))]), fillet=0.06), 0.07, []


def paddle_hard(q):
    return xprism("paddle", core.rounded([(399.0, -55.0), (404.6, -55.0), (404.0, -66.0, 4.0), (400.8, -76.6, 1.9), (395.8, -78.2, 1.9), (396.6, -72.6, 3.0), (399.4, -65.0, 4.0)], S(q, 3, 10)),
                  -6.4, 6.4)


# ============================================================================= magazine

MAG_REAR = curve([(-206.0, 467.0), (-185.0, 455.8), (-160.0, 444.6), (-125.0, 432.0), (-90.0, 421.4), (-60.0, 413.4), (-20.0, 406.2), (0.0, 406.2), (8.0, 406.2)])
MAG_FRONT = curve([(-206.0, 503.0), (-190.0, 494.0), (-155.0, 477.4), (-115.0, 462.6), (-80.0, 451.8), (-53.0, 444.2), (-20.0, 437.2), (0.0, 436.6), (8.0, 436.6)])
MAG_RIB = 7.2                  # depth of the narrower rib along the magazine's front


def mag_section(z, n):
    r, f = MAG_REAR(z), MAG_FRONT(z)
    m = f - MAG_RIB
    w, wr = 11.8, 8.0
    return [(-w + 1.6, r), (w - 1.6, r), (w, r + 1.6), (w, m - 1.0), (w - 1.0, m), (wr, m + 0.5), (wr, f - 1.8), (wr - 1.8, f),
            (-wr + 1.8, f), (-wr, f - 1.8), (-wr, m + 0.5), (-w + 1.0, m), (-w, m - 1.0), (-w, r + 1.6)]


def magazine_hard(q):
    zs = [-208.0, -190.0, -170.0, -148.0, -126.0, -104.0, -82.0, -58.0, -20.0, 8.0] if q <= 1 else np.arange(-208.0, 8.01, 3.0).tolist()
    body = core.loft("magazine", [(z, mag_section(z, 0)) for z in zs])
    base = xprism("_mbase", [(440.0, -240.0), (466.2, -204.6), (520.0, -171.3), (520.0, -240.0)], -30.0, 30.0)
    top = xprism("_mtop", [(400.0, 4.0), (428.0, 6.4), (440.0, 3.0), (440.0, 30.0), (400.0, 30.0)], -30.0, 30.0)
    core.boolean(body, [base, top, core.box("_mouth", -5.2, 5.2, 408.0, 433.4, -6.0, 20.0)])
    plate = xprism("_mplate", [(465.6, -203.4), (467.0, -206.2), (496.6, -188.0), (495.0, -185.3)], -12.6, 12.6)
    return core.union("magazine", [body, plate])


def magazine_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.6), 0.55)
    # the crease pressed along each side, following the curve
    cuts = []
    zs = np.linspace(-186.0, -66.0, 17)
    for s in (1, -1):
        pts = [(s * 12.35, 0.56 * MAG_FRONT(z) + 0.44 * MAG_REAR(z), z) for z in zs]
        cuts += [rod("_cr", a, b, 0.95, 14) for a, b in zip(pts, pts[1:])]
    return H.subtract(e, H.mesh(cuts), fillet=0.3), 0.22, []


def round_hard(q):
    """The cartridge at the magazine's mouth: seen while the magazine is out."""
    prof = [(-11.0, 0.0), (-11.0, 4.6), (-9.8, 4.6), (-9.4, 4.1), (-8.8, 4.9), (8.2, 4.8), (8.3, 4.45), (12.0, 4.0), (15.6, 2.6), (17.6, 1.0), (17.9, 0.0)]
    o = core.lathe("round", prof, S(q, 12, 64), "y")
    core.place(o, (0.0, 419.0, 1.4), (0.0, 0.0, 1.0))
    return o


# ============================================================================= bolt, cocking handle, tube


def bolt_hard(q):
    """The bolt carrier behind the port: a round body with its flat right side."""
    o = core.prism("bolt", half([(0.0, 22.6), (5.6, 21.9), (9.8, 19.6), (12.4, 16.6), (12.6, 13.2), (12.6, 12.2), (0.0, 12.2)]), 336.0, 436.0, "y")
    core.boolean(o, [core.prism("_ext", core.rrect(9.6, 14.0, 398.0, 424.0, 1.6, S(q, 2, 8)), 15.0, 18.6, "z")])
    return o


CH = math.radians(10.0)        # the handle leaves the tube this far above the horizontal, to the left


def ch_point(r, y, side=0.0):
    """A point r out from the tube's axis along the handle's direction, `side` across it."""
    return (-r * math.cos(CH) + side * math.sin(CH), y, TUBE_Z + r * math.sin(CH) + side * math.cos(CH))


def cocktube_hard(q):
    sg = S(q, 20, 112)
    prof = [(478.0, 0.0), (478.0, 9.3), (503.6, 9.3), (504.4, TUBE_R), (600.6, TUBE_R), (601.2, 8.9), (606.6, 8.9), (607.2, 7.8), (626.0, 7.8), (626.0, 0.0)]
    o = core.lathe("cocktube", prof, sg, "y", (0.0, TUBE_Z))
    # the slot the handle runs in, with the notch it is turned up into at the back
    slot = core.box("_slot", -14.0, -4.6, 482.0, 566.0, -3.7, 3.7)
    notch = core.box("_notch", -14.0, -3.4, 482.0, 490.4, -1.0, 8.6)
    cut = core.union("_slot", [slot, notch])
    cut.data.transform(core.Matrix.Rotation(-CH, 4, "Y"))
    cut.data.transform(core.Matrix.Translation((0.0, 0.0, TUBE_Z)))
    core.boolean(o, [cut])
    return o


def cocktube_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.3), 0.35)
    cuts = [core.prism("_ov", core.stadium(-3.0, 3.0, 0.0, 4.4, 14), 34.0, 44.0, "z"), rod("_cp", (0.0, 613.6, TUBE_Z), (14.0, 613.6, TUBE_Z + 5.4), 1.7, 32),
            rod("_cp2", (0.0, 613.6, TUBE_Z), (-14.0, 613.6, TUBE_Z + 5.4), 1.7, 32)]
    cuts[0].data.transform(core.Matrix.Translation((4.6, 494.6, 0.0)) @ core.Matrix.Rotation(math.pi / 2, 4, "Z"))
    return H.subtract(e, H.mesh(cuts), fillet=0.2), 0.16, []


def charging_hard(q):
    """The cocking handle: a stem out of the slot and the checkered knob, left side."""
    y = CHARGE_X
    stem = rod("charging", ch_point(3.0, y), ch_point(20.0, y), 3.1, S(q, 10, 48))
    neck = rod("_cneck", ch_point(16.0, y), ch_point(19.4, y), 5.4, S(q, 12, 56))
    knob = core.prism("_knob", core.rounded([(-8.6, -7.0, 4.0), (8.6, -7.0, 4.0), (8.6, 7.2, 5.0), (-8.6, 7.2, 5.0)], S(q, 3, 12)), 0.0, 8.8, "z")
    knob.data.transform(core.frame_matrix(ch_point(19.0, y), (-math.cos(CH), 0.0, math.sin(CH)), (0.0, 1.0, 0.0)))
    return core.union("charging", [stem, neck, knob])


def charging_high(o):
    e = H.edge_break(H.mesh(o), 1.3)
    cuts = []
    a = ch_point(28.05, CHARGE_X)
    for k in range(-7, 8):          # the checkering on its end
        for sgn in (1.0, -1.0):
            d = 2.0 * k
            p = [ch_point(28.05, CHARGE_X + d * 0.7071 + t * 0.7071, sgn * (-d * 0.7071 + t * 0.7071)) for t in (-13.0, 13.0)]
            cuts.append(rod("_ck", p[0], p[1], 0.62, 8))
    lim = core.prism("_lim", core.rrect(-6.6, 6.6, -5.2, 5.4, 3.6, 10), -3.0, 3.0, "z")
    lim.data.transform(core.frame_matrix(a, (-math.cos(CH), 0.0, math.sin(CH)), (0.0, 1.0, 0.0)))
    return H.subtract(e, H.intersect(H.mesh(cuts), H.mesh([lim]))), 0.12, []


# ============================================================================= handguard

HG_SEC = [(0.0, 23.0), (8.6, 23.0), (15.6, 22.6), (19.0, 20.8), (21.3, 6.0), (20.6, 5.0), (20.6, -2.6), (21.4, -3.6), (17.6, -13.4), (13.4, -16.4), (7.6, -17.9), (0.0, -18.2)]
PANELS = [((19.0, 20.8), (21.3, 6.0)), ((21.4, -3.6), (17.6, -13.4))]


def scaled(sec, d):
    """The section drawn in by d on every side (its small offsets only)."""
    c = 3.0
    out = []
    for x, z in sec:
        out.append((x - d * min(1.0, x / 8.0), z - math.copysign(d * min(1.0, abs(z - c) / 12.0), z - c)))
    return out


def handguard_hard(q):
    secs = [(480.8, 0.9), (489.4, 0.9), (489.9, 0.0), (604.6, 0.0), (606.0, 0.9), (618.4, 0.9), (622.6, 2.6), (624.0, 4.6)]
    o = yloft("handguard", [(y, half(scaled(HG_SEC, d))) for y, d in secs])
    core.boolean(o, [core.cylinder("_hgchan", TUBE_R + 0.55, 470.0, 640.0, S(q, 20, 96), "y", (0.0, TUBE_Z))])
    return o


def handguard_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.6), 0.6)
    cuts = []
    y0, y1 = 493.0, 602.6
    for s in (1.0, -1.0):
        for (xa, za), (xb, zb) in PANELS:
            L = math.hypot(xb - xa, zb - za)
            ux, uz = (xb - xa) / L, (zb - za) / L          # across the panel
            nx, nz = -uz, ux                                # outward
            if nx < 0:
                nx, nz = -nx, -nz
            t0, t1 = 1.5, L - 1.3
            cx, cz = xa + ux * L / 2.0, za + uz * L / 2.0
            lines = []
            p = 2.7
            m = int(math.ceil((y1 - y0 + L) / p)) + 1
            for k in range(m):
                for g in (1.0, -1.0):                       # two sets of 45 degree V grooves leave pyramids
                    c = y0 + k * p if g > 0 else y1 - k * p
                    a, b = (c - g * 1.0, -L / 2.0 - 1.0), (c - g * (L + 3.0), L / 2.0 + 1.0)
                    pts = [(s * (cx + ux * t + nx * 0.18), y, cz + uz * t + nz * 0.18) for y, t in (a, b)]
                    lines.append(rod("_kv", pts[0], pts[1], 0.78, 6))
            lim = core.prism("_klim", core.rrect(y0, y1, t0 - L / 2.0, t1 - L / 2.0, 1.2, 8), -2.0, 2.0, "z")
            lim.data.transform(core.Matrix(((nx * 0.0, s * ux, s * nx, s * cx), (1.0, 0.0, 0.0, 0.0), (0.0, uz, nz, cz), (0.0, 0.0, 0.0, 1.0))))
            if lim.data.polygons and s < 0:
                lim.data.flip_normals()
            cuts.append(H.intersect(H.mesh(lines), H.mesh([lim])))
    # the cross pin near the front, its slotted head on the right
    pin = [core.lathe("_hp%d" % s, [(s * 19.0, 2.9), (s * 24.0, 2.9), (s * 24.0, 3.5), (s * 19.0, 3.5)], 48, "x", (614.6, 13.8)) for s in (1, -1)]
    pin += [core.cylinder("_hh%d" % s, 1.3, *sorted((s * 18.6, s * 24.0)), 24, "x", (614.6, 13.8)) for s in (1, -1)]
    for c in cuts:
        e = H.subtract(e, c)
    return H.subtract(e, H.mesh(pin), fillet=0.1), 0.16, []


# ============================================================================= front sight, barrel


def frontsight_hard(q):
    """Base round the barrel and the cocking tube, neck and hood in one casting."""
    sg, sm = S(q, 20, 112), S(q, 18, 96)
    low = core.lathe("frontsight", [(624.6, 0.0), (624.6, 10.6), (625.4, 11.4), (638.6, 11.4), (639.6, 10.4), (639.6, 0.0)], sg, "y", (0.0, -0.8))
    up = core.lathe("_fup", [(624.2, 0.0), (624.2, 9.0), (625.2, 10.0), (639.4, 10.0), (640.6, 8.8), (640.6, 0.0)], sg, "y", (0.0, 27.4))
    web = core.prism("_fweb", half([(0.0, 40.0), (6.2, 38.0), (6.6, 24.0), (7.4, 12.0), (8.6, 2.0), (0.0, 0.0)]), 625.4, 638.4, "y")
    neck = core.prism("_fneck", half([(0.0, 48.0), (7.6, 46.6), (5.4, 41.6), (6.0, 36.0), (0.0, 34.0)]), 626.0, 636.6, "y")
    hood = core.lathe("_hood", [(624.4, 0.0), (624.4, 9.7), (625.5, 10.8), (635.8, 10.8), (636.9, 9.7), (636.9, 0.0)], sm, "y", (0.0, SIGHT_Z))
    o = core.union("frontsight", [low, up, web, neck, hood])
    core.boolean(o, [core.cylinder("_eye", 8.3, 610.0, 650.0, sm, "y", (0.0, SIGHT_Z))])
    post = core.prism("_post", [(-2.6, 44.0), (2.6, 44.0), (1.05, 49.0), (1.05, SIGHT_Z), (-1.05, SIGHT_Z), (-1.05, 49.0)], POST_X - 1.6, POST_X + 1.6, "y")
    knob = core.lathe("_fknob", [(639.0, 0.0), (639.0, 6.4), (642.6, 6.4), (643.2, 5.8), (643.2, 0.0)], S(q, 14, 72), "y", (0.0, 28.0))
    return core.union("frontsight", [o, post, knob])


def frontsight_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 1.0), 0.45)
    ring = core.lathe("_hg", [(630.0, 10.1), (631.3, 10.1), (631.3, 12.0), (630.0, 12.0)], 96, "y", (0.0, SIGHT_Z))       # the groove round the hood
    cuts = [ring, core.cylinder("_fh1", 2.5, -14.0, 14.0, 48, "x", (632.6, 9.4))]
    for s in (1, -1):
        cuts.append(core.lathe("_fh2", [(s * 8.6, 1.3), (s * 14.0, 1.3), (s * 14.0, 1.8), (s * 8.6, 1.8)], 32, "x", (635.6, 21.2)))
    for k in range(18):                                     # the knob's knurl
        a = 2 * math.pi * k / 18
        cuts.append(rod("_kn", (6.75 * math.cos(a), 639.6, 28.0 + 6.75 * math.sin(a)), (6.75 * math.cos(a), 644.0, 28.0 + 6.75 * math.sin(a)), 0.6, 8))
    return H.subtract(e, H.mesh(cuts), fillet=0.2), 0.13, []


def barrel_hard(q):
    """The barrel from the sight base to its muzzle; its three lugs are under the flash hider's collar."""
    prof = [(600.0, 0.0), (600.0, 8.6), (643.4, 8.6), (644.0, 7.2), (BARREL_END, 7.2), (BARREL_END, 4.5), (648.0, 4.5), (647.0, 0.0)]
    return core.lathe("barrel", prof, S(q, 16, 112), "y")


def hider_hard(q):
    """Slotted flash hider: the quick-release collar over the lugs, a neck, six slots, the crown ring."""
    sg = S(q, 18, 120)
    prof = [(645.6, 7.6), (645.6, 11.9), (646.6, 12.9), (665.6, 12.9), (667.0, 11.0), (674.0, 11.0), (676.6, 12.6), (733.4, 12.6), (735.0, 11.0),
            (735.0, 6.6), (733.6, 5.6), (724.0, 5.6), (722.6, 8.4), (680.6, 8.4), (680.6, 7.6)]
    o = core.lathe("hider", prof, sg, "y")
    cuts = []
    for k in range(6):
        slot = core.prism("_sl", core.rrect(-2.5, 2.5, 686.0, 721.0, 2.45, S(q, 2, 14)), 6.0, 20.0, "z")
        slot.data.transform(core.Matrix.Rotation(math.radians(60.0 * k), 4, "Y"))
        cuts.append(slot)
    core.boolean(o, cuts)
    return o


def hider_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.4), 0.45)
    cuts = [core.lathe("_g%d" % k, [(y - 0.6, 12.0), (y + 0.6, 12.0), (y + 0.6, 14.0), (y - 0.6, 14.0)], 96, "y") for k, y in enumerate((679.6, 682.2))]
    for k in range(36):             # the collar's knurl
        a = 2 * math.pi * k / 36
        x, z = 13.25 * math.cos(a), 13.25 * math.sin(a)
        cuts.append(rod("_kn", (x, 649.4, z), (x, 662.6, z), 0.75, 10))
    return H.subtract(e, H.mesh(cuts), fillet=0.2), 0.14, []


# ============================================================================= rear sight


def rear_sight_hard(q):
    """The rotary sight's base on the receiver's rib, with the two cheeks that guard the drum."""
    n = S(q, 4, 14)
    base = core.prism("rear_sight", core.rounded([(-9.6, 268.0, 3.0), (9.6, 268.0, 3.0), (9.6, 303.0, 5.0), (-9.6, 303.0, 5.0)], n), 38.4, 43.6, "z")
    foot = core.prism("_foot", core.rounded([(-12.6, 269.6, 3.0), (12.6, 269.6, 3.0), (12.6, 300.4, 3.0), (-12.6, 300.4, 3.0)], n), 34.6, 40.2, "z")
    cheek = core.rounded([(268.6, 41.0), (268.4, 49.0, 5.0), (272.6, 56.4, 6.0), (280.0, 58.2, 4.0), (286.6, 57.6, 2.0), (299.0, 43.6, 2.0), (299.0, 41.0)], n)
    cheeks = [xprism("_ch%d" % s, cheek, s * 7.4, s * 10.0) for s in (1, -1)]
    back = xprism("_back", core.rounded([(268.6, 41.0), (268.4, 49.0, 5.0), (270.4, 52.6), (278.0, 50.0), (279.0, 41.0)], n), -8.0, 8.0)
    o = core.union("rear_sight", [base, foot] + cheeks + [back])
    core.boolean(o, [core.cylinder("_bed", 10.4, 40.6, 70.0, S(q, 18, 72), "z", (0.0, 291.4))])
    screw = core.lathe("_rs", [(9.6, 0.0), (9.6, 3.2), (11.4, 3.2), (11.9, 2.7), (11.9, 0.0)], S(q, 12, 48), "x", (274.6, 46.8))
    return core.join([o, screw], "rear_sight")


def rear_sight_high(o):
    e = H.edge_break(H.fill_concave(H.mesh(o), 0.5), 0.4)
    cuts = [core.cylinder("_rsh", 1.5, 10.8, 14.0, 6, "x", (274.6, 46.8))]
    return H.subtract(e, H.mesh(cuts), fillet=0.1), 0.12, []


LEAN = math.radians(20.0)
DRUM_BASE = (0.0, 289.4, 41.8)
APERTURE = 4.9                 # radius: the front hood (r 10.8 at 592 mm from the eye) just inside it (246 mm)


def drum_frame():
    """The drum's own frame: z up its axis, which leans forward."""
    return core.frame_matrix(DRUM_BASE, (0.0, math.sin(LEAN), math.cos(LEAN)))


def drum_hard(q):
    sg = S(q, 28, 112)
    prof = [(0.0, 0.0), (0.0, 9.3), (14.0, 9.3), (14.4, 9.75), (18.0, 9.75), (18.6, 9.2), (18.6, 7.2), (4.0, 7.2), (4.0, 0.0)]
    o = core.lathe("drum", prof, sg, "z")
    o.data.transform(drum_frame())
    # the aperture faces the eye; the wall opposite it is open wide, so the front sight's hood stands in the
    # aperture as a second ring with a thin line of light between them
    core.boolean(o, [core.cylinder("_ap", APERTURE, 270.0, DRUM_X, S(q, 24, 96), "y", (0.0, SIGHT_Z)),
                     core.box("_open", -5.9, 5.9, DRUM_X, 320.0, SIGHT_Z - 5.6, 80.0)])
    return o


def drum_high(o):
    e = H.edge_break(H.mesh(o), 0.25)
    cuts = []
    for k in range(48):             # the knurled rim
        a = 2 * math.pi * k / 48
        r = rod("_dk", (9.95 * math.cos(a), 9.95 * math.sin(a), 14.6), (9.95 * math.cos(a), 9.95 * math.sin(a), 17.8), 0.34, 8)
        r.data.transform(drum_frame())
        cuts.append(r)
    for a in (0.0, math.pi):              # the other apertures, on the drum's sides
        c = core.cylinder("_da", 1.5, 0.0, 14.0, 32, "z")
        c.data.transform(drum_frame() @ core.frame_matrix((0.0, 0.0, 10.4), (math.cos(a - math.pi / 2), math.sin(a - math.pi / 2), 0.0)))
        cuts.append(c)
    return H.subtract(e, H.mesh(cuts), fillet=0.08), 0.09, []


# ============================================================================= the part table

ROOT = "HaldenPDW4_LOD0"


def Part(name, node, hard, high, parent=ROOT, **kw):
    return PK.Part(name, node, hard, high, parent, **kw)


PARTS = [
    Part("receiver", ROOT, receiver_hard, receiver_high, parent=None, chamfer=0.6),
    Part("endcap", "EndCap", endcap_hard, endcap_high, chamfer=0.7),
    Part("lever", "StockLever", lever_hard, lever_high, chamfer=0.7, density="mid"),
    Part("struts", "StockStruts", struts_hard, small_high(0.9, 0.2), chamfer=0.7, density="mid"),
    Part("butt", "ButtCap", butt_hard, butt_high, chamfer=0.0, density="low"),
    Part("lower", "TriggerGroup", lower_hard, lower_high, chamfer=0.8, angle=40.0, density="mid"),
    Part("trigger", "Trigger", trigger_hard, small_high(0.9), chamfer=0.7, density="mid"),
    Part("selector", "Selector", selector_hard, selector_high, chamfer=0.9, density="mid"),
    Part("pins", "PushPins", pins_hard, pins_high, chamfer=0.0, density="mid"),
    Part("mag_release", "MagButton", button_hard, button_high, chamfer=0.0, density="mid"),
    Part("paddle", "MagPaddle", paddle_hard, small_high(0.8), chamfer=0.6, density="mid"),
    Part("magazine", "Magazine", magazine_hard, magazine_high, chamfer=0.5, angle=50.0, density="mid"),
    Part("round", "TopRound", round_hard, None, parent="Magazine", chamfer=0.0, density="low", sdf=False),
    Part("bolt_carrier", "BoltCarrier", bolt_hard, small_high(0.5, 0.15), chamfer=0.5, density="mid"),
    Part("cocktube", "CockingTube", cocktube_hard, cocktube_high, chamfer=0.0),
    Part("charging_handle", "CockingHandle", charging_hard, charging_high, chamfer=0.9),
    Part("handguard", "Handguard", handguard_hard, handguard_high, chamfer=0.5, angle=40.0),
    Part("front_sight", "FrontSight", frontsight_hard, frontsight_high, chamfer=0.4),
    Part("barrel", "Barrel", barrel_hard, small_high(0.3, 0.12), chamfer=0.0, density="low"),
    Part("flash_hider", "FlashHider", hider_hard, hider_high, chamfer=0.4, density="mid"),
    Part("rear_sight", "RearSight", rear_sight_hard, rear_sight_high, chamfer=0.5),
    Part("drum", "SightDrum", drum_hard, drum_high, chamfer=0.3),
]
BY_NAME = {p.name: p for p in PARTS}

# Moving parts (rig.json "parts"): pivot and axis in the pack frame (X, Y, Z mm) / pack axes; partbuild.py
# turns them into Unity model space. travel in mm (slide) or degrees (rotate).
RIG = {
    "bolt_carrier": {"move": "slide", "pivot": (386.0, 0.0, 16.0), "axis": (-1, 0, 0), "travel": BOLT_TRAVEL,
                     "note": "rest forward, port closed by its flat side; back = port open"},
    "charging_handle": {"move": "slide", "pivot": (CHARGE_X, -26.0, 34.0), "axis": (-1, 0, 0), "travel": CHARGE_TRAVEL,
                        "note": "left side; does not move with the bolt while firing; pulled back in its slot"},
    "trigger": {"move": "rotate", "pivot": (TRIGGER_PIVOT[0], 0.0, TRIGGER_PIVOT[1]), "axis": (0, 1, 0), "travel": 9.0,
                "note": "+9 deg about +Y (pack right) swings the blade rearward"},
    "selector": {"move": "rotate", "pivot": (SELECTOR[0], 0.0, SELECTOR[1]), "axis": (0, 1, 0), "travel": -45.0,
                 "note": "a lever on each side on one shaft; index on S at rest"},
    "mag_release": {"move": "slide", "pivot": (401.8, 0.0, -37.0), "axis": (0, -1, 0), "travel": 3.0, "note": "pushed from the right"},
    "paddle": {"move": "rotate", "pivot": (402.0, 0.0, -56.0), "axis": (0, 1, 0), "travel": -14.0, "note": "pressed forward to free the magazine"},
    "magazine": {"move": "slide", "pivot": (424.0, 0.0, -30.0), "axis": (MAG_AXIS[0], 0, MAG_AXIS[1]), "travel": 150.0,
                 "note": "leaves down and forward along its own rake"},
    "drum": {"move": "rotate", "pivot": (DRUM_BASE[1], 0.0, DRUM_BASE[2]), "axis": (math.sin(LEAN), 0, math.cos(LEAN)), "travel": 90.0, "note": "the range setting"},
}

"""
Fasteners: pins, screws, rivets and nubs, built as crisp turned high-poly parts.

Local frame (every builder): +z is the OUTWARD normal of the surface the fastener sits in and z = 0
is that surface. A head or a proud pin end stands above z = 0, the shank runs into -z. Use
core.place(obj, at, normal) to put it on a part. Sizes are millimetres; the defaults are the
common small-arms sizes (the M4-pattern fire-control and takedown pins, the M9 grip screws).

The same builders make the low poly with fewer segments (segs) and no drive recess: a 4 mm pin
head is 10 to 20 px in first person, so its recess and slot live in the normal map.
"""
import math

from mathutils import Matrix, Vector

from . import core

# Published or measured sizes (mm) for the reference weapons; see docs/art/reference/*/dimensions.json.
SIZES = {
    "m4_takedown_pin": {"shank_d": 6.35, "head_d": 9.4, "head_h": 1.5},
    "m4_pivot_pin": {"shank_d": 6.35, "head_d": 9.4, "head_h": 1.5},
    "m4_fire_control_pin": {"d": 3.91},          # trigger and hammer pins, 0.154 in
    "m4_trigger_guard_roll_pin": {"d": 3.18},    # 1/8 in
    "m4_bolt_catch_roll_pin": {"d": 3.18},
    "m9_grip_screw": {"head_d": 8.0, "head_h": 1.6},
}


def _pin_profile(r, z0, z1, ch0, ch1):
    """Closed (t, r) outline of a solid pin from z0 (inner end) to z1 (outer end) with end chamfers."""
    pr = [(z0, 0.0)]
    pr += [(z0, r - ch0), (z0 + ch0, r)] if ch0 > 0 else [(z0, r)]
    pr += [(z1 - ch1, r), (z1, r - ch1)] if ch1 > 0 else [(z1, r)]
    pr += [(z1, 0.0)]
    return pr


def pin(d=3.91, length=20.0, proud=0.2, chamfer=0.35, segs=48, name="pin", dimple=0.0):
    """Solid pin seen from its end: flush (proud mm above the surface) with a chamfered rim.
    dimple: depth of the centre-punch dimple some fire-control pins show (0 = none)."""
    r = d / 2
    o = core.lathe(name, _pin_profile(r, proud - length, proud, chamfer, chamfer), segs, "z")
    if dimple > 0:
        cone = core.lathe("_dimple", [(proud - dimple, 0.0), (proud + 0.5, 0.0), (proud + 0.5, r * 0.32 + 0.5), (proud, r * 0.32)], segs // 2, "z")
        core.boolean(o, [cone])
    return o


def roll_pin(d=3.18, length=15.0, wall=None, slot=None, proud=0.15, chamfer=0.3, segs=48, name="roll_pin"):
    """Slotted spring (roll) pin: a C-section tube, chamfered at the ends. The end view shows the
    ring, the bore and the slot, which is how roll pins read in close-up."""
    r = d / 2
    wall = wall if wall is not None else max(0.25, 0.1 * d + 0.1)
    slot = slot if slot is not None else 0.22 * d
    z0, z1 = proud - length, proud
    ch = min(chamfer, wall * 0.8)
    prof = [(z0, r - wall), (z0, r - ch), (z0 + ch, r), (z1 - ch, r), (z1, r - ch), (z1, r - wall + ch * 0.3),
            (z1 - ch * 0.5, r - wall)]
    o = core.lathe(name, prof, segs, "z")
    cut = core.box("_slot", -slot / 2, slot / 2, 0.0, r + 1.0, z0 - 1.0, z1 + 1.0)
    core.boolean(o, [cut])
    return o


def coiled_pin(d=3.18, length=15.0, turns=2.25, proud=0.12, chamfer=0.3, groove_w=0.14, groove_depth=0.2, segs=64, name="coiled_pin"):
    """Coiled spring pin: solid-looking end with the spiral of the wrapped strip cut into it."""
    r = d / 2
    o = core.lathe(name, _pin_profile(r, proud - length, proud, chamfer, chamfer), segs, "z")
    n = int(turns * 48)
    r_in, r_out = r * 0.18, r - chamfer * 0.9
    path = []
    for k in range(n + 1):
        t = k / n
        a = core.TAU * turns * t
        rr = r_in + (r_out - r_in) * t
        path.append((rr * math.cos(a), rr * math.sin(a), proud))
    prof = [(-groove_w / 2, -groove_depth), (groove_w / 2, -groove_depth), (groove_w / 2, 0.6), (-groove_w / 2, 0.6)]
    cutter = core.sweep("_spiral", path, prof, up=(0.0, 0.0, 1.0))
    core.boolean(o, [cutter])
    return o


def push_pin(shank_d=6.35, head_d=9.4, head_h=1.5, length=26.0, dome=0.35, edge=0.35, seat=0.1,
             groove=None, segs=96, name="push_pin"):
    """Takedown / pivot pin seen from the head side: a low domed head standing head_h + seat above the
    surface on its shank. groove = (z, width, depth) adds the detent groove on the shank (hidden in
    the receiver, but the far end shows it when the pin is pushed out)."""
    R, r = head_d / 2, shank_d / 2
    z0 = seat
    z1 = seat + head_h
    pr = [(z0 - length, 0.0), (z0 - length, r - 0.3), (z0 - length + 0.3, r)]
    if groove:
        gz, gw, gd = groove
        pr += [(gz - gw / 2, r), (gz - gw / 2 + gd * 0.6, r - gd), (gz + gw / 2 - gd * 0.6, r - gd), (gz + gw / 2, r)]
    # head: a rounded rim, then a shallow dome z = z1 - dome * (rr / top_r)^2 (a paraboloid reads as a
    # spherical cap at this size)
    top_r = R - edge
    pr += [(z0, r), (z0, R - edge * 0.5), (z0 + edge * 0.5, R), (z1 - dome - edge * 0.4, R), (z1 - dome, top_r + edge * 0.2)]
    for k in range(1, 13):
        rr = top_r * (1.0 - k / 12)
        pr.append((z1 - dome * (rr / top_r) ** 2, rr))
    return core.lathe(name, core.dedupe(pr), segs, "z")


def detent_nub(d=2.5, h=0.8, segs=32, name="detent"):
    """Dome-topped detent or plunger tip standing h above the surface."""
    r = d / 2
    pr = [(-3.0, 0.0), (-3.0, r), (h * 0.35, r)]
    for k in range(1, 9):
        a = k / 8 * math.pi / 2
        pr.append((h * 0.35 + (h * 0.65) * math.sin(a), r * math.cos(a)))
    pr.append((h, 0.0))
    return core.lathe(name, core.dedupe(pr), segs, "z")


def _head_profile(kind, R, h, edge):
    """(t, r) points of a screw head from its seat (t = 0) to the top centre, without the axis
    points. kind: cheese (flat top, straight side), pan (rounded side), button (dome), flat
    (countersunk, flush), socket (cap screw: tall straight side)."""
    if kind == "flat":
        return [(-h, R - h), (0.0, R), (0.0, 0.0)]
    if kind == "button":
        out = [(0.0, R)]
        for k in range(1, 17):
            a = k / 16 * math.pi / 2
            out.append((h * math.sin(a), R * math.cos(a)))
        return out
    if kind == "pan":
        out = [(0.0, R)]
        rr = min(h * 0.6, R * 0.35)
        for k in range(1, 9):
            a = k / 8 * math.pi / 2
            out.append((h - rr + rr * math.sin(a), R - rr + rr * math.cos(a)))
        out.append((h, 0.0))
        return out
    # cheese and socket
    return [(0.0, R), (h - edge, R), (h, R - edge), (h, 0.0)]


def screw(head_d=8.0, head_h=1.6, drive="slot", head="cheese", drive_size=None, drive_depth=None,
          shank_d=None, shank_len=8.0, seat=0.0, edge=0.25, segs=64, name="screw"):
    """Screw seen from its head. drive: slot | hex | lobe | none. The drive recess is a boolean cut
    (hex and lobe get a drill-point cone at the bottom). seat: the head's underside height over the
    surface (negative = counterbored)."""
    R = head_d / 2
    shank_d = shank_d or head_d * 0.5
    pr = [(seat - shank_len, 0.0), (seat - shank_len, shank_d / 2 - 0.2), (seat - shank_len + 0.2, shank_d / 2), (seat, shank_d / 2)]
    pr += [(seat + t, r) for t, r in _head_profile(head, R, head_h, edge)]
    if pr[-1][1] > 1e-6:
        pr.append((seat + head_h, 0.0))
    o = core.lathe(name, core.dedupe(pr), segs, "z")
    top = seat + (0.0 if head == "flat" else head_h)
    if drive == "slot":
        w = drive_size or max(0.5, head_d * 0.16)
        dep = drive_depth or head_h * 0.55
        cut = core.box("_slot", -R - 1, R + 1, -w / 2, w / 2, top - dep, top + 2.0)
        core.boolean(o, [cut])
    elif drive in ("hex", "lobe"):
        s = drive_size or head_d * 0.45
        dep = drive_depth or head_h * 0.6
        if drive == "hex":
            outline = core.circle((0, 0), s / math.sqrt(3), 6, math.radians(30))
        else:
            outline = lobe_outline(s, 96)
        cut = core.prism("_drive", outline, top - dep, top + 2.0, "z")
        cone = core.lathe("_point", [(top - dep - s * 0.25, 0.0), (top - dep + 0.01, 0.0), (top - dep + 0.01, s * 0.42)], 32, "z")
        cut = core.union("_drive", [cut, cone])
        core.boolean(o, [cut])
    return o


def lobe_outline(size, n=96, sharp=2.2):
    """Hexalobular (6-lobe) recess outline, point-to-point size `size`: flat-topped lobes and rounded
    flutes, the six-lobe (hexalobular, ISO 10664 pattern) drive as it reads at a few millimetres."""
    ro, ri = size / 2, size / 2 * 0.72
    out = []
    for k in range(n):
        a = core.TAU * k / n
        c = math.cos(6 * a)
        w = math.tanh(sharp * c) / math.tanh(sharp)
        rr = (ro + ri) / 2 + (ro - ri) / 2 * w
        out.append((rr * math.cos(a), rr * math.sin(a)))
    return out


def rivet(d=4.0, head_h=1.2, kind="round", shank_len=4.0, segs=48, name="rivet"):
    """Rivet head on the surface: round (dome), flat (low cylinder with a break), countersunk (flush
    with a ring line), or pop (round with the mandrel hole)."""
    R = d / 2
    s = d * 0.55 / 2
    pr = [(-shank_len, 0.0), (-shank_len, s), (0.0, s)]
    if kind == "flat":
        pr += [(0.0, R), (head_h - 0.15, R), (head_h, R - 0.15), (head_h, 0.0)]
    elif kind == "countersunk":
        pr += [(0.0, R), (0.05, R - 0.05), (0.06, 0.0)]
    else:
        pr += [(0.0, R)]
        for k in range(1, 17):
            a = k / 16 * math.pi / 2
            pr.append((head_h * math.sin(a), R * math.cos(a)))
    pr = core.dedupe(pr)
    if pr[-1][1] > 1e-6:
        pr.append((pr[-1][0], 0.0))
    o = core.lathe(name, pr, segs, "z")
    if kind == "pop":
        core.boolean(o, [core.cylinder("_hole", d * 0.16, -1.0, head_h + 1.0, 24, "z")])
    return o


def hex_nut(af=8.0, h=3.2, bore=4.0, chamfer=0.5, segs=6, name="hex_nut"):
    """Hex nut across flats af, with the turned 30 degree chamfer on both faces."""
    R = af / math.sqrt(3)
    o = core.prism(name, core.circle((0, 0), R, 6, math.radians(30)), 0.0, h, "z")
    # keep the double cone (intersection) so the corners are turned off; the cone runs 0.3 mm past both
    # faces so the boolean meets no coplanar faces
    r_face = af / 2 + chamfer * 0.4
    k = (R + 2.0 - r_face) / (h * 0.5)
    cone = core.lathe("_cone", [(-0.3, 0.0), (-0.3, r_face - 0.3 * k), (h * 0.5, R + 2.0), (h + 0.3, r_face - 0.3 * k), (h + 0.3, 0.0)], 96, "z")
    core.boolean(o, [cone], "INTERSECT")
    core.boolean(o, [core.cylinder("_bore", bore / 2, -1, h + 1, 32, "z")])
    return o


def pin_set(spacing=12.0):
    """Every fastener once, in a row along x (for the review board). Returns the objects."""
    items = [
        pin(name="pin_fire_control", dimple=0.25),
        roll_pin(name="roll_pin"),
        coiled_pin(name="coiled_pin"),
        push_pin(name="push_pin_takedown", groove=(-9.0, 2.0, 0.6)),
        detent_nub(name="detent"),
        screw(head="cheese", drive="slot", name="screw_slotted"),
        screw(head="socket", head_d=7.0, head_h=4.0, drive="hex", drive_size=4.0, name="screw_hex"),
        screw(head="button", head_d=7.6, head_h=2.0, drive="lobe", drive_size=3.9, name="screw_lobe"),
        rivet(kind="round", name="rivet_round"),
        rivet(kind="flat", name="rivet_flat"),
        rivet(kind="pop", name="rivet_pop"),
        hex_nut(name="hex_nut"),
    ]
    for i, o in enumerate(items):
        o.data.transform(Matrix.Translation(Vector((i * spacing, 0.0, 0.0))))
    return items

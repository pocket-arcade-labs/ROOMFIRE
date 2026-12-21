"""
Turned parts: barrels, crowns, castle nut, A2-pattern birdcage flash hider, thread rings.

Local frame: the axis is +y (forward along the bore, as in the weapon frames), centred on x = z = 0.
Profiles are (y, r) station lists; profile_chamfer() breaks every step so a lathe part never has a
knife edge (the v1 barrel steps were sharp and the bake had to fake them).

Sizes (mm) from docs/art/reference/CorvinAR7/dimensions.json: castle nut OD 35.0, length 11.5;
A2 flash hider OD 21.9, shoulder to muzzle 48.6, 5 slots with the bottom closed; barrel OD 18.5
ahead of the handguard, launcher groove OD 15.25 (y 387 to 409).
"""
import math

from mathutils import Matrix

from . import core


def profile_chamfer(stations, size=0.3, skip_axis=True):
    """Chamfer every corner of an open (y, r) station polyline (the outside of a lathe part), except
    the points on the axis. size: leg length (mm) or {index: size}."""
    pts = [tuple(map(float, p)) for p in stations]
    out = []
    for i, p in enumerate(pts):
        s = size.get(i, 0.0) if isinstance(size, dict) else size
        if i == 0 or i == len(pts) - 1 or s <= 0 or (skip_axis and p[1] <= 1e-9):
            out.append(p)
            continue
        a, b = pts[i - 1], pts[i + 1]
        ux, uy = a[0] - p[0], a[1] - p[1]
        wx, wy = b[0] - p[0], b[1] - p[1]
        lu, lw = math.hypot(ux, uy), math.hypot(wx, wy)
        cross = ux * wy - uy * wx
        if abs(cross) < 1e-9 * lu * lw:
            out.append(p)
            continue
        k0, k1 = min(s, lu * 0.45), min(s, lw * 0.45)
        out.append((p[0] + ux / lu * k0, p[1] + uy / lu * k0))
        out.append((p[0] + wx / lw * k1, p[1] + wy / lw * k1))
    return core.dedupe(out)


def crown_profile(y_face, r_out, bore_r, kind="11deg", chamfer=0.4, recess=1.2):
    """(y, r) points of a muzzle face from the outer diameter to the bore (to append to a barrel
    profile that ends at (y_face, r_out)). kind: flat (chamfered outside and bore), 11deg (target
    crown: the face slopes 11 degrees back to the bore), recessed (counterbored face)."""
    if kind == "flat":
        return [(y_face - chamfer, r_out), (y_face, r_out - chamfer), (y_face, bore_r + 0.25), (y_face - 0.25, bore_r)]
    if kind == "recessed":
        rr = bore_r + (r_out - bore_r) * 0.45
        return [(y_face - chamfer, r_out), (y_face, r_out - chamfer), (y_face, rr + 0.2), (y_face - 0.2, rr),
                (y_face - recess, rr), (y_face - recess, bore_r + 0.15), (y_face - recess - 0.15, bore_r)]
    # 11 degree target crown
    run = (r_out - chamfer - bore_r) * math.tan(math.radians(11.0))
    return [(y_face - chamfer, r_out), (y_face, r_out - chamfer), (y_face - run, bore_r + 0.1), (y_face - run - 0.1, bore_r)]


def barrel(stations, bore_d=5.7, crown="11deg", chamfer=0.3, segs=96, name="barrel"):
    """Hollow barrel: stations = [(y, r), ...] of the outside from the breech end to the muzzle (a
    step is two stations at the same y); every step gets a chamfer, the muzzle a crown, the bore
    runs through."""
    br = bore_d / 2
    outside = profile_chamfer(stations, chamfer)
    y0 = outside[0][0]
    yf, rf = outside[-1]
    prof = [(y0, br), (y0, outside[0][1] - chamfer), (y0 + chamfer, outside[0][1])] + outside[1:-1]
    prof += crown_profile(yf, rf, br, crown)
    return core.lathe(name, core.dedupe(prof), segs, "y")


def thread_rings(major_d, pitch, y0, y1, depth=None, segs=64, name="threads"):
    """Visible external thread as V rings (not a helix: the eye cannot tell at first-person size and
    rings bake clean). A solid cylinder with the teeth on the outside."""
    R = major_d / 2
    depth = depth or pitch * 0.54
    prof = [(y0, 0.0), (y0, R - depth)]
    y = y0
    while y + pitch <= y1 + 1e-6:
        prof += [(y + pitch * 0.12, R - depth), (y + pitch * 0.38, R - 0.05), (y + pitch * 0.62, R - 0.05), (y + pitch * 0.88, R - depth)]
        y += pitch
    prof += [(y1, R - depth), (y1, 0.0)]
    return core.lathe(name, core.dedupe(prof), segs, "y")


def castle_nut(od=35.0, length=11.5, bore_d=30.1, notches=3, notch_w=5.6, notch_depth=2.0, notch_len=None,
               chamfer=0.6, segs=128, name="castle_nut"):
    """Receiver-extension castle nut from y = 0 (front, against the end plate) to y = length (rear):
    a ring with notches cut into its outside from the rear face (notch_len deep, default the whole
    length minus 1.5 mm), the wrench flats the armourer's tool takes."""
    R, r = od / 2, bore_d / 2
    prof = [(0.0, r + 0.3), (0.0, R - chamfer), (chamfer, R), (length - chamfer, R), (length, R - chamfer),
            (length, r + 0.4), (length - 0.4, r), (0.4, r)]
    o = core.lathe(name, prof, segs, "y")
    nl = notch_len if notch_len is not None else length - 1.5
    cuts = []
    for k in range(notches):
        a = math.radians(90.0 + 360.0 * k / notches)
        c = core.box("_notch", -notch_w / 2, notch_w / 2, length - nl, length + 1.0, R - notch_depth, R + 2.0)
        c.data.transform(Matrix.Rotation(a - math.pi / 2, 4, "Y"))
        cuts.append(c)
    core.boolean(o, cuts)
    return o


def birdcage(od=21.9, length=48.6, slots=5, slot_w=2.4, slot_len=20.5, front_ring=4.0, rear_collar=6.0,
             collar_od=None, bore_front=12.4, bore_rear=6.2, closed_bottom=True, chamfer=0.5, segs=128, name="birdcage"):
    """A2-pattern flash hider from y = 0 (rear shoulder) to y = length (muzzle face): a short collar,
    the body, five slots at 60 degree spacing with 6 o'clock closed (it stops the dust signature
    going down), a front ring tying the tines, a chamfered and slightly recessed front face, and a
    bore that opens from the barrel's to bore_front."""
    R = od / 2
    rc = (collar_od or od - 1.6) / 2
    rb, rf = bore_rear / 2, bore_front / 2
    prof = [(0.0, rb), (0.0, rc - 0.4), (0.4, rc), (rear_collar - 0.6, rc), (rear_collar, R - 0.3), (rear_collar + 0.3, R),
            (length - chamfer, R), (length, R - chamfer), (length, rf + 0.6), (length - 0.6, rf),
            (length - front_ring - slot_len, rf), (rear_collar + 2.0, rb + 0.4), (rear_collar + 1.6, rb)]
    o = core.lathe(name, core.dedupe(prof), segs, "y")
    cuts = []
    y1 = length - front_ring
    y0 = y1 - slot_len
    for k in range(6):
        ang = 60.0 * k                      # 0 = 12 o'clock
        if closed_bottom and k == 3:
            continue
        if len(cuts) >= slots:
            break
        # slot: a stadium in (y, x) cut radially from the bore out through the wall (z up)
        st = core.stadium(y0, y1, 0.0, slot_w, 8)
        c = core.prism("_slot", [(x, y) for (y, x) in st], 0.0, R + 2.0, "z")
        c.data.transform(Matrix.Rotation(math.radians(-ang), 4, "Y"))
        cuts.append(c)
    core.boolean(o, cuts)
    return o

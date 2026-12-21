"""
Rails and accessory interfaces: MIL-STD-1913 rail, free-float accessory slots, QD sling cups.

Local frames:
  picatinny*      the rail runs along +y, its top surface at z = top_z, x across (centred on 0).
  slot_cutter,
  qd_cup          z is the OUTWARD normal of the panel, z = 0 its outer surface; the accessory slot's
                  long axis is y. Subtract the cutters (kit.core.boolean or hp_sdf.subtract).

MIL-STD-1913 numbers (mm; inch originals in brackets): width over the dovetail points 21.2
(0.835), top flat 15.6 (0.617), both dovetail flanks at 45 degrees (the clamping faces), slot width
5.23 (0.206), slot pitch 10.0 (0.394), slot depth 3.0 (0.118). The v1 builder's flanks were about 65
degrees, which is why its rail read as a stepped block.
Accessory slot (free-float handguard pattern): 32 x 7 mm on a 40 mm pitch (8 mm webs), corner radius 2.38 (CorvinAR7 pack,
accessory_slot), outer entry chamfered.
"""
import math

from mathutils import Matrix

from . import core

PIC = {
    "apex_w": 21.2,          # over the dovetail points
    "top_w": 15.6,           # top flat
    "apex_land": 0.8,        # short vertical land at the points
    "neck_w": 16.0,          # below the lower 45 degree flanks
    "slot_w": 5.23,
    "pitch": 10.0,
    "slot_depth": 3.0,
}

ACC_SLOT = {"length": 32.0, "width": 7.0, "corner_r": 2.38, "pitch": 40.0, "chamfer": 0.5}


def picatinny_section(top_z=0.0, base_z=-9.45, base_w=None, p=PIC):
    """Rail cross-section (x, z), counter-clockwise: top flat, 45 degree upper flanks, a short land
    at the points, 45 degree lower flanks, the neck down to base_z (base_w wide there)."""
    ht, ha, hn = p["top_w"] / 2, p["apex_w"] / 2, p["neck_w"] / 2
    z_a0 = top_z - (ha - ht)                 # bottom of the upper flank (45 degrees)
    z_a1 = z_a0 - p["apex_land"]
    z_n = z_a1 - (ha - hn)                   # bottom of the lower flank (45 degrees)
    hb = (base_w or p["neck_w"]) / 2
    if base_z >= z_n:
        raise ValueError("rail base must be below the lower flanks (z %.2f)" % z_n)
    return [(-hb, base_z), (hb, base_z), (hn, z_n), (ha, z_a1), (ha, z_a0), (ht, top_z),
            (-ht, top_z), (-ha, z_a0), (-ha, z_a1), (-hn, z_n)] if hb == hn else \
        [(-hb, base_z), (hb, base_z), (hn, z_n - 0.01), (hn, z_n), (ha, z_a1), (ha, z_a0), (ht, top_z),
         (-ht, top_z), (-ha, z_a0), (-ha, z_a1), (-hn, z_n), (-hn, z_n - 0.01)]


def slot_centres(y0, y1, phase, pitch=PIC["pitch"], width=PIC["slot_w"], margin=1.5):
    """Slot centre positions between y0 and y1: centres at phase + k * pitch, kept whole inside the
    rail with margin."""
    k0 = math.ceil((y0 + margin + width / 2 - phase) / pitch)
    out = []
    k = k0
    while phase + k * pitch + width / 2 <= y1 - margin:
        out.append(phase + k * pitch)
        k += 1
    return out


def picatinny_slot_cutters(y0, y1, phase, top_z=0.0, p=PIC, margin=1.5, half=None):
    """Box cutters for the cross slots (to subtract from a body that carries the rail section)."""
    half = half or p["apex_w"] / 2 + 2.0
    w = p["slot_w"]
    return [core.box("_slot", -half, half, c - w / 2, c + w / 2, top_z - p["slot_depth"], top_z + 2.0)
            for c in slot_centres(y0, y1, phase, p["pitch"], w, margin)]


def picatinny(y0, y1, phase=None, top_z=0.0, base_z=-9.45, end_chamfer=1.0, name="rail", p=PIC, slots=True):
    """A rail segment from y0 to y1 with its cross slots (exact booleans, crisp edges: run the result
    through hp_sdf.edge_break for the high poly). phase: a slot centre y (default: centred)."""
    o = core.prism(name, picatinny_section(top_z, base_z, p=p), y0, y1, "y")
    if end_chamfer > 0:
        # 45 degree chamfer across the top of both ends (how milled rails end)
        c, t = end_chamfer, top_z
        for poly in ([(y0 - 5, t - c - 5), (y0 + c, t), (y0 + c, t + 5), (y0 - 5, t + 5)],
                     [(y1 + 5, t - c - 5), (y1 + 5, t + 5), (y1 - c, t + 5), (y1 - c, t)]):
            core.boolean(o, [core.prism("_endch", poly, -20, 20, "x")])
    if slots:
        if phase is None:
            n = int((y1 - y0 - p["slot_w"] - 3.0) // p["pitch"]) + 1
            phase = (y0 + y1) / 2 - (n - 1) * p["pitch"] / 2
        cuts = picatinny_slot_cutters(y0, y1, phase, top_z, p)
        if cuts:
            core.boolean(o, cuts)
    return o


def slot_cutter(length=ACC_SLOT["length"], width=ACC_SLOT["width"], corner_r=ACC_SLOT["corner_r"], chamfer=ACC_SLOT["chamfer"],
                depth=8.0, n=8, name="_acc_slot"):
    """Accessory slot cutter: the slot through the panel with a 45 degree chamfer round its outer entry."""
    hl, hw = length / 2, width / 2

    def ring(grow):
        return core.rrect(-hw - grow, hw + grow, -hl - grow, hl + grow, corner_r + grow, n)
    rings = [(-depth, ring(0.0)), (-chamfer, ring(0.0)), (0.0, ring(chamfer)), (1.0, ring(chamfer + 1.0))]
    return core.loft(name, rings)


def slot_panel(n_slots=3, thickness=3.0, width=20.0, pitch=ACC_SLOT["pitch"], margin=8.0, name="slot_panel"):
    """A flat panel with a row of accessory slots along y (for tests and the review board)."""
    length = (n_slots - 1) * pitch + ACC_SLOT["length"] + 2 * margin
    o = core.box(name, -width / 2, width / 2, -length / 2, length / 2, -thickness, 0.0)
    cuts = []
    for k in range(n_slots):
        c = slot_cutter()
        c.data.transform(Matrix.Translation((0.0, (k - (n_slots - 1) / 2) * pitch, 0.0)))
        cuts.append(c)
    core.boolean(o, cuts)
    return o


def qd_cup(bore=9.65, cup_d=15.2, cup_depth=1.6, rim_d=19.5, rim_h=1.2, depth=14.0, chamfer=0.4, segs=96):
    """QD sling socket: returns (boss, cutter). The boss is the raised rim (union it to the part); the
    cutter is the 3/8 in stud bore with the counterbored cup and an entry chamfer (subtract it)."""
    boss = core.lathe("qd_boss", [(-2.0, 0.0), (-2.0, rim_d / 2), (rim_h - 0.3, rim_d / 2), (rim_h, rim_d / 2 - 0.3), (rim_h, 0.0)], segs, "z")
    top = rim_h
    cut = core.lathe("_qd", [(-depth, 0.0), (-depth, bore / 2), (top - cup_depth, bore / 2), (top - cup_depth, cup_d / 2 - chamfer * 0.3),
                             (top - chamfer, cup_d / 2), (top, cup_d / 2 + chamfer), (top + 2.0, cup_d / 2 + chamfer), (top + 2.0, 0.0)], segs, "z")
    return boss, cut

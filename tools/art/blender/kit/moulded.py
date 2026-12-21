"""
Moulded polymer helpers (grips, stocks, handguards, magazine floorplates of the polymer kind).

A moulded part comes out of a two-part mould split on a parting plane. Every face that runs across
the parting plane needs draft (1 to 3 degrees; textured faces more), so the section shrinks away
from the plane; a fine ridge (the parting line, 0.1 to 0.3 mm) runs round the outline on the plane;
ejector pins leave round, very shallow marks on hidden faces. These cues are what separate a
moulded part from a machined one in close-up.

Local frame: drafted() takes the outline in the parting plane as (y, z) points, the plane is
x = mid and the part extends to mid - depth_neg and mid + depth_pos (the grip and stock case: the
mould splits along the weapon's centre plane).
"""
import math

import bmesh
from mathutils import Vector

from . import core


def drafted(name, outline, depth_neg, depth_pos, draft_deg=1.5, mid=0.0, face_round=0.0, n_round=3):
    """Extrusion of a parting-plane outline (y, z) with draft: the section is the outline at the
    plane and shrinks by tan(draft) per mm away from it on both sides. face_round > 0 adds rings that
    round the outer faces into the walls (a soft moulded edge, radius about face_round)."""
    base = core.ccw(core.dedupe(outline))
    t = math.tan(math.radians(draft_deg))
    rings = []
    for side, depth in ((-1, depth_neg), (1, depth_pos)):
        if depth <= 0:
            continue
        steps = [(depth, 0.0)]
        if face_round > 0:
            steps = []
            for k in range(n_round + 1):
                a = (math.pi / 2) * k / n_round
                steps.append((depth - face_round + face_round * math.sin(a), face_round * (1 - math.cos(a))))
        for d, extra in steps:
            rings.append((mid + side * d, core.offset_poly(base, -(t * d + extra))))
    rings.append((mid, base))
    rings.sort(key=lambda r: r[0])
    bm = bmesh.new()
    vr = [[bm.verts.new((x, p[0], p[1])) for p in pts] for x, pts in rings]
    n = len(base)
    for r0, r1 in zip(vr, vr[1:]):
        for i in range(n):
            j = (i + 1) % n
            bm.faces.new((r0[i], r0[j], r1[j], r1[i]))
    bm.faces.new(vr[0][::-1])
    bm.faces.new(vr[-1])
    return core.new_obj(name, bm)


def parting_line(outline, mid=0.0, width=0.3, height=0.12, name="parting_line"):
    """The parting-line ridge: a small triangular bead swept round the outline on the plane x = mid
    (union it with the drafted part; most of it is buried, `height` stands proud)."""
    base = core.ccw(core.dedupe(outline))
    path = [(mid, y, z) for (y, z) in base]
    prof = [(-0.6, -width / 2), (height, 0.0), (-0.6, width / 2)]
    return core.sweep(name, path, prof, closed_path=True, up=(1.0, 0.0, 0.0))


def ejector_marks(points, up=(1.0, 0.0, 0.0), d=3.0, depth=0.05, name="_ejectors"):
    """Ejector-pin marks: flat round recesses depth deep (subtract them), with the faint ring the
    pin's clearance leaves."""
    objs = []
    for i, p in enumerate(points):
        c = core.lathe("_ej%d" % i, [(1.0, 0.0), (1.0, d / 2), (-depth, d / 2), (-depth, 0.0)], 32, "z")
        core.place(c, p, up)
        objs.append(c)
    return core.join(objs, name)


def gate_vestige(at, up=(1.0, 0.0, 0.0), w=2.0, h=1.2, proud=0.08, name="gate"):
    """The small rectangular scar where the injection gate was trimmed (a hidden face, often the
    bottom of a grip): a pad proud by `proud`."""
    o = core.box(name, -w / 2, w / 2, -h / 2, h / 2, -0.5, proud)
    core.place(o, at, up)
    return o


def texture_panel_outline(outline, inset=1.2):
    """The outline of a textured panel inset from a part's outline (stipple or checkering floaters
    sit inside the smooth border a moulded panel has)."""
    return core.offset_poly(core.ccw(outline), -inset)


def normal_of(o, at):
    """Outward normal of mesh o nearest to a point (to place marks on a curved moulded face)."""
    ok, loc, nrm, _ = o.closest_point_on_mesh(Vector(at))
    return tuple(nrm) if ok else (1.0, 0.0, 0.0)

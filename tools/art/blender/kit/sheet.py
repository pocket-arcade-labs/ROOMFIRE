"""
Stamped sheet-metal helpers (MP5-pattern receivers, M60 covers and trays, magazine bodies).

Local frames: bent_shell() extrudes along +y a section given in (x, z). The path-based helpers
(rib, groove, weld_bead, rivet_row, spot_welds) take 3D points in the part's own frame and an `up`
vector, the outward normal of the sheet where they sit (constant along the path: split curved
runs into pieces).

Real proportions: pressed ribs 4 to 8 mm wide and 0.8 to 1.5 mm proud on 1 to 1.5 mm sheet; MIG
or spot-weld beads 4 to 6 mm wide, 1 to 1.5 mm high, ripples 1 to 1.5 mm apart; 4 to 5 mm rivets
in rows at 12 to 20 mm pitch.
"""
import math

import numpy as np
from mathutils import Vector

from . import core, fasteners


def _open_offset(pts, d):
    """Offset an open (x, z) polyline sideways by d (left of the walking direction positive)."""
    p = np.array(pts, float)
    out = []
    for i in range(len(p)):
        if i == 0:
            t = p[1] - p[0]
        elif i == len(p) - 1:
            t = p[-1] - p[-2]
        else:
            t0 = (p[i] - p[i - 1]) / np.linalg.norm(p[i] - p[i - 1])
            t1 = (p[i + 1] - p[i]) / np.linalg.norm(p[i + 1] - p[i])
            t = t0 + t1
        t = t / np.linalg.norm(t)
        n = np.array([-t[1], t[0]])
        k = d
        if 0 < i < len(p) - 1:
            t0 = (p[i] - p[i - 1]) / np.linalg.norm(p[i] - p[i - 1])
            k = d / max(abs(float(n @ np.array([-t0[1], t0[0]]))), 0.3)
        out.append(tuple(p[i] + n * k))
    return out


def bent_shell(section, thickness, y0, y1, bend_r=None, n=6, name="sheet"):
    """Sheet folded along an open (x, z) polyline (the outer mould line) and extruded from y0 to y1.
    bend_r: inside bend radius at every corner (default = thickness, the usual press-brake bend)."""
    r = bend_r if bend_r is not None else thickness
    outer = section
    if r > 0 and len(section) > 2:
        rounded = core.fillet_poly(section, {i: r + thickness for i in range(1, len(section) - 1)}, n)
        outer = [section[0]] + [p for p in rounded if p != tuple(map(float, section[0])) and p != tuple(map(float, section[-1]))] + [section[-1]]
        outer = core.dedupe(outer)
    inner = _open_offset(outer, -thickness)
    poly = core.dedupe(list(outer) + inner[::-1])
    return core.prism(name, poly, y0, y1, "y")


def _bump_profile(width, height, n=12, below=1.0):
    """Closed (u, v) profile of a smooth pressed bump: a raised cosine, closed below the sheet."""
    pts = []
    for k in range(n + 1):
        u = -width / 2 + width * k / n
        pts.append((u, height * (0.5 + 0.5 * math.cos(math.pi * 2 * u / width))))
    pts += [(width / 2, -below), (-width / 2, -below)]
    return pts[::-1]


def rib(path, width=6.0, height=1.0, up=(0.0, 0.0, 1.0), name="rib", taper_ends=True):
    """Pressed rib: a raised-cosine bump swept along path (union it with the sheet). taper_ends
    fades the height at both ends, as a press die does."""
    path = [tuple(p) for p in path]
    m = len(path)

    def sc(i, mm):
        if not taper_ends:
            return 1.0
        t = i / max(mm - 1, 1)
        f = min(1.0, min(t, 1 - t) * 6.0)
        return (0.6 + 0.4 * f, max(f, 0.05))
    return core.sweep(name, path, _bump_profile(width, height), up=up, scale_fn=sc)


def groove(path, width=4.0, depth=0.8, up=(0.0, 0.0, 1.0), name="_groove"):
    """Pressed groove cutter (subtract it): a raised cosine pointing into the sheet, open 2 mm above."""
    n = 12
    pts = [(-width / 2 + width * k / n, -depth * (0.5 + 0.5 * math.cos(math.pi * 2 * (-width / 2 + width * k / n) / width)))
           for k in range(n + 1)]
    pts += [(width / 2, 2.0), (-width / 2, 2.0)]
    return core.sweep(name, [tuple(p) for p in path], pts, up=up)


def weld_bead(path, width=5.0, height=1.2, ripple=1.2, ripple_amp=0.18, step=None, up=(0.0, 0.0, 1.0), name="weld"):
    """Weld bead along a path: a rounded bead whose width and height ripple every `ripple` mm (the
    solidified puddle marks), with a ragged start and end. Resamples the path to `step` (default
    ripple / 6) so the ripples resolve."""
    P = [Vector(p) for p in path]
    L = sum((b - a).length for a, b in zip(P, P[1:]))
    step = step or ripple / 6.0
    n = max(2, int(L / step) + 1)
    pts = core.resample([tuple(p) for p in P], n, closed=False)
    prof = []
    k = 14
    for i in range(k + 1):
        a = math.pi * i / k
        prof.append((-math.cos(a) * width / 2, math.sin(a) ** 0.8 * height))
    prof += [(width / 2, -0.8), (-width / 2, -0.8)]
    prof = prof[::-1] if core.area2(prof) < 0 else prof

    def sc(i, mm):
        s = i * L / max(mm - 1, 1)
        phase = (s / ripple) % 1.0
        rip = 1.0 + ripple_amp * (1.0 - 2.0 * abs(phase - 0.5))       # crescent ridge every ripple mm
        t = i / max(mm - 1, 1)
        end = min(1.0, min(t, 1 - t) * L / (width * 0.6))
        return (rip * (0.75 + 0.25 * end), rip * end)
    return core.sweep(name, pts, prof, up=up, scale_fn=sc)


def rivet_row(points, up=(0.0, 0.0, 1.0), d=4.5, head_h=1.3, kind="round", x_hint=(1.0, 0.0, 0.0), name="rivets"):
    """Rivets at the given points, heads along up (union with the sheet or keep as separate shells)."""
    objs = []
    for i, p in enumerate(points):
        r = fasteners.rivet(d=d, head_h=head_h, kind=kind, name="%s_%d" % (name, i))
        core.place(r, p, up, x_hint)
        objs.append(r)
    return core.join(objs, name)


def points_along(path, pitch, margin=0.0):
    """Evenly spaced points along a 3D polyline (for rivet rows and spot welds)."""
    P = [Vector(p) for p in path]
    L = sum((b - a).length for a, b in zip(P, P[1:]))
    n = max(1, int((L - 2 * margin) // pitch) + 1)
    used = (n - 1) * pitch
    start = (L - used) / 2
    out = []
    for k in range(n):
        s = start + k * pitch
        acc = 0.0
        for a, b in zip(P, P[1:]):
            seg = (b - a).length
            if acc + seg >= s - 1e-9:
                out.append(tuple(a + (b - a) * ((s - acc) / max(seg, 1e-9))))
                break
            acc += seg
    return out


def spot_welds(points, up=(0.0, 0.0, 1.0), d=5.0, depth=0.12, name="_spots"):
    """Spot-weld dimples: shallow dished cutters at points (subtract them from the sheet)."""
    R = d / 2
    prof = [(2.0, 0.0), (2.0, R), (0.0, R)] + [(-depth * (1 - (1 - k / 8) ** 2), R * (1 - k / 8)) for k in range(1, 8)] + [(-depth, 0.0)]
    objs = []
    for i, p in enumerate(points):
        c = core.lathe("_spot%d" % i, prof, 32, "z")
        core.place(c, p, up)
        objs.append(c)
    return core.join(objs, name)

"""
Muzzle check for the weapon quality gate (quality_gate.py's "muzzle" block): numpy only, so it also
runs and tests itself with a plain python3.

    python3 -I muzzle_gate.py --self-test

Inputs are what the gate already holds: the LOD0 triangles in Unity model space (metres; x right,
y up, z forward, origin at the trigger), the rig file (muzzle, eject, hip, hipRot) and, as
occluders, the posed first-person hands in the same space. A weapon fails when

  socket    the rig's muzzle is not on the mesh's front face: more than socket_front_mm (2) off
            the frontmost vertex, in the rear half of the mesh, or outside the cross-section of
            the front 15 mm (mm units, a socket at the butt, a mirrored model all land here);
  eject     the ejection port socket is not on the weapon's right side (x >= 0, Unity +x is the
            weapon's right), not between the butt and the muzzle, or more than 15 mm off the mesh;
  screen    at the hip pose the muzzle is off screen or within screen_margin (5 %) of an edge, on
            the 19.5:9 reference and on the 16:9 phone (hip x scaled in as ViewModelMotion does,
            fp_camera.hip_on_screen);
  bore      the bore is within bore_min_deg (13) of the eye's ray to the muzzle: the barrel is seen
            end on and reads as a stub (bore_target_deg, 15, is a warning);
  tip       fewer than tip_px_min pixels of the muzzle end (the mesh's triangles within tip_mm, 15,
            of its front) are the nearest surface in a z-buffer of the posed weapon and hands at
            the review size of each aspect (2340 x 1080 and 1920 x 1080: the same height, so the
            same pixels per degree): the muzzle is hidden behind the front sight, a hood, the
            handguard or a hand. Pixels are counted at pixel centres, one sample each.

The z-buffer rasterises only triangles that touch a window round the muzzle end (all of them, so
occlusion is exact there), with depth interpolated as 1/z (perspective correct) and the near
plane at 0.01 m (ArRig's view-model camera); triangles with a vertex nearer than that are left out.

Self-test (--self-test, and quality_gate.py runs the same mutations on every real weapon): a
synthetic carbine passes; the socket at the butt, the rig in millimetres, the eject socket
mirrored to the left, the hip pose off screen, a hood over the muzzle and an end-on pose each fail.
"""
import math
import sys

import numpy as np

TH = {
    "socket_front_mm": 2.0,       # muzzle socket to the frontmost vertex
    "eject_surface_mm": 15.0,     # eject socket to the nearest vertex
    "screen_margin": 0.05,        # share of the half screen kept clear round the muzzle at hip
    "bore_min_deg": 13.0,         # hard: bore to the eye's ray to the muzzle
    "bore_target_deg": 15.0,      # warning under this
    "tip_mm": 15.0,               # the muzzle end whose pixels are counted
    "tip_px_min": 60,             # visible muzzle-end pixels at the review size (calibrated, see quality_gate.json)
    "fov": 30.0,                  # view-model camera, degrees top to bottom (fp_camera)
    "reference_aspect": 19.5 / 9.0,
    "sizes": [[2340, 1080], [1920, 1080]],   # 19.5:9 reference and the 16:9 phone
    "near": 0.01,
}


def euler(pitch, yaw, roll):
    """Quaternion.Euler(pitch, yaw, roll) as a matrix on Unity coordinates: about z, then x, then y."""
    x, y, z = (math.radians(v) for v in (pitch, yaw, roll))
    rx = np.array([[1, 0, 0], [0, math.cos(x), -math.sin(x)], [0, math.sin(x), math.cos(x)]])
    ry = np.array([[math.cos(y), 0, math.sin(y)], [0, 1, 0], [-math.sin(y), 0, math.cos(y)]])
    rz = np.array([[math.cos(z), -math.sin(z), 0], [math.sin(z), math.cos(z), 0], [0, 0, 1]])
    return ry @ rx @ rz


def hip_for_aspect(hip, aspect, reference):
    """ViewModelMotion's narrow-screen scale of the hip x."""
    k = min(1.0, aspect / reference)
    return np.array([hip[0] * k, hip[1], hip[2]], float)


def project(pc, size, fov):
    """Camera-space points -> pixel coordinates (x right, y down from the top left) and z."""
    w, h = size
    f = (h / 2.0) / math.tan(math.radians(fov) / 2.0)
    z = pc[:, 2]
    zs = np.where(np.abs(z) < 1e-9, 1e-9, z)
    return np.stack([w / 2.0 + pc[:, 0] / zs * f, h / 2.0 - pc[:, 1] / zs * f], 1), z


def zbuffer(sv, z, tris, window, near, attr):
    """Nearest triangle per pixel in window (x0, y0, x1, y1): (triangle index or -1, the per-vertex
    attr interpolated there, perspective correct). sv: pixel coordinates of the vertices, z: their
    camera depth."""
    x0, y0, x1, y1 = window
    W, H = x1 - x0, y1 - y0
    best = np.zeros((H, W))                       # 1/z of the nearest surface so far (0: nothing)
    ids = np.full((H, W), -1, dtype=np.int64)
    val = np.full((H, W), np.nan)
    a, b, c = (sv[tris[:, k]] for k in range(3))
    za, zb, zc = (z[tris[:, k]] for k in range(3))
    aa, ab, ac = (attr[tris[:, k]] for k in range(3))
    lo = np.minimum(np.minimum(a, b), c)
    hi = np.maximum(np.maximum(a, b), c)
    keep = (np.minimum(np.minimum(za, zb), zc) > near) & (hi[:, 0] >= x0) & (lo[:, 0] < x1) & (hi[:, 1] >= y0) & (lo[:, 1] < y1)
    for t in np.nonzero(keep)[0]:
        px0 = max(int(math.ceil(lo[t, 0] - 0.5)), x0)
        px1 = min(int(math.floor(hi[t, 0] - 0.5)), x1 - 1)
        py0 = max(int(math.ceil(lo[t, 1] - 0.5)), y0)
        py1 = min(int(math.floor(hi[t, 1] - 0.5)), y1 - 1)
        if px1 < px0 or py1 < py0:
            continue
        gx, gy = np.meshgrid(np.arange(px0, px1 + 1) + 0.5, np.arange(py0, py1 + 1) + 0.5)
        A, B, C = a[t], b[t], c[t]
        area = (B[0] - A[0]) * (C[1] - A[1]) - (B[1] - A[1]) * (C[0] - A[0])
        if abs(area) < 1e-12:
            continue
        w0 = ((B[0] - gx) * (C[1] - gy) - (B[1] - gy) * (C[0] - gx)) / area
        w1 = ((C[0] - gx) * (A[1] - gy) - (C[1] - gy) * (A[0] - gx)) / area
        w2 = 1.0 - w0 - w1
        inside = (w0 >= 0) & (w1 >= 0) & (w2 >= 0)
        if not inside.any():
            continue
        iz = w0 / za[t] + w1 / zb[t] + w2 / zc[t]
        sl = (slice(py0 - y0, py1 - y0 + 1), slice(px0 - x0, px1 - x0 + 1))
        win = inside & (iz > best[sl])
        if not win.any():
            continue
        best[sl][win] = iz[win]
        ids[sl][win] = t
        val[sl][win] = ((w0 * aa[t] / za[t] + w1 * ab[t] / zb[t] + w2 * ac[t] / zc[t]) / iz)[win]
    return ids, val


def tip_pixels(co, tri, rig, size, th, occluders=None):
    """(visible muzzle-end pixels, muzzle-end pixels with only the weapon's front drawn, muzzle pixel)
    at the hip pose on a screen of size. A pixel counts when its nearest surface is the weapon's and
    lies within tip_mm of the weapon's front (model z, interpolated)."""
    zmax = float(co[:, 2].max())
    zcut = zmax - th["tip_mm"] / 1000.0
    R = euler(*rig.get("hipRot", [0, 0, 0]))
    pos = hip_for_aspect(rig["hip"], size[0] / size[1], th["reference_aspect"])
    V, F = co, tri
    attr = co[:, 2]
    if occluders is not None and len(occluders[0]):
        V = np.concatenate([co, occluders[0]])
        F = np.concatenate([tri, occluders[1] + len(co)])
        attr = np.concatenate([co[:, 2], np.full(len(occluders[0]), -1e9)])
    pc = V @ R.T + pos
    sv, z = project(pc, size, th["fov"])
    m = np.array(rig["muzzle"], float) @ R.T + pos
    msv, _ = project(m[None, :], size, th["fov"])
    # the window: the front tip_mm's box (the cross-section of the vertices there) on the screen
    fr = co[co[:, 2] > zcut]
    corners = np.array([[x, y, zz] for x in (fr[:, 0].min(), fr[:, 0].max()) for y in (fr[:, 1].min(), fr[:, 1].max())
                        for zz in (zcut, zmax)]) @ R.T + pos
    if (corners[:, 2] <= th["near"]).any():
        return 0, 0, msv[0].tolist()
    cs, _ = project(corners, size, th["fov"])
    pad = 8
    w, h = size
    win = (max(int(cs[:, 0].min()) - pad, 0), max(int(cs[:, 1].min()) - pad, 0),
           min(int(cs[:, 0].max()) + pad + 1, w), min(int(cs[:, 1].max()) + pad + 1, h))
    if win[2] <= win[0] or win[3] <= win[1]:
        return 0, 0, msv[0].tolist()
    ids, val = zbuffer(sv, z, F, win, th["near"], attr)
    seen = int(((ids >= 0) & (ids < len(tri)) & (val > zcut)).sum())
    front = F[:len(tri)][co[tri].max(axis=1)[:, 2] > zcut]
    ids2, val2 = zbuffer(sv, z, front, win, th["near"], attr)
    return seen, int(((ids2 >= 0) & (val2 > zcut)).sum()), msv[0].tolist()


def point_mesh_distance(p, co, tri):
    """Distance from a point to the nearest point of a triangle mesh (Ericson's closest point)."""
    a, b, c = co[tri[:, 0]], co[tri[:, 1]], co[tri[:, 2]]
    ab, ac, ap = b - a, c - a, p - a
    d1, d2 = (ab * ap).sum(1), (ac * ap).sum(1)
    bp = p - b
    d3, d4 = (ab * bp).sum(1), (ac * bp).sum(1)
    cp = p - c
    d5, d6 = (ab * cp).sum(1), (ac * cp).sum(1)
    va = d3 * d6 - d5 * d4
    vb = d5 * d2 - d1 * d6
    vc = d1 * d4 - d3 * d2
    den = np.where(np.abs(va + vb + vc) < 1e-30, 1e-30, va + vb + vc)
    v = vb / den
    w = vc / den
    q = a + ab * v[:, None] + ac * w[:, None]                     # inside the face
    with np.errstate(divide="ignore", invalid="ignore"):
        t_ab = np.clip(d1 / np.where(d1 - d3 == 0, 1e-30, d1 - d3), 0, 1)
        t_ac = np.clip(d2 / np.where(d2 - d6 == 0, 1e-30, d2 - d6), 0, 1)
        t_bc = np.clip((d4 - d3) / np.where((d4 - d3) + (d5 - d6) == 0, 1e-30, (d4 - d3) + (d5 - d6)), 0, 1)
    e_ab = a + ab * t_ab[:, None]
    e_ac = a + ac * t_ac[:, None]
    e_bc = b + (c - b) * t_bc[:, None]
    region_face = (va > 0) & (vb > 0) & (vc > 0)
    cands = np.stack([e_ab, e_ac, e_bc, a, b, c], 1)
    dist_edges = np.linalg.norm(cands - p, axis=2).min(1)
    dist_face = np.linalg.norm(q - p, axis=1)
    return float(np.where(region_face, np.minimum(dist_face, dist_edges), dist_edges).min())


def check(co, tri, rig, th=None, occluders=None):
    """(fails, warnings, report) for one weapon. co, tri: LOD0 in Unity model space (m);
    occluders: (vertices, triangles) of the posed hands in the same space, or None."""
    th = dict(TH, **(th or {}))
    fails, warns, rep = [], [], {}
    zmax, zmin = float(co[:, 2].max()), float(co[:, 2].min())
    m = np.array(rig["muzzle"], float)
    front = co[co[:, 2] > zmax - 0.015]
    rep["muzzle_front_mm"] = round((m[2] - zmax) * 1000, 2)
    if abs(m[2] - zmax) * 1000 > th["socket_front_mm"]:
        fails.append("muzzle socket %.1f mm from the front of the mesh (z %.4f, front %.4f; mm units or a wrong end?)"
                     % ((m[2] - zmax) * 1000, m[2], zmax))
    if m[2] < (zmin + zmax) / 2:
        fails.append("muzzle socket is in the rear half of the mesh (a socket at the butt or a model turned round)")
    if not (front[:, 0].min() - 0.002 <= m[0] <= front[:, 0].max() + 0.002 and front[:, 1].min() - 0.002 <= m[1] <= front[:, 1].max() + 0.002):
        fails.append("muzzle socket (x, y) outside the cross-section of the front 15 mm")
    if "eject" in rig:
        e = np.array(rig["eject"], float)
        near = point_mesh_distance(e, co, tri)
        rep["eject_to_surface_mm"] = round(near * 1000, 1)
        rep["eject_side_mm"] = round(e[0] * 1000, 1)
        if e[0] < 0.0:
            fails.append("eject socket on the left (x %.1f mm): Unity +x is the weapon's right, the port is on the right" % (e[0] * 1000))
        if not (zmin <= e[2] <= zmax) or near * 1000 > th["eject_surface_mm"]:
            fails.append("eject socket not on the receiver (%.0f mm from the surface)" % (near * 1000))
    if "hip" not in rig:
        fails.append("no hip pose in the rig file")
        return fails, warns, rep
    R = euler(*rig.get("hipRot", [0, 0, 0]))
    bore = R @ np.array([0.0, 0.0, 1.0])
    tv = math.tan(math.radians(th["fov"]) / 2)
    lim = 1 - 2 * th["screen_margin"]
    rep["aspects"] = {}
    for w, h in th["sizes"]:
        a = w / h
        key = "%.2f" % a
        pos = hip_for_aspect(rig["hip"], a, th["reference_aspect"])
        mc = R @ m + pos
        sx, sy = mc[0] / (mc[2] * tv * a), mc[1] / (mc[2] * tv)
        ang = math.degrees(math.acos(float(np.clip(np.dot(bore, mc / np.linalg.norm(mc)), -1, 1))))
        r = {"muzzle_screen": [round((sx + 1) / 2, 3), round((1 - sy) / 2, 3)], "bore_deg": round(ang, 1)}
        rep["aspects"][key] = r
        if mc[2] <= 0 or abs(sx) > lim or abs(sy) > lim:
            fails.append("hip: muzzle off screen or within %d%% of an edge on %.2f:1 (at %.0f%%, %.0f%% of the screen)" % (
                th["screen_margin"] * 100, a, r["muzzle_screen"][0] * 100, r["muzzle_screen"][1] * 100))
            continue
        if ang < th["bore_min_deg"]:
            fails.append("hip: bore %.1f deg from the eye's ray to the muzzle on %.2f:1 (< %.0f): seen end on" % (ang, a, th["bore_min_deg"]))
        elif ang < th["bore_target_deg"]:
            warns.append("hip: bore %.1f deg on %.2f:1 (target %.0f)" % (ang, a, th["bore_target_deg"]))
        seen, alone, _ = tip_pixels(co, tri, rig, (w, h), th, occluders)
        r["tip_px"], r["tip_px_unoccluded"] = seen, alone
        if seen < th["tip_px_min"]:
            fails.append("hip: %d px of the muzzle end (front %.0f mm) visible on %.2f:1 at %dx%d (< %d; %d with nothing in front)"
                         % (seen, th["tip_mm"], a, w, h, th["tip_px_min"], alone))
    return fails, warns, rep


def mutations(rig, co):
    """Broken copies of a rig file that the check must fail: (name, rig, the fail text expected)."""
    out = []
    zmin = float(co[:, 2].min())
    r = dict(rig, muzzle=[rig["muzzle"][0], rig["muzzle"][1], zmin])
    out.append(("socket at the butt", r, "muzzle socket"))
    r = dict(rig, muzzle=[v * 1000 for v in rig["muzzle"]], eject=[v * 1000 for v in rig.get("eject", [0.01, 0, 0])])
    out.append(("rig in millimetres", r, "muzzle socket"))
    if "eject" in rig:
        e = list(rig["eject"])
        r = dict(rig, eject=[-abs(e[0]) - 0.004, e[1], e[2]])
        out.append(("eject mirrored to the left", r, "eject socket"))
    r = dict(rig, hip=[rig["hip"][0] + 0.6, rig["hip"][1], rig["hip"][2]])
    out.append(("hip off screen", r, "hip: muzzle off screen"))
    return out


def self_test_mutations(co, tri, rig, th=None, occluders=None):
    """Runs the mutations on a real weapon: the names of those the check wrongly passed."""
    missed = []
    for name, r, expect in mutations(rig, co):
        f, _, _ = check(co, tri, r, th, occluders)
        if not any(expect in x for x in f):
            missed.append(name)
    return missed


# ----------------------------------------------------------------------------- synthetic weapon


def _box(x0, x1, y0, y1, z0, z1):
    v = np.array([[x, y, z] for x in (x0, x1) for y in (y0, y1) for z in (z0, z1)], float)
    f = [(0, 1, 3), (0, 3, 2), (4, 6, 7), (4, 7, 5), (0, 4, 5), (0, 5, 1), (2, 3, 7), (2, 7, 6),
         (0, 2, 6), (0, 6, 4), (1, 5, 7), (1, 7, 3)]
    return v, np.array(f)


def _tube(r, z0, z1, cy, n=16):
    a = np.linspace(0, 2 * math.pi, n, endpoint=False)
    ring0 = np.stack([r * np.cos(a), cy + r * np.sin(a), np.full(n, z0)], 1)
    ring1 = np.stack([r * np.cos(a), cy + r * np.sin(a), np.full(n, z1)], 1)
    v = np.concatenate([ring0, ring1, [[0, cy, z0], [0, cy, z1]]])
    f = []
    for i in range(n):
        j = (i + 1) % n
        f += [(i, j, n + j), (i, n + j, n + i), (2 * n, j, i), (2 * n + 1, n + i, n + j)]
    return v, np.array(f)


def _join(*parts):
    vs, fs, base = [], [], 0
    for v, f in parts:
        vs.append(v)
        fs.append(f + base)
        base += len(v)
    return np.concatenate(vs), np.concatenate(fs)


def synthetic():
    """A carbine-like test piece: receiver, stock, handguard, a barrel 12 cm past the handguard, a front sight."""
    co, tri = _join(_box(-0.016, 0.016, -0.02, 0.08, -0.10, 0.16),      # receiver
                    _box(-0.02, 0.02, -0.06, 0.06, -0.34, -0.10),       # stock
                    _box(-0.022, 0.022, 0.0, 0.07, 0.16, 0.36),         # handguard
                    _tube(0.008, 0.36, 0.48, 0.035),                    # barrel
                    _box(-0.006, 0.006, 0.06, 0.10, 0.33, 0.35))        # front sight
    import os
    here = os.path.dirname(os.path.abspath(__file__))
    if here not in sys.path:
        sys.path.insert(0, here)
    import fp_camera
    hip, hip_rot = fp_camera.hip_pose("long")   # the shipping long-gun hip, so the self-test follows it
    rig = {"muzzle": [0.0, 0.035, 0.48], "eject": [0.016, 0.04, 0.05], "hip": hip, "hipRot": hip_rot}
    return co, tri, rig


def self_test():
    co, tri, rig = synthetic()
    th = dict(TH, tip_px_min=60)
    results = []
    f, w, rep = check(co, tri, rig, th)
    results.append(("synthetic carbine passes", not f, f, rep))
    for name, r, expect in mutations(rig, co):
        f, _, _ = check(co, tri, r, th)
        results.append((name + " fails", any(expect in x for x in f), f, None))
    # a hood that swallows the muzzle: a closed box round the last 6 cm
    hood = _box(-0.03, 0.03, -0.01, 0.09, 0.43, 0.50)
    co2, tri2 = _join((co, tri), hood)
    co2 = co2.copy()
    f, _, _ = check(co, tri, dict(rig, muzzle=[0.0, 0.035, 0.48]), th, occluders=hood)
    results.append(("a hood over the muzzle fails (tip px)", any("px of the muzzle end" in x for x in f), f, None))
    # end on: the weapon turned so the bore points at the eye
    f, _, _ = check(co, tri, dict(rig, hip=[0.03, -0.05, 0.40], hipRot=[-6.0, 4.5, 0.0]), th)
    results.append(("an end-on pose fails (bore)", any("bore" in x for x in f), f, None))
    ok = True
    for name, good, f, rep in results:
        ok &= good
        print("%-45s %s%s" % (name, "ok" if good else "WRONG", "" if good else "  " + "; ".join(f)))
        if rep:
            print("    ", rep)
    return ok


if __name__ == "__main__":
    if "--self-test" in sys.argv:
        sys.exit(0 if self_test() else 1)
    print(__doc__)

"""
One definition of a bad triangle for gate v2 and the part kit (kit/core.py health()), so a mesh the
kit calls clean is clean to the gate. Numpy only; coordinates in mm.

  degenerate   shortest edge under weld_mm (two corners merge when Unity welds vertices) OR area under
               min_area_mm2 (no usable normal or tangent: shades as a speck). Edge length, not a
               rounding grid: two corners 0.001 mm apart on either side of a grid line are caught too.
  sliver       not degenerate, smallest angle under sliver_deg: long thin triangles that alias in
               shading and in the bake (decimation fans, planar n-gons triangulated as fans).

    from meshcheck import triangle_health, summary
"""
import numpy as np

DEFAULTS = {"weld_mm": 0.01, "min_area_mm2": 1e-4, "sliver_deg": 1.0}


def triangle_health(co_mm, tri, weld_mm=DEFAULTS["weld_mm"], min_area_mm2=DEFAULTS["min_area_mm2"],
                    sliver_deg=DEFAULTS["sliver_deg"]):
    """Per triangle: {"degenerate": bool, "sliver": bool, "shortest_mm", "area_mm2", "min_angle_deg"}."""
    co = np.asarray(co_mm, dtype=np.float64)
    tri = np.asarray(tri, dtype=np.int64)
    if len(tri) == 0:
        z = np.zeros(0)
        return {"degenerate": z.astype(bool), "sliver": z.astype(bool), "shortest_mm": z, "area_mm2": z, "min_angle_deg": z}
    P = co[tri]
    e = np.stack([P[:, 1] - P[:, 0], P[:, 2] - P[:, 1], P[:, 0] - P[:, 2]], axis=1)      # (T, 3, 3)
    L = np.linalg.norm(e, axis=2)
    area = np.linalg.norm(np.cross(e[:, 0], -e[:, 2]), axis=1) / 2.0
    shortest = L.min(axis=1)

    def ang(u, v, nu, nv):
        cs = np.einsum("ij,ij->i", u, v) / np.maximum(nu * nv, 1e-30)
        return np.degrees(np.arccos(np.clip(cs, -1.0, 1.0)))
    a0 = ang(e[:, 0], -e[:, 2], L[:, 0], L[:, 2])
    a1 = ang(e[:, 1], -e[:, 0], L[:, 1], L[:, 0])
    a2 = 180.0 - a0 - a1
    min_angle = np.minimum(np.minimum(a0, a1), a2)
    degenerate = (shortest < weld_mm) | (area < min_area_mm2)
    sliver = ~degenerate & (min_angle < sliver_deg)
    return {"degenerate": degenerate, "sliver": sliver, "shortest_mm": shortest, "area_mm2": area,
            "min_angle_deg": min_angle}


def summary(co_mm, tri, weld_mm=DEFAULTS["weld_mm"], min_area_mm2=DEFAULTS["min_area_mm2"],
            sliver_deg=DEFAULTS["sliver_deg"]):
    """Counts: tris, degenerate, slivers and their share, open and non-manifold edges after a weld."""
    h = triangle_health(co_mm, tri, weld_mm, min_area_mm2, sliver_deg)
    tri = np.asarray(tri, dtype=np.int64)
    out = {"tris": int(len(tri)), "degenerate_tris": int(h["degenerate"].sum()), "sliver_tris": int(h["sliver"].sum()),
           "sliver_share": round(float(h["sliver"].mean()) if len(tri) else 0.0, 4)}
    if len(tri):
        key = np.round(np.asarray(co_mm, dtype=np.float64) / weld_mm).astype(np.int64)
        _, inv = np.unique(key, axis=0, return_inverse=True)
        t = inv.ravel()[tri]
        good = (t[:, 0] != t[:, 1]) & (t[:, 1] != t[:, 2]) & (t[:, 2] != t[:, 0])
        tg = t[good]
        e = np.sort(np.concatenate([tg[:, [0, 1]], tg[:, [1, 2]], tg[:, [2, 0]]]), axis=1)
        _, cnt = np.unique(e, axis=0, return_counts=True)
        out["open_edges"] = int((cnt == 1).sum())
        out["nonmanifold_edges"] = int((cnt > 2).sum())
    else:
        out["open_edges"] = out["nonmanifold_edges"] = 0
    return out

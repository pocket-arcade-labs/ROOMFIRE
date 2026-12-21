"""
UV layout for the part kit (art pipeline v2, round 1 review M1): every part unwrapped on its own,
its islands turned to the part's axes, scaled to a texel density in pixels per millimetre of the
final map, and all parts packed into one atlas with a fixed pixel margin, so a hero part (a receiver
half) gets 8 px/mm and a pin or lever 4 px/mm on a 4096 map whatever else shares the atlas.

    from kit import uv
    report = uv.layout([(lower, 8.0), (upper, 8.0), (pins, 4.0)], size=4096, margin_px=16)

Objects are in millimetres (the kit's unit) or metres (scale "unit_mm"). The report holds, per object,
the islands, the measured density (area-weighted median px/mm, and its 10th and 90th percentiles,
which show how much the unwrap stretched), and for the atlas the used share and whether every island
landed inside the unit square. A layout that does not fit raises: lower the densities or the margin,
or give the weapon a larger map, never let the packer shrink a hero part silently.
"""
import math

import bpy
import numpy as np


def _uv_and_area(o):
    """Per triangle: UV area (unit square) and surface area (object units^2), from the evaluated mesh."""
    me = o.data
    me.calc_loop_triangles()
    nt = len(me.loop_triangles)
    loops = np.empty(nt * 3, np.int64)
    me.loop_triangles.foreach_get("loops", loops)
    verts = np.empty(nt * 3, np.int64)
    me.loop_triangles.foreach_get("vertices", verts)
    co = np.empty(len(me.vertices) * 3)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3) @ np.array(o.matrix_world)[:3, :3].T
    uv = np.empty(len(me.loops) * 2)
    me.uv_layers.active.data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 2)[loops].reshape(-1, 3, 2)
    p = co[verts].reshape(-1, 3, 3)
    a3 = np.linalg.norm(np.cross(p[:, 1] - p[:, 0], p[:, 2] - p[:, 0]), axis=1) / 2
    e1, e2 = uv[:, 1] - uv[:, 0], uv[:, 2] - uv[:, 0]
    a2 = np.abs(e1[:, 0] * e2[:, 1] - e1[:, 1] * e2[:, 0]) / 2
    return uv, a2, a3, verts.reshape(-1, 3)


def _wquant(v, w, qs):
    o = np.argsort(v)
    c = np.cumsum(w[o])
    return [float(v[o][min(np.searchsorted(c, q * c[-1]), len(o) - 1)]) for q in qs]


def _select_only(objs):
    bpy.ops.object.mode_set(mode="OBJECT") if bpy.context.object and bpy.context.object.mode != "OBJECT" else None
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]


def unwrap(o, angle_deg=55.0):
    """Angle-based islands (smart projection, no scaling to bounds) on one object."""
    if not o.data.uv_layers:
        o.data.uv_layers.new(name="UVMap")
    _select_only([o])
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(angle_deg), island_margin=0.0, area_weight=0.0,
                             correct_aspect=True, scale_to_bounds=False)
    bpy.ops.object.mode_set(mode="OBJECT")


def scale_uv(o, factor, centre=(0.0, 0.0)):
    uv = np.empty(len(o.data.loops) * 2)
    lay = o.data.uv_layers.active.data
    lay.foreach_get("uv", uv)
    uv = uv.reshape(-1, 2)
    uv = (uv - centre) * factor + centre
    lay.foreach_set("uv", uv.ravel())


def layout(items, size=4096, margin_px=16, unit_mm=1.0, angle_deg=55.0):
    """items: [(object, px_per_mm)]. Unwraps each object, scales its islands so the median density is
    px_per_mm on a size x size map, packs every island of every object together (no rescaling, islands
    turned to their axis-aligned minimum box, margin_px between them) and checks the result."""
    rep = {"size": size, "margin_px": margin_px, "objects": {}}
    for o, dens in items:
        unwrap(o, angle_deg)
        uv, a2, a3, _ = _uv_and_area(o)
        a3_mm = a3 * unit_mm ** 2
        cur = math.sqrt(a2.sum() / max(a3_mm.sum(), 1e-12)) * size           # px per mm now
        scale_uv(o, dens / max(cur, 1e-12))
    objs = [o for o, _ in items]
    _select_only(objs)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.pack_islands(udim_source="CLOSEST_UDIM", rotate=True, rotate_method="AXIS_ALIGNED", scale=False,
                            merge_overlap=False, margin_method="ADD", margin=margin_px / float(size),
                            shape_method="CONCAVE")
    bpy.ops.object.mode_set(mode="OBJECT")
    lo, hi = np.full(2, np.inf), np.full(2, -np.inf)
    used = 0.0
    for o, dens in items:
        uv, a2, a3, vt = _uv_and_area(o)
        a3_mm = a3 * unit_mm ** 2
        d = np.sqrt(a2 / np.maximum(a3_mm, 1e-12)) * size
        ok = a3_mm > 1e-6
        q = _wquant(d[ok], a3_mm[ok], [0.1, 0.5, 0.9])
        isl = islands(vt, uv)
        rep["objects"][o.name] = {"target_px_per_mm": dens, "px_per_mm_p10_p50_p90": [round(v, 2) for v in q],
                                  "islands": isl, "uv_area_share": round(float(a2.sum()), 4)}
        used += float(a2.sum())
        lo = np.minimum(lo, uv.reshape(-1, 2).min(0))
        hi = np.maximum(hi, uv.reshape(-1, 2).max(0))
    rep["atlas_used_share"] = round(used, 4)
    rep["uv_bounds"] = [[round(float(v), 4) for v in lo], [round(float(v), 4) for v in hi]]
    rep["fits"] = bool((lo >= -1e-6).all() and (hi <= 1 + 1e-6).all())
    if not rep["fits"]:
        raise RuntimeError("UV layout does not fit the unit square at these densities: %s" % rep)
    return rep


def islands(vert, uv):
    """Number of UV islands: union-find over (vertex, UV) corners of the triangles (bake_masks.py's rule)."""
    key = np.concatenate([vert.reshape(-1, 1), np.round(uv.reshape(-1, 2) * 2 ** 20).astype(np.int64)], 1)
    _, inv = np.unique(key, axis=0, return_inverse=True)
    inv = inv.reshape(-1, 3)
    parent = np.arange(inv.max() + 1)

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    for a, b, c in inv:
        ra = find(a)
        parent[find(b)] = ra
        parent[find(c)] = ra
    return len({find(i) for i in inv[:, 0]})

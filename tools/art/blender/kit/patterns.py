"""
Height patterns: checkering, knurl, stipple, serrations.

Two uses of one definition:
  1. numpy height fields (no Blender needed): height(u, v) in mm, 0 = the surface, negative = cut
     in. height_image() rasterises one, normal_from_height() turns it into a tangent-space normal
     map (OpenGL / Unity convention, +y up) for the texture composer.
  2. floater meshes for the bake: a displaced grid that lies on the low poly's surface and only
     the normal bake sees (floater_plane, floater_cylinder). Silhouette-carrying serrations (a
     pistol slide, a flash-hider slot) are real geometry instead (hp_sdf.subtract of serration
     cutters, see serration_cutters()).

Sizes (mm): grip checkering 1.3 mm pitch (M9 panels, measured), 0.4 to 0.5 deep with 0.1 to 0.2
mm flats; diamond knurl 0.8 to 1.2 mm pitch at 90 degrees; slide serrations 2.0 mm pitch on the M9
slanted 17 degrees; stipple 0.6 to 1.2 mm cells.
"""
import math

import numpy as np


# ============================================================================= height functions


def _groove(s, depth, flat, profile="v"):
    """Height across a family of parallel grooves; s in pitch units (groove centres at integers)."""
    d = np.abs(s - np.round(s))                     # 0 at a groove centre, 0.5 midway
    land = 0.5 * flat                               # half the flat top, in pitch units
    edge = 0.5 - land
    if profile == "square":
        return np.where(d < edge * 0.5, -depth, 0.0)
    if profile == "round":
        x = np.clip(d / max(edge, 1e-6), 0.0, 1.0)
        return -depth * np.sqrt(np.clip(1.0 - x * x, 0.0, 1.0))
    return -depth * np.clip(1.0 - d / max(edge, 1e-6), 0.0, 1.0)


def checkering(u, v, pitch=1.3, angle=90.0, depth=0.45, flat=0.12, rotate=0.0):
    """Diamond checkering: two families of V grooves crossing at `angle` degrees (90 = square
    diamonds, 60 = long diamonds along u), pyramids with flat tops (flat: share of the pitch)."""
    r = math.radians(rotate)
    uu, vv = u * math.cos(r) + v * math.sin(r), -u * math.sin(r) + v * math.cos(r)
    a = math.radians(angle / 2)
    s1 = (uu * math.sin(a) + vv * math.cos(a)) / pitch
    s2 = (uu * math.sin(a) - vv * math.cos(a)) / pitch
    return np.minimum(_groove(s1, depth, flat), _groove(s2, depth, flat))


def knurl(u, v, pitch=1.0, kind="diamond", depth=0.3, flat=0.05):
    """Knurling: diamond (two 45 degree families, sharp points) or straight (along v)."""
    if kind == "straight":
        return _groove(u / pitch, depth, flat)
    return checkering(u, v, pitch=pitch, angle=90.0, depth=depth, flat=flat, rotate=45.0)


def serrations(u, v, pitch=2.0, angle=0.0, depth=0.5, flat=0.35, profile="v"):
    """Parallel grooves across u (lines of constant u when angle = 0), slanted by angle degrees."""
    a = math.radians(angle)
    s = (u * math.cos(a) + v * math.sin(a)) / pitch
    return _groove(s, depth, flat, profile)


def stipple(u, v, cell=0.9, radius=0.42, depth=0.18, jitter=0.8, seed=7, bumps=False):
    """Stipple: one round dimple (or bump) per jittered cell, radius and depth varied +-25 %. The
    hand-burned stipple of a polymer frame reads as this at arm's length."""
    ci, cj = np.floor(u / cell).astype(np.int64), np.floor(v / cell).astype(np.int64)
    best = np.zeros_like(u, dtype=float)
    for di in (-1, 0, 1):
        for dj in (-1, 0, 1):
            i, j = ci + di, cj + dj
            h = (i * 73856093 ^ j * 19349663 ^ seed * 83492791) & 0xFFFFFF
            h2 = (h * 2654435761) & 0xFFFFFF
            h3 = (h2 * 2246822519) & 0xFFFFFF
            jx, jy = (h / 0xFFFFFF - 0.5) * jitter, (h2 / 0xFFFFFF - 0.5) * jitter
            rr = radius * (0.75 + 0.5 * (h3 / 0xFFFFFF))
            px, py = (i + 0.5 + jx) * cell, (j + 0.5 + jy) * cell
            d2 = ((u - px) ** 2 + (v - py) ** 2) / (rr * rr)
            cap = np.sqrt(np.clip(1.0 - d2, 0.0, 1.0)) * depth * (rr / radius)
            best = np.maximum(best, cap)
    return best if bumps else -best


PATTERNS = {"checkering": checkering, "knurl": knurl, "serrations": serrations, "stipple": stipple}


# ============================================================================= images


def height_image(fn, w_mm, h_mm, px_per_mm=20.0, **kw):
    """Height field (mm) of fn over a w_mm x h_mm patch, row 0 at the top (v = h_mm)."""
    nx, ny = max(2, int(round(w_mm * px_per_mm))), max(2, int(round(h_mm * px_per_mm)))
    u = (np.arange(nx) + 0.5) / px_per_mm
    v = h_mm - (np.arange(ny) + 0.5) / px_per_mm
    U, V = np.meshgrid(u, v)
    return fn(U, V, **kw)


def normal_from_height(h, mm_per_px, strength=1.0):
    """Tangent-space normal map (float RGB 0..1, OpenGL / Unity: +x right, +y up) of a height field
    (mm) with rows running down."""
    dy, dx = np.gradient(h * strength, mm_per_px)
    n = np.dstack([-dx, dy, np.ones_like(h)])       # rows run down: +v is -row
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    return n * 0.5 + 0.5


def slope_stats(h, mm_per_px):
    """Tilt of the pattern's surface normal (degrees): p50, p90 (for the gate v2 detail metric)."""
    dy, dx = np.gradient(h, mm_per_px)
    t = np.degrees(np.arctan(np.hypot(dx, dy)))
    return float(np.percentile(t, 50)), float(np.percentile(t, 90))


# ============================================================================= floater meshes (Blender)


def _inside(poly, x, y):
    """Even-odd point-in-polygon for arrays x, y."""
    p = np.asarray(poly, float)
    inside = np.zeros_like(x, dtype=bool)
    xj, yj = p[-1]
    for xi, yi in p:
        cond = ((yi > y) != (yj > y)) & (x < (xj - xi) * (y - yi) / ((yj - yi) + 1e-30) + xi)
        inside ^= cond
        xj, yj = xi, yi
    return inside


def _grid_mesh(name, P, mask_q):
    """Mesh from a (ny, nx, 3) point grid keeping the quads where mask_q (ny-1, nx-1) is true."""
    import bpy
    from . import core
    ny, nx, _ = P.shape
    qi, qj = np.nonzero(mask_q)
    used = np.zeros((ny, nx), bool)
    for a, b in ((0, 0), (0, 1), (1, 1), (1, 0)):
        used[qi + a, qj + b] = True
    idx = -np.ones((ny, nx), np.int64)
    idx[used] = np.arange(used.sum())
    verts = P[used]
    quads = np.stack([idx[qi, qj], idx[qi, qj + 1], idx[qi + 1, qj + 1], idx[qi + 1, qj]], 1)
    me = bpy.data.meshes.new(name)
    me.vertices.add(len(verts))
    me.vertices.foreach_set("co", verts.astype(np.float32).ravel())
    me.loops.add(len(quads) * 4)
    me.loops.foreach_set("vertex_index", quads.ravel().astype(np.int32))
    me.polygons.add(len(quads))
    me.polygons.foreach_set("loop_start", (np.arange(len(quads)) * 4).astype(np.int32))
    me.update(calc_edges=True)
    me.validate()
    o = bpy.data.objects.new(name, me)
    core.collection().objects.link(o)
    core.shade_smooth(o)
    return o


def floater_plane(name, fn, outline, res_mm=0.05, **kw):
    """Normal-only floater on a flat face: a grid over the outline's (u, v) bounding box at res_mm,
    quads inside the outline kept, z displaced by fn(u, v, **kw). Local frame: u = x, v = y, z out of
    the face, z = 0 the face (place it with core.place)."""
    p = np.asarray(outline, float)
    u0, v0 = p.min(0)
    u1, v1 = p.max(0)
    nx, ny = int((u1 - u0) / res_mm) + 2, int((v1 - v0) / res_mm) + 2
    U, V = np.meshgrid(u0 + np.arange(nx) * res_mm, v0 + np.arange(ny) * res_mm)
    Z = fn(U, V, **kw)
    P = np.dstack([U, V, Z])
    cu, cv = (U[:-1, :-1] + U[1:, 1:]) / 2, (V[:-1, :-1] + V[1:, 1:]) / 2
    return _grid_mesh(name, P, _inside(p, cu, cv))


def floater_cylinder(name, fn, radius, y0, y1, a0_deg=0.0, a1_deg=360.0, res_mm=0.05, **kw):
    """Normal-only floater on a cylinder round the y axis (knurled pins, barrel nuts, grips of round
    section): u = arc length, v = y, displaced radially."""
    a0, a1 = math.radians(a0_deg), math.radians(a1_deg)
    arc_len = radius * (a1 - a0)
    nx, ny = int(arc_len / res_mm) + 2, int((y1 - y0) / res_mm) + 2
    U, Y = np.meshgrid(np.linspace(0, arc_len, nx), np.linspace(y0, y1, ny))
    R = radius + fn(U, Y, **kw)
    A = a0 + U / radius
    P = np.dstack([R * np.sin(A), Y, R * np.cos(A)])
    return _grid_mesh(name, P, np.ones((ny - 1, nx - 1), bool))


def serration_cutters(y0, y1, z0, z1, pitch=2.0, angle_deg=17.0, depth=0.5, groove_w=None, x_face=0.0, outward=1.0,
                      count=None, name="_serr"):
    """Geometry serrations for a flat side face (the plane x = x_face, outward +x if outward > 0):
    V-groove cutters across the face between y0..y1 and z0..z1, slanted angle_deg from vertical (tops
    toward +y), `count` grooves at `pitch` (default: as many as fit). Subtract them (hp_sdf.subtract
    or core.boolean). Returns one joined cutter object."""
    from . import core
    gw = groove_w or pitch * 0.62
    n = count or int((y1 - y0 - gw) // pitch) + 1
    span = (n - 1) * pitch
    start = (y0 + y1) / 2 - span / 2
    t = math.tan(math.radians(angle_deg))
    zc = (z0 + z1) / 2
    objs = []
    for k in range(n):
        yc = start + k * pitch
        # triangle section in (x, y): apex depth into the face, opening gw on the face (+0.5 above it)
        sec = [(x_face - outward * depth, yc), (x_face + outward * 1.0, yc - gw / 2 - 1.0 * gw / (2 * depth)),
               (x_face + outward * 1.0, yc + gw / 2 + 1.0 * gw / (2 * depth))]
        o = core.prism("%s%d" % (name, k), sec, z0 - 2.0, z1 + 2.0, "z")
        # slant: shear y by (z - zc) * t
        for vtx in o.data.vertices:
            vtx.co.y += (vtx.co.z - zc) * t
        objs.append(o)
    return core.join(objs, name)

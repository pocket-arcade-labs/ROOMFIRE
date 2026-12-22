"""
The breach a drone comes through (Defend the Room, spec section 4): a hole knocked through the player's
own wall, or their floor where no wall was found. Built from code, baked from a detailed copy.

    <blender python> -I tools/art/fx/breach.py --work DIR [--only S,M,L,F] [--stages high,bake,export,look]
        [--size 2048] [--samples 24] [--picture 1100x900] [--ship]

What is modelled, from the room inwards: the broken edge of the plaster, the brick faces it laid bare, a
half-brick wall broken along its courses with its mortar, the dark cavity behind with a torn conduit, and
the rubble on the sill. The wall itself is never modelled: it is the camera's picture, and Roomfire/Breach
takes the plaster's colour from it. Cracks are ribbons of their own that grow while the wall gives way
(Roomfire/BreachCracks), and Chunk0..8 are the pieces that fly out.

Models (one atlas, one material for all):
  Breach_S / _M / _L   a hole for the Skitter, the Warden, the Breacher
  Breach_F             a crater in the floor, for rooms where no wall was found
  Cover_*              the hole's outline as a flat sheet in the wall's plane: the depth punch
  Cracks_*             uv.x across the ribbon -1..1, uv.y when it has grown (0 first); second uv: metres from
                       the ribbon's middle to this edge, in the wall's plane as Unity has it
  Chunk0..8            three big, three middling, three small

Frame: millimetres while building, x right, z up, -y into the room, origin in the middle of the hole on the
wall's plane; ArtImportRules turns the import so that the room is Unity's +z (the drones' convention).

Breach_Color alpha: how much of the texel is plaster (it takes the room's colour). Breach_Surface: red and
green the tangent normal, blue occlusion.
"""
import math
import os
import shutil
import sys
import time

import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
sys.path[:0] = [os.path.join(REPO, "tools", "art", "blender")]
import hp_sdf as H  # noqa: E402
from kit import core  # noqa: E402

T0 = time.time()


def opt(flag, default):
    return sys.argv[sys.argv.index(flag) + 1] if flag in sys.argv else default


def log(*a):
    print("[breach %5.0fs]" % (time.time() - T0), *a, flush=True)


# width and height of the hole (mm), whether it stands on the floor, what the wall is made of, its depth
SIZES = {
    "S": dict(w=470, h=520, floor=True, core="brick", deep=620, seed=11, low=2600),
    "M": dict(w=660, h=800, floor=False, core="brick", deep=760, seed=23, low=3400),
    "L": dict(w=1130, h=1900, floor=True, core="brick", deep=900, seed=37, low=6200),
    "F": dict(w=900, h=900, floor=False, core="slab", deep=900, seed=41, low=3600),
}
PLASTER = 13.0                   # plaster on the bricks; the floor's tile and screed
BRICK = (215.0, 65.0)            # length and height of a brick's face
JOINT = 10.0
WALL = 115.0                     # back of the brick
VOXEL = 2.6

# ----------------------------------------------------------------------------- noise


def _hash(ix, iy, iz, seed):
    h = (ix * 374761393 + iy * 668265263 + iz * 2147483647 + seed * 1274126177) & 0xFFFFFFFF
    h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
    return ((h ^ (h >> 16)) & 0xFFFF) / 65535.0


def noise(p, scale, seed=0):
    """Value noise -1..1 with cubic falloff; p (n, 3) mm, scale mm per cell."""
    q = np.asarray(p, float) / scale
    i = np.floor(q).astype(np.int64)
    f = q - i
    f = f * f * (3 - 2 * f)
    out = 0.0
    for dx in (0, 1):
        for dy in (0, 1):
            for dz in (0, 1):
                w = (f[:, 0] if dx else 1 - f[:, 0]) * (f[:, 1] if dy else 1 - f[:, 1]) * (f[:, 2] if dz else 1 - f[:, 2])
                out = out + w * _hash(i[:, 0] + dx, i[:, 1] + dy, i[:, 2] + dz, seed)
    return out * 2 - 1


def fbm(p, scale, octaves=4, seed=0, gain=0.5):
    a, s, total, norm = 1.0, scale, 0.0, 0.0
    for k in range(octaves):
        total = total + a * noise(p, s, seed + 17 * k)
        norm += a
        a *= gain
        s *= 0.5
    return total / norm


def ridged(p, scale, octaves=3, seed=0):
    a, s, total, norm = 1.0, scale, 0.0, 0.0
    for k in range(octaves):
        total = total + a * (1 - np.abs(noise(p, s, seed + 31 * k)))
        norm += a
        a *= 0.5
        s *= 0.5
    return total / norm


# ----------------------------------------------------------------------------- outlines (x, z), mm


class Outline:
    """The hole's edge in the brick as a radius over the angle, and tests against it."""

    def __init__(self, d, rng):
        self.d = d
        a, b = d["w"] / 2.0, d["h"] / 2.0
        n = 720
        t = np.linspace(0, 2 * math.pi, n, endpoint=False)
        c, s = np.cos(t), np.sin(t)
        e = 2.7
        r = (np.abs(c / a) ** e + np.abs(s / b) ** e) ** (-1 / e)
        wob = np.zeros(n)
        for k, amp in ((2, 0.05), (3, 0.06), (5, 0.045), (8, 0.03), (13, 0.02)):
            wob += amp * np.cos(k * t + rng.uniform(0, 2 * math.pi))
        r = r * (1 + wob * (0.8 if d["floor"] else 1.0))
        if d["floor"]:                                       # straight down to the floor below the middle
            low = s < -0.05
            side = a * (1 + 0.5 * wob)
            r[low] = np.minimum(side[low] / np.maximum(np.abs(c[low]), 1e-3), b / np.maximum(-s[low], 1e-3))
        self.t, self.r = t, r

    def radius(self, x, z):
        ang = np.mod(np.arctan2(z, x), 2 * math.pi)
        return np.interp(ang, np.append(self.t, 2 * math.pi), np.append(self.r, self.r[0]))

    def out(self, x, z):
        """Distance outside the edge along the ray from the middle (mm; negative inside)."""
        return np.hypot(x, z) - self.radius(x, z)

    def points(self, grow=0.0, n=720):
        t = np.linspace(0, 2 * math.pi, n, endpoint=False)
        r = np.interp(t, np.append(self.t, 2 * math.pi), np.append(self.r, self.r[0])) + grow
        return np.stack([np.cos(t) * r, np.sin(t) * r], -1)


def plaster_edge(ol, d, rng):
    """The plaster broke further out than the brick, in straight runs with corners: (x, z) of its front edge."""
    per = float(np.linalg.norm(np.diff(ol.points(), axis=0, append=ol.points()[:1]), axis=1).sum())
    n = max(16, int(per / 85))
    t = (np.arange(n) + rng.uniform(-0.36, 0.36, n)) * 2 * math.pi / n
    reach = rng.gamma(2.2, 17.0, n).clip(9, 105)
    # now and then a whole sheet has come away
    for k in rng.choice(n, max(1, n // 9), replace=False):
        reach[k] += rng.uniform(35, 75)
        reach[(k + 1) % n] += rng.uniform(20, 60)
    if d["core"] == "slab":
        reach = reach * 0.8 + 12
    pts = []
    for a, g in zip(t, reach):
        r = np.interp(a % (2 * math.pi), ol.t, ol.r) + g
        x, z = math.cos(a) * r, math.sin(a) * r
        if d["floor"]:
            z = max(z, -d["h"] / 2.0)
        pts.append((x, z))
    pts = np.array(pts)
    # each run is broken a little too
    fine = []
    for i in range(n):
        p, q = pts[i], pts[(i + 1) % n]
        L = np.linalg.norm(q - p)
        m = max(1, int(L / 30))
        side = np.array([q[1] - p[1], p[0] - q[0]]) / max(L, 1e-6)
        for k in range(m):
            w = k / m
            j = 0.0 if k == 0 else rng.normal(0, 3.2)
            fine.append(p + (q - p) * w + side * j)
    fine = np.array(fine)
    if d["floor"]:
        fine[:, 1] = np.maximum(fine[:, 1], -d["h"] / 2.0)
    return fine


# ----------------------------------------------------------------------------- solids


def cut_by(o, point, normal):
    """Removes the side the normal points to and closes the cut."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    geom = list(bm.verts) + list(bm.edges) + list(bm.faces)
    res = bmesh.ops.bisect_plane(bm, geom=geom, plane_co=Vector(point), plane_no=Vector(normal), clear_outer=True)
    edges = [e for e in res["geom_cut"] if isinstance(e, bmesh.types.BMEdge)]
    if edges:
        bmesh.ops.edgeloop_fill(bm, edges=edges)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(o.data)
    n = len(bm.verts)
    bm.free()
    return n


def bricks(d, ol, rng):
    """The bricks round the hole: [(object, box, brick's own seed)], whole ones, broken ones and teeth."""
    L, HH = BRICK
    pitch, course = L + JOINT, HH + JOINT
    out = []
    zmin, zmax = -d["h"] / 2.0 - (0 if d["floor"] else 260), d["h"] / 2.0 + 260
    z0 = -d["h"] / 2.0 if d["floor"] else -course * math.ceil((d["h"] / 2.0 + 200) / course) + rng.uniform(0, 40)
    row = 0
    z = z0
    while z < zmax:
        x = -pitch * math.ceil((d["w"] / 2.0 + 300) / pitch) + (pitch / 2 if row % 2 else 0) + 17
        while x < d["w"] / 2.0 + 330:
            gx, gz = np.meshgrid(np.linspace(x, x + L, 13), np.linspace(z, z + HH, 5))
            o_ = ol.out(gx.ravel(), gz.ravel())
            inside = float((o_ < 0).mean())
            if inside > 0.7 or o_.min() > 165:
                x += pitch
                continue
            jx, jy, jz = rng.uniform(-2.2, 2.2), rng.uniform(-2.5, 2.0), rng.uniform(-1.6, 1.6)
            box = (x + jx, x + L + jx, PLASTER + jy, WALL + jy, z + jz, z + HH + jz)
            b = core.box("_brick", *box)
            keep = inside < 0.08 or (inside < 0.42 and rng.random() < 0.34)          # a tooth: whole, standing out
            if not keep:
                # break it where the edge crosses, askew
                f = o_ < 0
                cx, cz = gx.ravel(), gz.ravel()
                mid = np.array([cx[f].mean(), cz[f].mean()])
                far = np.array([cx[~f].mean(), cz[~f].mean()])
                n = mid - far
                n /= max(np.linalg.norm(n), 1e-6)
                at = far + n * max(float(((np.stack([cx[~f], cz[~f]], -1) - far) @ n).max()), 5)
                for k in range(2 if rng.random() < 0.6 else 1):
                    tilt = rng.uniform(-0.45, 0.45)
                    nn = np.array([n[0], tilt * 0.8, n[1] + rng.uniform(-0.35, 0.35)])
                    if k:
                        nn = np.array([n[0], rng.choice([-1, 1]) * rng.uniform(0.6, 1.2), n[1] + rng.uniform(-0.8, 0.8)])
                    p = np.array([at[0], (PLASTER + WALL) / 2 + (rng.uniform(-25, 25) if k else 0), at[1]]) + nn / np.linalg.norm(nn) * rng.uniform(-6, 10)
                    if cut_by(b, p, nn) < 4:
                        break
                if len(b.data.vertices) < 4 or core.bbox(b)[1][0] - core.bbox(b)[0][0] < 14:
                    core.remove([b])
                    x += pitch
                    continue
            out.append((b, box, int(rng.integers(1 << 30))))
            x += pitch
        z += course
        row += 1
    return out


def ring_solid(name, inner, outer, y0, y1):
    """The wall slab between two outlines with the same number of points."""
    n = len(inner)
    v = [(p[0], y0, p[1]) for p in inner] + [(p[0], y0, p[1]) for p in outer] + [(p[0], y1, p[1]) for p in inner] + [(p[0], y1, p[1]) for p in outer]
    f = []
    for i in range(n):
        j = (i + 1) % n
        f += [(i, j, n + j, n + i), (2 * n + j, 2 * n + i, 3 * n + i, 3 * n + j), (j, i, 2 * n + i, 2 * n + j), (n + i, n + j, 3 * n + j, 3 * n + i)]
    o = core.from_pydata(name, v, f)
    core.new_obj  # noqa: B018  (the kit keeps the object in its collection)
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(o.data)
    bm.free()
    return o


def verts(o):
    a = np.empty(len(o.data.vertices) * 3)
    o.data.vertices.foreach_get("co", a)
    return a.reshape(-1, 3)


def normals(o):
    a = np.empty(len(o.data.vertices) * 3)
    o.data.vertices.foreach_get("normal", a)
    return a.reshape(-1, 3)


def put(o, co):
    o.data.vertices.foreach_set("co", co.ravel())
    o.data.update()


def keep_faces(o, ok):
    """Drops faces whose corners all fail ok (per vertex)."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bm.faces.ensure_lookup_table()
    gone = [f for f in bm.faces if not any(ok[v.index] for v in f.verts)]
    bmesh.ops.delete(bm, geom=gone, context="FACES")
    bm.to_mesh(o.data)
    bm.free()


# colours, linear light
BRICKS = np.array([(0.33, 0.115, 0.062), (0.40, 0.150, 0.082), (0.28, 0.092, 0.054), (0.43, 0.185, 0.108), (0.22, 0.082, 0.056), (0.36, 0.140, 0.070)])
MORTAR = np.array((0.42, 0.385, 0.33))
SLAB = np.array((0.36, 0.35, 0.33))
GYPSUM = np.array((0.80, 0.785, 0.75))
DIRT = np.array((0.105, 0.088, 0.072))


def paint(o, rgb, plaster):
    """Per-vertex colour (linear) and plaster share, for the bake."""
    a = o.data.color_attributes.new("albedo", "FLOAT_COLOR", "POINT")
    a.data.foreach_set("color", np.concatenate([rgb, plaster[:, None]], 1).astype(np.float32).ravel())


def brick_look(p, broken, base, seed):
    """Fired clay: sandy and a little burnt on its faces, grainy and brighter where it broke."""
    n = len(p)
    grain = fbm(p, 5.5, 2, seed)
    cloud = fbm(p, 60, 3, seed + 5)
    c = base * (1 + 0.20 * cloud[:, None] + 0.16 * grain[:, None])
    burnt = np.clip(fbm(p, 95, 2, seed + 9) * 1.8 - 0.35, 0, 0.75)[:, None] * (~broken)[:, None]
    c = c * (1 - burnt) + np.array((0.115, 0.066, 0.05)) * burnt
    c = np.where(broken[:, None], c * np.array((1.26, 1.18, 1.08)), c)
    specks = noise(p, 7.0, seed + 3) > 0.62                      # grog and lime in the clay
    pale = noise(p, 9.0, seed + 4) > 0.70
    c = np.where((specks & broken)[:, None], c * 0.45, c)
    c = np.where((pale & broken)[:, None], c * 0.5 + 0.28, c)
    return c.clip(0.01, 0.95), np.zeros(n)


def dusty(p, nrm, rgb, share, seed, amount=1.0):
    """White dust of the break lies on what faces up and in the corners."""
    up = np.clip(nrm[:, 2], 0, 1)
    k = (np.clip(up * 1.1 - 0.15, 0, 1) * (0.55 + 0.45 * fbm(p, 34, 3, seed)) + 0.10 * np.clip(fbm(p, 22, 3, seed + 2) + 0.2, 0, 1)) * amount
    k = np.clip(k, 0, 0.85)[:, None]
    dust = np.array((0.62, 0.59, 0.54))
    return rgb * (1 - k) + dust * k, np.clip(share + k[:, 0] * 0.55, 0, 1)


def rim_high(name, d, ol, edge, rng):
    """Bricks (or the floor's concrete) and mortar round the hole as one rough solid, with its colours."""
    brick = d["core"] == "brick"
    parts = bricks(d, ol, rng) if brick else []
    wob = np.array([fbm(np.stack([np.cos(ol.t) * 300, np.sin(ol.t) * 300, np.full_like(ol.t, d["seed"])], -1), 60, 3, d["seed"])])[0]
    inner = np.stack([np.cos(ol.t), np.sin(ol.t)], -1) * (ol.r + (7 + 9 * wob if brick else 6 * wob))[:, None]
    outer = np.stack([np.cos(ol.t), np.sin(ol.t)], -1) * (ol.r + 210)[:, None]
    if d["floor"]:
        inner[:, 1] = np.maximum(inner[:, 1], -d["h"] / 2.0 - 1)
        outer[:, 1] = np.maximum(outer[:, 1], -d["h"] / 2.0 - 60)
    joint = ring_solid("_mortar", inner, outer, PLASTER + (8.5 if brick else 0.5), WALL - 3)
    exprs = [H.mesh(joint)]
    for b, _, _ in parts:
        exprs.append(H.mesh(b))
    e = exprs[0]
    for i in range(1, len(exprs), 24):
        e = H.union(e, *exprs[i:i + 24])
    e = H.edge_break(e, 2.4)
    o, info = H.to_mesh(e, "rim_" + name, voxel=VOXEL)
    p = verts(o)
    out = ol.out(p[:, 0], p[:, 2])
    # the front outside the plaster's edge and the back of the wall are never seen
    e_ang = np.mod(np.arctan2(edge[:, 1], edge[:, 0]), 2 * math.pi)
    order = np.argsort(e_ang)
    e_r = np.hypot(edge[:, 0], edge[:, 1])[order]
    e_a = e_ang[order]
    er = np.interp(np.mod(np.arctan2(p[:, 2], p[:, 0]), 2 * math.pi), np.concatenate([e_a - 2 * math.pi, e_a, e_a + 2 * math.pi]), np.tile(e_r, 3))
    seen = (np.hypot(p[:, 0], p[:, 2]) < er + 26) & (p[:, 1] < WALL + 4)
    keep_faces(o, seen & ~((p[:, 1] > WALL - 7) & (out > 60)))
    p = verts(o)
    nrm = normals(o)
    out = ol.out(p[:, 0], p[:, 2])
    # which brick
    who = np.full(len(p), -1)
    broken = np.zeros(len(p), bool)
    for k, (_, b, _) in enumerate(parts):
        m = (p[:, 0] > b[0] - 1.2) & (p[:, 0] < b[1] + 1.2) & (p[:, 1] > b[2] - 1.2) & (p[:, 1] < b[3] + 1.2) & (p[:, 2] > b[4] - 1.2) & (p[:, 2] < b[5] + 1.2)
        who[m] = k
        deep = np.minimum.reduce([p[:, 0] - b[0], b[1] - p[:, 0], p[:, 1] - b[2], b[3] - p[:, 1], p[:, 2] - b[4], b[5] - p[:, 2]])
        broken |= m & (deep > 3.4)
    is_brick = who >= 0
    face = ~broken & is_brick
    seed = d["seed"]
    rough = np.where(broken, 1.0, np.where(is_brick, 0.16, 0.62))
    lump = fbm(p, 30, 3, seed) * 4.2 + (ridged(p, 17, 3, seed + 1) - 0.62) * 6.0 + fbm(p, 7, 2, seed + 2) * 1.5
    if not brick:                                                # gravel in the concrete
        rough = np.where(out < 14, 1.0, 0.3)
        lump = lump * 0.8 + np.clip(noise(p, 15, seed + 8) * 2.2 - 0.5, 0, 1) * 4.5
    corner = np.zeros(len(p))                                    # how near an edge of its brick
    for k, (_, b, _) in enumerate(parts):
        m = who == k
        q = np.sort(np.stack([np.minimum(p[m, i] - b[2 * i], b[2 * i + 1] - p[m, i]) for i in range(3)], -1), axis=1)[:, 1]
        corner[m] = np.clip(1 - q / 9.0, 0, 1)
    chips = -np.clip(noise(p, 24, seed + 4) - 0.12, 0, 1) * 11.0 * corner * is_brick - np.clip(noise(p, 26, seed + 6) - 0.6, 0, 1) * 6.0 * face
    put(o, p + nrm * (rough * lump + chips)[:, None])
    p2, nrm = verts(o), normals(o)

    rgb = np.empty((len(p), 3))
    share = np.zeros(len(p))
    base = MORTAR if brick else SLAB
    grain = fbm(p, 6, 2, seed + 21)
    rgb[:] = base * (1 + 0.16 * fbm(p, 70, 3, seed + 20)[:, None] + 0.18 * grain[:, None])
    if not brick:
        stone = np.clip(noise(p, 15, seed + 8) * 2.2 - 0.5, 0, 1)[:, None] * (out < 30)[:, None]
        tone = 0.16 + 0.26 * (noise(p, 24, seed + 12)[:, None] * 0.5 + 0.5)
        rgb = rgb * (1 - stone) + tone * np.array((1.0, 0.95, 0.88)) * stone
    for k, (_, _, s) in enumerate(parts):
        m = who == k
        if m.any():
            r2 = np.random.default_rng(s)
            c, _ = brick_look(p[m], broken[m], BRICKS[r2.integers(len(BRICKS))] * r2.uniform(0.82, 1.15), s % 9973)
            # the plaster's key and mortar smears stay on the faces it covered
            f = face[m] & (nrm[m, 1] < -0.5)
            smear = np.clip(fbm(p[m], 48, 4, s % 7919) * 1.7 + 0.12, 0, 0.8) * f
            rgb[m] = c * (1 - smear[:, None]) + MORTAR * 1.15 * smear[:, None]
    rgb, share = dusty(p2, nrm, rgb, share, seed + 30, 0.95 if d["core"] == "brick" else 0.6)
    paint(o, rgb.clip(0, 0.95), share)
    core.remove([b for b, _, _ in parts] + [joint])
    log("%s rim: %d bricks, high %d triangles (%.0f s)" % (name, len(parts), core.tri_count(o), info["seconds"]))
    return o


def edge_strip(name, d, edge, rng, step, rows, rough):
    """The broken thickness of the plaster: a strip from its front edge down to the brick."""
    n = len(edge)
    seg = np.linalg.norm(np.roll(edge, -1, 0) - edge, axis=1)
    cum = np.concatenate([[0], np.cumsum(seg)])
    if step:
        m = int(cum[-1] / step)
        s = np.linspace(0, cum[-1], m, endpoint=False)
        k = np.searchsorted(cum, s, side="right") - 1
        w = ((s - cum[k]) / seg[k % n])[:, None]
        front = edge[k % n] * (1 - w) + edge[(k + 1) % n] * w
    else:
        m, s, front = n, cum[:-1], edge.copy()
    ang = np.arctan2(front[:, 1], front[:, 0])
    way = np.stack([np.cos(ang), np.sin(ang)], -1)
    ring = np.stack([np.cos(2 * math.pi * s / cum[-1]) * cum[-1] / 6.283, np.sin(2 * math.pi * s / cum[-1]) * cum[-1] / 6.283, np.full(m, d["seed"] * 3.0)], -1)
    lean = 8.0 + 7.0 * fbm(ring, 90, 3, d["seed"] + 60)            # how far the break slopes in
    v, w = [], []
    for r in range(rows + 1):
        f = r / rows
        inn = lean * f
        if rough:
            q = ring + np.array([0, 0, 200.0 * f])
            inn = inn + (fbm(q, 14, 3, d["seed"] + 61) * 3.4 + (ridged(q, 9, 2, d["seed"] + 62) - 0.6) * 3.0) * min(1.0, 4 * f)
            inn = inn + (2.6 if 0.18 < f < 0.30 else 0.0)          # the finishing coat broke on its own line
        p = front - way * inn[:, None]
        if d["floor"]:
            p[:, 1] = np.maximum(p[:, 1], -d["h"] / 2.0)
        v.append(np.stack([p[:, 0], np.full(m, PLASTER * 1.12 * f), p[:, 1]], -1))
        w.append(np.full(m, f))
    f_ = []
    for r in range(rows):
        for i in range(m):
            j = (i + 1) % m
            f_.append((r * m + i, r * m + j, (r + 1) * m + j, (r + 1) * m + i))
    o = core.from_pydata("edge_" + name + ("_high" if rough else ""), [tuple(p) for p in np.concatenate(v)], f_)
    # facing the middle of the hole
    p, nrm = verts(o), normals(o)
    if float((nrm[:, 0] * p[:, 0] + nrm[:, 2] * p[:, 2]).mean()) > 0:
        bm = bmesh.new()
        bm.from_mesh(o.data)
        bmesh.ops.reverse_faces(bm, faces=bm.faces)
        bm.to_mesh(o.data)
        bm.free()
    if rough:
        t = np.concatenate(w)
        p = verts(o)
        coat = t < 0.26
        rgb = np.where(coat[:, None], GYPSUM * 1.05, np.array((0.63, 0.60, 0.545)))
        rgb = rgb * (1 + 0.10 * fbm(p, 24, 3, 5)[:, None] + 0.10 * fbm(p, 4, 2, 6)[:, None])
        sand = noise(p, 4.2, 8) > 0.55
        rgb = np.where((sand & ~coat)[:, None], rgb * 0.68, rgb)
        paint(o, rgb.clip(0, 0.95), np.where(coat, 1.0, 0.85))
    return o


def cavity(name, d, ol, rng, high):
    """What the wall was hiding: a rough void that narrows into the dark, its floor under rubble."""
    n, m = (150, 60) if high else (20, 5)
    t = np.linspace(0, 2 * math.pi, n, endpoint=False)
    # It begins inside the wall and wider than any brick is broken, so no light comes in between the two.
    wide = np.max([np.interp(np.mod(t + a, 2 * math.pi), np.append(ol.t, 2 * math.pi), np.append(ol.r, ol.r[0])) for a in np.linspace(-0.3, 0.3, 13)], axis=0)
    v = []
    for k in range(m + 1):
        f = k / m
        y = WALL - 45 + (d["deep"] - WALL + 33) * f
        rr = (wide + 48 + 18 * math.sin(math.pi * min(f * 1.6, 1.0))) * (1 - 0.32 * f * f)
        x, z = np.cos(t) * rr, np.sin(t) * rr
        if d["floor"]:
            z = np.maximum(z, -d["h"] / 2.0 + 4 * f)
        v.append(np.stack([x, np.full(n, y), z], -1))
    v.append(np.array([[0, d["deep"] + 30, 0]]))
    v = np.concatenate(v)
    f_ = []
    for k in range(m):
        for i in range(n):
            j = (i + 1) % n
            f_.append((k * n + i, (k + 1) * n + i, (k + 1) * n + j, k * n + j))
    tip = len(v) - 1
    f_ += [(m * n + i, tip, m * n + (i + 1) % n) for i in range(n)]
    deep = np.clip((v[:, 1] - WALL) / 60, 0, 1)
    way = np.stack([v[:, 0], np.zeros(len(v)), v[:, 2]], -1)
    way /= np.maximum(np.linalg.norm(way, axis=1, keepdims=True), 1e-6)
    big = fbm(v, 170, 3, d["seed"] + 70) * 26
    v = v + way * (big * deep)[:, None]
    if high:
        v = v + way * ((fbm(v, 40, 4, d["seed"] + 71) * 11 + (ridged(v, 60, 3, d["seed"] + 72) - 0.6) * 14) * deep)[:, None]
    o = core.from_pydata("cavity_" + name + ("_high" if high else ""), [tuple(p) for p in v], f_)
    p, nrm = verts(o), normals(o)
    if float((nrm * way).sum(1).mean()) > 0:
        bm = bmesh.new()
        bm.from_mesh(o.data)
        bmesh.ops.reverse_faces(bm, faces=bm.faces)
        bm.to_mesh(o.data)
        bm.free()
    if high:
        p, nrm = verts(o), normals(o)
        rgb = DIRT * (1.3 + 0.5 * fbm(p, 90, 4, 3)[:, None] + 0.35 * fbm(p, 12, 3, 4)[:, None])
        st = np.clip(noise(p, 33, 9) * 2 - 0.7, 0, 1)[:, None]
        rgb = rgb * (1 - st) + np.array((0.24, 0.22, 0.20)) * st
        rgb, share = dusty(p, nrm, rgb, np.zeros(len(p)), 77, 0.4)
        paint(o, rgb.clip(0, 0.9), share * 0.3)
    return o


def tuck(o, d):
    """After the bake: the front of the hollow's floor goes under the sill. The two were level there, and texels the
    bake could not see between them came through as black spots."""
    if not d["floor"]:
        return
    p = verts(o)
    p[(p[:, 1] < WALL - 10) & (p[:, 2] < 6 - d["h"] / 2.0), 2] -= 22
    put(o, p)


def stone(rng, size, at, seed, flat=0.7):
    """A lump of rubble: the hull of a few points, cut flat here and there."""
    pts = rng.normal(0, 1, (11, 3))
    pts /= np.linalg.norm(pts, axis=1, keepdims=True)
    pts *= rng.uniform(0.7, 1.0, (11, 1)) * np.array([1.0, rng.uniform(0.6, 1.0), flat]) * size / 2
    q = Matrix.Rotation(rng.uniform(0, 6.28), 3, "Z") @ Matrix.Rotation(rng.uniform(-0.5, 0.5), 3, "X")
    pts = pts @ np.array(q).T
    pts[:, 2] -= pts[:, 2].min() + size * 0.06
    bm = bmesh.new()
    for p in pts:
        bm.verts.new(p + np.array(at))
    bmesh.ops.convex_hull(bm, input=bm.verts)
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
    o = core.new_obj("_stone", bm)
    return o, seed


def rubble(name, d, ol, rng):
    """[(low, high)] lumps on the sill and in the cavity. What lies in the room is thrown there (Chunk*), with
    shadows of its own."""
    lows, highs = [], []
    n = {"S": 20, "M": 14, "L": 38, "F": 0}[name]
    bottom = -d["h"] / 2.0
    for i in range(n):
        size = float(np.clip(rng.gamma(2.2, 22), 20, 125 if name == "L" else 88))
        half = float(ol.radius(np.array([1.0]), np.array([0.0]))[0]) if d["floor"] else d["w"] * 0.3
        x = (rng.uniform(-1, 1) if i % 2 else rng.choice([-1, 1]) * rng.uniform(0.5, 1.0)) * half * 0.94
        if d["floor"]:
            y, z = size * 0.55 + rng.gamma(1.6, 60 if i % 3 else 130), bottom
        else:
            y = size * 0.5 + rng.uniform(14, 60)
            z = -float(ol.radius(np.array([x]), np.array([-d["h"] / 2.0]))[0])
            z = -math.sqrt(max(z * z - x * x, 0)) + 2
        low, _ = stone(rng, size, (x, min(y, d["deep"] * 0.8), z), i)
        kind = rng.choice(["brick", "plaster", "mortar"], p=[0.5, 0.27, 0.23])
        lows.append(low)
        highs.append(roughen(low, kind, rng))
    return lows, highs


def roughen(low, kind, rng):
    """A detailed copy of a broken lump."""
    thin = float(np.min(core.bbox(low)[1] - core.bbox(low)[0]))
    o, _ = H.to_mesh(H.edge_break(H.mesh(low), min(2.2, thin * 0.06)), low.name + "_high", voxel=float(np.clip(thin / 14, 0.8, 2.4)), keep_sources=True)
    p, nrm = verts(o), normals(o)
    s = int(rng.integers(9999))
    size = float(np.linalg.norm(p.max(0) - p.min(0)))
    k = min(1.0, size / 70)
    put(o, p + nrm * ((fbm(p, 22, 3, s) * 3.0 + (ridged(p, 14, 3, s + 1) - 0.62) * 5.0 + fbm(p, 6, 2, s + 2) * 1.2) * k)[:, None])
    p, nrm = verts(o), normals(o)
    share = np.zeros(len(p))
    if kind == "brick":
        rgb, _ = brick_look(p, np.ones(len(p), bool), BRICKS[rng.integers(len(BRICKS))], s)
    else:
        base = {"plaster": GYPSUM * 0.92, "mortar": MORTAR, "slab": SLAB}[kind]
        rgb = base * (1 + 0.15 * fbm(p, 30, 3, s)[:, None] + 0.15 * fbm(p, 5, 2, s + 3)[:, None])
        share = np.full(len(p), 0.9 if kind == "plaster" else 0.15)
    rgb, share = dusty(p, nrm, rgb, share, s + 7, 0.8)
    paint(o, rgb.clip(0, 0.95), share)
    return o


def conduit(name, d, rng):
    """A torn electric conduit and its wires behind the bricks, a snapped pipe in the big hole: [(low, high)]."""
    items = []
    half, top = d["w"] / 2.0, d["h"] / 2.0

    def tube(path, r, rgb, segs_low=6):
        lo = core.sweep("_tube", path[::2] if len(path) > 6 else path, core.circle((0, 0), r, segs_low))
        hi = core.sweep("_tube_high", path, core.circle((0, 0), r, 20))
        p = verts(hi)
        c = np.array(rgb) * (1 + 0.12 * fbm(p, 20, 3, 4)[:, None])
        c, sh = dusty(p, normals(hi), c, np.zeros(len(p)), 5, 0.5)
        paint(hi, c.clip(0, 0.95), sh * 0.3)
        items.append((lo, hi))

    if d["core"] == "brick":
        x = half * (0.52 if name != "S" else 0.45)
        y = WALL + 24
        drop = top * (0.30 if name == "L" else 0.18)
        tube([(x, y, top + 60), (x, y, top * 0.75), (x + 1.5, y - 1, top * 0.55), (x + 3, y - 3, drop)], 10.0, (0.30, 0.30, 0.31), 7)
        for k, c in enumerate(((0.30, 0.055, 0.035), (0.035, 0.075, 0.24), (0.20, 0.22, 0.045))):
            sway = rng.uniform(-40, 40)
            L = rng.uniform(70, 150) * (1.4 if name == "L" else 0.8)
            path = [(x + 3 + (k - 1) * 4, y - 3, drop + 25), (x + 2 + (k - 1) * 6, y - 4, drop - 0.25 * L)]
            path += [(x + sway * 0.4 + (k - 1) * 12, y - 12 - 8 * k, drop - 0.62 * L), (x + sway * 0.9 + (k - 1) * 20, y - 26 - 10 * k, drop - 0.88 * L), (x + sway * 1.2 + (k - 1) * 24, y - 30 - 22 * k, drop - L)]
            tube(path, 2.3, c, 4)
        if name == "L":
            px = -half * 0.40
            tube([(px, WALL + 60, -top + 10), (px, WALL + 60, -top + 420), (px, WALL + 60, top + 80)], 13.0, (0.33, 0.17, 0.09), 8)
    else:                                                        # reinforcement of the slab, cut and bent
        for k in range(5):
            u = -half * 0.75 + half * 1.5 * k / 4
            z = math.sqrt(max((half * 0.98) ** 2 - u * u, 0))
            y = 74 + 6 * (k % 2)
            L = rng.uniform(110, 230)
            s = 1 if k % 2 else -1
            tube([(u, y, s * (z + 60)), (u, y, s * (z - 0.4 * L)), (u + rng.uniform(-14, 14), y - rng.uniform(-30, 45), s * (z - L))], 5.0, (0.20, 0.095, 0.055), 6)
    return items


def cracks(name, d, ol, edge, rng):
    """Ribbons in the wall's plane. Inside the hole they run from the middle outwards; past it they go on into the wall."""
    v, f, uv, side_, inside_ = [], [], [], [], []
    bottom = -d["h"] / 2.0 if d["floor"] else -1e9

    def ribbon(path, w0, w1, t0, t1, inside):
        path = np.array(path)
        n = len(path)
        tang = np.gradient(path, axis=0)
        tang /= np.maximum(np.linalg.norm(tang, axis=1, keepdims=True), 1e-6)
        side = np.stack([-tang[:, 1], tang[:, 0]], -1)
        base = len(v)
        for i in range(n):
            k = i / (n - 1)
            w = (w0 * (1 - k) + w1 * k) * rng.choice([0.35, 0.7, 1.0, 1.35])
            for s in (-1, 1):
                q = path[i] + side[i] * w * s
                v.append((q[0], -1.5, max(q[1], bottom)))
                uv.append((s, t0 + (t1 - t0) * k))
                side_.append((-side[i][0] * w * s / 1000.0, side[i][1] * w * s / 1000.0))   # Unity's x is the other way
                inside_.append(inside)
        for i in range(n - 1):
            a = base + 2 * i
            f.append((a, a + 1, a + 3, a + 2))

    def walk(p, ang, length, step, wander):
        """Plaster cracks in short straight runs: it turns sharply and comes back to its heading."""
        pts, a = [np.array(p, float)], ang
        while length > 0:
            a = ang + (a - ang) * 0.35 + rng.normal(0, wander * 1.9)
            s = min(step, length) * rng.choice([0.25, 0.5, 0.9, 1.4])
            pts.append(pts[-1] + np.array([math.cos(a), math.sin(a)]) * s)
            length -= s
        return pts, a

    n = {"S": 9, "M": 11, "L": 15, "F": 13}[name]
    scale = math.sqrt(d["w"] * d["h"]) / 700.0
    for i in range(n):
        a = 2 * math.pi * (i + rng.uniform(-0.3, 0.3)) / n
        edge_r = float(np.interp(a % (2 * math.pi), ol.t, ol.r))
        inner, end = walk((rng.uniform(-20, 20), rng.uniform(-20, 20)), a, edge_r * 0.98, 42 * scale, 0.22)
        ribbon(inner, 1.7, 1.4, 0.02, 0.55, True)
        if rng.random() < 0.75:
            k = int(rng.integers(1, max(2, len(inner) - 1)))
            br, _ = walk(inner[k], a + rng.choice([-1, 1]) * rng.uniform(0.6, 1.2), edge_r * rng.uniform(0.3, 0.6), 36 * scale, 0.25)
            ribbon(br, 1.1, 0.5, 0.15 + 0.35 * k / len(inner), 0.62, True)
    # rings that join the spokes: the pieces that will fly out
    for r in (0.38, 0.70):
        t = np.linspace(0, 2 * math.pi, 40)
        rr = np.interp(t % (2 * math.pi), ol.t, ol.r) * (r + 0.09 * np.array([noise(np.array([[math.cos(q) * 260, math.sin(q) * 260, r * 900]]), 90, d["seed"])[0] for q in t]))
        ribbon(np.stack([np.cos(t) * rr, np.sin(t) * rr], -1), 1.1, 1.1, r * 0.55, r * 0.55 + 0.25, True)
    # out of the corners of the broken plaster into the wall that stays
    corner = np.argsort(-np.hypot(edge[:, 0], edge[:, 1]) + rng.uniform(0, 60, len(edge)))
    used = []
    for i in corner:
        p = edge[i]
        if any(np.linalg.norm(p - u) < 95 for u in used) or (d["floor"] and p[1] < bottom + 30):
            continue
        used.append(p)
        a = math.atan2(p[1], p[0]) + rng.normal(0, 0.28)
        L = rng.uniform(70, 230) * (0.8 + 0.4 * scale)
        path, _ = walk(p * 0.985, a, L, 22, 0.26)
        ribbon(path, 1.35, 0.25, 0.50, 1.0, False)
        if rng.random() < 0.55 and len(path) > 3:
            k = int(rng.integers(1, len(path) - 1))
            br, _ = walk(path[k], a + rng.choice([-1, 1]) * rng.uniform(0.5, 1.1), L * rng.uniform(0.25, 0.55), 18, 0.25)
            ribbon(br, 0.8, 0.2, 0.65, 1.0, False)
        if len(used) >= n + 5:
            break
    o = core.from_pydata("Cracks_" + name, v, f)
    layer = o.data.uv_layers.new(name="UVMap")
    loops = np.empty(len(o.data.loops), int)
    o.data.loops.foreach_get("vertex_index", loops)
    layer.data.foreach_set("uv", np.array(uv)[loops].ravel())
    layer = o.data.uv_layers.new(name="Side")
    layer.data.foreach_set("uv", np.array(side_)[loops].ravel())
    o.data.attributes.new("inside", "BOOLEAN", "POINT").data.foreach_set("value", np.array(inside_, bool))
    # seen from the room
    if o.data.polygons[0].normal.y > 0:
        bm = bmesh.new()
        bm.from_mesh(o.data)
        bmesh.ops.reverse_faces(bm, faces=bm.faces)
        bm.to_mesh(o.data)
        bm.free()
    return o


def cover(name, edge):
    """The opening as one flat sheet, on the plaster's front edge."""
    bm = bmesh.new()
    vs = [bm.verts.new((p[0], 0.0, p[1])) for p in edge]
    face = bm.faces.new(vs)
    bmesh.ops.triangulate(bm, faces=[face])
    o = core.new_obj("Cover_" + name, bm, recalc=False)
    if o.data.polygons[0].normal.y > 0:
        bm = bmesh.new()
        bm.from_mesh(o.data)
        bmesh.ops.reverse_faces(bm, faces=bm.faces)
        bm.to_mesh(o.data)
        bm.free()
    return o


def reduce(o, target, name):
    """The low copy of a rough solid."""
    lo = core.duplicate(o, name)
    for a in list(lo.data.color_attributes):
        lo.data.color_attributes.remove(a)
    count = core.tri_count(lo)
    m = lo.modifiers.new("d", "DECIMATE")
    m.ratio = min(1.0, target / max(count, 1))
    core.apply_mods(lo)
    return lo


def chunk(k, rng):
    """A piece of the wall as it flies: one or two bricks, the mortar between, plaster on its face."""
    big = (rng.uniform(210, 270), rng.uniform(120, 165), rng.uniform(70, 95))[k // 3]
    w, h = big, big * rng.uniform(0.6, 0.95)
    thick = (rng.choice([1.0, 0.7]), rng.choice([0.7, 0.45]), 0.4)[k // 3]
    solids = [core.box("_p", -w, w, 0, PLASTER, -h, h)]
    kinds = ["plaster"]
    course = BRICK[1] + JOINT
    z = -course * 2 + rng.uniform(-20, 20)
    row = 0
    while z < h:
        x = -BRICK[0] * 1.5 + (BRICK[0] / 2 if row % 2 else 0) + rng.uniform(-9, 9)
        while x < w:
            solids.append(core.box("_b", x, x + BRICK[0], PLASTER - 0.5, PLASTER + (WALL - PLASTER) * thick, z, z + BRICK[1]))
            kinds.append("brick")
            x += BRICK[0] + JOINT
        z += course
        row += 1
    solids.append(core.box("_m", -w, w, PLASTER + 7, PLASTER + (WALL - PLASTER) * thick - 6, -h, h))
    boxes = [core.bbox(s) for s in solids]
    n = int(rng.integers(5, 8))
    planes = []
    for i in range(n):
        a = 2 * math.pi * (i + rng.uniform(-0.28, 0.28)) / n
        r = rng.uniform(0.62, 1.0)
        nn = np.array([math.cos(a), rng.uniform(-0.3, 0.45), math.sin(a)])
        nn /= np.linalg.norm(nn)
        planes.append((np.array([math.cos(a) * w * 0.5 * r, WALL * thick / 2, math.sin(a) * h * 0.5 * r]), nn))
    alive = []
    for s in solids:
        ok = True
        for p, nn in planes:
            if cut_by(s, p, nn) < 4:
                ok = False
                break
        if ok and len(s.data.vertices) >= 4:
            alive.append(s)
    e = H.union(*[H.mesh(s) for s in alive]) if len(alive) > 1 else H.mesh(alive[0])
    o, _ = H.to_mesh(H.edge_break(e, 2.2), "Chunk%d_high" % k, voxel=2.0)
    p, nrm = verts(o), normals(o)
    cut = np.zeros(len(p), bool)
    for q, nn in planes:
        cut |= ((p - q) @ nn) > -3.2
    s = 300 + k * 13
    flat = (p[:, 1] < 1.6) & (nrm[:, 1] < -0.7)
    put(o, p + nrm * ((np.where(cut, 1.0, 0.3) * (fbm(p, 24, 3, s) * 3.4 + (ridged(p, 15, 3, s + 1) - 0.62) * 5.0 + fbm(p, 6, 2, s + 2) * 1.2)) * (~flat))[:, None])
    p2, nrm = verts(o), normals(o)
    rgb = MORTAR * (1 + 0.18 * fbm(p, 9, 3, s)[:, None])
    share = np.zeros(len(p))
    for i, (kind, (lo, hi)) in enumerate(zip(kinds, boxes)):
        m = np.all((p > np.array(lo) - 0.9) & (p < np.array(hi) + 0.9), 1)
        if kind == "plaster":
            continue
        if m.any():
            r2 = np.random.default_rng(s * 100 + i)
            c, _ = brick_look(p[m], cut[m], BRICKS[r2.integers(len(BRICKS))], s + i)
            rgb[m] = c
    pl = p[:, 1] < PLASTER
    coat = p[:, 1] < 3.4
    g = np.where(coat[:, None], GYPSUM * 1.02, np.array((0.63, 0.60, 0.545))) * (1 + 0.09 * fbm(p, 20, 3, s + 5)[:, None])
    rgb = np.where(pl[:, None], g, rgb)
    share = np.where(pl, 1.0, share)
    rgb = np.where(flat[:, None], GYPSUM, rgb)
    paint(o, rgb.clip(0, 0.95), share)
    centre = (p2.max(0) + p2.min(0)) / 2
    put(o, p2 - centre)
    core.remove(solids)
    return o


# ----------------------------------------------------------------------------- bake


def vertex_material(name, what):
    """Emission of the baked quantity from the vertex colours."""
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out, em = nt.nodes.new("ShaderNodeOutputMaterial"), nt.nodes.new("ShaderNodeEmission")
    if what == "ao":
        ao = nt.nodes.new("ShaderNodeAmbientOcclusion")
        ao.inputs["Distance"].default_value = 150.0
        ao.samples = 16
        nt.links.new(ao.outputs["AO"], em.inputs[0])
    else:
        at = nt.nodes.new("ShaderNodeAttribute")
        at.attribute_name = "albedo"
        nt.links.new(at.outputs["Color" if what == "color" else "Alpha"], em.inputs[0])
    nt.links.new(em.outputs[0], out.inputs[0])
    return m


def shade(o):
    """The normals the maps are baked for: called before the bake, and again on whatever is joined from it."""
    return core.weighted_normals(o, keep_sharp=False, angle=70.0)


def unwrap(lows, size):
    bpy.ops.object.select_all(action="DESELECT")
    for o, *_ in lows:
        if not o.data.uv_layers:
            o.data.uv_layers.new(name="UVMap")
        o.select_set(True)
    bpy.context.view_layer.objects.active = lows[0][0]
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(68), island_margin=0.0, area_weight=0.3, correct_aspect=True, scale_to_bounds=False)
    bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.average_islands_scale()
    bpy.ops.object.mode_set(mode="OBJECT")
    for o, _, density, _ in lows:                                # the dark back needs fewer texels
        if density == 1.0:
            continue
        uv = np.empty(len(o.data.loops) * 2)
        o.data.uv_layers.active.data.foreach_get("uv", uv)
        o.data.uv_layers.active.data.foreach_set("uv", uv * density)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.pack_islands(udim_source="CLOSEST_UDIM", rotate=True, rotate_method="ANY", scale=True, merge_overlap=False, margin_method="ADD",
                            margin=3.0 / size, shape_method="CONCAVE")
    bpy.ops.object.mode_set(mode="OBJECT")
    used = area = 0.0
    for o, _, density, _ in lows:
        me = o.data
        me.calc_loop_triangles()
        uv = np.empty(len(me.loops) * 2)
        me.uv_layers.active.data.foreach_get("uv", uv)
        uv = uv.reshape(-1, 2)
        L = np.array([t.loops[:] for t in me.loop_triangles])
        a, b, c = uv[L[:, 0]], uv[L[:, 1]], uv[L[:, 2]]
        used += float(np.abs((b - a)[:, 0] * (c - a)[:, 1] - (b - a)[:, 1] * (c - a)[:, 0]).sum() / 2)
        area += sum(t.area for t in me.loop_triangles) * density ** 2
    log("atlas %d: %.0f %% used, %.2f px/mm" % (size, used * 100, math.sqrt(used / area) * size))


def pixels(img, size):
    a = np.empty(size * size * 4, np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(size, size, 4)[..., :3]


def grow(a, mask, flat=None):
    a, m = a.copy(), mask.copy()
    a[~m] = 0
    for _ in range(12):
        s, n = np.zeros_like(a), np.zeros(m.shape, np.float32)
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (1, -1), (-1, 1), (-1, -1)):
            r = np.roll(m, (dy, dx), (0, 1))
            s += np.roll(a, (dy, dx), (0, 1)) * r[..., None]
            n += r
        new = ~m & (n > 0)
        a[new] = s[new] / n[new][:, None]
        m |= new
    a[~m] = flat if flat is not None else a[mask].mean(0)
    return a


def together(parts, name):
    """[(low, high, reach)] copies to bake: loose pieces with one reach in one go, the wall's own parts one by one."""
    out, loose = [], {}
    for low, high, _, reach in parts:
        if reach < 10:
            loose.setdefault(reach, []).append((low, high))
        else:
            out.append((core.duplicate(low, "_low"), core.duplicate(high, "_high"), reach))
    for reach, pairs in loose.items():
        out.append((core.join([core.duplicate(a, "_l") for a, _ in pairs], "_low"), core.join([core.duplicate(b, "_h") for _, b in pairs], "_high"), reach))
    for low, _, _ in out:
        shade(low)
    log("%s: %d bakes" % (name, len(out)))
    return out


def bake(models, size, samples, out):
    """models: [(name, parts)], a part being (low, high, density, reach in mm). A model is baked with only its own
    parts in the scene, so they throw occlusion on one another and on nothing else."""
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.use_denoising = False
    target = bpy.data.materials.new("_target")
    target.use_nodes = True
    node = target.node_tree.nodes.new("ShaderNodeTexImage")
    target.node_tree.nodes.active = node
    b = scene.render.bake
    b.use_selected_to_active = True
    b.use_clear = False
    b.margin = 0
    imgs = {}
    for kind in ("normal", "color", "share", "ao"):
        imgs[kind] = bpy.data.images.new("breach_" + kind, size, size, alpha=False, float_buffer=True)
        imgs[kind].colorspace_settings.name = "Non-Color"
    for o in scene.objects:
        o.hide_render = True
    for name, parts in models:
        t = time.time()
        copies = together(parts, name)
        for low, high, _ in copies:
            low.data.materials.clear()
            low.data.materials.append(target)
            low.hide_render = True
        for kind, img in imgs.items():
            node.image = img
            mat = vertex_material("_bake", "color" if kind == "normal" else kind)
            scene.cycles.samples = {"normal": 6, "ao": samples}.get(kind, 4)
            for low, high, reach in copies:
                for _, h, _ in copies:
                    h.hide_render = kind != "ao" and h is not high
                    h.data.materials.clear()
                    h.data.materials.append(mat)
                bpy.ops.object.select_all(action="DESELECT")
                high.select_set(True)
                low.select_set(True)
                low.hide_render = False
                bpy.context.view_layer.objects.active = low
                b.cage_extrusion = reach
                b.max_ray_distance = reach * 2.4
                bpy.ops.object.bake(type="NORMAL" if kind == "normal" else "EMIT")
                low.hide_render = True
        core.remove([o for low, high, _ in copies for o in (low, high)])
        log("baked %s %4.0f s" % (name, time.time() - t))
    px = {k: pixels(i, size) for k, i in imgs.items()}
    cover_ = px["normal"].sum(-1) > 0.1
    n = grow(px["normal"], cover_, (0.5, 0.5, 1.0))
    c = grow(px["color"], cover_)
    sh = grow(px["share"], cover_)[..., :1]
    ao = grow(px["ao"], cover_)[..., :1].clip(0, 1)
    c = np.clip(c, 0, 1)
    c = np.where(c <= 0.0031308, c * 12.92, 1.055 * c ** (1 / 2.4) - 0.055)
    save(os.path.join(out, "Breach_Color.png"), np.concatenate([c, sh], -1))
    save(os.path.join(out, "Breach_Surface.png"), np.concatenate([n[..., :2], ao], -1))
    np.save(os.path.join(out, "cover.npy"), cover_)


def save(path, a):
    from PIL import Image
    q = (np.clip(a[::-1], 0, 1) * 255 + 0.5).astype(np.uint8)
    Image.fromarray(q, "RGBA" if q.shape[-1] == 4 else "RGB").save(path, optimize=True)


# ----------------------------------------------------------------------------- pictures


def shaded(maps):
    """Roomfire/Breach for Cycles' eye: the baked maps, darker with depth."""
    m = bpy.data.materials.new("Breach_look")
    m.use_nodes = True
    nt = m.node_tree
    N, L = nt.nodes.new, nt.links.new
    bsdf = nt.nodes["Principled BSDF"]
    bsdf.inputs["Roughness"].default_value = 0.92
    bsdf.inputs["Specular IOR Level"].default_value = 0.2
    if maps:
        ct, nt_ = N("ShaderNodeTexImage"), N("ShaderNodeTexImage")
        ct.image = bpy.data.images.load(maps + "/Breach_Color.png", check_existing=True)
        ct.image.alpha_mode = "CHANNEL_PACKED"                   # the alpha is a map of its own, not a mask
        nt_.image = bpy.data.images.load(maps + "/Breach_Surface.png", check_existing=True)
        nt_.image.colorspace_settings.name = "Non-Color"
        sep, com, nm, mul = N("ShaderNodeSeparateColor"), N("ShaderNodeCombineColor"), N("ShaderNodeNormalMap"), N("ShaderNodeMix")
        L(nt_.outputs[0], sep.inputs[0])
        L(sep.outputs[0], com.inputs[0])
        L(sep.outputs[1], com.inputs[1])
        com.inputs[2].default_value = 1.0
        L(com.outputs[0], nm.inputs["Color"])
        L(nm.outputs[0], bsdf.inputs["Normal"])
        mul.data_type, mul.blend_type = "RGBA", "MULTIPLY"
        mul.inputs["Factor"].default_value = 1.0
        L(ct.outputs[0], mul.inputs[6])
        L(sep.outputs[2], mul.inputs[7])
        base = mul.outputs[2]
    else:
        at = N("ShaderNodeAttribute")
        at.attribute_name = "albedo"
        base = at.outputs["Color"]
    geo, sx, ramp, dark = N("ShaderNodeNewGeometry"), N("ShaderNodeSeparateXYZ"), N("ShaderNodeMapRange"), N("ShaderNodeMix")
    L(geo.outputs["Position"], sx.inputs[0])
    L(sx.outputs[1], ramp.inputs[0])
    ramp.inputs[1].default_value, ramp.inputs[2].default_value = 60.0, 620.0
    ramp.inputs[3].default_value, ramp.inputs[4].default_value = 1.0, 0.0
    dark.data_type, dark.blend_type = "RGBA", "MULTIPLY"
    dark.inputs["Factor"].default_value = 1.0
    L(base, dark.inputs[6])
    L(ramp.outputs[0], dark.inputs[7])
    L(dark.outputs[2], bsdf.inputs["Base Color"])
    return m


def picture(objs, d, edge, crack, mat, path, views, samples=32):
    """The hole in a painted wall with a floor, seen from the room."""
    scene = bpy.context.scene
    for o in bpy.context.scene.objects:
        o.hide_render = True
    for o in objs:
        o.hide_render = False
        o.data.materials.clear()
        o.data.materials.append(mat)
    extra = []
    floor_ = d["core"] == "slab"
    # the player's wall with the opening cut out
    big = 2600.0
    ring = np.array([(big, 0), (big, big), (0, big), (-big, big), (-big, 0), (-big, -big), (0, -big), (big, -big)], float)
    bm = bmesh.new()
    hole = [bm.verts.new((p[0], 0.0, p[1])) for p in edge]
    outer = [bm.verts.new((p[0], 0.0, p[1])) for p in ring]
    es = [bm.edges.new((hole[i], hole[(i + 1) % len(hole)])) for i in range(len(hole))] + [bm.edges.new((outer[i], outer[(i + 1) % 8])) for i in range(8)]
    bmesh.ops.triangle_fill(bm, use_beauty=True, use_dissolve=False, edges=es)
    wall = core.new_obj("_wall", bm, recalc=False)
    extra.append(wall)
    wm = bpy.data.materials.new("_paint")
    wm.use_nodes = True
    wm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.42, 0.37, 0.31, 1) if floor_ else (0.60, 0.575, 0.52, 1)
    wm.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.8
    wall.data.materials.append(wm)
    if not floor_:
        z = -d["h"] / 2.0 - (0 if d["floor"] else 700)
        fl = core.box("_floor", -big, big, -big, 0.0, z - 20, z - 0.5)
        fm = bpy.data.materials.new("_floorm")
        fm.use_nodes = True
        fm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.24, 0.15, 0.085, 1)
        fm.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.45
        fl.data.materials.append(fm)
        extra.append(fl)
    if crack is not None:
        crack = core.duplicate(crack, "_cracks_out")
        extra.append(crack)
        gone = [v.value for v in crack.data.attributes["inside"].data]
        bm = bmesh.new()
        bm.from_mesh(crack.data)
        bmesh.ops.delete(bm, geom=[f for f in bm.faces if gone[f.verts[0].index]], context="FACES")
        bm.to_mesh(crack.data)
        bm.free()
        crack.hide_render = False
        cm = bpy.data.materials.new("_crack")
        cm.use_nodes = True
        cm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.02, 0.017, 0.015, 1)
        crack.data.materials.clear()
        crack.data.materials.append(cm)
    w = scene.world or bpy.data.worlds.new("w")
    scene.world = w
    w.use_nodes = True
    w.node_tree.nodes["Background"].inputs[0].default_value = (0.75, 0.80, 0.90, 1)
    w.node_tree.nodes["Background"].inputs[1].default_value = 0.35
    span = max(d["w"], d["h"])
    key = (-1200, -1900, 1500) if not floor_ else (-1500, -2100, 900)
    bpy.ops.object.light_add(type="AREA", location=key)
    l = bpy.context.active_object
    l.data.energy, l.data.size, l.data.color = 2.2e7, 700, (1, 0.90, 0.77)
    l.rotation_euler = (Vector((0, 0, 0)) - l.location).to_track_quat("-Z", "Y").to_euler()
    extra.append(l)
    bpy.ops.object.camera_add()
    cam = bpy.context.active_object
    extra.append(cam)
    cam.data.lens = 34
    cam.data.clip_start, cam.data.clip_end = 10, 20000
    scene.camera = cam
    scene.render.resolution_x, scene.render.resolution_y = (int(v) for v in opt("--picture", "1100x900").split("x"))
    scene.cycles.samples = samples
    scene.cycles.use_denoising = True
    scene.view_settings.view_transform = "Standard"
    for tag, eye in views:
        cam.location = Vector(eye) * span
        up = "Y"
        look = Vector((0, 0, 0)) - cam.location
        cam.rotation_euler = look.to_track_quat("-Z", up).to_euler()
        scene.render.filepath = "%s_%s.png" % (path, tag)
        bpy.ops.render.render(write_still=True)
    for o in extra:
        bpy.data.objects.remove(o, do_unlink=True)
    log("pictures", path)


VIEWS = [("front", (0.25, -1.75, 0.35)), ("side", (-1.35, -1.05, 0.30))]
VIEWS_FLOOR = [("front", (0.1, -1.25, -1.45)), ("side", (-0.9, -1.0, -1.1))]


# ----------------------------------------------------------------------------- main


def main():
    out = os.path.abspath(opt("--work", "breach_work"))
    os.makedirs(out, exist_ok=True)
    stages = opt("--stages", "bake,export,look").split(",")
    only = opt("--only", "S,M,L,F").split(",")
    size = int(opt("--size", "2048"))
    bpy.ops.wm.read_factory_settings(use_empty=True)
    models, pairs = {}, []
    for name in only:
        d = SIZES[name]
        rng = np.random.default_rng(d["seed"])
        ol = Outline(d, rng)
        edge = plaster_edge(ol, d, rng)
        rim = rim_high(name, d, ol, edge, rng)
        rim_low = reduce(rim, d["low"], "rim_%s_low" % name)
        eh, el = edge_strip(name, d, edge, rng, 2.4, 9, True), edge_strip(name, d, edge, np.random.default_rng(1), 0, 2, False)
        ch, cl = cavity(name, d, ol, rng, True), cavity(name, d, ol, rng, False)
        sl, sh = rubble(name, d, ol, rng)
        tubes = conduit(name, d, rng)
        mine = ([(rim_low, rim, 1.0, 14.0), (el, eh, 1.0, 13.0), (cl, ch, 0.28, 26.0)] + [(a, b, 0.9, 6.0) for a, b in zip(sl, sh)]
                + [(a, b, 0.8, 4.0) for a, b in tubes])
        for a, *_ in mine:
            core.triangulate(a)
            shade(a)
        at = {"S": (0, 0), "M": (1, 0), "L": (2, 0), "F": (3, 0)}[name]
        models[name] = dict(d=d, ol=ol, edge=edge, parts=mine, cover=cover(name, edge), cracks=cracks(name, d, ol, edge, rng), at=at)
        pairs += mine
        log("%s low %d triangles, cracks %d" % (name, sum(core.tri_count(a) for a, *_ in mine), core.tri_count(models[name]["cracks"])))
    chunks = []
    if set(only) >= {"S", "M", "L", "F"} or "chunks" in stages:
        for k in range(9):
            hi = chunk(k, np.random.default_rng(900 + k))
            lo = reduce(hi, (170, 130, 90)[k // 3], "Chunk%d" % k)
            core.triangulate(lo)
            shade(lo)
            chunks.append((lo, hi, 0.9, 8.0))
        pairs += chunks
        log("chunks", [core.tri_count(a) for a, *_ in chunks])
    if "high" in stages:
        for name, m in models.items():
            picture([h for _, h, *_ in m["parts"]], m["d"], m["edge"], m["cracks"], shaded(None), os.path.join(out, "high_" + name),
                    VIEWS_FLOOR if m["d"]["core"] == "slab" else VIEWS, int(opt("--samples", "24")))
    if "bake" in stages or "unwrap" in stages:                  # unwrap alone: the maps of an earlier bake still fit
        unwrap(pairs, size)
    if "bake" in stages:
        for i, (a, b, *_) in enumerate(chunks):                 # apart, so none throws occlusion on another
            a.location = b.location = (0, 0, 1000.0 * i)
        bpy.context.view_layer.update()
        bake([(name, m["parts"]) for name, m in models.items()] + ([("chunks", chunks)] if chunks else []), size, int(opt("--samples", "24")), out)
        for a, b, *_ in chunks:
            a.location = b.location = (0, 0, 0)
        bpy.context.view_layer.update()
    for m in models.values():
        tuck(m["parts"][2][0], m["d"])
    if "look" in stages:
        for name, m in models.items():
            picture([a for a, *_ in m["parts"]], m["d"], m["edge"], m["cracks"], shaded(out), os.path.join(out, "look_" + name),
                    VIEWS_FLOOR if m["d"]["core"] == "slab" else VIEWS, int(opt("--samples", "24")))
    if "export" in stages:
        slot = bpy.data.materials.new("Breach")
        clear = bpy.data.materials.new("BreachCracks")
        nodes = []
        for name, m in models.items():
            o = core.join([core.duplicate(a, "x") for a, *_ in m["parts"]], "Breach_" + name)
            nodes.append((o, slot))
            nodes.append((m["cover"], slot))
            nodes.append((m["cracks"], clear))
        nodes += [(a, slot) for a, *_ in chunks]
        for o, mat in nodes:
            o.data.materials.clear()
            o.data.materials.append(mat)
            o.data.polygons.foreach_set("material_index", [0] * len(o.data.polygons))
            if mat is slot:
                shade(o)
            core.to_metres(o)
            o.location = (0, 0, 0)
        for o in bpy.context.scene.objects:
            o.select_set(any(o is n for n, _ in nodes))
        path = os.path.join(out, "Breach.fbx")
        bpy.ops.export_scene.fbx(filepath=path, use_selection=True, apply_scale_options="FBX_SCALE_UNITS", axis_forward="-Z", axis_up="Y",
                                 bake_space_transform=True, object_types={"MESH"}, mesh_smooth_type="OFF", use_tspace=True,
                                 path_mode="STRIP", embed_textures=False, colors_type="NONE")
        log("wrote", path, [(o.name, core.tri_count(o), len(o.data.uv_layers)) for o, _ in nodes])
    if "--ship" in sys.argv:
        art = os.path.join(REPO, "Assets", "Roomfire", "Art", "Fx", "Breach")
        os.makedirs(art, exist_ok=True)
        for f in ("Breach.fbx", "Breach_Color.png", "Breach_Surface.png"):
            shutil.copyfile(os.path.join(out, f), os.path.join(art, f))
        log("shipped to", art)


main()

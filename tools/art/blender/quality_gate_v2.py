"""
Weapon quality gate v2 (art pipeline v2, plan Phase B): measures what the phone shows, the exported FBX
and its maps after ASTC compression, against the reference pack (docs/art/reference/<Name>/) and the
measured finish table (tools/art/texture/finishes.json, read through finish_map.py like the bake and the
composer). Numpy, Pillow and the standard library only, so it runs with a plain python3 and needs no
Blender slot; only the in-room frames render, through fp_preview.py, and only when they are not handed in.

    python3 -I tools/art/blender/quality_gate_v2.py <repo> <Name ...|all> [--asset-root DIR] [--out DIR]
        [--work DIR] [--thresholds quality_gate_v2.json] [--tools-cache DIR] [--cc0 DIR] [--no-astc]
        [--fp-stats <Name>:hip=<stats.json> --fp-stats <Name>:aim=<stats.json>] [--blender <python>]
        [--contact-masks DIR]
    python3 -I tools/art/blender/quality_gate_v2.py <repo> <Name> --write-seen DIR [--seen-size 4096]
        the seen weights and the sight picture as a texture for compose.py --seen (seen_texture)

<asset-root> (default: the repo) holds Assets/Roomfire/Art/Weapons/<Name>/. Reports go to <out>
(default docs/art/quality_gate_v2): <Name>_gate_v2.json and gate_v2_summary.json; heavy files (ASTC
decodes, silhouette overlays, the room backdrop, in-room renders) to <work> (default
$ROOMFIRE_TOOLS_CACHE/gate_v2_work, outside the repository). Exit status 1 when any weapon fails a hard
check. The standard review board built on it: v2/review_board.py. Thresholds and their reasons:
quality_gate_v2.json next to this file.

Everything is measured on the maps as the phone decodes them: each PNG is compressed and decompressed
with Arm's astcenc (v2/astc.py) at the block Assets/Roomfire/Editor/ArtImportRules.cs ships for it
(astc.shipped_blocks: 4x4 normals and 6x6 the rest since DECISIONS 119); the normal metrics are also reported at the plan's 4x4
(critique G21, "astc_planned") and on the PNG. --no-astc measures the PNGs (no encoder needed).

The in-room frames are fp_preview.py renders (the game's shader maths, iOS estimate, hands on) on the
pinned room backdrop: quality_gate_v2.json "room", a view of a CC0 interior HDRI checked by sha256
(tools/art/texture/room_plate.py). --fp-stats hands in frames already rendered on it; --blender renders
them here. Their hand masks make the gloves occluders in the seen weights.

Metrics (all on LOD0; "seen" weights every texel by the screen pixels it covers in the game's hip and
aim views, from fp_camera's view-model camera and the rig's poses, with a z-buffer so hidden faces
count zero, and the gloves hiding what they cover when the frames are there):

  triangles        LOD0 triangles (budget 15000); degenerate triangles (shortest edge under 0.01 mm or
                   area under 0.0001 mm^2) none; slivers (smallest angle under 1 degree) at most 3 %.
                   One definition with the part kit: v2/meshcheck.py. LOD1+ counts are reported.
  silhouette       orthographic side, top and front masks of the LOD0 mesh rasterised on the canvas of
                   the reference pack's silhouette_<view>.png (same mm per pixel, same frame, mapped
                   from Unity model space by the weapon's "frame" entry in the thresholds), and
                   IoU = |model AND reference| / |model OR reference| outside the entry's ignore boxes.
                   Where the pack's label map says which parts were traced from a photo and which were
                   constructed, the judged IoU leaves the constructed parts' boxes out (photo_iou).
                   Diagnostics: the model's offset from the reference and the correction that maximises
                   IoU within +-max_shift_mm, the mean outline error (XOR area / outline length), and
                   the IoU inside each labelled part's box with its source.
  rig_parts        every moving part the pack measured (parts.json with numeric pivot and axis) is a
                   rig part at that pivot, axis and travel.
  hf_normal        micro-detail strength where the player looks: the angle between each texel's
                   tangent-space normal and its own local mean (a Gaussian of sigma_mm on the surface
                   inside the same part; finishes.json's hp_tilt definition), median over the seen
                   texels of each finish, within [lower bound, 1.5 x upper bound] of the finish's
                   hp_tilt_deg_p50 (finishes covering under min_seen_share of the seen pixels, and
                   patterned finishes, are reported only).
  finish           per part (rig.json parts, else the weapon config's regions) the finish from
                   finishes.json (finish_map.resolve: parts only the weapon's default covers are listed,
                   a part with no finish fails), and the part's median linear albedo, its luminance and
                   L*, median roughness (1 - smoothness), metallic: luminance inside the finish's
                   lum_range, roughness inside its range, dielectric finishes with at most
                   dielectric_metal_share_max of metal texels (edge wear: metal coverage over 0.5,
                   from F0, map_arrays) and metal finishes metallic. Worn texels (metal on a
                   dielectric) are left out of the albedo and roughness medians.
                   Hard per finish (pooled) over finish_hard_area_cm2 and per part over
                   part_hard_area_cm2; smaller ones are warnings.
  contrast         finishes.json's "pairs" present on the weapon, by finish_map.contrast(): CIELAB dL*,
                   chroma distance and roughness difference of the measured finish medians; a pair passes
                   when any of its non-zero minimums is met; "judged": false pairs are reported only.
  wear             the hand-contact zone: texels within the posed glove (HandPoses.json grip_R and
                   support_L bones as capsules, radius per bone class plus contact_margin_mm, the
                   surface facing the bone), or bake_masks.py's contact.png (in <contact-masks>/<Name>/
                   or <contact-masks>/; R grip_R or G support_L over 0.5) when given. Needs, over the
                   contact texels of finishes that define wear: worn texels (metal on a dielectric, or on
                   a metal finish a base luminance over worn_lum_ratio x its part's median) at least
                   worn_share_min of them and at least enrichment_min times their share outside the
                   zone (wear goes where hands go), and a handling polish: median roughness inside minus
                   outside at most polish_delta_max.
  aim_clean        the sight picture: texels the aim view shows near the screen centre carry no wear
                   (mean |L* - their part's median| and the metal share of dielectric finishes there).
  lumpiness        clay-like waviness only, micro detail excluded: the normal map is low-passed
                   (Gaussian lowpass_sigma_mm inside each UV island), composed with the mesh's
                   interpolated normal and the FBX's own tangents and binormals into a world-space
                   shading normal on a res x res texel grid, and fitted as an affine function of the 3D
                   position over a window_mm window of the texel's own island (at least half of it
                   valid), judged rim_mm inside the island's border (v1's measure: flats and evenly curved
                   rounds leave no residual). Seen-weighted median and the share over lumpy_deg; fails
                   when under measured_share_min of the seen surface could be measured.
  bake_error       share of the surface whose decoded normal points sideways or inwards (z < 0.26,
                   blue < 0.63: v1's bake-health test), and per UV island: a flat low's island must
                   bake flat at low frequency (skewed projections, a neighbour baked in).
  texture_memory   the weapon's maps at the shipped ASTC blocks with full mip chains, MiB (the plan's
                   blocks reported).
  in_room_hip      readability in the in-room hip frame: highlights (weapon L* p99 - p50) and the
                   judged finish pairs apart on screen; the absolute p90 L* is reported against the
                   Phase C lighting target (DECISIONS: in-room readability).
"""
import argparse
import hashlib
import json
import math
import os
import subprocess
import sys
import time

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "texture"))
sys.path.insert(0, os.path.join(HERE, "v2"))
sys.path.insert(0, HERE)
import astc  # noqa: E402
import fbx_read  # noqa: E402
import finish_map  # noqa: E402  (finishes.json: part -> finish, colour maths, the pairs' contrast test)
import fp_camera  # noqa: E402  (numpy-free: the game's view-model camera)
import meshcheck  # noqa: E402  (degenerate and sliver triangles, shared with the part kit)
import muzzle_gate  # noqa: E402  (numpy z-buffer)
import room_plate  # noqa: E402  (the pinned CC0 room backdrop)

Image.MAX_IMAGE_PIXELS = None
LUMA = np.array([0.2126, 0.7152, 0.0722])
MAP_SUFFIXES = ("_BaseColor", "_MetallicSmoothness", "_Normal", "_Occlusion")


def log(*a):
    print("[gate_v2]", *a, flush=True)


# ============================================================================= colour and statistics


def srgb_to_linear(c):
    return finish_map.srgb_to_linear(np.asarray(c, dtype=np.float64))


def lstar(y):
    return finish_map.lstar(np.asarray(y, dtype=np.float64))


def wquant(v, w, qs):
    v, w = np.asarray(v, dtype=np.float64).ravel(), np.asarray(w, dtype=np.float64).ravel()
    keep = np.isfinite(v) & (w > 0)
    v, w = v[keep], w[keep]
    if len(v) == 0:
        return [float("nan")] * len(qs)
    o = np.argsort(v)
    v, c = v[o], np.cumsum(w[o])
    c = c / c[-1]
    return [float(np.interp(q, c, v)) for q in qs]


def rnd(v, n=3):
    if v is None:
        return None
    v = float(v)
    return None if math.isnan(v) else round(v, n)


# ============================================================================= image helpers


def load_png(path):
    im = Image.open(path)
    if im.mode not in ("RGB", "RGBA", "L"):
        im = im.convert("RGBA")
    a = np.asarray(im)
    if a.dtype == np.uint16:
        return a.astype(np.float32) / 65535.0
    return a.astype(np.float32) / 255.0


def block_mean(img, res):
    """(S, S, C) -> (res, res, C) by block means (S a multiple of res)."""
    s = img.shape[0]
    if s == res:
        return img
    if s % res == 0:
        k = s // res
        return img.reshape(res, k, res, k, img.shape[2]).mean(axis=(1, 3))
    idx = ((np.arange(res) + 0.5) * s / res).astype(int)
    return img[idx][:, idx]


def box1d(a, r, axis):
    if r <= 0:
        return a
    pad = [(0, 0)] * a.ndim
    pad[axis] = (r + 1, r)
    c = np.cumsum(np.pad(a, pad), axis=axis)
    n = a.shape[axis]
    return np.take(c, np.arange(2 * r + 1, 2 * r + 1 + n), axis=axis) - np.take(c, np.arange(0, n), axis=axis)


def gauss(a, sigma):
    """Gaussian blur (three box passes) over the first two axes, zero outside."""
    if sigma < 0.3:
        return a
    w = math.sqrt(12.0 * sigma * sigma / 3.0 + 1.0)
    r = max(1, int(round((w - 1) / 2)))
    for _ in range(3):
        a = box1d(box1d(a, r, 0), r, 1) / float((2 * r + 1) ** 2)
    return a


def masked_mean(vec, mask, sigma):
    """Gaussian mean of vec (H, W, C) over mask only (normalised by the blurred mask)."""
    m = mask.astype(vec.dtype)
    num = gauss(vec * m[..., None], sigma)
    den = gauss(m, sigma)[..., None]
    return num / np.maximum(den, 1e-9)


def erode(mask, r=1):
    if r <= 0:
        return mask
    k = 2 * r + 1
    s = box1d(box1d(mask.astype(np.int32), r, 0), r, 1)
    return mask & (s == k * k)


# ============================================================================= rasterisers


def raster(xy, shape, bary=False, ids=None, out=None):
    """Triangles (T, 3, 2) in pixel coordinates (pixel centres at integers, x = column, y = row).
    Coverage (bool), or with bary=True the first triangle id per pixel and its barycentrics."""
    H, W = shape
    if bary:
        tid = np.full(shape, -1, dtype=np.int32)
        bc = np.zeros(shape + (3,), dtype=np.float32)
    else:
        cov = out if out is not None else np.zeros(shape, dtype=bool)
    lo = np.floor(xy.min(axis=1)).astype(np.int64)
    hi = np.ceil(xy.max(axis=1)).astype(np.int64)
    a, b, c = xy[:, 0], xy[:, 1], xy[:, 2]
    den = (b[:, 1] - c[:, 1]) * (a[:, 0] - c[:, 0]) + (c[:, 0] - b[:, 0]) * (a[:, 1] - c[:, 1])
    keep = (np.abs(den) > 1e-12) & (hi[:, 0] >= 0) & (lo[:, 0] < W) & (hi[:, 1] >= 0) & (lo[:, 1] < H)
    for f in np.nonzero(keep)[0]:
        x0, y0 = max(lo[f, 0], 0), max(lo[f, 1], 0)
        x1, y1 = min(hi[f, 0], W - 1), min(hi[f, 1], H - 1)
        if x1 < x0 or y1 < y0:
            continue
        xs = np.arange(x0, x1 + 1, dtype=np.float64)[None, :]
        ys = np.arange(y0, y1 + 1, dtype=np.float64)[:, None]
        A, B, C, d = a[f], b[f], c[f], den[f]
        w0 = ((B[1] - C[1]) * (xs - C[0]) + (C[0] - B[0]) * (ys - C[1])) / d
        w1 = ((C[1] - A[1]) * (xs - C[0]) + (A[0] - C[0]) * (ys - C[1])) / d
        w2 = 1.0 - w0 - w1
        inside = (w0 >= -1e-6) & (w1 >= -1e-6) & (w2 >= -1e-6)
        if not inside.any():
            continue
        if bary:
            sub = tid[y0:y1 + 1, x0:x1 + 1]
            free = inside & (sub < 0)
            if not free.any():
                continue
            sub[free] = f if ids is None else ids[f]
            bsub = bc[y0:y1 + 1, x0:x1 + 1]
            bsub[free] = np.stack([np.broadcast_to(w0, inside.shape)[free], np.broadcast_to(w1, inside.shape)[free],
                                   np.broadcast_to(w2, inside.shape)[free]], axis=1)
        else:
            cov[y0:y1 + 1, x0:x1 + 1] |= inside
    return (tid, bc) if bary else cov


# ============================================================================= loading


class Asset:
    pass


def in_poly(y, z, poly):
    inside = np.zeros(len(y), dtype=bool)
    n = len(poly)
    for i in range(n):
        y0, z0 = poly[i]
        y1, z1 = poly[(i + 1) % n]
        if z0 == z1:
            continue
        inside ^= ((z0 > z) != (z1 > z)) & (y < (y1 - y0) * (z - z0) / (z1 - z0) + y0)
    return inside


def part_names(a):
    """Part name per triangle: rig.json parts by node for a weapon built in parts, else the weapon
    config's regions by face centroid in its measure frame (first match wins, as the builder)."""
    nodes = a.mesh.node
    rig_parts = (a.rig or {}).get("parts") or []
    if rig_parts and len(set(nodes)) > 1:
        by_node = {p["node"]: p["name"] for p in rig_parts}
        return np.array([by_node.get(n, n) for n in nodes], dtype=object)
    default = a.finish_default[0] if a.finish_default else "body"            # the table's default part
    names = np.full(len(a.mesh.tri), default, dtype=object)
    cfg = a.cfg or {}
    if not cfg.get("regions"):
        return names
    co = a.mesh.co
    cen = co[a.mesh.tri].mean(axis=1)
    lo = co.min(axis=0)
    xm, ym, zm = cen[:, 0] * 1000.0, (cen[:, 2] - lo[2]) * 1000.0, (cen[:, 1] - lo[1]) * 1000.0
    todo = np.ones(len(cen), dtype=bool)
    for reg in cfg["regions"]:
        if "box" in reg:
            y0, y1, z0, z1 = reg["box"]
            poly = [[y0, z0], [y1, z0], [y1, z1], [y0, z1]]
        else:
            poly = reg["poly"]
        m = in_poly(ym, zm, poly) & todo
        if "x" in reg:
            m &= (xm >= reg["x"][0]) & (xm <= reg["x"][1])
        names[m] = reg["name"]
        todo &= ~m
    return names


def load_asset(repo, asset_root, name, work, th, use_astc, cache, maps=True):
    a = Asset()
    a.name = name
    a.art = os.path.join(asset_root, "Assets", "Roomfire", "Art", "Weapons", name)
    a.fbx = os.path.join(a.art, name + ".fbx")
    a.mesh = fbx_read.load_lod(a.fbx, 0)
    assert a.mesh.uv is not None and a.mesh.normal is not None, "%s: FBX has no UVs or normals" % name
    rp = os.path.join(a.art, name + ".rig.json")
    a.rig = json.load(open(rp)) if os.path.isfile(rp) else None
    cp = os.path.join(repo, "tools", "art", "weapons", name + ".json")
    a.cfg = json.load(open(cp)) if os.path.isfile(cp) else None
    a.table = finish_map.load(os.path.join(repo, "tools", "art", "texture", "finishes.json"))
    a.finish_rules, a.finish_default = finish_map.parse_finish_map(a.table, name)
    a.part = part_names(a)
    a.parts = sorted(set(a.part))
    a.pid = np.array([a.parts.index(p) for p in a.part], dtype=np.int32)
    a.resolved = finish_map.resolve(a.table, name, a.parts)
    a.part_finish = [a.resolved["finish"][p] for p in a.parts]
    a.finish = np.array([a.part_finish[i] for i in a.pid], dtype=object)
    if a.resolved["via_default"]:
        log("%s: parts with the weapon's default finish only: %s" % (name, ", ".join(
            "%s -> %s" % (p, a.resolved["finish"][p]) for p in a.resolved["via_default"])))
    if a.resolved["unassigned"]:
        log("%s: parts with no finish: %s" % (name, ", ".join(a.resolved["unassigned"])))
    a.fins = sorted(set(f for f in a.part_finish if f))
    a.fid = np.array([a.fins.index(f) if f else -1 for f in a.finish], dtype=np.int32)
    a.island = uv_islands(a.mesh)
    a.part_area = {}
    a.wcfg = th["weapons"].get(name, {})
    # Maps: the PNGs, and their ASTC round trips at the blocks ArtImportRules.cs ships ("astc") and,
    # where the plan's normal block differs, at that block too ("astc_planned", reported only).
    a.png = {s: os.path.join(a.art, name + s + ".png") for s in MAP_SUFFIXES
             if os.path.isfile(os.path.join(a.art, name + s + ".png"))}
    if not maps:                                           # geometry, rig and finishes only (seen_texture)
        return a
    assert "_Normal" in a.png and "_BaseColor" in a.png and "_MetallicSmoothness" in a.png, "%s: maps missing" % name
    a.blocks = astc.shipped_blocks(repo)
    a.normal_planned = astc.MAP_RULES["_Normal"][2]
    a.decoded = {"png": a.png}
    if use_astc:
        variants = [("astc", a.blocks["_Normal"])]
        if a.normal_planned != a.blocks["_Normal"]:
            variants.append(("astc_planned", a.normal_planned))
        for tag, nb in variants:
            d = os.path.join(work, "astc_%s" % nb, "Assets", "Roomfire", "Art", "Weapons", name)
            t0 = time.time()
            astc.decode_dir(a.art, d, normal_block=nb, cache=cache, prefix=name)
            a.decoded[tag] = {s: os.path.join(d, name + s + ".png") for s in a.png}
            log("%s: ASTC round trip (normals %s) %.1f s -> %s" % (name, nb, time.time() - t0, d))
    a.measure = "astc" if use_astc else "png"
    return a


# ============================================================================= texel grid


def texel_grid(a, res):
    """Triangle id, barycentrics and interpolated surface attributes per texel of a res x res grid over
    the UV atlas (row 0 = the top of the PNG = v 1)."""
    m = a.mesh
    uv = m.uv[m.corner]                                    # (T, 3, 2)
    xy = np.stack([uv[..., 0] * res - 0.5, (1.0 - uv[..., 1]) * res - 0.5], axis=-1)
    t0 = time.time()
    tid, bc = raster(xy, (res, res), bary=True)
    g = {"res": res, "tid": tid, "cov": tid >= 0}
    f = np.where(g["cov"], tid, 0)
    b = bc.astype(np.float64)[..., None]

    def interp(per_corner):
        v = per_corner[m.corner[f]]                        # (res, res, 3, C)
        return (v * b).sum(axis=2)

    def unit(v):
        return v / (np.linalg.norm(v, axis=-1, keepdims=True) + 1e-12)

    g["pos"] = (m.co[m.tri[f]] * b).sum(axis=2)
    g["nrm"] = unit(interp(m.normal))
    if m.tangent is not None and m.binormal is not None:
        g["tan"] = unit(interp(m.tangent))
        g["bin"] = unit(interp(m.binormal))
    else:                                                 # per-triangle frame from the UV derivatives
        P = m.co[m.tri]
        e1, e2 = P[:, 1] - P[:, 0], P[:, 2] - P[:, 0]
        d1, d2 = uv[:, 1] - uv[:, 0], uv[:, 2] - uv[:, 0]
        r = 1.0 / np.where(np.abs(d1[:, 0] * d2[:, 1] - d2[:, 0] * d1[:, 1]) < 1e-12, 1e-12, d1[:, 0] * d2[:, 1] - d2[:, 0] * d1[:, 1])
        T = (e1 * d2[:, 1:2] - e2 * d1[:, 1:2]) * r[:, None]
        B = (e2 * d1[:, 0:1] - e1 * d2[:, 0:1]) * r[:, None]
        g["tan"], g["bin"] = unit(T[f]), unit(B[f])
    n = g["nrm"]
    g["tan"] = unit(g["tan"] - n * (g["tan"] * n).sum(-1, keepdims=True))
    P = m.co[m.tri]
    area = np.linalg.norm(np.cross(P[:, 1] - P[:, 0], P[:, 2] - P[:, 0]), axis=1) / 2.0          # m^2
    e1, e2 = uv[:, 1] - uv[:, 0], uv[:, 2] - uv[:, 0]
    uva = np.abs(e1[:, 0] * e2[:, 1] - e1[:, 1] * e2[:, 0]) / 2.0                                 # atlas share
    texels = uva * res * res
    g["area"] = np.where(g["cov"], (area / np.maximum(texels, 1e-12))[f], 0.0)                       # m^2 per texel
    g["px_per_mm_tri"] = np.sqrt(uva / np.maximum(area * 1e6, 1e-18))                                  # at size 1
    g["pid"] = np.where(g["cov"], a.pid[f], -1)
    g["isl"] = np.where(g["cov"], a.island[f], -1)
    g["fid"] = np.where(g["cov"], a.fid[f], -1)
    log("%s: texel grid %d^2, %.1f%% of the atlas, %.1f s" % (a.name, res, 100 * g["cov"].mean(), time.time() - t0))
    return g


def part_density(a, g, i, size):
    """Area-weighted median texel density (px per mm) of part id i at a map size."""
    sel = a.pid == i
    if not sel.any():
        return float("nan")
    P = a.mesh.co[a.mesh.tri[sel]]
    area = np.linalg.norm(np.cross(P[:, 1] - P[:, 0], P[:, 2] - P[:, 0]), axis=1) / 2.0
    d = g["px_per_mm_tri"][sel] * size
    return wquant(d, area, [0.5])[0]


# ============================================================================= what the player sees


def euler(rot):
    return muzzle_gate.euler(*rot)


def view_weights(a, g, zb_cache, size=None, hands=None, screen=None):
    """Screen pixels each texel covers in the hip and the aim view (0 where hidden or off screen), on the
    19.5:9 review screen. A texel is visible when its depth is within 1.5 mm (+0.4 %) of the z-buffer
    of the posed LOD0 at its pixel, and, when hands[view] (a (H, W) bool mask of the hands as fp_preview
    drew them, review size) is given, its pixel is not a hand's: the gloves hide what they cover.
    Returns {"hip": w, "aim": w}; with screen={} also fills screen[view] = (x, y) review-size pixel
    coordinates per texel (NaN where not visible)."""
    rig = a.rig or {}
    W, H = size or fp_camera.REVIEW_SIZE
    f_full = (H / 2.0) / fp_camera.half_v()
    zs = 2                                                   # z-buffer at half the screen size
    zW, zH = W // zs, H // zs
    out = {}
    for view in ("hip", "aim"):
        if view not in rig:
            continue
        R = euler(rig.get(view + "Rot", [0, 0, 0]))
        pos = np.array(rig[view], float)
        if view == "hip":
            pos = np.array(fp_camera.hip_on_screen(list(pos), W / H))
        key = (a.name, view, W, H)
        if key not in zb_cache:
            pc = a.mesh.co @ R.T + pos
            sv, z = muzzle_gate.project(pc, (zW, zH), fp_camera.VIEW_MODEL_FOV)
            ids, depth = muzzle_gate.zbuffer(sv, z, a.mesh.tri, (0, 0, zW, zH), 0.01, z)
            zb_cache[key] = depth
        depth = zb_cache[key]
        cov = g["cov"]
        p = g["pos"][cov] @ R.T + pos
        n = g["nrm"][cov] @ R.T
        sv, z = muzzle_gate.project(p, (zW, zH), fp_camera.VIEW_MODEL_FOV)
        px, py = np.floor(sv[:, 0]).astype(np.int64), np.floor(sv[:, 1]).astype(np.int64)
        inside = (z > 0.01) & (px >= 0) & (px < zW) & (py >= 0) & (py < zH)
        dz = np.full(len(z), np.inf)
        dz[inside] = depth[py[inside], px[inside]]
        visible = inside & np.isfinite(dz) & (z <= dz * 1.004 + 0.0015)
        fx, fy = sv[:, 0] * zs, sv[:, 1] * zs                  # review-size pixel coordinates
        hm = (hands or {}).get(view)
        if hm is not None:
            hx = np.clip(fx.astype(np.int64), 0, hm.shape[1] - 1)
            hy = np.clip(fy.astype(np.int64), 0, hm.shape[0] - 1)
            visible &= ~hm[hy, hx]
        cosv = np.clip(-(n * p).sum(1) / (np.linalg.norm(p, axis=1) + 1e-12), 0.0, 1.0)
        w = np.zeros(g["cov"].shape)
        w[cov] = np.where(visible, g["area"][cov] * cosv / np.maximum(z, 1e-3) ** 2 * f_full ** 2, 0.0)
        out[view] = w
        if screen is not None:
            xy = np.full(g["cov"].shape + (2,), np.nan, dtype=np.float32)
            xy[cov] = np.where(visible[:, None], np.stack([fx, fy], 1), np.nan)
            screen[view] = xy
    return out


def screen_points(a, keys=("eject", "muzzle", "rearSight", "frontSight")):
    """{view: {rig point: [x, y]}}: where the rig's named points (model frame, metres) land on the review
    screen in the hip and the aim view (the board's 2x crops of the ejection port and the sights)."""
    rig = a.rig or {}
    W, H = fp_camera.REVIEW_SIZE
    out = {}
    for view in ("hip", "aim"):
        if view not in rig:
            continue
        R = euler(rig.get(view + "Rot", [0, 0, 0]))
        pos = np.array(rig[view], float)
        if view == "hip":
            pos = np.array(fp_camera.hip_on_screen(list(pos), W / H))
        pts = {k: rig[k] for k in keys if isinstance(rig.get(k), list) and len(rig[k]) == 3}
        if not pts:
            continue
        pc = np.array(list(pts.values()), float) @ R.T + pos
        sv, z = muzzle_gate.project(pc, (W, H), fp_camera.VIEW_MODEL_FOV)
        out[view] = {k: [rnd(float(sv[i, 0]), 1), rnd(float(sv[i, 1]), 1)] for i, k in enumerate(pts) if z[i] > 0.01}
    return out


def hand_masks(stats_paths):
    """{view: (H, W) bool} hands pixels from fp_preview masks (G channel) next to the given stats files."""
    out = {}
    for view, sp in (stats_paths or {}).items():
        mp = sp[:-5] + ".mask.png" if sp and sp.endswith(".json") else None
        if mp and os.path.isfile(mp):
            out[view] = np.asarray(Image.open(mp).convert("RGB"))[..., 1] > 127
    return out


# ============================================================================= metrics


def mesh_metrics(a, th):
    """LOD0 triangles; degenerate triangles and slivers by v2/meshcheck.py (the part kit's own test)."""
    co, tri = a.mesh.co, a.mesh.tri
    D = th["degenerate"]
    h = meshcheck.triangle_health(co * 1000.0, tri, D["weld_mm"], D["min_area_mm2"], D["sliver_deg"])
    bad, sliver = h["degenerate"], h["sliver"]
    lods = fbx_read.lod_triangle_counts(a.fbx)
    by_part = {}
    for p in sorted(set(a.mesh.node)):
        sel = a.mesh.node == p
        by_part[str(p)] = {"tris": int(sel.sum()), "degenerate": int((bad & sel).sum()), "slivers": int((sliver & sel).sum())}
    share = float(sliver.mean()) if len(tri) else 0.0
    return {"lod0_tris": int(len(tri)), "lod_tris": {str(k): v for k, v in lods.items()},
            "degenerate_tris": int(bad.sum()), "short_edge_tris": int((h["shortest_mm"] < D["weld_mm"]).sum()),
            "zero_area_tris": int((h["area_mm2"] < D["min_area_mm2"]).sum()),
            "sliver_tris": int(sliver.sum()), "sliver_share": rnd(share, 4), "sliver_share_max": D["sliver_share_max"],
            "by_node": by_part,
            "pass": bool(len(tri) <= th["lod0_tris_max"] and bad.sum() <= th["degenerate_tris_max"]
                         and share <= D["sliver_share_max"])}


# ----------------------------------------------------------------------------- silhouettes

AXES = ("forward", "right", "up")


def to_ref(a, p):
    """Unity model metres (V, 3) -> the reference pack's frame (mm), {"forward", "right", "up"}."""
    fr = a.wcfg["reference"]["frame"]
    src = {"x": p[:, 0] * 1000.0, "y": p[:, 1] * 1000.0, "z": p[:, 2] * 1000.0}
    return {ax: src[fr[ax][0]] * fr[ax][1] + fr[ax][2] for ax in AXES}


def outline_mm(mask, mmpp):
    """Outline length of a binary mask: its 4-neighbour boundary edges x pi/4 (a digital boundary's step
    count overstates a smooth outline by 4/pi on average over directions)."""
    m = mask.astype(np.int8)
    steps = np.abs(np.diff(m, axis=0)).sum() + np.abs(np.diff(m, axis=1)).sum() + m[0].sum() + m[-1].sum() + m[:, 0].sum() + m[:, -1].sum()
    return float(steps) * mmpp * math.pi / 4.0


def label_sources(rdir):
    """{label value (str): source} from the pack's dimensions.json silhouettes.side.labels."""
    p = os.path.join(rdir, "dimensions.json")
    if not os.path.isfile(p):
        return {}
    labels = json.load(open(p)).get("silhouettes", {}).get("side", {}).get("labels", {})
    return {k: v.get("source", "") for k, v in labels.items()}


def silhouettes(a, th, work):
    ref = a.wcfg.get("reference")
    if not ref:
        return None
    rdir = os.path.join(a.repo, ref["dir"])
    q = to_ref(a, a.mesh.co)
    sources = label_sources(rdir)
    res = {}
    for view, spec in ref["views"].items():
        path = os.path.join(rdir, spec["file"])
        R = np.asarray(Image.open(path).convert("L")) > 127
        H, W = R.shape
        (ua, u0, du), (va, v0, dv) = spec["u"], spec["v"]
        px = (q[ua] - u0) / du - 0.5
        py = (q[va] - v0) / dv - 0.5
        xy = np.stack([px, py], axis=-1)[a.mesh.tri]
        M = raster(xy, (H, W))
        ign = np.zeros((H, W), dtype=bool)
        for box in spec.get("ignore", []):
            ua0, ua1, va0, va1 = box
            c0, c1 = sorted([(ua0 - u0) / du - 0.5, (ua1 - u0) / du - 0.5])
            r0, r1 = sorted([(va0 - v0) / dv - 0.5, (va1 - v0) / dv - 0.5])
            ign[max(int(math.floor(r0)), 0):int(math.ceil(r1)) + 1, max(int(math.floor(c0)), 0):int(math.ceil(c1)) + 1] = True
        Rm, Mm = R & ~ign, M & ~ign
        inter, union = (Rm & Mm).sum(), (Rm | Mm).sum()
        iou = inter / max(union, 1)
        mmpp = abs(du)
        # best translation (diagnostic): FFT correlation of the two masks
        ms = th["silhouette"]["max_shift_mm"]
        k = int(round(ms / mmpp))
        Fa = np.fft.rfft2(Rm.astype(np.float32), s=(H + k, W + k))
        Fb = np.fft.rfft2(Mm.astype(np.float32), s=(H + k, W + k))
        corr = np.fft.irfft2(Fa * np.conj(Fb), s=(H + k, W + k))
        best = (0, 0, iou)
        na, nb = Rm.sum(), Mm.sum()
        for sy in range(-k, k + 1):
            for sx in range(-k, k + 1):
                ov = corr[sy % (H + k), sx % (W + k)]
                v = ov / max(na + nb - ov, 1)
                if v > best[2] + 1e-9:
                    best = (sx, sy, v)
        perim_mm = outline_mm(R, mmpp)
        xor_mm2 = (Rm ^ Mm).sum() * mmpp * mmpp
        # best (sx, sy) puts reference pixel x + s on model pixel x: the model sits -s from the
        # reference (model_offset_mm) and moving it by +s (correction_mm) gives best_shift_iou.
        out = {"iou": rnd(iou, 4), "model_area_mm2": rnd(Mm.sum() * mmpp * mmpp, 0), "ref_area_mm2": rnd(na * mmpp * mmpp, 0),
               "missing_mm2": rnd((Rm & ~Mm).sum() * mmpp * mmpp, 0), "extra_mm2": rnd((Mm & ~Rm).sum() * mmpp * mmpp, 0),
               "outline_mm": rnd(perim_mm, 0), "mean_outline_error_mm": rnd(xor_mm2 / max(perim_mm, 1e-9), 2),
               "model_offset_mm": {ua: rnd(best[0] * -du, 2), va: rnd(best[1] * -dv, 2)},
               "correction_mm": {ua: rnd(best[0] * du, 2), va: rnd(best[1] * dv, 2)},
               "best_shift_iou": rnd(best[2], 4), "weight": spec.get("weight", "hard"),
               "confidence": spec.get("confidence", "high")}
        lim = th["silhouette"]["%s_iou_min" % view]
        out["min"] = lim
        out["pass"] = bool(iou >= lim)
        # per labelled part (side view of packs with a label map)
        lab_file = spec.get("labels")
        if lab_file:
            L = np.asarray(Image.open(os.path.join(rdir, lab_file)))
            if L.ndim == 3:
                L = L[..., 0]
            names = spec.get("label_names", {})
            parts = {}
            pad = int(round(3.0 / mmpp))
            built = np.zeros((H, W), dtype=bool)                  # boxes of constructed labels
            for lv in sorted(set(np.unique(L)) - {0}):
                ys, xs = np.nonzero(L == lv)
                y0, y1 = max(ys.min() - pad, 0), min(ys.max() + pad, H - 1)
                x0, x1 = max(xs.min() - pad, 0), min(xs.max() + pad, W - 1)
                rr, mm_ = Rm[y0:y1 + 1, x0:x1 + 1], Mm[y0:y1 + 1, x0:x1 + 1]
                src = sources.get(str(int(lv)), "")
                photo = src.startswith("photo")
                if src and not photo:
                    built[y0:y1 + 1, x0:x1 + 1] = True
                parts[names.get(str(lv), str(lv))] = {
                    "box_iou": rnd((rr & mm_).sum() / max((rr | mm_).sum(), 1), 3),
                    "missing_mm2": rnd((rr & ~mm_).sum() * mmpp * mmpp, 0), "extra_mm2": rnd((mm_ & ~rr).sum() * mmpp * mmpp, 0),
                    "source": src or None, "weight": 1.0 if (photo or not src) else 0.0}
            out["parts"] = parts
            if sources:
                # the IoU with constructed labels at zero weight: their boxes are left out unless a
                # photo-traced label is there too (where the outline is measured, not drawn)
                photo_px = np.isin(L, [int(k) for k, v in sources.items() if v.startswith("photo")])
                keep = ~(built & ~photo_px)
                out["photo_iou"] = rnd((Rm & Mm & keep).sum() / max(((Rm | Mm) & keep).sum(), 1), 4)
                out["photo_share_of_ref"] = rnd((Rm & keep).sum() / max(Rm.sum(), 1), 3)
        if out.get("photo_iou") is not None:            # constructed labels weigh zero in the judged IoU
            out["judged_iou"] = "photo_iou"
            out["pass"] = bool(out["photo_iou"] >= lim)
        else:
            out["judged_iou"] = "iou"
        # overlay: grey both, red reference only (missing), cyan model only (extra), olive ignored
        img = np.zeros((H, W, 3), dtype=np.uint8)
        img[:] = (16, 16, 18)
        img[R & M] = (190, 190, 190)
        img[R & ~M] = (230, 60, 50)
        img[M & ~R] = (40, 180, 235)
        img[ign] = (img[ign] * 0.5 + np.array([90, 90, 20]) * 0.5).astype(np.uint8)
        op = os.path.join(work, "%s_silhouette_%s.png" % (a.name, view))
        Image.fromarray(img).save(op)
        out["overlay"] = op
        res[view] = out
        log("%s: silhouette %s IoU %.4f, photo-only %s (model offset %s, corrected IoU %.4f), outline error %.2f mm" % (
            a.name, view, iou, out.get("photo_iou"), out["model_offset_mm"], best[2], out["mean_outline_error_mm"]))
    hard = [v for v in res.values() if v["weight"] == "hard"]
    return {"views": res, "pass": all(v["pass"] for v in hard)}


# ----------------------------------------------------------------------------- normals


def normal_ts(path, res):
    n = block_mean(load_png(path)[..., :3], res) * 2.0 - 1.0
    return n / (np.linalg.norm(n, axis=-1, keepdims=True) + 1e-12)


def per_part_filter(a, g, n, sigma_mm, groups=None):
    """Masked Gaussian mean of a tangent-space normal field (sigma_mm on the surface). Parts are grouped
    by their texel density (sigma in 0.5 texel bins) and each group is filtered over its own texels, so
    the background and the other groups' islands never bleed in (islands of one group can, within a
    texel or two of where they touch in the atlas)."""
    out = np.zeros(n.shape, dtype=np.float32)
    res = g["res"]
    by = {}
    for i in np.unique(g["pid"][g["cov"]]):
        sig = part_density(a, g, i, res) * sigma_mm
        if np.isfinite(sig):
            by.setdefault(round(sig * 2) / 2, []).append(i)
    for sig, ids in by.items():
        m = np.isin(g["pid"], ids)
        if groups is not None:                                 # filter each island on its own
            for k in np.unique(groups[m & g["cov"]]):
                mk = m & (groups == k)
                ys, xs = np.nonzero(mk)
                pad = int(4 * sig) + 2
                y0, y1, x0, x1 = max(ys.min() - pad, 0), min(ys.max() + pad, res - 1), max(xs.min() - pad, 0), min(xs.max() + pad, res - 1)
                sl = (slice(y0, y1 + 1), slice(x0, x1 + 1))
                sub = masked_mean(n[sl].astype(np.float32), mk[sl], sig)
                out[sl][mk[sl]] = sub[mk[sl]]
            continue
        ys, xs = np.nonzero(m)
        pad = int(4 * sig) + 2
        y0, y1, x0, x1 = max(ys.min() - pad, 0), min(ys.max() + pad, res - 1), max(xs.min() - pad, 0), min(xs.max() + pad, res - 1)
        sl = (slice(y0, y1 + 1), slice(x0, x1 + 1))
        sub = masked_mean(n[sl].astype(np.float32), m[sl], sig)
        out[sl][m[sl]] = sub[m[sl]]
    return out / (np.linalg.norm(out, axis=-1, keepdims=True) + 1e-12)


def hf_normal(a, g, seen, th):
    """High-pass tilt per finish over the seen texels, for each decoded normal variant."""
    T = th["hf_normal"]
    total_seen = seen[g["cov"]].sum()
    res = {}
    for tag in [t for t in ("astc", "astc_planned", "png") if t in a.decoded]:
        n = normal_ts(a.decoded[tag]["_Normal"], g["res"])
        mean = per_part_filter(a, g, n, T["sigma_mm"])
        hp = np.degrees(np.arccos(np.clip((n * mean).sum(-1), -1, 1)))
        fins = {}
        for k in np.unique(g["fid"][g["fid"] >= 0]):
            fin = a.fins[k]
            m = g["fid"] == k
            w = seen[m]
            share = w.sum() / max(total_seen, 1e-12)
            mn = a.table["finishes"][fin].get("micro_normal", {})
            tgt = mn.get("hp_tilt_deg_p50")
            patterned = bool(mn.get("patterned"))
            p50_seen, p90_seen = wquant(hp[m], w, [0.5, 0.9]) if w.sum() > 0 else (float("nan"), float("nan"))
            p50_all = wquant(hp[m], g["area"][m], [0.5])[0]
            e = {"seen_share": rnd(share, 4), "hp_tilt_p50_seen": rnd(p50_seen, 2), "hp_tilt_p90_seen": rnd(p90_seen, 2),
                 "hp_tilt_p50_all": rnd(p50_all, 2), "target": tgt, "patterned": patterned}
            if patterned:
                # checkering and stipple are modelled or baked relief, not micro noise: their tilt says
                # nothing about the micro detail, so they are reported and never gated (S1/S2)
                e["note"] = "patterned finish: reported only"
            elif tgt and share >= T["min_seen_share"]:
                e["max"] = rnd(tgt[1] * T["upper_factor"], 2)
                e["under"] = bool(p50_seen < tgt[0])
                e["over"] = bool(p50_seen > tgt[1] * T["upper_factor"])
                e["pass"] = not e["under"] and not e["over"]
            fins[fin] = e
        gated = [e for e in fins.values() if "pass" in e]
        seen_ok = sum(e["seen_share"] for e in gated if e["pass"])
        res[tag] = {"finishes": fins, "seen_share_meeting_min": rnd(seen_ok, 3),
                    "pass": bool(gated) and all(e["pass"] for e in gated)}
        if tag == a.measure:
            hp_keep = hp
    out = res.get(a.measure, {})
    out = dict(out)
    out["variants"] = {k: {"seen_share_meeting_min": v["seen_share_meeting_min"],
                           "hp_tilt_p50_seen": {f: e["hp_tilt_p50_seen"] for f, e in v["finishes"].items()}}
                       for k, v in res.items()}
    out["sigma_mm"] = T["sigma_mm"]
    return out, hp_keep


def lumpiness_map(n, valid, h, pos, min_valid=0.5):
    """v1's measure (quality_gate.py): RMS residual angle of an affine fit of the normal field to the 3D
    position over a (2h+1)^2 window, using the window's valid texels only; NaN where under min_valid
    of the window is valid (a texel at a seam or a thin part still gets a fit from its own side)."""
    def box_sum(x, hh):
        return box1d(box1d(x, hh, 0), hh, 1)
    v = valid.astype(np.float64)
    k = 2 * h + 1
    cnt = box_sum(v, h)
    ok = cnt >= min_valid * k * k
    c = np.maximum(cnt, 1.0)
    pw = pos * v[..., None]
    nw = n * v[..., None]
    mp = box_sum(pw, h) / c[..., None]
    mn = box_sum(nw, h) / c[..., None]
    cpp = np.empty(pos.shape[:2] + (3, 3))
    cnp = np.empty(pos.shape[:2] + (3, 3))
    for i in range(3):
        for j in range(i, 3):
            cpp[..., i, j] = box_sum(pw[..., i] * pos[..., j], h) / c - mp[..., i] * mp[..., j]
            cpp[..., j, i] = cpp[..., i, j]
        for j in range(3):
            cnp[..., i, j] = box_sum(nw[..., i] * pos[..., j], h) / c - mn[..., i] * mp[..., j]
    snn = box_sum((nw * n).sum(axis=2), h) / c - (mn * mn).sum(axis=2)
    cpp += np.eye(3) * (0.02e-3) ** 2
    out = np.full(valid.shape, np.nan)
    sel = ok & valid
    if sel.any():
        cc, x = cpp[sel], cnp[sel]
        coef = np.linalg.solve(cc, np.transpose(x, (0, 2, 1)))
        explained = np.einsum("mij,mji->m", x, coef)
        out[sel] = np.sqrt(np.maximum(snn[sel] - explained, 0.0))
    return out


def lumpiness(a, gl, seen_l, th):
    T = th["lumpiness"]
    res = gl["res"]
    n = normal_ts(a.decoded[a.measure]["_Normal"], res)
    lp = per_part_filter(a, gl, n, T["lowpass_sigma_mm"], groups=gl["isl"])
    shade = gl["tan"] * lp[..., 0:1] + gl["bin"] * lp[..., 1:2] + gl["nrm"] * lp[..., 2:3]
    shade /= np.linalg.norm(shade, axis=-1, keepdims=True) + 1e-12
    shade[~gl["cov"]] = 0
    dens = np.zeros((res, res))
    for i in np.unique(gl["pid"][gl["cov"]]):
        dens[gl["pid"] == i] = part_density(a, gl, i, res)
    half = np.clip(np.round(T["window_mm"] / 2.0 * dens), 1, 24)
    lump = np.full((res, res), np.nan)
    for h in sorted(set(int(v) for v in np.unique(half[gl["cov"]]))):
        sel = gl["cov"] & (half == h)
        if sel.any():
            # each texel's window counts its own UV island only (a neighbouring island in the atlas,
            # even of the same part, is not surface next to it)
            for i in np.unique(gl["isl"][sel]):
                own = gl["isl"] == i
                ys, xs = np.nonzero(own & sel)
                pad = h + 1
                y0, y1, x0, x1 = max(ys.min() - pad, 0), ys.max() + pad + 1, max(xs.min() - pad, 0), xs.max() + pad + 1
                sl = (slice(y0, y1), slice(x0, x1))
                sub = lumpiness_map(shade[sl], own[sl], h, gl["pos"][sl], T["window_min_valid"])
                # the island's rim (rim_mm in from its UV border) is where bevels and fillets turn the
                # surface: a step no affine fit follows, design rather than waviness; judged inside it
                r = int(round(T["rim_mm"] * float(np.median(dens[own]))))
                m_ = erode(own[sl], r) & sel[sl]
                lump[sl][m_] = sub[m_]
    deg = np.degrees(lump)
    m = gl["cov"] & np.isfinite(deg)
    w = seen_l[m]
    p50, p75 = wquant(deg[m], w, [0.5, 0.75]) if w.sum() > 0 else (float("nan"), float("nan"))
    lumpy = (w * (deg[m] > T["lumpy_deg"])).sum() / max(w.sum(), 1e-12)
    by_finish = {}
    for k in np.unique(gl["fid"][m & (gl["fid"] >= 0)]):
        fin = a.fins[k]
        mm = m & (gl["fid"] == k)
        ww = seen_l[mm]
        if ww.sum() <= 0:
            continue
        by_finish[fin] = {"p50_deg": rnd(wquant(deg[mm], ww, [0.5])[0], 2),
                          "lumpy_area": rnd((ww * (deg[mm] > T["lumpy_deg"])).sum() / ww.sum(), 3)}
    measured = w.sum() / max(seen_l[gl["cov"]].sum(), 1e-12)
    return {"p50_deg_seen": rnd(p50, 2), "p75_deg_seen": rnd(p75, 2), "lumpy_area_seen": rnd(lumpy, 3),
            "measured_share_of_seen": rnd(measured, 3), "measured_share_min": T["measured_share_min"],
            "window_min_valid": T["window_min_valid"], "by_finish": by_finish,
            "pass": bool(p50 <= T["p50_deg_max"] and lumpy <= T["lumpy_area_max"] and measured >= T["measured_share_min"])}, deg


# ----------------------------------------------------------------------------- finishes and wear


def wear_metal_f0(table, fin):
    """F0 luminance of the metal under a dielectric finish (its edge_wear "to", default bare aluminium)."""
    F = table["finishes"]
    ew = ((F[fin].get("wear") or {}).get("edge_wear") or {}) if isinstance(F[fin].get("wear"), dict) else {}
    to = str(ew.get("to", "bare_aluminium")).split(" ")[-1]
    f = F.get(to, {}).get("f0_linear") or {}
    return float(f.get("target_lum", 0.9))


def map_arrays(a, g):
    """Linear albedo, metal and roughness on the gate's grid. Metal on a dielectric finish is metal
    COVERAGE, (F0 - 0.04) / (F0_metal - 0.04) with F0 = lerp(0.04, albedo, metallic) per texel averaged
    over the cell: the composer writes a scratch or chip that covers a share c of a texel as metallic
    near 1 with a dark albedo whose F0 is 0.04 + c (F0_metal - 0.04) (compose.py metal_cover), so a
    texel's metallic says nothing about how much of it is metal; its F0 does. On a metal finish it is
    the metallic itself."""
    res = g["res"]
    d = a.decoded[a.measure]
    base = srgb_to_linear(load_png(d["_BaseColor"])[..., :3]).astype(np.float32)
    msf = load_png(d["_MetallicSmoothness"])
    f0 = block_mean((0.04 * (1.0 - msf[..., 0]) + (base @ LUMA) * msf[..., 0])[..., None], res)[..., 0]
    lin = block_mean(base, res)
    ms = block_mean(msf, res)
    metal = ms[..., 0].copy()
    F = a.table["finishes"]
    for k, fin in enumerate(a.fins):
        if F[fin]["metallic"] != 0:
            continue
        m = g["fid"] == k
        metal[m] = np.clip((f0[m] - 0.04) / max(wear_metal_f0(a.table, fin) - 0.04, 1e-3), 0.0, 1.0)
    return lin, metal, 1.0 - ms[..., 3]


def finishes(a, g, lin, metal, rough, th):
    T = th["finish"]
    F = a.table["finishes"]
    cov = erode(g["cov"], T["erode_px"])
    lum = lin @ LUMA
    parts, fins = {}, {}

    def measure(mask, fin):
        f = F[fin]
        dielectric = f["metallic"] == 0
        w = g["area"][mask]
        if w.sum() <= 0:
            return None
        metal_share = (w * (metal[mask] > 0.5)).sum() / w.sum()
        keep = mask & (metal < 0.5) if dielectric else mask
        if g["area"][keep].sum() < 0.3 * w.sum():
            keep = mask
        wk = g["area"][keep]
        rgb = [wquant(lin[keep][:, c], wk, [0.5])[0] for c in range(3)]
        y = wquant(lum[keep], wk, [0.05, 0.5, 0.95])
        rr = wquant(rough[keep], wk, [0.05, 0.5, 0.95])
        alb = f.get("albedo_linear") or f.get("f0_linear")
        lo, hi = alb["lum_range"]
        r0, r1 = f["roughness"]["range"]
        e = {"area_cm2": rnd(w.sum() * 1e4, 2), "albedo_rgb": [rnd(v, 4) for v in rgb], "lum_p5_p50_p95": [rnd(v, 4) for v in y],
             "Lstar": rnd(float(lstar(y[1])), 1), "rough_p5_p50_p95": [rnd(v, 3) for v in rr],
             "metallic_mean": rnd((w * metal[mask]).sum() / w.sum(), 3), "metal_share": rnd(metal_share, 4),
             "target": {"lum_range": [lo, hi], "Lstar": rnd(float(lstar(alb["target_lum"])), 1), "rough_range": [r0, r1],
                        "metallic": f["metallic"]},
             "lum_ok": bool(lo <= y[1] <= hi), "rough_ok": bool(r0 <= rr[1] <= r1)}
        if dielectric:
            e["metal_ok"] = bool(metal_share <= T["dielectric_metal_share_max"])
        else:
            e["metal_ok"] = bool(e["metallic_mean"] >= T["metal_metallic_min"])
        e["ok"] = e["lum_ok"] and e["rough_ok"] and e["metal_ok"]
        e["_rgb"] = rgb
        return e

    for i in np.unique(g["pid"][cov]):
        part, fin = a.parts[i], a.part_finish[i]
        m = cov & (g["pid"] == i)
        if fin is None:
            parts[part] = {"finish": None, "note": "no finish in finishes.json for this part"}
            continue
        e = measure(m, fin)
        if e:
            e["finish"] = fin
            e["hard"] = bool(e["area_cm2"] >= T["part_hard_area_cm2"])
            parts[part] = e
    for k in np.unique(g["fid"][cov & (g["fid"] >= 0)]):
        fin = a.fins[k]
        e = measure(cov & (g["fid"] == k), fin)
        if e:
            e["parts"] = sorted(p for p, v in parts.items() if v.get("finish") == fin)
            e["hard"] = bool(e["area_cm2"] >= T["finish_hard_area_cm2"])
            fins[fin] = e
    hard_fail = [("part " + k) for k, v in parts.items() if v.get("hard") and not v["ok"]] + \
                [("finish " + k) for k, v in fins.items() if v.get("hard") and not v["ok"]] + \
                [("part %s has no finish" % k) for k in a.resolved["unassigned"]]
    return {"parts": parts, "finishes": fins, "hard_failures": hard_fail,
            "via_default": {p: a.resolved["finish"][p] for p in a.resolved["via_default"]},
            "unassigned": a.resolved["unassigned"], "pass": not hard_fail}


def contrast(a, fins, th):
    """finishes.json's pairs on the measured finish medians, by finish_map.contrast() (the function the
    table's own at_targets are written with). Pairs marked "judged": false are reported, not judged."""
    out = []
    for p in a.table.get("pairs", []):
        A, B = fins.get(p["a"]), fins.get(p["b"])
        if not A or not B or min(A["area_cm2"], B["area_cm2"]) < th["contrast"]["min_area_cm2"]:
            continue
        c = finish_map.contrast(p, A["_rgb"], A["rough_p5_p50_p95"][1], B["_rgb"], B["rough_p5_p50_p95"][1])
        out.append({"a": p["a"], "b": p["b"], "dLstar": rnd(c["dLstar"], 1), "dRough": rnd(c["dRough"], 3),
                    "dChroma": rnd(c["dChroma"], 1), "min": c["min"], "judged": finish_map.judged(p),
                    "where": p.get("where"), "pass": c["pass"]})
    return {"pairs": out, "pass": all(p["pass"] is not False for p in out)}


BONE_CLASS_RADIUS = {"wrist": "heel", "palm": "palm", "thumb": "thumb"}


def hand_segments(a, th):
    """Capsules (p0, p1, radius m) of the posed glove from HandPoses.json bone heads."""
    W = th["wear"]
    path = os.path.join(a.repo, "Assets", "Roomfire", "Art", "Hands", "HandPoses.json")
    if not os.path.isfile(path):
        return []
    poses = json.load(open(path)).get("weapons", {}).get(a.name, {}).get("poses", {})
    rad = {k: v / 1000.0 for k, v in W["radii_mm"].items()}
    segs = []
    for pname in W["poses"]:
        p = poses.get(pname)
        if not p or p.get("follows"):
            continue
        s = p["hand"]
        b = {k: np.array(v["position"], float) for k, v in p["bones"].items()}

        def B(n):
            return b.get("%s_%s" % (n, s))
        if B("wrist") is not None and B("palm") is not None:
            segs.append((B("wrist"), B("palm"), rad["heel"]))
        for fng in ("thumb", "index", "middle", "ring", "pinky"):
            j = [B("%s_0%d" % (fng, i)) for i in (1, 2, 3)]
            if any(v is None for v in j):
                continue
            tip = j[2] + 0.8 * (j[2] - j[1])
            r = rad["thumb"] if fng == "thumb" else rad["finger"]
            if B("palm") is not None:
                segs.append((B("palm"), j[0], rad["palm"] if fng != "thumb" else rad["thumb"]))
            segs += [(j[0], j[1], r), (j[1], j[2], r), (j[2], tip, r)]
    return segs


def contact_mask(a, g, th, masks_dir):
    if masks_dir:
        # bake_masks.py's contact.png (R grip_R, G support_L, the poses the gate asks about), in
        # <masks>/<Name>/ or <masks>/ itself
        for p in (os.path.join(masks_dir, a.name, "contact.png"), os.path.join(masks_dir, "contact.png")):
            if os.path.isfile(p):
                img = block_mean(load_png(p)[..., :2], g["res"])
                return (img.max(axis=-1) > 0.5) & g["cov"], "bake_masks " + p
    segs = hand_segments(a, th)
    cov = g["cov"]
    P, N = g["pos"][cov], g["nrm"][cov]
    hit = np.zeros(len(P), dtype=bool)
    margin = th["wear"]["contact_margin_mm"] / 1000.0
    for p0, p1, r in segs:
        d = p1 - p0
        L2 = max(float(d @ d), 1e-12)
        t = np.clip(((P - p0) @ d) / L2, 0, 1)
        c = p0 + t[:, None] * d
        v = c - P
        dist = np.linalg.norm(v, axis=1)
        hit |= (dist <= r + margin) & ((v * N).sum(1) > 0)
    m = np.zeros(cov.shape, dtype=bool)
    m[cov] = hit
    return m, "HandPoses capsules (%d)" % len(segs)


def wear(a, g, lin, metal, rough, contact, th):
    W = th["wear"]
    F = a.table["finishes"]
    cov = erode(g["cov"], th["finish"]["erode_px"])
    lum = lin @ LUMA
    # worn: metal showing through a dielectric coating (chips, cut scratches), or on a metal finish a
    # texel much lighter than its part. Light dielectric texels (sight paint, filled markings) are paint,
    # not wear, so the luminance test is for metal finishes only.
    worn = np.zeros(cov.shape, dtype=bool)
    dielectric = [k for k, f in enumerate(a.fins) if F[f]["metallic"] == 0]
    on_metal = cov & (g["fid"] >= 0) & ~np.isin(g["fid"], dielectric)
    for i in np.unique(g["pid"][on_metal]):
        m = on_metal & (g["pid"] == i)
        worn[m] = lum[m] > W["worn_lum_ratio"] * np.median(lum[m])
    worn |= cov & (metal > 0.5) & np.isin(g["fid"], dielectric)
    defines = [k for k, f in enumerate(a.fins) if isinstance(F[f].get("wear"), dict) and
               (F[f]["wear"].get("edge_wear") or F[f]["wear"].get("handling_polish"))]
    zone = cov & np.isin(g["fid"], defines)
    ci, co_ = zone & contact, zone & ~contact
    A = g["area"]
    if A[ci].sum() <= 0:
        return {"pass": False, "note": "no contact texels on finishes that define wear", "contact_cm2": 0.0}, worn
    sh_in = (A[ci] * worn[ci]).sum() / A[ci].sum()
    sh_out = (A[co_] * worn[co_]).sum() / max(A[co_].sum(), 1e-12)
    pol, wts, per = [], [], {}
    for k in np.unique(g["fid"][ci]):
        fin = a.fins[k]
        fk = g["fid"] == k
        mi, mo = ci & fk & ~worn, co_ & fk & ~worn
        if A[mi].sum() * 1e4 < W["polish_min_area_cm2"] or A[mo].sum() <= 0:
            continue
        dr = wquant(rough[mi], A[mi], [0.5])[0] - wquant(rough[mo], A[mo], [0.5])[0]
        per[fin] = {"contact_cm2": rnd(A[mi].sum() * 1e4, 2), "rough_delta": rnd(dr, 3),
                    "worn_share_in": rnd((A[ci & fk] * worn[ci & fk]).sum() / max(A[ci & fk].sum(), 1e-12), 4)}
        pol.append(dr)
        wts.append(A[mi].sum())
    polish = float(np.average(pol, weights=wts)) if pol else float("nan")
    enrich = sh_in / max(sh_out, 1e-6)
    ok = (sh_in >= W["worn_share_min"]) and (enrich >= W["enrichment_min"]) and (not math.isnan(polish)) and \
        (polish <= W["polish_delta_max"])
    return {"contact_cm2": rnd(A[contact & cov].sum() * 1e4, 1), "worn_share_contact": rnd(sh_in, 4),
            "worn_share_elsewhere": rnd(sh_out, 4), "enrichment": rnd(enrich, 2), "polish_rough_delta": rnd(polish, 3),
            "by_finish": per, "pass": bool(ok)}, worn


def uv_islands(m):
    """UV island id per triangle: triangles sharing a corner (same vertex and the same UV) are one island."""
    T = len(m.tri)
    uvq = np.round(m.uv[m.corner] * 2 ** 20).astype(np.int64)              # (T, 3, 2)
    key = np.stack([m.tri, uvq[..., 0], uvq[..., 1]], axis=-1).reshape(-1, 3)
    _, kid = np.unique(key, axis=0, return_inverse=True)
    kid = kid.ravel()
    lab = np.arange(T)
    owner = np.repeat(np.arange(T), 3)
    while True:
        kmin = np.full(kid.max() + 1, T, dtype=np.int64)
        np.minimum.at(kmin, kid, lab[owner])
        new = kmin[kid].reshape(T, 3).min(axis=1)
        new = np.minimum(new, lab)
        new = new[new]                                                  # pointer jumping
        if np.array_equal(new, lab):
            break
        lab = new
    _, isl = np.unique(lab, return_inverse=True)
    return isl.ravel()


def bake_error(a, g, seen, th):
    """Two tests. Broken texels: the decoded normal points sideways or inwards (z < 0.26, blue < 0.63:
    v1's bake-health test), share of the surface, per variant. And per UV island: an island whose low
    poly is flat (face normals within flat_deg) must have a flat bake at low frequency; a low-passed
    (lowpass_mm Gaussian) tangent-space tilt over lf_tilt_deg_max there is a cage or projection error
    (a skewed ray hit, a neighbouring part baked in), not detail. Islands over the limit fail the check
    when they reach island_area_cm2 or island_seen_share."""
    T = th["bake"]
    res = g["res"]
    out = {}
    for tag in [t for t in ("astc", "astc_planned", "png") if t in a.decoded]:
        n = load_png(a.decoded[tag]["_Normal"])[..., 2:3]
        bad = block_mean((n < 0.63).astype(np.float32), res)[..., 0]
        A = g["area"]
        out[tag] = rnd((A * bad).sum() / A.sum(), 5)
    m = a.mesh
    isl_t = a.island
    P = m.co[m.tri]
    fn = np.cross(P[:, 1] - P[:, 0], P[:, 2] - P[:, 0])
    farea = np.linalg.norm(fn, axis=1) / 2.0
    fn = fn / (2.0 * farea[:, None] + 1e-30)
    nI = isl_t.max() + 1
    acc = np.zeros((nI, 3))
    np.add.at(acc, isl_t, fn * farea[:, None])
    asum = np.bincount(isl_t, weights=farea, minlength=nI)
    meanv = acc / np.maximum(asum, 1e-30)[:, None]
    dev = np.degrees(np.arccos(np.clip((fn * (meanv[isl_t] / (np.linalg.norm(meanv[isl_t], axis=1, keepdims=True) + 1e-30))).sum(1), -1, 1)))
    maxdev = np.zeros(nI)
    np.maximum.at(maxdev, isl_t, dev)
    flat = maxdev <= T["flat_deg"]
    nt = normal_ts(a.decoded[a.measure]["_Normal"], res)
    lp = per_part_filter(a, g, nt, T["lowpass_mm"], groups=g["isl"])
    tilt = np.degrees(np.arccos(np.clip(lp[..., 2], -1, 1)))
    tot_seen = max(seen[g["cov"]].sum(), 1e-12)
    rows = []
    for k in np.nonzero(flat)[0]:
        mk = g["cov"] & (g["isl"] == k)
        if mk.sum() < 16:
            continue
        w = g["area"][mk]
        mt = float((tilt[mk] * w).sum() / w.sum())
        if mt <= T["lf_tilt_deg_max"]:
            continue
        ys, xs = np.nonzero(mk)
        tris = np.nonzero(isl_t == k)[0]
        part = a.parts[int(np.bincount(a.pid[tris]).argmax())]
        area = float(w.sum() * 1e4)
        sshare = float(seen[mk].sum() / tot_seen)
        rows.append({"island": int(k), "part": part, "area_cm2": rnd(area, 2), "seen_share": rnd(sshare, 4),
                     "lf_tilt_mean_deg": rnd(mt, 1), "lf_tilt_p90_deg": rnd(wquant(tilt[mk], w, [0.9])[0], 1),
                     "uv_box": [rnd(xs.min() / res, 4), rnd(ys.min() / res, 4), rnd((xs.max() + 1) / res, 4), rnd((ys.max() + 1) / res, 4)],
                     "fails": bool(area >= T["island_area_cm2"] or sshare >= T["island_seen_share"])})
    rows.sort(key=lambda r: -r["lf_tilt_mean_deg"] * r["area_cm2"])
    broken = out.get(a.measure)
    fails = [r for r in rows if r["fails"]]
    return {"area": out, "max": T["broken_area_max"], "flat_islands": int(flat.sum()), "islands": int(nI),
            "flagged_islands": rows[:12], "flagged_count": len(rows), "failing_islands": len(fails),
            "rule": "flat low (face normals within %.1f deg): low-passed (%.1f mm) bake tilt <= %.1f deg" % (
                T["flat_deg"], T["lowpass_mm"], T["lf_tilt_deg_max"]),
            "pass": bool(broken is not None and broken <= T["broken_area_max"] and not fails)}, tilt


def texture_memory(a, th):
    """The weapon's maps at the ASTC blocks ArtImportRules.cs ships (astc.shipped_blocks), full mip
    chains; the plan's blocks reported next to them."""
    rows, total, planned_total = {}, 0, 0
    for s_, p in a.png.items():
        w, h = Image.open(p).size
        block, planned = a.blocks[s_], astc.MAP_RULES[s_][2]
        b, bp = astc.memory_bytes(w, h, block), astc.memory_bytes(w, h, planned)
        rows[s_] = {"size": [w, h], "block": block, "mib": rnd(b / 2 ** 20, 2), "block_planned": planned,
                    "mib_planned": rnd(bp / 2 ** 20, 2)}
        total += b
        planned_total += bp
    mib = total / 2 ** 20
    return {"maps": rows, "total_mib": rnd(mib, 2), "total_mib_planned": rnd(planned_total / 2 ** 20, 2),
            "blocks_from": astc.IMPORT_RULES, "pass": bool(mib <= th["texture_memory_mib_max"])}


# ----------------------------------------------------------------------------- in-room hip shot


def blender_count(py):
    """Blender (Python module) processes running anywhere: argv[0] ends like the given interpreter. This
    process and its parents don't count: the gate itself may run on that interpreter (v2/*/make.py starts
    it that way), and it would wait for itself for ever."""
    tail = "/".join(os.path.abspath(py).split("/")[-3:])
    own, pid = set(), os.getpid()
    while pid > 1:
        own.add(str(pid))
        with open("/proc/%d/stat" % pid) as f:
            pid = int(f.read().rsplit(")", 1)[1].split()[1])
    n = 0
    for pid in os.listdir("/proc"):
        if not pid.isdigit() or pid in own:
            continue
        try:
            with open("/proc/%s/cmdline" % pid, "rb") as f:
                argv0 = f.read().split(b"\0")[0].decode(errors="replace")
        except OSError:
            continue
        if argv0.endswith(tail):
            n += 1
    return n


def run_blender(py, args, log_path, max_procs=None):
    """Run a Blender python script once fewer than max_procs (default $ROOMFIRE_BLENDER_MAX or 2) Blender
    processes run anywhere; the check and the start hold the lock file $ROOMFIRE_BLENDER_LOCK (shared
    with other tools that use it) so two waiters do not start together."""
    import fcntl
    max_procs = max_procs or int(os.environ.get("ROOMFIRE_BLENDER_MAX", "2"))
    lock = os.environ.get("ROOMFIRE_BLENDER_LOCK") or os.path.join(astc.default_cache(), "blender.lock")
    os.makedirs(os.path.dirname(lock), exist_ok=True)
    with open(lock, "a") as lk:
        while True:
            fcntl.flock(lk, fcntl.LOCK_EX)
            if blender_count(py) < max_procs:
                with open(log_path, "w") as lf:
                    proc = subprocess.Popen([py, "-I"] + args, stdout=lf, stderr=subprocess.STDOUT)
                time.sleep(3)
                fcntl.flock(lk, fcntl.LOCK_UN)
                return proc.wait()
            fcntl.flock(lk, fcntl.LOCK_UN)
            time.sleep(10)


def astc_root(repo, asset_root, name, work, cache, normal_block=None):
    """A folder laid out as the repository's Art folder whose maps (weapon and hands) went through ASTC
    at the shipped blocks (normals at normal_block when given), for fp_preview (which reads
    <root>/Assets/Roomfire/Art/...; hands from <root> first)."""
    normal_block = normal_block or astc.shipped_blocks(repo)["_Normal"]
    root = os.path.join(work, "astc_%s" % normal_block)
    for sub, prefix in (("Weapons/" + name, name), ("Hands", None)):
        src = os.path.join(asset_root if sub.startswith("Weapons") else repo, "Assets", "Roomfire", "Art", sub)
        astc.decode_dir(src, os.path.join(root, "Assets", "Roomfire", "Art", sub), normal_block=normal_block,
                        cache=cache, prefix=prefix)
    return root


def cc0_cache():
    return os.environ.get("ROOMFIRE_CC0") or os.path.join(os.environ.get("TMPDIR", "/tmp"), "roomfire-cc0")


def room_backdrop(th, work, cc0=None):
    """The in-room backdrop: quality_gate_v2.json "room", a view of a pinned CC0 interior HDRI made by
    tools/art/texture/room_plate.py into <work>. Raises when the HDRI is missing from the CC0 cache
    (tools/art/texture/fetch_cc0.py fetches it) or its sha256 is not the pinned one."""
    R = th["room"]
    hdr = os.path.join(cc0 or cc0_cache(), "hdris", R["hdri"], R["file"])
    key = hashlib.sha256(json.dumps([R["sha256"], R["yaw"], R["pitch"], R["hfov"], R["size"], R["mean_luma"]]).encode()).hexdigest()[:12]
    out = os.path.join(work, "room_%s_%s.png" % (R["hdri"], key))
    stamp = out + ".sha256"
    if os.path.isfile(out) and os.path.isfile(stamp) and open(stamp).read() == R["sha256"] \
            and os.path.isfile(hdr) and room_plate.sha256(hdr) == R["sha256"]:
        return out
    info = room_plate.plate(hdr, out, R["yaw"], R["pitch"], R["hfov"], tuple(R["size"]), R["mean_luma"], R["sha256"])
    with open(stamp, "w") as f:
        f.write(info["sha256_hdr"])
    log("room backdrop %s (%s, exposure %.4f)" % (out, R["hdri"], info["exposure"]))
    return out


def fp_frame(repo, root, name, out_jpg, args, py, room):
    """fp_preview.py frame on the ASTC root at the review size, iOS estimate, the room backdrop; returns stats."""
    stats = out_jpg[:-4] + ".json"
    cmd = [os.path.join(repo, "tools", "art", "blender", "fp_preview.py"), root, name, out_jpg,
           "--size", "%dx%d" % fp_camera.REVIEW_SIZE, "--backdrop", room, "--estimate", "ios",
           "--stats", stats, "--mask", out_jpg[:-4] + ".mask.png"] + list(args)
    t0 = time.time()
    rc = run_blender(py, cmd, out_jpg[:-4] + ".log")
    log("%s: fp_preview %s rc %d, %.0f s" % (name, " ".join(args), rc, time.time() - t0))
    return json.load(open(stats)) if os.path.isfile(stats) else None


def frame_stats(a, view, stats_path, py, room, work, cache):
    """(stats, jpg) of the in-room <view> frame: the given stats file (its .jpg and .mask.png next to
    it), else rendered here; (None, None) when neither."""
    if stats_path and os.path.isfile(stats_path):
        return json.load(open(stats_path)), stats_path[:-5] + ".jpg"
    if py and room:
        root = astc_root(a.repo, a.asset_root, a.name, work, cache)
        jpg = os.path.join(work, "%s_room_%s.jpg" % (a.name, view))
        return fp_frame(a.repo, root, a.name, jpg, ["--pose", view], py, room), jpg
    return None, None


def frame_lstar(jpg):
    """(L* image, weapon mask, hands mask) of an fp_preview frame and its mask."""
    im = load_png(jpg)[..., :3]
    L = lstar(finish_map.luminance(srgb_to_linear(im)))
    m = np.asarray(Image.open(jpg[:-4] + ".mask.png").convert("RGB"))
    return L, m[..., 0] > 127, m[..., 1] > 127


def in_room(a, g, screen, th, s, jpg):
    """In-room readability (DECISIONS: in-room readability replaces the absolute p90 bar) on the hip
    frame: (1) highlights: weapon L* p99 - p50 at least span_min, the edges and speculars that give a
    dark finish its form; (2) finishes apart on screen: every judged finishes.json pair present on
    the weapon with min_px screen pixels each differs by dL50_min in median L* or dL90_min in p90 L*
    (gloss shows in the highlights), measured by projecting the texels' finishes into the frame. The
    absolute p90 L* is reported against p90_Lstar_target (a lighting outcome, DECISIONS 152), not gated."""
    T = th["in_room_hip"]
    if not s or "weapon" not in s or not jpg or not os.path.isfile(jpg):
        return {"pass": False, "note": "not measured: pass --fp-stats hip=<stats.json> or --blender"}
    L, wm, hm = frame_lstar(jpg)
    q = np.percentile(L[wm], [10, 50, 90, 99]) if wm.any() else [float("nan")] * 4
    span = q[3] - q[1]
    out = {"weapon_L_p10_p50_p90_p99": [rnd(v, 1) for v in q], "highlight_span": rnd(span, 1),
           "span_min": T["span_min"], "hands_L_p50": rnd(np.percentile(L[hm], 50), 1) if hm.any() else None,
           "weapon_cover_pct": (s.get("weapon") or {}).get("cover_pct"), "feed_ring_L": s.get("feed_ring_L"),
           "p90_Lstar_target": T["p90_Lstar_target"], "source": jpg}
    xy = screen.get("hip")
    fins = {}
    if xy is not None:
        ok = np.isfinite(xy[..., 0]) & g["cov"]
        px = np.clip(xy[..., 0][ok].astype(np.int64), 0, L.shape[1] - 1)
        py_ = np.clip(xy[..., 1][ok].astype(np.int64), 0, L.shape[0] - 1)
        fid = g["fid"][ok]
        for k in np.unique(fid[fid >= 0]):
            sel = (fid == k) & wm[py_, px]
            pix = np.unique(py_[sel] * L.shape[1] + px[sel])
            if len(pix) < T["min_px"]:
                continue
            v = L.ravel()[pix]
            fins[a.fins[k]] = {"px": int(len(pix)), "L_p50": rnd(np.percentile(v, 50), 2), "L_p90": rnd(np.percentile(v, 90), 2)}
    out["finishes"] = fins
    pairs = []
    for p in a.table.get("pairs", []):
        A, B = fins.get(p["a"]), fins.get(p["b"])
        if not A or not B:
            continue
        d50, d90 = abs(A["L_p50"] - B["L_p50"]), abs(A["L_p90"] - B["L_p90"])
        judged = finish_map.judged(p)
        pairs.append({"a": p["a"], "b": p["b"], "dL50": rnd(d50, 2), "dL90": rnd(d90, 2), "judged": judged,
                      "pass": (bool(d50 >= T["dL50_min"] or d90 >= T["dL90_min"]) if judged else None)})
    out["pairs"] = pairs
    out["pass"] = bool(span >= T["span_min"] and all(p["pass"] is not False for p in pairs))
    return out


def sight_zone(g, screen, aim_w, th):
    """The sight picture: texels the aim view shows within aim_clean.radius_frac x screen height of
    the screen centre (None without an aim pose). The composer keeps wear out of it (seen_texture)."""
    xy = screen.get("aim")
    if xy is None:
        return None
    W, H = fp_camera.REVIEW_SIZE
    r = np.hypot(xy[..., 0] - W / 2.0, xy[..., 1] - H / 2.0)
    return g["cov"] & np.isfinite(r) & (r <= th["aim_clean"]["radius_frac"] * H) & (aim_w > 0)


def seen_texture(repo, asset_root, name, th, size, out_png, fp_stats=None):
    """The gate's own seen weights as a texture for the composer (compose.py --seen), on the asset's UV
    layout at size x size, rows top down (v = 1 at the top, as bake_masks.py writes): R the hip view's
    and G the aim view's screen pixels per texel (square root, 1.0 at the 99.5th percentile of the
    covered texels), B 255 in the sight picture (sight_zone, the zone aim_clean judges), A coverage.
    Needs the FBX and the rig only, not the maps; fp_stats' hand masks make the gloves occluders."""
    a = load_asset(repo, asset_root, name, None, th, False, None, maps=False)
    g = texel_grid(a, size)
    screen = {}
    vw = view_weights(a, g, {}, hands=hand_masks(fp_stats), screen=screen)
    out = np.zeros((size, size, 4), np.uint8)
    info = {"name": name, "size": size, "views": sorted(vw), "fbx": os.path.relpath(a.fbx, asset_root)}
    for ch, view in ((0, "hip"), (1, "aim")):
        if view not in vw:
            continue
        w = np.sqrt(vw[view])
        top = float(np.percentile(w[g["cov"]], 99.5)) or 1.0
        out[..., ch] = np.clip(np.rint(255 * w / top), 0, 255).astype(np.uint8)
        info[view + "_px"] = rnd(vw[view].sum(), 0)
    zone = sight_zone(g, screen, vw.get("aim", np.zeros(g["cov"].shape)), th)
    if zone is not None:
        out[..., 2] = np.where(zone, 255, 0)
        info["sight_texels"] = int(zone.sum())
        info["sight_parts"] = {a.parts[i]: int((zone & (g["pid"] == i)).sum()) for i in np.unique(g["pid"][zone])}
    out[..., 3] = np.where(g["cov"], 255, 0)
    os.makedirs(os.path.dirname(os.path.abspath(out_png)), exist_ok=True)
    Image.fromarray(out, "RGBA").save(out_png)
    with open(out_png[:-4] + ".json", "w") as f:
        json.dump(info, f, indent=1)
    log("%s: seen texture %d^2 -> %s (sight picture %s texels: %s)" % (
        name, size, out_png, info.get("sight_texels"), info.get("sight_parts")))
    return info


def aim_clean(a, g, lin, metal, screen, aim_w, th):
    """The sight picture: texels the aim view shows within radius_frac x screen height of the screen
    centre (rear-sight ears and aperture, charging handle, the rail's rear, the front post) carry no
    wear: their base L* stays within dL_max (aim-weighted mean |L* - the part's median L*|) and no
    texel of a dielectric finish there is metal (chips, cut scratches)."""
    T = th["aim_clean"]
    zone = sight_zone(g, screen, aim_w, th)
    if zone is None:
        return {"pass": None, "note": "no aim pose in the rig"}, None
    if not zone.any():
        return {"pass": None, "note": "nothing of the weapon near the screen centre in the aim view"}, zone
    Lb = lstar(finish_map.luminance(lin))
    dev = np.zeros(Lb.shape)
    for i in np.unique(g["pid"][zone]):
        m = g["cov"] & (g["pid"] == i)
        dev[m] = np.abs(Lb[m] - np.median(Lb[m]))
    w = aim_w[zone]
    mean_dev = float((dev[zone] * w).sum() / w.sum())
    F = a.table["finishes"]
    diel = np.isin(g["fid"], [k for k, f in enumerate(a.fins) if F[f]["metallic"] == 0])
    metal_share = float((w * ((metal[zone] > 0.5) & diel[zone])).sum() / w.sum())
    by_part = {}
    for i in np.unique(g["pid"][zone]):
        m = zone & (g["pid"] == i)
        ww = aim_w[m]
        by_part[a.parts[i]] = {"aim_px": rnd(ww.sum(), 0), "mean_abs_dL": rnd((dev[m] * ww).sum() / ww.sum(), 2),
                               "metal_share": rnd((ww * ((metal[m] > 0.5) & diel[m])).sum() / ww.sum(), 4)}
    return {"aim_px": rnd(w.sum(), 0), "mean_abs_dL": rnd(mean_dev, 2), "dL_max": T["dL_max"],
            "metal_share": rnd(metal_share, 4), "metal_share_max": T["metal_share_max"], "radius_frac": T["radius_frac"],
            "by_part": by_part, "pass": bool(mean_dev <= T["dL_max"] and metal_share <= T["metal_share_max"])}, zone


def rig_parts(a, th):
    """Every moving part of the reference pack's parts.json (moves true, animated in game) is a rig part
    with a node, its pivot within pivot_mm of the pack's, its axis within axis_deg and its travel within
    travel_rel (the build places what the pack measured)."""
    ref = a.wcfg.get("reference")
    path = os.path.join(a.repo, ref["dir"], "parts.json") if ref else None
    if not path or not os.path.isfile(path):
        return None
    T = th["rig_parts"]
    fr = ref["frame"]
    rig = {p["name"]: p for p in (a.rig or {}).get("parts", [])}

    def to_pack(v, point=True):
        src = {"x": v[0] * 1000.0, "y": v[1] * 1000.0, "z": v[2] * 1000.0}
        return np.array([src[fr[ax][0]] * fr[ax][1] + (fr[ax][2] if point else 0.0) for ax in ("right", "forward", "up")])
    rows, fails, loose = {}, [], []
    for q in json.load(open(path))["parts"]:
        mo = q.get("motion")
        if not q.get("moves") or not mo:
            continue
        if not isinstance(mo, dict) or "pivot" not in mo or "axis" not in mo:
            loose.append(q["id"])                  # described in words, no numbers to check against
            continue
        if "not animated" in mo.get("source", ""):
            continue
        if str(mo.get("confidence", "")).startswith("estimate"):
            loose.append(q["id"])                  # the pack's own number is an estimate: nothing measured to check
            continue
        r = rig.get(mo.get("rig_part", q["id"]))      # rig_part: the rig's name when the pack's id differs
        e = {"kind": mo["kind"]}
        if not r or "pivot" not in r:
            e["problem"] = "no moving rig part named %s" % q["id"]
        else:
            k = 1000.0 if r.get("units") == "metres" else 1.0
            dp = float(np.linalg.norm(to_pack(r["pivot"]) - np.array(mo["pivot"], float)))
            ax = to_pack(r["axis"], point=False)
            cosang = abs(float(ax @ np.array(mo["axis"], float))) / (np.linalg.norm(ax) * np.linalg.norm(mo["axis"]) + 1e-12)
            da = math.degrees(math.acos(min(1.0, cosang)))
            want = mo.get("travel_mm", mo.get("travel_deg"))
            got = r["travel"] * k if r.get("units") == "metres" else r["travel"]
            e.update({"node": r.get("node"), "pivot_error_mm": rnd(dp, 1), "axis_error_deg": rnd(da, 1),
                      "travel": [rnd(got, 1), want], "kind_rig": r.get("move")})
            probs = []
            if dp > T["pivot_mm"]:
                probs.append("pivot %.1f mm off" % dp)
            if da > T["axis_deg"]:
                probs.append("axis %.1f deg off" % da)
            if want and abs(got - want) > T["travel_rel"] * want:
                probs.append("travel %.1f, pack %.1f" % (got, want))
            if (r.get("move") == "rotate") != (mo["kind"] == "rotate"):
                probs.append("moves by %s, pack %s" % (r.get("move"), mo["kind"]))
            if probs:
                e["problem"] = "; ".join(probs)
        if "problem" in e:
            fails.append(q["id"])
        rows[q["id"]] = e
    if not rows:
        return {"parts": {}, "unmeasured": loose, "pass": None,
                "note": "the pack's motions carry no numeric pivot and axis: not checked"}
    return {"parts": rows, "failing": fails, "unmeasured": loose, "pass": not fails}


# ============================================================================= driver


def gate(repo, name, th, out, work, use_astc=True, cache=None, fp_stats=None, py=None, room=None,
         masks_dir=None, asset_root=None):
    """fp_stats: {"hip": stats.json, "aim": stats.json} of in-room frames already rendered (their .jpg
    and .mask.png next to them); room: the backdrop (room_backdrop()); py: Blender's python, to render
    the frames that were not handed in."""
    t0 = time.time()
    asset_root = asset_root or repo
    fp_stats = fp_stats or {}
    os.makedirs(work, exist_ok=True)
    a = load_asset(repo, asset_root, name, work, th, use_astc, cache)
    a.repo, a.asset_root = repo, asset_root
    rep = {"name": name, "gate": "quality_gate_v2", "measured_on": a.measure, "astc_blocks": a.blocks,
           "astcenc": astc.ASTCENC_VERSION if use_astc else None, "thresholds": os.path.basename(th["_path"]),
           "room": {k: th["room"][k] for k in ("hdri", "sha256", "yaw", "pitch", "hfov")}}
    rep["triangles"] = mesh_metrics(a, th)
    rep["silhouette"] = silhouettes(a, th, work)
    rep["rig_parts"] = rig_parts(a, th)
    # in-room frames first: their hand masks make the gloves occluders in the seen weights
    frames = {}
    for view in ("hip", "aim"):
        if view in (a.rig or {}):
            frames[view] = frame_stats(a, view, fp_stats.get(view), py, room, work, cache)
    hands = {}
    for view, (st, jpg) in frames.items():
        if jpg and os.path.isfile(jpg[:-4] + ".mask.png"):
            hands[view] = np.asarray(Image.open(jpg[:-4] + ".mask.png").convert("RGB"))[..., 1] > 127
    res = min(th["res"], max(Image.open(a.png["_Normal"]).size))
    g = texel_grid(a, res)
    zb = {}
    screen = {}
    vw = view_weights(a, g, zb, hands=hands, screen=screen)
    seen = sum(vw.values()) if vw else g["area"]
    rep["seen"] = {v: rnd(w.sum(), 0) for v, w in vw.items()}
    rep["seen"]["hands_occlude"] = sorted(hands)
    rep["screen_points"] = screen_points(a)
    rep["seen"]["note"] = "screen pixels of the LOD0's visible texels on the 2340 x 1080 review screen; the gloves " \
                          "hide what they cover in the views listed in hands_occlude (fp_preview's hand mask)"
    rep["hf_normal"], hp = hf_normal(a, g, seen, th)
    lin, metal, rough = map_arrays(a, g)
    fin = finishes(a, g, lin, metal, rough, th)
    rep["contrast"] = contrast(a, fin["finishes"], th)
    contact, csrc = contact_mask(a, g, th, masks_dir)
    rep["wear"], worn = wear(a, g, lin, metal, rough, contact, th)
    rep["wear"]["contact_source"] = csrc
    for e in list(fin["parts"].values()) + list(fin["finishes"].values()):
        e.pop("_rgb", None)
    rep["finish"] = fin
    rep["aim_clean"], aim_zone = aim_clean(a, g, lin, metal, screen, vw.get("aim", np.zeros(g["cov"].shape)), th)
    lres = min(th["lumpiness"]["res"], res)
    gl = texel_grid(a, lres) if lres != res else g
    vwl = view_weights(a, gl, zb, hands=hands) if lres != res else vw
    seen_l = sum(vwl.values()) if vwl else gl["area"]
    rep["lumpiness"], lump = lumpiness(a, gl, seen_l, th)
    rep["bake_error"], lf_tilt = bake_error(a, g, seen, th)
    rep["texture_memory"] = texture_memory(a, th)
    st, jpg = frames.get("hip", (None, None))
    rep["in_room_hip"] = in_room(a, g, screen, th, st, jpg)
    if frames.get("aim", (None, None))[1]:
        rep["in_room_aim"] = {"source": frames["aim"][1]}
    checks = ["triangles", "silhouette", "rig_parts", "hf_normal", "finish", "contrast", "wear", "aim_clean", "lumpiness",
              "bake_error", "texture_memory", "in_room_hip"]
    rep["checks"] = {k: (rep[k]["pass"] if isinstance(rep.get(k), dict) and rep[k].get("pass") is not None else None)
                     for k in checks}
    rep["pass"] = all(v is True for v in rep["checks"].values() if v is not None) and rep["checks"]["silhouette"] is not None
    rep["warnings"] = warnings(rep)
    rep["seconds"] = round(time.time() - t0, 1)
    # texel maps for the board (seen weights, high-pass tilt, contact and wear, aim zone, bake tilt)
    np.savez_compressed(os.path.join(work, "%s_texel_maps.npz" % name), seen=seen.astype(np.float32),
                        hp=hp.astype(np.float32), contact=contact, worn=worn, cov=g["cov"], lump=lump.astype(np.float32),
                        aim_zone=aim_zone if aim_zone is not None else np.zeros(g["cov"].shape, bool),
                        lf_tilt=lf_tilt.astype(np.float32), isl=g["isl"].astype(np.int32))
    os.makedirs(out, exist_ok=True)
    with open(os.path.join(out, "%s_gate_v2.json" % name), "w") as f:
        json.dump(rep, f, indent=1)
    log("%s: %s %s (%.0f s)" % (name, "PASS" if rep["pass"] else "FAIL",
                                 " ".join("%s=%s" % (k, {True: "ok", False: "FAIL", None: "-"}[v]) for k, v in rep["checks"].items()),
                                 rep["seconds"]))
    return rep


def warnings(rep):
    """What does not fail the gate but a reviewer should see: views judged on constructed masks below
    their bar, micro-normal above the finish's range (noise or a lumpy bake passing the minimum), parts
    and finishes too small to gate that are off their finish."""
    out = []
    for v, e in (rep.get("silhouette") or {}).get("views", {}).items():
        if e.get("weight") != "hard" and not e.get("pass"):
            out.append("%s silhouette IoU %.3f < %.2f (constructed mask)" % (v, e["iou"], e["min"]))
    for fin, e in rep["hf_normal"].get("finishes", {}).items():
        if e.get("pass") and e["hp_tilt_p50_seen"] > e["target"][1]:
            out.append("%s high-pass tilt %.2f deg over its %s range (fails over %.2f)" % (
                fin, e["hp_tilt_p50_seen"], e["target"], e["max"]))
    for kind in ("parts", "finishes"):
        for k, e in rep["finish"][kind].items():
            if "ok" in e and not e["ok"] and not e.get("hard"):
                out.append("%s %s off its finish (%.1f cm2, not gated)" % (kind[:-1], k, e["area_cm2"]))
    return out


def load_thresholds(path):
    th = json.load(open(path))
    th["_path"] = path
    return th


def default_work():
    """Heavy files (ASTC decodes, overlays, renders) live outside the repository by default."""
    base = os.environ.get("ROOMFIRE_TOOLS_CACHE") or os.path.join(os.path.expanduser("~"), ".cache", "roomfire", "tools")
    return os.path.join(base, "gate_v2_work")


def main(argv):
    th_default = os.path.join(HERE, "quality_gate_v2.json")
    names_known = sorted(load_thresholds(th_default)["weapons"])
    ap = argparse.ArgumentParser(description="Weapon quality gate v2 (see the module docstring).")
    ap.add_argument("repo")
    ap.add_argument("names", nargs="+", choices=names_known + ["all"], metavar="Name",
                    help="weapons with an entry in the thresholds (%s), or all" % ", ".join(names_known))
    ap.add_argument("--asset-root", default=None, help="folder holding Assets/Roomfire/Art/Weapons/<Name>/ (default: repo)")
    ap.add_argument("--out", default=None, help="reports (default <repo>/docs/art/quality_gate_v2)")
    ap.add_argument("--work", default=None, help="heavy files (default $ROOMFIRE_TOOLS_CACHE/gate_v2_work, outside the repo)")
    ap.add_argument("--thresholds", default=th_default)
    ap.add_argument("--tools-cache", default=None, help="astcenc cache (default $ROOMFIRE_TOOLS_CACHE)")
    ap.add_argument("--cc0", default=None, help="CC0 cache with the room HDRI (default $ROOMFIRE_CC0)")
    ap.add_argument("--no-astc", action="store_true", help="measure the PNGs (no encoder)")
    ap.add_argument("--fp-stats", action="append", default=[], metavar="Name:view=stats.json",
                    help="an in-room frame already rendered on the pinned room (view hip or aim); repeatable")
    ap.add_argument("--blender", default=None, help="Blender's python, to render the in-room frames")
    ap.add_argument("--contact-masks", default=None, help="bake_masks.py output (<dir>/<Name>/contact.png)")
    ap.add_argument("--write-seen", default=None, metavar="DIR",
                    help="write <DIR>/<Name>_seen.png (seen_texture, for compose.py --seen) and stop; no maps needed")
    ap.add_argument("--seen-size", type=int, default=4096, help="size of the --write-seen texture (the masks' size)")
    a = ap.parse_args(argv)
    repo = os.path.abspath(a.repo)
    th = load_thresholds(a.thresholds)
    names = sorted(th["weapons"]) if a.names == ["all"] else a.names
    out = os.path.abspath(a.out or os.path.join(repo, "docs", "art", "quality_gate_v2"))
    work = os.path.abspath(a.work or default_work())
    os.makedirs(work, exist_ok=True)
    fp = {}
    for spec in a.fp_stats:
        key, path = spec.split("=", 1)
        n, view = key.split(":", 1) if ":" in key else (key, "hip")
        if view not in ("hip", "aim"):
            ap.error("--fp-stats view must be hip or aim: %s" % spec)
        fp.setdefault(n, {})[view] = os.path.abspath(path)
    if a.write_seen:
        for n in names:
            seen_texture(repo, os.path.abspath(a.asset_root or repo), n, th, a.seen_size,
                         out_png=os.path.join(os.path.abspath(a.write_seen), "%s_seen.png" % n), fp_stats=fp.get(n))
        return 0
    room = room_backdrop(th, work, a.cc0) if a.blender else None
    reps = [gate(repo, n, th, out, work, use_astc=not a.no_astc, cache=a.tools_cache, fp_stats=fp.get(n),
                 py=a.blender, room=room, masks_dir=a.contact_masks,
                 asset_root=os.path.abspath(a.asset_root or repo)) for n in names]
    summary = {}
    for f in sorted(os.listdir(out)):
        if f.endswith("_gate_v2.json"):
            r = json.load(open(os.path.join(out, f)))
            summary[r["name"]] = {"pass": r["pass"], "checks": r["checks"]}
    with open(os.path.join(out, "gate_v2_summary.json"), "w") as f:
        json.dump(summary, f, indent=1)
    return 0 if all(r["pass"] for r in reps) else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

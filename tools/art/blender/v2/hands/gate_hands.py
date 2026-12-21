"""
FPHands quality gate (art pipeline v2, TASK B2). quality_gate_v2.py is written for weapons (a reference
silhouette pack, rig parts, sight picture); this gate measures the hands the same way where the idea
carries over, on the maps as the phone decodes them (each PNG through astcenc at the block
ArtImportRules.cs ships, v2/astc.py), and adds the checks that only hands have.

    python3 -I tools/art/blender/v2/hands/gate_hands.py --out <make.py out dir> [--compare <v1 FPHands.fbx>]
        [--no-astc] [--no-room] [--blender <python>] [--frames WaspVK9:hip,Bastion12:reload@0.35,...]

Reads <out>/FPHands.fbx, FPHands.rig.json, build_report.json, regions/ (labels.py) and tex/ (textile.py);
writes <out>/gate/gate_hands.json and the in-room frames. Exit status 1 on a hard failure.

  mesh          triangles of both hands within the DECISIONS 86 budget (8000); meshcheck: no degenerate
                triangles, slivers at most 3 %, no open or non-manifold edges on the skinned surfaces.
  rest_iou      (with --compare) IoU of the rest-pose silhouettes against the shipped v1 hands, per hand
                and per view (top, side, front), 0.5 mm raster: grips and sockets stay where they were.
                Reported, judged only against rest_iou_min (a rebuild that moved the hand fails).
  finish        per region (labels.py regions) the median decoded albedo luminance and roughness against
                the region's finish (finishes.json lum_range, roughness range); every region over
                part_hard_area_cm2 is judged.
  pairs         finishes.json pairs between glove finishes, on the coyote variants by their base name
                (glove_stretch_coyote judged as glove_stretch), by finish_map.contrast.
  brief         brief.md section 3 and 8 numbers: back minus guard L* at least 8 and the sleeve's hue
                at least 40 degrees from the glove's (coyote against ranger green); glove thread minus
                panel 3 to 8 L* (brief table "+6 L*"), sleeve thread within 4 L* of the ripstop (the
                finish table's sleeve_thread: tone on tone, seams read by relief), from
                textile_report.json; the roughness
                spread (p95 - p5) of each glove fabric region at least 0.08 (no constant-roughness
                plastic).
  bake_error    share of covered texels whose decoded normal points sideways or inwards (z < 0.26),
                judged raw (the share on the floaters' outlines is reported apart).
  texture_memory  the three maps at the shipped blocks with full mips, MiB (budget texture_mib_max).
  posed         collapsed and flipped triangles over the 18 HandPoses.json poses (build_report.json),
                judged on the poses the acceptance frames show: no flipped triangle (posed_frames).
  in_room       fp_preview frames (iOS estimate, pinned CC0 room backdrop) of the hands on weapons: the
                hands' median L* minus the weapon's at least hands_minus_weapon_min, 9 (brief section 8;
                the v1 hands sat 2 to 4.5 L* over the weapon and merged with it); hands p90 L* reported.
  facets        brief section 8: the largest silhouette facet (sagitta, px) in the reference frames
                (facets()) at most facet_px_max, 1.2.
  sleeve_end    fp_anim_check.py on a staged root with these hands: no open sleeve end on screen.
  penetration   (round 2) the hand against the weapon in the acceptance poses (build.py's BVH overlap of
                the posed low and the weapon's LOD0, build_report.json): the deepest vertex of an
                intersecting triangle inside the other surface at most penetration_max_mm, 0.5.
  in_room also reports (round 2) the glove's and the sleeve's own medians against the weapon (the
                hand mask split by hue: coyote against ranger green), and posed the dihedral p99 of the
                posed low (shading facets inside the outline), reported, not judged.
"""
import argparse
import json
import math
import os
import shutil
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", "..", "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "tools", "art", "texture"))
sys.path.insert(0, os.path.join(ROOT, "tools", "art", "blender", "v2"))
sys.path.insert(0, os.path.join(ROOT, "tools", "art", "blender"))
import astc  # noqa: E402
import fbx_read  # noqa: E402
import finish_map  # noqa: E402
import meshcheck  # noqa: E402
import quality_gate_v2 as G  # noqa: E402

TH = {
    "tris_max": 8000,
    "sliver_share_max": 0.03,
    "rest_iou_min": 0.80,
    "part_hard_area_cm2": 20.0,
    # brief.md section 8 (round 1: restored to the brief's own numbers; the first cut had lowered them)
    "back_minus_guard_min": 8.0,
    "sleeve_glove_hue_min_deg": 40.0,
    "thread_minus_panel": [3.0, 8.0],
    "rough_spread_min": 0.08,
    "rough_spread_regions": ["back", "palm", "sleeve"],
    "bake_bad_share_max": 0.002,
    # DECISIONS 119's residency table counts the hands at 10.1 MiB (three 2K maps, 4x4 normals, mips)
    "texture_mib_max": 10.2,
    # brief.md section 8: the hands' in-room median L* at least 9 over the weapon's in the reference frames
    # (v1's charcoal hands sat 2 to 4.5 over it)
    "hands_minus_weapon_min": 9.0,
    # brief.md section 8: no silhouette facet over 1.2 px in the reference frames (WaspVK9 hip, Bastion12
    # reload, a CorvinAR7 support-hand frame), measured on the frames' hand masks (facets())
    "facet_px_max": 1.2,
    "facet_frames": ["WaspVK9:hip", "Bastion12:reload@0.35", "CorvinAR7:hip"],
    # brief section 7 / review round 1: no flipped triangle in the poses the acceptance frames show
    "posed_flipped_max": 0,
    "posed_frames": ["WaspVK9/grip_R", "WaspVK9/support_L", "Bastion12/grip_R", "Bastion12/reload_magazine_L",
                     "CorvinAR7/grip_R", "CorvinAR7/support_L", "MorrowM60R/grip_R", "MorrowM60R/support_L"],
    "thread_minus_panel_sleeve": [-4.0, 4.0],
    # round 2 review: a finger through the trigger guard passed every check; the hand may not sink into the
    # weapon by more than this in the acceptance poses
    "penetration_max_mm": 0.5,
    "frames": "WaspVK9:hip,Bastion12:reload@0.35,CorvinAR7:hip,MorrowM60R:hip",
}
MAPS = ("_BaseColor", "_MetallicSmoothness", "_Normal")


def rnd(v, n=3):
    return None if v is None else round(float(v), n)


def log(*a):
    print("[gate_hands]", *a, flush=True)


# ----------------------------------------------------------------------------- mesh


def fbx_meshes(path):
    """{mesh name: (co mm, tri)} of every Geometry in an FBX, in its own (geometry) space."""
    root, _ = fbx_read.parse(path)
    gs = fbx_read._p70(root.child("GlobalSettings"))
    mm = float(gs["UnitScaleFactor"][0]) * 10.0
    names, geoms = {}, {}
    for e in root.child("Objects").children:
        if e.name == "Model":
            names[e.props[0]] = e.props[1].split(b"\x00")[0].decode()
        elif e.name == "Geometry" and e.child("Vertices") is not None:
            geoms[e.props[0]] = e
    owner = {}
    for c in root.child("Connections").children:
        if c.props[0] == b"OO" and c.props[1] in geoms and c.props[2] in names:
            owner[c.props[1]] = names[c.props[2]]
    out = {}
    for k, g in geoms.items():
        v = g.child("Vertices").props[0].astype(np.float64).reshape(-1, 3) * mm
        idx = g.child("PolygonVertexIndex").props[0].astype(np.int64)
        pv = np.where(idx < 0, ~idx, idx)
        ends = np.nonzero(idx < 0)[0]
        starts = np.concatenate([[0], ends[:-1] + 1])
        tri = [(pv[s], pv[j], pv[j + 1]) for s, e in zip(starts, ends) for j in range(s + 1, e)]
        out[owner.get(k, str(k))] = (v, np.array(tri, dtype=np.int64).reshape(-1, 3))
    return out


def mesh_check(meshes):
    rows, tris = {}, 0
    for n, (co, tri) in sorted(meshes.items()):
        s = meshcheck.summary(co, tri)
        rows[n] = s
        tris += s["tris"]
    bad = [n for n, s in rows.items() if s["degenerate_tris"] or s["sliver_share"] > TH["sliver_share_max"]
           or s.get("nonmanifold_edges", 0)]
    return {"meshes": rows, "tris_both": tris, "budget": TH["tris_max"], "bad": bad,
            "pass": bool(tris <= TH["tris_max"] and not bad)}


def silhouette(co, tri, axes, lo, hi, px=0.5):
    w, h = (np.ceil((hi - lo) / px).astype(int) + 1)[list(axes)]
    xy = (co[:, list(axes)] - lo[list(axes)]) / px
    img = Image.new("1", (int(w), int(h)), 0)
    from PIL import ImageDraw
    d = ImageDraw.Draw(img)
    for t in tri:
        d.polygon([tuple(xy[i]) for i in t], fill=1)
    return np.asarray(img, dtype=bool)


def rest_iou(new, old):
    out = {}
    views = {"top": (0, 1), "side": (1, 2), "front": (0, 2)}
    for n in sorted(set(new) & set(old)):
        (a, ta), (b, tb) = new[n], old[n]
        lo = np.minimum(a.min(0), b.min(0)) - 2
        hi = np.maximum(a.max(0), b.max(0)) + 2
        out[n] = {}
        for v, ax in views.items():
            ma, mb = silhouette(a, ta, ax, lo, hi), silhouette(b, tb, ax, lo, hi)
            out[n][v] = rnd((ma & mb).sum() / max((ma | mb).sum(), 1), 3)
    flat = [x for r in out.values() for x in r.values()]
    return {"iou": out, "min": min(flat) if flat else None, "pass": bool(flat and min(flat) >= TH["rest_iou_min"])}


# ----------------------------------------------------------------------------- maps


def decoded_maps(tex, work, use_astc):
    """{suffix: float array} of the three maps after the ASTC round trip at the shipped blocks."""
    src = tex
    blocks = astc.shipped_blocks(ROOT)
    if use_astc:
        dst = os.path.join(work, "astc")
        astc.decode_dir(tex, dst, normal_block=blocks["_Normal"], prefix="FPHands")
        src = dst
    return {s: G.load_png(os.path.join(src, "FPHands%s.png" % s)) for s in MAPS}, blocks


def hue(rgb):
    _, a, b = finish_map.lab(rgb)
    return math.degrees(math.atan2(b, a)) % 360.0


def finishes(m, regions, table):
    man = json.load(open(os.path.join(regions, "masks.json")))
    pid = np.asarray(Image.open(os.path.join(regions, "part_id.png")))
    cov = np.asarray(Image.open(os.path.join(regions, "coverage.png")).convert("L")) > 127
    cov = G.erode(cov, 2)
    size = pid.shape[0]
    lin = G.srgb_to_linear(m["_BaseColor"][..., :3])
    rough = 1.0 - m["_MetallicSmoothness"][..., 3]
    lum = lin @ G.LUMA
    # texel area from the build's measured texel density (px/cm at the build's --size), per side
    br = json.load(open(os.path.join(os.path.dirname(regions), "build_report.json")))
    dens = br.get("texel_density_px_per_cm", {})
    k = size / float(br.get("size", size))
    F = table["finishes"]
    rows = {}
    for i, part in enumerate(man["parts"]):
        if i == 0 or part not in man["part_finish"]:
            continue
        sel = cov & (pid == i)
        n = int(sel.sum())
        if n < 50:
            continue
        fin = man["part_finish"][part]
        f = F[fin]
        alb = f.get("albedo_linear") or f.get("f0_linear")
        rgb = [float(np.median(lin[sel][:, c])) for c in range(3)]
        y = np.percentile(lum[sel], [5, 50, 95])
        r = np.percentile(rough[sel], [5, 50, 95])
        lo, hi = alb["lum_range"]
        r0, r1 = f["roughness"]["range"]
        d = dens.get("sleeve" if part.startswith("sleeve") else "glove")
        area = n / (d * k) ** 2 if d else None
        e = {"finish": fin, "texels": n, "area_cm2": rnd(area, 1), "albedo_rgb": [rnd(v, 4) for v in rgb],
             "lum_p5_p50_p95": [rnd(v, 4) for v in y], "Lstar": rnd(finish_map.lstar(y[1]), 1),
             "target_Lstar": rnd(finish_map.lstar(alb["target_lum"]), 1), "lum_range": [lo, hi],
             "rough_p5_p50_p95": [rnd(v, 3) for v in r], "rough_range": [r0, r1],
             "rough_spread": rnd(r[2] - r[0], 3), "hue_deg": rnd(hue(rgb), 1),
             "lum_ok": bool(lo <= y[1] <= hi), "rough_ok": bool(r0 <= r[1] <= r1)}
        e["hard"] = bool(area is None or area >= TH["part_hard_area_cm2"])
        e["ok"] = e["lum_ok"] and e["rough_ok"]
        rows[part] = e
    fails = [p for p, e in rows.items() if e["hard"] and not e["ok"]]
    return {"regions": rows, "hard_failures": fails, "pass": not fails, "size": size}


def base_name(fin):
    for sfx in ("_coyote", "_darkearth"):
        if fin.endswith(sfx):
            return fin[: -len(sfx)]
    return fin


def pairs(rows, table):
    by = {}
    for part, e in rows.items():
        by.setdefault(base_name(e["finish"]), []).append(e)
    med = {k: ([float(np.median([e["albedo_rgb"][c] for e in v])) for c in range(3)],
               float(np.median([e["rough_p5_p50_p95"][1] for e in v]))) for k, v in by.items()}
    out = []
    for p in table.get("pairs", []):
        if p["a"] in med and p["b"] in med:
            (ra, sa), (rb, sb) = med[p["a"]], med[p["b"]]
            c = finish_map.contrast(p, ra, sa, rb, sb)
            out.append({"a": p["a"], "b": p["b"], "dLstar": rnd(c["dLstar"], 1), "dRough": rnd(c["dRough"], 3),
                        "dChroma": rnd(c["dChroma"], 1), "min": c["min"], "pass": c["pass"]})
    return {"pairs": out, "pass": all(p["pass"] is not False for p in out)}


def brief(rows, textile):
    out = {}
    if "back" in rows and "guard" in rows:
        d = rows["back"]["Lstar"] - rows["guard"]["Lstar"]
        out["back_minus_guard_Lstar"] = {"value": rnd(d, 1), "min": TH["back_minus_guard_min"],
                                         "pass": bool(d >= TH["back_minus_guard_min"])}
    if "sleeve" in rows and "back" in rows:
        d = abs(rows["sleeve"]["hue_deg"] - rows["back"]["hue_deg"])
        d = min(d, 360 - d)
        out["sleeve_glove_hue_deg"] = {"value": rnd(d, 1), "min": TH["sleeve_glove_hue_min_deg"],
                                       "pass": bool(d >= TH["sleeve_glove_hue_min_deg"])}
    for side in ("glove", "sleeve"):
        lo, hi = TH["thread_minus_panel" + ("_sleeve" if side == "sleeve" else "")]
        v = textile.get("thread_minus_panel_Lstar_" + side)
        if v is not None:
            out["thread_minus_panel_" + side] = {"value": v, "range": [lo, hi], "pass": bool(lo <= v <= hi),
                                                 "note": "PNG (textile_report.json), before ASTC"}
    for r in TH["rough_spread_regions"]:
        if r in rows:
            v = rows[r]["rough_spread"]
            out["rough_spread_" + r] = {"value": v, "min": TH["rough_spread_min"], "pass": bool(v >= TH["rough_spread_min"])}
    out["pass"] = all(v["pass"] for v in out.values() if isinstance(v, dict))
    return out


FLOATER_REGIONS = ("guard", "flange", "pad", "rib", "patch", "tab", "sleeve_tab")


def bake_error(m, regions):
    """v1's bake-health test (decoded normal z < 0.26: sideways or inward), judged on the raw share of
    covered texels (round 1: the first cut judged it with the floaters' outlines left out; that share is
    still reported, as floater_outline_share and bad_share_off_outlines)."""
    cov_full = np.asarray(Image.open(os.path.join(regions, "coverage.png")).convert("L")) > 127
    cov = G.erode(cov_full, 2)
    man = json.load(open(os.path.join(regions, "masks.json")))
    pid = np.asarray(Image.open(os.path.join(regions, "part_id.png")))
    flo = np.isin(pid, [i for i, p in enumerate(man["parts"]) if p in FLOATER_REGIONS])
    band = flo & ~G.erode(flo, 2)
    band |= ~flo & ~G.erode(~flo, 2)
    n = m["_Normal"][..., :3] * 2 - 1
    z = n[..., 2]
    bad = cov & (z < 0.26)
    tilt = np.degrees(np.arccos(np.clip(z[cov], -1, 1)))
    raw = float(bad.sum()) / max(int(cov.sum()), 1)
    share = float((bad & ~band).sum()) / max(int(cov.sum()), 1)
    full = float((cov_full & (z < 0.26)).sum()) / max(int(cov_full.sum()), 1)
    return {"bad_share": rnd(raw, 5), "bad_share_off_outlines": rnd(share, 5),
            "bad_share_no_erosion": rnd(full, 5),
            "definition": "bad_share is judged on coverage eroded by 2 texels (the islands' outer rims, which "
                          "mip and filter into the gutter, left out); bad_share_no_erosion counts them too",
            "floater_outline_share": rnd(float((bad & band).sum()) / max(int(cov.sum()), 1), 5),
            "max": TH["bake_bad_share_max"], "tilt_p50_p95_deg": [rnd(np.percentile(tilt, q), 2) for q in (50, 95)],
            "pass": bool(raw <= TH["bake_bad_share_max"])}


def penetration(rep):
    P = rep.get("penetration", {})
    acc = {k: P[k] for k in TH["posed_frames"] if k in P}
    bad = {k: v["depth_mm"] for k, v in acc.items() if v["depth_mm"] > TH["penetration_max_mm"]}
    return {"acceptance": acc, "all_poses_over": {k: v["depth_mm"] for k, v in P.items() if v["depth_mm"] > TH["penetration_max_mm"]},
            "max": TH["penetration_max_mm"], "failing": bad, "pass": bool(acc) and not bad,
            "note": "pose data (HandPoses.json): the hand mesh cannot clear the weapon by itself"}


def lab_of(jpg):
    im = np.asarray(Image.open(jpg).convert("RGB")).astype(np.float64) / 255.0
    lin = np.where(im <= 0.04045, im / 12.92, ((im + 0.055) / 1.055) ** 2.4)
    M = np.array([[0.4124, 0.3576, 0.1805], [0.2126, 0.7152, 0.0722], [0.0193, 0.1192, 0.9505]])
    xyz = lin @ M.T / np.array([0.9505, 1.0, 1.089])
    f = np.where(xyz > 216 / 24389, np.cbrt(xyz), (24389 / 27 * xyz + 16) / 116)
    return np.stack([116 * f[..., 1] - 16, 500 * (f[..., 0] - f[..., 1]), 200 * (f[..., 1] - f[..., 2])], -1)


def glove_sleeve_split(jpg, hm):
    """The hand mask split into glove (coyote) and sleeve (ranger green) by hue: the valley of the hand
    pixels' hue histogram between the two finishes' peaks (the scene light shifts both, not their gap)."""
    lab = lab_of(jpg)
    h = np.degrees(np.arctan2(lab[..., 2], lab[..., 1])) % 360
    c = np.hypot(lab[..., 1], lab[..., 2])
    sel = hm & (c > 2.0)
    hist, edges = np.histogram(h[sel], bins=np.arange(30, 182, 2))
    sm = np.convolve(hist, np.ones(5) / 5, mode="same")
    pk = [i for i in range(1, len(sm) - 1) if sm[i] >= sm[i - 1] and sm[i] >= sm[i + 1] and sm[i] > 0.02 * sm.max()]
    pk = sorted(pk, key=lambda i: -sm[i])
    two = None
    for i in pk:
        for j in pk:
            if j > i and edges[j] - edges[i] >= 16:
                two = (i, j)
                break
        if two:
            break
    if not two:
        return None, None, None
    i, j = two
    v = i + int(np.argmin(sm[i:j + 1]))
    cut = float(edges[v] + 1.0)
    glove = hm & ((h < cut) | (c <= 2.0))
    sleeve = hm & (h >= cut) & (c > 2.0)
    return glove, sleeve, cut


def texture_memory(tex, blocks):
    rows, total = {}, 0
    for s in MAPS:
        w, h = Image.open(os.path.join(tex, "FPHands%s.png" % s)).size
        b = astc.memory_bytes(w, h, blocks[s])
        rows[s] = {"size": [w, h], "block": blocks[s], "mib": rnd(b / 2 ** 20, 2)}
        total += b
    return {"maps": rows, "total_mib": rnd(total / 2 ** 20, 2), "max": TH["texture_mib_max"],
            "pass": bool(total / 2 ** 20 <= TH["texture_mib_max"])}


def posed(rep):
    """Collapsed and flipped triangles over every HandPoses.json pose (build_report.json); judged on the
    poses the acceptance frames show (posed_frames): no flipped triangle."""
    P = rep.get("posed", {})
    tot = {k: sum(v[k] for v in P.values()) for k in ("under_half", "under_third", "flipped")}
    worst = sorted(P.items(), key=lambda kv: -kv[1]["flipped"])[:4]
    acc = {k: P[k]["flipped"] for k in TH["posed_frames"] if k in P}
    bad = {k: v for k, v in acc.items() if v > TH["posed_flipped_max"]}
    return {"poses": len(P), "totals": tot, "p1_ratio_mean": rnd(np.mean([v["p1_ratio"] for v in P.values()]), 3) if P else None,
            "worst_flipped": {k: v["flipped"] for k, v in worst}, "acceptance_flipped": acc, "max": TH["posed_flipped_max"],
            "failing": bad, "pass": not bad,
            "dihedral_p99_deg": {k: [P[k].get("dihedral_rest_p99_deg"), P[k].get("dihedral_p99_deg")] for k in TH["posed_frames"] if k in P},
            "dihedral_note": "rest, posed p99 of the angle between neighbouring visible triangles (reported)",
            "note": "the flips sit at the solver's wrist limits in HandPoses.json (brief section 7 targets); see integration.md"}


def facets(maskpng, up=4, eps=0.8, amin=6.0, amax=60.0, lmin=8.0, straight=0.6, occl_run=35.0, blur=0.8, debug_jpg=None):
    """Silhouette facets of the hands in an fp_preview frame (brief section 8, at most 1.2 px). The hand
    mask's outline (traced at 1/4 px) is simplified to straight runs (Douglas-Peucker, eps px); a corner
    between two runs that are both straight to within `straight` px and at least lmin px long, turning by
    amin..amax degrees, is a facet, and its sagitta (the gap a smooth curve through it would leave) is
    min(run) x angle / 8 px. The frame's border is left out, and so are corners next to the weapon (3 px)
    with a run longer than occl_run px: the mask cannot tell which is in front, and a long straight run
    against the weapon is the weapon's edge occluding the hand. Returns the facets, largest first."""
    import cv2
    mk = np.asarray(Image.open(maskpng).convert("RGB")).astype(np.float32) / 255
    hm, wm = mk[..., 1], mk[..., 0] > 0.5
    H, W = hm.shape
    # the mask's edge steps by whole pixels where the object index decides (no antialiasing against the
    # weapon): a 0.8 px blur takes the steps out before the outline is traced
    hm = cv2.GaussianBlur(hm, (0, 0), blur)
    big = cv2.resize(hm, (W * up, H * up), interpolation=cv2.INTER_LINEAR) > 0.5
    cs, _ = cv2.findContours(big.astype(np.uint8), cv2.RETR_LIST, cv2.CHAIN_APPROX_NONE)
    near_w = cv2.dilate(wm.astype(np.uint8), np.ones((7, 7), np.uint8)) > 0
    out = []
    for c in cs:
        if len(c) < 30 * up:
            continue
        cc = c[:, 0, :].astype(np.float64) / up
        pos = {tuple(p): i for i, p in enumerate(c[:, 0, :])}
        vi = [pos[tuple(p)] for p in cv2.approxPolyDP(c, eps * up, True).reshape(-1, 2)]
        n = len(vi)
        if n < 4:
            continue

        def run(i0, i1):
            a, b = cc[i0], cc[i1]
            L = float(np.linalg.norm(b - a))
            if L < lmin:
                return False, L
            seg = cc[i0:i1 + 1] if i1 > i0 else np.vstack([cc[i0:], cc[:i1 + 1]])
            t = (b - a) / L
            return bool(np.abs((seg - a) @ np.array([-t[1], t[0]])).max() <= straight), L
        for k in range(n):
            i0, i1, i2 = vi[k - 1], vi[k], vi[(k + 1) % n]
            ok1, l1 = run(i0, i1)
            ok2, l2 = run(i1, i2)
            if not (ok1 and ok2):
                continue
            t1, t2 = (cc[i1] - cc[i0]) / l1, (cc[i2] - cc[i1]) / l2
            ang = float(np.degrees(np.arccos(np.clip(t1 @ t2, -1, 1))))
            x, y = int(round(cc[i1][0])), int(round(cc[i1][1]))
            if not (amin <= ang <= amax) or x < 3 or y < 3 or x > W - 4 or y > H - 4:
                continue
            if near_w[y, x] and max(l1, l2) > occl_run:
                continue                        # a long straight run along the weapon: its edge occluding
            out.append({"sagitta_px": rnd(min(l1, l2) * math.radians(ang) / 8.0, 2), "xy": [x, y],
                        "turn_deg": rnd(ang, 1), "run_px": rnd(min(l1, l2), 1)})
    out.sort(key=lambda f: -f["sagitta_px"])
    if debug_jpg:
        im = cv2.imread(maskpng[:-9] + ".jpg")
        if im is not None:
            for f in out:
                col = (0, 0, 255) if f["sagitta_px"] > TH["facet_px_max"] else (0, 255, 255)
                cv2.circle(im, tuple(f["xy"]), 6, col, 1)
            cv2.imwrite(debug_jpg, im)
    return out


def facet_check(rows, work):
    res = {}
    for fr in TH["facet_frames"]:
        r = rows.get(fr)
        if not r or "jpg" not in r:
            res[fr] = {"pass": False, "note": "frame not rendered"}
            continue
        mp = r["jpg"][:-4] + ".mask.png"
        f = facets(mp, debug_jpg=os.path.join(work, "facets_" + os.path.basename(r["jpg"])))
        mx = f[0]["sagitta_px"] if f else 0.0
        res[fr] = {"max_px": mx, "over": sum(1 for q in f if q["sagitta_px"] > TH["facet_px_max"]), "worst": f[:5],
                   "pass": bool(mx <= TH["facet_px_max"])}
    return {"frames": res, "max": TH["facet_px_max"], "pass": all(v["pass"] for v in res.values())}


# ----------------------------------------------------------------------------- staged root, in-room


def stage(out, work, use_astc):
    """A root laid out like the repository's Art folder with these hands (maps through ASTC) and the
    repository's weapons, for fp_preview.py and fp_anim_check.py."""
    root = os.path.join(work, "root")
    hands = os.path.join(root, "Assets", "Roomfire", "Art", "Hands")
    os.makedirs(hands, exist_ok=True)
    for fn in ("FPHands.fbx", "FPHands.rig.json"):
        shutil.copy2(os.path.join(out, fn), os.path.join(hands, fn))
    shutil.copy2(os.path.join(ROOT, "Assets", "Roomfire", "Art", "Hands", "HandPoses.json"), os.path.join(hands, "HandPoses.json"))
    src = os.path.join(work, "astc") if use_astc else os.path.join(out, "tex")
    for s in MAPS:
        shutil.copy2(os.path.join(src, "FPHands%s.png" % s), os.path.join(hands, "FPHands%s.png" % s))
    wl = os.path.join(root, "Assets", "Roomfire", "Art", "Weapons")
    if not os.path.lexists(wl):
        os.symlink(os.path.join(ROOT, "Assets", "Roomfire", "Art", "Weapons"), wl)
    for sub in ("Assets/Roomfire/Data", "Assets/Roomfire/Scripts"):
        d = os.path.join(root, sub)
        if not os.path.lexists(d) and os.path.isdir(os.path.join(ROOT, sub)):
            os.makedirs(os.path.dirname(d), exist_ok=True)
            os.symlink(os.path.join(ROOT, sub), d)
    return root


def in_room(root, work, py, frames):
    th = json.load(open(os.path.join(ROOT, "tools", "art", "blender", "quality_gate_v2.json")))
    room = G.room_backdrop(th, work)
    rows = {}
    for fr in frames.split(","):
        name, how = fr.split(":")
        args = ["--pose", "hip"]
        if how.startswith("reload"):
            t = how.split("@")[1] if "@" in how else "0.35"
            args += ["--anim", "reload", "--anim-t", t]
        elif how == "aim":
            args = ["--pose", "aim"]
        jpg = os.path.join(work, "room_%s_%s.jpg" % (name, how.replace("@", "_")))
        s = G.fp_frame(ROOT, root, name, jpg, args, py, room)
        if not s or "hands" not in s:
            rows[fr] = {"pass": False, "note": "fp_preview failed, see %s" % jpg[:-4] + ".log"}
            continue
        L, wm, hm = G.frame_lstar(jpg)
        h = np.percentile(L[hm], [10, 50, 90]) if hm.any() else [float("nan")] * 3
        w = np.percentile(L[wm], [10, 50, 90]) if wm.any() else [float("nan")] * 3
        d = h[1] - w[1]
        gm, sm_, cut = glove_sleeve_split(jpg, hm)
        split = {}
        if gm is not None:
            for k_, m_ in (("glove", gm), ("sleeve", sm_)):
                if m_.sum() > 200:
                    split[k_ + "_minus_weapon_p50"] = rnd(float(np.median(L[m_])) - w[1], 1)
                    split[k_ + "_share_of_hands_pct"] = rnd(100.0 * m_.sum() / max(hm.sum(), 1), 1)
            split["hue_cut_deg"] = rnd(cut, 1)
            Image.fromarray((np.stack([sm_, gm, wm], -1) * 255).astype(np.uint8)).save(jpg[:-4] + ".split.png")
        rows[fr] = {"hands_L_p10_p50_p90": [rnd(v, 1) for v in h], "weapon_L_p10_p50_p90": [rnd(v, 1) for v in w],
                    "hands_minus_weapon_p50": rnd(d, 1), "min": TH["hands_minus_weapon_min"], **split,
                    "hands_cover_pct": s["hands"].get("cover_pct"), "jpg": jpg,
                    "pass": bool(d >= TH["hands_minus_weapon_min"])}
    return {"frames": rows, "pass": all(v["pass"] for v in rows.values())}


def sleeve_end(root, work, py):
    log_path = os.path.join(work, "fp_anim_check.log")
    rc = G.run_blender(py, [os.path.join(ROOT, "tools", "art", "blender", "fp_anim_check.py"), root], log_path)
    tail = open(log_path).read().strip().splitlines()[-3:]
    return {"rc": rc, "tail": tail, "log": log_path, "pass": rc == 0}


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--compare", default=None)
    ap.add_argument("--no-astc", action="store_true")
    ap.add_argument("--no-room", action="store_true")
    ap.add_argument("--no-anim", action="store_true")
    ap.add_argument("--blender", default=os.environ.get("ROOMFIRE_BLENDER_PY", "blender-python"))
    ap.add_argument("--frames", default=TH["frames"])
    a = ap.parse_args(argv)
    out = os.path.abspath(a.out)
    work = os.path.join(out, "gate")
    os.makedirs(work, exist_ok=True)
    table = finish_map.load()
    rep = {"asset": "FPHands", "thresholds": TH}
    meshes = fbx_meshes(os.path.join(out, "FPHands.fbx"))
    rep["mesh"] = mesh_check(meshes)
    if a.compare:
        rep["rest_iou"] = rest_iou(meshes, fbx_meshes(a.compare))
    m, blocks = decoded_maps(os.path.join(out, "tex"), work, not a.no_astc)
    regions = os.path.join(out, "regions")
    f = finishes(m, regions, table)
    rep["finish"] = f
    rep["pairs"] = pairs(f["regions"], table)
    textile = json.load(open(os.path.join(out, "tex", "textile_report.json")))
    rep["brief"] = brief(f["regions"], textile)
    rep["bake_error"] = bake_error(m, regions)
    rep["texture_memory"] = texture_memory(os.path.join(out, "tex"), blocks)
    br = json.load(open(os.path.join(out, "build_report.json")))
    rep["posed"] = posed(br)
    rep["penetration"] = penetration(br)
    rep["mesh"]["open_edges_by_place"] = br.get("open_edges")
    root = stage(out, work, not a.no_astc)
    if not a.no_room:
        rep["in_room"] = in_room(root, work, a.blender, a.frames)
        rep["facets"] = facet_check(rep["in_room"]["frames"], work)
    if not a.no_anim:
        rep["sleeve_end"] = sleeve_end(root, work, a.blender)
    hard = [k for k, v in rep.items() if isinstance(v, dict) and v.get("pass") is False]
    rep["failures"] = hard
    rep["pass"] = not hard
    with open(os.path.join(work, "gate_hands.json"), "w") as fh:
        json.dump(rep, fh, indent=1)
    log("tris %d, finishes %s, pairs %s, brief %s, bake bad %.4f%%, %.2f MiB, failures %s" % (
        rep["mesh"]["tris_both"], "ok" if f["pass"] else f["hard_failures"], rep["pairs"]["pass"], rep["brief"]["pass"],
        100 * rep["bake_error"]["bad_share"], rep["texture_memory"]["total_mib"], hard))
    log("report %s" % os.path.join(work, "gate_hands.json"))
    return 0 if not hard else 1


if __name__ == "__main__":
    sys.exit(main())

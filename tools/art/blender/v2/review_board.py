"""
The standard review board of a weapon (art pipeline v2): one image a person looks at before an asset
is called done, with gate v2's numbers on it. Every texture goes through ASTC first at the blocks
ArtImportRules.cs ships (v2/astc.py shipped_blocks), so the board shows what the phone decodes.

    python3 -I tools/art/blender/v2/review_board.py <repo> <Name ...> --out DIR --blender <blender python>
        [--cc0 DIR] [--tools-cache DIR] [--samples 32] [--studio-samples 64] [--hdri FILE]
        [--asset-root DIR] [--force] [--no-renders]

Panels, top to bottom:
  1. Matched view: the reference pack's photo (docs/art/reference/<Name>/, quality_gate_v2.json "photo")
     next to a studio beauty render (v2/studio_view.py: orthographic from the right on the photo's own
     canvas, same mm per pixel), with the reference side silhouette's outline drawn on the render.
     Below it a detail strip at 2x (570 x 300 canvas pixels round the receiver).
  2. Silhouettes: gate v2's side, top and front overlays (grey both, red reference only = missing,
     blue model only = extra) with IoU, best-shift IoU and mean outline error; per-part box IoU.
  3. Finishes: per finish, the target albedo (finishes.json) next to the measured median, flat and at
     3 stops more exposure (the dark finishes all read black at 1x), with L*, roughness, metal share,
     the seen high-pass tilt and pass marks.
  4. In room: fp_preview.py frames at hip, aim, mid-reload (t 0.35) and the shot (fire, 0.02 s), on the
     2340 x 1080 review screen, iOS light estimate, the pinned room backdrop (quality_gate_v2.json
     "room", built by room_plate.py from a CC0 HDRI), hands on, each with the weapon's p90 / p50 L* and
     screen share; the gate's readability numbers on the hip frame.
  5. Footer: triangles, degenerate triangles, bake error, texture memory, lumpiness, wear, LOD counts.
Outputs in <out>: <Name>_board.jpg, <Name>_board.json, the renders and gate v2's report
(<out>/gate/<Name>_gate_v2.json; the hip frame's stats are its in-room measurement).

Blender runs (studio view and four fp_preview frames a weapon) wait for a slot: at most
$ROOMFIRE_BLENDER_MAX (2) Blender processes system-wide, checked under the lock file
$ROOMFIRE_BLENDER_LOCK (quality_gate_v2.run_blender). Renders are reused when newer than the asset
unless --force.
"""
import argparse
import json
import math
import os
import sys
import time
from concurrent.futures import ThreadPoolExecutor

import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.dirname(HERE))
import quality_gate_v2 as gate  # noqa: E402

Image.MAX_IMAGE_PIXELS = None
BOARD_W = 2340
BG = (14, 15, 17)
INK = (232, 232, 228)
DIM = (150, 152, 156)
OK = (90, 200, 120)
BAD = (240, 80, 70)
WARN = (235, 190, 60)
STUDIO_BG = (226, 226, 224)
FRAMES = [("hip", ["--pose", "hip"]), ("aim", ["--pose", "aim"]),
          ("reload", ["--pose", "hip", "--anim", "reload", "--anim-t", "0.35"]),
          ("shot", ["--pose", "hip", "--anim", "fire", "--anim-t", "0.02"])]


def font(size, bold=False):
    repo_font = os.path.join(REPO, "Assets", "Roomfire", "UI", "Fonts", "Inter-%s.ttf" % ("Bold" if bold else "Medium"))
    try:
        return ImageFont.truetype(repo_font, size)
    except OSError:
        return ImageFont.load_default(size=size)


def mark(ok):
    return {True: ("PASS", OK), False: ("FAIL", BAD), None: ("n/a", DIM)}[ok]


def newer(out, *inputs):
    return os.path.isfile(out) and all(os.path.getmtime(out) >= os.path.getmtime(i) for i in inputs if os.path.exists(i))


# ============================================================================= renders


def renders(name, th, root, out, py, room, args):
    """Studio view and the four in-room frames, two Blender jobs at a time (each waits for a slot)."""
    ref = th["weapons"][name]["reference"]
    fr = ref["frame"]
    canvas = render_canvas(ref)
    art = os.path.join(root, "Assets", "Roomfire", "Art", "Weapons", name)
    deps = [os.path.join(art, f) for f in os.listdir(art)]
    jobs = []
    studio = os.path.join(out, "%s_studio.png" % name)
    if args["force"] or not newer(studio, *deps):
        (u0, du, W), (v0, dv, H) = canvas
        cmd = [os.path.join(HERE, "studio_view.py"), root, name, studio,
               "--canvas", "%g,%g,%d,%g,%g,%d" % (u0, du, W, v0, dv, H),
               "--frame", "%g,%g,%g,%g" % (fr["forward"][1], fr["forward"][2], fr["up"][1], fr["up"][2]),
               "--samples", str(args["studio_samples"])] + (["--hdri", args["hdri"]] if args["hdri"] else [])
        jobs.append(("studio", lambda c=cmd: gate.run_blender(py, c, studio[:-4] + ".log")))
    for tag, extra in FRAMES:
        jpg = os.path.join(out, "%s_room_%s.jpg" % (name, tag))
        if args["force"] or not newer(jpg[:-4] + ".json", *deps):
            jobs.append((tag, lambda j=jpg, e=extra: gate.fp_frame(REPO, root, name, j, e + ["--samples", str(args["samples"])], py, room)))
    t0 = time.time()
    with ThreadPoolExecutor(max_workers=2) as ex:
        list(ex.map(lambda j: j[1](), jobs))
    gate.log("%s: %d renders in %.0f s" % (name, len(jobs), time.time() - t0))


def render_canvas(ref):
    """((u0, du, W), (v0, dv, H)) of the matched view: the photo's canvas when it has one, else the side
    silhouette's canvas."""
    ph = ref.get("photo", {})
    if "u" in ph:
        img = Image.open(os.path.join(REPO, ref["dir"], ph["file"]))
        return (ph["u"][1], ph["u"][2], img.size[0]), (ph["v"][1], ph["v"][2], img.size[1])
    side = ref["views"]["side"]
    img = Image.open(os.path.join(REPO, ref["dir"], side["file"]))
    return (side["u"][1], side["u"][2], img.size[0]), (side["v"][1], side["v"][2], img.size[1])


def canvas_affine(dst, src_u, src_v):
    """PIL AFFINE coefficients that resample a canvas of the same frame (src_u = (u0, du), src_v = (v0, dv))
    onto canvas dst. PIL maps continuous output coordinates (pixel x spans x..x+1) to input ones, and
    column c of a canvas covers u0 + du c .. u0 + du (c + 1)."""
    (u0, du, _), (v0, dv, _) = dst
    su0, sdu = src_u
    sv0, sdv = src_v
    return (du / sdu, 0.0, (u0 - su0) / sdu, 0.0, dv / sdv, (v0 - sv0) / sdv)


def matched_view(name, th, out):
    ref = th["weapons"][name]["reference"]
    canvas = render_canvas(ref)
    (_, _, W), (_, _, H) = canvas
    ph = ref["photo"]
    photo = Image.open(os.path.join(REPO, ref["dir"], ph["file"])).convert("RGB")
    if "px_to_mm" in ph:                  # an affine photo pixel -> mm: resample it onto the canvas
        M = np.array(ph["px_to_mm"] + [[0, 0, 1]], float)
        (u0, du, _), (v0, dv, _) = canvas
        # continuous canvas coordinate X -> mm u0 + du X -> photo pixel index (px_to_mm's pixel centres are
        # integers) -> PIL's continuous coordinate (+0.5)
        A = np.linalg.inv(M) @ np.array([[du, 0, u0], [0, dv, v0], [0, 0, 1]])
        A[:2, 2] += 0.5
        photo = photo.transform((W, H), Image.AFFINE, tuple(A[:2].ravel()), resample=Image.BICUBIC, fillcolor=(235, 235, 235))
    elif photo.size != (W, H):
        photo = photo.resize((W, H), Image.LANCZOS)
    studio = os.path.join(out, "%s_studio.png" % name)
    meta = {}
    if os.path.isfile(studio[:-4] + ".npy"):
        # scene-linear, premultiplied: scale so the 18 % card reads 0.18, over a light neutral backdrop
        px = np.load(studio[:-4] + ".npy").astype(np.float32)
        meta = json.load(open(studio[:-4] + ".json"))
        x0, y0, x1, y1 = meta["card_px"]
        card = float(np.median(px[y0 + 2:y1 - 2, x0 + 2:x1 - 2, 1]))
        k = 0.18 / max(card, 1e-6)
        bg = gate.srgb_to_linear(np.array(STUDIO_BG) / 255.0)
        lin = px[..., :3] * k + bg * (1.0 - px[..., 3:4])
        rend = Image.fromarray(np.round(255 * _encode(lin)).astype(np.uint8))
        meta.update(exposure_scale=round(k, 3), alpha=px[..., 3])
    elif os.path.isfile(studio):
        r = Image.open(studio).convert("RGBA")
        back = Image.new("RGBA", r.size, STUDIO_BG + (255,))
        rend = Image.alpha_composite(back, r).convert("RGB")
    else:
        rend = Image.new("RGB", (W, H), (60, 60, 60))
        ImageDraw.Draw(rend).text((20, 20), "studio render missing", fill=BAD, font=font(28))
    # reference side outline on the render
    side = ref["views"]["side"]
    mask = Image.open(os.path.join(REPO, ref["dir"], side["file"])).convert("L")
    coef = canvas_affine(canvas, (side["u"][1], side["u"][2]), (side["v"][1], side["v"][2]))
    mk = np.asarray(mask.transform((W, H), Image.AFFINE, coef, resample=Image.BILINEAR)) > 127
    edge = mk ^ gate.erode(mk, 2)
    ra = np.asarray(rend).copy()
    ra[edge] = (235, 40, 40)
    rend_outlined = Image.fromarray(ra)
    # weapon L* on both: the photo inside the reference outline (eroded 3 px, off the background), the
    # render where it is opaque
    inner = gate.erode(mk, 3)
    lum = lambda im: gate.srgb_to_linear(np.asarray(im, np.float32)[..., :3] / 255.0) @ gate.LUMA
    meta["photo_Lstar_p50"] = round(float(gate.lstar(np.median(lum(photo)[inner]))), 1) if inner.any() else None
    if "alpha" in meta:
        solid = gate.erode(meta.pop("alpha") > 0.99, 2)
        solid[meta["card_px"][1]:meta["card_px"][3], meta["card_px"][0]:meta["card_px"][2]] = False
        meta["render_Lstar_p50"] = round(float(gate.lstar(np.median(lum(rend)[solid]))), 1) if solid.any() else None
    return photo, rend, rend_outlined, Image.fromarray(mk), meta


# ============================================================================= board


def fit(img, w):
    h = max(1, int(round(img.size[1] * w / img.size[0])))
    return img.resize((w, h), Image.LANCZOS)


def wrap(draw, text, f, width):
    """Split text at spaces so each piece fits width pixels."""
    out, cur = [], ""
    for word in text.split(" "):
        t = word if not cur else cur + " " + word
        if cur and draw.textlength(t, font=f) > width:
            out.append(cur)
            cur = "    " + word
        else:
            cur = t
    return out + [cur]


def text_block(draw, xy, lines, size=24, colour=INK, gap=6, width=BOARD_W - 40):
    x, y = xy
    f = font(size)
    for ln in lines:
        c = colour
        if isinstance(ln, tuple):
            ln, c = ln
        for piece in wrap(draw, ln, f, width - x):
            draw.text((x, y), piece, fill=c, font=f)
            y += size + gap
    return y


def finish_swatches(rep, table, width):
    fins = rep["finish"]["finishes"]
    hf = rep["hf_normal"].get("finishes", {})
    row_h = 118
    img = Image.new("RGB", (width, 60 + row_h * max(1, len(fins))), BG)
    d = ImageDraw.Draw(img)
    d.text((20, 14), "Finishes: target (finishes.json) | measured median, at 1x and +3 stops; seen high-pass tilt", fill=INK, font=font(26, True))
    y = 60
    for fin, e in fins.items():
        t = table["finishes"][fin]
        tgt = (t.get("albedo_linear") or t.get("f0_linear"))["target_rgb"]
        meas = e["albedo_rgb"]
        x = 20
        for rgb, label in ((tgt, "target"), (meas, "measured")):
            for k, gain in enumerate((1.0, 8.0)):
                c = tuple(int(round(255 * float(v))) for v in _encode(np.array(rgb) * gain))
                d.rectangle([x, y, x + 92, y + 92], fill=c, outline=(70, 70, 70))
                d.text((x + 4, y + 94), "%s%s" % (label[:4], "" if gain == 1 else " +3EV"), fill=DIM, font=font(16))
                x += 100
            x += 12
        ok = e["ok"]
        h = hf.get(fin, {})
        lines = [
            ("%s  %s  (%s cm2, parts: %s)" % (fin, "ok" if ok else "OUT", e["area_cm2"], ", ".join(e.get("parts", []))[:90]), OK if ok else BAD),
            "L* %.1f (target %.1f, lum %.4f in %s %s)   roughness %.3f (range %s %s)" % (
                e["Lstar"], e["target"]["Lstar"], e["lum_p5_p50_p95"][1], e["target"]["lum_range"], "ok" if e["lum_ok"] else "OUT",
                e["rough_p5_p50_p95"][1], e["target"]["rough_range"], "ok" if e["rough_ok"] else "OUT"),
            "metal share %.3f (metallic %s %s)   high-pass tilt seen p50 %s (target %s deg; %.1f %% of the seen pixels%s)" % (
                e["metal_share"], e["target"]["metallic"], "ok" if e["metal_ok"] else "OUT",
                "n/a" if h.get("hp_tilt_p50_seen") is None else "%.2f deg" % h["hp_tilt_p50_seen"], h.get("target"),
                100 * (h.get("seen_share") or 0), "" if "pass" in h else ", not gated"),
        ]
        text_block(d, (x + 10, y + 4), lines, size=21)
        y += row_h
    return img


def _encode(lin):
    lin = np.clip(np.asarray(lin, float), 0, 1)
    return np.where(lin <= 0.0031308, lin * 12.92, 1.055 * lin ** (1 / 2.4) - 0.055)


def silhouette_panel(rep, width):
    """Side and front in a row, top under the side, all at one scale (the packs share mm per pixel)."""
    views = (rep.get("silhouette") or {}).get("views", {})
    if not views:
        return None
    ims = {v: Image.open(e["overlay"]).convert("RGB") for v, e in views.items()}
    side = ims["side"]
    fw = ims["front"].size[0] if "front" in ims else 0
    sc = min((width - 60 - 20) / (side.size[0] + fw), 720 / side.size[1])
    scaled = {v: im.resize((max(1, int(im.size[0] * sc)), max(1, int(im.size[1] * sc))), Image.LANCZOS) for v, im in ims.items()}
    sh = scaled["side"].size[1]
    th_ = scaled["top"].size[1] + 36 if "top" in scaled else 0
    lines = []
    for v in ("side", "top", "front"):
        e = views.get(v)
        if not e:
            continue
        ok = e["pass"]
        judged = "  photo-traced parts only %.3f (judged)" % e["photo_iou"] if e.get("photo_iou") is not None else ""
        lines.append(("%s: IoU %.3f%s (min %.2f, %s, %s)  corrected IoU %.3f moving the model %s  outline error %.2f mm  missing %d / extra %d mm2" % (
            v, e["iou"], judged, e["min"], e["weight"], "ok" if ok else ("FAIL" if e["weight"] == "hard" else "warn"), e["best_shift_iou"],
            ", ".join("%s %+.2f mm" % kv for kv in e["correction_mm"].items()), e["mean_outline_error_mm"], e["missing_mm2"],
            e["extra_mm2"]), OK if ok else (BAD if e["weight"] == "hard" else WARN)))
    parts = views["side"].get("parts")
    if parts:
        worst = sorted(parts.items(), key=lambda kv: (-kv[1].get("weight", 1.0), kv[1]["box_iou"]))[:8]
        lines.append(("side parts (box IoU; constructed parts weigh 0): " + ",  ".join(
            "%s %.2f%s" % (k, v["box_iou"], "" if v.get("weight", 1.0) else " (constructed)") for k, v in worst), DIM))
    probe = ImageDraw.Draw(Image.new("RGB", (8, 8)))
    H = text_block(probe, (20, 60 + 30 + sh + 10 + th_ + 20), lines, size=22) + 20
    img = Image.new("RGB", (width, H), BG)
    d = ImageDraw.Draw(img)
    d.text((20, 14), "Silhouettes vs the reference pack (grey both, red reference only = missing, blue model only = extra; "
                     "shaded boxes are ignored)", fill=INK, font=font(26, True))
    y = 60
    d.text((20, y), "side (right)", fill=DIM, font=font(20))
    img.paste(scaled["side"], (20, y + 30))
    if "front" in scaled:
        fx = 20 + scaled["side"].size[0] + 40
        d.text((fx, y), "front", fill=DIM, font=font(20))
        img.paste(scaled["front"], (fx, y + 30))
    y += 30 + sh + 10
    if "top" in scaled:
        d.text((20, y), "top", fill=DIM, font=font(20))
        img.paste(scaled["top"], (20, y + 30))
        y += th_
    text_block(d, (20, y + 20), lines, size=22)
    return img


def room_panel(name, out, width):
    tw = (width - 60) // 2
    th_ = int(tw * 1080 / 2340)
    img = Image.new("RGB", (width, 60 + 2 * (th_ + 44)), BG)
    d = ImageDraw.Draw(img)
    d.text((20, 14), "In room (fp_preview: the game's shader maths, iOS estimate, the pinned CC0 room, hands; ASTC-decoded maps)", fill=INK, font=font(26, True))
    stats = {}
    for i, (tag, _) in enumerate(FRAMES):
        x = 20 + (i % 2) * (tw + 20)
        y = 60 + (i // 2) * (th_ + 44)
        jpg = os.path.join(out, "%s_room_%s.jpg" % (name, tag))
        js = jpg[:-4] + ".json"
        if os.path.isfile(jpg):
            img.paste(Image.open(jpg).convert("RGB").resize((tw, th_), Image.LANCZOS), (x, y))
        else:
            d.rectangle([x, y, x + tw, y + th_], outline=BAD)
        s = json.load(open(js)) if os.path.isfile(js) else {}
        w, h = s.get("weapon") or {}, s.get("hands") or {}
        stats[tag] = {"weapon_L_p90": w.get("L_p90"), "weapon_L_p50": w.get("L_p50"), "weapon_cover_pct": w.get("cover_pct"),
                      "hands_L_p50": h.get("L_p50"), "feed_ring_L": s.get("feed_ring_L")}
        note = {"shot": "fire state: action back, trigger pulled (fp_preview draws no flash or recoil)",
                "reload": "reload at t 0.35"}.get(tag) if w else None
        if note:
            b = d.textbbox((x + 12, y + 10), note, font=font(20))
            d.rectangle([b[0] - 6, b[1] - 4, b[2] + 6, b[3] + 4], fill=BG)
            d.text((x + 12, y + 10), note, fill=INK, font=font(20))
        if not w:
            lab = "%s   not rendered" % tag
        else:
            lab = "%s   weapon p90 L* %.1f  p50 %.1f  (%.1f %% of the screen)   hands p50 L* %s   room round it L* %s" % (
                tag, w["L_p90"], w["L_p50"], w["cover_pct"], h.get("L_p50"), s.get("feed_ring_L"))
        d.text((x, y + th_ + 6), lab, fill=INK if w else BAD, font=font(21))
    return img, stats


def header(rep, width):
    img = Image.new("RGB", (width, 170), BG)
    d = ImageDraw.Draw(img)
    ok = rep["pass"]
    d.text((20, 12), "%s   gate v2: %s" % (rep["name"], "PASS" if ok else "FAIL"), fill=OK if ok else BAD, font=font(44, True))
    d.text((20, 66), "measured on %s (astcenc %s; shipped blocks %s)   room %s   %s" % (
        rep["measured_on"], rep.get("astcenc"), ", ".join("%s %s" % (k.strip("_"), v) for k, v in rep.get("astc_blocks", {}).items()),
        rep.get("room", {}).get("hdri"), time.strftime("%Y-%m-%d %H:%M")), fill=DIM, font=font(20))
    x, y = 20, 104
    for k, v in rep["checks"].items():
        lab, c = mark(v)
        s = "%s %s" % (k, lab)
        w = d.textlength(s, font=font(22)) + 24
        if x + w > width - 20:
            x, y = 20, y + 34
        d.rounded_rectangle([x, y, x + w, y + 30], 8, outline=c, width=2)
        d.text((x + 12, y + 3), s, fill=c, font=font(22))
        x += w + 10
    return img


def footer(rep, width):
    t, b, m, l, w = rep["triangles"], rep["bake_error"], rep["texture_memory"], rep["lumpiness"], rep["wear"]
    ir, ac, rp = rep.get("in_room_hip", {}), rep.get("aim_clean", {}), rep.get("rig_parts") or {}
    nan = float("nan")
    lines = [
        ("triangles LOD0 %d (max 15000), degenerate %d (short edge %d, zero area %d), slivers %d = %.1f %% (max %.0f %%), LODs %s" % (
            t["lod0_tris"], t["degenerate_tris"], t["short_edge_tris"], t["zero_area_tris"], t["sliver_tris"],
            100 * t["sliver_share"], 100 * t["sliver_share_max"], t["lod_tris"]), OK if t["pass"] else BAD),
        ("bake error (normal z < 0.26): shipped ASTC %.3f%%, planned %.3f%%, PNG %.3f%% (max 1%%); skewed flat islands %d flagged, %d failing (%s)" % (
            100 * b["area"].get("astc", nan), 100 * b["area"].get("astc_planned", nan), 100 * b["area"]["png"],
            b["flagged_count"], b["failing_islands"], b["rule"]), OK if b["pass"] else BAD),
        ("texture memory at the shipped ASTC blocks: %.1f MiB (the plan's blocks %.1f MiB, max 41)" % (m["total_mib"], m["total_mib_planned"]),
         OK if m["pass"] else BAD),
        ("lumpiness (low-passed 1.5 mm, 6 mm window in the island, 1 mm in from its rim, seen): p50 %s deg, area over 2 deg %s (measured on %s of the seen px, min %s)" % (
            l["p50_deg_seen"], l["lumpy_area_seen"], l["measured_share_of_seen"], l.get("measured_share_min")), OK if l["pass"] else BAD),
        ("wear in the hand-contact zone (%s): %s cm2, worn %s vs %s elsewhere (x%s), polish %s roughness" % (
            w.get("contact_source"), w.get("contact_cm2"), w.get("worn_share_contact"), w.get("worn_share_elsewhere"),
            w.get("enrichment"), w.get("polish_rough_delta")), OK if w["pass"] else BAD),
        ("sight picture (aim view, %s of the screen height round the centre): mean |dL*| %s (max %s), metal through the coating %s (max %s)" % (
            ac.get("radius_frac"), ac.get("mean_abs_dL"), ac.get("dL_max"), ac.get("metal_share"), ac.get("metal_share_max")),
         OK if ac.get("pass") else (DIM if ac.get("pass") is None else BAD)),
        ("in room, hip: highlights p99 - p50 L* %s (min %s); weapon p10/p50/p90/p99 L* %s (Phase C target p90 %s); pairs on screen: %s" % (
            ir.get("highlight_span"), ir.get("span_min"), ir.get("weapon_L_p10_p50_p90_p99"), ir.get("p90_Lstar_target"),
            ";  ".join("%s/%s dL50 %.2f dL90 %.2f %s" % (p["a"], p["b"], p["dL50"], p["dL90"], {True: "ok", False: "FAIL", None: "not judged"}[p["pass"]])
                       for p in ir.get("pairs", [])) or "none"), OK if ir.get("pass") else BAD),
        ("rig vs the pack's moving parts: %s" % (rp.get("note") or ("; ".join("%s: %s" % (k, v.get("problem", "ok")) for k, v in rp.get("parts", {}).items()))),
         OK if rp.get("pass") else (DIM if rp.get("pass") is None else BAD)),
        ("high-frequency normal: %s of the seen pixels on finishes inside their range; seen screen pixels hip %d, aim %d (gloves occlude: %s)" % (
            rep["hf_normal"].get("seen_share_meeting_min"), rep["seen"].get("hip", 0), rep["seen"].get("aim", 0),
            ", ".join(rep["seen"].get("hands_occlude", [])) or "no"), OK if rep["hf_normal"].get("pass") else BAD),
        ("contrast pairs: " + ";  ".join("%s/%s dL* %.1f dR %.2f dC %.1f %s" % (p["a"], p["b"], p["dLstar"], p["dRough"], p["dChroma"],
                                                                         {True: "ok", False: "FAIL", None: "not judged"}[p["pass"]])
                                         for p in rep["contrast"]["pairs"]),
         OK if rep["contrast"]["pass"] else BAD),
    ]
    if rep["finish"].get("via_default"):
        lines.append(("parts finished by the weapon's default only: " + ", ".join("%s %s" % kv for kv in rep["finish"]["via_default"].items()), WARN))
    if rep.get("warnings"):
        lines.append(("warnings (not gated): " + "; ".join(rep["warnings"]), WARN))
    probe = ImageDraw.Draw(Image.new("RGB", (8, 8)))
    h = text_block(probe, (20, 14), lines, size=21)
    img = Image.new("RGB", (width, h + 20), BG)
    text_block(ImageDraw.Draw(img), (20, 14), lines, size=21)
    return img


def board(name, th, rep, out):
    W = BOARD_W
    panels = [header(rep, W)]
    photo, rend, rend_o, mk_canvas, mv_meta = matched_view(name, th, out)
    half = (W - 60) // 2
    p, r_ = fit(photo, half), fit(rend_o, half)
    mv = Image.new("RGB", (W, 60 + max(p.size[1], r_.size[1]) + 40), BG)
    dd = ImageDraw.Draw(mv)
    dd.text((20, 14), "Matched view: reference photo | studio render (ASTC maps; exposure set by the 18 % grey card), reference outline in red, same mm per pixel", fill=INK, font=font(26, True))
    if mv_meta.get("render_Lstar_p50") is not None:
        dd.text((20, 60 + max(p.size[1], r_.size[1]) + 4), "weapon median L*: photo %s, render %s (the photo's own exposure is unknown: compare, do not gate)" % (
            mv_meta.get("photo_Lstar_p50"), mv_meta["render_Lstar_p50"]), fill=DIM, font=font(21))
    mv.paste(p, (20, 60))
    mv.paste(r_, (40 + half, 60))
    panels.append(mv)
    # detail: 570 x 300 canvas pixels round the receiver at 2x (left: photo, right: render without the outline)
    cx, cy = int(photo.size[0] * 0.45), int(np.argwhere(np.asarray(mk_canvas))[:, 0].mean())
    box = (max(0, cx - 285), max(0, cy - 150), max(0, cx - 285) + 570, max(0, cy - 150) + 300)
    cp = photo.crop(box).resize((half, int(half * 300 / 570)), Image.LANCZOS)
    cr = rend.crop(box).resize((half, int(half * 300 / 570)), Image.LANCZOS)
    cm = Image.new("RGB", (W, cp.size[1] + 50), BG)
    ImageDraw.Draw(cm).text((20, 8), "Detail at 2x the canvas (%.2f mm per board pixel)" % (abs(render_canvas(th["weapons"][name]["reference"])[0][1]) / 2),
                            fill=DIM, font=font(22))
    cm.paste(cp, (20, 42))
    cm.paste(cr, (40 + half, 42))
    panels.append(cm)
    sp = silhouette_panel(rep, W)
    if sp:
        panels.append(sp)
    panels.append(finish_swatches(rep, rep["_table"], W))
    rp, stats = room_panel(name, out, W)
    panels.append(rp)
    panels.append(footer(rep, W))
    H = sum(pn.size[1] for pn in panels) + 10 * len(panels)
    img = Image.new("RGB", (W, H), BG)
    y = 0
    for pn in panels:
        img.paste(pn, (0, y))
        y += pn.size[1] + 10
    path = os.path.join(out, "%s_board.jpg" % name)
    img.save(path, quality=90)
    stats["matched_view"] = {k: mv_meta.get(k) for k in ("photo_Lstar_p50", "render_Lstar_p50", "exposure_scale", "card_linear_g")}
    return path, stats


def main(argv):
    global REPO
    th_path = os.path.join(os.path.dirname(HERE), "quality_gate_v2.json")
    known = sorted(gate.load_thresholds(th_path)["weapons"])
    ap = argparse.ArgumentParser(description="Review board of a weapon (see the module docstring).")
    ap.add_argument("repo")
    ap.add_argument("names", nargs="+", choices=known, metavar="Name", help="one of %s" % ", ".join(known))
    ap.add_argument("--out", required=True)
    ap.add_argument("--blender", default=None, help="Blender's python (renders)")
    ap.add_argument("--cc0", default=None, help="CC0 cache holding the room HDRI (default $ROOMFIRE_CC0)")
    ap.add_argument("--tools-cache", default=None)
    ap.add_argument("--samples", type=int, default=32)
    ap.add_argument("--studio-samples", type=int, default=64)
    ap.add_argument("--hdri", default=None, help="studio HDRI for the matched view")
    ap.add_argument("--asset-root", default=None)
    ap.add_argument("--force", action="store_true")
    ap.add_argument("--no-renders", action="store_true")
    a = ap.parse_args(argv)
    REPO = os.path.abspath(a.repo)
    out = os.path.abspath(a.out)
    os.makedirs(out, exist_ok=True)
    cache = a.tools_cache
    th = gate.load_thresholds(th_path)
    asset_root = os.path.abspath(a.asset_root or REPO)
    args = {"force": a.force, "samples": a.samples, "studio_samples": a.studio_samples, "hdri": a.hdri}
    work = os.path.join(out, "work")
    room = gate.room_backdrop(th, work, a.cc0)
    results = {}
    for name in a.names:
        root = gate.astc_root(REPO, asset_root, name, work, cache)
        if not a.no_renders:
            renders(name, th, root, out, a.blender, room, args)
        fp = {v: os.path.join(out, "%s_room_%s.json" % (name, v)) for v in ("hip", "aim")}
        rep = gate.gate(REPO, name, th, os.path.join(out, "gate"), work, cache=cache,
                        fp_stats={v: p for v, p in fp.items() if os.path.isfile(p)}, asset_root=asset_root)
        rep["_table"] = json.load(open(os.path.join(REPO, "tools", "art", "texture", "finishes.json")))
        path, stats = board(name, th, rep, out)
        rep.pop("_table")
        results[name] = {"board": path, "pass": rep["pass"], "checks": rep["checks"], "room": stats}
        with open(os.path.join(out, "%s_board.json" % name), "w") as f:
            json.dump(results[name], f, indent=1)
        gate.log("%s: board %s" % (name, path))
    return 0


REPO = None
if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

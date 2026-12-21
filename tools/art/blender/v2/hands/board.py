"""
FPHands review board (art pipeline v2, TASK B2): the hands' version of v2/review_board.py, one image to
look at before the hands are called done, with gate_hands.py's numbers on it. The maps go through ASTC
first at the shipped blocks (the gate's staged root), so the board shows what the phone decodes.

    python3 -I tools/art/blender/v2/hands/board.py --out <make.py out dir> [--blender <python>] [--force]

Panels:
  1. In room: fp_preview.py frames (iOS estimate, pinned CC0 room backdrop, the game's shader maths) of
     the hands on WaspVK9 at hip, Bastion12 mid-reload, CorvinAR7 at hip and MorrowM60R at hip, each with
     the hands' and the weapon's median L*.
  2. Close-ups: the same frames rendered at 2x and cropped round every hand on screen, so each part
     the player can see is shown at twice phone size: firing-hand back and guard, fingers on the grip,
     support hand, cuff, sleeve and its tab.
  3. Inspect: the inspect animation, where the view model turns and shows the hands longest.
  3b. Matched views (round 1): the weapon turned so the hands are seen as in a reference photo, next to it.
  4. Maps: the ASTC-decoded BaseColor, MetallicSmoothness (alpha) and Normal, and per region the
     finish target next to the measured median with L* and roughness.
  5. Footer: triangles, posed collapse, bake error, texture memory, pass marks.
Writes <out>/board/FPHands_board.jpg and the renders next to it.
"""
import argparse
import hashlib
import json
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", "..", "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "tools", "art", "texture"))
sys.path.insert(0, os.path.join(ROOT, "tools", "art", "blender", "v2"))
sys.path.insert(0, os.path.join(ROOT, "tools", "art", "blender"))
import finish_map  # noqa: E402
import quality_gate_v2 as G  # noqa: E402
import review_board as RB  # noqa: E402

RB.REPO = ROOT

W = 2340
FRAMES = [("WaspVK9", "hip", ["--pose", "hip"]),
          ("Bastion12", "reload_0.35", ["--pose", "hip", "--anim", "reload", "--anim-t", "0.35"]),
          ("CorvinAR7", "hip", ["--pose", "hip"]),
          ("MorrowM60R", "hip", ["--pose", "hip"])]
# round 1: matched views, set up like a reference photo in docs/art/reference/Hands (weapon turned in camera
# space with --pos / --rot, the hands in their game pose), shown beside the photo
MATCHED = [("CorvinAR7", "match_grip", ["--pos", "-0.074,0.062,0.22", "--rot", "-8,-100,-6", "--hand-poses", "grip_R"],
            "glove_coyote_grip_and_magazine.jpg"),
           ("CorvinAR7", "match_guard", ["--pos", "0.22,-0.04,0.42", "--rot", "-10,-110,-60", "--hand-poses", "grip_R,support_L"],
            "knuckle_guard_sleeve_cuff_reload.jpg"),
           ("WaspVK9", "match_pistol", ["--pos", "-0.072,0.034,0.25", "--rot", "-5,-95,0"],
            "pistol_two_hand_grip_side.jpg")]
INSPECT = [("CorvinAR7", "inspect_0.45", ["--pose", "hip", "--anim", "inspect", "--anim-t", "0.45"]),
           ("WaspVK9", "inspect_0.45", ["--pose", "hip", "--anim", "inspect", "--anim-t", "0.45"])]


def render(root, name, tag, args, out, py, room, scale, force):
    jpg = os.path.join(out, "%s_%s_x%d.jpg" % (name, tag, scale))
    size = "%dx%d" % (2340 * scale, 1080 * scale)
    cmd = [os.path.join(ROOT, "tools", "art", "blender", "fp_preview.py"), root, name, jpg, "--size", size,
           "--backdrop", room, "--estimate", "ios", "--stats", jpg[:-4] + ".json", "--mask", jpg[:-4] + ".mask.png"] + args
    files = [os.path.join(root, "Assets", "Roomfire", "Art", "Hands", f) for f in sorted(os.listdir(os.path.join(root, "Assets", "Roomfire", "Art", "Hands")))]
    key = hashlib.sha1(("|".join(cmd) + "|".join(hashlib.sha1(open(f, "rb").read()).hexdigest() for f in files)).encode()).hexdigest()
    stamp = jpg + ".inputs"
    if not force and os.path.isfile(jpg) and os.path.isfile(stamp) and open(stamp).read() == key:
        return jpg
    rc = G.run_blender(py, cmd, jpg[:-4] + ".log")
    if rc == 0 and os.path.isfile(jpg):
        with open(stamp, "w") as f:
            f.write(key)
    return jpg if os.path.isfile(jpg) else None


def with_backdrop(jpg, plate):
    """The frame with the room plate behind it, composited here from the frame's coverage mask. Works
    round fp_preview.py at 77234cc, whose specular-AA pass reuses the name `back` for a zero array, so
    its game-model frames come out on black (the measured L* of weapon and hands is unaffected: the
    light estimate is read before, and the stats mask the objects). Display only."""
    out = jpg[:-4] + "_bg.jpg"
    im = G.srgb_to_linear(G.load_png(jpg)[..., :3])
    m = np.asarray(Image.open(jpg[:-4] + ".mask.png").convert("RGB")).astype(np.float32) / 255.0
    cov = np.clip(m[..., 0] + m[..., 1], 0, 1)[..., None]
    bg = Image.open(plate).convert("RGB").resize((im.shape[1], im.shape[0]), Image.LANCZOS)
    bg = G.srgb_to_linear(np.asarray(bg).astype(np.float32) / 255.0)
    if im[cov[..., 0] < 0.01].mean() > 0.01:                  # the frame already has its backdrop
        return jpg
    lin = im + bg * (1 - cov)
    srgb = np.where(lin <= 0.0031308, lin * 12.92, 1.055 * np.power(np.clip(lin, 0.0031308, 1), 1 / 2.4) - 0.055)
    Image.fromarray((np.clip(srgb, 0, 1) * 255 + 0.5).astype(np.uint8)).save(out, quality=92)
    return out


def hands_boxes(mask_png, pad=0.12, min_px=4000):
    """Bounding boxes of the hands (mask green) on screen, merged when they overlap, padded."""
    m = np.asarray(Image.open(mask_png).convert("RGB"))[..., 1] > 127
    if not m.any():
        return []
    from collections import deque
    h, w = m.shape
    step = 8
    small = m[::step, ::step]
    lab = np.zeros(small.shape, np.int32)
    boxes = []
    for y, x in zip(*np.nonzero(small)):
        if lab[y, x]:
            continue
        q = deque([(y, x)])
        lab[y, x] = len(boxes) + 1
        ys, xs = [y], [x]
        while q:
            cy, cx = q.popleft()
            for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                ny, nx = cy + dy, cx + dx
                if 0 <= ny < small.shape[0] and 0 <= nx < small.shape[1] and small[ny, nx] and not lab[ny, nx]:
                    lab[ny, nx] = lab[y, x]
                    q.append((ny, nx))
                    ys.append(ny)
                    xs.append(nx)
        if len(ys) * step * step >= min_px:
            boxes.append([min(xs) * step, min(ys) * step, (max(xs) + 1) * step, (max(ys) + 1) * step])
    out = []
    for b in boxes:
        bw, bh = b[2] - b[0], b[3] - b[1]
        out.append([max(0, int(b[0] - pad * bw)), max(0, int(b[1] - pad * bh)), min(w, int(b[2] + pad * bw)), min(h, int(b[3] + pad * bh))])
    return out


def crops(jpg, plate, max_h=620):
    im = Image.open(with_backdrop(jpg, plate))
    res = []
    for b in hands_boxes(jpg[:-4] + ".mask.png"):
        c = im.crop(b)
        if c.height > max_h * 1.6:
            c = c.resize((int(c.width * max_h * 1.6 / c.height), int(max_h * 1.6)), Image.LANCZOS)
        res.append(c)
    return res


def row(images, width, height, gap=10, size=26):
    """Images (or (image, caption) pairs) scaled to one height, captioned after scaling and packed left to
    right (wrapping), as one panel."""
    rows, cur, cw = [], [], 0
    for im in images:
        cap = None
        if isinstance(im, tuple):
            im, cap = im
        s = height / im.height
        im = im.resize((max(1, int(im.width * s)), height), Image.LANCZOS)
        if im.width > width:
            im = im.resize((width, int(im.height * width / im.width)), Image.LANCZOS)
        if cap:
            label(im, cap, size)
        if cur and cw + gap + im.width > width:
            rows.append(cur)
            cur, cw = [], 0
        cur.append(im)
        cw += im.width + (gap if cur else 0)
    if cur:
        rows.append(cur)
    H = sum(max(i.height for i in r) for r in rows) + gap * (len(rows) - 1)
    panel = Image.new("RGB", (width, max(H, 1)), RB.BG)
    y = 0
    for r in rows:
        x = 0
        for i in r:
            panel.paste(i, (x, y))
            x += i.width + gap
        y += max(i.height for i in r) + gap
    return panel


def label(img, text, size=26):
    d = ImageDraw.Draw(img)
    f = RB.font(size)
    d.rectangle([0, 0, d.textlength(text, font=f) + 16, size + 12], fill=(0, 0, 0))
    d.text((8, 4), text, fill=RB.INK, font=f)
    return img


def maps_panel(rep, work, width):
    astc_dir = os.path.join(work, "astc")
    ims = []
    for s, tag in (("_BaseColor", "BaseColor (ASTC)"), ("_MetallicSmoothness", "Smoothness (alpha, ASTC)"), ("_Normal", "Normal (ASTC)")):
        im = Image.open(os.path.join(astc_dir, "FPHands%s.png" % s))
        im = im.getchannel("A").convert("RGB") if s == "_MetallicSmoothness" else im.convert("RGB")
        ims.append((im.resize((700, 700), Image.LANCZOS), tag))
    n = len(rep["finish"]["regions"])
    sw = Image.new("RGB", (width, 38 * n + 50), RB.BG)
    d = ImageDraw.Draw(sw)
    f = RB.font(22)
    table = finish_map.load()
    y = 4
    for part, e in sorted(rep["finish"]["regions"].items(), key=lambda kv: -kv[1]["texels"]):
        tgt = (table["finishes"][e["finish"]].get("albedo_linear") or {}).get("target_rgb", [0, 0, 0])
        d.rectangle([4, y, 54, y + 30], fill=tuple(int(v) for v in RB._encode(np.array(tgt)) * 255))
        d.rectangle([58, y, 108, y + 30], fill=tuple(int(v) for v in RB._encode(np.array(e["albedo_rgb"])) * 255))
        ok = e["ok"]
        txt = "%-10s L* %4.1f (target %4.1f)  rough %.2f [%.2f-%.2f] spread %.2f  %s" % (
            part, e["Lstar"], e["target_Lstar"], e["rough_p5_p50_p95"][1], e["rough_range"][0], e["rough_range"][1],
            e["rough_spread"], "ok" if ok else ("FAIL" if e["hard"] else "warn"))
        d.text((118, y + 2), txt, fill=RB.OK if ok else RB.BAD, font=f)
        y += 38
    d.text((4, y + 6), "left swatch: finish target, right: measured median (ASTC-decoded)", fill=RB.DIM, font=f)
    maps = row(ims, width, 700)
    out = Image.new("RGB", (width, maps.height + sw.height + 10), RB.BG)
    out.paste(maps, (0, 0))
    out.paste(sw, (0, maps.height + 10))
    return out


def footer(rep, width):
    img = Image.new("RGB", (width, 380), RB.BG)
    d = ImageDraw.Draw(img)
    m, p, b, t = rep["mesh"], rep["posed"], rep["bake_error"], rep["texture_memory"]
    lines = ["triangles %d / %d (both hands), slivers %s, degenerate %s" % (
        m["tris_both"], m["budget"], sum(v["sliver_tris"] for v in m["meshes"].values()), sum(v["degenerate_tris"] for v in m["meshes"].values())),
        "posed over %d poses: flipped %d, under half area %d, under a third %d; in the acceptance frames' poses: %s" % (
            p["poses"], p["totals"]["flipped"], p["totals"]["under_half"], p["totals"]["under_third"],
            json.dumps(p.get("acceptance_flipped", {}))),
        "bake: %.3f %% of texels sideways or inward (raw, judged; %.3f %% of it on the floaters' outlines); normal tilt p50 %.1f deg  |  texture memory %.2f MiB (%s)" % (
            100 * b["bad_share"], 100 * b.get("floater_outline_share", 0), b["tilt_p50_p95_deg"][0], t["total_mib"],
            ", ".join("%s %s" % (k[1:], v["block"]) for k, v in t["maps"].items()))]
    if "facets" in rep:
        lines.append("silhouette facets (max sagitta px, limit %.1f): %s" % (rep["facets"]["max"], ", ".join(
            "%s %.2f" % (k, v.get("max_px", float("nan"))) for k, v in rep["facets"]["frames"].items())))
    if "in_room" in rep:
        lines.append("hands minus weapon L* (min %.0f): %s" % (rep["thresholds"]["hands_minus_weapon_min"], ", ".join(
            "%s %s" % (k, v.get("hands_minus_weapon_p50")) for k, v in rep["in_room"]["frames"].items())))
    if "rest_iou" in rep:
        lines.append("rest-pose IoU against v1: %s" % json.dumps(rep["rest_iou"]["iou"]))
    br = rep["brief"]
    lines.append("brief: " + ", ".join("%s %s%s" % (k, v["value"], "" if v["pass"] else " FAIL") for k, v in br.items() if isinstance(v, dict)))
    lines.append("gate: %s" % ("PASS" if rep["pass"] else "FAIL " + ", ".join(rep["failures"])))
    RB.text_block(d, (20, 10), lines, size=24, width=width - 40)
    return img


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--blender", default=os.environ.get("ROOMFIRE_BLENDER_PY", "blender-python"))
    ap.add_argument("--force", action="store_true")
    a = ap.parse_args(argv)
    out = os.path.abspath(a.out)
    work = os.path.join(out, "gate")
    rep = json.load(open(os.path.join(work, "gate_hands.json")))
    root = os.path.join(work, "root")
    bdir = os.path.join(out, "board")
    os.makedirs(bdir, exist_ok=True)
    th = json.load(open(os.path.join(ROOT, "tools", "art", "blender", "quality_gate_v2.json")))
    room = G.room_backdrop(th, work)
    from concurrent.futures import ThreadPoolExecutor
    jobs = [(n, t, ar, 2) for n, t, ar in FRAMES + INSPECT] + [(n, t, ar, 1) for n, t, ar, _ in MATCHED]
    gate_jpg = {(n, t, 1): os.path.join(work, "room_%s_%s.jpg" % (n, t)) for n, t, _ in FRAMES}
    jobs += [(n, t, ar, 1) for n, t, ar in FRAMES if not os.path.isfile(gate_jpg[(n, t, 1)])]
    with ThreadPoolExecutor(2) as ex:
        res = list(ex.map(lambda j: render(root, j[0], j[1], j[2], bdir, a.blender, room, j[3], a.force), jobs))
    by = {k: v for k, v in gate_jpg.items() if os.path.isfile(v)}
    by.update({(j[0], j[1], j[3]): r for j, r in zip(jobs, res)})
    panels = []
    hdr = Image.new("RGB", (W, 70), RB.BG)
    ImageDraw.Draw(hdr).text((20, 14), "FPHands v2 (coyote glove, dark-earth guard, ranger-green sleeve): gate %s" % (
        "PASS" if rep["pass"] else "FAIL " + ", ".join(rep["failures"])), fill=RB.OK if rep["pass"] else RB.BAD, font=RB.font(34, True))
    panels.append(hdr)
    ims = []
    for n, t, _ in FRAMES:
        j = by.get((n, t, 1))
        if not j:
            continue
        L, wm, hm = G.frame_lstar(j)
        im = Image.open(with_backdrop(j, room)).convert("RGB")
        ims.append((im, "%s %s  hands L* p50 %.1f p90 %.1f, weapon p50 %.1f" % (
            n, t, np.percentile(L[hm], 50), np.percentile(L[hm], 90), np.percentile(L[wm], 50))))
    panels.append(row(ims, W, 535))
    cl = []
    for n, t, _ in FRAMES + INSPECT:
        j = by.get((n, t, 2))
        if j:
            for c in crops(j, room):
                cl.append((c, "%s %s (2x)" % (n, t)))
    panels.append(row(cl, W, 560))
    mv = []
    for n, t, _, ref in MATCHED:
        j = by.get((n, t, 1))
        if not j:
            continue
        refim = Image.open(os.path.join(ROOT, "docs", "art", "reference", "Hands", ref)).convert("RGB")
        mv.append((refim, "reference: " + ref))
        im = Image.open(with_backdrop(j, room)).convert("RGB")
        b = hands_boxes(j[:-4] + ".mask.png", pad=0.25)
        if b:
            x0, y0 = min(q[0] for q in b), min(q[1] for q in b)
            x1, y1 = max(q[2] for q in b), max(q[3] for q in b)
            im = im.crop((x0, y0, x1, y1))
        mv.append((im, "FPHands %s %s (matched view)" % (n, t)))
    if mv:
        panels.append(row(mv, W, 520))
    panels.append(maps_panel(rep, work, W))
    panels.append(footer(rep, W))
    H = sum(p.height for p in panels) + 12 * len(panels)
    board = Image.new("RGB", (W, H), RB.BG)
    y = 0
    for p in panels:
        board.paste(p, (0, y))
        y += p.height + 12
    path = os.path.join(bdir, "FPHands_board.jpg")
    board.save(path, quality=90)
    print("[board] %s (%dx%d)" % (path, W, H))
    return 0


if __name__ == "__main__":
    sys.exit(main())

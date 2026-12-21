"""
FPHands v2 textile pass: what a glove and a sleeve have that compose.py (written for weapon finishes)
does not draw. Runs after compose.py on its outputs.

    python3 -I textile.py <regions dir> <compose dir> --out <dir> [--seed 7]

<regions dir> is labels.py's output (masks + hand_fields.npz); <compose dir> holds compose.py's
FPHands_BaseColor / _MetallicSmoothness / _Normal. Layers, per brief.md and
docs/art/reference/Hands/materials.json:
  stitches     every seam line baked by build.py (seam_d, seam_a): 3.2 mm stitches of 0.35 mm thread,
               raised 0.12 mm, needle holes between them; tone-on-tone thread (stitch_thread_coyote on
               the glove, sleeve_thread on the sleeve)
  grip print   rounded diamond cells, 2 mm pitch, about 35 % cover, on the palm and its patches only
               (not on the tip wraps or fourchettes), worn thin where the weapons rub (glove contact)
  ripstop      the sleeve's 5.5 mm grid of 0.5 mm reinforcing threads: normal and roughness, albedo x1.04
  abrasion     pilled, paler stretch fabric and pads on convex knuckles and finger backs; scuffed crowns on
               the guard segments and the tab
  grime        darker creases, seam channels, guard gaps and the cuff edge (fine and mid occlusion)
  polish       smoother synthetic leather where the weapon sits in the hand (contact) and on the
               fingertips
  lint         specks caught in the hook-and-loop of the strap and the sleeve's cuff tab
  fade         the sleeve's upper side a touch paler; a broad, never periodic variation over every fabric
Writes the three maps to --out and textile_report.json (per finish: albedo L* p50, roughness p5/p50/p95;
thread against its panel in L*; guard against the back of the hand).
"""
import argparse
import json
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", "..", "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "tools", "art", "texture"))
import finish_map  # noqa: E402
import pngio  # noqa: E402

try:
    import cv2
except ImportError:      # pragma: no cover
    cv2 = None

GLOVE_THREAD_REGIONS = {"back", "palm", "guard", "pad", "patch", "cuff", "strap", "tab", "fourchette", "tipwrap", "rib",
                        "flange"}
SLEEVE_REGIONS = {"sleeve", "sleeve_hem", "sleeve_tab"}


def srgb_to_lin(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def lin_to_srgb(c):
    c = np.clip(c, 0, 1)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(c, 1 / 2.4) - 0.055)


def lstar(rgb):
    y = rgb[..., 0] * 0.2126 + rgb[..., 1] * 0.7152 + rgb[..., 2] * 0.0722
    return np.where(y > 216 / 24389, 116 * np.cbrt(y) - 16, y * 24389 / 27)


def ss(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)


def noise(shape, cell_px, seed, octaves=3):
    """Smooth value noise in texture space, 0..1, cells of cell_px."""
    rng = np.random.default_rng(seed)
    H, W = shape
    out = np.zeros(shape, np.float32)
    amp, tot = 1.0, 0.0
    for o in range(octaves):
        c = max(2, int(cell_px / (2 ** o)))
        g = rng.random((H // c + 2, W // c + 2)).astype(np.float32)
        out += amp * cv2.resize(g, (W + c, H + c), interpolation=cv2.INTER_CUBIC)[:H, :W]
        tot += amp
        amp *= 0.5
    return np.clip(out / tot, 0, 1)


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("regions")
    ap.add_argument("compose")
    ap.add_argument("--out", required=True)
    ap.add_argument("--seed", type=int, default=7)
    ap.add_argument("--finishes", default=os.path.join(ROOT, "tools", "art", "texture", "finishes.json"))
    a = ap.parse_args(argv)
    os.makedirs(a.out, exist_ok=True)
    man = json.load(open(os.path.join(a.regions, "masks.json")))
    name = man["name"]
    fin = finish_map.load(a.finishes)
    F = fin["finishes"]
    W8 = fin["weapons"][name]
    alb = srgb_to_lin(pngio.to_float(pngio.read(os.path.join(a.compose, name + "_BaseColor.png")))[..., :3])
    ms = pngio.to_float(pngio.read(os.path.join(a.compose, name + "_MetallicSmoothness.png")))
    nrm = pngio.to_float(pngio.read(os.path.join(a.compose, name + "_Normal.png")))[..., :3] * 2 - 1
    H, W = alb.shape[:2]
    size0 = int(man["size"])

    def mask(fn, ch=None, nearest=True):
        img = pngio.read(os.path.join(a.regions, fn))
        if img.shape[0] != H:
            img = cv2.resize(img, (W, H), interpolation=cv2.INTER_NEAREST if nearest else cv2.INTER_AREA)
        return img

    def fmask(fn):
        return pngio.to_float(mask(fn, nearest=False))

    cov = mask("coverage.png") > 127
    pid = mask("part_id.png").astype(np.int32)
    parts = man["parts"]
    region = np.array(parts, dtype=object)[pid]
    tmm = fmask("texel_mm.png") * man["texel_mm_max"] * (size0 / float(H))
    ao = fmask("ao.png")
    curv = (fmask("curvature.png")[..., :2] - 0.5) * 2 * man["curv_max"]
    nos = fmask("normal_os.png") * 2 - 1
    hf = np.load(os.path.join(a.regions, "hand_fields.npz"))

    def field(k):
        v = hf[k]
        if v.shape[0] != H:
            v = cv2.resize(v, (W, H), interpolation=cv2.INTER_LINEAR)
        return v
    seam_d, seam_a, contact = field("seam_d"), field("seam_a"), field("contact")
    rough = 1 - ms[..., 3]
    height = np.zeros((H, W), np.float32)
    tm = np.where(cov, tmm, np.median(tmm[cov]))
    glove = np.isin(region, list(GLOVE_THREAD_REGIONS)) & cov
    sleeve = np.isin(region, list(SLEEVE_REGIONS)) & cov
    rep = {"size": W}

    def rgb(fname):
        return np.array(F[fname]["albedo_linear"]["target_rgb"], np.float32)

    def rtarget(fname):
        return float(F[fname]["roughness"]["target"])

    # ------------------------------------------------------------------ broad variation (dye, wear, body)
    broad = noise((H, W), 90, a.seed + 1) - 0.5
    alb *= (1 + 0.10 * broad)[..., None]
    # roughness breathes with the dye and the nap (no constant-roughness plastic, brief item 5): a broad
    # body and a finer nap, about 0.1 from p5 to p95 on a plain panel
    rough += (0.07 * (noise((H, W), 24, a.seed + 2) - 0.5) * 2 + 0.05 * broad * 2) * (glove | sleeve)

    # ------------------------------------------------------------------ grip print (palm and patches)
    pr = np.isin(region, ["palm", "patch"]) & cov
    pitch = 2.0 / tm                                    # px per 2 mm
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    u = (xx + yy) / np.sqrt(2) / pitch
    v = (xx - yy) / np.sqrt(2) / pitch
    # the print is a net of dark lines round light squares (glove_coyote_grip_and_magazine.jpg), set at
    # 45 degrees: lines w wide at pitch p cover 1 - (1 - w/p)^2, 35 % at w/p = 0.194
    du, dv = np.abs(u - np.floor(u) - 0.5), np.abs(v - np.floor(v) - 0.5)
    half_w = 0.5 * 0.194
    edge = np.minimum(0.5 - du, 0.5 - dv)               # distance (in pitches) to the nearest line centre
    cell = np.clip(0.5 - (edge - half_w) * pitch, 0, 1)  # antialiased over one px
    worn = ss(0.25, 0.9, contact[..., 0] + contact[..., 1] + 0.6 * contact[..., 2]) * noise((H, W), 10, a.seed + 3)
    cell = cell * pr * (1 - 0.75 * worn)
    pf = W8.get("print", "glove_grip_print_coyote")
    alb = alb * (1 - cell[..., None]) + rgb(pf) * (1 + 0.15 * broad[..., None]) * cell[..., None]
    rough = rough * (1 - cell) + rtarget(pf) * cell
    height += 0.08 * cell
    rep["grip_print_cover_pct"] = round(100 * float(cell[pr].mean()), 1)

    # ------------------------------------------------------------------ ripstop (sleeve)
    rs = sleeve & (region != "sleeve_tab")
    sp = 5.5 / tm
    gx = np.abs(((xx / sp) % 1.0) - 0.5) * sp * tm      # mm to the grid line (lines at cell centres)
    gy = np.abs(((yy / sp) % 1.0) - 0.5) * sp * tm
    line = np.maximum(1 - ss(0.15, 0.32, gx), 1 - ss(0.15, 0.32, gy)) * rs
    alb *= (1 + 0.04 * line)[..., None]
    rough -= 0.03 * line
    height += 0.03 * line

    # ------------------------------------------------------------------ abrasion and scuffs
    convex = ss(0.05, 0.4, curv[..., 1]) * ss(0.0, 0.3, curv[..., 0] + 0.1)
    pil = noise((H, W), 6, a.seed + 4)
    abr = np.isin(region, ["back", "pad", "rib", "fourchette"]) & cov
    am = convex * (0.4 + 0.6 * noise((H, W), 40, a.seed + 5)) * abr
    alb *= (1 + 0.14 * am * (0.6 + 0.8 * pil))[..., None]
    rough += 0.04 * am
    height += 0.02 * (pil - 0.5) * abr
    scuff = np.isin(region, ["guard", "tab", "flange"]) & cov
    sm = convex * ss(0.5, 0.8, noise((H, W), 14, a.seed + 6)) * scuff
    alb *= (1 + 0.3 * sm)[..., None]
    rough += 0.05 * sm

    # ------------------------------------------------------------------ polish (synthetic leather)
    lea = np.isin(region, ["palm", "patch", "tipwrap"]) & cov
    touch = cv2.GaussianBlur(np.clip(contact[..., 0] + contact[..., 1] + 0.5 * contact[..., 2], 0, 1), (0, 0), 6)
    tip = (region == "tipwrap") * 0.5
    pol = np.clip(touch * 1.4 + tip, 0, 1) * lea * (0.5 + 0.5 * noise((H, W), 20, a.seed + 7))
    rough -= 0.12 * pol
    alb *= (1 - 0.06 * pol)[..., None]

    # ------------------------------------------------------------------ grime: creases, seams, gaps, cuff edge
    cav = 1 - np.clip(0.6 * ao[..., 0] + 0.4 * ao[..., 1], 0, 1)
    seamc = (1 - ss(0.3, 1.4, np.abs(seam_d))) * (glove | sleeve)
    gr = np.clip(ss(0.05, 0.35, cav) + 0.6 * seamc, 0, 1) * (0.5 + 0.5 * noise((H, W), 16, a.seed + 8))
    gr *= (glove | sleeve)
    alb *= (1 - 0.22 * gr)[..., None]
    rough += 0.03 * gr

    # ------------------------------------------------------------------ lint on hook-and-loop
    hl = np.isin(region, ["strap", "sleeve_tab"]) & cov
    rng = np.random.default_rng(a.seed + 9)
    specks = (rng.random((H, W)) > 0.9988).astype(np.float32)
    specks = cv2.GaussianBlur(specks, (0, 0), 0.7) * 4
    lint = 0.6 * np.clip(specks, 0, 1) * hl
    alb = alb * (1 - lint[..., None]) + np.array([0.24, 0.22, 0.19]) * lint[..., None]

    # ------------------------------------------------------------------ fade on the sleeve's upper side
    up = ss(0.2, 0.9, nos[..., 1]) * sleeve
    alb *= (1 + 0.06 * up)[..., None]

    # ------------------------------------------------------------------ stitches (last: thread over all)
    th = W8.get("threads", {})
    t_rgb = np.where(sleeve[..., None], rgb(th.get("sleeve", "sleeve_thread")), rgb(th.get("glove", "stitch_thread_coyote")))
    pitch_mm = 3.2
    ph = (seam_a / pitch_mm) % 1.0
    along = ss(0.08, 0.22, ph) * (1 - ss(0.78, 0.92, ph))
    across = 1 - ss(0.12, 0.26, np.abs(seam_d))
    st = across * along * (glove | sleeve) * (np.abs(seam_d) < 1.0)
    holes = (1 - ss(0.0, 0.08, np.minimum(ph, 1 - ph))) * across
    # the thread a touch darker where it dives into the fabric
    tcol = t_rgb * (0.85 + 0.15 * along)[..., None] * (1 - 0.15 * gr)[..., None]
    alb = alb * (1 - st[..., None]) + tcol * st[..., None]
    rough = rough * (1 - st) + 0.72 * st
    height += 0.12 * st * np.sqrt(np.clip(1 - (np.abs(seam_d) / 0.2) ** 2, 0, 1) + 0.2) - 0.05 * holes * (glove | sleeve)

    # ------------------------------------------------------------------ height into the normal map
    hb = cv2.GaussianBlur(height, (0, 0), 0.6)
    ero = cv2.erode(cov.astype(np.uint8), np.ones((3, 3), np.uint8)) > 0
    gxh = cv2.Sobel(hb, cv2.CV_32F, 1, 0, ksize=3) / 8.0 / tm
    gyh = cv2.Sobel(hb, cv2.CV_32F, 0, 1, ksize=3) / 8.0 / tm
    gxh *= ero
    gyh *= ero
    n = nrm.copy()
    n[..., 0] -= gxh * n[..., 2]
    n[..., 1] += gyh * n[..., 2]                        # rows run down, v up: OpenGL +y
    n /= np.maximum(np.linalg.norm(n, axis=-1, keepdims=True), 1e-6)
    n = np.where(cov[..., None], n, nrm)

    rough = np.clip(rough, 0.05, 0.98)
    ms_out = ms.copy()
    ms_out[..., 3] = np.where(cov, 1 - rough, ms[..., 3])
    alb = np.clip(alb, 0, 1)
    pngio.write(os.path.join(a.out, name + "_BaseColor.png"), lin_to_srgb(alb), 8)
    pngio.write(os.path.join(a.out, name + "_MetallicSmoothness.png"), ms_out, 8)
    pngio.write(os.path.join(a.out, name + "_Normal.png"), n * 0.5 + 0.5, 8)

    # ------------------------------------------------------------------ report
    L = lstar(alb)
    fins = {}
    for i, p in enumerate(parts[1:], start=1):
        m = (pid == i) & cov & (st < 0.1) & (cell < 0.1)
        if m.sum() < 50:
            continue
        r = rough[m]
        fins[p] = {"finish": man["part_finish"].get(p), "Lstar_p50": round(float(np.median(L[m])), 1),
                   "rough_p5_p50_p95": [round(float(np.percentile(r, q)), 3) for q in (5, 50, 95)],
                   "rough_spread": round(float(np.percentile(r, 95) - np.percentile(r, 5)), 3)}
    rep["regions"] = fins
    thr = st > 0.6
    for side, sel in (("glove", glove), ("sleeve", sleeve)):
        tl = L[thr & sel]
        pl = L[sel & (seamc < 0.1) & (np.abs(seam_d) < 4) & (np.abs(seam_d) > 1.5)]
        if len(tl) and len(pl):
            rep["thread_minus_panel_Lstar_" + side] = round(float(np.median(tl) - np.median(pl)), 1)
    if "guard" in fins and "back" in fins:
        rep["back_minus_guard_Lstar"] = round(fins["back"]["Lstar_p50"] - fins["guard"]["Lstar_p50"], 1)
    tilt = np.degrees(np.arccos(np.clip(n[..., 2], -1, 1)))
    for side, sel in (("glove", glove), ("sleeve", sleeve)):
        rep["normal_tilt_p50_deg_" + side] = round(float(np.median(tilt[sel])), 2)
        rep["normal_tilt_under_2deg_pct_" + side] = round(100 * float((tilt[sel] < 2).mean()), 1)
    json.dump(rep, open(os.path.join(a.out, "textile_report.json"), "w"), indent=1)
    print("[textile] %s" % json.dumps(rep)[:1500])


if __name__ == "__main__":
    main()

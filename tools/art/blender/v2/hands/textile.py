"""
FPHands v2 textile pass: what a glove and a sleeve have that compose.py (written for weapon finishes)
does not draw. Runs after compose.py on its outputs.

    python3 -I textile.py <regions dir> <compose dir> --out <dir> [--seed 7]

<regions dir> is labels.py's output (masks + hand_fields.npz); <compose dir> holds compose.py's
FPHands_BaseColor / _MetallicSmoothness / _Normal. Layers, per brief.md and
docs/art/reference/Hands/materials.json:
  stitches     every seam line baked by build.py (seam_d, seam_a): 3.2 mm stitches with jittered length,
               gap and tension, in a sewn groove, needle holes between them; tone-on-tone thread (stitch_thread_coyote on
               the glove, sleeve_thread on the sleeve)
  grip print   a square waffle, 2 mm pitch, 35 % recessed cells, in the print's rectified coordinates
               (build.py: per phalanx, palm x / y), faded by its weight at joints and panel edges; worn
               thin where the weapons rub (glove contact). Relief and roughness first, albedo -7 L*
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

    # ------------------------------------------------------------------ grip print (palm and finger fronts)
    # Round 1 (review: the first cut was a 45-degree net of near-black lines laid in UV space, sheared from
    # island to island and clipped at the island borders). Now: a square waffle at 2 mm pitch in the print's
    # own rectified coordinates (build.py: along and round each phalanx, x / y on the palm), so the cells keep
    # their size and follow the finger axis; one printed panel per phalanx, faded at the joints, the panel
    # edges and the part borders by print_w (never cut at a UV border). The cells are recessed leather
    # between printed lands (glove_coyote_grip_and_magazine.jpg): about 7 L* darker, a little rougher and
    # 0.05 mm down; the lands are a touch smoother and catch the light. Most of the read is relief and
    # roughness, not ink.
    pitch_mm = 2.0
    cover = 0.35                                        # dark cell area share (brief: 30 to 40 %)
    half_c = 0.5 * np.sqrt(cover)                       # cell half side, in pitches
    if "print_u" in hf.files:
        pu, pv, pw = field("print_u"), field("print_v"), np.clip(field("print_w"), 0, 1)
    else:                                               # pragma: no cover (labels from before round 1)
        pu = pv = np.zeros((H, W), np.float32)
        pw = np.zeros((H, W), np.float32)
    # round 2: the print also runs onto the finger sides (fourchettes), as the reference glove's does, and
    # its weight is feathered 1.5 mm inside the printed regions instead of being cut by their face-constant
    # labels (the round 2 review: stepped, pasted-rectangle borders on the palm heel)
    pr = np.isin(region, ["palm", "patch", "fourchette"]) & cov
    ft = max(0.75 / float(np.median(tm[cov])), 1.0)
    pr_in = cv2.erode(pr.astype(np.uint8), np.ones((3, 3), np.uint8), iterations=int(round(ft))) > 0
    pr_soft = cv2.GaussianBlur(pr_in.astype(np.float32), (0, 0), ft) * pr
    pw = pw * pr_soft
    # the coordinates are vertex-interpolated: where one face spans two parts they jump; such texels have
    # a coordinate gradient far from 1 mm per mm and are faded too
    gu = np.hypot(*np.gradient(pu)) / np.maximum(tm, 1e-6)
    gv = np.hypot(*np.gradient(pv)) / np.maximum(tm, 1e-6)
    pw = pw * (1 - ss(1.6, 2.6, np.maximum(gu, gv)))
    pw = cv2.GaussianBlur(pw.astype(np.float32), (0, 0), 1.0)
    fu = pu / pitch_mm
    fv = pv / pitch_mm
    du, dv = np.abs(fu - np.floor(fu) - 0.5), np.abs(fv - np.floor(fv) - 0.5)
    # rounded square cells: a superellipse distance in pitches, antialiased over a texel
    dcell = (du ** 4 + dv ** 4) ** 0.25
    aa = np.maximum(tm / pitch_mm, 1e-3)
    cell = np.clip(0.5 + (half_c * 1.08 - dcell) / aa, 0, 1)
    worn = ss(0.25, 0.9, contact[..., 0] + contact[..., 1] + 0.6 * contact[..., 2]) * noise((H, W), 10, a.seed + 3)
    k = cell * pw * (1 - 0.6 * worn)
    land = (1 - cell) * pw
    pf = W8.get("print", "glove_grip_print_coyote")
    # round 2: the relief is 0.22 mm (was 0.09: gone at phone scale, review) on a softened cell profile, so
    # the lands catch the key light; the ink is 0.85 of the print colour (cells about 5.5 L* under the
    # lands, brief: 6 or less)
    alb = alb * (1 - 0.85 * k[..., None]) + rgb(pf) * (1 + 0.10 * broad[..., None]) * 0.85 * k[..., None]
    rough = rough + 0.07 * k - 0.05 * land
    cell_soft = np.clip(0.5 + (half_c * 1.08 - dcell) / np.maximum(aa, 0.12), 0, 1)
    height += -0.22 * cell_soft * pw * (1 - 0.6 * worn)
    Lp = lstar(np.clip(alb, 0, 1))
    full = pw > 0.9
    if (full & (k > 0.8)).any() and (full & (land > 0.9)).any():
        rep["grip_print_cell_minus_land_Lstar"] = round(float(np.median(Lp[full & (k > 0.8)]) - np.median(Lp[full & (land > 0.9)])), 1)
    rep["grip_print_cover_pct"] = round(100 * float(k[pw > 0.9].mean()), 1) if (pw > 0.9).any() else 0.0
    rep["grip_print_pitch_mm"] = pitch_mm
    cell = k                                            # the report leaves the print out of the panel medians

    # ------------------------------------------------------------------ ripstop (sleeve)
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    rs = sleeve & (region != "sleeve_tab")
    sp = 5.5 / tm
    gx = np.abs(((xx / sp) % 1.0) - 0.5) * sp * tm      # mm to the grid line (lines at cell centres)
    gy = np.abs(((yy / sp) % 1.0) - 0.5) * sp * tm
    line = np.maximum(1 - ss(0.15, 0.32, gx), 1 - ss(0.15, 0.32, gy)) * rs
    alb *= (1 + 0.04 * line)[..., None]
    rough -= 0.03 * line
    height += 0.03 * line

    # ------------------------------------------------------------------ abrasion and scuffs
    # round 1: abrasion follows the broad form (curvature blurred over about 1.5 mm), not the rims of the
    # embossed pad outlines and bars, which otherwise came out as pale printed rings ("stickers")
    sig = max(1.5 / float(np.median(tm[cov])), 1.0)
    curvb = cv2.GaussianBlur(curv.astype(np.float32), (0, 0), sig)
    convex = ss(0.05, 0.4, curvb[..., 1]) * ss(0.0, 0.3, curvb[..., 0] + 0.1)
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
    # round 2: the fingertips are no longer polished on top of the leather's own smoothness (with the
    # paler leather it made a bright disc on every tip, the review's 'stickers')
    pol = np.clip(touch * 1.4, 0, 1) * lea * (0.5 + 0.5 * noise((H, W), 20, a.seed + 7))
    rough -= 0.08 * pol
    alb *= (1 - 0.06 * pol)[..., None]

    # ------------------------------------------------------------------ grime: creases, seams, gaps, cuff edge
    cav = 1 - np.clip(0.6 * ao[..., 0] + 0.4 * ao[..., 1], 0, 1)
    seamc = (1 - ss(0.3, 1.4, np.abs(seam_d))) * (glove | sleeve)
    gr = np.clip(ss(0.05, 0.35, cav) + 0.35 * seamc, 0, 1) * (0.5 + 0.5 * noise((H, W), 16, a.seed + 8))
    gr *= (glove | sleeve)
    alb *= (1 - 0.18 * gr)[..., None]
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
    # round 1: the folds' crowns sun- and wash-faded, the troughs a touch darker (curvature of the high)
    crown = ss(0.02, 0.25, curv[..., 1]) * sleeve
    trough = ss(0.02, 0.25, -curv[..., 1]) * sleeve
    alb *= (1 + 0.10 * crown - 0.06 * trough)[..., None]
    rough += 0.03 * crown

    # ------------------------------------------------------------------ region borders, antialiased
    # round 2: the regions come from face-constant labels at one texel per sample, so a border between two
    # finishes stepped by about 1 mm (review nit); a narrow band along every border is blended with its
    # blur (the floaters' outlines are real edges in the normal map and keep theirs)
    fid = mask("finish_id.png").astype(np.int32)
    edge = (cv2.dilate(fid.astype(np.uint8), np.ones((3, 3), np.uint8)) != cv2.erode(fid.astype(np.uint8), np.ones((3, 3), np.uint8))) & cov
    # sized in mm, not texels (sigma 1 texel at 2048): at 1K a texel-sized band covered twice the area and
    # took 0.6 L* out of the narrow pad and rib panels
    sg = max(0.5, edge.shape[0] / 2048.0)
    band = cv2.GaussianBlur(edge.astype(np.float32), (0, 0), sg)
    band = np.clip(band * 2.0, 0, 1) * cov
    covf = cov.astype(np.float32)
    ab = cv2.GaussianBlur((alb * covf[..., None]).astype(np.float32), (0, 0), sg) / np.maximum(cv2.GaussianBlur(covf, (0, 0), sg), 1e-4)[..., None]
    alb = alb * (1 - band[..., None]) + ab * band[..., None]
    rb_ = cv2.GaussianBlur((rough * covf).astype(np.float32), (0, 0), sg) / np.maximum(cv2.GaussianBlur(covf, (0, 0), sg), 1e-4)
    rough = rough * (1 - band) + rb_ * band

    # ------------------------------------------------------------------ tip wrap: the same value as the back
    # round 2 (review: elliptical stickers on the tips): the wrap's leather takes the back panel's albedo
    # (within 1 L*, its hue kept) and the rough end of the leather range, so the wrap reads by its seam's
    # relief, not as a paler cap
    tw_m = (region == "tipwrap") & cov
    bk_m = (region == "back") & cov
    if tw_m.any() and bk_m.any():
        Lnow = lstar(np.clip(alb, 0, 1))
        dl = float(np.median(Lnow[tw_m]) - np.median(Lnow[bk_m]) - 1.0)
        # L* ~ 116 Y^(1/3): scale the albedo by ((L - dl + 16) / (L + 16))^3
        fac = ((np.median(Lnow[tw_m]) - dl + 16.0) / (np.median(Lnow[tw_m]) + 16.0)) ** 3
        alb = np.where(tw_m[..., None], alb * fac, alb)
        rough = np.where(tw_m, np.maximum(rough, 0.68), rough)
        rep["tipwrap_minus_back_Lstar"] = round(float(np.median(lstar(np.clip(alb, 0, 1))[tw_m]) - np.median(Lnow[bk_m])), 1)

    # ------------------------------------------------------------------ stitches (last: thread over all)
    th = W8.get("threads", {})
    t_rgb = np.where(sleeve[..., None], rgb(th.get("sleeve", "sleeve_thread")), rgb(th.get("glove", "stitch_thread_coyote")))
    # round 1: stitches jitter in length, gap and tension (a hash per stitch), sit in a sewn groove and stay
    # tone on tone (+3 to +6 L* on the glove): no evenly dashed white lines
    pitch_mm = 3.2
    q = seam_a / pitch_mm
    nst = np.floor(q)
    ph = q - nst

    def hash1(nn, salt):
        x = np.sin(nn * 12.9898 + salt * 78.233) * 43758.5453
        return x - np.floor(x)
    a0 = 0.06 + 0.10 * hash1(nst, 1.0)
    a1 = 0.80 + 0.10 * hash1(nst, 2.0)
    tw = 0.20 + 0.08 * hash1(nst, 3.0)                 # thread half width (mm): tension
    along = ss(a0, a0 + 0.10, ph) * (1 - ss(a1 - 0.10, a1, ph))
    across = 1 - ss(0.5 * tw, tw, np.abs(seam_d))
    st = across * along * (glove | sleeve) * (np.abs(seam_d) < 1.0)
    holes = (1 - ss(0.0, 0.08, np.minimum(ph, 1 - ph))) * across
    tcol = t_rgb * (0.92 + 0.12 * along * (0.8 + 0.4 * hash1(nst, 4.0)))[..., None] * (1 - 0.15 * gr)[..., None]
    # round 2: the tip wrap's seam is relief only (no thread colour: the review's outlined discs), and the
    # sleeve's thread is lifted 8 % with a shallower groove and no needle holes: its -1.6 L* in the map
    # rendered as black dashes once the groove's shading and occlusion added to it
    near_tip = cv2.dilate(((region == "tipwrap") & cov).astype(np.uint8), np.ones((3, 3), np.uint8),
                          iterations=max(int(round(1.5 / float(np.median(tm[cov])))), 1)) > 0
    st_col = st * ~near_tip
    tcol = tcol * np.where(sleeve, 1.08, 1.0)[..., None]
    alb = alb * (1 - 0.85 * st_col[..., None]) + tcol * 0.85 * st_col[..., None]
    rough = rough * (1 - st) + 0.72 * st
    groove_ch = (1 - ss(0.25, 0.75, np.abs(seam_d))) * (glove | sleeve)
    gdep = np.where(sleeve, 0.03, 0.06)
    height += (0.10 * st * np.sqrt(np.clip(1 - (np.abs(seam_d) / 0.25) ** 2, 0, 1) + 0.2) - gdep * groove_ch
               - 0.05 * holes * glove)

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

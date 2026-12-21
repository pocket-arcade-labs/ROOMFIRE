"""
WaspVK9 v2: side outlines of the parts whose silhouette the reference pack traced, cut from
docs/art/reference/WaspVK9/silhouette_side.png (art pipeline v2, Phase B task B2).

    python3 -I tools/art/blender/v2/wasp/trace_outlines.py [--out tools/art/blender/v2/wasp/outlines.json]
        [--check DIR]

The side mask is the whole pistol seen from the right (slide, frame, hammer, trigger, floorplate,
lanyard loop as one silhouette). Each part's outline is the mask inside a REGION polygon drawn by
hand from the rectified DoD photo (the regions only decide where one part ends and the next begins:
the slide's rear face, the hammer's lower edge, the trigger's root, the floorplate's top), so every
outline follows the traced silhouette to the pixel and the parts tile it without gaps.

The mask (0.2 mm per pixel) is smoothed with a Gaussian of 0.6 px, upsampled 5x and cut at 0.5, the
contours are traced (holes kept: the trigger guard opening, the lanyard ring) and simplified with
Douglas-Peucker at two tolerances: "hi" 0.04 mm for the high poly's source and "lo" 0.2 mm for the low
poly. Output (mm, the pack frame: X forward from the backstrap heel, Z up from the bore):
    {"parts": {"<part>": {"hi": [[outer], [hole], ...], "lo": [...]}}, "regions": {...}, ...}
Deterministic: same mask, same file. --check DIR writes an overlay of the outlines on the mask.

numpy and OpenCV (cv2) only; the Blender builder (build.py) reads the JSON and needs neither.
"""
import argparse
import json
import os
import sys

import cv2
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", "..", "..", ".."))
PACK = os.path.join(REPO, "docs", "art", "reference", "WaspVK9")
UP = 5                       # supersampling of the mask
SIGMA_PX = 0.6               # smoothing of the 0.2 mm pixel steps (0.12 mm)
TOL = {"hi": 0.04, "lo": 0.2}

# Slide rear face, bottom to top (the hammer and the frame's hammer ears sit behind it). Rectified DoD
# photo: lower corner (19.4, -13.9), face leaning forward to (24.3, -2.0), then the curved top corner
# behind the lever drum to the flat top at X 34.5.
SLIDE_REAR = [(19.4, -13.9), (21.1, -9.6), (24.3, -2.0), (26.4, 3.0), (28.8, 6.0), (31.6, 8.0), (34.5, 9.62)]
SLIDE_TOP = 9.62             # the sights stand above it and are their own solids
FRAME_EAR_TOP = -9.6         # top of the frame's ears either side of the hammer (photo: notch at Z -10)
FLOOR_TOP = -116.4           # frame bottom / floorplate top (pack frame_bottom_Z)
LANYARD_X = 13.8             # the loop ends where the floorplate begins

REGIONS = {
    # everything above the slide's bottom between its rear face and its front face, below its top
    "slide": SLIDE_REAR + [(208.2, SLIDE_TOP), (208.2, -13.9)],
    # the barrel's muzzle ahead of the slide (the open top's barrel comes from the lathe, not the mask)
    "barrel": [(208.2, -12.0), (230.0, -12.0), (230.0, 12.0), (208.2, 12.0)],
    # hammer: behind the slide's rear face, above the frame's ears
    "hammer": [(-10.0, FRAME_EAR_TOP), (21.1, FRAME_EAR_TOP)] + SLIDE_REAR[2:] + [(31.6, 30.0), (-10.0, 30.0)],
    # trigger blade below the top of the guard opening (Z -33.9 over the blade's root, X 85..95.2)
    "trigger": [(84.4, -33.85), (97.5, -33.85), (110.0, -55.0), (108.5, -60.3), (99.0, -60.3), (83.0, -42.0), (84.4, -36.0)],
    "floorplate": [(LANYARD_X, FLOOR_TOP), (70.0, FLOOR_TOP), (70.0, -140.0), (LANYARD_X, -140.0)],
    "lanyard": [(-10.0, FLOOR_TOP - 0.3), (LANYARD_X, FLOOR_TOP - 0.3), (LANYARD_X, -140.0), (-10.0, -140.0)],
}
# the frame is the rest: the mask minus every other region (and the sights above the slide top)
FRAME_EXCLUDE = ["slide", "barrel", "hammer", "trigger", "floorplate", "lanyard"]


def load_mask():
    meta = json.load(open(os.path.join(PACK, "dimensions.json")))["masks"]["side"]
    m = cv2.imread(os.path.join(PACK, meta["file"]), cv2.IMREAD_GRAYSCALE)
    assert m is not None, "no side mask"
    return (m > 127).astype(np.float32), meta


def to_px(meta, pts):
    """mm (X, Z) -> supersampled pixel coordinates (u, v) of pixel corners."""
    mpp = meta["mm_per_px"] / UP
    p = np.asarray(pts, float)
    return np.stack([(p[:, 0] - meta["X0"]) / mpp, (meta["Z1"] - p[:, 1]) / mpp], 1)


def to_mm(meta, px):
    mpp = meta["mm_per_px"] / UP
    p = np.asarray(px, float)
    return np.stack([meta["X0"] + p[:, 0] * mpp, meta["Z1"] - p[:, 1] * mpp], 1)


def raster(meta, shape, poly):
    img = np.zeros(shape, np.uint8)
    q = np.round(to_px(meta, poly) * 16).astype(np.int32)        # 4 bits of sub-pixel precision
    cv2.fillPoly(img, [q], 1, lineType=cv2.LINE_8, shift=4)
    return img.astype(bool)


def dp(pts, tol):
    """Douglas-Peucker on a closed ring (numpy), keeping the two points farthest apart as anchors."""
    p = np.asarray(pts, float)
    if len(p) < 5:
        return p
    i0 = 0
    i1 = int(np.argmax(((p - p[0]) ** 2).sum(1)))

    def rec(a, b):
        idx = np.arange(a, b + 1) % len(p) if b >= a else None
        seg = p[idx]
        s, e = seg[0], seg[-1]
        d = e - s
        n = np.hypot(*d)
        if n < 1e-12:
            dist = np.hypot(*(seg - s).T)
        else:
            dist = np.abs(d[0] * (seg[:, 1] - s[1]) - d[1] * (seg[:, 0] - s[0])) / n
        k = int(np.argmax(dist))
        if dist[k] > tol and 0 < k < len(seg) - 1:
            return rec(a, a + k)[:-1] + rec(a + k, b)
        return [a, b]

    keep = rec(i0, i1)[:-1] + rec(i1, len(p))[:-1]
    return p[[k % len(p) for k in keep]]


def contours(meta, sel):
    """Rings (outer first, then its holes) of a boolean supersampled image, mm, outer CCW (Z up)."""
    cs, hier = cv2.findContours(sel.astype(np.uint8), cv2.RETR_CCOMP, cv2.CHAIN_APPROX_NONE)
    if not cs:
        return []
    out = []
    hier = hier[0]
    for i, c in enumerate(cs):
        if hier[i][3] != -1:
            continue                                   # a hole: added with its parent
        area = cv2.contourArea(c) * (meta["mm_per_px"] / UP) ** 2
        if area < 2.0:
            continue                                   # specks where two regions meet
        rings = [c]
        j = hier[i][2]
        while j != -1:
            if cv2.contourArea(cs[j]) * (meta["mm_per_px"] / UP) ** 2 > 2.0:
                rings.append(cs[j])
            j = hier[j][0]
        out.append([to_mm(meta, r[:, 0, :].astype(float) + 0.5) for r in rings])
    return out


def ccw(p, want_ccw=True):
    a = 0.5 * float(np.sum(p[:, 0] * np.roll(p[:, 1], -1) - np.roll(p[:, 0], -1) * p[:, 1]))
    return p if (a > 0) == want_ccw else p[::-1]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=os.path.join(HERE, "outlines.json"))
    ap.add_argument("--check", default=None)
    a = ap.parse_args()
    m, meta = load_mask()
    m = cv2.GaussianBlur(m, (0, 0), SIGMA_PX)
    big = cv2.resize(m, (m.shape[1] * UP, m.shape[0] * UP), interpolation=cv2.INTER_LINEAR) > 0.5
    regions = {k: raster(meta, big.shape, v) for k, v in REGIONS.items()}
    above = raster(meta, big.shape, [(-10, SLIDE_TOP), (240, SLIDE_TOP), (240, 40), (-10, 40)])
    sel = {k: big & regions[k] for k in REGIONS}
    sel["frame"] = big & ~np.logical_or.reduce([regions[k] for k in FRAME_EXCLUDE]) & ~above
    sel["slide"] &= ~above
    parts = {}
    for k in ("frame", "slide", "hammer", "trigger", "floorplate", "lanyard", "barrel"):
        cs = contours(meta, sel[k])
        cs.sort(key=lambda rings: -abs(cv2.contourArea(np.asarray(rings[0], np.float32))))
        if not cs:
            raise SystemExit("no outline for %s" % k)
        rings = cs[0]
        parts[k] = {}
        for lvl, tol in TOL.items():
            rr = [ccw(dp(r, tol), i == 0) for i, r in enumerate(rings)]
            parts[k][lvl] = [[[round(float(x), 3), round(float(z), 3)] for x, z in r] for r in rr]
        parts[k]["area_mm2"] = round(float(sel[k].sum()) * (meta["mm_per_px"] / UP) ** 2, 1)
        parts[k]["bbox"] = [round(float(v), 2) for v in (*np.min(rings[0], 0), *np.max(rings[0], 0))]
        print(k, "rings", len(rings), "points hi", [len(r) for r in parts[k]["hi"]], "lo", [len(r) for r in parts[k]["lo"]],
              "bbox", parts[k]["bbox"], "area", parts[k]["area_mm2"])
    doc = {"about": "WaspVK9 v2 side outlines from the reference pack's side mask (trace_outlines.py); mm, pack frame "
                    "(X forward from the backstrap heel, Z up from the bore). Rings: the outer (counter-clockwise) then its "
                    "holes (clockwise).",
           "source": "docs/art/reference/WaspVK9/silhouette_side.png", "smooth_px": SIGMA_PX, "supersample": UP,
           "tolerance_mm": TOL, "regions": {k: [list(p) for p in v] for k, v in REGIONS.items()},
           "slide_rear": [list(p) for p in SLIDE_REAR], "slide_top": SLIDE_TOP, "frame_ear_top": FRAME_EAR_TOP,
           "floor_top": FLOOR_TOP, "parts": parts}
    with open(a.out, "w") as f:
        json.dump(doc, f, indent=None, separators=(",", ":"))
        f.write("\n")
    print("wrote", a.out)
    if a.check:
        os.makedirs(a.check, exist_ok=True)
        base = cv2.imread(os.path.join(PACK, meta["file"]), cv2.IMREAD_GRAYSCALE)
        k = 4
        img = cv2.cvtColor(cv2.resize(base, (base.shape[1] * k, base.shape[0] * k), interpolation=cv2.INTER_NEAREST),
                           cv2.COLOR_GRAY2BGR) // 3
        cols = {"frame": (0, 200, 255), "slide": (255, 160, 0), "hammer": (0, 255, 0), "trigger": (255, 0, 255),
                "floorplate": (0, 0, 255), "lanyard": (255, 255, 0), "barrel": (200, 200, 200)}
        for name, rec in parts.items():
            for r in rec["lo"]:
                q = to_px(meta, r) / UP * k
                cv2.polylines(img, [np.round(q * 4).astype(np.int32)], True, cols[name], 1, cv2.LINE_AA, shift=2)
        cv2.imwrite(os.path.join(a.check, "outlines_check.png"), img)


if __name__ == "__main__":
    sys.exit(main())

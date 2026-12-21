"""
Texture composer for the art pipeline v2 (plan B1; weapon-art.md "Proposed pipeline" step 4): the
three shipped maps of a weapon (BaseColor, MetallicSmoothness, Normal) composed in numpy from the
mask bakes of tools/art/blender/bake_masks.py and the measured finish table
tools/art/texture/finishes.json. No Blender: it runs beside the two Blender slots.

    python3 compose.py <masks dir> <asset config.json> --out <dir> [--seed N]
        [--finishes tools/art/texture/finishes.json] [--library tools/art/texture/library.json]
        [--cc0 <cache dir> (default $ROOMFIRE_CC0)] [--layers base,micro,scratch,wear,polish,
        carbon,oil,dust,smudge,markings] [--micro map|shader] [--debug] [--report out.json]

Every layer is driven by a mask that means something, never by noise over the whole gun. Noise only
shapes a layer inside its mask (chips inside the edge-and-contact zone, soot grain inside the port's
reach), and all of it lives in the model frame (mm), so it is continuous across UV seams and its size
is physical:
  base     each part's finish from the table (albedo or metal F0, roughness), with the part's batch
           shift (finishes.json weapons.<name>.parts: "batch B: luminance x1.05, R-B +0.002") and
           finish zones from the config (the bolt face in bare steel on a phosphate carrier).
  micro    the finish's CC0 micro sources (library.json; fetched by fetch_cc0.py): the displacement,
           high-passed and laid triplanar at its detail_tile scale, band-limited to the texel, as a
           height whose strength is set so the finish meets the low end of its hp_tilt target; the
           roughness source high-passed, its p10 / p90 at the finish's roughness_detail_amp (low end
           everywhere, high end under the hands). --micro shader leaves the micro normal to the
           shader's tiling detail normal (MetallicSmoothness.B) and keeps only the roughness breakup.
  scratch  directional micro-scratches, mostly along each part's axis (config compose.axes, default
           the bore) with shorter drags at 20 to 25 degrees, tapered, of varied length. Only where
           things drag: exposed faces looking sideways or down (slings, pouches, holsters) in drag
           patches, the hand contact and the rub zones; the drag mask sets the line density. One line
           in five cuts the coating (towards the finish's wear metal at its scratches percentage),
           the rest only burnish it; polymer scuffs; rub lines in the direction of travel on oiled
           parts.
  wear     chipped edge wear: blobs that start at a convex edge (bake edge distance, or high
           curvature on rounded edges) and reach a noisy depth up to the finish's band into the face;
           chip shapes of about 2 mm inside clusters of about 8 mm, weighted by where it rubs (hand
           contact from HandPoses.json, config rub zones, a little exposure), rare on the faces that
           look back at the shooter (sheltered, and the sight picture). The chipped area is the
           middle of the finish's edge_wear coverage_pct (lowered towards its low end when the zones
           below cannot hold their share), solved by bisection in two budgets: the
           table's in_contact_or_rub_mask_min_pct plus 10 points inside the contact-or-rub zones, the
           rest outside, so most of an edge stays intact (no outline). Chips show the substrate (bare
           aluminium under anodising, bare steel under phosphate) with a grimier floor, 0.03 mm deep.
  polish   handling polish and polymer burnish under the hands (contact), and burnish on edges.
  carbon   soot from config carbon zones (ejection port, bolt face, muzzle), falling off with
           distance, denser in recesses and concave corners, in soft patches of a few mm.
  oil      wet film near moving parts (config oil zones), in the recesses.
  dust     recesses (mid-radius occlusion) x up-facing (model +y) x concave edges; a side face's
           recess keeps only a trace; wiped where the hands hold.
  smudge   fingerprint smudges (ridged ovals) inside the hand-contact zones: roughness only.
  markings function markings and invented non-brand codes (config compose.markings), engraved:
           normal relief, the coating unbroken, a little darker and rougher in the cut.
Outputs (in --out, named <name>_*.png, all the size of the masks):
  <name>_BaseColor.png          RGB, sRGB-encoded
  <name>_MetallicSmoothness.png RGBA: R metallic, G occlusion, B detail-mask id, A smoothness
  <name>_Normal.png             RGB tangent space, OpenGL (+y), the high bake with the composed
                                detail on top (reoriented normal mapping)
  compose_report.json           per finish: medians of albedo (L*), roughness and metallic, wear and
                                contact shares, hp_tilt; the finish table's contrast pairs on the
                                composed medians; texture memory at ASTC; timings
The detail-mask id in MetallicSmoothness.B picks the shader's tiling detail normal (plan B1; read by
the RoomfireWeapon shader once it samples it on every tier): 0 none, 1/3 grain (bead-blast anodise,
bare metal), 2/3 skin (moulded polymer, stipple), 1 grit (phosphate). Four levels 0.33 apart survive
ASTC. Gutters are filled from the nearest covered texel, so mips do not bleed black.

Asset config: the bake config (bake_masks.py) with a "compose" section:
  {"seed": 7, "axes": {"default": [0, 0, 1], "magazine": [0, -0.96, 0.28]},
   "zones":   [{"finish": "bare_steel", "a": [x,y,z], "b": [x,y,z], "radius_mm": 4, "parts": ["bolt_carrier"]}],
   "carbon":  [{"name": "ejection port", "a": [..], "b": [..], "radius_mm": 20, "strength": 1.0}],
   "oil":     [{"name": "bolt", "a": [..], "b": [..], "radius_mm": 25, "strength": 0.6}],
   "rub":     [{"name": "magazine well mouth", "a": [..], "b": [..], "radius_mm": 10, "strength": 0.8},
               {"name": "selector, worked by the thumb", "parts": ["selector"], "strength": 0.7}],
   "markings": [{"text": "SAFE", "center": [x,y,z], "right": [..], "up": [..], "height_mm": 2.2,
                 "depth_mm": 0.05, "parts": ["receiver_lower"], "reach_mm": 3}],
   "font": "Assets/Roomfire/Fonts/Saira/Saira-Medium.ttf",
   "shelter_toward": [0, 0, -1]}                  # faces looking this way chip rarely (default: against axes.default)
Points are model frame mm (Unity: x right, y up, z forward, origin on the trigger blade). Text on the
weapon's left side (-x) reads with right [0, 0, -1] and up [0, 1, 0]; on the right side, right [0, 0, 1].
"""
import argparse
import json
import math
import os
import re
import sys
import time

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
sys.path.insert(0, HERE)
import pngio  # noqa: E402

try:
    import cv2
except ImportError:  # pragma: no cover - the composer needs OpenCV for resampling and blurs
    cv2 = None

LAYERS = ["base", "micro", "scratch", "wear", "polish", "carbon", "oil", "dust", "smudge", "markings"]
DETAIL_CLASS = {"plastered_wall_03": 1, "brushed_concrete_03": 1, "linoleum_brown": 2, "white_stucco": 2,
                "rubberized_track": 3, "leather_white": 2, "leather_red_02": 2, "bi_stretch": 2,
                "scuba_suede": 2, "stretch_poplin": 2, "cotton_jersey": 2, "walnut_veneer": 2,
                "european_walnut_veneer_04": 2}
TIMES = {}


def rp(p):
    """A config path: environment variables expanded ($VAR, ${VAR}), then relative to the repository."""
    p = os.path.expanduser(os.path.expandvars(p))
    return p if os.path.isabs(p) else os.path.join(REPO, p)


class Timer:
    def __init__(self, key):
        self.key = key

    def __enter__(self):
        self.t = time.time()

    def __exit__(self, *exc):
        TIMES[self.key] = round(TIMES.get(self.key, 0.0) + time.time() - self.t, 2)


def log(*a):
    print("[compose]", "%6.1fs" % (time.time() - T0), *a, flush=True)


# ============================================================================= colour helpers

LUMA = np.array([0.2126, 0.7152, 0.0722], np.float32)


def lstar(y):
    y = np.asarray(y, np.float64)
    return np.where(y > 0.008856, 116 * np.cbrt(y) - 16, 903.3 * y)


def lab(rgb):
    """CIELAB of linear sRGB (D65)."""
    m = np.array([[0.4124, 0.3576, 0.1805], [0.2126, 0.7152, 0.0722], [0.0193, 0.1192, 0.9505]])
    xyz = np.asarray(rgb, np.float64) @ m.T / np.array([0.95047, 1.0, 1.08883])
    f = np.where(xyz > 0.008856, np.cbrt(xyz), 7.787 * xyz + 16 / 116)
    return np.stack([116 * f[..., 1] - 16, 500 * (f[..., 0] - f[..., 1]), 200 * (f[..., 1] - f[..., 2])], -1)


def to_srgb(c):
    c = np.clip(c, 0, 1)
    return np.where(c <= 0.0031308, 12.92 * c, 1.055 * np.power(c, 1 / 2.4) - 0.055)


def smoothstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)


# ============================================================================= noise (model frame, mm)

def _hash(*ints, seed=0):
    h = np.uint64(seed * 0x9E3779B1 + 0x85EBCA6B)
    for i, k in enumerate(ints):
        h = h ^ (k.astype(np.int64).astype(np.uint64) * np.uint64((0x27D4EB2F, 0x165667B1, 0xD3A2646C)[i % 3]))
        h = (h ^ (h >> np.uint64(15))) * np.uint64(0x2C1B3C6D)
        h = h & np.uint64(0xFFFFFFFF)
    h = (h ^ (h >> np.uint64(12))) * np.uint64(0x297A2D39)
    h = h & np.uint64(0xFFFFFFFF)
    h = h ^ (h >> np.uint64(15))
    return (h & np.uint64(0xFFFFFF)).astype(np.float32) / np.float32(0xFFFFFF)


def _fade(t):
    return t * t * t * (t * (t * 6 - 15) + 10)


def vnoise3(p, seed=0):
    """Value noise in 0..1 at points p (n, 3), unit lattice."""
    i = np.floor(p)
    f = (p - i).astype(np.float32)
    i = i.astype(np.int64)
    u = _fade(f)
    out = np.zeros(len(p), np.float32)
    for dx in (0, 1):
        wx = u[:, 0] if dx else 1 - u[:, 0]
        for dy in (0, 1):
            wy = u[:, 1] if dy else 1 - u[:, 1]
            for dz in (0, 1):
                wz = u[:, 2] if dz else 1 - u[:, 2]
                out += wx * wy * wz * _hash(i[:, 0] + dx, i[:, 1] + dy, i[:, 2] + dz, seed=seed)
    return out


def vnoise2(x, y, seed=0):
    ix, iy = np.floor(x), np.floor(y)
    fx, fy = _fade((x - ix).astype(np.float32)), _fade((y - iy).astype(np.float32))
    ix, iy = ix.astype(np.int64), iy.astype(np.int64)
    a = _hash(ix, iy, seed=seed)
    b = _hash(ix + 1, iy, seed=seed)
    c = _hash(ix, iy + 1, seed=seed)
    d = _hash(ix + 1, iy + 1, seed=seed)
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy


def fbm3(p, octaves=4, seed=0, lac=2.03, gain=0.5):
    out = np.zeros(len(p), np.float32)
    amp, norm, q = 1.0, 0.0, p
    for o in range(octaves):
        out += amp * vnoise3(q, seed + 17 * o)
        norm += amp
        amp *= gain
        q = q * lac + 13.7
    return out / norm


def warped(p, scale_mm, warp_mm, seed, octaves=4):
    """Domain-warped fbm (0..1) at feature size scale_mm, warped by up to warp_mm."""
    q = p / scale_mm
    w = np.stack([fbm3(p / (2.5 * scale_mm), 2, seed + 101 + k) for k in range(3)], 1) - 0.5
    return fbm3(q + w * (2 * warp_mm / scale_mm), octaves, seed)


# ============================================================================= island-aware image ops

class Grid:
    """The masks' texel grid: coverage, islands and the gradient helpers that never cross a seam."""

    def __init__(self, cov, isl, texel_mm):
        self.cov, self.isl, self.tmm = cov, isl, texel_mm
        self.h, self.w = cov.shape

    def _sh(self, a, dy, dx):
        out = np.zeros_like(a)
        h, w = a.shape[:2]
        ys, yd = (slice(dy, h), slice(0, h - dy)) if dy >= 0 else (slice(0, h + dy), slice(-dy, h))
        xs, xd = (slice(dx, w), slice(0, w - dx)) if dx >= 0 else (slice(0, w + dx), slice(-dx, w))
        out[yd, xd] = a[ys, xs]
        return out

    def grad(self, f):
        """d f / d u and d f / d v per texel (v up: the row above), island-aware central differences."""
        out = []
        for dy, dx, sign in ((0, 1, 1.0), (-1, 0, 1.0)):
            fa, fb = self._sh(f, dy, dx), self._sh(f, -dy, -dx)
            ia, ib = self._sh(self.isl, dy, dx), self._sh(self.isl, -dy, -dx)
            va, vb = self.cov & (ia == self.isl), self.cov & (ib == self.isl)
            d = np.where(va & vb, (fa - fb) * 0.5, np.where(va, fa - f, np.where(vb, f - fb, 0.0)))
            out.append((d * sign).astype(np.float32))
        return out

    def blur(self, f, sigma_px):
        """Normalised Gaussian blur over covered texels (leaks only across gutters narrower than the
        kernel; fine for the report's 1 mm local mean)."""
        k = int(max(3, round(sigma_px * 3)) * 2 + 1)
        m = self.cov.astype(np.float32)
        num = cv2.GaussianBlur(f * m[..., None] if f.ndim == 3 else f * m, (k, k), sigma_px)
        den = cv2.GaussianBlur(m, (k, k), sigma_px)
        den = np.maximum(den, 1e-6)
        return num / (den[..., None] if f.ndim == 3 else den)

    def fill(self, a):
        """Gutters take the value of the nearest covered texel."""
        if not hasattr(self, "_near"):
            src = (~self.cov).astype(np.uint8)
            _, lab = cv2.distanceTransformWithLabels(src, cv2.DIST_L2, 5, labelType=cv2.DIST_LABEL_PIXEL)
            zy, zx = np.nonzero(src == 0)
            # every covered (zero) texel has its own label; map each label back to its texel
            ly = np.zeros(lab.max() + 1, np.int64)
            lx = np.zeros(lab.max() + 1, np.int64)
            ly[lab[zy, zx]] = zy
            lx[lab[zy, zx]] = zx
            self._near = (ly[lab], lx[lab])
        return a[self._near]


# ============================================================================= sources (CC0 library)

class Source:
    """One CC0 height or roughness map, high-passed to unit deviation, as a Gaussian pyramid for
    band-limited triplanar sampling at a physical scale (mm per source pixel)."""

    def __init__(self, path, mm_per_px, highpass_px=8.0, levels=7):
        img = pngio.read(path) if path.endswith(".png") else cv2.imread(path, cv2.IMREAD_UNCHANGED)
        if img.ndim == 3:
            img = img[:, :, 0]
        a = img.astype(np.float32) / (65535.0 if img.dtype == np.uint16 else 255.0)
        lo = cv2.GaussianBlur(a, (0, 0), highpass_px, borderType=cv2.BORDER_REFLECT)
        hp = a - lo
        hp /= max(float(hp.std()), 1e-6)
        self.mm = mm_per_px
        self.pyr = [hp]
        for _ in range(levels - 1):
            self.pyr.append(cv2.pyrDown(self.pyr[-1], borderType=cv2.BORDER_REFLECT))
        # pyrDown halves the deviation of fine noise; keep each level's own contrast
        self.size = hp.shape[::-1]

    def sample(self, x_mm, y_mm, texel_mm):
        """Band-limited sample at surface coordinates (mm) with the texel footprint texel_mm."""
        lev = np.clip(np.log2(np.maximum(texel_mm, 1e-6) / self.mm), 0, len(self.pyr) - 1.001)
        l0 = np.floor(lev).astype(np.int32)
        fr = (lev - l0).astype(np.float32)
        out = np.zeros(len(x_mm), np.float32)
        for L in np.unique(l0):
            s = l0 == L
            for k, wgt in ((L, 1 - fr[s]), (L + 1, fr[s])):
                img = self.pyr[min(k, len(self.pyr) - 1)]
                h, w = img.shape
                sc = 2.0 ** min(k, len(self.pyr) - 1)
                u = np.mod(x_mm[s] / (self.mm * sc), w).astype(np.float32)
                v = np.mod(y_mm[s] / (self.mm * sc), h).astype(np.float32)
                val = remap_points(img, u, v)
                out[s] += wgt * val
        return out


def remap_points(img, u, v, border=None, value=0.0):
    """Bilinear samples of img at pixel coordinates (u, v): cv2.remap over a point list, laid out as rows
    of 4096 because remap's maps must stay under 32767 in each dimension."""
    n = len(u)
    if not n:
        return np.zeros(0, np.float32)
    cols = 4096
    rows = -(-n // cols)
    uu = np.zeros(rows * cols, np.float32)
    vv = np.zeros(rows * cols, np.float32)
    uu[:n] = u
    vv[:n] = v
    out = cv2.remap(img, uu.reshape(rows, cols), vv.reshape(rows, cols), cv2.INTER_LINEAR,
                    borderMode=cv2.BORDER_WRAP if border is None else border, borderValue=value)
    return out.reshape(-1)[:n]


def triplanar(src, p, n, texel_mm, scale, seed):
    """Height from a source laid on the three model planes, blended by the normal (sharp weights)."""
    w = np.abs(n) ** 4
    w /= np.maximum(w.sum(1, keepdims=True), 1e-6)
    rng = np.random.RandomState(seed)
    off = rng.uniform(0, 500, (3, 2))
    out = np.zeros(len(p), np.float32)
    for ax, (i, j) in enumerate(((2, 1), (0, 2), (0, 1))):
        m = w[:, ax] > 0.01
        if m.any():
            out[m] += w[m, ax] * src.sample(p[m, i] * scale + off[ax, 0], p[m, j] * scale + off[ax, 1], texel_mm[m] * scale)
    return out


# ============================================================================= composer


def parse_batch(text):
    lum = re.search(r"luminance x([0-9.]+)", text or "")
    rb = re.search(r"R-B ([+-][0-9.]+)", text or "")
    return (float(lum.group(1)) if lum else 1.0), (float(rb.group(1)) if rb else 0.0)


def pct_range(text, default):
    m = re.search(r"([0-9.]+) to ([0-9.]+) percent", text or "")
    return (float(m.group(1)) / 100, float(m.group(2)) / 100) if m else default


def seg_dist(p, a, b):
    a, b = np.asarray(a, np.float32), np.asarray(b, np.float32)
    ab = b - a
    t = np.clip(((p - a) @ ab) / max(float(ab @ ab), 1e-9), 0, 1)
    return np.linalg.norm(p - (a + t[:, None] * ab), axis=1)


def main(argv=None):
    global T0
    T0 = time.time()
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("masks")
    ap.add_argument("config")
    ap.add_argument("--out", required=True)
    ap.add_argument("--seed", type=int, default=None)
    ap.add_argument("--finishes", default="tools/art/texture/finishes.json")
    ap.add_argument("--library", default="tools/art/texture/library.json")
    ap.add_argument("--cc0", default=os.environ.get("ROOMFIRE_CC0", ""))
    ap.add_argument("--layers", default=",".join(LAYERS))
    ap.add_argument("--micro", default="map", choices=("map", "shader"))
    ap.add_argument("--debug", action="store_true", help="write each layer's mask as a PNG into <out>/layers")
    ap.add_argument("--report", default=None)
    a = ap.parse_args(argv)
    if cv2 is None:
        sys.exit("compose.py needs OpenCV (cv2)")
    layers = set(a.layers.split(","))
    os.makedirs(a.out, exist_ok=True)
    cfg = json.load(open(a.config))
    cc = cfg.get("compose", {})
    seed = a.seed if a.seed is not None else int(cc.get("seed", 7))
    fin = json.load(open(rp(a.finishes)))
    lib = {t["id"]: t for t in json.load(open(rp(a.library)))["textures"]}
    man = json.load(open(os.path.join(a.masks, "masks.json")))
    name = man["name"]
    dbg = os.path.join(a.out, "layers")
    if a.debug:
        os.makedirs(dbg, exist_ok=True)

    def mask(fn):
        return pngio.to_float(pngio.read(os.path.join(a.masks, fn)))

    # ------------------------------------------------------------------ masks
    with Timer("load"):
        cov = pngio.read(os.path.join(a.masks, "coverage.png")) > 127
        part_id = pngio.read(os.path.join(a.masks, "part_id.png")).astype(np.int32)
        isl = pngio.read(os.path.join(a.masks, "island_id.png")).astype(np.int32)
        tmm = mask("texel_mm.png") * man["texel_mm_max"]
        G = Grid(cov, isl, tmm)
        H, W = cov.shape
        idx = np.nonzero(cov)
        N = len(idx[0])
        lo, hi = (np.array(v, np.float32) for v in man["bbox_mm"])
        P = mask("position.png")[idx] * (hi - lo) + lo                        # model frame mm
        Nm = mask("normal_os.png")[idx] * 2 - 1
        Nm /= np.maximum(np.linalg.norm(Nm, axis=1, keepdims=True), 1e-6)
        nts = mask("normal_ts.png") * 2 - 1
        ao = mask("ao.png")[idx]
        thick = mask("thickness.png")[idx]
        curv = (mask("curvature.png")[idx][:, :2] - 0.5) * 2 * man["curv_max"]
        edge = mask("edge_dist.png")[idx][:, :2] * man["edge_max_mm"]
        contact = mask("contact.png")[idx]
        T = tmm[idx]
        parts = man["parts"]
        pid = part_id[idx]
        log("%s: %dx%d, %d covered texels, %d parts" % (name, W, H, N, len(parts) - 1))

    # ------------------------------------------------------------------ finishes per texel
    wcfg = fin["weapons"].get(name, {}).get("parts", {})
    F = fin["finishes"]
    part_finish = dict(man["part_finish"])
    fid_names = sorted(set(part_finish.values()) | {z["finish"] for z in cc.get("zones", [])})
    fidx = np.zeros(N, np.int32)
    for i, p in enumerate(parts[1:], start=1):
        fidx[pid == i] = fid_names.index(part_finish[p])
    for z in cc.get("zones", []):
        inz = seg_dist(P, z["a"], z["b"]) <= z["radius_mm"]
        if z.get("parts"):
            inz &= np.isin(pid, [parts.index(q) for q in z["parts"] if q in parts])
        fidx[inz] = fid_names.index(z["finish"])

    def fspec(fname):
        return F.get(fname, {})

    def fcolour(fname):
        f = fspec(fname)
        key = "f0_linear" if f.get("metallic") else "albedo_linear"
        return np.array(f.get(key, {}).get("target_rgb", [0.05, 0.05, 0.05]), np.float32)

    def frough(fname):
        return float(fspec(fname).get("roughness", {}).get("target", 0.6))

    # ------------------------------------------------------------------ base
    with Timer("base"):
        alb = np.zeros((N, 3), np.float32)
        rough = np.zeros(N, np.float32)
        metal = np.zeros(N, np.float32)
        height = np.zeros(N, np.float32)            # mm, the composed relief (micro, scratches, chips, markings)
        detail = np.zeros(N, np.float32)
        for k, fname in enumerate(fid_names):
            m = fidx == k
            alb[m] = fcolour(fname)
            rough[m] = frough(fname)
            metal[m] = 1.0 if fspec(fname).get("metallic") else 0.0
            srcs = fspec(fname).get("micro_normal", {}).get("sources", [])
            detail[m] = DETAIL_CLASS.get(srcs[0], 0) / 3.0 if srcs else 0.0
        if "base" in layers:
            for i, p in enumerate(parts[1:], start=1):
                lm, rb = parse_batch(wcfg.get(p, ""))
                m = (pid == i) & (metal < 0.5)
                alb[m] *= lm
                alb[m, 0] += rb / 2
                alb[m, 2] -= rb / 2

    # ------------------------------------------------------------------ shared drivers
    with Timer("drivers"):
        rub = np.zeros(N, np.float32)
        for z in cc.get("rub", []):
            # a capsule (a, b, radius_mm), optionally only on some parts, or whole parts (parts alone)
            inp = np.isin(pid, [parts.index(q) for q in z["parts"] if q in parts]) if z.get("parts") else True
            if "a" in z:
                d = seg_dist(P, z["a"], z["b"])
                r = z.get("strength", 1.0) * (1 - smoothstep(0.4 * z["radius_mm"], z["radius_mm"], d)) * inp
            else:
                r = z.get("strength", 1.0) * np.asarray(inp, np.float32)
            rub = np.maximum(rub, r)
        hand = contact[:, 3]
        exposure = smoothstep(0.55, 0.95, ao[:, 2]) * smoothstep(0.6, 0.95, ao[:, 1])
        cavity = 1 - np.clip(ao[:, 0] * 0.5 + ao[:, 1] * 0.5, 0, 1)
        up = Nm[:, 1]
        drive = np.clip(np.maximum(hand, rub) + 0.3 * exposure, 0, 1)
        conv_band = np.zeros(N, np.float32)
        for k, fname in enumerate(fid_names):
            m = fidx == k
            ew = fspec(fname).get("wear", {}).get("edge_wear", {})
            band = ew.get("band_mm", [0.3, 1.0])
            bw = band[0] + (band[1] - band[0]) * fbm3(P[m] / 6.0, 2, seed + 5)
            conv_band[m] = 1 - smoothstep(0.35 * bw, bw, edge[m, 0])
        conv_curv = smoothstep(0.25, 1.0, curv[:, 0]) * smoothstep(0.08, 0.5, curv[:, 1] + 0.05)
        convex = np.clip(np.maximum(conv_band, conv_curv), 0, 1)
        concave = np.maximum(1 - smoothstep(0.2, 1.2, edge[:, 1]), smoothstep(0.3, 1.2, -curv[:, 1]))

    def axis_of(pi):
        ax = cc.get("axes", {}).get(parts[pi], cc.get("axes", {}).get("default", [0, 0, 1]))
        ax = np.array(ax, np.float32)
        return ax / np.linalg.norm(ax)

    report = {"name": name, "size": W, "seed": seed, "layers": sorted(layers), "micro": a.micro, "finishes": {}}

    # ------------------------------------------------------------------ micro (CC0)
    with Timer("micro"):
        cc0 = a.cc0 or os.path.join(os.environ.get("TMPDIR", "/tmp"), "roomfire-cc0")
        src_cache = {}

        def source(sid, kind):
            key = (sid, kind)
            if key not in src_cache:
                t = lib[sid]
                if kind == "rough" and "Rough" not in t["maps"]:
                    kind = "disp"                   # a scan with no roughness map lends its relief's pattern
                fn = "%s_%s_%s.%s" % (sid, {"disp": "disp", "rough": "rough"}[kind], t["resolution"],
                                      t["maps"]["Displacement" if kind == "disp" else "Rough"])
                path = os.path.join(cc0, "textures", sid, fn)
                src_cache[key] = Source(path, t["mm_per_px"]) if os.path.isfile(path) else None
                if src_cache[key] is None:
                    log("WARNING missing CC0 source %s (run tools/art/texture/fetch_cc0.py)" % path)
            return src_cache[key]

        micro_info = {}
        if "micro" in layers:
            for k, fname in enumerate(fid_names):
                m = np.nonzero(fidx == k)[0]
                mn = fspec(fname).get("micro_normal", {})
                if not len(m) or not mn:
                    continue
                info = {}
                srcs = [s for s in mn.get("sources", []) if s in lib]
                if srcs and a.micro == "map":
                    t = lib[srcs[0]]
                    src = source(srcs[0], "disp")
                    tile = t.get("detail_tile") or {"covers_mm": t["mm_per_px"] * 1024, "crop_px": 1024}
                    # the source's pixel laid at covers_mm / crop_px on the weapon
                    scale = (t["mm_per_px"]) / (tile["covers_mm"] / tile["crop_px"])
                    if src is not None:
                        h = triplanar(src, P[m], Nm[m], T[m], scale, seed + 31 * k)
                        target = float(mn.get("hp_tilt_deg_p50", [0.5, 1.0])[0])
                        # the height amplitude is solved after the slope is known (see normals below)
                        info["source"] = srcs[0]
                        info["target_tilt_deg"] = target
                        micro_info[fname] = (m, h, target)
                rs = [s for s in mn.get("roughness_sources", []) if s in lib]
                amp = mn.get("roughness_detail_amp", [0.0, 0.0])
                if rs and amp[1] > 0:
                    t = lib[rs[0]]
                    src = source(rs[0], "rough")
                    tile = t.get("detail_tile") or {"covers_mm": t["mm_per_px"] * 1024, "crop_px": 1024}
                    scale = t["mm_per_px"] / (tile["covers_mm"] / tile["crop_px"])
                    if src is not None:
                        r = triplanar(src, P[m], Nm[m], T[m], scale, seed + 57 * k)
                        a_ = amp[0] + (amp[1] - amp[0]) * np.clip(hand[m] + 0.5 * rub[m], 0, 1)
                        # the table's roughness_detail_amp as the p10 / p90 deviation (1.28 sd of the
                        # sampled pattern, which band-limiting to the texel has made fainter than the source)
                        r = r / max(float(np.std(r)), 1e-6)
                        rough[m] += np.clip(r, -2.5, 2.5) / 1.28 * a_
                        info["rough_source"] = rs[0]
                        info["rough_amp"] = amp
                report["finishes"].setdefault(fname, {})["micro"] = info

    # ------------------------------------------------------------------ scratches
    with Timer("scratch"):
        scratch_m = np.zeros(N, np.float32)
        deep_m = np.zeros(N, np.float32)
        if "scratch" in layers:
            # Where things drag: outer faces that look sideways or down (slings, pouches, holsters, the
            # ground), in drag patches, plus the hands' contact and the rub capsules. The line field is
            # only switched on where this mask is: a lattice cell holds a live line with a probability
            # that follows it, so dense where gear drags and nearly none in sheltered places.
            side = np.abs(Nm[:, 0]) ** 2 + 0.5 * np.clip(-Nm[:, 1], 0, 1) ** 2
            patch = smoothstep(0.42, 0.62, warped(P, 14.0, 10.0, seed + 13, 3))
            dragm = np.clip(exposure * np.clip(0.25 + 0.75 * side, 0, 1) * (0.15 + 0.85 * patch)
                            + 0.6 * np.maximum(hand, rub), 0, 1)
            # families: (angle from the part's axis in radians, lattice spacing mm, half width mm,
            # segment length mm, share of the live probability)
            fams = ((0.0, 1.1, 0.05, 14.0, 1.0), (0.45, 1.7, 0.04, 6.0, 0.35), (-0.38, 1.9, 0.04, 5.0, 0.3))
            # the lines that cut the coating come in episodes (one drag leaves a bunch of parallel
            # cuts): about a fifth of the lines overall, half of them inside an episode, few outside
            episode = smoothstep(0.55, 0.72, warped(P, 9.0, 6.0, seed + 19, 2))
            for i in range(1, len(parts)):
                m = np.nonzero((pid == i) & (dragm > 0.02))[0]
                if not len(m):
                    continue
                ax = axis_of(i)
                # two in-surface directions across the scratches: the two model axes least like ax
                b1 = np.cross(ax, [0, 1, 0] if abs(ax[1]) < 0.9 else [1, 0, 0])
                b1 /= np.linalg.norm(b1)
                b2 = np.cross(ax, b1)
                p, n = P[m], Nm[m]
                dens = 0.02 + 0.16 * dragm[m]
                p_deep = 0.08 + 0.5 * episode[m]
                acc = np.zeros(len(m), np.float32)
                deep = np.zeros(len(m), np.float32)
                for fam, (bb, other) in enumerate(((b1, b2), (b2, b1))):
                    wgt = np.abs(n @ other) ** 2          # a face whose normal is 'other' spans ax and bb
                    for di, (ang, spacing, wid, seg, share) in enumerate(fams):
                        dirv = ax * math.cos(ang) + bb * math.sin(ang)
                        acr = bb * math.cos(ang) - ax * math.sin(ang)
                        along, across = p @ dirv, p @ acr
                        sd = seed + 11 + fam + 5 * di
                        wob = (vnoise2(along / 14.0, across / 3.0, sd) - 0.5) * 0.8
                        cell = np.floor(across / spacing + wob)
                        fr = across / spacing + wob - cell
                        ci = cell.astype(np.int64)
                        x = along / seg + _hash(ci, seed=sd + 3) * 7
                        segi = np.floor(x).astype(np.int64)
                        t_ = (x - segi).astype(np.float32)
                        live = _hash(ci, segi, seed=sd + 29) < dens * share
                        lw = (wid / spacing) * (0.4 + 1.2 * _hash(ci, segi, seed=sd + 41))
                        # filtered over the texel: a line narrower than a texel keeps its energy, not its width
                        fw = 0.5 * T[m] / spacing
                        line = (1 - smoothstep(lw, lw + fw, np.abs(fr - 0.5))) * np.minimum(1.0, 2 * lw / np.maximum(2 * lw, fw))
                        lenf = 0.3 + 0.7 * _hash(ci, segi, seed=sd + 53)          # tapered, of varied length
                        taper = smoothstep(0.0, 0.12, t_) * (1 - smoothstep(lenf - 0.15, lenf, t_))
                        v = wgt * line * live * taper
                        acc = np.maximum(acc, v)
                        deep = np.maximum(deep, v * (_hash(ci, segi, seed=sd + 67) < p_deep))
                scratch_m[m] = acc
                deep_m[m] = deep
            for k, fname in enumerate(fid_names):
                m = fidx == k
                w = fspec(fname).get("wear", {})
                sc, sc_poly, rl = w.get("scratches"), w.get("scuffs"), w.get("rub_lines")
                if sc:
                    # about one in five lines, in episodes, cuts through the coating (the table's
                    # 'towards bare metal' share); the rest only burnish it: a touch lighter and smoother
                    lo_, hi_ = pct_range(sc.get("albedo"), (0.15, 0.4))
                    tgt = fcolour(w.get("edge_wear", {}).get("to", "bare_aluminium").split(" ")[-1])
                    kd = (lo_ + (hi_ - lo_) * fbm3(P[m] / 3.0, 2, seed + 71)) * deep_m[m]
                    ks = 0.04 * scratch_m[m]
                    kk = np.maximum(kd, ks)[:, None]
                    alb[m] = alb[m] * (1 - kk) + tgt * kk
                    rough[m] -= 0.04 * scratch_m[m]
                    height[m] -= 0.003 * scratch_m[m] + 0.006 * deep_m[m]
                elif sc_poly:
                    lo_a = 0.07
                    k_ = 0.6 * scratch_m[m]
                    alb[m] = np.maximum(alb[m], alb[m] * (1 - k_[:, None]) + lo_a * k_[:, None])
                    rough[m] += 0.04 * k_
                if rl:
                    # burnished lines in the direction of travel: the same line field, wider and soft
                    wide = smoothstep(0.2, 0.9, scratch_m[m]) * exposure[m]
                    tgt = fcolour(rl.get("to", "bare_steel"))
                    k_ = 0.35 * wide
                    alb[m] = alb[m] * (1 - k_[:, None]) + tgt * 0.25 * k_[:, None]
                    rough[m] -= 0.12 * wide

    # ------------------------------------------------------------------ chipped edge wear
    with Timer("wear"):
        chips = np.zeros(N, np.float32)
        if "wear" in layers:
            # A chip is a blob that starts at a convex edge and reaches a noisy depth into the face:
            # chip shapes (about 2 mm, domain warped) inside clusters (about 8 mm, long gaps between them)
            # along the edge, weighted to where hands and gear rub. depth(t) = band_max * ((s - t) / (1 - t))^0.6
            # with s that product; t is solved per finish (below) so the chipped area is the middle of
            # the table's coverage_pct. Most of an edge stays intact: no outline.
            wgt_all = 0.04 + 0.96 * np.clip(np.maximum(hand, rub) + 0.1 * exposure, 0, 1)
            wgt_all *= 0.75 + 0.25 * (1 - thick)        # thin lips and flanges chip first
            # faces that look back at the shooter (config compose.shelter_toward, default against the
            # bore) are sheltered from knocks by the body and the stock, and they are the sight
            # picture: a charging pull rubs them (polish) more than it chips them
            sh = np.asarray(cc.get("shelter_toward", [-v for v in cc.get("axes", {}).get("default", [0, 0, 1])]),
                            np.float32)
            sh /= max(float(np.linalg.norm(sh)), 1e-6)
            wgt_all *= 1 - 0.85 * smoothstep(0.3, 0.8, Nm @ sh)
            for k, fname in enumerate(fid_names):
                ew = fspec(fname).get("wear", {}).get("edge_wear")
                fm = np.nonzero(fidx == k)[0]
                if not ew or not len(fm):
                    continue
                band = ew.get("band_mm", [0.3, 1.0])
                # distance from a convex edge: the feature edges', or on rounded edges the detector
                # does not see, how far the curvature is from sharp
                ed = np.minimum(edge[fm, 0], (1 - conv_curv[fm]) * band[1] * 3)
                ci = fm[ed < band[1]]
                e = ed[ed < band[1]]
                fa = float((T[fm] ** 2).sum())
                if not len(ci):
                    continue
                nz = smoothstep(0.35, 0.65, warped(P[ci], 1.8, 1.5, seed + 91, 3))
                cl = smoothstep(0.5, 0.64, warped(P[ci], 8.0, 5.0, seed + 97, 2))
                s = wgt_all[ci] * cl * nz
                ar = T[ci] ** 2
                cov_t = 0.5 * (ew["coverage_pct"][0] + ew["coverage_pct"][1]) / 100.0 * fa
                fw = 0.5 * T[ci]

                def chip(t):
                    dpt = band[1] * np.clip((s - t) / (1 - t), 0, 1) ** 0.6
                    return dpt, smoothstep(-fw, fw, dpt - e) * (dpt > 0)

                # Two budgets: the table's share of the chipped area inside the hand-contact and rub
                # zones (its minimum plus 10 points) is solved there first, the rest outside them, so
                # the wear sits where hands and gear touch even when those zones are a small part of
                # the edges. Each budget is met by bisection on t.
                zone = np.maximum(hand[ci], rub[ci]) > 0.2
                share_in = min(0.95, (ew.get("in_contact_or_rub_mask_min_pct") or 60) / 100.0 + 0.1)
                # when the zones' edges cannot hold that share of the middle coverage, the coverage
                # comes down towards the table's low end rather than the wear spilling out of them
                cap = float((ar[zone] * chip(0.0)[1][zone]).sum())
                cov_t = max(ew["coverage_pct"][0] / 100.0 * fa, min(cov_t, cap / share_in))
                dpt = np.zeros(len(ci), np.float32)
                c = np.zeros(len(ci), np.float32)
                rest = cov_t
                for g, budget in ((zone, share_in * cov_t), (~zone, None)):
                    if not g.any():
                        continue
                    budget = rest if budget is None else budget
                    lo_t, hi_t = 0.0, 0.999
                    for _ in range(30):
                        mid = 0.5 * (lo_t + hi_t)
                        if float((ar[g] * chip(mid)[1][g]).sum()) > budget:
                            lo_t = mid
                        else:
                            hi_t = mid
                    d_, c_ = chip(hi_t)
                    dpt[g], c[g] = d_[g], c_[g]
                    rest = max(0.0, cov_t - float((ar * c).sum()))
                chips[ci] = np.maximum(chips[ci], c)
                tgt = ew.get("to", "bare_aluminium").split(" ")[-1]
                on = c[:, None]
                # the chip's floor holds grime: darker towards its middle, away from the bright rim
                core = smoothstep(0.4, 1.0, (dpt - e) / np.maximum(dpt, 1e-6))
                alb[ci] = alb[ci] * (1 - on) + fcolour(tgt) * (1 - 0.18 * core)[:, None] * on
                metal[ci] = np.maximum(metal[ci], c * (1.0 if fspec(tgt).get("metallic") else 0.0))
                rough[ci] = rough[ci] * (1 - c) + frough(tgt) * c
                height[ci] -= 0.03 * c
                inside = np.maximum(hand[ci], rub[ci]) > 0.2
                got = float((ar * c).sum())
                report["finishes"].setdefault(fname, {})["edge_wear"] = {
                    "coverage_pct": round(100 * got / fa, 3), "target_pct": ew["coverage_pct"],
                    "in_contact_or_rub_pct": round(100 * float((ar * c * inside).sum()) / max(got, 1e-9), 1),
                    "in_contact_or_rub_min_pct": ew.get("in_contact_or_rub_mask_min_pct"),
                    "chipped_share_of_edge_band_pct": round(100 * got / max(float(ar[e < band[0] * 2].sum()), 1e-9), 1),
                    "to": tgt}
        # polymer burnish on edges is in the polish layer

    # ------------------------------------------------------------------ handling polish and burnish
    with Timer("polish"):
        if "polish" in layers:
            for k, fname in enumerate(fid_names):
                m = fidx == k
                w = fspec(fname).get("wear", {})
                hp = w.get("handling_polish") or w.get("burnish")
                if not hp:
                    continue
                rd, am = hp.get("rough_delta", [0, 0]), hp.get("albedo_mult", [1, 1])
                amt = np.clip(hand[m], 0, 1)
                if "burnish" in w:
                    amt = np.maximum(amt, 0.5 * convex[m] * (0.3 + 0.7 * drive[m]))
                var = fbm3(P[m] / 4.0, 2, seed + 111)
                rough[m] += amt * (rd[1] + (rd[0] - rd[1]) * var)
                alb[m] *= (1 + amt * (am[0] - 1 + (am[1] - am[0]) * var))[:, None]

    # ------------------------------------------------------------------ carbon
    with Timer("carbon"):
        carbon = np.zeros(N, np.float32)
        if "carbon" in layers:
            for z in cc.get("carbon", []):
                d = seg_dist(P, z["a"], z["b"])
                near = np.nonzero(d < z["radius_mm"])[0]
                if not len(near):
                    continue
                # dry soot settles in the recesses round the opening and thins out with distance: soft
                # patches of a few mm with a little grain, never salt and pepper
                fall = (1 - smoothstep(0.1 * z["radius_mm"], z["radius_mm"], d[near])) ** 1.5
                soft = smoothstep(0.3, 0.7, warped(P[near], 4.0, 3.0, seed + 131, 3))
                grain = fbm3(P[near] / 0.4, 2, seed + 137)
                rec = np.clip(0.25 + 0.75 * cavity[near] ** 0.5 + 0.5 * concave[near], 0, 1)
                carbon[near] = np.maximum(carbon[near], np.clip(
                    z.get("strength", 1.0) * fall * rec * (0.35 + 0.65 * soft) * (0.8 + 0.4 * grain), 0, 1))
            lc = fin["layers"]["carbon"]
            for k, fname in enumerate(fid_names):
                m = np.nonzero((fidx == k) & (carbon > 0))[0]
                if not len(m):
                    continue
                cs = fspec(fname).get("wear", {}).get("carbon", {})
                mult = cs.get("albedo_mult", [0.5, 0.75])
                rd = cs.get("rough_delta", lc["rough_delta"])
                c = carbon[m]
                alb[m] *= (1 - c * (1 - mult[0]))[:, None]
                alb[m] = alb[m] * (1 - 0.5 * c[:, None]) + np.array(lc["albedo_towards"], np.float32) * 0.5 * c[:, None]
                metal[m] *= 1 - c
                rough[m] += c * rd[1]

    # ------------------------------------------------------------------ oil
    with Timer("oil"):
        oil = np.zeros(N, np.float32)
        if "oil" in layers:
            for z in cc.get("oil", []):
                d = seg_dist(P, z["a"], z["b"])
                near = np.nonzero(d < z["radius_mm"])[0]
                if not len(near):
                    continue
                fall = 1 - smoothstep(0.3 * z["radius_mm"], z["radius_mm"], d[near])
                pool = smoothstep(0.3, 0.75, warped(P[near], 3.0, 3.0, seed + 151, 3))
                oil[near] = np.maximum(oil[near], z.get("strength", 1.0) * fall * (0.3 + 0.7 * cavity[near]) * pool)
            lo_ = fin["layers"]["oil"]
            oil_c = np.clip(oil, 0, 1)
            alb *= (1 - oil_c * (1 - lo_["albedo_mult"][0]))[:, None]
            rough += oil_c * lo_["rough_delta"][0]

    # ------------------------------------------------------------------ dust
    with Timer("dust"):
        dust = np.zeros(N, np.float32)
        if "dust" in layers:
            ld = fin["layers"]["dust"]
            # settles where it is sheltered (cavity) and can lie (faces looking up); a side face's
            # recess keeps only a trace
            upw = smoothstep(0.1, 0.8, up)
            dm = np.clip(cavity * 1.6, 0, 1) ** 1.3 * (0.08 + 0.92 * upw) + 0.5 * concave * upw
            cand = np.nonzero(dm > 0.02)[0]
            grit = fbm3(P[cand] / 0.6, 3, seed + 171)
            dust[cand] = np.clip(dm[cand] * smoothstep(0.35, 0.7, grit + 0.2 * dm[cand]), 0, 1) * ld["max_opacity"]
            dust *= 1 - 0.8 * hand                     # hands wipe it off where they hold
            dc = dust[:, None]
            alb = alb * (1 - dc) + np.array(ld["albedo_towards"], np.float32) * dc
            rough = rough * (1 - dust) + ld["rough_towards"] * dust
            metal *= 1 - dust

    # ------------------------------------------------------------------ fingerprint smudges
    with Timer("smudge"):
        smudge = np.zeros(N, np.float32)
        if "smudge" in layers:
            rng = np.random.RandomState(seed + 191)
            pool = np.nonzero(hand > 0.5)[0]
            if len(pool):
                centres = P[rng.choice(pool, size=min(40, len(pool)), replace=False)]
                cand = np.nonzero(hand > 0.05)[0]
                for c in centres:
                    d = P[cand] - c
                    r = np.linalg.norm(d, axis=1)
                    near = r < 9.0
                    if not near.any():
                        continue
                    ci = cand[near]
                    ell = 1 - smoothstep(4.0, 8.5, r[near] * (1 + 0.25 * np.sin(np.arctan2(d[near, 1], d[near, 2]) * 2)))
                    ridges = 0.5 + 0.5 * np.sin(2 * np.pi * r[near] / 0.45 + 3 * vnoise3(P[ci] / 2.0, seed + 197))
                    smudge[ci] = np.maximum(smudge[ci], ell * (0.55 + 0.45 * ridges) * hand[ci])
            rough -= 0.07 * smudge * (metal < 0.5)
            alb *= (1 + 0.03 * smudge)[:, None]

    # ------------------------------------------------------------------ markings
    with Timer("markings"):
        marks = np.zeros(N, np.float32)
        if "markings" in layers and cc.get("markings"):
            from PIL import Image, ImageDraw, ImageFont
            font_path = rp(cc.get("font", "Assets/Roomfire/Fonts/Saira/Saira-Medium.ttf"))
            for mk in cc["markings"]:
                px_mm = 40.0
                font = ImageFont.truetype(font_path, int(mk["height_mm"] * px_mm * 1.35))
                bbox = font.getbbox(mk["text"])
                img = Image.new("L", (bbox[2] - bbox[0] + 8, bbox[3] - bbox[1] + 8), 0)
                ImageDraw.Draw(img).text((4 - bbox[0], 4 - bbox[1]), mk["text"], fill=255, font=font)
                g = np.asarray(img, np.float32) / 255.0
                g = cv2.GaussianBlur(g, (0, 0), 0.6)
                c = np.array(mk["center"], np.float32)
                r_ = np.array(mk["right"], np.float32)
                r_ /= np.linalg.norm(r_)
                u_ = np.array(mk["up"], np.float32)
                u_ -= r_ * (u_ @ r_)
                u_ /= np.linalg.norm(u_)
                # outward normal of the face the text is read on. The model frame's numbers are Unity's
                # (left-handed: x right, y up, z forward), where that normal is up x right, not right x up.
                nn = np.cross(u_, r_)
                sel = np.ones(N, bool)
                if mk.get("parts"):
                    sel &= np.isin(pid, [parts.index(q) for q in mk["parts"] if q in parts])
                d = P - c
                x, y, z = d @ r_, d @ u_, d @ nn
                hw, hh = g.shape[1] / px_mm / 2, g.shape[0] / px_mm / 2
                sel &= (np.abs(x) < hw) & (np.abs(y) < hh) & (np.abs(z) < mk.get("reach_mm", 3.0)) & (Nm @ nn > 0.6)
                s = np.nonzero(sel)[0]
                if not len(s):
                    log("WARNING marking %r found no surface" % mk["text"])
                    continue
                v = remap_points(g, (x[s] + hw) * px_mm, (hh - y[s]) * px_mm, cv2.BORDER_CONSTANT)
                marks[s] = np.maximum(marks[s], v)
                height[s] -= mk.get("depth_mm", 0.05) * v
                log("marking %-12r on %d texels" % (mk["text"], int((v > 0.5).sum())))
            alb *= (1 - 0.08 * marks)[:, None]
            rough += 0.05 * marks

    # ------------------------------------------------------------------ normals
    with Timer("normal"):
        # micro amplitude per finish: solved so the composed micro alone has its target median tilt
        hmap = np.zeros((H, W), np.float32)
        tilt_info = {}
        if micro_info:
            for fname, (m, h, target) in micro_info.items():
                hmap[idx[0][m], idx[1][m]] = h
            du, dv = G.grad(hmap)
            slope = np.hypot(du[idx], dv[idx]) / np.maximum(T, 1e-6)          # per unit amplitude (mm / mm)
            for fname, (m, h, target) in micro_info.items():
                med = float(np.median(slope[m])) if len(m) else 0.0
                amp = math.tan(math.radians(target)) / max(med, 1e-6)
                amp = min(amp, 0.05)                    # never more than 0.05 mm of relief from a micro source
                height[m] += amp * h
                tilt_info[fname] = {"amplitude_mm": round(amp, 5), "unit_slope_median": round(med, 4)}
        hmap[:] = 0
        hmap[idx] = height
        du, dv = G.grad(hmap)
        sx = -du / np.maximum(tmm, 1e-6)
        sy = -dv / np.maximum(tmm, 1e-6)
        det = np.stack([sx, sy, np.ones_like(sx)], -1)
        det /= np.linalg.norm(det, axis=2, keepdims=True)
        base = nts / np.maximum(np.linalg.norm(nts, axis=2, keepdims=True), 1e-6)
        # reoriented normal mapping: base then detail
        t = base + np.array([0, 0, 1], np.float32)
        u = det * np.array([-1, -1, 1], np.float32)
        nrm = t * ((t * u).sum(2, keepdims=True) / np.maximum(t[:, :, 2:3], 1e-6)) - u
        nrm /= np.maximum(np.linalg.norm(nrm, axis=2, keepdims=True), 1e-6)
        nrm[~cov] = (0, 0, 1)
        del hmap, du, dv, sx, sy, det, base, t, u           # full-size temporaries (memory at 4K)

    # ------------------------------------------------------------------ pack and write
    with Timer("write"):
        rough = np.clip(rough, 0.3, 1.0)               # the shader's smoothness cap (0.7) until specular AA replaces it
        alb = np.clip(alb, 0.012, 1.0)
        metal = np.clip(metal, 0, 1)
        occ = np.clip(ao[:, 0] ** 0.8 * ao[:, 1] ** 0.7 * ao[:, 2] ** 0.35, 0.2, 1.0)

        def img3(vals, fill):
            o = np.empty((H, W, vals.shape[1]), np.float32)
            o[:] = fill
            o[idx] = vals
            return G.fill(o)

        # one full-size image at a time (the peak memory at 4K is here)
        pngio.write(os.path.join(a.out, name + "_BaseColor.png"), img3(to_srgb(alb), 0.0), 8)
        pngio.write(os.path.join(a.out, name + "_MetallicSmoothness.png"),
                    img3(np.stack([metal, occ, np.where(chips > 0.5, 1 / 3.0, detail), 1 - rough], 1), 0.0), 8)
        pngio.write(os.path.join(a.out, name + "_Normal.png"), G.fill(nrm * 0.5 + 0.5), 8)
        if a.debug:
            for nm_, arr in (("convex", convex), ("concave", concave), ("drive", drive), ("hand", hand), ("rub", rub),
                             ("exposure", exposure), ("cavity", cavity), ("chips", chips), ("scratch", scratch_m),
                             ("carbon", carbon), ("oil", oil), ("dust", dust / 0.45), ("smudge", smudge),
                             ("marks", marks), ("roughness", rough), ("occlusion", occ)):
                o = np.zeros((H, W), np.float32)
                o[idx] = np.clip(arr, 0, 1)
                pngio.write(os.path.join(dbg, nm_ + ".png"), o, 8)

    # ------------------------------------------------------------------ report
    with Timer("report"):
        tilt = np.degrees(np.arccos(np.clip(nrm[:, :, 2], -1, 1)))
        sig = 1.0 / max(float(np.median(T)), 1e-6)
        mean_n = G.blur(nrm, sig)
        mean_n /= np.maximum(np.linalg.norm(mean_n, axis=2, keepdims=True), 1e-6)
        hp = np.degrees(np.arccos(np.clip((nrm * mean_n).sum(2), -1, 1)))[idx]
        med = {}
        for k, fname in enumerate(fid_names):
            m = fidx == k
            if not m.any():
                continue
            nonm = m & (metal < 0.5)
            ref = nonm if nonm.sum() > 0.3 * m.sum() else m
            c = np.median(alb[ref], axis=0)
            y = float(c @ LUMA)
            e = report["finishes"].setdefault(fname, {})
            e.update({
                "coverage_pct": round(100 * float(m.mean()), 2),
                "albedo_median_rgb": [round(float(v), 4) for v in c], "lum_median": round(y, 4),
                "Lstar_median": round(float(lstar(y)), 2),
                "lum_target_range": fspec(fname).get("albedo_linear", fspec(fname).get("f0_linear", {})).get("lum_range"),
                "roughness_median": round(float(np.median(rough[m])), 3),
                "roughness_p10_p90": [round(float(np.percentile(rough[m], q)), 3) for q in (10, 90)],
                "roughness_target_range": fspec(fname).get("roughness", {}).get("range"),
                "metallic_share_pct": round(100 * float((metal[m] > 0.5).mean()), 2),
                "hp_tilt_deg_p50": round(float(np.median(hp[m])), 3),
                "hp_tilt_target": fspec(fname).get("micro_normal", {}).get("hp_tilt_deg_p50"),
                "micro_amplitude": tilt_info.get(fname),
            })
            med[fname] = (c, float(np.median(rough[m])))
        pairs = []
        for pr in fin.get("pairs", []):
            if pr["a"] in med and pr["b"] in med:
                (ca, ra), (cb, rb) = med[pr["a"]], med[pr["b"]]
                la, lb = lab(ca), lab(cb)
                dl, dr = abs(float(la[0] - lb[0])), abs(ra - rb)
                dc = float(np.hypot(la[1] - lb[1], la[2] - lb[2]))
                mins = (pr["min_dLstar"], pr["min_dRough"], pr["min_dChroma"])     # as gate v2 reads them
                ok = ((mins[0] > 0 and dl >= mins[0]) or (mins[1] > 0 and dr >= mins[1])
                      or (mins[2] > 0 and dc >= mins[2]) or mins == (0, 0, 0))
                pairs.append({"a": pr["a"], "b": pr["b"], "dLstar": round(dl, 2), "dRough": round(dr, 3),
                              "dChroma": round(dc, 2), "passes": bool(ok)})
        report["pairs"] = pairs
        report["layer_coverage_pct"] = {k: round(100 * float((v > 0.5).mean()), 3) for k, v in
                                        (("chips", chips), ("scratch", scratch_m), ("carbon", carbon), ("oil", oil),
                                         ("dust", dust / 0.45), ("smudge", smudge), ("markings", marks))}

        def astc(block):
            tot, s = 0, W
            while s >= 1:
                tot += math.ceil(s / block) * math.ceil(s / block) * 16
                s //= 2
            return tot / 2 ** 20
        report["memory_mib"] = {"BaseColor_astc6x6": round(astc(6), 2), "MetallicSmoothness_astc6x6": round(astc(6), 2),
                                "Normal_astc6x6": round(astc(6), 2), "Normal_astc4x4": round(astc(4), 2),
                                "total_6x6": round(3 * astc(6), 2), "total_normal_4x4": round(2 * astc(6) + astc(4), 2)}
        report["tilt_deg_all_p50_p90"] = [round(float(np.percentile(tilt[cov], q)), 2) for q in (50, 90)]
        report["bake_error_pct"] = man.get("bake_error", {}).get("area_pct")
        TIMES["total"] = round(time.time() - T0, 2)
        report["timings_s"] = TIMES
        json.dump(report, open(a.report or os.path.join(a.out, "compose_report.json"), "w"), indent=1)
    for fname, e in report["finishes"].items():
        log("%-18s L* %5.1f (lum %.4f, target %s)  rough %.3f (target %s)  hp_tilt %.2f (target %s)  wear %s" % (
            fname, e.get("Lstar_median", 0), e.get("lum_median", 0), e.get("lum_target_range"), e.get("roughness_median", 0),
            e.get("roughness_target_range"), e.get("hp_tilt_deg_p50", 0), e.get("hp_tilt_target"),
            e.get("edge_wear", {}).get("coverage_pct", "-")))
    for p in report["pairs"]:
        log("pair %-18s %-18s dL* %5.2f dR %.3f dC %5.2f %s" % (p["a"], p["b"], p["dLstar"], p["dRough"], p["dChroma"],
                                                                  "ok" if p["passes"] else "FAIL"))
    log("timings %s" % json.dumps(TIMES))
    return report


if __name__ == "__main__":
    main()

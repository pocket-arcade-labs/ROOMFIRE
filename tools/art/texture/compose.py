"""
Texture composer for the art pipeline v2 (plan B1; weapon-art.md "Proposed pipeline" step 4): the
three shipped maps of a weapon (BaseColor, MetallicSmoothness, Normal) composed in numpy from the
mask bakes of tools/art/blender/bake_masks.py and the measured finish table
tools/art/texture/finishes.json. No Blender: it runs beside the two Blender slots.

    python3 compose.py <masks dir> <asset config.json> --out <dir> [--seed N] [--size N]
        [--finishes tools/art/texture/finishes.json] [--library tools/art/texture/library.json]
        [--cc0 <cache dir> (default $ROOMFIRE_CC0)] [--allow-missing-cc0] [--layers base,micro,
        scratch,wear,polish,carbon,oil,dust,smudge,markings] [--micro map|shader] [--seen <png>]
        [--no-astc-aim] [--tools-cache DIR] [--debug] [--report out.json]

--size resamples the masks (ids and geometry nearest, smooth fields by area) for a quick look at 1K;
chips, scratches and the micro cannot be judged there. A missing CC0 micro source stops the run
unless --allow-missing-cc0 (or --micro shader). Each part's finish is finish_map.resolve's (the
reading the bake and gate v2 share); a part with none stops the run. --seen is the gate's seen
texture (quality_gate_v2.py --write-seen; default <masks>/<name>_seen.png or <masks>/seen.png): its
hip and aim weights weight the micro's measured tilt, and its sight picture plus every texel the aim
view shows (G over about 0.04), grown 1.5 mm, is the aim exclusion: no chips, no polish and no dust
there.

Every layer is driven by a mask that means something, never by noise over the whole gun. Noise only
shapes a layer inside its mask (chips inside the edge-and-contact zone, soot grain inside the port's
reach), and all of it lives in the model frame (mm), so it is continuous across UV seams and its size
is physical:
  base     each part's finish from the table (albedo or metal F0, roughness), with the part's batch
           shift (finishes.json weapons.<name>.parts: "batch B: luminance x1.05, R-B +0.002") and
           finish zones from the config (the bolt face in bare steel on a phosphate carrier).
  micro    the finish's CC0 micro sources (library.json; fetched by fetch_cc0.py): the displacement,
           high-passed and laid triplanar at its detail_tile scale, band-limited to the texel, as a
           height whose strength is set so the finish's seen-weighted median tilt AFTER the shipped
           ASTC normal block (astc.py round trip, two iterations) is the middle of its hp_tilt band,
           at most 0.05 mm of relief (MICRO_MAX_MM; the report says when a finish is capped); the
           roughness source high-passed, its p10 / p90 at the finish's roughness_detail_amp (low end
           everywhere, high end under the hands). --micro shader leaves the micro normal to the
           shader's tiling detail normal (MetallicSmoothness.B) and keeps only the roughness breakup.
  scratch  long fine lines in clusters (finishes.json wear.scratches: width, a log-normal length of
           the table's median, curvature, count per dm2, cut share): each line runs along its
           part's axis (config compose.axes) projected on the face, 70 % within 5 degrees, the rest
           at 18 to 28; a sharp start, a thinning end, small gaps. Lines start where things drag
           (exposed faces looking sideways or down, drag patches, hand contact and rub zones, a
           little on convex surfaces), never in the aim exclusion. A cut line goes through the
           coating: metallic rises by the line's coverage of the texel towards the wear metal
           (metal_cover: the diffuse stays the coating's, so the dielectric never lightens),
           roughness towards 0.3. A burnish line changes roughness only (the table's
           burnish_rough_delta). Polymer gets scuffs; oiled parts rub lines.
  wear     edge wear that starts at a convex edge (bake edge distance, or high curvature on
           rounded edges) and reaches a noisy depth up to the finish's band into the face, weighted
           by where it rubs (hand contact from HandPoses.json, config rub zones, a little exposure),
           rare on the faces that look back at the shooter and nowhere in the aim exclusion. Its
           shape is the finish's edge_wear.shape: chips (runs of irregular length from two noise
           scales, each chip at least 0.6 mm and 2.5 texels: a morphological opening removes the
           rest), streaks (the same stretched along the part's axis, at least 0.3 mm), or burnish
           (a soft thinned band, no chips). The worn area is the middle of the table's coverage_pct
           (lowered towards its low end when the zones cannot hold their share; the clusters widen
           first), solved by bisection in two budgets: the table's in_contact_or_rub_mask_min_pct
           plus 10 points inside the contact-or-rub zones, the rest outside, so most of an edge
           stays intact. A chip shows the substrate as metal_cover coverage at a duller F0
           (CHIP_F0) and roughness 0.5, darker towards its floor, 0.03 mm deep.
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
                                contact shares, lines, the micro's tilt after ASTC; the part ->
                                finish map; the finish table's contrast pairs on the composed
                                medians (finish_map.contrast; unjudged pairs say so); texture memory
                                at the shipped ASTC blocks; timings
The detail-mask id in MetallicSmoothness.B picks the shader's tiling detail normal (plan B1; read by
the RoomfireWeapon shader once it samples it on every tier): 0 none, 1/3 grain (bead-blast anodise,
bare metal), 2/3 skin (moulded polymer, stipple), 1 grit (phosphate). Four levels 0.33 apart survive
ASTC. Gutters are filled from the nearest covered texel, so mips do not bleed black.

Asset config: the bake config (bake_masks.py) with a "compose" section:
  {"seed": 7, "axes": {"default": [0, 0, 1], "magazine": [0, -0.96, 0.28]},
   "zones":   [{"finish": "bare_steel", "a": [x,y,z], "b": [x,y,z], "radius_mm": 4, "parts": ["bolt_carrier"]},
               {"finish": "sight_paint", "variant": "marking_red", "a": [..], "b": [..], "radius_mm": 1.5},  # a colour variant
               {"finish": "bare_steel", "frame": "part_bbox", "anchor": "bolt_carrier", "a": [0.5, 0.5, 1.0],
                "b": [0.5, 0.5, 1.0], "radius_mm": 4}],   # a, b as fractions of the anchor part's box
   "carbon":  [{"name": "ejection port", "a": [..], "b": [..], "radius_mm": 20, "strength": 1.0}],
   "oil":     [{"name": "bolt", "a": [..], "b": [..], "radius_mm": 25, "strength": 0.6}],
   "rub":     [{"name": "magazine well mouth", "a": [..], "b": [..], "radius_mm": 10, "strength": 0.8},
               {"name": "selector, worked by the thumb", "parts": ["selector"], "strength": 0.7},
               {"name": "serrations, racked", "a": [..], "b": [..], "radius_mm": 7, "polish": true}],
              # polish: no chips in this zone; the coating polishes on the convex crests only (a slightly
              # lighter, smoother grey, never bare metal): racking wear on serrations and grooves
   "roughness": {"resin_coat": 0.59},             # this asset's target roughness of a finish (inside the
                                                  # table's range), e.g. to part two black coatings by sheen
   "markings": [{"text": "SAFE", "center": [x,y,z], "right": [..], "up": [..], "height_mm": 2.2,
                 "depth_mm": 0.05, "parts": ["receiver_lower"], "reach_mm": 3,
                 "paint": "marking_red"}],        # optional: filled with a sight_paint variant
   "font": "Assets/Roomfire/Fonts/Saira/Saira-Medium.ttf",
   "shelter_toward": [0, 0, -1]}                  # faces looking this way chip rarely (default: against axes.default)
Points are model frame mm (Unity: x right, y up, z forward, origin on the trigger blade), or with
"frame": "part_bbox" and "anchor": "<part>" fractions of that part's bounding box, so a zone, rub,
carbon, oil or marking centre follows its part when the part moves (zones, rub, carbon, oil, markings). Text on the
weapon's left side (-x) reads with right [0, 0, -1] and up [0, 1, 0]; on the right side, right [0, 0, 1].
"""
import argparse
import copy
import json
import math
import os
import re
import shutil
import sys
import time

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(REPO, "tools", "art", "blender", "v2"))
import finish_map  # noqa: E402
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
# Polyline kinds the table describes in words only (finishes.json wear.scuffs, wear.rub_lines); scratches
# read their numbers from wear.scratches.
SCUFF = {"width_mm": [0.1, 0.4], "length_mm": {"median": 12, "max": 40}, "curvature_deg_per_10mm": [0, 8],
         "count_per_dm2": [1.0, 2.0]}
RUB = {"width_mm": [1.0, 4.0], "length_mm": {"median": 60, "max": 120}, "curvature_deg_per_10mm": [0, 0.5]}
CUT_ROUGH = 0.3          # a fresh cut in aluminium or steel (finishes.json scratches "cut": roughness about 0.3)
CHIP_ROUGH = 0.5         # a chip's floor: torn, oxidised, gritty metal, matte (round 1 review: chips darker or matte)
MICRO_MAX_MM = 0.05      # never more than 0.05 mm of relief from a micro source
CHIP_F0 = 0.6            # ... and duller than the bare metal's polished F0 (round 1 renders: 0.7 read as white dashes)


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

LUMA = np.array(finish_map.LUMA, np.float32)


def lstar(y):
    return finish_map.lstar(np.asarray(y, np.float64))


def to_srgb(c):
    return finish_map.linear_to_srgb(np.asarray(c, np.float64))


def metal_cover(base, c, f0):
    """Albedo and metallic of a texel whose fraction c (0..1) is bare metal of F0 f0 under a dielectric
    coating of linear albedo base: the area average the shader should see, diffuse base (1 - c) and
    specular F0 0.04 (1 - c) + f0 c, solved for the metallic workflow (diffuse A (1 - m), F0
    lerp(0.04, A, m)): x = 1 - m is the root under 1 of 0.04 x^2 - (b + f) x + b = 0 on the
    luminances (b the diffuse, f the F0 target), A = b / x in the coating's hue moving to the metal's
    as the specular takes over. A sub-texel line of bare metal is then metal (dark diffuse, bright
    specular), never a lighter dielectric dash (round 1 review). base (n, 3), c (n,), f0 (3,).
    Returns A (n, 3), m (n,), and w (n,) the specular's share that is the metal's (for roughness)."""
    c = np.clip(c, 0.0, 1.0).astype(np.float64)
    lb = np.maximum(base.astype(np.float64) @ LUMA, 1e-5)
    lf = float(np.asarray(f0, np.float64) @ LUMA)
    b = lb * (1 - c)
    f = 0.04 * (1 - c) + lf * c
    sq = np.sqrt(np.maximum((b + f) ** 2 - 0.16 * b, 0.0))
    x = 2 * b / np.maximum(b + f + sq, 1e-9)             # the small root, stable as b -> 0
    lum_a = (b + f + sq) / 2                             # = b / x, the albedo's luminance
    w = lf * c / np.maximum(lf * c + 0.04 * (1 - c), 1e-9)
    hue = (base / lb[:, None]) * (1 - w[:, None]) + (np.asarray(f0, np.float64) / max(lf, 1e-6)) * w[:, None]
    A = np.clip(hue * lum_a[:, None], 0.0, 1.0)
    m = np.where(c > 0, 1 - x, 0.0)
    A = np.where((c > 0)[:, None], A, base)
    return A.astype(np.float32), m.astype(np.float32), w.astype(np.float32)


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
    ap.add_argument("--allow-missing-cc0", action="store_true",
                    help="compose without a CC0 micro source that is not in the cache (else an error)")
    ap.add_argument("--size", type=int, default=None, help="output size (default the masks'); masks are resampled")
    ap.add_argument("--seen", default=None,
                    help="seen texture from quality_gate_v2.py --write-seen (default <masks>/seen.png, or "
                         "<masks>/<name>_seen.png, if there): wear stays out of what the aim view looks at")
    ap.add_argument("--no-astc-aim", action="store_true",
                    help="skip the ASTC loop that sets each finish's micro strength on the decoded normal map")
    ap.add_argument("--tools-cache", default=None, help="astcenc cache (default $ROOMFIRE_TOOLS_CACHE)")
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
    fin = finish_map.load(rp(a.finishes))
    lib = {t["id"]: t for t in json.load(open(rp(a.library)))["textures"]}
    man = json.load(open(os.path.join(a.masks, "masks.json")))
    name = man["name"]
    dbg = os.path.join(a.out, "layers")
    if a.debug:
        os.makedirs(dbg, exist_ok=True)

    size0 = int(man["size"])
    size = a.size or size0
    scale = size0 / float(size)

    def raw(fn, nearest=True):
        """A mask at the output size: ids, coverage and the geometry nearest (one texel's own value, no
        mixing across an island's border), smooth fields by area."""
        img = pngio.read(os.path.join(a.masks, fn))
        if size != size0:
            img = cv2.resize(img, (size, size), interpolation=cv2.INTER_NEAREST if nearest else cv2.INTER_AREA)
        return img

    def mask(fn, nearest=False):
        return pngio.to_float(raw(fn, nearest))

    # ------------------------------------------------------------------ masks
    with Timer("load"):
        cov = raw("coverage.png") > 127
        part_id = raw("part_id.png").astype(np.int32)
        isl = raw("island_id.png").astype(np.int32)
        tmm = mask("texel_mm.png", True) * man["texel_mm_max"] * scale
        G = Grid(cov, isl, tmm)
        H, W = cov.shape
        idx = np.nonzero(cov)
        N = len(idx[0])
        lo, hi = (np.array(v, np.float32) for v in man["bbox_mm"])
        P = mask("position.png", True)[idx] * (hi - lo) + lo                  # model frame mm
        Nm = mask("normal_os.png", True)[idx] * 2 - 1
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
        log("%s: %dx%d (masks %d), %d covered texels, %d parts" % (name, W, H, size0, N, len(parts) - 1))
        by_part = {i: np.nonzero(pid == i)[0] for i in range(1, len(parts))}
        part_box = {}

    def anchor_pt(z, key):
        """A config point: model-frame mm, or with "frame": "part_bbox" a fraction of the "anchor"
        part's bounding box ([0, 0, 0] its min corner, [1, 1, 1] its max), so a zone follows the part
        when the model is rebuilt or moved (round 1 review S9)."""
        v = np.asarray(z[key], np.float32)
        if z.get("frame") != "part_bbox":
            return v
        i = parts.index(z["anchor"])
        if i not in part_box:
            pp = P[by_part[i]]
            part_box[i] = (pp.min(0), pp.max(0))
        lo_, hi_ = part_box[i]
        return lo_ + (hi_ - lo_) * v

    def zone_dist(z):
        return seg_dist(P, anchor_pt(z, "a"), anchor_pt(z, "b"))

    # ------------------------------------------------------------------ finishes per texel
    # the table's part keys, read as finish_map reads them: "frame (default)" is the frame, and
    # "hammer, trigger" or "grip_r / grip_l" name each part, so a batch note reaches every part it names
    wcfg = {}
    for key, val in fin["weapons"].get(name, {}).get("parts", {}).items():
        for tok in re.split(r",|\s/\s", re.sub(r"\([^)]*\)", "", key)):
            if tok.strip():
                wcfg[tok.strip()] = val
    F = fin["finishes"]
    if cc.get("finish_patch"):
        # per-asset finish overrides (compose.finish_patch: {finish: {key: value}}), deep-merged over the
        # table's entry; a null value removes the key (CorvinAR7 round 1: no cut scratches on the
        # magazine, no scuffs on the furniture). The table itself is not changed: the gate still
        # measures every finish against finishes.json.
        def merge(dst, src):
            for k_, v_ in src.items():
                if v_ is None:
                    dst.pop(k_, None)
                elif isinstance(v_, dict) and isinstance(dst.get(k_), dict):
                    merge(dst[k_], v_)
                else:
                    dst[k_] = copy.deepcopy(v_)
        F = copy.deepcopy(F)
        for fname_, patch in cc["finish_patch"].items():
            if not fname_.startswith("_"):
                merge(F.setdefault(fname_, {}), patch)
    # one reading of the table with the bake and the gate (finish_map.py); the bake's own record is
    # checked against it, and a part with no finish stops the composer
    res = finish_map.resolve(fin, name, parts[1:], cfg.get("finish_override"))
    if res["unassigned"]:
        sys.exit("compose: parts with no finish in %s weapons.%s.parts: %s" % (a.finishes, name, ", ".join(res["unassigned"])))
    part_finish = res["finish"]
    stale = {p: (man["part_finish"].get(p), f) for p, f in part_finish.items() if man["part_finish"].get(p) != f}
    if stale:
        log("WARNING the masks were baked with other finishes (bake -> table): %s" % stale)
    if res["via_default"]:
        log("parts on the weapon's default finish only: %s" % ", ".join(res["via_default"]))
    def zkey(z):
        # a zone may paint one of its finish's colour variants (sight_paint.variants.marking_red: the fire dot)
        return z["finish"] + ("/" + z["variant"] if z.get("variant") else "")

    fid_names = sorted(set(part_finish.values()) | {zkey(z) for z in cc.get("zones", [])})
    fidx = np.zeros(N, np.int32)
    for i, p in enumerate(parts[1:], start=1):
        fidx[pid == i] = fid_names.index(part_finish[p])
    for z in cc.get("zones", []):
        inz = zone_dist(z) <= z["radius_mm"]
        if z.get("parts"):
            inz &= np.isin(pid, [parts.index(q) for q in z["parts"] if q in parts])
        fidx[inz] = fid_names.index(zkey(z))

    def fspec(fname):
        return F.get(fname.split("/")[0], {})

    def fcolour(fname):
        f = fspec(fname)
        if "/" in fname:
            return np.array(f["variants"][fname.split("/", 1)[1]], np.float32)
        key = "f0_linear" if f.get("metallic") else "albedo_linear"
        return np.array(f.get(key, {}).get("target_rgb", [0.05, 0.05, 0.05]), np.float32)

    def micro_cap(fname):
        # per asset (compose.micro_max_mm {finish: mm}): a coarser grain than the default cap where the
        # finish's feature size calls for it (phosphate's crystals, feature_mm 0.08)
        return float(cc.get("micro_max_mm", {}).get(fname.split("/")[0], MICRO_MAX_MM))

    def frough(fname):
        own = cc.get("roughness", {}).get(fname.split("/")[0])
        return float(own if own is not None else fspec(fname).get("roughness", {}).get("target", 0.6))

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

    # ------------------------------------------------------------------ wood (per asset)
    # compose.wood [{"parts": [...], ...}]: a stock is one block of walnut cut to shape (wood.py): rings, fibres
    # and pores as a solid in model space, so the figure runs over the edges from one face to the next.
    grain_h = np.zeros(N, np.float32)
    in_wood = np.zeros(N, bool)
    with Timer("wood"):
        for wi, wd in enumerate(cc.get("wood", []) if "base" in layers else []):
            import wood
            t = lib[wd.get("scan", "walnut_veneer")]
            scan_path = os.path.join(a.cc0 or os.path.join(os.environ.get("TMPDIR", "/tmp"), "roomfire-cc0"),
                                     "textures", t["id"], "%s_diff_%s.%s" % (t["id"], t["resolution"], t["maps"]["Diffuse"]))
            if not os.path.isfile(scan_path):
                sys.exit("compose: missing CC0 source %s (run tools/art/texture/fetch_cc0.py)" % scan_path)
            m = np.nonzero(np.isin(pid, [parts.index(q) for q in wd["parts"] if q in parts]) & (metal < 0.5))[0]
            wa, wr, wh = wood.figure(wd, P[m], Nm[m], T[m], wood.Scan(scan_path, t["mm_per_px"]), seed + 31 * wi)
            alb[m] *= wa
            rough[m] += wr
            grain_h[m] = wh
            in_wood[m] = True

    # ------------------------------------------------------------------ shared drivers
    with Timer("drivers"):
        rub = np.zeros(N, np.float32)
        polish = np.zeros(N, np.float32)
        for z in cc.get("rub", []):
            # a capsule (a, b, radius_mm), optionally only on some parts, or whole parts (parts alone)
            inp = np.isin(pid, [parts.index(q) for q in z["parts"] if q in parts]) if z.get("parts") else True
            if "a" in z:
                d = zone_dist(z)
                r = z.get("strength", 1.0) * (1 - smoothstep(0.4 * z["radius_mm"], z["radius_mm"], d)) * inp
            else:
                r = z.get("strength", 1.0) * np.asarray(inp, np.float32)
            rub = np.maximum(rub, r)
            if z.get("polish"):
                polish = np.maximum(polish, r)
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
        # Rounded edges (opt-in, compose.edge_wear_round {"h": [h_min, h_full] 1/mm, "parts": [...]}): a
        # radius-3 slide edge has a mean curvature near 0.17 /mm, under conv_curv's thresholds and far
        # from any feature edge, so no wear ever started there (WaspVK9 round 2 review: edge wear 0.13 %
        # against the table's 1-4 %). The high's mid-scale curvature drives the edge wear on them.
        conv_round = np.zeros(N, np.float32)
        ewr = cc.get("edge_wear_round")
        if ewr:
            h0, h1 = ewr.get("h", [0.06, 0.25])
            inr = np.isin(pid, [parts.index(q) for q in ewr.get("parts", parts[1:]) if q in parts])
            conv_round = (smoothstep(h0, h1, curv[:, 1]) * inr).astype(np.float32)
        convex = np.clip(np.maximum(conv_band, conv_curv), 0, 1)
        convex_wide = 1 - smoothstep(0.5, 2.5, edge[:, 0])            # within about 2 mm of a convex edge
        concave = np.maximum(1 - smoothstep(0.2, 1.2, edge[:, 1]), smoothstep(0.3, 1.2, -curv[:, 1]))
        # What the aim view looks at (the gate's own seen weights, quality_gate_v2.py --write-seen): the
        # sight picture near the screen centre and every texel the aim view shows at some size (rear
        # sight, charging handle, the top rail's rear). No chips, scratches or dust there; a soft
        # burnish (roughness) only. Softened over about 1.5 mm so the wear fades out, not cut off.
        az = np.zeros(N, np.float32)
        seen_w = None
        seen_path = a.seen or next((q for q in (os.path.join(a.masks, "seen.png"), os.path.join(a.masks, name + "_seen.png"))
                                    if os.path.isfile(q)), None)
        aim_info = {"seen": seen_path}
        if seen_path:
            sn = pngio.read(seen_path)
            if sn.shape[0] != H:
                sn = cv2.resize(sn, (W, H), interpolation=cv2.INTER_NEAREST)
            sn = sn.astype(np.float32) / 255.0
            raw_az = np.maximum((sn[..., 2] > 0.5).astype(np.float32), smoothstep(0.04, 0.2, sn[..., 1]))
            soft = G.blur(raw_az, 1.5 / max(float(np.median(T)), 1e-6))
            az = np.clip(np.maximum(raw_az[idx], 1.5 * soft[idx]), 0, 1)
            seen_w = (sn[..., 0] ** 2 + sn[..., 1] ** 2)[idx]
            aim_info.update({"excluded_area_pct": round(100 * float((T ** 2 * (az > 0.5)).sum() / (T ** 2).sum()), 2),
                             "sight_picture_texels": int((sn[..., 2] > 0.5).sum())})
            log("aim exclusion from %s: %.2f %% of the surface" % (seen_path, aim_info["excluded_area_pct"]))
        else:
            log("WARNING no seen texture (quality_gate_v2.py --write-seen): wear is not kept out of the aim view")

    def axis_of(pi):
        ax = cc.get("axes", {}).get(parts[pi], cc.get("axes", {}).get("default", [0, 0, 1]))
        ax = np.array(ax, np.float32)
        return ax / np.linalg.norm(ax)

    report = {"name": name, "size": W, "masks_size": size0, "seed": seed, "layers": sorted(layers), "micro": a.micro,
              "finishes": {}, "part_finish": part_finish, "via_default": res["via_default"], "aim_exclusion": aim_info}

    # ------------------------------------------------------------------ micro (CC0)
    with Timer("micro"):
        cc0 = a.cc0 or os.path.join(os.environ.get("TMPDIR", "/tmp"), "roomfire-cc0")
        src_cache = {}
        missing_cc0 = []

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
                    msg = "missing CC0 source %s (run tools/art/texture/fetch_cc0.py, or set --cc0 / $ROOMFIRE_CC0)" % path
                    if not (a.allow_missing_cc0 or a.micro == "shader"):
                        sys.exit("compose: " + msg + "; --allow-missing-cc0 composes without it")
                    log("WARNING " + msg)
                    missing_cc0.append(path)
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
                        h = grain_h[m] if in_wood[m].all() else triplanar(src, P[m], Nm[m], T[m], scale, seed + 31 * k)
                        band_ = mn.get("hp_tilt_deg_p50", [0.5, 1.0])
                        target = 0.5 * (float(band_[0]) + float(band_[1]))      # the middle of the band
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
        cut_c = np.zeros(N, np.float32)          # share of the texel a scratch through the coating bares
        burn_d = np.zeros(N, np.float32)         # roughness change of scratches in the coating only
        scuff_c = np.zeros(N, np.float32)        # polymer scuffs (stress-whitened)
        rubl_c = np.zeros(N, np.float32)         # rub lines in the direction of travel (oiled parts)
        scratch_m = np.zeros(N, np.float32)      # every line (debug and report)
        if "scratch" in layers:
            # Separate polylines, not a field: each scratch starts where gear and hands drag (exposed
            # faces looking sideways or down in drag patches, the hand-contact and rub zones, near convex
            # edges), in clusters (one drag leaves a few), runs along its part's axis (some at 18 to 28
            # degrees), bends gently (the finish's curvature_deg_per_10mm), has a log-normal length
            # (most 20 to 60 mm), a sharp start and a thinning end, and breaks now and then. The table's
            # count_per_dm2 sets how many per finish; nothing starts where the aim view looks.
            side = np.abs(Nm[:, 0]) ** 2 + 0.5 * np.clip(-Nm[:, 1], 0, 1) ** 2
            patch = smoothstep(0.45, 0.7, warped(P, 25.0, 15.0, seed + 13, 3))
            dragm = np.clip(exposure * np.clip(0.25 + 0.75 * side, 0, 1) * (0.1 + 0.9 * patch)
                            + 0.7 * np.maximum(hand, rub) + 0.35 * convex_wide, 0, 1) * (1 - az)
            rng = np.random.RandomState(seed + 211)
            lines_info = {}

            def draw(fm, spec, n, kind):
                """n polylines over the texels fm (one finish); returns [(texel indices, coverage,
                burnish coverage, cut, rough delta)] per line."""
                fin_set = np.zeros(N, bool)
                fin_set[fm] = True
                wgt = dragm[fm].astype(np.float64) ** 2 + 1e-4
                prob = wgt / wgt.sum()
                n_cl = max(1, int(round(n / 3.0)))
                centres = rng.choice(fm, size=n_cl, p=prob)
                lo_w, hi_w = spec["width_mm"]
                ln = spec.get("length_mm", {})
                med, mx = float(ln.get("median", 35)), float(ln.get("max", 140))
                kap_lo, kap_hi = spec.get("curvature_deg_per_10mm", [0.0, 4.0])
                cut_lo, cut_hi = spec.get("cut_share", [0.0, 0.0])
                rd_lo, rd_hi = spec.get("burnish_rough_delta", [-0.1, -0.05])
                out = []
                for li in range(n):
                    c0 = centres[rng.randint(n_cl)]
                    pi = int(pid[c0])
                    cand_all = by_part[pi][fin_set[by_part[pi]]]
                    # the start: about 8 mm from the cluster's centre, on the same part and finish
                    off = rng.normal(0, 8.0, 3)
                    off -= Nm[c0] * float(off @ Nm[c0])
                    near = cand_all[np.argmin(np.linalg.norm(P[cand_all] - (P[c0] + off), axis=1))]
                    p0, n0 = P[near], Nm[near]
                    ax = axis_of(pi)
                    tt = ax - n0 * float(ax @ n0)
                    if np.linalg.norm(tt) < 0.35:              # a face across the axis: drag along its long side
                        alt = np.array([0, 1, 0], np.float32) if abs(n0[1]) < 0.7 else np.array([1, 0, 0], np.float32)
                        tt = alt - n0 * float(alt @ n0)
                    tt /= np.linalg.norm(tt)
                    if kind == "rub":
                        phi = math.radians(rng.normal(0, 0.5))
                    elif rng.rand() < 0.7:
                        phi = math.radians(rng.normal(0, 5.0))
                    else:
                        phi = math.radians(rng.uniform(18, 28)) * (1 if rng.rand() < 0.5 else -1)
                    t = tt * math.cos(phi) + np.cross(n0, tt) * math.sin(phi)
                    b = np.cross(n0, t)
                    L = float(np.clip(med * math.exp(0.5 * rng.randn()), 6.0, mx))
                    kap = math.radians(rng.uniform(kap_lo, kap_hi)) / 10.0 * (1 if rng.rand() < 0.5 else -1)
                    w0 = math.exp(rng.uniform(math.log(lo_w), math.log(hi_w)))
                    sv = np.arange(-L / 2, L / 2 + 0.25, 0.5)
                    th = kap * sv
                    xs = np.concatenate([[0], np.cumsum(np.cos(th[1:]) * 0.5)])
                    ys = np.concatenate([[0], np.cumsum(np.sin(th[1:]) * 0.5)])
                    i0 = len(sv) // 2
                    xs, ys = xs - xs[i0], ys - ys[i0]
                    d = P[cand_all] - p0
                    u = d @ t
                    keep = (u >= xs[0] - 0.5) & (u <= xs[-1] + 0.5)
                    cand, d, u = cand_all[keep], d[keep], u[keep]
                    v, h = d @ b, d @ n0
                    ymax = float(np.abs(ys).max())
                    wide = max(3 * w0, 1.6 * float(np.median(T[cand])) if len(cand) else 0.2, 1.0 if kind == "rub" else 0.0)
                    keep = (np.abs(v) <= ymax + wide + 1.0) & (np.abs(h) < 0.8) & (Nm[cand] @ n0 > 0.7)
                    cand, u, v = cand[keep], u[keep], v[keep]
                    if not len(cand):
                        continue
                    su = np.interp(u, xs, sv)
                    dperp = np.abs(v - np.interp(u, xs, ys)) * np.cos(kap * su)
                    q = (su + L / 2) / L
                    taper = smoothstep(0.0, 0.05, q) * (1 - smoothstep(0.55, 1.0, q)) ** 0.6
                    gaps = smoothstep(0.12, 0.32, vnoise2(su / 5.0, np.full(len(su), 0.5 + li, np.float32), seed + 223 + li))
                    Tc = T[cand]
                    wl = w0 * (0.45 + 0.55 * taper)
                    fw = np.maximum(wl, Tc)
                    cov_ = np.minimum(1.0, wl / Tc) * (1 - smoothstep(0.5 * fw, 0.5 * fw + 0.6 * Tc, dperp)) * (taper > 0.02) * gaps
                    wb = np.maximum(3 * wl, 1.6 * Tc)
                    cov_b = (1 - smoothstep(0.5 * wb, 0.5 * wb + 0.6 * Tc, dperp)) * (taper > 0.02) * gaps
                    cut = bool(rng.rand() < rng.uniform(cut_lo, cut_hi)) if cut_hi > 0 else False
                    out.append((cand, cov_.astype(np.float32), cov_b.astype(np.float32), cut, rng.uniform(rd_lo, rd_hi), L))
                return out

            for k, fname in enumerate(fid_names):
                fm = np.nonzero(fidx == k)[0]
                w = fspec(fname).get("wear", {})
                if not len(fm):
                    continue
                area_dm2 = float((T[fm] ** 2).sum()) / 1e4
                jobs = []
                sc = w.get("scratches")
                if sc and isinstance(sc.get("length_mm"), dict):
                    jobs.append(("scratch", sc, int(round(rng.uniform(*sc["count_per_dm2"]) * area_dm2))))
                if w.get("scuffs"):
                    jobs.append(("scuff", SCUFF, int(round(rng.uniform(*SCUFF["count_per_dm2"]) * area_dm2))))
                if w.get("rub_lines"):
                    rl = w["rub_lines"]
                    covm = 0.5 * (rl.get("coverage_pct", [3, 10])[0] + rl.get("coverage_pct", [3, 10])[1]) / 100.0
                    n_r = int(round(covm * area_dm2 * 1e4 / (2.5 * RUB["length_mm"]["median"])))
                    jobs.append(("rub", RUB, max(2, n_r)))
                for kind, spec, n in jobs:
                    lines = draw(fm, spec, n, kind) if n > 0 else []
                    info = {"lines": len(lines), "per_dm2": round(len(lines) / max(area_dm2, 1e-9), 2),
                            "length_mm_p10_p50_p90": [round(float(np.percentile([l[5] for l in lines], q)), 1)
                                                      for q in (10, 50, 90)] if lines else None}
                    for cand, cv, cb, cut, rdel, L in lines:
                        scratch_m[cand] = np.maximum(scratch_m[cand], np.maximum(cv, 0.5 * cb))
                        if kind == "scratch":
                            if cut:
                                cut_c[cand] = 1 - (1 - cut_c[cand]) * (1 - cv)
                            else:
                                burn_d[cand] = np.minimum(burn_d[cand], rdel * cb)
                        elif kind == "scuff":
                            scuff_c[cand] = np.maximum(scuff_c[cand], cv)
                        else:
                            rubl_c[cand] = np.maximum(rubl_c[cand], cb)
                    if kind == "scratch":
                        info["cut"] = int(sum(1 for l in lines if l[3]))
                    lines_info.setdefault(fname, {})[kind] = info
                # the finish's material changes
                aimk = 1 - az[fm]
                if cut_c[fm].any():
                    tgt = w.get("edge_wear", {}).get("to", "bare_aluminium").split(" ")[-1]
                    cc_ = cut_c[fm] * aimk
                    cc_ = np.where(cc_ >= 0.03, cc_, 0.0)       # a trace under 3 % of a texel is not drawn
                    A_, m_, ws = metal_cover(alb[fm], cc_, fcolour(tgt))
                    alb[fm], metal[fm] = A_, np.maximum(metal[fm], m_)
                    rough[fm] = rough[fm] * (1 - ws) + CUT_ROUGH * ws
                    height[fm] -= 0.006 * cc_
                    lines_info[fname]["scratch"]["cut_area_pct"] = round(100 * float((T[fm] ** 2 * cc_).sum()) / (area_dm2 * 1e4), 4)
                if burn_d[fm].any():
                    rough[fm] += burn_d[fm] * aimk
                    lines_info[fname]["scratch"]["burnish_area_pct"] = round(
                        100 * float((T[fm] ** 2 * (burn_d[fm] < -0.02)).sum()) / (area_dm2 * 1e4), 3)
                if scuff_c[fm].any():
                    k_ = 0.6 * scuff_c[fm] * aimk
                    alb[fm] = np.maximum(alb[fm], alb[fm] * (1 - k_[:, None]) + 0.07 * k_[:, None])
                    rough[fm] += 0.04 * k_
                if rubl_c[fm].any():
                    rc = 0.35 * rubl_c[fm] * aimk
                    A_, m_, ws = metal_cover(alb[fm], rc, fcolour(w["rub_lines"].get("to", "bare_steel")))
                    alb[fm], metal[fm] = A_, np.maximum(metal[fm], m_)
                    rough[fm] -= 0.12 * rubl_c[fm] * aimk
            report["scratches"] = lines_info
            for fname, e in lines_info.items():
                log("lines %-18s %s" % (fname, json.dumps(e)))

    # ------------------------------------------------------------------ edge wear
    with Timer("wear"):
        chips = np.zeros(N, np.float32)
        if "wear" in layers:
            # Edge wear starts at a convex edge (bake edge distance, or high curvature on rounded edges)
            # and reaches a noisy depth into the face, in clusters along the edge, weighted to where hands
            # and gear rub. Its shape is the finish's (finishes.json edge_wear.shape):
            #   chips    separate chips (shapes of about 2 mm inside clusters of about 8 mm), each at least
            #            0.6 mm wide and long and 2.5 texels (an opening removes anything thinner: no
            #            stripes down a face, no ragged one-texel teeth), the bare metal dull and matte
            #   streaks  the same, stretched 4 x along the part's axis (a magazine's drag streaks)
            #   burnish  no chips: a soft rubbed band where the coating thins and the metal grows through
            # depth(t) = band_max * ((s - t) / (1 - t))^0.6 with s the product of the weights and the
            # noise; t is solved per finish so the worn area is the middle of the table's coverage_pct.
            # Nothing wears where the aim view looks (az): the sight picture keeps its coating.
            # a polish zone is not a chip zone: its texels leave the contact-or-rub budget (else the chip
            # budget for the zones finds no room there and the finish's coverage collapses)
            rubc = rub * (1 - smoothstep(0.15, 0.4, polish))
            handc = hand * (1 - smoothstep(0.15, 0.4, polish))
            wgt_all = 0.04 + 0.96 * np.clip(np.maximum(handc, rubc) + 0.1 * exposure, 0, 1)
            wgt_all *= 0.75 + 0.25 * (1 - thick)        # thin lips and flanges chip first
            # faces that look back at the shooter (config compose.shelter_toward, default against the
            # bore) are sheltered from knocks by the body and the stock
            sh = np.asarray(cc.get("shelter_toward", [-v for v in cc.get("axes", {}).get("default", [0, 0, 1])]),
                            np.float32)
            sh /= max(float(np.linalg.norm(sh)), 1e-6)
            wgt_all *= 1 - 0.85 * smoothstep(0.3, 0.8, Nm @ sh)
            wgt_all *= 1 - smoothstep(0.2, 0.5, az)        # none at all once the aim view's share is half
            # polish zones (serrations, grooves) do not chip: a chip there filled the valleys and read as
            # paint splatter across the grooves (WaspVK9 round 1 review); they polish on the crests below
            wgt_all *= 1 - smoothstep(0.15, 0.4, polish)
            part_ax = np.zeros((N, 3), np.float32)
            for i in range(1, len(parts)):
                part_ax[by_part[i]] = axis_of(i)
            for k, fname in enumerate(fid_names):
                ew = fspec(fname).get("wear", {}).get("edge_wear")
                fm = np.nonzero(fidx == k)[0]
                if not ew or not len(fm):
                    continue
                shape = ew.get("shape", "chips")
                band = ew.get("band_mm", [0.3, 1.0])
                # distance from a convex edge: the feature edges', or on rounded edges the detector
                # does not see, how far the curvature is from sharp
                ed = np.minimum(edge[fm, 0], (1 - np.maximum(conv_curv[fm], conv_round[fm])) * band[1] * 3)
                ci = fm[ed < band[1]]
                e = ed[ed < band[1]]
                fa = float((T[fm] ** 2).sum())
                if not len(ci):
                    continue
                Pn = P[ci]
                if shape == "streaks":
                    axc = part_ax[ci]
                    Pn = Pn - 0.75 * (Pn * axc).sum(1, keepdims=True) * axc
                # two scales, so the chips along a long edge come in runs of irregular length (a
                # single 1.8 mm noise leaves evenly spaced dashes down a straight edge)
                nz = smoothstep(0.38, 0.62, 0.55 * warped(Pn, 1.8, 1.5, seed + 91, 3)
                                + 0.45 * warped(Pn, 5.0, 3.5, seed + 93, 2))
                clw = warped(Pn, 8.0, 5.0, seed + 97, 2)
                cl = smoothstep(0.5, 0.64, clw)
                s = wgt_all[ci] * cl * (nz if shape != "burnish" else 0.5 + 0.5 * nz)
                ar = T[ci] ** 2
                cov_t = 0.5 * (ew["coverage_pct"][0] + ew["coverage_pct"][1]) / 100.0 * fa
                fw = 0.5 * T[ci]
                # the opening that keeps only chips of the minimum size, in texels of this finish
                tmed = float(np.median(T[ci]))
                min_mm = 0.6 if shape == "chips" else 0.3
                kpx = int(max(3, math.ceil(max(min_mm / tmed, 2.5))))
                kpx += 1 - kpx % 2
                kern = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (kpx, kpx))
                ry, rx = idx[0][ci], idx[1][ci]
                y0, y1, x0, x1 = ry.min() - kpx, ry.max() + kpx + 1, rx.min() - kpx, rx.max() + kpx + 1
                y0, x0 = max(y0, 0), max(x0, 0)
                sub = np.zeros((min(y1, H) - y0, min(x1, W) - x0), np.float32)

                def opened(c):
                    if shape == "burnish":
                        return c
                    sub[:] = 0
                    sub[ry - y0, rx - x0] = c
                    return cv2.morphologyEx(sub, cv2.MORPH_OPEN, kern)[ry - y0, rx - x0]

                def chip(t):
                    dpt = band[1] * np.clip((s - t) / (1 - t), 0, 1) ** 0.6
                    if shape == "burnish":
                        return dpt, (1 - smoothstep(0.2 * dpt, dpt + fw, e)) * (dpt > 0)
                    return dpt, opened(smoothstep(-fw, fw, dpt - e) * (dpt > 0))

                # Two budgets: the table's share of the worn area inside the hand-contact and rub zones
                # (its minimum plus 10 points) is solved there first, the rest outside them, so the wear
                # sits where hands and gear touch. Each budget is met by bisection on t.
                zone = np.maximum(handc[ci], rubc[ci]) > 0.2
                share_in = min(0.95, (ew.get("in_contact_or_rub_mask_min_pct") or 60) / 100.0 + 0.1)
                # when the zones' edges cannot hold that share of the table's minimum once chips under
                # the minimum size are gone, the clusters along the edge widen (their threshold comes
                # down in steps) before the coverage is allowed under the table's low end
                cl_thr = 0.5
                cap = float((ar[zone] * chip(0.0)[1][zone]).sum())
                while cap < 1.1 * share_in * ew["coverage_pct"][0] / 100.0 * fa and cl_thr > 0.15 and shape != "burnish":
                    cl_thr -= 0.06
                    s = wgt_all[ci] * smoothstep(cl_thr, cl_thr + 0.14, clw) * nz
                    cap = float((ar[zone] * chip(0.0)[1][zone]).sum())
                # when the zones' edges still cannot hold that share of the middle coverage, the coverage
                # comes down towards the table's low end rather than the wear spilling out of them
                cov_t = max(ew["coverage_pct"][0] / 100.0 * fa, min(cov_t, cap / share_in))
                if shape != "burnish":
                    cov_t *= 1.03                             # the merged opening below trims 1 to 2 %
                dpt = np.zeros(len(ci), np.float32)
                c = np.zeros(len(ci), np.float32)
                rest = cov_t
                for g, budget in ((zone, share_in * cov_t), (~zone, None)):
                    if not g.any():
                        continue
                    budget = rest if budget is None else budget
                    lo_t, hi_t = 0.0, 0.999
                    for _ in range(22):
                        mid = 0.5 * (lo_t + hi_t)
                        if float((ar[g] * chip(mid)[1][g]).sum()) > budget:
                            lo_t = mid
                        else:
                            hi_t = mid
                    d_, c_ = chip(hi_t)
                    dpt[g], c[g] = d_[g], c_[g]
                    rest = max(0.0, cov_t - float((ar * c).sum()))
                if shape != "burnish":
                    c = opened(c)                             # the two budgets' chips, merged, at size
                chips[ci] = np.maximum(chips[ci], c)
                tgt = ew.get("to", "bare_aluminium").split(" ")[-1]
                f0 = fcolour(tgt)
                metal_fin = bool(fspec(fname).get("metallic"))
                if shape == "burnish":
                    # the coating rubs thin: a little of the metal under it, and polish
                    if metal_fin:
                        k_ = (0.4 * c)[:, None]
                        alb[ci] = alb[ci] * (1 - k_) + f0 * k_
                    else:
                        A_, m_, ws = metal_cover(alb[ci], 0.4 * c, f0)
                        alb[ci], metal[ci] = A_, np.maximum(metal[ci], m_)
                    rough[ci] -= 0.15 * c
                else:
                    # a chip's floor: dull, matte bare metal, grimier towards its middle; its rim a
                    # partial texel of metal (metal_cover), never a lighter dielectric
                    core = smoothstep(0.4, 1.0, (dpt - e) / np.maximum(dpt, 1e-6))
                    A_, m_, ws = metal_cover(alb[ci], c, f0 * CHIP_F0)
                    A_ *= (1 - 0.3 * core * c)[:, None]
                    alb[ci] = A_
                    metal[ci] = np.maximum(metal[ci], m_) if not metal_fin else metal[ci]
                    rough[ci] = rough[ci] * (1 - ws) + CHIP_ROUGH * ws
                    height[ci] -= 0.03 * c
                inside = np.maximum(handc[ci], rubc[ci]) > 0.2
                got = float((ar * c).sum())
                n_chips = None
                if shape != "burnish":
                    sub[:] = 0
                    sub[ry - y0, rx - x0] = c > 0.5
                    n_chips = int(cv2.connectedComponents(sub.astype(np.uint8))[0] - 1)
                report["finishes"].setdefault(fname, {})["edge_wear"] = {
                    "shape": shape, "coverage_pct": round(100 * got / fa, 3), "target_pct": ew["coverage_pct"],
                    "in_contact_or_rub_pct": round(100 * float((ar * c * inside).sum()) / max(got, 1e-9), 1),
                    "in_contact_or_rub_min_pct": ew.get("in_contact_or_rub_mask_min_pct"),
                    "in_aim_view_pct": round(100 * float((ar * c * (az[ci] > 0.5)).sum()) / max(got, 1e-9), 3),
                    "chipped_share_of_edge_band_pct": round(100 * got / max(float(ar[e < band[0] * 2].sum()), 1e-9), 1),
                    "min_size_mm": min_mm if shape != "burnish" else None, "opening_px": kpx if shape != "burnish" else None,
                    "chips": n_chips, "cluster_threshold": round(cl_thr, 2), "to": tgt}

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
                # a handled surface is polished across the patch the hand rests on, falling off only at
                # its rim (the contact mask's median inside the zones is about 0.4; round 1 measured the
                # proportional polish at -0.026, under half the table's low end)
                amt = smoothstep(0.05, 0.5, hand[m])
                if "burnish" in w:
                    amt = np.maximum(amt, 0.5 * convex[m] * (0.3 + 0.7 * drive[m]))
                var = fbm3(P[m] / 4.0, 2, seed + 111)
                rough[m] += amt * (rd[1] + (rd[0] - rd[1]) * var)
                # where the aim view looks the polish is roughness only (the sight picture keeps its tone)
                alb[m] *= (1 + amt * (1 - az[m]) * (am[0] - 1 + (am[1] - am[0]) * var))[:, None]

    # ------------------------------------------------------------------ dents in wood
    with Timer("wood"):
        if in_wood.any() and "wear" in layers:
            # knocks on the edges and where the stock is carried bare lighter wood; grime stays in the seams
            wm = np.nonzero(in_wood)[0]
            where = np.clip(0.75 * convex_wide[wm] + 0.5 * rub[wm] + 0.12 * exposure[wm], 0, 1) * (1 - az[wm])
            spots = smoothstep(0.70, 0.76, vnoise3(P[wm] / np.array([1.5, 1.5, 2.6], np.float32), seed + 451))
            spots *= smoothstep(0.50, 0.64, fbm3(P[wm] / 24.0, 2, seed + 457)) * smoothstep(0.2, 0.6, where)
            worn = conv_band[wm] * smoothstep(0.42, 0.68, fbm3(P[wm] / 10.0, 3, seed + 461)) * where
            bare = np.clip(spots + 0.7 * worn, 0, 1)
            dm_ = fspec(part_finish[parts[int(pid[wm[0]])]]).get("wear", {}).get("dings", {}).get("albedo_mult", [1.25, 1.6])
            alb[wm] *= (1 + bare * (0.5 * (dm_[0] + dm_[1]) - 1))[:, None]
            rough[wm] += 0.08 * bare
            height[wm] -= 0.05 * spots
            alb[wm] *= (1 - 0.38 * concave[wm] - 0.22 * np.clip(cavity[wm] * 1.5, 0, 1))[:, None]
            report["wood"] = {"bare_pct": round(100 * float((T[wm] ** 2 * bare).sum() / (T[wm] ** 2).sum()), 2)}

    # ------------------------------------------------------------------ crest polish
    with Timer("polish"):
        if "wear" in layers and polish.any():
            # Racking and handling polish on the convex crests of a polish zone: the coating rubs smooth
            # and a little lighter only where it stands proud (convex, not in a cavity), a thin line along
            # each ridge; the valleys keep the full coating. Dielectric and capped at L* 38 (worn black
            # oxide and resin show dark grey steel, never white), roughness down 0.15 at most.
            crest = smoothstep(0.35, 0.85, convex) * (1 - smoothstep(0.1, 0.3, cavity)) * (1 - concave)
            k = np.clip(polish * crest * (1 - smoothstep(0.2, 0.5, az)), 0, 1) * (metal < 0.5)
            grey = 0.1                                  # linear: L* 37.8
            lum = alb @ np.array([0.2126, 0.7152, 0.0722], np.float32)
            lift = np.clip((grey - lum) / np.maximum(grey, 1e-6), 0, 1)
            alb += (grey - alb) * (0.55 * k * lift)[:, None]
            rough -= 0.15 * k
            report["polish"] = {"texels": int((k > 0.25).sum()), "max_lstar": round(float(lstar(float(
                (alb[k > 0.25] @ np.array([0.2126, 0.7152, 0.0722], np.float32)).max()))), 1) if (k > 0.25).any() else None}
            log("polish crests %d texels" % int((k > 0.25).sum()))

    # ------------------------------------------------------------------ edge crests (per asset)
    with Timer("crest"):
        if "wear" in layers and cc.get("crest"):
            # Hard-coat edge polish (compose.crest, CorvinAR7 round 1 review): a dark finish reads on a
            # phone only by the speculars of its edges, so every convex edge of the listed parts is rubbed
            # smoother over band_mm (1.5 to 3 mm, varying along the edge, broken by a noise so it is
            # never an even outline), lighter towards lift_to (a dielectric grey, far under the gate's
            # worn ratio: polish, not bare metal). A rail's teeth (pitch_mm along the bore above
            # pitch_above_mm) each draw their own value: most stay plain, a few are rubbed, heavier
            # where the hand is, so no tooth repeats its neighbour. Nothing where the aim view looks.
            lumw = np.array([0.2126, 0.7152, 0.0722], np.float32)
            crest_rep = []
            for ci_, cz in enumerate(cc["crest"]):
                inp = np.isin(pid, [parts.index(q) for q in cz["parts"] if q in parts])
                b0, b1 = cz.get("band_mm", [1.5, 3.0])
                bw = b0 + (b1 - b0) * fbm3(P / 9.0, 2, seed + 301 + ci_)
                w = (1 - smoothstep(0.35 * bw, bw, edge[:, 0])) * (1 - smoothstep(0.1, 0.3, cavity)) * (1 - concave)
                w *= smoothstep(0.25, 0.75, 0.35 + 0.65 * fbm3(P / 3.0, 2, seed + 307 + ci_))
                if cz.get("pitch_mm"):
                    ax_ = int(cz.get("pitch_axis", 2))
                    t_ = np.floor((P[:, ax_] - float(cz.get("phase_mm", 0.0))) / float(cz["pitch_mm"])).astype(np.int64)
                    hsh = np.mod(t_ * 2654435761 + (seed + ci_) * 40503, 1000003).astype(np.float32) / 1000003.0
                    tooth = np.clip(smoothstep(float(cz.get("untouched", 0.6)), 1.0, hsh) + 0.7 * hand, 0, 1)
                    on_rail = P[:, 1] >= float(cz.get("pitch_above_mm", -1e9))
                    w = np.where(on_rail, w * tooth, w)
                k = np.clip(w * float(cz.get("strength", 1.0)), 0, 1) * inp * (1 - smoothstep(0.2, 0.5, az)) * (metal < 0.5)
                rough -= float(cz.get("rough_delta", 0.18)) * k
                grey = float(cz.get("lift_to", 0.07))
                lum = alb @ lumw
                lift = np.clip((grey - lum) / np.maximum(grey, 1e-6), 0, 1)
                alb += (grey - alb) * (float(cz.get("lift", 0.5)) * k * lift)[:, None]
                crest_rep.append({"parts": cz["parts"], "texels": int((k > 0.25).sum()),
                                  "area_cm2": round(float((T ** 2 * (k > 0.25)).sum()) / 100.0, 2)})
            report["crest"] = crest_rep
            log("crests %s" % json.dumps(crest_rep))

    # ------------------------------------------------------------------ carbon
    with Timer("carbon"):
        carbon = np.zeros(N, np.float32)
        if "carbon" in layers:
            for z in cc.get("carbon", []):
                d = zone_dist(z)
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
                d = zone_dist(z)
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
            dust *= 1 - az                             # and the sight picture is kept clean
            for part_, k_ in (cc.get("dust") or {}).items():     # compose.dust {part: factor}
                dust[pid == parts.index(part_)] *= k_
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
            alb *= (1 + 0.03 * smudge * (1 - az))[:, None]

    # ------------------------------------------------------------------ markings
    with Timer("markings"):
        marks = np.zeros(N, np.float32)
        inked = []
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
                c = anchor_pt(mk, "center")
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
                if mk.get("paint"):         # a painted fill: one of sight_paint's variants (safe white, fire red)
                    inked.append((s, v, np.array(F["sight_paint"]["variants"][mk["paint"]], np.float32)))
                log("marking %-12r on %d texels" % (mk["text"], int((v > 0.5).sum())))
            # an engraving holds grime (darker, the default); a roll mark's fill can read a little lighter
            # and duller (compose.marking_albedo_mult, CorvinAR7: +5 L*)
            alb *= (1 + (float(cc.get("marking_albedo_mult", 0.92)) - 1) * marks)[:, None]
            rough += 0.05 * marks
            for s, v, colour in inked:
                alb[s] += (colour - alb[s]) * v[:, None]
                rough[s] += (0.65 - rough[s]) * v

    # ------------------------------------------------------------------ normals
    with Timer("normal"):
        base_n = nts / np.maximum(np.linalg.norm(nts, axis=2, keepdims=True), 1e-6)

        def build(amps):
            """The composed normal: the high bake, then (reoriented normal mapping) the relief of every
            layer with each finish's micro at its amplitude (mm per unit of its high-passed source)."""
            hmap = np.zeros((H, W), np.float32)
            hh = height.copy()
            for fname, (m, h, target) in micro_info.items():
                hh[m] += amps[fname] * h
            hmap[idx] = hh
            du, dv = G.grad(hmap)
            det = np.stack([-du / np.maximum(tmm, 1e-6), -dv / np.maximum(tmm, 1e-6), np.ones_like(du)], -1)
            del du, dv, hmap
            det /= np.linalg.norm(det, axis=2, keepdims=True)
            t = base_n + np.array([0, 0, 1], np.float32)
            det *= np.array([-1, -1, 1], np.float32)
            n_ = t * ((t * det).sum(2, keepdims=True) / np.maximum(t[:, :, 2:3], 1e-6)) - det
            n_ /= np.maximum(np.linalg.norm(n_, axis=2, keepdims=True), 1e-6)
            n_[~cov] = (0, 0, 1)
            return n_

        sig_hp = 1.0 / max(float(np.median(T)), 1e-6)       # finishes.json hp_tilt: 1 mm on the surface
        wts = seen_w if seen_w is not None and seen_w.sum() > 0 else T ** 2

        def hp_p50(n_img):
            """Per finish, the (seen-weighted, as gate v2) median high-pass tilt of a normal map."""
            mean_n = G.blur(n_img, sig_hp)
            mean_n /= np.maximum(np.linalg.norm(mean_n, axis=2, keepdims=True), 1e-6)
            hp_ = np.degrees(np.arccos(np.clip((n_img * mean_n).sum(2), -1, 1)))[idx]
            out = {}
            for fname, (m, h, target) in micro_info.items():
                ww = wts[m] if wts[m].sum() > 0 else T[m] ** 2
                o = np.argsort(hp_[m])
                cw = np.cumsum(ww[o])
                out[fname] = float(hp_[m][o][np.searchsorted(cw, 0.5 * cw[-1])])
            return out, hp_

        # first guess: each finish's micro alone at the middle of its hp_tilt band
        tilt_info = {}
        amps = {}
        if micro_info:
            hmap = np.zeros((H, W), np.float32)
            for fname, (m, h, target) in micro_info.items():
                hmap[idx[0][m], idx[1][m]] = h
            du, dv = G.grad(hmap)
            slope = np.hypot(du[idx], dv[idx]) / np.maximum(T, 1e-6)          # per unit amplitude (mm / mm)
            del hmap, du, dv
            for fname, (m, h, target) in micro_info.items():
                med = float(np.median(slope[m])) if len(m) else 0.0
                amps[fname] = min(math.tan(math.radians(target)) / max(med, 1e-6), micro_cap(fname))
                tilt_info[fname] = {"target_deg": round(target, 3), "unit_slope_median": round(med, 4),
                                    "amplitude_mm_first": round(amps[fname], 5)}
        nrm = build(amps)
        # The phone samples the normal map after ASTC (the block ArtImportRules.cs ships), which flattens
        # the finest relief: each finish's amplitude is set again on the decoded map so its seen median
        # lands in the middle of its band as the gate measures it (round 1 review S3).
        if micro_info and not a.no_astc_aim:
            try:
                import astc
                block = astc.shipped_blocks(REPO)["_Normal"]
                tmpd = os.path.join(a.out, ".astc_aim")
                os.makedirs(tmpd, exist_ok=True)
                for it in range(2):
                    src_ = os.path.join(tmpd, "n.png")
                    pngio.write(src_, G.fill(nrm * 0.5 + 0.5), 8)
                    astc.roundtrip(src_, os.path.join(tmpd, "n_astc.png"), block, "linear", cache=a.tools_cache)
                    dec = pngio.to_float(pngio.read(os.path.join(tmpd, "n_astc.png")))[..., :3] * 2 - 1
                    dec /= np.maximum(np.linalg.norm(dec, axis=2, keepdims=True), 1e-6)
                    got, _ = hp_p50(dec)
                    del dec
                    for fname, (m, h, target) in micro_info.items():
                        r_ = float(np.clip(target / max(got[fname], 1e-3), 0.5, 2.5))
                        tilt_info[fname].setdefault("astc_p50_iter", []).append(round(got[fname], 3))
                        amps[fname] = min(amps[fname] * r_, micro_cap(fname))
                    nrm = build(amps)
                pngio.write(src_, G.fill(nrm * 0.5 + 0.5), 8)
                astc.roundtrip(src_, os.path.join(tmpd, "n_astc.png"), block, "linear", cache=a.tools_cache)
                dec = pngio.to_float(pngio.read(os.path.join(tmpd, "n_astc.png")))[..., :3] * 2 - 1
                dec /= np.maximum(np.linalg.norm(dec, axis=2, keepdims=True), 1e-6)
                got, _ = hp_p50(dec)
                del dec
                for fname in micro_info:
                    tilt_info[fname]["astc_p50_final"] = round(got[fname], 3)
                    tilt_info[fname]["astc_block"] = block
                shutil.rmtree(tmpd, ignore_errors=True)
            except Exception as ex:                    # no encoder (offline, no cache): the PNG's numbers stand
                log("WARNING ASTC aim skipped: %s" % ex)
        for fname in micro_info:
            tilt_info[fname]["amplitude_mm"] = round(amps[fname], 5)
            tilt_info[fname]["capped"] = bool(amps[fname] >= micro_cap(fname) - 1e-9)
        del base_n

    # ------------------------------------------------------------------ cavity darkening (per asset)
    # compose.cavity_darken [{"parts": [...], "amount": a}]: the fine occlusion (ao.png R, the bake's
    # smallest radius) darkens the albedo in the listed parts' pockets, so a checkered field reads as
    # dark diamond pockets round lighter lands (WaspVK9 round 2 review: soft noisy bumps); the normal map
    # alone shows them only where the light grazes.
    for cd in cc.get("cavity_darken", []):
        inp = np.isin(pid, [parts.index(q) for q in cd["parts"] if q in parts])
        occf = np.clip(1.0 - ao[:, 0], 0.0, 1.0)
        alb *= (1.0 - float(cd.get("amount", 0.5)) * smoothstep(0.05, 0.6, occf) * inp)[:, None]
        report.setdefault("cavity_darken", []).append({"parts": cd["parts"], "texels": int((inp & (occf > 0.2)).sum())})

    # ------------------------------------------------------------------ pack and write
    with Timer("write"):
        # floor just under the finish table's smoothest range (brass 0.22): RoomfireWeapon has no smoothness
        # cap since DECISIONS 119 (geometric specular AA keeps edges and sub-pixel detail from sparkling)
        rough = np.clip(rough, 0.2, 1.0)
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
                c_ = finish_map.contrast(pr, ca, ra, cb, rb)            # the gate's own test
                pairs.append({"a": pr["a"], "b": pr["b"], "dLstar": round(c_["dLstar"], 2), "dRough": round(c_["dRough"], 3),
                              "dChroma": round(c_["dChroma"], 2), "judged": finish_map.judged(pr), "passes": c_["pass"]})
        report["pairs"] = pairs
        report["layer_coverage_pct"] = {k: round(100 * float((v > 0.5).mean()), 3) for k, v in
                                        (("chips", chips), ("scratch", scratch_m), ("carbon", carbon), ("oil", oil),
                                         ("dust", dust / 0.45), ("smudge", smudge), ("markings", marks))}

        try:
            import astc as astc_mod
            blocks = astc_mod.shipped_blocks(REPO)
            mem = {k[1:] + "_astc" + b: round(astc_mod.memory_bytes(W, H, b) / 2 ** 20, 2)
                   for k, b in blocks.items() if k in ("_BaseColor", "_MetallicSmoothness", "_Normal")}
            mem["total_shipped"] = round(sum(mem.values()), 2)
            report["memory_mib"] = mem
        except Exception as ex:                        # the import rules moved: say so, do not guess
            report["memory_mib"] = {"error": str(ex)}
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
                                                                  {True: "ok", False: "FAIL", None: "not judged"}[p["passes"]]))
    log("timings %s" % json.dumps(TIMES))
    return report


if __name__ == "__main__":
    main()

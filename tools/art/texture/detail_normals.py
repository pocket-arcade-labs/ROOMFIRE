#!/usr/bin/env python3
"""
Build the weapon shader's tiling detail normals from the CC0 library (art pipeline v2, DECISIONS 119).

    python3 tools/art/texture/detail_normals.py [--cc0 <cache dir>] [--out <png>] [--report <json>]
                                                [--preview <png>]

RoomfireWeapon reads a detail class from MetallicSmoothness.B (compose.py's DETAIL_CLASS: 0 none,
1/3 grain, 2/3 stipple, 3/3 grit) and adds one of three tiling normals, all on one Texture2DArray
sample. This script writes those three as one strip, three 256 x 256 tiles side by side
(Assets/Roomfire/Art/Shared/RoomfireDetail_Normals.png, 768 x 256), which ArtImportRules imports as a
three-slice Texture2DArray (Default type, linear, mips, ASTC 4x4 on device).

Each slice (detail_normals.json) is one CC0 displacement scan from tools/art/texture/library.json:
  1. a square crop of the scan the size the library's detail_tile scale lays over TILE_MM of the
     weapon (covers_mm / crop_px per source pixel),
  2. made periodic (Moisan's periodic plus smooth decomposition: the smooth part that carries the
     crop's edge jumps is removed, so the tile has no seam),
  3. resampled to 256 px in the Fourier domain (exact for a periodic image: the spectrum is cut at
     the new Nyquist frequency, no blur kernel),
  4. high-passed (a Gaussian in the frequency domain, highpass_mm the spatial sigma): what is left is
     the band under the 4K map's texel that the composed map cannot hold, so the tile never repeats
     the composed micro-normal's shapes or reads as a pattern across a part; heights beyond clip_sd
     deviations are compressed (tanh), so no lone pit or granule marks the tile's period,
  5. turned into a tangent-space normal (OpenGL, green up, Unity's convention) by spectral
     derivatives, its slope scaled so the tile's median tilt is STORE_TILT_DEG.
The shader scales each slice's x and y by its own strength (_DetailStrengths, x grain, y stipple,
z grit), so the stored tilt is only the 8-bit encoding's range: 8 degrees keeps the quantisation step
(about 0.45 degrees at 1/127) far under the weakest tilt the shader asks for once scaled.

The sources are data: they are read as images only (pngio, numpy) and nothing in the cache is
executed. Deterministic: the same cache writes the same bytes. Licences: every source is CC0; the
report and detail_normals.json credit each one (author, page, files_hash).
"""
import argparse
import json
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
import pngio  # noqa: E402

RECIPE = os.path.join(HERE, "detail_normals.json")
LIBRARY = os.path.join(HERE, "library.json")
OUT = os.path.join(REPO, "Assets", "Roomfire", "Art", "Shared", "RoomfireDetail_Normals.png")
TILE = 256
LICENCES = {"CC0-1.0", "CC-BY-4.0", "CC-BY-SA-4.0", "PD"}


def default_cc0():
    return os.environ.get("ROOMFIRE_CC0") or os.path.join(os.environ.get("TMPDIR", "/tmp"), "roomfire-cc0")


def periodic(u):
    """Moisan's periodic component of u: u minus the smooth image whose Laplacian is u's edge jumps."""
    h, w = u.shape
    v = np.zeros_like(u)
    v[0, :] += u[-1, :] - u[0, :]
    v[-1, :] += u[0, :] - u[-1, :]
    v[:, 0] += u[:, -1] - u[:, 0]
    v[:, -1] += u[:, 0] - u[:, -1]
    q = np.arange(h)[:, None]
    r = np.arange(w)[None, :]
    den = 2.0 * np.cos(2.0 * np.pi * q / h) + 2.0 * np.cos(2.0 * np.pi * r / w) - 4.0
    den[0, 0] = 1.0
    s = np.fft.fft2(v) / den
    s[0, 0] = 0.0
    return u - np.real(np.fft.ifft2(s))


def fourier_resample(u, n):
    """A periodic square image resampled to n x n by cutting (or padding) its centred spectrum."""
    m = u.shape[0]
    f = np.fft.fftshift(np.fft.fft2(u))
    c, k = m // 2, n // 2
    if n <= m:
        g = f[c - k:c - k + n, c - k:c - k + n].copy()
        if n % 2 == 0:                       # the new Nyquist row and column hold both signs' energy
            g[0, :] = np.real(g[0, :])
            g[:, 0] = np.real(g[:, 0])
    else:
        g = np.zeros((n, n), complex)
        g[k - c:k - c + m, k - c:k - c + m] = f
    return np.real(np.fft.ifft2(np.fft.ifftshift(g))) * (n * n) / (m * m)


def highpass(u, sigma_px):
    """u minus its Gaussian blur of spatial sigma sigma_px, applied in the frequency domain (periodic)."""
    n = u.shape[0]
    fx = np.fft.fftfreq(n)[None, :]
    fy = np.fft.fftfreq(n)[:, None]
    lo = np.exp(-2.0 * (np.pi * sigma_px) ** 2 * (fx * fx + fy * fy))
    return np.real(np.fft.ifft2(np.fft.fft2(u) * (1.0 - lo)))


def slopes(h):
    """Spectral d h / d x (columns, +u) and d h / d row (rows run down the image, -v)."""
    n = h.shape[0]
    k = 2j * np.pi * np.fft.fftfreq(n)
    H = np.fft.fft2(h)
    dx = np.real(np.fft.ifft2(H * k[None, :]))
    dr = np.real(np.fft.ifft2(H * k[:, None]))
    return dx, dr


def tilt_deg(n):
    return np.degrees(np.arccos(np.clip(n[..., 2], -1.0, 1.0)))


def normal_tile(height, store_tilt_deg):
    """Tangent-space normals (x right = +u, y up = +v, z out) of a periodic height, scaled so the
    median tilt is store_tilt_deg. Row 0 is the top of the image (v = 1)."""
    dx, dr = slopes(height)
    # h(u, v): n ~ (-dh/du, -dh/dv, 1); rows grow downward, so dh/dv = -dh/drow
    gx, gy = -dx, dr
    mag = np.sqrt(gx * gx + gy * gy)
    lo, hi = 1e-6, 1e3
    target = np.tan(np.radians(store_tilt_deg))
    for _ in range(60):                      # the median of atan(s * mag) is monotone in s
        mid = np.sqrt(lo * hi)
        if np.median(mid * mag) < target:
            lo = mid
        else:
            hi = mid
    s = np.sqrt(lo * hi)
    n = np.stack([s * gx, s * gy, np.ones_like(gx)], axis=-1)
    return n / np.linalg.norm(n, axis=-1, keepdims=True)


def build(recipe, lib, cc0, log=print):
    tile_mm = float(recipe["tile_mm"])
    store = float(recipe["store_tilt_deg"])
    tiles, report = [], {"tile_mm": tile_mm, "tile_px": TILE, "mm_per_px": tile_mm / TILE,
                         "store_tilt_deg": store, "slices": []}
    for i, sl in enumerate(recipe["slices"]):
        t = lib[sl["source"]]
        if t.get("licence") not in LICENCES:
            sys.exit("detail_normals: %s has licence %s, not one this project takes" % (t["id"], t.get("licence")))
        fn = "%s_disp_%s.%s" % (t["id"], t["resolution"], t["maps"]["Displacement"])
        path = os.path.join(cc0, "textures", t["id"], fn)
        if not os.path.isfile(path):
            sys.exit("detail_normals: missing CC0 source %s (run tools/art/texture/fetch_cc0.py --only %s, "
                     "or set --cc0 / $ROOMFIRE_CC0)" % (path, t["id"]))
        img = pngio.read(path)
        if img.ndim == 3:
            img = img[:, :, 0]
        a = img.astype(np.float64) / (65535.0 if img.dtype == np.uint16 else 255.0)
        tile = t.get("detail_tile") or {"covers_mm": t["mm_per_px"] * 1024, "crop_px": 1024}
        weapon_mm_per_src_px = float(tile["covers_mm"]) / float(tile["crop_px"]) * float(sl.get("scale", 1.0))
        crop = int(round(tile_mm / weapon_mm_per_src_px))
        crop -= crop % 2
        h, w = a.shape
        if crop > min(h, w):
            sys.exit("detail_normals: %s needs a %d px crop, the scan is %dx%d" % (t["id"], crop, w, h))
        y0 = int(round(float(sl.get("at", [0.5, 0.5])[1]) * (h - crop)))
        x0 = int(round(float(sl.get("at", [0.5, 0.5])[0]) * (w - crop)))
        u = a[y0:y0 + crop, x0:x0 + crop]
        u = periodic(u - u.mean())
        u = fourier_resample(u, TILE)
        sigma_px = float(sl["highpass_mm"]) / (tile_mm / TILE)
        u = highpass(u, sigma_px)
        # pits and grains far out of the scan's run (a void in the plaster, a large granule) are what the
        # eye finds again tile after tile: compress the height beyond clip_sd deviations (tanh, smooth)
        c = float(sl.get("clip_sd", 2.0)) * float(u.std())
        u = c * np.tanh(u / c)
        n = normal_tile(u, store)
        tl = tilt_deg(n)
        # how evenly the tile's slope is spread: the share of tilt in each quarter of the tile (a
        # feature that reads as a pattern when tiled shows up as one quarter carrying more)
        q = [float(np.mean(tl[r:r + TILE // 2, c:c + TILE // 2])) for r in (0, TILE // 2) for c in (0, TILE // 2)]
        entry = {
            "slice": i, "class": i + 1, "name": sl["name"], "source": t["id"], "authors": t.get("authors"),
            "page": t.get("page"), "licence": t.get("licence"), "files_hash": t.get("files_hash"),
            "file": fn, "crop_px": crop, "crop_at_px": [x0, y0],
            "weapon_mm_per_source_px": round(weapon_mm_per_src_px, 5), "highpass_mm": sl["highpass_mm"],
            "tilt_deg_p50_p90": [round(float(np.percentile(tl, 50)), 3), round(float(np.percentile(tl, 90)), 3)],
            "share_over_3x_median": round(float(np.mean(tl > 3.0 * np.median(tl))), 5),
            "quarter_mean_tilt_spread": round((max(q) - min(q)) / max(np.mean(q), 1e-6), 4),
            # the wrap's neighbour difference over the interior's (1.0: the seam is like any other row)
            "seam_ratio": round(float(max(np.abs(n[0] - n[-1]).mean() / np.abs(np.diff(n, axis=0)).mean(),
                                          np.abs(n[:, 0] - n[:, -1]).mean() / np.abs(np.diff(n, axis=1)).mean())), 3),
            "shader_strength": sl["shader_strength"],
            "on_weapon_tilt_deg_p50": round(float(np.degrees(np.arctan(
                sl["shader_strength"] * np.tan(np.radians(np.percentile(tl, 50)))))), 3),
        }
        report["slices"].append(entry)
        log("slice %d %-8s %-18s crop %4d px  p50/p90 %.2f/%.2f deg  on weapon ~%.2f deg" % (
            i, sl["name"], t["id"], crop, entry["tilt_deg_p50_p90"][0], entry["tilt_deg_p50_p90"][1],
            entry["on_weapon_tilt_deg_p50"]))
        tiles.append(n)
    strip = np.concatenate(tiles, axis=1)
    return strip, report


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[1].strip())
    ap.add_argument("--cc0", default=default_cc0())
    ap.add_argument("--out", default=OUT)
    ap.add_argument("--report", default=None)
    ap.add_argument("--preview", default=None, help="a lit preview of the strip (grazing light), for a look")
    a = ap.parse_args()
    recipe = json.load(open(RECIPE))
    lib = {t["id"]: t for t in json.load(open(LIBRARY))["textures"]}
    strip, report = build(recipe, lib, a.cc0)
    rgb = strip * 0.5 + 0.5
    os.makedirs(os.path.dirname(a.out), exist_ok=True)
    pngio.write(a.out, rgb, bits=8)
    log_path = os.path.relpath(a.out, REPO) if a.out.startswith(REPO) else a.out
    print("wrote %s (%dx%d, %d slices)" % (log_path, strip.shape[1], strip.shape[0], len(report["slices"])))
    if a.report:
        with open(a.report, "w") as f:
            json.dump(report, f, indent=1)
    if a.preview:
        light = np.array([0.6, 0.35, 0.72])
        light /= np.linalg.norm(light)
        shade = np.clip((strip * light).sum(-1), 0, 1)
        pngio.write(a.preview, np.repeat(shade[:, :, None], 3, axis=2), bits=8)


if __name__ == "__main__":
    main()

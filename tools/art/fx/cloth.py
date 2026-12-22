#!/usr/bin/env python3
"""The flags' cloth: six marks sewn on one weave, in grey; the game tints it with the team's colour.

    python3 tools/art/fx/cloth.py [--out DIR] [--preview FILE.png]        (numpy, scipy, Pillow)

One picture of 4 x 2 tiles, each a whole cloth of 600 x 394 mm, in the order of FlagMark (ObjectiveProps.cs):
an arrowhead for your side, a diamond for the other, plain; the letters A, B, C of zones and bomb sites. Light
cloth with dark marks, so a flag is known by its colour across a room and by its mark up close. A tile is the
same at both of its ends (a hem and an eyelet in every corner), because the back of the cloth shows it mirrored.

  Cloth_BaseColor.png  sRGB grey: the weave, hems, two rows of stitches, the creases it was packed in
  Cloth_Normal.png     the same height field at half the size: hems and patches stand up, stitches bite, the
                       cloth pulls into small folds at the eyelets. The wind's waves are in the mesh (FlagCloth.cs).
"""
import argparse
import math
import os

import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy import ndimage

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
OUT = os.path.join(REPO, "Assets", "Roomfire", "Art", "Gear", "Cloth")
FONT = os.path.join(REPO, "Assets", "Roomfire", "Fonts", "Saira", "SairaSemiExpanded-ExtraBold.ttf")

W, H = 600.0, 394.0             # mm (FlagCloth.Length, Height)
TILE, OVER = 512, 3             # px of a tile, carved at this many times the size
NX, NY = TILE * OVER, TILE * OVER
HEM, EYELET_IN, EYELET_R = 17.0, 15.0, 5.2
CLOTH, PATCH, THREAD, RING, HOLE = 0.66, 0.040, 0.80, 0.42, 0.012   # linear reflectance before the tint
MARKS = ("ally", "enemy", "plain", "A", "B", "C")

X, Y = np.meshgrid((np.arange(NX, dtype=np.float32) + 0.5) / NX * W, H - (np.arange(NY, dtype=np.float32) + 0.5) / NY * H)
PX, PY = NX / W, NY / H         # px per mm


def blur(a, mm):
    return ndimage.gaussian_filter(a, (mm * PY, mm * PX), mode="nearest")


def noise(rng, along_mm, up_mm):
    """Smooth noise, about -1..1, features of this size."""
    n = blur(rng.standard_normal((NY, NX)).astype(np.float32), 0) if along_mm <= 0 else ndimage.gaussian_filter(
        rng.standard_normal((NY, NX)).astype(np.float32), (up_mm * PY, along_mm * PX), mode="reflect")
    return n / (n.std() * 2.2)


def shape(mark):
    """The patch as a mask: the outline marks of ObjectiveVisuals.Mark, or a letter."""
    im = Image.new("L", (NX, NY), 0)
    d = ImageDraw.Draw(im)
    cx, cy = W / 2, H / 2
    to = lambda x, y: (x * PX, (H - y) * PY)
    if mark == "ally":
        s, b = 118.0, cy - 112.0
        d.polygon([to(cx, b + 0.6 * 112), to(cx + s, b), to(cx, b + 224), to(cx - s, b)], fill=255)
    elif mark == "enemy":
        s = 118.0
        d.polygon([to(cx, cy - s), to(cx + s, cy), to(cx, cy + s), to(cx - s, cy)], fill=255)
    elif mark != "plain":
        # Drawn upright in square pixels, then set to the tile's own.
        k, cap = 4, 232.0
        f = ImageFont.truetype(FONT, int(cap * k / 0.70))
        x0, y0, x1, y1 = f.getbbox(mark)
        g = Image.new("L", (int(W * k), int(H * k)), 0)
        ImageDraw.Draw(g).text((W * k / 2 - (x0 + x1) / 2, H * k / 2 - (y0 + y1) / 2), mark, font=f, fill=255)
        im = g.resize((NX, NY), Image.LANCZOS)
    return np.asarray(im) > 127


def inside(mask):
    """Distance in mm to the edge of a mask, positive inside."""
    if not mask.any():
        return np.full(mask.shape, -1e3, np.float32)
    s = (1 / PY, 1 / PX)
    return (ndimage.distance_transform_edt(mask, sampling=s) - ndimage.distance_transform_edt(~mask, sampling=s)).astype(np.float32)


def stitches(dist, at, pitch=4.2, wide=0.62):
    """A seam `at` mm inside an edge: thread that comes up and goes down along it."""
    s = blur(dist, 1.2)
    gy, gx = np.gradient(s, 1 / PY, 1 / PX)
    gy = -gy
    n = np.hypot(gx, gy) + 1e-6
    along = (X * -gy + Y * gx) / n
    line = np.clip(1.25 - np.abs(dist - at) / wide, 0, 1)
    return line * (np.mod(along / pitch, 1.0) < 0.66)


def tile(k, mark):
    rng = np.random.default_rng(1700 + k)
    edge = np.minimum(np.minimum(X, W - X), np.minimum(Y, H - Y))
    ex, ey = np.minimum(X, W - X) - EYELET_IN, np.minimum(Y, H - Y) - EYELET_IN
    eye = np.hypot(ex, ey)
    patch = inside(shape(mark))

    # ---- height, mm
    h = np.zeros((NY, NX), np.float32)
    h += 0.45 * np.clip((HEM - edge) / 1.6 + 0.5, 0, 1)                                   # turned over twice
    corner = np.clip((34.0 - (np.minimum(X, W - X) + np.minimum(Y, H - Y))) / 2.0, 0, 1)   # a gusset under each eyelet
    h += 0.35 * corner
    h += 0.42 * np.clip(patch / 1.1 + 0.5, 0, 1)
    seams = np.maximum(stitches(edge, HEM - 3.0), stitches(edge, HEM - 8.5))
    seams = np.maximum(seams, np.maximum(stitches(patch, 4.0), stitches(patch, 8.0)))
    pull = blur(np.maximum(np.clip(1.6 - np.abs(edge - (HEM - 5.8)) / 4, 0, 1), np.clip(1.6 - np.abs(patch - 6.0) / 4, 0, 1)), 1.0)
    pucker = blur(noise(rng, 3.2, 3.2), 0.6)
    h += 0.42 * pull * pucker                                                              # sewn cloth puckers
    h -= 0.30 * blur(seams, 0.5)
    h += 0.16 * seams
    for x in (W / 3, 2 * W / 3):                                                           # it was folded in a pack
        h += 1.1 * np.exp(-np.abs(X - x - 1.5 * np.sin(Y / 47 + k)) / 2.6) * (0.75 + 0.25 * np.sin(Y / 31 + 2 * k))
    h += 0.9 * np.exp(-np.abs(Y - H / 2 - 1.2 * np.sin(X / 61 + k)) / 2.6)
    angle = np.arctan2(ey, ex)
    h += 1.5 * np.cos(angle * 9 + 2.0 * np.sin(angle * 2 + k)) * np.exp(-eye / 46.0) * np.clip(eye / 14.0, 0, 1)
    h += 1.3 * noise(rng, 34, 24) + 0.45 * noise(rng, 11, 9)                               # it hangs, it is not ironed
    h += 0.9 * np.exp(-((eye - EYELET_R) / 1.7) ** 2)

    # ---- grey
    c = np.full((NY, NX), CLOTH, np.float32)
    c *= 1 + 0.045 * noise(rng, 16, 0.35) + 0.045 * noise(rng, 0.35, 13) + 0.030 * noise(rng, 60, 44)
    c *= 1 + 0.05 * np.clip((HEM - edge) / 1.6 + 0.5, 0, 1)                                # twice the cloth lets less light through
    c *= 1 - 0.20 * np.exp(-((edge - HEM) / 1.3) ** 2)
    p = np.clip(patch * PX * 0.6 + 0.5, 0, 1)
    c *= 1 - 0.32 * np.exp(-(np.clip(-patch, 0, None) / 1.8)) * (1 - p)
    ink = PATCH * (1 + 0.16 * noise(rng, 11, 0.4) + 0.16 * noise(rng, 0.4, 11))
    c = c * (1 - p) + ink * p
    on = seams * np.where(p > 0.5, 0.55, 0.85)
    c = c * (1 - on) + np.where(p > 0.5, PATCH * 4.2, THREAD) * on
    lap = ndimage.gaussian_laplace(h, (1.6 * PY, 1.6 * PX)) * (1 / PX) ** 2
    c *= np.clip(1 - 26.0 * lap, 0.86, 1.10)                                               # dust and light in the folds
    ring = np.clip(1.6 - np.abs(eye - EYELET_R - 0.6) / 1.5, 0, 1)
    c = c * (1 - ring) + RING * (1.1 - 0.35 * (np.abs(eye - EYELET_R) / 2)) * ring
    hole = np.clip((EYELET_R - 1.4 - eye) * PX * 0.6 + 0.5, 0, 1)
    c = c * (1 - hole) + HOLE * hole
    return np.clip(c, 0, 1), h


def shrink(a, by):
    return a.reshape(a.shape[0] // by, by, a.shape[1] // by, by).mean((1, 3))


def srgb(a):
    return np.where(a <= 0.0031308, a * 12.92, 1.055 * np.maximum(a, 1e-9) ** (1 / 2.4) - 0.055)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", default=OUT)
    ap.add_argument("--preview", help="the six cloths in the game's three colours")
    a = ap.parse_args()
    colour = np.full((TILE * 2, TILE * 4), CLOTH, np.float32)
    half = TILE // 2
    normal = np.zeros((half * 2, half * 4, 3), np.float32)
    normal[..., 2] = 1
    for k, mark in enumerate(MARKS):
        c, h = tile(k, mark)
        r, q = k // 4, k % 4
        colour[r * TILE:(r + 1) * TILE, q * TILE:(q + 1) * TILE] = shrink(c, OVER)
        dy, dx = np.gradient(h, 1 / PY, 1 / PX)
        n = np.dstack([-dx, dy, np.ones_like(h)])     # rows run down, the map's green runs up
        n /= np.linalg.norm(n, axis=2, keepdims=True)
        n = np.dstack([shrink(n[..., i], OVER * 2) for i in range(3)])
        normal[r * half:(r + 1) * half, q * half:(q + 1) * half] = n / np.linalg.norm(n, axis=2, keepdims=True)
        print(f"{mark:6s} slope: mean {math.degrees(np.arctan(np.hypot(dx, dy)).mean()):.1f} deg, 99 % under {math.degrees(np.percentile(np.arctan(np.hypot(dx, dy)), 99)):.1f} deg")
    os.makedirs(a.out, exist_ok=True)
    grey = np.round(srgb(colour) * 255).astype(np.uint8)
    Image.fromarray(np.dstack([grey] * 3)).save(os.path.join(a.out, "Cloth_BaseColor.png"), optimize=True)
    Image.fromarray(np.round((normal * 0.5 + 0.5) * 255).astype(np.uint8)).save(os.path.join(a.out, "Cloth_Normal.png"), optimize=True)
    if a.preview:
        light = np.array([-0.35, 0.45, 0.82]) / np.linalg.norm([-0.35, 0.45, 0.82])
        n = np.kron(normal, np.ones((2, 2, 1), np.float32))
        shade = np.clip(n @ light, 0, 1) / light[2] * 0.75 + 0.25
        rows = []
        for tint in ((76, 145, 224), (233, 212, 74), (235, 235, 230)):
            t = (np.array(tint) / 255.0) ** 2.2
            rows.append(srgb(np.clip(colour[..., None] * shade[..., None] * t, 0, 1)))
        pic = np.vstack([np.hstack([rows[0][:TILE, :TILE], rows[1][:TILE, TILE:2 * TILE], rows[2][:TILE, 3 * TILE:]]),
                         np.hstack([rows[1][TILE:, :TILE], rows[0][TILE:, TILE:2 * TILE], rows[2][:TILE, 2 * TILE:3 * TILE]])])
        im = Image.fromarray(np.round(pic * 255).astype(np.uint8))
        im.resize((int(3 * W * 0.86), int(2 * H * 0.86)), Image.LANCZOS).save(a.preview)


if __name__ == "__main__":
    main()

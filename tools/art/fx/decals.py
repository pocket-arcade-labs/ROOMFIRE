#!/usr/bin/env python3
"""The bullet marks: a 4 x 4 atlas of damage carved as height fields, for Shaders/ImpactDecal.shader.

    python3 tools/art/fx/decals.py [--out DIR] [--preview DIR --textures DIR]

Rows, from the top: plaster (90 mm across), hard things such as wood, tiles and plastic (76 mm), armour
steel (36 mm), scorch (600 mm). Each mark is broken the way the material breaks: cells of a Voronoi pattern
flake off round the hit, the crater under them is faceted, cracks walk out from its rim. The game knows
nothing about the wall it draws on, so nothing here has a colour:

  Impact_Mask.png    R what was under the surface shows (broken plaster, bare steel, dust lying on the wall)
                     G depth, 0 the surface, 1 the deepest point (DEPTH_MM of the row)
                     B darkening of the real surface (cracks, soot)
                     A tone of what shows, 0.5 neutral
  Impact_Normal.png  tangent-space normal of the same height field

Written to Assets/Roomfire/Art/Fx. --preview draws the marks on photographed surfaces with the shader's own
sums, as large as a phone shows them from 0.5, 1 and 2 m.
"""
import argparse
import math
import os

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
OUT = os.path.join(REPO, "Assets", "Roomfire", "Art", "Fx")

CELL = 256          # px of one mark in the atlas
OVER = 3            # carved at this many times the size
N = CELL * OVER
# Mark size and deepest point per row, mm. ImpactDecals.cs has the same numbers (Rows).
SIZE_MM = (90.0, 76.0, 36.0, 600.0)
DEPTH_MM = (15.0, 11.0, 7.0, 1.0)


# ------------------------------------------------------------------------------------- tools

def grid(size):
    a = (np.arange(N, dtype=np.float32) + 0.5) / N * size - size / 2
    x, y = np.meshgrid(a, -a)
    return x, y


def blur(a, px):
    """Gaussian, sigma in pixels of the carving, wrapping (every mark is empty at its border)."""
    if px <= 0:
        return a
    f = np.fft.rfftfreq(a.shape[1])[None, :] ** 2 + np.fft.fftfreq(a.shape[0])[:, None] ** 2
    return np.fft.irfft2(np.fft.rfft2(a) * np.exp(-2 * (math.pi * px) ** 2 * f), s=a.shape).astype(np.float32)


def noise(rng, feature_px, octaves=4, gain=0.5):
    """Fractal noise, about -1..1, largest feature about feature_px."""
    out, amp, total = np.zeros((N, N), np.float32), 1.0, 0.0
    for k in range(octaves):
        s = feature_px / 2 ** k
        if s < 1.2:
            break
        a = blur(rng.standard_normal((N, N)).astype(np.float32), s * 0.4)
        out += a / a.std() * amp
        total += amp * amp
        amp *= gain
    return out / math.sqrt(total) * 0.5


def around(rng, theta, terms=9, fall=0.8):
    """A wavy function of the angle, about -1..1."""
    out = np.zeros_like(theta)
    for k in range(1, terms + 1):
        out += rng.normal() * np.cos(k * theta + rng.uniform(0, 6.283)) / k ** fall
    return out / 1.6


def cells(rng, x, y, seeds):
    """Voronoi: index of the nearest seed and the distance to the border between the two nearest, mm."""
    best = np.full(x.shape, 1e9, np.float32)
    second = np.full(x.shape, 1e9, np.float32)
    idx = np.zeros(x.shape, np.int32)
    for i, (sx, sy) in enumerate(seeds):
        d = (x - sx) ** 2 + (y - sy) ** 2
        closer = d < best
        second = np.where(closer, best, np.minimum(second, d))
        idx = np.where(closer, i, idx)
        best = np.where(closer, d, best)
    return idx, (np.sqrt(second) - np.sqrt(best)) * 0.5


def scatter(rng, count, reach, power):
    """Seeds, denser towards the middle."""
    r = reach * rng.random(count) ** power
    a = rng.uniform(0, 2 * math.pi, count)
    return np.stack([r * np.cos(a), r * np.sin(a)], 1)


def edge(a, soft):
    """0..1 across a signed distance (positive inside)."""
    return np.clip(a / soft + 0.5, 0, 1)


def crack(rng, x, y, start, heading, length, width):
    """Distance field value 0..1 of one crack that wanders and thins out, with a branch now and then."""
    out = np.zeros(x.shape, np.float32)
    p, h, gone = np.array(start, float), heading, 0.0
    while gone < length:
        step = rng.uniform(1.0, 3.2) * length / 18
        q = p + step * np.array([math.cos(h), math.sin(h)])
        w = width * (1 - 0.85 * gone / length)
        ab = q - p
        t = np.clip(((x - p[0]) * ab[0] + (y - p[1]) * ab[1]) / (ab @ ab), 0, 1)
        d = np.hypot(x - p[0] - t * ab[0], y - p[1] - t * ab[1])
        out = np.maximum(out, np.clip(1.25 - d / w, 0, 1) * (1 - 0.6 * gone / length))
        if rng.random() < 0.13 and length > 6:
            out = np.maximum(out, crack(rng, x, y, q, h + rng.choice([-1, 1]) * rng.uniform(0.5, 1.0), (length - gone) * 0.45, w * 0.8))
        p, h, gone = q, h + rng.normal(0, 0.38), gone + step
    return out


# ------------------------------------------------------------------------------------- marks

def plaster(rng):
    """Paint and skim coat flaked off round a crater in gypsum, a clean hole, hair cracks, fine dust below."""
    size = SIZE_MM[0]
    x, y = grid(size)
    r, th = np.hypot(x, y), np.arctan2(y, x)
    px = N / size
    reach = rng.uniform(17, 23)
    # Flakes: whole cells come off, so the paint's edge is angular.
    seeds = scatter(rng, 260, size * 0.5, 0.8)
    idx, _ = cells(rng, x + noise(rng, 7 * px, 3) * 1.1, y + noise(rng, 7 * px, 3) * 1.1, seeds)
    sr, sa = np.hypot(seeds[:, 0], seeds[:, 1]), np.arctan2(seeds[:, 1], seeds[:, 0])
    rim = reach * (1 + 0.42 * around(rng, sa, 6))
    off = (sr < rim) | ((sr < rim * 1.35) & (rng.random(len(seeds)) < 0.13))
    flaked = blur(off[idx].astype(np.float32), 0.12 * px)
    flaked = np.clip((flaked - 0.5) * 2.6 + 0.5, 0, 1)
    # The crater under them: facets, deeper towards the hole.
    f_seeds = scatter(rng, 150, reach * 1.3, 0.62)
    f_idx, f_edge = cells(rng, x + noise(rng, 4 * px, 3) * 0.7, y + noise(rng, 4 * px, 3) * 0.7, f_seeds)
    tilt = rng.normal(0, 0.24, (len(f_seeds), 2))
    level = rng.normal(0, 0.42, len(f_seeds))
    facets = level[f_idx] + tilt[f_idx, 0] * (x - f_seeds[f_idx, 0]) + tilt[f_idx, 1] * (y - f_seeds[f_idx, 1])
    bowl_r = reach * 0.66 * (1 + 0.25 * around(rng, th, 5))
    bowl = np.clip(1 - r / bowl_r, 0, 1) ** 1.25
    depth = 0.55 + 0.20 * noise(rng, 2.2 * px, 4) + bowl * 5.6 + facets * np.clip(0.25 + bowl * 3, 0, 1)
    depth += np.clip(0.35 - f_edge, 0, 1) * 0.5 * np.clip(bowl * 4, 0, 1)
    hole_r = rng.uniform(4.0, 4.7) * (1 + 0.10 * around(rng, th, 7))
    hole = edge(hole_r - r, 0.9)
    depth = np.maximum(depth, 0.35) * (1 - hole) + hole * DEPTH_MM[0]
    depth *= flaked
    # Hair cracks from the rim.
    cracks = np.zeros_like(r)
    for a in np.linspace(0, 2 * math.pi, rng.integers(5, 8), endpoint=False) + rng.uniform(0, 6):
        a += rng.normal(0, 0.25)
        s = reach * rng.uniform(0.75, 0.95)
        cracks = np.maximum(cracks, crack(rng, x, y, (s * math.cos(a), s * math.sin(a)), a, rng.uniform(9, 19), rng.uniform(0.20, 0.32)))
    cracks *= 1 - flaked
    depth += cracks * 0.5
    # Powder: a breath of it round the crater, more where it ran down.
    run = np.exp(-((x + 2 * noise(rng, 14 * px, 2)) / (reach * 0.55)) ** 2) * np.clip(-y / 14, 0, 1) * np.exp(np.minimum(0, (y + 16) / 9))
    dust = np.exp(-(r / (reach * 1.15)) ** 3) * 0.30 + run * 0.34
    dust = np.clip(dust * (0.75 + 0.8 * noise(rng, 5 * px, 5)), 0, 0.42) * np.clip((size / 2 - r) / 6, 0, 1)
    shows = np.maximum(flaked, dust * (1 - flaked))
    dark = np.clip(cracks * 0.72 + np.clip(1 - (r - reach * 0.7) / (reach * 0.9), 0, 1) ** 2 * 0.05, 0, 1)
    grey = np.exp(-(r / (hole_r + 2.2)) ** 2) * 0.24  # the bullet's own smear round the hole
    tone = 0.5 + 0.055 * noise(rng, 2.5 * px, 5) + 0.03 * level[f_idx] - grey
    grains = noise(rng, 0.8 * px, 1)
    tone -= np.clip(grains - 0.75, 0, 1) * 0.35
    return shows, depth, dark, tone


def hard(rng, kind):
    """Wood, tile, plastic: a tight hole, a wide chipped ring, long splinters or cracks out of it."""
    size = SIZE_MM[1]
    x, y = grid(size)
    r, th = np.hypot(x, y), np.arctan2(y, x)
    px = N / size
    reach = rng.uniform(11.0, 14.5)
    seeds = scatter(rng, 300, size * 0.5, 0.75)
    # Splinters: the pattern is drawn out along a grain direction on half of the marks.
    draw = 2.3 if kind % 2 else 1.25
    g = rng.uniform(0, math.pi)
    u, v = x * math.cos(g) + y * math.sin(g), -x * math.sin(g) + y * math.cos(g)
    wob = noise(rng, 4 * px, 3) * 0.7
    idx, _ = cells(rng, (u + wob) / draw, v + noise(rng, 4 * px, 3) * 0.5, seeds)
    sr, sa = np.hypot(seeds[:, 0], seeds[:, 1]), np.arctan2(seeds[:, 1], seeds[:, 0])
    rim = reach * (1 + 0.45 * around(rng, sa, 6)) / math.sqrt(draw)
    off = (sr < rim) | ((sr < rim * 1.4) & (rng.random(len(seeds)) < 0.12))
    chipped = np.clip((blur(off[idx].astype(np.float32), 0.07 * px) - 0.5) * 2.6 + 0.5, 0, 1)
    f_seeds = scatter(rng, 110, reach * 1.6, 0.65)
    f_idx, _ = cells(rng, (u + wob) / draw, v, f_seeds)
    level = rng.normal(0, 0.30, len(f_seeds))
    tilt = rng.normal(0, 0.20, (len(f_seeds), 2))
    facets = level[f_idx] + tilt[f_idx, 0] * (u / draw - f_seeds[f_idx, 0]) + tilt[f_idx, 1] * (v - f_seeds[f_idx, 1])
    bowl = np.clip(1 - r / (reach * 1.05), 0, 1)
    fibre = noise(rng, 1.2 * px, 3) if draw < 2 else blur(noise(rng, 1.0 * px, 2), 0.3)
    depth = 0.45 + 0.18 * fibre + facets * 0.8 + bowl * 3.4
    hole_r = rng.uniform(3.6, 4.3) * (1 + 0.12 * around(rng, th, 7))
    hole = edge(hole_r - r, 0.7)
    depth = np.maximum(depth, 0.22) * (1 - hole) + hole * DEPTH_MM[1]
    depth *= chipped
    # The surface heaves up a little round the chips.
    heave = np.exp(-((r - reach * 1.12) / 2.0) ** 2) * 0.22 * (1 + 0.8 * around(rng, th, 6))
    depth -= heave * (1 - chipped)
    cracks = np.zeros_like(r)
    for k in range(rng.integers(5, 8)):
        a = rng.uniform(0, 2 * math.pi) if draw < 2 else g + math.pi * rng.integers(0, 2) + rng.normal(0, 0.2)
        cracks = np.maximum(cracks, crack(rng, x, y, (reach * 0.8 * math.cos(a), reach * 0.8 * math.sin(a)), a, rng.uniform(10, 21), rng.uniform(0.20, 0.34)))
    cracks *= 1 - chipped
    depth += cracks * 0.3
    dust = np.clip(np.exp(-(r / (reach * 1.5)) ** 2) * 0.22 * (0.8 + 0.9 * noise(rng, 3 * px, 5)), 0, 0.3)
    shows = np.maximum(chipped, dust * (1 - chipped))
    dark = np.clip(cracks * 0.7 + np.exp(-(r / (reach * 0.95)) ** 4) * 0.12, 0, 1)
    tone = 0.5 + 0.07 * fibre + 0.05 * level[f_idx] - np.exp(-(r / (hole_r + 1.4)) ** 2) * 0.28
    return shows, depth, dark, tone


def steel(rng, kind):
    """Painted armour: the paint burst off bright steel, a dent, a punched hole with a rolled lip. One in four is a graze."""
    size = SIZE_MM[2]
    x, y = grid(size)
    px = N / size
    th = np.arctan2(y, x)
    graze = kind == 3
    if graze:
        sx, sy = x / 3.1 + 0.15 * noise(rng, 6 * px, 2), y
        r = np.hypot(sx, sy)
    else:
        r = np.hypot(x, y)
    reach = rng.uniform(5.0, 6.4) if not graze else 3.4
    seeds = scatter(rng, 260, size * 0.5, 0.7)
    q = (x / (2.4 if graze else 1.0) + noise(rng, 3 * px, 3) * 0.5, y + noise(rng, 3 * px, 3) * 0.5)
    idx, _ = cells(rng, q[0], q[1], seeds)
    sr, sa = np.hypot(seeds[:, 0], seeds[:, 1]), np.arctan2(seeds[:, 1], seeds[:, 0])
    rim = reach * (1 + 0.38 * around(rng, sa, 7))
    off = (sr < rim) | ((sr < rim * 1.7) & (rng.random(len(seeds)) < 0.12))
    bare = np.clip((blur(off[idx].astype(np.float32), 0.05 * px) - 0.5) * 2.8 + 0.5, 0, 1)
    dent = np.exp(-(r / (reach * 1.15)) ** 2) * (1.5 if not graze else 0.8)
    if graze:
        hole = np.zeros_like(r)
        gouge = np.clip(1 - r / 1.7, 0, 1)
        depth = dent + gouge * 1.6 + bare * 0.06
    else:
        hole_r = rng.uniform(2.9, 3.4) * (1 + 0.07 * around(rng, th, 6))
        hole = edge(hole_r - r, 0.55)
        lip = np.exp(-((r - hole_r - 0.75) / 0.55) ** 2) * (0.75 + 0.35 * around(rng, th, 9))
        depth = dent - lip * 0.75 + bare * 0.07
        depth = depth * (1 - hole) + hole * DEPTH_MM[2]
    # Scoring: fine lines flying out from the hit.
    lines = blur(rng.standard_normal((N, N)).astype(np.float32), 0.8)
    polar = lines[np.clip(((th + math.pi) / (2 * math.pi) * N * 0.999).astype(int), 0, N - 1), np.clip((r * px * 0.10).astype(int), 0, N - 1)]
    score = polar / polar.std() * 0.5
    depth += bare * score * 0.05
    smear = np.exp(-(r / (reach * 0.95)) ** 3)
    dark = np.clip(np.exp(-(r / (reach * 1.9)) ** 2) * 0.30 * (0.9 + 0.7 * noise(rng, 4 * px, 4)), 0, 0.5)
    tone = 0.56 + 0.11 * score - smear * 0.20 * (0.8 + 0.6 * noise(rng, 2 * px, 3))
    return bare, depth, dark, tone


def scorch(rng, kind):
    """Soot on the floor under something that blew up: a ragged dark heart, streaks thrown outwards, specks."""
    size = SIZE_MM[3]
    x, y = grid(size)
    r, th = np.hypot(x, y), np.arctan2(y, x)
    px = N / size
    reach = rng.uniform(120, 150)
    wob = noise(rng, 90 * px, 5)
    body = np.exp(-(r / (reach * (1 + 0.35 * around(rng, th, 5)))) ** 2 * (1 + 0.5 * wob)) * (0.72 + 0.35 * noise(rng, 40 * px, 6))
    ray_noise = np.zeros(720, np.float32)
    for k in range(5):
        ray_noise += np.interp(np.arange(720), np.linspace(0, 720, 12 * 2 ** k + 1), np.r_[(v := rng.standard_normal(12 * 2 ** k)), v[:1]]) / 1.4 ** k
    rays = ray_noise[np.clip(((th + math.pi) / (2 * math.pi) * 720).astype(int), 0, 719)]
    streak = np.clip(rays * 0.45, 0, 1) * np.exp(-((r - reach * 0.9) / (reach * 0.55)) ** 2) * (0.6 + 0.5 * noise(rng, 22 * px, 4))
    specks = np.zeros_like(r)
    for sx, sy in scatter(rng, 70, size * 0.45, 0.6):
        s = rng.uniform(1.2, 3.6)
        specks = np.maximum(specks, np.clip(1.4 - np.hypot(x - sx, y - sy) / s, 0, 1) * rng.uniform(0.3, 0.8))
    dark = np.clip(body * 0.72 + streak * 0.42 + specks * 0.7, 0, 0.86) * np.clip((size / 2 - r) / 60, 0, 1)
    return np.zeros_like(r), np.zeros_like(r), dark, np.full_like(r, 0.5)


def carve():
    rows = []
    for k in range(4):
        rows.append((0, k, plaster(np.random.default_rng(110 + k))))
    for k in range(4):
        rows.append((1, k, hard(np.random.default_rng(230 + k), k)))
    for k in range(4):
        rows.append((2, k, steel(np.random.default_rng(350 + k), k)))
    for k in range(4):
        rows.append((3, k, scorch(np.random.default_rng(470 + k), k)))
    return rows


def down(a):
    return a.reshape(CELL, OVER, CELL, OVER, *a.shape[2:]).mean((1, 3))


def build():
    mask = np.zeros((CELL * 4, CELL * 4, 4), np.float32)
    normal = np.zeros((CELL * 4, CELL * 4, 3), np.float32)
    for row, col, (shows, depth, dark, tone) in carve():
        mm = SIZE_MM[row] / N
        # Slope of the surface (its height is minus the depth); the hole's own wall is left to the parallax.
        h = -np.clip(depth, -2, DEPTH_MM[row] * 0.55)
        # What sits lower than its surroundings gets less light: the step of the broken paint, seams, pits.
        px = N / SIZE_MM[row]
        low = sum(blur(h, w * px) - h for w in (0.35, 1.0)) if row < 3 else np.zeros_like(h)
        near = np.clip(low / (0.55 if row == 0 else 0.35), -1, 1)
        tone = tone - shows * (np.clip(near, 0, 1) * 0.17 - np.clip(-near, 0, 1) * 0.06)
        dark = np.clip(dark + (1 - shows) * np.clip(near, 0, 1) * 0.35, 0, 1)
        gy, gx = np.gradient(blur(h, 0.7), mm)
        n = np.dstack([-gx, gy, np.ones_like(h)])  # rows run down, v runs up
        n /= np.linalg.norm(n, axis=2, keepdims=True)
        n = down(n)
        n /= np.linalg.norm(n, axis=2, keepdims=True)
        ys, xs = slice(row * CELL, (row + 1) * CELL), slice(col * CELL, (col + 1) * CELL)
        normal[ys, xs] = n
        mask[ys, xs] = np.dstack([down(shows), down(np.clip(depth, 0, None)) / DEPTH_MM[row], down(dark), down(tone)])
    return np.clip(mask, 0, 1), normal


# ------------------------------------------------------------------------------------- preview

def srgb(c):
    c = np.clip(c, 0, 1)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * c ** (1 / 2.4) - 0.055)


def linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def sample(tex, u, v):
    """Bilinear, u right, v down, in pixels of one cell."""
    h, w = tex.shape[:2]
    u, v = np.clip(u, 0, w - 1.001), np.clip(v, 0, h - 1.001)
    i, j = u.astype(int), v.astype(int)
    fu, fv = (u - i)[..., None], (v - j)[..., None]
    return (tex[j, i] * (1 - fu) + tex[j, i + 1] * fu) * (1 - fv) + (tex[j + 1, i] * (1 - fu) + tex[j + 1, i + 1] * fu) * fv


def shade(back, estimate, under, mask, normal, row, px_per_mm, light, view, turn=0.0):
    """What Shaders/ImpactDecal.shader does, on a patch of linear picture seen square on (view: the tilt of the eye)."""
    size = SIZE_MM[row]
    n = int(size * px_per_mm)
    a = (np.arange(n) + 0.5) / n - 0.5
    x, y = np.meshgrid(a, -a)
    c, s = math.cos(turn), math.sin(turn)
    u0, v0 = x * c + y * s, -x * s + y * c
    t = lambda w: (w[0] * c + w[1] * s, -w[0] * s + w[1] * c, w[2])
    V, L = t(view), t(light)
    slope = np.array([-V[0], -V[1]]) / max(V[2], 0.35) * DEPTH_MM[row] / size
    lod = max(1.0, CELL / n)
    k = int(max(1, round(lod)))
    m, nn = mask, normal
    if k > 1:
        w = CELL // k
        m = mask[:w * k, :w * k].reshape(w, k, w, k, 4).mean((1, 3))
        nn = normal[:w * k, :w * k].reshape(w, k, w, k, 3).mean((1, 3))
    W = m.shape[0]
    get = lambda tex, u, v: sample(tex, (u + 0.5) * W - 0.5, (0.5 - v) * W - 0.5)
    hit = np.zeros_like(u0)
    prev_t, prev_h = np.zeros_like(u0), get(m, u0, v0)[..., 1]
    done = prev_h <= 0.001
    for i in range(1, 9):
        ti = i / 8
        hi = get(m, u0 + slope[0] * ti, v0 + slope[1] * ti)[..., 1]
        now = ~done & (ti >= hi)
        d0, d1 = prev_h - prev_t, ti - hi
        hit = np.where(now, prev_t + (ti - prev_t) * d0 / np.maximum(d0 + d1, 1e-4), hit)
        done |= now
        prev_t, prev_h = np.where(done, prev_t, ti), np.where(done, prev_h, hi)
    hit = np.where(done, hit, 1)
    u, v = u0 + slope[0] * hit, v0 + slope[1] * hit
    M, Nn = get(m, u, v), get(nn, u, v)
    Nn = Nn / np.linalg.norm(Nn, axis=2, keepdims=True)
    shows, depth, dark, tone = (M[..., i] for i in range(4))
    # Light: the wall already has its own; the relief only changes its share.
    ambient = 0.55
    ndl = np.clip(Nn @ np.array(L), 0, 1)
    rel = (ambient + (1 - ambient) * ndl) / (ambient + (1 - ambient) * max(L[2], 0))
    lit = np.ones_like(rel)
    for q in (0.35, 0.8):
        dq = get(m, u + L[0] / max(L[2], 0.3) * DEPTH_MM[row] / size * depth * q, v + L[1] / max(L[2], 0.3) * DEPTH_MM[row] / size * depth * q)[..., 1]
        lit = np.minimum(lit, np.clip(1 - (depth * (1 - q) - dq) * 7, 0, 1))
    rel = rel * (ambient + (1 - ambient) * lit)
    cavity = np.clip(1 - depth * 1.55, 0.03, 1) ** 1.4
    inner = under[None, None] * (tone[..., None] * 2) * (rel * cavity)[..., None]
    keep = rel * (1 - dark)
    add = inner * shows[..., None] + estimate[None, None] * np.clip(keep - 1, 0, 0.6)[..., None] * (1 - shows)[..., None]
    mul = np.clip(keep, 0, 1) * (1 - shows)
    return add, mul


def preview(mask, normal, folder, textures):
    os.makedirs(folder, exist_ok=True)
    # Photographed surfaces (Poly Haven, CC0) in --textures: folder, row of marks, mm per pixel at 2k.
    walls = [("white_plaster_02", 0, 0.49), ("beige_wall_001", 0, 0.8), ("painted_plaster_wall", 0, 0.8), ("walnut_veneer", 1, 0.4), ("leather_white", 1, 0.3), ("scuba_suede", 2, 0.15)]
    light = np.array([-0.45, 0.60, 0.66]); light /= np.linalg.norm(light)
    tiles = []
    for name, row, mm_px in walls:
        folder_in = os.path.join(textures, name)
        path = next(os.path.join(folder_in, f) for f in sorted(os.listdir(folder_in)) if "diff" in f.lower() or "col" in f.lower())
        tex = linear(np.asarray(Image.open(path).convert("RGB"), np.float32) / 255)
        strip = []
        for px_per_mm, count in ((4.2, 1), (2.1, 3), (1.05, 4)):
            W, H = int(720 if px_per_mm > 4 else 560), 480
            ih, iw = min(tex.shape[0], int(H / px_per_mm / mm_px)), min(tex.shape[1], int(W / px_per_mm / mm_px))
            back = linear(np.asarray(Image.fromarray((srgb(tex[200:200 + ih, 300:300 + iw]) * 255).astype(np.uint8)).resize((W, H), Image.LANCZOS), np.float32) / 255) * 0.85
            est = back.mean((0, 1))
            grey = est @ np.array([0.2126, 0.7152, 0.0722])
            if row == 0:
                # ImpactFx.Plaster, in a room whose white things are 0.62 bright
                tint = np.array([1.0, 0.985, 0.955]) * 0.65 + est / grey * 0.35
                under = tint * min(np.clip(0.62 * 0.95, grey * 1.4, grey * 2.2), 0.92)
            elif row == 1:
                under = est * 1.05 + (grey * 0.62 + 0.035) * np.array([1.0, 0.95, 0.88])  # ImpactFx.Under
            else:
                under = np.array([0.40, 0.39, 0.37]) * 0.62
            rng = np.random.default_rng(int(px_per_mm * 10) + row)
            shots = [(W // 2, H // 2)] if count == 1 else [(rng.integers(90, W - 90), rng.integers(90, H - 90)) for _ in range(count + (6 if px_per_mm < 1.5 else 0))]
            for k, (cx, cy) in enumerate(shots):
                view = np.array([0.42, 0.12, 0.90]) if px_per_mm > 4 else np.array([(cx / W - 0.5) * 0.9 + 0.2, (0.5 - cy / H) * 0.5, 1.0])
                view = view / np.linalg.norm(view)
                cell = k % 4
                m = mask[row * CELL:(row + 1) * CELL, cell * CELL:(cell + 1) * CELL]
                nn = normal[row * CELL:(row + 1) * CELL, cell * CELL:(cell + 1) * CELL]
                add, mul = shade(back, est, under, m, nn, row, px_per_mm, light, view, 0.0 if row == 0 else rng.uniform(0, 6))
                n = add.shape[0]
                x0, y0 = cx - n // 2, cy - n // 2
                xa, ya, xb, yb = max(0, x0), max(0, y0), min(W, x0 + n), min(H, y0 + n)
                sl = (slice(ya - y0, yb - y0), slice(xa - x0, xb - x0))
                back[ya:yb, xa:xb] = add[sl] + back[ya:yb, xa:xb] * mul[sl][..., None]
            strip.append(srgb(back))
        tiles.append(np.concatenate(strip, 1))
    sheet = (np.concatenate(tiles, 0) * 255).astype(np.uint8)
    Image.fromarray(sheet[:1440]).save(os.path.join(folder, "marks_walls.png"))
    Image.fromarray(sheet[1440:]).save(os.path.join(folder, "marks_things.png"))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=OUT)
    ap.add_argument("--preview")
    ap.add_argument("--textures")
    ap.add_argument("--keep", action="store_true", help="preview the maps that are there")
    args = ap.parse_args()
    if args.keep:
        mask = np.asarray(Image.open(os.path.join(args.out, "Impact_Mask.png")), np.float32) / 255
        normal = np.asarray(Image.open(os.path.join(args.out, "Impact_Normal.png")), np.float32) / 127.5 - 1
        return preview(mask, normal, args.preview, args.textures)
    mask, normal = build()
    os.makedirs(args.out, exist_ok=True)
    Image.fromarray((mask * 255 + 0.5).astype(np.uint8), "RGBA").save(os.path.join(args.out, "Impact_Mask.png"))
    Image.fromarray(((normal * 0.5 + 0.5) * 255 + 0.5).astype(np.uint8), "RGB").save(os.path.join(args.out, "Impact_Normal.png"))
    if args.preview:
        preview(mask, normal, args.preview, args.textures)


if __name__ == "__main__":
    main()

#!/usr/bin/env python3
"""The dust and smoke flipbook: one burst of smoke, simulated and lit here in numpy, 64 frames in an 8 x 8
sheet of 128 px, for Shaders/FxParticle.shader.

    python3 tools/art/fx/puffs.py [--n 72] [--seed 7] [--out DIR] [--look DIR]

(Blender's own smoke solver does not run in the bpy module: its Python bindings are broken there.)

Gas bursts out of a cluster of points for the first moments, then rolls up, slows and thins. The solver is the
usual one for smoke: advection with error correction, vorticity confinement, and a projection to a
divergence-free flow, exact because the box is periodic (FFT); the burst is divergence put in on purpose.
The noise that breaks the surface up is carried along with the flow, so it stretches and curls with it.
RGB is the light the smoke scatters (white smoke, soft light from above left), A its cover, not premultiplied;
the game gives it the colour of the wall that was hit, or the black of burning electronics.
"""
import argparse
import math
import os

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
FRAMES, GRID, PX = 64, 8, 128


def sample(f, p, n):
    """Trilinear in a periodic box; f (..., n, n, n), p three arrays of cell coordinates."""
    i = [np.floor(c).astype(np.int32) for c in p]
    t = [(c - k).astype(np.float32) for c, k in zip(p, i)]
    a = [k % n for k in i]
    b = [(k + 1) % n for k in i]
    n2 = n * n
    out = 0
    for x, wx in ((a[0], 1 - t[0]), (b[0], t[0])):
        for y, wy in ((a[1], 1 - t[1]), (b[1], t[1])):
            xy, w = x * n2 + y * n, wx * wy
            for z, wz in ((a[2], 1 - t[2]), (b[2], t[2])):
                out = out + f.reshape(-1)[xy + z] * (w * wz)
    return out


class Flow:
    def __init__(self, n, seed):
        self.n = n
        self.rng = np.random.default_rng(seed)
        k = np.fft.fftfreq(n) * n
        kz = np.fft.rfftfreq(n) * n
        self.k = np.meshgrid(k, k, kz, indexing="ij")
        self.k = [c.astype(np.float32) for c in self.k]
        self.k2 = sum(c * c for c in self.k)
        self.k2[0, 0, 0] = 1
        c = np.arange(n, dtype=np.float32)
        self.at = np.meshgrid(c, c, c, indexing="ij")
        self.u = [np.zeros((n, n, n), np.float32) for _ in range(3)]

    def smooth(self, a, cells):
        g = np.exp(-2 * (math.pi * cells / self.n) ** 2 * self.k2)
        g[0, 0, 0] = 1
        return np.fft.irfftn(np.fft.rfftn(a) * g, s=a.shape).astype(np.float32)

    def project(self, source=None):
        h = [np.fft.rfftn(c) for c in self.u]
        s = 2j * math.pi / self.n
        div = sum(s * k * c for k, c in zip(self.k, h))
        if source is not None:
            div = div - np.fft.rfftn(source - source.mean())
        p = div / (s * s * self.k2)
        p[0, 0, 0] = 0
        self.u = [np.fft.irfftn(c - s * k * p, s=self.u[0].shape).astype(np.float32) for k, c in zip(self.k, h)]

    def advect(self, f, dt, sharp=True):
        back = [a - dt * u for a, u in zip(self.at, self.u)]
        g = sample(f, back, self.n)
        if not sharp:
            return g
        ahead = [a + dt * u for a, u in zip(self.at, self.u)]
        fixed = g + 0.5 * (f - sample(g, ahead, self.n))
        # No new extremes: clamp to the eight cells it came from (their range, roughly, by a small blur box).
        i = [np.floor(c).astype(np.int32) % self.n for c in back]
        j = [(k + 1) % self.n for k in i]
        lo = hi = None
        for x in (i[0], j[0]):
            for y in (i[1], j[1]):
                for z in (i[2], j[2]):
                    v = f[x, y, z]
                    lo = v if lo is None else np.minimum(lo, v)
                    hi = v if hi is None else np.maximum(hi, v)
        return np.clip(fixed, lo, hi)

    def curl(self, amount, dt):
        """Vorticity confinement: gives back the small rolls the grid loses."""
        d = lambda a, ax: 0.5 * (np.roll(a, -1, ax) - np.roll(a, 1, ax))
        u, v, w = self.u
        o = [d(w, 1) - d(v, 2), d(u, 2) - d(w, 0), d(v, 0) - d(u, 1)]
        m = np.sqrt(sum(c * c for c in o))
        g = [d(m, a) for a in range(3)]
        l = np.sqrt(sum(c * c for c in g)) + 1e-5
        g = [c / l for c in g]
        f = [g[1] * o[2] - g[2] * o[1], g[2] * o[0] - g[0] * o[2], g[0] * o[1] - g[1] * o[0]]
        self.u = [a + amount * dt * b for a, b in zip(self.u, f)]


def fbm(rng, n, first, octaves):
    out, amp = np.zeros((n, n, n), np.float32), 1.0
    k = np.fft.fftfreq(n) * n
    kz = np.fft.rfftfreq(n) * n
    k2 = k[:, None, None] ** 2 + k[None, :, None] ** 2 + kz[None, None, :] ** 2
    for o in range(octaves):
        s = first / 2 ** o
        h = np.fft.rfftn(rng.standard_normal((n, n, n)).astype(np.float32)) * np.exp(-2 * (math.pi * s * 0.42 / n) ** 2 * k2)
        h[0, 0, 0] = 0
        a = np.fft.irfftn(h, s=(n, n, n)).astype(np.float32)
        out += a / a.std() * amp
        amp *= 0.62
    return out / out.std()


def light(rho, sigma):
    """The picture of one volume seen along y (z up): light it scatters towards the eye, and its cover."""
    n = rho.shape[0]
    d = np.array([-0.42, -0.45, 0.79])  # towards the light: left, the eye's side, above
    d /= np.linalg.norm(d)
    tau = np.zeros_like(rho)
    layer = np.zeros((n, n), np.float32)
    sx, sy = d[0] / d[2], d[1] / d[2]
    c = np.arange(n, dtype=np.float32)
    X, Y = np.meshgrid(c, c, indexing="ij")
    for z in range(n - 2, -1, -1):
        up = layer + rho[:, :, z + 1] / d[2]
        x, y = np.clip(X + sx, 0, n - 1.001), np.clip(Y + sy, 0, n - 1.001)
        i, j = x.astype(int), y.astype(int)
        fx, fy = x - i, y - j
        layer = (up[i, j] * (1 - fx) + up[i + 1, j] * fx) * (1 - fy) + (up[i, j + 1] * (1 - fx) + up[i + 1, j + 1] * fx) * fy
        tau[:, :, z] = layer
    tau *= sigma
    k = np.fft.fftfreq(n) * n
    kz = np.fft.rfftfreq(n) * n
    k2 = k[:, None, None] ** 2 + k[None, :, None] ** 2 + kz[None, None, :] ** 2
    near = np.fft.irfftn(np.fft.rfftn(rho) * np.exp(-2 * (math.pi * 0.05) ** 2 * k2), s=rho.shape) * sigma * n * 0.16
    # White dust passes light on from grain to grain, so its shadows stay light: a third of it is everywhere.
    glow = 0.29 * np.exp(-0.7 * tau) + 0.25 * np.exp(-0.16 * tau) + 0.27 * np.exp(-0.5 * np.clip(near, 0, None)) + 0.33
    step = 1 - np.exp(-rho * sigma)
    through = np.cumprod(1 - step, axis=1)
    through = np.concatenate([np.ones((n, 1, n), np.float32), through[:, :-1]], 1)
    w = step * through
    return (glow * w).sum(1).T[::-1], w.sum(1).T[::-1]


def run(n, seed):
    f = Flow(n, seed)
    rng = f.rng
    mid = n / 2
    s = n / 128
    r = np.sqrt(sum((a - mid) ** 2 for a in f.at))
    # The burst: a few hot spots round a core, each blowing at its own strength for its own time.
    spots = []
    for i in range(15):
        a, z = rng.uniform(0, 2 * math.pi), rng.uniform(-1, 1)
        q = math.sqrt(1 - z * z)
        d = 0 if i == 0 else rng.uniform(5, 14) * s
        p = [mid + d * c for c in (q * math.cos(a), q * math.sin(a), z)]
        g = np.exp(-sum((x - c) ** 2 for x, c in zip(f.at, p)) / (2 * (rng.uniform(3.0, 5.6) * s) ** 2))
        spots.append((g.astype(np.float32), rng.uniform(0.4, 1.8), rng.uniform(3.0, 9.0)))
    ripple = fbm(rng, n, 24 * s, 3)
    carried = fbm(rng, n, 15 * s, 3)
    rho = (np.exp(-(r / (10 * s)) ** 4) * np.clip(1 + 0.45 * ripple, 0, None)).astype(np.float32)
    # Turbulence of every size, over all the room the puff will take: it folds the edge in as it grows.
    swirl = [fbm(rng, n, 19 * s, 4) for _ in range(3)]
    room = np.exp(-(r / (44 * s)) ** 4).astype(np.float32)
    f.u = [room * c * 0.95 * s for c in swirl]
    f.project()
    steps, frames = 2, []
    t = 0.0
    for frame in range(FRAMES):
        for _ in range(steps):
            blow = sum(g * power * math.exp(-t / life) for g, power, life in spots) * 0.50
            f.curl(0.12 * math.exp(-t / 45), 1.0)
            f.u[2] += 0.010 * s * np.minimum(rho, 1.0)
            f.project(blow if t < 40 else None)
            speed = max(float(np.abs(c).max()) for c in f.u)
            carried = f.advect(carried, 1.0)
            rho = np.clip(f.advect(rho, 1.0) + blow * 0.10, 0, 1.6)
            f.u = [f.advect(c, 1.0) * 0.978 for c in f.u]
            t += 1.0
        age = (frame + 1) / FRAMES
        # Thin places go first: what is left at the end is wisps, then nothing.
        gone = 0.95 * age ** 1.5
        body = np.clip(rho * np.clip(1 + 0.42 * carried, 0.05, None) - gone * np.clip(0.8 + 0.35 * carried, 0.1, None), 0, None)
        body *= 0.28 + 0.72 * (1 - age) ** 1.6
        body = np.clip(f.smooth(body, (0.45 + 1.5 * age) * s), 0, None)
        frames.append(light(body, 0.16 / s))
        if frame % 8 == 0:
            print(f"[puffs] frame {frame:2d}  speed {speed:5.2f}  cover {frames[-1][1].mean():.3f}  widest {(frames[-1][1].max(0) > 0.05).sum() / n:.2f}", flush=True)
    return frames


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--n", type=int, default=72)
    ap.add_argument("--seed", type=int, default=7)
    ap.add_argument("--out", default=os.path.join(REPO, "Assets", "Roomfire", "Art", "Fx"))
    ap.add_argument("--look")
    args = ap.parse_args()
    frames = run(args.n, args.seed)
    size = GRID * PX
    a = np.zeros((size, size, 2), np.float32)
    g = (np.arange(PX) + 0.5) / PX * 2 - 1
    e = np.clip((1 - np.abs(g)) / 0.16, 0, 1)
    e = e * e * (3 - 2 * e)
    for i, (glow, cover) in enumerate(frames):
        im = [np.asarray(Image.fromarray(c.astype(np.float32)).resize((PX, PX), Image.BICUBIC)) for c in (glow, cover)]
        y, x = i // GRID * PX, i % GRID * PX
        a[y:y + PX, x:x + PX] = np.dstack(im) * (e[None, :] * e[:, None])[..., None]
    cover = np.clip(a[..., 1], 0, 1)
    glow = a[..., 0] / np.maximum(a[..., 1], 1e-3)
    glow = np.clip(glow / np.percentile(glow[cover > 0.3], 98), 0, 1)
    # Under thin smoke, the light of the thick smoke next to it: edges must not go dark when filtered.
    w = cover ** 2 + 1e-5
    f = np.fft.rfftfreq(size)[None, :] ** 2 + np.fft.fftfreq(size)[:, None] ** 2
    k = np.exp(-2 * (math.pi * 5) ** 2 * f)
    soft = np.fft.irfft2(np.fft.rfft2(glow * w) * k, s=w.shape) / np.maximum(np.fft.irfft2(np.fft.rfft2(w) * k, s=w.shape), 1e-6)
    m = np.clip(cover / 0.25, 0, 1)
    glow = np.clip(glow * m + soft * (1 - m), 0, 1)
    os.makedirs(args.out, exist_ok=True)
    rgba = np.dstack([glow, glow, glow, cover])
    Image.fromarray((rgba * 255 + 0.5).astype(np.uint8), "RGBA").save(os.path.join(args.out, "Puff.png"))
    if args.look:
        back = np.full((size, size, 3), 0.42)
        tint = np.array([0.80, 0.77, 0.72])
        im = back * (1 - cover[..., None]) + (glow * cover)[..., None] * tint
        Image.fromarray((np.clip(im, 0, 1) * 255).astype(np.uint8)).save(os.path.join(args.look, "puff_look.png"))


if __name__ == "__main__":
    main()

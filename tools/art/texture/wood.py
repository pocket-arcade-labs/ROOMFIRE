"""
The figure of a wooden stock for compose.py (config compose.wood): one block of walnut, cut to the part's shape.

The figure is a solid, not a picture laid on the sides: the growth rings are drums round the tree's centre line
(pith_mm, x and y in the weapon's model space, mm) that run along the bore, so a ring that leaves the right side
comes up on the top at the same place, a side cut across the rings shows close straight lines and a face along them
shows wide arches. The rings' colour comes from a CC0 veneer scan (across the rings: the scan's x, along the trunk:
its y), as the ratio to its own local mean, so only the finish table's colour sets the tone. Pores and fibres are
finer than the scan's pixel and are drawn here: short dark strokes along the grain.

    figure(cfg, p, n, texel, scan, seed) -> albedo factor (n, 3), roughness change (n), height (n, unit: the pore's depth)

    python3 tools/art/texture/wood.py <cc0 folder> <out.png> [compose config]     a swatch: right side, top, left side
"""
import json
import os
import sys

import cv2
import numpy as np


class Scan:
    """A veneer scan's colour over its own local mean, each channel as a Gaussian pyramid."""

    def __init__(self, path, mm_per_px, mean_mm=110.0, levels=6):
        img = cv2.imread(path)[:, :, ::-1].astype(np.float32) / 255.0
        lin = np.where(img <= 0.04045, img / 12.92, ((img + 0.055) / 1.055) ** 2.4)
        small = cv2.resize(lin, None, fx=1 / 16, fy=1 / 16, interpolation=cv2.INTER_AREA)
        small = np.tile(small, (3, 3, 1))                          # the scan tiles
        small = cv2.GaussianBlur(small, (0, 0), mean_mm / mm_per_px / 16)
        h, w = lin.shape[0] // 16, lin.shape[1] // 16
        mean = cv2.resize(small[h:2 * h, w:2 * w], (lin.shape[1], lin.shape[0]), interpolation=cv2.INTER_LINEAR)
        ratio = lin / np.maximum(mean, 1e-4)
        self.mm = mm_per_px
        self.pyr = [ratio]
        for _ in range(levels - 1):
            self.pyr.append(cv2.pyrDown(self.pyr[-1], borderType=cv2.BORDER_REFLECT))

    def sample(self, x_mm, y_mm, texel_mm):
        n = len(x_mm)
        out = np.ones((n, 3), np.float32)
        lev = np.clip(np.log2(np.maximum(texel_mm, 1e-6) / self.mm), 0, len(self.pyr) - 1.001)
        l0 = np.floor(lev).astype(np.int32)
        fr = (lev - l0).astype(np.float32)
        for L in np.unique(l0):
            s = np.nonzero(l0 == L)[0]
            acc = np.zeros((len(s), 3), np.float32)
            for k, wgt in ((L, 1 - fr[s]), (L + 1, fr[s])):
                img = self.pyr[k]
                h, w = img.shape[:2]
                sc = 2.0 ** k
                rows = -(-len(s) // 4096)
                u = np.zeros(rows * 4096, np.float32)
                v = np.zeros(rows * 4096, np.float32)
                u[:len(s)] = np.mod(x_mm[s] / (self.mm * sc), w)
                v[:len(s)] = np.mod(y_mm[s] / (self.mm * sc), h)
                val = cv2.remap(img, u.reshape(rows, 4096), v.reshape(rows, 4096), cv2.INTER_LINEAR, borderMode=cv2.BORDER_WRAP)
                acc += wgt[:, None] * val.reshape(-1, 3)[:len(s)]
            out[s] = acc
        return out


def _smooth(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)


def figure(cfg, p, n, texel, scan, seed):
    from compose import fbm3, vnoise3
    p = np.asarray(p, np.float32)
    px, py = cfg.get("pith_mm", [-70.0, -190.0])
    z = p[:, 2] + float(cfg.get("along_mm", 0.0))                   # which stretch of the trunk
    slope = float(cfg.get("slope", 0.05))                          # the grain climbs this much towards the muzzle
    x, y = p[:, 0] - px, p[:, 1] - py - slope * p[:, 2]
    q = np.stack([x, y, z], 1)
    # a tree is no drum: the rings wander along the trunk and a little round it
    wander = float(cfg.get("wander_mm", 7.0))
    r = np.hypot(x, y)
    r = r + 2 * wander * (fbm3(q / np.array([70, 70, 230], np.float32), 3, seed + 401) - 0.5)
    r = r + 0.36 * wander * (fbm3(q / np.array([12, 12, 60], np.float32), 2, seed + 409) - 0.5)
    # a face that lies along the rings holds one stretch of the scan's x: only its broad tones, no stretched pixels
    along = np.abs((n[:, 0] * x + n[:, 1] * y) / np.maximum(np.hypot(x, y), 1e-3))
    ratio = scan.sample(r + float(cfg.get("across_mm", 0.0)), z, texel * (1 + 9 * _smooth(0.75, 1.0, along)))
    lum = ratio @ np.array([0.2126, 0.7152, 0.0722], np.float32)
    g = float(cfg.get("contrast", 1.9))
    alb = np.clip(ratio, 0.3, 2.0) ** g
    # fibres: long faint streaks of tone, broken along the trunk
    fib = 0.55 * vnoise3(q / np.array([1.3, 1.3, 34], np.float32), seed + 419) + 0.45 * vnoise3(q / np.array([0.7, 0.7, 14], np.float32), seed + 421)
    alb *= (1 + float(cfg.get("fibre", 0.3)) * (fib - 0.5))[:, None]
    # pores: dark strokes 3 to 9 mm long, not finer than the texels can carry, thicker sown in the light early wood
    fine = max(0.42, 1.25 * float(np.median(texel)))
    pn = vnoise3(q / np.array([fine, fine, 5.0], np.float32), seed + 431)
    pl = vnoise3(q / np.array([1.35 * fine, 1.35 * fine, 9.0], np.float32), seed + 433)
    sown = 0.35 + 0.65 * _smooth(0.9, 1.08, lum)
    pore = np.maximum(_smooth(0.66, 0.84, pn), 0.8 * _smooth(0.72, 0.86, pl)) * sown
    alb *= (1 - float(cfg.get("pore", 0.5)) * pore)[:, None]
    # broad drifts of tone, as oil and age leave them
    drift = fbm3(q / np.array([26, 26, 110], np.float32), 3, seed + 439) - 0.5
    alb *= np.stack([1 + 0.34 * drift, 1 + 0.40 * drift, 1 + 0.46 * drift], 1)
    alb *= float(cfg.get("tone", 1.0))
    rough = 0.08 * pore - 0.03 * _smooth(0.0, 0.3, 1 - lum)
    height = -pore + 0.25 * (fib - 0.5)
    return alb.astype(np.float32), rough.astype(np.float32), height.astype(np.float32)


if __name__ == "__main__":
    HERE = os.path.dirname(os.path.abspath(__file__))
    sys.path.insert(0, HERE)
    lib = {t["id"]: t for t in json.load(open(os.path.join(HERE, "library.json")))["textures"]}
    conf = json.load(open(sys.argv[3]))["compose"] if len(sys.argv) > 3 else {}
    for w in conf.get("wood", [{"parts": ["stock"]}]):
        t = lib[w.get("scan", "walnut_veneer")]
        sc = Scan(os.path.join(sys.argv[1], "textures", t["id"], t["id"] + "_diff_4k.jpg"), t["mm_per_px"])
        mm = 0.35
        target = np.array([0.12, 0.055, 0.026], np.float32)
        rows = []
        for face, half in (("right", 62), ("top", 22), ("left", 62)):
            zz, tt = np.meshgrid(np.arange(-345, 460, mm), np.arange(-half, half, mm))
            zz, tt = zz.ravel(), -tt.ravel()
            if face == "top":
                P = np.stack([tt, np.full(len(zz), 5.0), zz], 1)
            else:
                P = np.stack([np.full(len(zz), 21.0 if face == "right" else -21.0), tt - 45, zz], 1)
            N = np.tile(np.array({"right": [1, 0, 0], "top": [0, 1, 0], "left": [-1, 0, 0]}[face], np.float32), (len(zz), 1))
            alb, ro, he = figure(w, P, N, np.full(len(zz), mm, np.float32), sc, conf.get("seed", 5))
            c = np.clip(target * alb, 0, 1)
            img = np.where(c <= 0.0031308, 12.92 * c, 1.055 * c ** (1 / 2.4) - 0.055)
            n_w = len(np.arange(-345, 460, mm))
            rows.append(np.pad((img.reshape(-1, n_w, 3) * 255).astype(np.uint8), ((0, 8), (0, 0), (0, 0))))
        out = np.concatenate(rows)
        name = sys.argv[2] if len(conf.get("wood", [1])) == 1 else sys.argv[2].replace(".png", "_%s.png" % w["parts"][0])
        cv2.imwrite(name, out[:, :, ::-1])
        print(name, out.shape)

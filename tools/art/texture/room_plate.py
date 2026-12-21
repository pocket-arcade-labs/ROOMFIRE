"""
The in-room backdrop for gate v2 and the review board, made from a pinned CC0 interior HDRI instead of
a private photo: a pinhole view of the equirectangular HDRI at the phone camera's field of view, exposed
the way a phone's auto exposure would (the frame's mean sRGB luma brought to a target), sRGB-encoded.
Deterministic (numpy only), so every machine builds the same plate from the same file, and the file is
checked against its sha256 first.

    python3 -I tools/art/texture/room_plate.py <file.hdr> <out.png> [--yaw 0] [--pitch -8] [--hfov 64]
        [--size 2340x1080] [--mean-luma 0.311] [--sha256 HEX]

The HDRI comes from tools/art/texture/fetch_cc0.py (library.json "hdris"); quality_gate_v2.json "room"
pins which one, its sha256, licence and the view. yaw 0 looks at the middle column of the image (u 0.5),
positive yaw turns right, positive pitch looks up. Radiance RGBE files only (flat or new-style RLE).
"""
import argparse
import hashlib
import math
import os
import sys

import numpy as np
from PIL import Image


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def read_hdr(path):
    """Radiance RGBE -> float32 (H, W, 3) linear. Supports the standard header and new-style RLE scanlines."""
    with open(path, "rb") as f:
        data = f.read()
    pos = 0
    fmt = None
    while True:
        end = data.index(b"\n", pos)
        line = data[pos:end].strip()
        pos = end + 1
        if line.startswith(b"FORMAT="):
            fmt = line[7:]
        if not line:
            break
    if fmt not in (None, b"32-bit_rle_rgbe"):
        raise ValueError("%s: unsupported HDR format %r" % (path, fmt))
    end = data.index(b"\n", pos)
    res = data[pos:end].split()
    pos = end + 1
    if res[0] != b"-Y" or res[2] != b"+X":
        raise ValueError("%s: unsupported orientation %r" % (path, res))
    H, W = int(res[1]), int(res[3])
    buf = np.frombuffer(data, dtype=np.uint8, offset=pos)
    out = np.empty((H, W, 4), np.uint8)
    p = 0
    for y in range(H):
        if 8 <= W < 32768 and buf[p] == 2 and buf[p + 1] == 2 and (int(buf[p + 2]) << 8 | int(buf[p + 3])) == W:
            p += 4
            for c in range(4):
                x = 0
                row = out[y, :, c]
                while x < W:
                    n = int(buf[p])
                    p += 1
                    if n > 128:
                        n -= 128
                        row[x:x + n] = buf[p]
                        p += 1
                    else:
                        row[x:x + n] = buf[p:p + n]
                        p += n
                    x += n
        else:
            out[y] = buf[p:p + 4 * W].reshape(W, 4)
            p += 4 * W
    e = out[..., 3].astype(np.int32)
    scale = np.where(e > 0, np.ldexp(1.0, e - 136), 0.0).astype(np.float32)
    return out[..., :3].astype(np.float32) * scale[..., None]


def view(env, yaw_deg, pitch_deg, hfov_deg, size):
    """Bilinear pinhole view (W, H) of an equirectangular image: rows top to bottom."""
    W, H = size
    Hs, Ws = env.shape[:2]
    f = (W / 2.0) / math.tan(math.radians(hfov_deg) / 2.0)
    xs = (np.arange(W) + 0.5 - W / 2.0) / f
    ys = (H / 2.0 - (np.arange(H) + 0.5)) / f
    x, y = np.meshgrid(xs, ys)
    d = np.stack([x, y, np.ones_like(x)], -1)                    # camera: x right, y up, z forward
    d /= np.linalg.norm(d, axis=-1, keepdims=True)
    cp, sp = math.cos(math.radians(pitch_deg)), math.sin(math.radians(pitch_deg))
    cy, sy = math.cos(math.radians(yaw_deg)), math.sin(math.radians(yaw_deg))
    dy = d[..., 1] * cp + d[..., 2] * sp                         # pitch about x (up positive)
    dz = -d[..., 1] * sp + d[..., 2] * cp
    dx = d[..., 0] * cy + dz * sy                                # yaw about y (right positive)
    dz = -d[..., 0] * sy + dz * cy
    lon = np.arctan2(dx, dz)                                     # 0 = the middle column
    lat = np.arcsin(np.clip(dy, -1, 1))
    u = (lon / (2 * math.pi) + 0.5) * Ws - 0.5
    v = (0.5 - lat / math.pi) * Hs - 0.5
    u0 = np.floor(u).astype(np.int64)
    v0 = np.clip(np.floor(v).astype(np.int64), 0, Hs - 2)
    fu = (u - u0)[..., None].astype(np.float32)
    fv = np.clip(v - v0, 0, 1)[..., None].astype(np.float32)
    u0 %= Ws
    u1 = (u0 + 1) % Ws
    a = env[v0, u0] * (1 - fu) + env[v0, u1] * fu
    b = env[v0 + 1, u0] * (1 - fu) + env[v0 + 1, u1] * fu
    return a * (1 - fv) + b * fv


def encode(lin):
    lin = np.clip(lin, 0.0, 1.0)
    return np.where(lin <= 0.0031308, 12.92 * lin, 1.055 * np.power(lin, 1 / 2.4) - 0.055)


def plate(hdr, out, yaw=0.0, pitch=-8.0, hfov=64.0, size=(2340, 1080), mean_luma=0.311, expect_sha256=None):
    """Write the plate; returns {"sha256_hdr", "exposure", "mean_luma"}. Raises when the HDRI is missing
    or its sha256 differs from expect_sha256."""
    if not os.path.isfile(hdr):
        raise FileNotFoundError("room HDRI %s missing: run tools/art/texture/fetch_cc0.py" % hdr)
    got = sha256(hdr)
    if expect_sha256 and got != expect_sha256:
        raise ValueError("room HDRI %s sha256 %s, pinned %s: not used" % (hdr, got, expect_sha256))
    lin = view(read_hdr(hdr), yaw, pitch, hfov, size)
    # auto exposure: bisect the gain that brings the mean sRGB-encoded luma (ARCore's pixel intensity,
    # what fp_preview's estimate reads) to mean_luma
    lo, hi = 1e-4, 1e3
    for _ in range(60):
        k = math.sqrt(lo * hi)
        m = float((encode(lin * k) @ np.array([0.2126, 0.7152, 0.0722], np.float32)).mean())
        lo, hi = (k, hi) if m < mean_luma else (lo, k)
    k = math.sqrt(lo * hi)
    img = np.round(encode(lin * k) * 255.0).astype(np.uint8)
    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    Image.fromarray(img).save(out)
    return {"sha256_hdr": got, "exposure": round(k, 6), "mean_luma": round(m, 4)}


def main(argv):
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[1])
    ap.add_argument("hdr")
    ap.add_argument("out")
    ap.add_argument("--yaw", type=float, default=0.0)
    ap.add_argument("--pitch", type=float, default=-8.0)
    ap.add_argument("--hfov", type=float, default=64.0)
    ap.add_argument("--size", default="2340x1080")
    ap.add_argument("--mean-luma", type=float, default=0.311)
    ap.add_argument("--sha256", default=None)
    a = ap.parse_args(argv)
    size = tuple(int(v) for v in a.size.split("x"))
    print(plate(a.hdr, a.out, a.yaw, a.pitch, a.hfov, size, a.mean_luma, a.sha256))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

"""
PNG in and out with numpy and zlib only, for the art pipeline v2 tools: bake_masks.py runs inside
Blender's Python (no PIL, no OpenCV) and compose.py may run without either.

    write(path, a, bits=8)   a: (h, w), (h, w, 3) or (h, w, 4); floats are taken as 0..1 and
                             quantised (round half up), integers are written as they are
    read(path)               -> uint8 or uint16 array, (h, w) or (h, w, c), rows top to bottom

Arrays are in image order (row 0 is the top of the picture, as every PNG viewer shows it). A
texture's v = 1 edge is the top row: a bake buffer from Blender (row 0 at v = 0) is flipped once on
the way out (np.flipud) by the caller.

The writer uses the Up filter on every row (fast in numpy, and it compresses smooth bakes about as
well as adaptive filtering). The reader undoes all five PNG filters; None, Sub and Up are
vectorised, Average and Paeth run row by row (slow on 4K maps from other encoders: use OpenCV or
PIL there when they are available, which read() does first).
"""
import struct
import zlib

import numpy as np

_COLOR_TYPE = {1: 0, 2: 4, 3: 2, 4: 6}          # channels -> PNG colour type (grey, grey+alpha, RGB, RGBA)
_CHANNELS = {0: 1, 4: 2, 2: 3, 6: 4}


def _chunk(tag, data):
    return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)


def quantise(a, bits=8):
    """0..1 floats -> uint8 / uint16 (clipped, rounded)."""
    top = (1 << bits) - 1
    q = np.clip(np.asarray(a, dtype=np.float64) * top + 0.5, 0, top)
    return q.astype(np.uint16 if bits == 16 else np.uint8)


def write(path, a, bits=8, level=6):
    a = np.asarray(a)
    if a.dtype.kind == "f":
        a = quantise(a, bits)
    elif bits == 16:
        a = a.astype(np.uint16)
    else:
        a = a.astype(np.uint8)
    if a.ndim == 2:
        a = a[:, :, None]
    h, w, c = a.shape
    if c not in _COLOR_TYPE:
        raise ValueError("pngio.write: 1 to 4 channels, got %d" % c)
    if bits == 16:
        raw = a.astype(">u2").view(np.uint8).reshape(h, w * c * 2)
    else:
        raw = a.reshape(h, w * c)
    # Up filter: each row minus the row above (mod 256), the first row against zeros.
    up = np.empty_like(raw)
    up[0] = raw[0]
    up[1:] = raw[1:] - raw[:-1]
    rows = np.concatenate([np.full((h, 1), 2, np.uint8), up], axis=1)
    data = zlib.compress(rows.tobytes(), level)
    ihdr = struct.pack(">IIBBBBB", w, h, bits, _COLOR_TYPE[c], 0, 0, 0)
    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n" + _chunk(b"IHDR", ihdr) + _chunk(b"IDAT", data) + _chunk(b"IEND", b""))


def _read_numpy(path):
    with open(path, "rb") as f:
        blob = f.read()
    if blob[:8] != b"\x89PNG\r\n\x1a\n":
        raise ValueError("%s: not a PNG" % path)
    pos, idat, hdr = 8, [], None
    while pos < len(blob):
        n = struct.unpack(">I", blob[pos:pos + 4])[0]
        tag = blob[pos + 4:pos + 8]
        body = blob[pos + 8:pos + 8 + n]
        if tag == b"IHDR":
            hdr = struct.unpack(">IIBBBBB", body)
        elif tag == b"IDAT":
            idat.append(body)
        elif tag == b"IEND":
            break
        pos += 12 + n
    w, h, bits, ctype, _, _, interlace = hdr
    if interlace or ctype not in _CHANNELS or bits not in (8, 16):
        raise ValueError("%s: only 8/16-bit grey, grey+alpha, RGB, RGBA, non-interlaced" % path)
    c = _CHANNELS[ctype]
    bpp = c * bits // 8
    stride = w * bpp
    rows = np.frombuffer(zlib.decompress(b"".join(idat)), np.uint8).reshape(h, stride + 1)
    filt, data = rows[:, 0], rows[:, 1:].copy()
    out = np.zeros_like(data)
    prev = np.zeros(stride, np.uint8)
    for y in range(h):
        line, f = data[y], filt[y]
        if f == 0:
            cur = line
        elif f == 1:
            cur = line.reshape(w, bpp).cumsum(axis=0, dtype=np.uint64).astype(np.uint8).ravel()
        elif f == 2:
            cur = line + prev
        elif f == 3:
            cur = line.copy()
            for x in range(stride):
                left = int(cur[x - bpp]) if x >= bpp else 0
                cur[x] = (int(line[x]) + ((left + int(prev[x])) >> 1)) & 255
        else:
            cur = line.copy()
            for x in range(stride):
                a_ = int(cur[x - bpp]) if x >= bpp else 0
                b_ = int(prev[x])
                c_ = int(prev[x - bpp]) if x >= bpp else 0
                p = a_ + b_ - c_
                pa, pb, pc = abs(p - a_), abs(p - b_), abs(p - c_)
                pr = a_ if (pa <= pb and pa <= pc) else (b_ if pb <= pc else c_)
                cur[x] = (int(line[x]) + pr) & 255
        out[y] = cur
        prev = cur
    if bits == 16:
        img = out.view(">u2").astype(np.uint16).reshape(h, w, c)
    else:
        img = out.reshape(h, w, c)
    return img[:, :, 0] if c == 1 else img


def read(path):
    """uint8 / uint16 array in RGB(A) order, rows top to bottom."""
    try:
        import cv2  # noqa: F401  (fast path outside Blender)
        img = cv2.imread(path, cv2.IMREAD_UNCHANGED)
        if img is None:
            raise OSError(path)
        if img.ndim == 3:
            img = img[:, :, [2, 1, 0, 3][:img.shape[2]]] if img.shape[2] in (3, 4) else img
        return img
    except ImportError:
        return _read_numpy(path)


def to_float(img):
    """uint8 / uint16 -> float32 0..1."""
    top = 65535.0 if img.dtype == np.uint16 else 255.0
    return img.astype(np.float32) / top

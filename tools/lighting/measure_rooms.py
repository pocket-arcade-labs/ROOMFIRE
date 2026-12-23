#!/usr/bin/env python3
"""How strong the light of a real room is on what the game puts into it, measured on interior HDRIs.

Each room is seen in eight directions through a phone camera's field of view and exposed as the phone
would expose it (the frame's mean sRGB luma brought to --luma). Per unit of the game's light level
(1 = a mean luma of 0.5, LightMath.NominalBrightness), it prints the light a white surface would get
facing up, facing down and facing the brightest and the darkest of the four sides, the mean radiance all
round (what metal mirrors, the lights included) and the mean of the frame itself, plus how much of the
frame's own colour cast the room's light has. LightMath's room light, make_lighting_assets.py's room and
LightMathTests' ranges come from these numbers (DECISIONS 152).

    python3 -I tools/lighting/measure_rooms.py <folder or file.hdr> ... [--luma 0.45]

The 17 rooms of DECISIONS 152, CC0 from Poly Haven (polyhaven.com/a/<name>), are measured and never shipped:
anniversary_lounge blinds cabin comfy_cafe fireplace glasshouse_interior hotel_room kiara_interior lebombo
lythwood_lounge lythwood_room relax_inn_seaview_suite small_empty_house small_empty_room_1
small_empty_room_2 small_empty_room_3 vintage_measuring_lab
"""
import glob
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "art", "texture"))
import room_plate  # noqa: E402  (the reader and the camera the art gate's room picture is made with)

LUMA = np.array([0.2126, 0.7152, 0.0722])
PITCH, HFOV = -8.0, 64.0                     # as the art gate's camera
SIDES = ((-1.0, 0.0), (1.0, 0.0), (0.0, 1.0), (0.0, -1.0))   # left, right, ahead, behind (x, z)


def sphere(hdr, w=256, h=128):
    """The room as directions (+z the middle column, +x to its right), solid angles and radiance."""
    f = max(1, hdr.shape[1] // w)
    img = hdr[:hdr.shape[0] // f * f, :hdr.shape[1] // f * f].astype(np.float64)
    img = img.reshape(img.shape[0] // f, f, img.shape[1] // f, f, 3).mean((1, 3))
    rows, cols = img.shape[:2]
    lon = ((np.arange(cols) + 0.5) / cols - 0.5) * 2 * math.pi
    lat = (0.5 - (np.arange(rows) + 0.5) / rows) * math.pi
    lon, lat = np.meshgrid(lon, lat)
    d = np.stack([np.cos(lat) * np.sin(lon), np.sin(lat), np.cos(lat) * np.cos(lon)], -1).reshape(-1, 3)
    omega = (np.cos(lat) * (2 * math.pi / cols) * (math.pi / rows)).reshape(-1)
    return d, omega, img.reshape(-1, 3)


def on_surface(d, omega, rad, n):
    """Light on a white surface facing n, in Unity's units (the radiance it sends back)."""
    return (np.maximum(d @ np.asarray(n, float), 0.0) * omega) @ (rad @ LUMA) / math.pi


def main(argv):
    luma = 0.45
    if "--luma" in argv:
        i = argv.index("--luma")
        luma = float(argv[i + 1])
        argv = argv[:i] + argv[i + 2:]
    files = sorted(f for a in argv for f in (glob.glob(os.path.join(a, "*.hdr")) if os.path.isdir(a) else [a]))
    if not files:
        sys.exit(__doc__)
    names = ("up", "down", "brightest side", "darkest side", "all round", "frame")
    rows, cast = [], []
    for path in files:
        hdr = room_plate.read_hdr(path)
        d, omega, rad = sphere(hdr)
        up, down = on_surface(d, omega, rad, (0, 1, 0)), on_surface(d, omega, rad, (0, -1, 0))
        room = []
        for yaw in range(0, 360, 45):
            frame = room_plate.view(hdr, yaw, PITCH, HFOV, (390, 180)).astype(np.float64)
            lo, hi = 1e-5, 1e4
            for _ in range(50):                      # the exposure that brings the frame to the target
                k = math.sqrt(lo * hi)
                lo, hi = (k, hi) if (room_plate.encode(frame * k) @ LUMA).mean() < luma else (lo, k)
            seen = np.clip(frame * k, 0, 1).reshape(-1, 3).mean(0)
            c, s = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
            sides = [on_surface(d, omega, rad, (x * c + z * s, 0, -x * s + z * c)) for x, z in SIDES]
            mean = omega @ rad / omega.sum()
            per_level = k / (luma / 0.5)
            room.append([v * per_level for v in (up, down, max(sides), min(sides), mean @ LUMA)] + [seen @ LUMA / (luma / 0.5)])
            cast.append((seen / (seen @ LUMA) - 1, mean / (mean @ LUMA) - 1))
        rows += room
        print("%-28s" % os.path.basename(path)[:-4] + "  ".join("%s %.2f" % (n, v) for n, v in zip(names, np.median(room, 0))))
    print("\nper unit of light level, %d rooms in 8 directions" % len(files))
    for i, name in enumerate(names):
        print("%-15s quarter %.2f  median %.2f  three quarters %.2f" % ((name,) + tuple(np.percentile(np.array(rows)[:, i], [25, 50, 75]))))
    seen, light = (np.array([c[i] for c in cast]).reshape(-1) for i in (0, 1))
    print("share of the frame's colour cast in the room's light: %.2f" % (seen @ light / (seen @ seen)))


if __name__ == "__main__":
    main(sys.argv[1:])

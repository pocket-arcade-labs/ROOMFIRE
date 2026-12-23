#!/usr/bin/env python3
"""Generate ROOMFIRE's original lighting assets (no downloaded HDRIs, no third-party images).

1. Assets/Roomfire/Resources/Lighting/RoomfireInterior.hdr
   A neutral interior as an equirectangular (latitude-longitude) Radiance HDR, 1024 x 512, that
   ArRig assigns as RenderSettings.customReflectionTexture. Unity imports it as a cubemap (the
   rules are in Assets/Roomfire/Editor/ArtImportRules.cs). It is what weapon metal mirrors wherever
   AR Foundation has no environment probe of the real room yet: a 5 x 4 m room, 2.6 m high, seen
   from 1.4 m: a round ceiling light, a pale ceiling, warm and neutral walls, a low dark furniture
   band, a door, a window ahead and one behind, a lamp with a shade at the side, a darker wooden
   floor. Nothing in it is saturated, so a reflection never tints the weapon blue or green.
   Its levels are measured, not guessed (tools/lighting/measure_rooms.py, DECISIONS 152): the walls,
   floor and ceiling average what a phone's exposed frame of a real room averages, and the lights
   are as much brighter than that as in real rooms, so metal and edges catch a highlight whichever
   way the player turns. The game scales it by the light level and tints it with part of the
   estimated light colour (ArLightEstimator).
   (Step 2, the procedural RoomfireMicroDetail_Normal.png the weapon shader's high tier tiled, was
   retired by DECISIONS 119: the detail normals are now built from CC0 scans by
   tools/art/texture/detail_normals.py and run on every tier.)

Deterministic: the same script writes the same bytes. Needs numpy and Pillow.
usage: python3 tools/lighting/make_lighting_assets.py [--preview out.png]
"""
import argparse
import os

import numpy as np
from PIL import Image

REPO = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
HDR_PATH = os.path.join(REPO, "Assets/Roomfire/Resources/Lighting/RoomfireInterior.hdr")

# Room, Unity axes (+x right, +y up, +z forward), eye at the origin.
EYE_H = 1.4
HALF_X, HALF_Z = 2.5, 2.0
FLOOR_Y, CEIL_Y = -EYE_H, 2.6 - EYE_H

# Linear albedos (kept near neutral on purpose).
CEILING = np.array([0.80, 0.79, 0.76])
WALL_WARM = np.array([0.62, 0.55, 0.47])
WALL_NEUTRAL = np.array([0.55, 0.54, 0.52])
FLOOR = np.array([0.20, 0.15, 0.11])
FURNITURE = np.array([0.08, 0.075, 0.07])
DOOR = np.array([0.36, 0.33, 0.30])

# The lights: positions and radiance per unit of light level (level 1 is a camera frame of mean sRGB
# luma 0.5). There is one within about 60 degrees of every heading. The weapon's tops and near side
# mirror what is ahead of the player, so the window ahead (+z, where an AR session starts out
# looking) is the one that draws its edges.
LAMP_POS = np.array([0.2, CEIL_Y, 0.2])      # ceiling fixture centre
LAMP_RADIUS = 0.32
LAMP_RADIANCE = 6.5 * np.array([1.0, 0.95, 0.86])
WINDOW_POS = np.array([0.5, 0.15, HALF_Z])   # ahead
WINDOW_HALF = 0.62
WINDOW_RADIANCE = 7.0 * np.array([0.97, 1.0, 1.03])
BACK_POS = np.array([0.25, 0.20, -HALF_Z])   # behind
BACK_HALF = 0.58
BACK_RADIANCE = 4.5 * np.array([0.97, 1.0, 1.03])
SHADE_POS = np.array([-2.1, 0.10, 0.35])     # a lamp's shade, at the left
SHADE_HALF = (0.24, 0.20)
SHADE_RADIANCE = 8.0 * np.array([1.0, 0.88, 0.70])
BOUNCE = 0.42                                # light everywhere, against the fixtures' powers below
FIXTURES = ((LAMP_POS, (0.0, -1.0, 0.0), 1.0), (WINDOW_POS, (0.0, 0.0, -1.0), 1.4),
            (BACK_POS, (0.0, 0.0, 1.0), 1.0), (SHADE_POS, None, 0.35))

# Mean luminance of the room without its lights, over the sphere, per unit of light level. In 17 real
# rooms, each seen in 8 directions through a phone camera's field of view and exposed as the phone
# would, the frame averages 0.24 (quarter to three quarters 0.21 to 0.28) in linear light and the whole
# sphere, lights and all, 0.52 (0.35 to 0.97): the lights that a frame seldom shows are more than half
# of it. This room comes to 0.53 with its lights. Before DECISIONS 152 it was 0.113, its
# upper half dimmed and its lights no brighter than a sheet of paper, and dark metal had nothing to
# mirror: every weapon read as a black cut-out.
WALLS_LUMINANCE = 0.20
LUMA = np.array([0.2126, 0.7152, 0.0722])


def directions(w, h):
    """Unit view direction per equirect pixel: u = 0.5 is +z, u increases towards +x; v = 0 is up."""
    u = (np.arange(w) + 0.5) / w
    v = (np.arange(h) + 0.5) / h
    phi = (u - 0.5) * 2.0 * np.pi          # longitude, 0 at +z
    theta = (0.5 - v) * np.pi              # latitude, +pi/2 up
    phi, theta = np.meshgrid(phi, theta)
    d = np.stack([np.cos(theta) * np.sin(phi), np.sin(theta), np.cos(theta) * np.cos(phi)], axis=-1)
    return d


def smoothstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def render_room(w=1024, h=512):
    d = directions(w, h)
    dx, dy, dz = d[..., 0], d[..., 1], d[..., 2]
    big = 1e9
    with np.errstate(divide="ignore", invalid="ignore"):
        tx = np.where(dx > 0, HALF_X / dx, np.where(dx < 0, -HALF_X / dx, big))
        tz = np.where(dz > 0, HALF_Z / dz, np.where(dz < 0, -HALF_Z / dz, big))
        ty = np.where(dy > 0, CEIL_Y / dy, np.where(dy < 0, FLOOR_Y / dy, big))
    t = np.minimum(np.minimum(tx, tz), ty)
    p = d * t[..., None]
    hit_y = ty <= np.minimum(tx, tz)
    hit_x = (~hit_y) & (tx <= tz)
    hit_z = (~hit_y) & (~hit_x)

    # Surface normal (pointing into the room) and albedo.
    n = np.zeros_like(p)
    n[..., 1] = np.where(hit_y & (dy > 0), -1.0, np.where(hit_y, 1.0, 0.0))
    n[..., 0] = np.where(hit_x, -np.sign(dx), 0.0)
    n[..., 2] = np.where(hit_z, -np.sign(dz), 0.0)
    albedo = np.zeros_like(p)
    ceiling = hit_y & (dy > 0)
    floor = hit_y & (dy <= 0)
    albedo[ceiling] = CEILING
    albedo[floor] = FLOOR
    # +x and -z walls warm, -x and +z neutral.
    warm = (hit_x & (dx > 0)) | (hit_z & (dz < 0))
    neutral = (hit_x & (dx <= 0)) | (hit_z & (dz >= 0))
    albedo[warm] = WALL_WARM
    albedo[neutral] = WALL_NEUTRAL
    height = p[..., 1] - FLOOR_Y               # metres above the floor
    # Low dark furniture band along the -x wall and the back (-z) wall, skirting everywhere.
    furniture = ((hit_x & (dx < 0)) | (hit_z & (dz < 0) & (p[..., 0] < 1.0))) & (height < 0.85)
    albedo[furniture] = FURNITURE
    skirting = (hit_x | hit_z) & (height < 0.08)
    albedo[skirting] = FURNITURE * 1.5
    # A door on the -z wall, right of centre.
    door = hit_z & (dz < 0) & (p[..., 0] > 1.2) & (p[..., 0] < 2.1) & (height < 2.05)
    albedo[door] = DOOR
    # Wooden floor boards: faint stripes along x.
    boards = 1.0 + 0.10 * np.sin(p[..., 2] * 2.0 * np.pi / 0.18) * np.sin(p[..., 0] * 0.7 + 1.3)
    albedo[floor] *= boards[floor][:, None]

    # Light on the surfaces: each fixture as a small area light with a cosine lobe, and a bounce term.
    irradiance = np.full(height.shape, BOUNCE)
    for pos, axis, power in FIXTURES:
        to = pos[None, None, :] - p
        dist2 = np.sum(to * to, axis=-1) + 0.3
        to = to / np.sqrt(dist2)[..., None]
        facing = 1.0 if axis is None else 0.2 + 0.8 * np.clip(-to @ np.array(axis), 0.0, 1.0)
        irradiance += power * np.clip(np.sum(n * to, axis=-1), 0.0, 1.0) * facing / dist2
    radiance = albedo * irradiance[..., None]
    radiance *= WALLS_LUMINANCE / mean_luminance(radiance)

    def put(mask, light):
        return radiance * (1.0 - mask[..., None]) + light[None, None, :] * mask[..., None]

    def pane(u, v, half):
        """A soft-edged window with a mullion down the middle (frosted: no outdoor scene to mirror)."""
        edge = (1.0 - smoothstep(half - 0.05, half, np.abs(u))) * (1.0 - smoothstep(half - 0.05, half, np.abs(v)))
        return edge * (0.2 + 0.8 * smoothstep(0.02, 0.05, np.abs(u)))

    r_lamp = np.hypot(p[..., 0] - LAMP_POS[0], p[..., 2] - LAMP_POS[2])
    radiance = put(ceiling * (1.0 - smoothstep(LAMP_RADIUS * 0.75, LAMP_RADIUS, r_lamp)), LAMP_RADIANCE)
    radiance = put((hit_z & (dz > 0)) * pane(p[..., 0] - WINDOW_POS[0], p[..., 1] - WINDOW_POS[1], WINDOW_HALF), WINDOW_RADIANCE)
    radiance = put((hit_z & (dz < 0)) * pane(p[..., 0] - BACK_POS[0], p[..., 1] - BACK_POS[1], BACK_HALF), BACK_RADIANCE)
    # The shade faces the eye: a soft-edged rectangle around its direction.
    reach = np.linalg.norm(SHADE_POS)
    towards = SHADE_POS / reach
    right = np.array([towards[2], 0.0, -towards[0]]) / np.hypot(towards[0], towards[2])
    along = np.maximum(d @ towards, 1e-3)
    u, v = (d @ right) / along * reach, dy / along * reach - SHADE_POS[1]
    shade = (along > 0.5) * (1.0 - smoothstep(SHADE_HALF[0] - 0.05, SHADE_HALF[0], np.abs(u))) * \
        (1.0 - smoothstep(SHADE_HALF[1] - 0.05, SHADE_HALF[1], np.abs(v)))
    radiance = put(shade, SHADE_RADIANCE)
    return radiance.astype(np.float32)


def mean_luminance(img):
    """Luminance averaged over the sphere (each lat-long row weighted by its solid angle)."""
    h, w, _ = img.shape
    weight = np.cos((0.5 - (np.arange(h) + 0.5) / h) * np.pi)[:, None]
    return float(((img @ LUMA) * weight).sum() / (weight.sum() * w))


def float_to_rgbe(img):
    m = np.max(img, axis=-1)
    out = np.zeros(img.shape[:2] + (4,), dtype=np.uint8)
    valid = m > 1e-32
    mant, expo = np.frexp(m[valid])
    scale = mant * 256.0 / m[valid]
    out[valid, 0:3] = np.clip(img[valid] * scale[:, None], 0, 255).astype(np.uint8)
    out[valid, 3] = (expo + 128).astype(np.uint8)
    return out


def rle_channel(data):
    """Radiance new-style run-length encoding of one channel of one scanline."""
    out = bytearray()
    i, n = 0, len(data)
    while i < n:
        run = 1
        while i + run < n and run < 127 and data[i + run] == data[i]:
            run += 1
        if run >= 4:
            out += bytes([128 + run, data[i]])
            i += run
            continue
        # literal block up to the next run of 4 or more
        j = i
        while j < n and j - i < 128:
            if j + 3 < n and data[j] == data[j + 1] == data[j + 2] == data[j + 3]:
                break
            j += 1
        out += bytes([j - i]) + bytes(data[i:j])
        i = j
    return bytes(out)


def write_hdr(path, img):
    h, w, _ = img.shape
    rgbe = float_to_rgbe(img)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(b"#?RADIANCE\n# ROOMFIRE generated interior (tools/lighting/make_lighting_assets.py)\n")
        f.write(b"FORMAT=32-bit_rle_rgbe\n\n")
        f.write(f"-Y {h} +X {w}\n".encode())
        for y in range(h):
            f.write(bytes([2, 2, (w >> 8) & 0xFF, w & 0xFF]))
            row = rgbe[y]
            for c in range(4):
                f.write(rle_channel(row[:, c].tobytes()))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--preview", help="also write a tone-mapped PNG of the interior here")
    args = ap.parse_args()

    room = render_room()
    write_hdr(HDR_PATH, room)
    lum = room @ LUMA
    print(f"wrote {os.path.relpath(HDR_PATH, REPO)}: mean luminance {mean_luminance(room):.3f} over the sphere, "
          f"max {lum.max():.2f}")

    if args.preview:
        srgb = np.clip(room / (1.0 + room), 0, 1) ** (1 / 2.2)
        Image.fromarray((srgb * 255).astype(np.uint8), "RGB").save(args.preview)
        print(f"wrote {args.preview}")


if __name__ == "__main__":
    main()

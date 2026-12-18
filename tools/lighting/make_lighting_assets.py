#!/usr/bin/env python3
"""Generate ROOMFIRE's original lighting assets (no downloaded HDRIs, no third-party images).

1. Assets/Roomfire/Resources/Lighting/RoomfireInterior.hdr
   A neutral interior as an equirectangular (latitude-longitude) Radiance HDR, 1024 x 512, that
   ArRig assigns as RenderSettings.customReflectionTexture. Unity imports it as a cubemap (the
   rules are in Assets/Roomfire/Editor/ArtImportRules.cs). It is what weapon metal mirrors wherever
   AR Foundation has no environment probe of the real room yet: a 5 x 4 m room, 2.6 m high, seen
   from 1.4 m: a soft round ceiling light, a pale ceiling, warm and neutral walls, a low dark
   furniture band, a door, a soft window and a darker wooden floor. Nothing in it is saturated,
   so a reflection never tints the weapon blue or green. It is scaled to a mean luminance of 0.2,
   the camera frame of a normally lit room, and then its upper hemisphere is dimmed to 0.35
   (DECISIONS 71); the game scales it by the light level and tints it with part of the
   estimated light colour (ArLightEstimator, DECISIONS 67 and 71).
2. Assets/Roomfire/Art/Shared/RoomfireMicroDetail_Normal.png
   A 256 x 256 tileable micro-surface normal map (fine bead-blast grain with faint machining
   streaks) for the weapon shader's detail normal on the high quality tier.

Deterministic: the same script writes the same bytes. Needs numpy and Pillow.
usage: python3 tools/lighting/make_lighting_assets.py [--preview out.png]
"""
import argparse
import os

import numpy as np
from PIL import Image

REPO = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
HDR_PATH = os.path.join(REPO, "Assets/Roomfire/Resources/Lighting/RoomfireInterior.hdr")
DETAIL_PATH = os.path.join(REPO, "Assets/Roomfire/Art/Shared/RoomfireMicroDetail_Normal.png")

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

LAMP_POS = np.array([0.0, CEIL_Y, 0.6])   # ceiling fixture centre
LAMP_RADIUS = 0.32
LAMP_RADIANCE = np.array([9.0, 8.4, 7.4])  # warm white, HDR
LAMP_POWER = 2.3                            # irradiance scale for surfaces lit by the fixture
AMBIENT = 0.26                              # bounce light everywhere
WINDOW_RADIANCE = np.array([2.1, 2.15, 2.2])  # soft overcast daylight, very slightly cool

# The finished room is scaled so its luminance averaged over the sphere is this (it comes out of
# the lighting above at 0.292). A camera frame of a normally lit room (AR light level 1, mean sRGB
# luma 0.5) averages about 0.2 in linear light: 0.5 encoded is 0.214, and the board's room photo
# measures 0.122 at level 0.648, 0.19 per unit level. ArLightEstimator scales the cubemap by the
# level and tints it with the estimate's colour, so the fallback reflection has the room's level.
MEAN_LUMINANCE = 0.20
# After that scaling the upper hemisphere fades to this share of itself, from the horizon to 30
# degrees up (smoothstep), and the lower hemisphere stays as it is (DECISIONS 71). A camera frame
# shows the floor, furniture and walls, not the ceiling, so the frame-matched level holds for the
# lower half; the ceiling and its lamp are a guess, and at full strength they were what dark weapon
# tops seen at a grazing angle mirrored, outweighing their diffuse light. Sphere mean afterwards 0.113.
UPPER_SCALE = 0.35
UPPER_FADE_DEGREES = (0.0, 30.0)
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
    furniture = ((hit_x & (dx < 0)) | (hit_z & (dz < 0) & (p[..., 0] < 0.8))) & (height < 0.85)
    albedo[furniture] = FURNITURE
    skirting = (hit_x | hit_z) & (height < 0.08)
    albedo[skirting] = FURNITURE * 1.5
    # A door on the -z wall, right of centre.
    door = hit_z & (dz < 0) & (p[..., 0] > 1.0) & (p[..., 0] < 1.9) & (height < 2.05)
    albedo[door] = DOOR
    # Wooden floor boards: faint stripes along x.
    boards = 1.0 + 0.10 * np.sin(p[..., 2] * 2.0 * np.pi / 0.18) * np.sin(p[..., 0] * 0.7 + 1.3)
    albedo[floor] *= boards[floor][:, None]

    # Irradiance from the ceiling fixture (a small area light approximated as a point with
    # a cosine lobe pointing down) plus a uniform bounce term; ceiling gets less of the fixture.
    to_lamp = LAMP_POS[None, None, :] - p
    dist2 = np.sum(to_lamp * to_lamp, axis=-1) + 0.15
    to_lamp_n = to_lamp / np.sqrt(dist2)[..., None]
    cos_surface = np.clip(np.sum(n * to_lamp_n, axis=-1), 0.0, 1.0)
    cos_lamp = np.clip(-to_lamp_n[..., 1], 0.0, 1.0)
    direct = LAMP_POWER * cos_surface * (0.25 + 0.75 * cos_lamp) / dist2
    direct = np.where(ceiling, 0.0, direct)
    ceiling_glow = np.where(ceiling, 0.55 * np.exp(-np.sum((p - LAMP_POS) ** 2, axis=-1) / 1.2), 0.0)
    irradiance = AMBIENT + direct + ceiling_glow
    radiance = albedo * irradiance[..., None]

    # The fixture itself: a soft-edged disc on the ceiling.
    r_lamp = np.sqrt((p[..., 0] - LAMP_POS[0]) ** 2 + (p[..., 2] - LAMP_POS[2]) ** 2)
    lamp = ceiling * (1.0 - smoothstep(LAMP_RADIUS * 0.75, LAMP_RADIUS, r_lamp))
    radiance = radiance * (1.0 - lamp[..., None]) + LAMP_RADIANCE[None, None, :] * lamp[..., None]

    # A soft window on the +x wall (frosted, so no outdoor scene to mirror).
    wx = hit_x & (dx > 0)
    win = wx * (1.0 - smoothstep(0.55, 0.65, np.abs(p[..., 2] + 0.2))) * \
        (1.0 - smoothstep(0.45, 0.55, np.abs(height - 1.55)))
    radiance = radiance * (1.0 - win[..., None]) + WINDOW_RADIANCE[None, None, :] * win[..., None]
    # Window light pooled on the floor near that wall.
    pool = floor * 0.45 * np.exp(-((p[..., 0] - 1.6) ** 2 / 0.5 + (p[..., 2] + 0.2) ** 2 / 0.6))
    radiance += FLOOR[None, None, :] * pool[..., None] * 3.0
    return radiance.astype(np.float32)


def mean_luminance(img):
    """Luminance averaged over the sphere (each lat-long row weighted by its solid angle)."""
    h, w, _ = img.shape
    weight = np.cos((0.5 - (np.arange(h) + 0.5) / h) * np.pi)[:, None]
    return float(((img @ LUMA) * weight).sum() / (weight.sum() * w))


def normalise(img):
    """Scale the room to MEAN_LUMINANCE: the reflection then has the brightness of the camera frame
    of a normally lit room at light level 1 (DECISIONS 67)."""
    return (img * (MEAN_LUMINANCE / mean_luminance(img))).astype(np.float32)


def dim_upper(img):
    """Fade the upper hemisphere to UPPER_SCALE (rows are latitudes, top row up)."""
    h = img.shape[0]
    lat = (0.5 - (np.arange(h) + 0.5) / h) * 180.0
    f = 1.0 + (UPPER_SCALE - 1.0) * smoothstep(UPPER_FADE_DEGREES[0], UPPER_FADE_DEGREES[1], lat)
    return (img * f[:, None, None]).astype(np.float32)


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


def tileable_noise(n, rng, falloff):
    """Periodic noise: white noise filtered in the frequency domain (tiles by construction)."""
    white = rng.standard_normal((n, n))
    fx = np.fft.fftfreq(n)[None, :]
    fy = np.fft.fftfreq(n)[:, None]
    f = np.sqrt(fx * fx + fy * fy) + 1e-6
    spectrum = np.fft.fft2(white) * falloff(f, fx, fy)
    out = np.real(np.fft.ifft2(spectrum))
    return (out - out.mean()) / (out.std() + 1e-9)


def detail_normal(n=256):
    rng = np.random.default_rng(7)
    grain = tileable_noise(n, rng, lambda f, fx, fy: np.exp(-(f / 0.22) ** 2))          # bead-blast pits
    streak = tileable_noise(n, rng, lambda f, fx, fy: np.exp(-(np.abs(fy) / 0.004) ** 2) *
                            np.exp(-(np.abs(fx) / 0.12) ** 2))                          # machining lines along v
    height = 0.75 * grain + 0.35 * streak
    strength = 1.6 / n * 24.0
    gx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * 0.5 * strength
    gy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * 0.5 * strength
    nrm = np.stack([-gx, gy, np.ones_like(gx)], axis=-1)   # +y up in tangent space (OpenGL/Unity)
    nrm /= np.linalg.norm(nrm, axis=-1, keepdims=True)
    rgb = np.clip(np.round((nrm * 0.5 + 0.5) * 255.0), 0, 255).astype(np.uint8)
    return rgb


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--preview", help="also write a tone-mapped PNG of the interior here")
    args = ap.parse_args()

    room = dim_upper(normalise(render_room()))
    write_hdr(HDR_PATH, room)
    lum = room @ LUMA
    print(f"wrote {os.path.relpath(HDR_PATH, REPO)}: mean luminance {mean_luminance(room):.3f} over the sphere, "
          f"max {lum.max():.2f}")

    os.makedirs(os.path.dirname(DETAIL_PATH), exist_ok=True)
    Image.fromarray(detail_normal(), "RGB").save(DETAIL_PATH, optimize=True)
    print(f"wrote {os.path.relpath(DETAIL_PATH, REPO)}")

    if args.preview:
        srgb = np.clip(room / (1.0 + room), 0, 1) ** (1 / 2.2)
        Image.fromarray((srgb * 255).astype(np.uint8), "RGB").save(args.preview)
        print(f"wrote {args.preview}")


if __name__ == "__main__":
    main()

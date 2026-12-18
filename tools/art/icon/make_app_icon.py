"""
ROOMFIRE app icons from the shipped logo master (DECISIONS 30, 49).

    python3 tools/art/icon/make_app_icon.py [--preview out.jpg]

Reads Assets/Roomfire/Resources/Branding/RoomfireLogo.bytes (the 1632 x 1232 RGBA lockup the game
itself rasterises in LogoRasterizer), takes the reticle emblem only (the wordmark cannot be read at
launcher size) and writes Assets/Roomfire/Art/AppIcon/:

  AppIcon_iOS.png                 1024 x 1024, opaque, square corners (iOS applies its own mask)
  AppIcon_Android_Background.png   432 x 432 flat background layer (108 dp at xxxhdpi)
  AppIcon_Android_Foreground.png   432 x 432 emblem on transparent, inside the 66 dp safe zone
  AppIcon_Android_Legacy.png       512 x 512 opaque square (pre-adaptive launchers)
  AppIcon_Android_Round.png        512 x 512 circle on transparent (round legacy slot)

The emblem is resampled once from the master in premultiplied alpha (Lanczos), centred on the
bracket square, and composited over one flat charcoal fill: no gradient, no added glow, no text.
Same inputs give byte-identical PNGs. --preview renders the masked icons at launcher sizes on light
and dark wallpapers for review (not shipped).
"""
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
MASTER = os.path.join(REPO, "Assets/Roomfire/Resources/Branding/RoomfireLogo.bytes")
OUT = os.path.join(REPO, "Assets/Roomfire/Art/AppIcon")

# Emblem geometry in master pixels, measured from the alpha of RoomfireLogo.bytes: the four corner
# brackets span x 462..1118, y 88..743; the thin outer ticks reach x 391..1189, y 16..815.
CENTRE = (790.0, 415.5)
BRACKET = 656.0
# The wordmark starts at y 903; everything from here down is dropped so no letter edge enters the crop.
EMBLEM_BOTTOM = 860
# The same charcoal the owner chose the logo on (.review/logo-chosen.png), flat.
BACKGROUND = (14, 14, 16)

# Bracket square as a share of the canvas. iOS: 64% keeps the bracket corners inside the rounded
# mask with a margin and the core large enough to stay a sharp orange point at 60 px.
IOS_BRACKET = 0.64
# Android: canvas 108 dp, safe zone a 66 dp circle. Bracket side 44 dp puts its corners at
# 31.1 dp from the centre and the tick ends (44 * 800 / 656 = 53.7 dp wide) at 26.8 dp: all inside 33 dp.
ANDROID_BRACKET = 44.0 / 108.0


def load_master():
    im = Image.open(MASTER).convert("RGBA")
    a = np.asarray(im, dtype=np.float64) / 255.0
    pre = a.copy()
    pre[EMBLEM_BOTTOM:] = 0.0
    pre[..., :3] *= pre[..., 3:4]
    return pre


def render_emblem(pre, size, bracket_frac):
    """Premultiplied RGBA float array (size x size) of the emblem, bracket square = bracket_frac * size."""
    scale = bracket_frac * size / BRACKET  # output px per master px
    half = size / 2.0 / scale
    pad = int(np.ceil(half)) + 4
    h, w = pre.shape[:2]
    big = np.zeros((h + 2 * pad, w + 2 * pad, 4))
    big[pad:pad + h, pad:pad + w] = pre
    box = (CENTRE[0] + pad - half, CENTRE[1] + pad - half, CENTRE[0] + pad + half, CENTRE[1] + pad + half)
    chans = []
    for c in range(4):
        ch = Image.fromarray(big[..., c].astype(np.float32), mode="F")
        chans.append(np.asarray(ch.resize((size, size), Image.LANCZOS, box=box), dtype=np.float64))
    out = np.clip(np.stack(chans, -1), 0.0, 1.0)
    out[..., :3] = np.minimum(out[..., :3], out[..., 3:4])  # Lanczos overshoot must stay premultiplied
    return out


def over_background(pre, colour):
    bg = np.array(colour, dtype=np.float64) / 255.0
    rgb = pre[..., :3] + bg * (1.0 - pre[..., 3:4])
    return Image.fromarray(np.round(rgb * 255.0).astype(np.uint8), "RGB")


def to_straight(pre):
    a = pre[..., 3:4]
    rgb = np.where(a > 0, pre[..., :3] / np.maximum(a, 1e-9), 0.0)
    out = np.concatenate([rgb, a], -1)
    return Image.fromarray(np.round(np.clip(out, 0, 1) * 255.0).astype(np.uint8), "RGBA")


def circle_mask(size, supersample=4):
    m = Image.new("L", (size * supersample,) * 2, 0)
    ImageDraw.Draw(m).ellipse((0, 0, size * supersample - 1, size * supersample - 1), fill=255)
    return m.resize((size, size), Image.LANCZOS)


def save(img, name):
    path = os.path.join(OUT, name)
    img.save(path, optimize=True)
    return path


def make():
    os.makedirs(OUT, exist_ok=True)
    pre = load_master()
    written = []

    written.append(save(over_background(render_emblem(pre, 1024, IOS_BRACKET), BACKGROUND), "AppIcon_iOS.png"))

    written.append(save(Image.new("RGB", (432, 432), BACKGROUND), "AppIcon_Android_Background.png"))
    written.append(save(to_straight(render_emblem(pre, 432, ANDROID_BRACKET)), "AppIcon_Android_Foreground.png"))

    legacy = over_background(render_emblem(pre, 512, IOS_BRACKET), BACKGROUND)
    written.append(save(legacy, "AppIcon_Android_Legacy.png"))
    rnd = legacy.convert("RGBA")
    rnd.putalpha(circle_mask(512))
    written.append(save(rnd, "AppIcon_Android_Round.png"))
    return written


# ---------------------------------------------------------------- preview (review only, not shipped)

def superellipse_mask(size, n=5.0, supersample=4):
    """iOS-like continuous-corner mask (superellipse |x|^n + |y|^n <= 1)."""
    s = size * supersample
    c = (np.arange(s) + 0.5) / s * 2.0 - 1.0
    x, y = np.meshgrid(c, c)
    m = ((np.abs(x) ** n + np.abs(y) ** n) <= 1.0).astype(np.uint8) * 255
    return Image.fromarray(m, "L").resize((size, size), Image.LANCZOS)


def rounded_mask(size, radius_frac, supersample=4):
    s = size * supersample
    m = Image.new("L", (s, s), 0)
    ImageDraw.Draw(m).rounded_rectangle((0, 0, s - 1, s - 1), radius=int(radius_frac * s), fill=255)
    return m.resize((size, size), Image.LANCZOS)


def preview(path):
    ios = Image.open(os.path.join(OUT, "AppIcon_iOS.png")).convert("RGBA")
    bg = Image.open(os.path.join(OUT, "AppIcon_Android_Background.png")).convert("RGBA")
    fg = Image.open(os.path.join(OUT, "AppIcon_Android_Foreground.png")).convert("RGBA")
    adaptive = bg.copy()
    adaptive.alpha_composite(fg)
    # Launchers show the central 72 of 108 dp.
    v0 = int(round(432 * 18 / 108))
    adaptive = adaptive.crop((v0, v0, 432 - v0, 432 - v0))
    # Safe-zone overlay check: 66 dp circle on the full 108 dp foreground.
    safe = Image.new("RGBA", (432, 432), (60, 60, 60, 255))
    safe.alpha_composite(fg)
    d = ImageDraw.Draw(safe)
    r = 432 * 33 / 108
    d.ellipse((216 - r, 216 - r, 216 + r, 216 + r), outline=(0, 200, 255, 255), width=2)
    vr = 432 * 36 / 108
    d.rectangle((216 - vr, 216 - vr, 216 + vr, 216 + vr), outline=(255, 255, 255, 255), width=1)

    def masked(src, size, mask):
        img = src.resize((size, size), Image.LANCZOS)
        img.putalpha(Image.fromarray(np.minimum(np.asarray(img.getchannel("A")), np.asarray(mask))))
        return img

    rows = [
        ("iOS", [masked(ios, s, superellipse_mask(s)) for s in (180, 120, 60)]),
        ("Android circle", [masked(adaptive, s, circle_mask(s)) for s in (192, 144, 96, 48)]),
        ("Android squircle", [masked(adaptive, s, superellipse_mask(s, 4.0)) for s in (192, 144, 96, 48)]),
        ("Android rounded sq.", [masked(adaptive, s, rounded_mask(s, 0.18)) for s in (192, 144, 96, 48)]),
    ]
    walls = [("light", (226, 222, 214)), ("dark", (12, 12, 14))]
    font = ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", 18)
    gap, row_h = 32, 232
    col_w = 760
    W = len(walls) * col_w + 432 + 3 * gap
    H = len(rows) * row_h + gap
    sheet = Image.new("RGB", (W, H), (128, 128, 128))
    for wi, (wname, wcol) in enumerate(walls):
        x0 = gap + wi * col_w
        panel = Image.new("RGBA", (col_w, H), wcol + (255,))
        pd = ImageDraw.Draw(panel)
        ink = (40, 40, 40) if wname == "light" else (210, 210, 210)
        for ri, (rname, icons) in enumerate(rows):
            y = gap + ri * row_h
            pd.text((16, y), f"{rname}, {wname} wallpaper", fill=ink, font=font)
            x = 16
            for ic in icons:
                panel.alpha_composite(ic, (x, y + 28 + (192 - ic.height) // 2))
                x += ic.width + 28
        sheet.paste(panel.convert("RGB"), (x0, 0))
    sheet.paste(safe.convert("RGB"), (gap + len(walls) * col_w + gap, gap))
    ImageDraw.Draw(sheet).text((gap + len(walls) * col_w + gap, gap + 440),
                               "foreground on 108 dp: cyan 66 dp safe zone,\nwhite 72 dp viewport", fill=(0, 0, 0), font=font)
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    sheet.save(path, quality=92)
    return path


if __name__ == "__main__":
    for p in make():
        print(os.path.relpath(p, REPO))
    if "--preview" in sys.argv:
        print(preview(sys.argv[sys.argv.index("--preview") + 1]))

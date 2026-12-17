"""
Millimetre grid over the measure sheets written by blender/weapon_from_mesh.py --stage measure.

    python3 tools/art/measure_grid.py <measure dir> <Name> [--crop view,y0,y1,z0,z1,scale ...]

Writes <Name>_<view>_grid.jpg for right, left and top. Grid lines every 10 mm, labelled every 50 mm,
in the measure frame: y from the butt, z from the lowest point (x from the bore plane in the top
view, the weapon's right downwards; older top sheets were rendered a half turn round and are read
that way, so the labels are right on both). --crop writes an enlarged cut-out of one view (millimetres) with a 5 mm grid, for reading
landmarks and region outlines.
"""
import json
import os
import sys

from PIL import Image, ImageDraw, ImageFont

folder, name = sys.argv[1], sys.argv[2]
side = json.load(open(os.path.join(folder, name + "_measure.json")))
ppm = side["px_per_mm"]
FONT = "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"


def load(view):
    v = dict(side["views"][view])
    if view == "top" and not v.get("top_v2"):
        # Sheets from before the fix were rendered a half turn round (muzzle on the left, the weapon's
        # right at the top) while the sidecar described them the other way: read them as they are.
        v["y0_px"], v["y_dir"] = v["size"][0] - v["y0_px"], -v["y_dir"]
        v["x0_px"], v["x_down"] = v["size"][1] - v["x0_px"], -v.get("x_down", 1)
    im = Image.open(os.path.join(folder, v["image"])).convert("RGBA")
    bg = Image.new("RGBA", im.size, (245, 245, 245, 255))
    return Image.alpha_composite(bg, im).convert("RGB"), v


def to_px(v, y_mm, other_mm):
    """Measure-frame millimetres -> pixel. other is z for side views, x (to the right) for the top view."""
    x = v["y0_px"] + v["y_dir"] * y_mm * ppm
    if "z0_px" in v:
        return x, v["z0_px"] - other_mm * ppm
    return x, v["x0_px"] + v.get("x_down", 1) * other_mm * ppm


def grid(im, v, step, label_every, scale=1.0, y_range=None, o_range=None):
    d = ImageDraw.Draw(im, "RGBA")
    f = ImageFont.truetype(FONT, int(15 * max(1.0, scale * 0.6)))
    W, H = im.size
    top = "z0_px" not in v
    y_lo, y_hi = y_range or (0, int(side["length_mm"]) + 20)
    o_lo, o_hi = o_range or ((-80, 80) if top else (0, int(side["height_mm"]) + 20))
    for y in range(int(y_lo // step * step), int(y_hi) + 1, step):
        x = (to_px(v, y, 0)[0] - grid.ox) * scale
        major = y % label_every == 0
        d.line((x, 0, x, H), fill=(200, 40, 40, 150 if major else 45), width=2 if major else 1)
        if major:
            d.text((x + 3, 3), str(y), font=f, fill=(170, 20, 20, 255))
    for o in range(int(o_lo // step * step), int(o_hi) + 1, step):
        yy = (to_px(v, 0, o)[1] - grid.oy) * scale
        major = o % label_every == 0
        d.line((0, yy, W, yy), fill=(30, 70, 200, 150 if major else 45), width=2 if major else 1)
        if major:
            d.text((3, yy + 2), str(o), font=f, fill=(20, 50, 170, 255))
    return im


grid.ox = grid.oy = 0.0
for view in ("right", "left", "top"):
    im, v = load(view)
    grid.ox = grid.oy = 0.0
    grid(im, v, 10, 50).save(os.path.join(folder, "%s_%s_grid.jpg" % (name, view)), quality=90)

for i, a in enumerate(sys.argv):
    if a != "--crop":
        continue
    view, y0, y1, o0, o1, scale = sys.argv[i + 1].split(",")
    y0, y1, o0, o1, scale = float(y0), float(y1), float(o0), float(o1), float(scale)
    im, v = load(view)
    xa, ya = to_px(v, y0, o1 if "z0_px" in v else o0)
    xb, yb = to_px(v, y1, o0 if "z0_px" in v else o1)
    box = (int(min(xa, xb)), int(min(ya, yb)), int(max(xa, xb)), int(max(ya, yb)))
    cut = im.crop(box)
    cut = cut.resize((int(cut.width * scale), int(cut.height * scale)), Image.LANCZOS)
    grid.ox, grid.oy = box[0], box[1]
    grid(cut, v, 5, 10, scale, (y0, y1), (o0, o1))
    out = os.path.join(folder, "%s_%s_crop_%d_%d.jpg" % (name, view, int(y0), int(y1)))
    cut.save(out, quality=92)
    print("crop", out, cut.size)
print("grids written to", folder)

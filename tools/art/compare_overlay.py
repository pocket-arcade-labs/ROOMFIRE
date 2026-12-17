"""
1:1 overlay of an orthographic model render on a reference photo.

    python3 tools/art/compare_overlay.py <model_ortho.png> <sidecar.json> <side> <photo> \
        <muzzle_x> <muzzle_y> <butt_x> <butt_y> <out.jpg>

The photo is warped by a similarity transform (scale, rotation, translation) so its muzzle tip and
butt rear land exactly on the model's, then three panels are written side by side:
  1. 50 % blend, 2. model silhouette outline (red) over the photo, 3. silhouette difference
  (red = model only, cyan = photo only; only meaningful for photos on a plain background).
Butt and muzzle points are on the bore line. Stock position differs between photos (6-position
stock), so judge the receiver, magazine, grip and handguard, not the stock length.
"""
import json
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageOps


def similarity(src_a, src_b, dst_a, dst_b):
    sa, sb, da, db = (complex(*p) for p in (src_a, src_b, dst_a, dst_b))
    k = (db - da) / (sb - sa)          # rotation + scale as a complex number
    t = da - k * sa
    return k, t


def main():
    model_png, sidecar, side, photo = sys.argv[1:5]
    mx, my, bx, by = map(float, sys.argv[5:9])
    out = sys.argv[9]
    # Optional: --ignore x0,y0,x1,y1 (photo pixels, repeatable) for parts the model leaves out on purpose.
    ignore = [tuple(map(float, sys.argv[i + 1].split(","))) for i, a in enumerate(sys.argv) if a == "--ignore"]
    info = json.load(open(sidecar))[side]
    model = Image.open(model_png).convert("RGBA")
    ref = Image.open(photo).convert("RGB")

    # Map model pixels -> photo pixels; PIL's affine transform wants output->input.
    k, t = similarity(info["muzzle"], info["butt"], (mx, my), (bx, by))
    a, b = k.real, -k.imag
    c, d = k.imag, k.real
    warped = ref.transform(model.size, Image.AFFINE, (a, b, t.real, c, d, t.imag), resample=Image.BICUBIC,
                           fillcolor=(255, 255, 255))

    alpha = model.split()[3]
    blend = Image.blend(warped, Image.alpha_composite(Image.new("RGBA", model.size, (255, 255, 255, 255)), model).convert("RGB"), 0.5)

    edge = alpha.point(lambda v: 255 if v > 128 else 0).filter(ImageFilter.FIND_EDGES).filter(ImageFilter.MaxFilter(3))
    outline = warped.copy()
    outline.paste((230, 30, 30), mask=edge)

    gray = np.asarray(ImageOps.grayscale(warped), dtype=np.float32)
    photo_mask = gray < 200                         # weapon darker than a plain light background
    model_mask = np.asarray(alpha) > 128
    diff = np.full(model_mask.shape + (3,), 255, np.uint8)
    diff[model_mask & photo_mask] = (60, 60, 60)
    diff[model_mask & ~photo_mask] = (230, 30, 30)
    diff[~model_mask & photo_mask] = (0, 190, 210)
    keep = np.ones_like(model_mask)
    if ignore:
        hh, ww = model_mask.shape
        gy, gx = np.mgrid[0:hh, 0:ww]
        # model pixel -> photo pixel with the same similarity transform
        px = a * gx + b * gy + t.real
        py = c * gx + d * gy + t.imag
        for x0, y0, x1, y1 in ignore:
            keep &= ~((px >= x0) & (px <= x1) & (py >= y0) & (py <= y1))
        diff[~keep] = (235, 235, 235)
    iou = (model_mask & photo_mask & keep).sum() / max(1, ((model_mask | photo_mask) & keep).sum())

    w, h = model.size
    sheet = Image.new("RGB", (w, h * 3), "white")
    sheet.paste(blend, (0, 0))
    sheet.paste(outline, (0, h))
    sheet.paste(Image.fromarray(diff), (0, 2 * h))
    ImageDraw.Draw(sheet).text((20, 2 * h + 20), "silhouette IoU %.3f  (red: model only, cyan: photo only)" % iou, fill=(0, 0, 0))
    sheet.save(out, quality=90)
    # Side-by-side pair at the same scale: photo above, model below.
    model_white = Image.alpha_composite(Image.new("RGBA", model.size, (255, 255, 255, 255)), model).convert("RGB")
    pair = Image.new("RGB", (w, h * 2), "white")
    pair.paste(warped, (0, 0))
    pair.paste(model_white, (0, h))
    pair.save(out.rsplit(".", 1)[0] + "_pair.jpg", quality=92)
    print("IoU %.3f -> %s" % (iou, out))


if __name__ == "__main__":
    main()

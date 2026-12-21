"""
CorvinAR7 v2: the lows' silhouettes against the reference pack's masks (side, top, front; 0.25 mm per
pixel), the per-label coverage of the side mask's part labels, and a diff image per view.

    python3 tools/art/blender/v2/corvin/silhouette.py <work> [--out <dir>]

Reads <work>/lows.npz (build.py lows: each part's triangles, pack frame mm). Writes
<out>/silhouette.json and <out>/sil_{side,top,front}.png (white both, red mask only, cyan build only).
"""
import json
import os
import sys

import numpy as np
from PIL import Image, ImageDraw

REPO = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..", "..", ".."))
REF = os.path.join(REPO, "docs", "art", "reference", "CorvinAR7")
LABELS = {1: "receiver_set", 2: "grip", 3: "trigger_guard", 4: "magazine", 5: "castle_nut", 6: "barrel", 7: "flash_hider", 8: "stock",
          9: "buffer_tube", 10: "handguard", 11: "barrel_nut", 12: "rear_sight", 13: "front_sight"}

# view: image size, (col, row) from a pack point (x, y, z) in mm
VIEWS = {
    "side": ((3520, 1120), lambda p: ((p[:, 1] + 340.0) / 0.25 - 0.5, (80.0 - p[:, 2]) / 0.25 - 0.5), "silhouette_side.png"),
    "top": ((3520, 360), lambda p: ((p[:, 1] + 340.0) / 0.25 - 0.5, (p[:, 0] + 45.0) / 0.25 - 0.5), "silhouette_top.png"),
    "front": ((360, 1120), lambda p: ((45.0 - p[:, 0]) / 0.25 - 0.5, (80.0 - p[:, 2]) / 0.25 - 0.5), "silhouette_front.png"),
}


def raster(tris, size, proj, ss=1):
    img = Image.new("L", (size[0] * ss, size[1] * ss), 0)
    d = ImageDraw.Draw(img)
    for t in tris:
        c, r = proj(t)
        d.polygon([((c[i] + 0.5) * ss - 0.5, (r[i] + 0.5) * ss - 0.5) for i in range(3)], fill=255)
    if ss > 1:
        img = img.resize(size, Image.BOX)
    return np.array(img) > 127


def main():
    work = sys.argv[1]
    out = sys.argv[sys.argv.index("--out") + 1] if "--out" in sys.argv else work
    os.makedirs(out, exist_ok=True)
    data = np.load(os.path.join(work, "lows.npz"))
    tris = np.concatenate([data[k] for k in data.files])
    res = {}
    for view, (size, proj, fn) in VIEWS.items():
        mine = raster(tris, size, proj)
        ref = np.array(Image.open(os.path.join(REF, fn)).convert("L")) > 127
        inter, union = (mine & ref).sum(), (mine | ref).sum()
        res[view] = {"iou": round(float(inter / union), 4), "mask_only_mm2": round(float((ref & ~mine).sum()) * 0.0625, 1),
                     "build_only_mm2": round(float((mine & ~ref).sum()) * 0.0625, 1)}
        rgb = np.zeros(ref.shape + (3,), np.uint8)
        rgb[mine & ref] = (235, 235, 235)
        rgb[ref & ~mine] = (230, 40, 40)
        rgb[mine & ~ref] = (0, 200, 230)
        Image.fromarray(rgb).save(os.path.join(out, "sil_%s.png" % view))
        if view == "side":
            lab = np.array(Image.open(os.path.join(REF, "silhouette_side_parts.png")))
            per = {}
            for k, n in LABELS.items():
                m = lab == k
                if m.sum():
                    per[n] = round(float((m & mine).sum() / m.sum()), 4)
            res[view]["label_coverage"] = per
            # build-only area attributed to the nearest label region (where the extra lies)
    json.dump(res, open(os.path.join(out, "silhouette.json"), "w"), indent=1)
    print(json.dumps(res, indent=1))


if __name__ == "__main__":
    main()

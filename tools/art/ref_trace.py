"""
Traces part silhouettes from the primary reference photograph into millimetre outlines that the
Blender build extrudes, so the model's side view is the real weapon's side view, not an estimate.

    python3 tools/art/ref_trace.py [out.json] [debug.png]

Reference: docs/art/reference/m4a1_right_peo_soldier.jpg (M4A1, right side, public domain,
U.S. Army PEO Soldier; see docs/art/reference/CREDITS.md).
Scale: 12.64 px per 10.0 mm rail slot pitch (MIL-STD-1913), so 1.264 px/mm; cross-checked against
the overall length (775 mm = stock position 2 of 4: 756 mm closed + 27 mm) and the 66 mm sight height.
Frame: y forward from the trigger blade, z up from the bore centreline, millimetres.
"""
import json
import sys

import cv2
import numpy as np

PHOTO = "docs/art/reference/m4a1_right_peo_soldier.jpg"
S = 1.264            # px per mm
BORE_PX = 133.0      # bore centreline row (barrel ahead of the front sight base: rows 122..144)
TRIGGER_PX = 370.0   # trigger blade column (rear third of the guard opening, 350..410)

# Part regions in photo pixels: (x0, x1, y0, y1) boxes plus extra masks below.
PARTS = {
    "stock":     dict(box=(0, 240, 95, 382)),
    "upper":     dict(box=(262, 516, 105, 152)),
    "magwell":   dict(box=(410, 516, 152, 229)),
    "lower":     dict(box=(246, 516, 152, 242)),
    "grip":      dict(box=(200, 352, 202, 382)),
    "magazine":  dict(box=(405, 520, 229, 382)),
    "handguard": dict(box=(541, 743, 96, 180)),
    "fsb":       dict(box=(743, 812, 40, 184)),
}


def to_mm(px, py):
    return [round((px - TRIGGER_PX) / S, 2), round((BORE_PX - py) / S, 2)]


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else "tools/art/blender/m4_trace.json"
    dbg = sys.argv[2] if len(sys.argv) > 2 else None
    img = cv2.imread(PHOTO)
    g = cv2.cvtColor(img, cv2.COLOR_BGR2GRAY)
    mask = (g < 235).astype(np.uint8)
    mask = cv2.morphologyEx(mask, cv2.MORPH_OPEN, np.ones((2, 2), np.uint8))
    # The silhouette includes a ~1 px anti-aliasing halo; erode by half a pixel equivalent.
    h, w = mask.shape
    yy, xx = np.mgrid[0:h, 0:w]
    taken = np.zeros_like(mask, bool)
    # Grip and magazine are claimed first so the lower keeps only the receiver and guard.
    order = ["grip", "magazine", "stock", "upper", "handguard", "fsb", "magwell", "lower"]
    result = {"scale_px_per_mm": S, "bore_px": BORE_PX, "trigger_px": TRIGGER_PX, "photo": PHOTO, "parts": {}}
    vis = img.copy()
    colors = [(0, 0, 255), (0, 160, 0), (255, 0, 0), (0, 160, 255), (200, 0, 200), (0, 200, 200), (90, 90, 90)]
    for i, name in enumerate(order):
        x0, x1, y0, y1 = PARTS[name]["box"]
        region = (xx >= x0) & (xx < x1) & (yy >= y0) & (yy < y1)
        if name == "grip":
            region &= ~((xx > 330) & (yy < 232))         # keep the trigger guard with the lower
        if name == "lower":
            region &= ~((xx > 405) & (yy > 229))
        part = (mask.astype(bool) & region & ~taken).astype(np.uint8)
        taken |= part.astype(bool)
        cs, hier = cv2.findContours(part, cv2.RETR_CCOMP, cv2.CHAIN_APPROX_NONE)
        if not cs:
            continue
        outer_i = max((k for k in range(len(cs)) if hier[0][k][3] < 0), key=lambda k: cv2.contourArea(cs[k]))
        outer = cv2.approxPolyDP(cs[outer_i], 0.7, True)[:, 0, :]
        holes = []
        for k in range(len(cs)):
            if hier[0][k][3] == outer_i and cv2.contourArea(cs[k]) > 120:
                holes.append([to_mm(*p) for p in cv2.approxPolyDP(cs[k], 0.7, True)[:, 0, :]])
        result["parts"][name] = {"outline": [to_mm(*p) for p in outer], "holes": holes}
        cv2.drawContours(vis, [outer.reshape(-1, 1, 2)], -1, colors[i % len(colors)], 1)
        print("%-10s %4d pts, %d holes" % (name, len(outer), len(holes)))
    # Landmarks for detail placement (photo pixel -> mm).
    lm = {
        "muzzle_tip": (1005, BORE_PX), "butt_rear": (26, BORE_PX), "upper_rear": (262, BORE_PX),
        "upper_front": (515, BORE_PX), "parting_line": (400, 152), "rail_base": (400, 98), "rail_top": (400, 93),
        "port_rear_top": (400, 113), "port_front_bottom": (497, 141), "mag_release": (406, 176),
        "fh_rear": (945, BORE_PX), "fsb_post_tip": (787, 51), "ras_front": (742, BORE_PX), "ras_rear": (541, BORE_PX),
        "takedown_pin": (293, 175), "pivot_pin": (497, 160), "selector_hole": (388, 170), "hammer_pin": (362, 181),
        "trigger_pin": (395, 189), "castle_nut_front": (262, BORE_PX), "castle_nut_rear": (240, BORE_PX),
        "magwell_bottom_rear": (412, 229), "magwell_bottom_front": (505, 222),
    }
    result["landmarks"] = {k: to_mm(*v) for k, v in lm.items()}
    with open(out, "w") as f:
        json.dump(result, f, indent=1)
    if dbg:
        cv2.imwrite(dbg, cv2.resize(vis, None, fx=2, fy=2, interpolation=cv2.INTER_NEAREST))
    print("->", out)


if __name__ == "__main__":
    main()

#!/usr/bin/env python3
"""Regression check for the UI v2 review renders: compares a new render set with the last accepted
one, file by file, and says what moved.

The overflow gate in render_pages.js only sees broken layouts; a change can also move a layout that
was right (round 2: a rule written for LARGEST wrapped the mode sheet's steppers at DEFAULT). Keep the
last accepted set (a folder of uxml_preview.py PNGs, outside the repo), render again after a change,
and diff:

  python3 tools/ui/diff_renders.py --base ACCEPTED_DIR --new NEW_DIR [--out DIFF_DIR]
                                   [--only _2340x1080.png,_1334x750.png] [--fail-over 0.002]

For each PNG in both folders it prints the share of pixels that changed (any channel by more than
--threshold) and the box around them, and with --out writes the new render with the changes tinted
red next to the old one. Files only in one folder are listed. Exit 1 when any file changed more than
--fail-over (default 0: any change), so an unexpected default-size change cannot slip by; accept the
new set by copying it over the old one.
"""
import argparse
import os
import sys

from PIL import Image, ImageChops


def compare(a_path, b_path, threshold):
    a = Image.open(a_path).convert("RGB")
    b = Image.open(b_path).convert("RGB")
    if a.size != b.size:
        return 1.0, (0, 0) + b.size, a, b, None
    diff = ImageChops.difference(a, b).convert("L").point(lambda v: 255 if v > threshold else 0)
    box = diff.getbbox()
    if box is None:
        return 0.0, None, a, b, diff
    changed = diff.histogram()[255] / float(a.size[0] * a.size[1])
    return changed, box, a, b, diff


def write_diff(out_dir, name, a, b, mask):
    tint = Image.new("RGB", b.size, (255, 40, 40))
    shown = Image.composite(tint, b, mask) if mask is not None else b
    sheet = Image.new("RGB", (a.size[0] + b.size[0] + 16, max(a.size[1], b.size[1])), (64, 64, 64))
    sheet.paste(a, (0, 0))
    sheet.paste(shown, (a.size[0] + 16, 0))
    sheet.save(os.path.join(out_dir, name))


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--base", required=True, help="the last accepted render folder")
    ap.add_argument("--new", required=True, help="the render folder to check")
    ap.add_argument("--out", help="write old | new-with-changes-in-red sheets here")
    ap.add_argument("--only", default="", help="comma list of file name endings to compare (e.g. _2340x1080.png)")
    ap.add_argument("--threshold", type=int, default=24, help="per-pixel difference that counts as a change (0-255)")
    ap.add_argument("--fail-over", type=float, default=0.0, help="share of changed pixels allowed per file")
    a = ap.parse_args()

    ends = tuple(e for e in a.only.split(",") if e)
    pick = lambda names: {n for n in names if n.endswith(".png") and (not ends or n.endswith(ends))}
    base, new = pick(os.listdir(a.base)), pick(os.listdir(a.new))
    if a.out:
        os.makedirs(a.out, exist_ok=True)
    failed = 0
    for name in sorted(base & new):
        share, box, old, cur, mask = compare(os.path.join(a.base, name), os.path.join(a.new, name), a.threshold)
        if box is None:
            continue
        flag = "CHANGED" if share > a.fail_over else "changed"
        failed += share > a.fail_over
        print(f"{flag:8} {name}  {share * 100:.2f}% of pixels, box {box}")
        if a.out:
            write_diff(a.out, name, old, cur, mask)
    for name in sorted(base - new):
        print(f"missing  {name}")
    for name in sorted(new - base):
        print(f"new      {name}")
    print(f"{len(base & new)} compared, {failed} over {a.fail_over * 100:g}%")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())

#!/usr/bin/env python3
"""Filmstrips of the UI v2 transitions, rendered from the real Gallery.uxml + USS.

uxml_preview.py turns the gallery into HTML (Motion.uss transitions included, UI Toolkit easing
keywords mapped to their cubic-bezier fits); filmstrip.js then does what RfMotion does on a page
(the away state lands at once, then .rf-m--off drops and the transition runs), pauses every transition and
seeks it to each time, so every frame is exact. This script lays the frames out as one strip per
scenario with the time under each frame.

Scenarios: push, pop and their -rtl mirrors (the lobby body leaves while the armoury body arrives in
its place; any frame with both above .15 opacity fails, exit 4), dialog, dialog-out and pause (the
overlay over the composed lobby in RfShell's layer order: the layer's scrim colour fades, only the card
moves), sheet (the stage sheet), toast, snap (your seat's brackets, with the cue's contact frame
marked), join and leave (a seat), veil (Room to Solid over --backdrop), chrome (the primary's label
fade-through), status and status-sync (a seat's status slot: NEEDS SYNC to the meter, the meter to
SYNCED), merge (a toast merge). Each also renders under REDUCE MOTION (opacity only, 120 ms) with --reduce. RfMotion starts
an exit and an entrance on the same tick, so every transition starts at t = 0 here too; --fps 30 or 60
samples the frames a phone at that rate would show (the spec's floor is 30, DECISIONS 101).

  python3 tools/ui/filmstrip.py [--out DIR] [--size 2340x1080] [--times 0,40,80,120,160,240 | --fps 30]
                                [--scenarios push,pop,...] [--reduce] [--backdrop room.jpg]

The ground truth is still the device: RfGalleryHost's motion page runs the same moves through
RfShell, and its eyebrow toggles REDUCE MOTION.
"""
import argparse
import json
import os
import shutil
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import uxml_preview as up  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
PAGE_OF = {"push": "lobby", "pop": "lobby", "push-rtl": "lobby", "pop-rtl": "lobby", "snap": "lobby", "join": "lobby",
           "dialog": "lobby-dialog", "dialog-out": "lobby-dialog", "pause": "lobby-sheet", "toast": "tags",
           "sheet": "motion", "veil": "lobby-screen", "chrome": "lobby-screen", "status": "lobby", "status-sync": "lobby",
           "merge": "tags", "leave": "lobby"}
# The frame where a move's cue lands (UiCues.ContactMs from the move's start), marked under the strip.
CUE_AT = {"snap": 60, "toast": 0, "dialog": 0, "pause": 0}
LABEL_FONT = os.path.join(up.REPO, "Assets", "Roomfire", "Fonts", "Saira", "SairaSemiCondensed-Bold.ttf")


def compose(frames, times, title, out, frame_w=760, cue=None):
    from PIL import Image, ImageDraw, ImageFont
    ims = [Image.open(f).convert("RGB") for f in frames]
    scale = frame_w / ims[0].width
    fh = max(1, round(ims[0].height * scale))
    cols = 3 if ims[0].width > 1.6 * ims[0].height else len(ims)
    rows = (len(ims) + cols - 1) // cols
    cap, head, gap = 44, 64, 16
    sheet = Image.new("RGB", (cols * frame_w + (cols + 1) * gap, head + rows * (fh + cap + gap) + gap), (12, 12, 13))
    draw = ImageDraw.Draw(sheet)
    try:
        font = ImageFont.truetype(LABEL_FONT, 30)
        small = ImageFont.truetype(LABEL_FONT, 26)
    except OSError:
        font = small = ImageFont.load_default()
    draw.text((gap, 16), title, fill=(242, 241, 236), font=font)
    for k, (im, t) in enumerate(zip(ims, times)):
        x = gap + (k % cols) * (frame_w + gap)
        y = head + (k // cols) * (fh + cap + gap)
        sheet.paste(im.resize((frame_w, fh)), (x, y))
        draw.text((x, y + fh + 8), f"{t} ms", fill=(170, 170, 165), font=small)
        if cue is not None and t >= cue and (k == 0 or times[k - 1] < cue):
            draw.text((x + 140, y + fh + 8), f"CUE ({cue} ms)", fill=(240, 90, 40), font=small)
    sheet.save(out)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--uxml", default=up.DEFAULT_UXML)
    ap.add_argument("--out", default=os.path.join(up.REPO, "Temp", "filmstrip"))
    ap.add_argument("--size", default="2340x1080")
    ap.add_argument("--times", default="0,40,80,120,160,240")
    ap.add_argument("--scenarios", default="push,pop,dialog,sheet,toast,snap,join")
    ap.add_argument("--reduce", action="store_true", help="also render every scenario under REDUCE MOTION")
    ap.add_argument("--fps", type=int, default=0, help="sample every frame of a phone at this rate, to 280 ms")
    ap.add_argument("--backdrop", help="a room photo behind the dialog and veil scenarios (local only, never committed)")
    a = ap.parse_args()

    times = [int(t) for t in a.times.split(",")]
    if a.fps > 0:
        times = [round(k * 1000 / a.fps) for k in range(0, int(280 * a.fps / 1000) + 2)]
    scenarios = [s for s in a.scenarios.split(",") if s]
    for s in scenarios:
        if s not in PAGE_OF:
            raise SystemExit(f"filmstrip: unknown scenario {s}; known: {', '.join(PAGE_OF)}")
    variants = ["default"] + (["reduce"] if a.reduce else [])
    w, h = (int(v) for v in a.size.split("x"))
    pw, ph, scale = up.panel_size(w, h)
    nodes, sheets = up.load_uxml(a.uxml)
    css = "\n".join(up.uss_to_css(s) for s in sheets)
    pages = {(p.name or "").replace("page-", ""): p for p in up.find_pages(nodes)}
    frames_dir = os.path.join(a.out, "frames")
    os.makedirs(frames_dir, exist_ok=True)
    jobs = []
    for variant in variants:
        for s in scenarios:
            want = pages[PAGE_OF[s]]
            for p in pages.values():
                p.cls("rf-gal-page--hidden", p is not want)
            page_variant = "rtl" if s.endswith("-rtl") else variant
            doc = up.page_html(nodes, css, pw, ph, up.hairline_class(scale), page_variant)
            suffix = "" if variant == "default" else "_" + variant
            hp = os.path.join(frames_dir, f"{s}{suffix}.html")
            with open(hp, "w", encoding="utf-8") as fh:
                fh.write(doc)
            jobs.append({"html": hp, "width": pw, "height": ph, "scale": scale, "scenario": s.replace("-rtl", ""), "name": s, "variant": variant,
                         "times": times, "prefix": os.path.join(frames_dir, f"{s}{suffix}"),
                         "backdrop": os.path.abspath(a.backdrop) if a.backdrop else None})
    node = shutil.which("node")
    if not node:
        raise SystemExit("filmstrip: node is required (with the playwright module)")
    job_file = os.path.join(frames_dir, "jobs.json")
    with open(job_file, "w") as fh:
        json.dump(jobs, fh)
    r = subprocess.run([node, os.path.join(HERE, "filmstrip.js"), job_file], capture_output=True, text=True)
    sys.stdout.write(r.stdout)
    if r.returncode != 0:
        sys.stderr.write(r.stderr)
        return r.returncode
    for j in jobs:
        name = os.path.basename(j["prefix"])
        title = (f"{j['name'].upper()}" + (" · REDUCE MOTION" if j["variant"] == "reduce" else "") + f" · {a.size}"
                 + (f" · {a.fps} fps frames" if a.fps else ""))
        out = os.path.join(a.out, name + (f"_{a.fps}fps" if a.fps else "") + ".png")
        compose([f"{j['prefix']}_{t}.png" for t in times], times, title, out, cue=CUE_AT.get(j["name"]))
        print("wrote", out)
    return 0


if __name__ == "__main__":
    sys.exit(main())

"""
The one entry point of a v2 weapon made of parts (art pipeline v2), shared by the weapons' make.py
files: runs the whole chain from the part scripts to the shipped maps, deterministically (fixed seeds,
cached SDF highs keyed by their expression):

    python3 -I tools/art/blender/v2/<weapon>/make.py --blender <blender python> --work DIR
        [--stages build,bake,seen,compose,gate,board,closeups] [--mode iter|final] [--size N]
        [--cc0 DIR] [--tools-cache DIR] [--looks] [--ship]

Stages (in this order; --stages picks a subset):
  trace    (opt-in) the weapon's trace_outlines.py, when it has one: re-trace outlines.json from the
           reference pack's side mask (needs OpenCV in the system python). The committed outlines.json
           is its output, so the default chain starts from it.
  build    build.py low,high,check,export (+ look with --looks): parts.py's exact solids -> lows, SDF
           highs (hp_sdf), UVs, the FBX and rig.json under
           <work>/build/root/Assets/Roomfire/Art/Weapons/<Name>/, and bake.blend.
  bake     bake_masks.py with the weapon's bake config (@BUILD@ -> <work>/build) into <work>/masks/<Name>:
           --mode iter bakes at 1024 for looking, final at --size (default 2048) once.
  seen     gate v2 --write-seen: the seen weights as a texture for the composer's aim exclusion.
  compose  compose.py -> <Name>_BaseColor / _MetallicSmoothness / _Normal next to the FBX.
  gate     quality_gate_v2.py on <work>/build/root (reports in <work>/gate).
  board    v2/review_board.py (the standard board in <work>/board).
  closeups the weapon's closeups.py: perspective studio renders of every first-person-visible area, at
           rest and in the moving parts' other states, with the composed maps; <work>/closeups/*.png and
           the sheet closeups.jpg.
  ship     (opt-in, --ship) copy the FBX, rig.json and the three maps into the repository's
           Assets/Roomfire/Art/Weapons/<Name>/ (in place: the .meta GUIDs stay) and delete the old
           <Name>_Occlusion.png (occlusion lives in MetallicSmoothness.G).

Blender runs wait for a slot: at most 2 processes of the given Blender python system-wide.
"""
import argparse
import json
import os
import shutil
import subprocess
import sys
import time

V2 = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(V2, "..", "..", "..", ".."))
STAGES = ["trace", "build", "bake", "seen", "compose", "gate", "board", "closeups", "ship"]
DEFAULT = ["build", "bake", "seen", "compose", "gate", "board", "closeups"]
MAX_BLENDER = int(os.environ.get("ROOMFIRE_BLENDER_MAX", "2"))


def log(*a):
    print("[make %6.0fs]" % (time.time() - T0), *a, flush=True)


def blender_count(exe):
    n = 0
    for pid in os.listdir("/proc"):
        if not pid.isdigit():
            continue
        try:
            with open("/proc/%s/cmdline" % pid, "rb") as f:
                argv0 = f.read().split(b"\0")[0].decode(errors="replace")
        except OSError:
            continue
        if argv0 == exe:
            n += 1
    return n


def run(cmd, logfile, blender=None):
    if blender:
        while blender_count(blender) >= MAX_BLENDER:
            time.sleep(3)
    log(" ".join(cmd[:4]), "... ->", logfile)
    with open(logfile, "w") as f:
        rc = subprocess.call(cmd, cwd=REPO, stdout=f, stderr=subprocess.STDOUT)
    if rc != 0:
        sys.exit("make: %s failed (rc %d), see %s" % (os.path.basename(cmd[2] if len(cmd) > 2 else cmd[0]), rc, logfile))


def sheet(out, cols=2, tile=(600, 400)):
    """closeups.json's views in a labelled two-column contact sheet (closeups.jpg)."""
    from PIL import Image, ImageDraw
    with open(os.path.join(out, "closeups.json")) as f:
        views = json.load(f)
    tw, th = tile
    rows = (len(views) + cols - 1) // cols
    im = Image.new("RGB", (tw * cols, th * rows), (20, 20, 20))
    for i, (n, v) in enumerate(views.items()):
        t = Image.open(os.path.join(out, n + ".png")).convert("RGB").resize((tw, th), Image.LANCZOS)
        d = ImageDraw.Draw(t)
        d.rectangle((0, 0, tw, 16), fill=(0, 0, 0))
        d.text((5, 2), "%s (%s): %s" % (n, v["state"], v["label"]), fill=(235, 235, 235))
        im.paste(t, ((i % cols) * tw, (i // cols) * th))
    im.save(os.path.join(out, "closeups.jpg"), quality=88)
    log("sheet", os.path.join(out, "closeups.jpg"))


def main(here, name, bake_config):
    """here: the weapon's folder; name: the asset's name; bake_config: the bake / compose config's file name."""
    art_rel = os.path.join("Assets", "Roomfire", "Art", "Weapons", name)
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--blender", required=True, help="Blender's python (the bpy module build)")
    ap.add_argument("--work", required=True)
    ap.add_argument("--stages", default=",".join(DEFAULT))
    ap.add_argument("--mode", default="iter", choices=("iter", "final"))
    ap.add_argument("--size", type=int, default=None, help="bake size (iter 1024, final 2048)")
    ap.add_argument("--cc0", default=os.environ.get("ROOMFIRE_CC0", ""))
    ap.add_argument("--tools-cache", default=os.environ.get("ROOMFIRE_TOOLS_CACHE", ""))
    ap.add_argument("--looks", action="store_true", help="build.py's matcap and studio renders too")
    ap.add_argument("--ship", action="store_true")
    a = ap.parse_args()
    stages = [s for s in a.stages.split(",") if s]
    if a.ship and "ship" not in stages:
        stages.append("ship")
    bad = [s for s in stages if s not in STAGES]
    if bad:
        sys.exit("make: unknown stages %s (known %s)" % (bad, STAGES))
    work = os.path.abspath(a.work)
    build = os.path.join(work, "build")
    root = os.path.join(build, "root")
    art = os.path.join(root, art_rel)
    masks = os.path.join(work, "masks", name)
    size = a.size or (1024 if a.mode == "iter" else 2048)
    os.makedirs(work, exist_ok=True)
    py = sys.executable
    gate = os.path.join(REPO, "tools", "art", "blender", "quality_gate_v2.py")
    extra = (["--cc0", a.cc0] if a.cc0 else []) + (["--tools-cache", a.tools_cache] if a.tools_cache else [])

    # the bake / compose config with this run's build folder
    with open(os.path.join(here, bake_config)) as f:
        cfg_text = f.read().replace("@BUILD@", build)
    cfg = os.path.join(work, bake_config)
    with open(cfg, "w") as f:
        f.write(cfg_text)
    json.loads(cfg_text)

    for st in [s for s in STAGES if s in stages]:
        lf = os.path.join(work, st + ".log")
        if st == "trace":
            run([py, "-I", os.path.join(here, "trace_outlines.py"), "--out", os.path.join(here, "outlines.json")], lf)
        elif st == "build":
            steps = "low,high,check,export" + (",hard,look" if a.looks else "")
            run([a.blender, "-I", os.path.join(here, "build.py"), steps, "--out", build] + ([] if a.looks else ["--no-render"]),
                lf, blender=a.blender)
        elif st == "bake":
            run([a.blender, "-I", os.path.join(REPO, "tools", "art", "blender", "bake_masks.py"), cfg, "--out", masks,
                 "--mode", a.mode, "--size", str(size)], lf, blender=a.blender)
        elif st == "seen":
            run([py, "-I", gate, REPO, name, "--asset-root", root, "--write-seen", os.path.join(work, "seen"),
                 "--seen-size", str(size)], lf)
        elif st == "compose":
            run([py, "-I", os.path.join(REPO, "tools", "art", "texture", "compose.py"), masks, cfg, "--out", art,
                 "--seen", os.path.join(work, "seen", name + "_seen.png"), "--report",
                 os.path.join(work, "compose_report.json")] + extra, lf)
        elif st == "gate":
            run([py, "-I", gate, REPO, name, "--asset-root", root, "--out", os.path.join(work, "gate"), "--work",
                 os.path.join(work, "gate_work"), "--blender", a.blender, "--contact-masks", os.path.dirname(masks)] + extra, lf)
        elif st == "board":
            run([py, "-I", os.path.join(REPO, "tools", "art", "blender", "v2", "review_board.py"), REPO, name, "--out",
                 os.path.join(work, "board"), "--blender", a.blender, "--asset-root", root] + extra, lf)
        elif st == "closeups":
            out = os.path.join(work, "closeups")
            run([a.blender, "-I", os.path.join(here, "closeups.py"), root, out], lf, blender=a.blender)
            sheet(out)
        elif st == "ship":
            dst = os.path.join(REPO, art_rel)
            for fn in (name + ".fbx", name + ".rig.json", name + "_BaseColor.png", name + "_MetallicSmoothness.png",
                       name + "_Normal.png"):
                shutil.copyfile(os.path.join(art, fn), os.path.join(dst, fn))
                log("shipped", os.path.join(art_rel, fn))
            old = os.path.join(dst, name + "_Occlusion.png")
            if os.path.exists(old):
                os.remove(old)
                log("removed", os.path.join(art_rel, name + "_Occlusion.png"), "(occlusion is MetallicSmoothness.G)")
    log("done:", ",".join(s for s in STAGES if s in stages))


T0 = time.time()

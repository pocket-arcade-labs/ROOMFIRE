"""
CorvinAR7 (M4-pattern carbine), art pipeline v2: the one entry point. Runs the whole chain from the
reference pack to the shipped maps, deterministically (fixed seeds, SDF highs cached by the hash of
their expression):

    python3 -I tools/art/blender/v2/corvin/make.py --blender <blender python> --work DIR
        [--stages build,bake,seen,compose,gate,board] [--mode iter|final] [--size N]
        [--cc0 DIR] [--tools-cache DIR] [--looks] [--ship]

Stages (in this order; --stages picks a subset):
  build    build.py lows,highs,check,scene (+ look with --looks): parts.py's recipes -> lows (LOD0
           <= 15k triangles), SDF highs, low-vs-high check, UVs, bake.blend, the FBX and rig.json under
           <work>/root/Assets/Roomfire/Art/Weapons/CorvinAR7/ and <work>/chain_cfg.json (the bake and
           compose config; its compose section is compose_cfg.json next to this file).
  bake     bake_masks.py into <work>/masks/CorvinAR7: --mode iter bakes at 1024 for looking and tuning,
           final at --size (default 4096), run once.
  seen     gate v2 --write-seen: the seen weights as a texture (the composer's aim exclusion and its
           micro tilt weights).
  compose  compose.py -> CorvinAR7_BaseColor / _MetallicSmoothness / _Normal next to the FBX.
  gate     quality_gate_v2.py on <work>/root (reports in <work>/gate), hand contact from the masks.
  board    v2/review_board.py: the standard board in <work>/board.
  ship     (opt-in, --ship) copy the FBX, rig.json and the three maps into the repository's
           Assets/Roomfire/Art/Weapons/CorvinAR7/ in place (same file names: the import settings stay).

Blender runs wait for a slot: at most 2 processes of the given Blender python system-wide.
"""
import argparse
import json
import os
import shutil
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", "..", "..", ".."))
NAME = "CorvinAR7"
ART_REL = os.path.join("Assets", "Roomfire", "Art", "Weapons", NAME)
STAGES = ["build", "bake", "seen", "compose", "gate", "board", "ship"]
DEFAULT = ["build", "bake", "seen", "compose", "gate", "board"]
MAX_BLENDER = int(os.environ.get("ROOMFIRE_BLENDER_MAX", "2"))
SHIPPED = (NAME + ".fbx", NAME + ".rig.json", NAME + "_BaseColor.png", NAME + "_MetallicSmoothness.png", NAME + "_Normal.png")


def log(*a):
    print("[corvin make %6.0fs]" % (time.time() - T0), *a, flush=True)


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


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--blender", required=True, help="Blender's python (the bpy module build)")
    ap.add_argument("--work", required=True)
    ap.add_argument("--stages", default=",".join(DEFAULT))
    ap.add_argument("--mode", default="iter", choices=("iter", "final"))
    ap.add_argument("--size", type=int, default=None, help="bake size (iter 1024, final 4096)")
    ap.add_argument("--cc0", default=os.environ.get("ROOMFIRE_CC0", ""))
    ap.add_argument("--tools-cache", default=os.environ.get("ROOMFIRE_TOOLS_CACHE", ""))
    ap.add_argument("--looks", action="store_true", help="build.py's matcap renders too")
    ap.add_argument("--ship", action="store_true")
    a = ap.parse_args()
    stages = [s for s in a.stages.split(",") if s]
    if a.ship and "ship" not in stages:
        stages.append("ship")
    bad = [s for s in stages if s not in STAGES]
    if bad:
        sys.exit("make: unknown stages %s (known %s)" % (bad, STAGES))
    work = os.path.abspath(a.work)
    root = os.path.join(work, "root")
    art = os.path.join(root, ART_REL)
    masks = os.path.join(work, "masks", NAME)
    cfg = os.path.join(work, "chain_cfg.json")
    size = a.size or (1024 if a.mode == "iter" else 4096)
    os.makedirs(work, exist_ok=True)
    py = sys.executable
    gate = os.path.join(REPO, "tools", "art", "blender", "quality_gate_v2.py")
    extra = (["--cc0", a.cc0] if a.cc0 else []) + (["--tools-cache", a.tools_cache] if a.tools_cache else [])

    for st in [s for s in STAGES if s in stages]:
        lf = os.path.join(work, "make_" + st + ".log")
        if st == "build":
            steps = "lows,highs,check,scene" + (",look" if a.looks else "")
            run([a.blender, "-I", os.path.join(HERE, "build.py"), steps, "--work", work], lf, blender=a.blender)
        elif st == "bake":
            run([a.blender, "-I", os.path.join(REPO, "tools", "art", "blender", "bake_masks.py"), cfg, "--out", masks,
                 "--mode", a.mode, "--size", str(size)], lf, blender=a.blender)
        elif st == "seen":
            run([py, "-I", gate, REPO, NAME, "--asset-root", root, "--write-seen", os.path.join(work, "seen"),
                 "--seen-size", str(size)], lf)
        elif st == "compose":
            # the compose section follows compose_cfg.json (edited between compose runs; build writes the rest)
            c = json.load(open(cfg))
            c["compose"] = json.load(open(os.path.join(HERE, "compose_cfg.json")))
            json.dump(c, open(cfg, "w"), indent=1)
            run([py, "-I", os.path.join(REPO, "tools", "art", "texture", "compose.py"), masks, cfg, "--out", art,
                 "--seen", os.path.join(work, "seen", NAME + "_seen.png"), "--report",
                 os.path.join(work, "compose_report.json")] + extra, lf)
        elif st == "gate":
            run([py, "-I", gate, REPO, NAME, "--asset-root", root, "--out", os.path.join(work, "gate"), "--work",
                 os.path.join(work, "gate_work"), "--blender", a.blender, "--contact-masks", os.path.dirname(masks)] + extra, lf)
        elif st == "board":
            run([py, "-I", os.path.join(REPO, "tools", "art", "blender", "v2", "review_board.py"), REPO, NAME, "--out",
                 os.path.join(work, "board"), "--blender", a.blender, "--asset-root", root] + extra, lf)
        elif st == "ship":
            dst = os.path.join(REPO, ART_REL)
            for fn in SHIPPED:
                shutil.copyfile(os.path.join(art, fn), os.path.join(dst, fn))
                log("shipped", os.path.join(ART_REL, fn))
    log("done:", ",".join(s for s in STAGES if s in stages))


T0 = time.time()
if __name__ == "__main__":
    main()

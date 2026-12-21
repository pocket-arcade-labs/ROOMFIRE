"""
FPHands v2, the one entry point: build, bake, label, compose, textile, gate, and (with --install) the
files into Assets/Roomfire/Art/Hands.

    python3 tools/art/blender/v2/hands/make.py --out <scratch dir> [--size 1024|2048] [--scheme coyote|charcoal]
        [--from build|bake|labels|compose|textile|gate] [--install]

--size 1024 is the iteration bake (about 30 minutes end to end on 2 cores); the shipped maps are --size
2048, run once. Blender stages run through a Python with the bpy module (env ROOMFIRE_BLENDER_PY, default
`blender-python` on the PATH); at most two Blender processes run at a time on this machine (ROOMFIRE_BLENDER_RUN, a
wrapper that waits for a free slot, is used when set). Every stage is deterministic (fixed seeds).
"""
import argparse
import os
import shutil
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", "..", "..", ".."))
STAGES = ["build", "bake", "labels", "compose", "textile", "gate"]
FILES = ["FPHands.fbx", "FPHands.rig.json", "FPHands_BaseColor.png", "FPHands_MetallicSmoothness.png", "FPHands_Normal.png"]


def run(cmd, log=None):
    print("[make] %s" % " ".join(cmd), flush=True)
    if log:
        with open(log, "w") as f:
            r = subprocess.run(cmd, cwd=ROOT, stdout=f, stderr=subprocess.STDOUT)
    else:
        r = subprocess.run(cmd, cwd=ROOT)
    if r.returncode:
        sys.exit("[make] failed (%d): %s%s" % (r.returncode, " ".join(cmd), "; see " + log if log else ""))


def blender(script, args, log):
    py = os.environ.get("ROOMFIRE_BLENDER_PY", "blender-python")
    wrap = os.environ.get("ROOMFIRE_BLENDER_RUN")
    if wrap:
        run([wrap, log, script] + args)
    else:
        run([py, "-I", script] + args, log)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--size", type=int, default=1024)
    ap.add_argument("--scheme", default="coyote", choices=("coyote", "charcoal"))
    ap.add_argument("--from", dest="start", default="build", choices=STAGES)
    ap.add_argument("--until", default="gate", choices=STAGES)
    ap.add_argument("--install", action="store_true", help="copy the five files into Assets/Roomfire/Art/Hands")
    ap.add_argument("--build-args", default="--no-floater-render", help="extra arguments for build.py")
    a = ap.parse_args()
    out = os.path.abspath(a.out)
    os.makedirs(out, exist_ok=True)
    os.environ["HANDS_OUT"] = out
    todo = STAGES[STAGES.index(a.start):STAGES.index(a.until) + 1]
    masks, regions = os.path.join(out, "masks"), os.path.join(out, "regions")
    comp, tex = os.path.join(out, "compose"), os.path.join(out, "tex")
    if "build" in todo:
        blender(os.path.join(HERE, "build.py"), [ROOT, "--out", out, "--stage", "export", "--size", str(a.size),
                                                  "--no-geo-render"] + a.build_args.split(), os.path.join(out, "build.log"))
    if "bake" in todo:
        blender(os.path.join(ROOT, "tools", "art", "blender", "bake_masks.py"),
                [os.path.join(HERE, "bake.json"), "--out", masks, "--mode", "iter" if a.size < 2048 else "final",
                 "--size", str(a.size)], os.path.join(out, "bake.log"))
    if "labels" in todo:
        run([sys.executable, "-I", os.path.join(HERE, "labels.py"), masks,
             os.path.join(out, "bake", "labels_%d.npz" % a.size), "--out", regions, "--scheme", a.scheme])
    if "compose" in todo:
        run([sys.executable, "-I", os.path.join(ROOT, "tools", "art", "texture", "compose.py"), regions,
             os.path.join(HERE, "compose.json"), "--out", comp, "--layers", "base,micro", "--no-astc-aim",
             "--report", os.path.join(comp, "compose_report.json")])
    if "textile" in todo:
        run([sys.executable, "-I", os.path.join(HERE, "textile.py"), regions, comp, "--out", tex])
    if "gate" in todo:
        run([sys.executable, "-I", os.path.join(HERE, "gate_hands.py"), "--out", out])
    if a.install:
        dst = os.path.join(ROOT, "Assets", "Roomfire", "Art", "Hands")
        for fn in FILES:
            src = os.path.join(tex if fn.endswith(".png") else out, fn)
            shutil.copy2(src, os.path.join(dst, fn))
            print("[make] installed %s" % fn)


if __name__ == "__main__":
    main()

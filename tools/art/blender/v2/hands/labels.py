"""
FPHands v2: turn the bake parts of bake_masks.py into the glove's construction regions for compose.py.

    python3 -I labels.py <masks dir> <labels_N.npz> --out <regions dir> [--scheme coyote|charcoal]

bake_masks.py bakes FPHands by geometric part (main, the four fingers, thumb, sleeve: each part only
meets its own high, so a ray never lands on the neighbouring finger). The finishes go by construction
region instead (back, palm, guard, pads, cuff, strap, ...), which build.py labels on the high and bakes
into labels_N.npz (face-constant labels: no two regions blend inside a face). This writes a copy of the
masks directory where part_id.png, finish_id.png and masks.json list the regions, plus the hand's own
fields for textile.py:

  hand_fields.npz   seam_d (mm to the nearest stitch line, signed), seam_a (mm along it), height (mm,
                    the construction relief), contact (RGB: gun hand, support hand, reload poses), and the
                    grip print's rectified coordinates print_u / print_v (mm) and weight print_w (round 1)
  contact.png       the glove's contact with the weapons (R gun hand, G support, B reload, A weighted)
                    in place of bake_masks' weapon-side contact, so compose.py's handling drivers follow it
"""
import argparse
import json
import os
import shutil
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", "..", "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "tools", "art", "texture"))
import finish_map  # noqa: E402
import pngio  # noqa: E402

# build.py MAT ids -> region (part) names
REGIONS = ["back", "palm", "guard", "pad", "patch", "cuff", "strap", "tab", "sleeve", "hidden", "sleeve_hem",
           "sleeve_tab", "fourchette", "tipwrap", "rib", "flange"]
SLEEVE_SET = {"sleeve", "sleeve_hem", "sleeve_tab", "hidden"}


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("masks")
    ap.add_argument("labels")
    ap.add_argument("--out", required=True)
    ap.add_argument("--scheme", default="coyote", choices=("coyote", "charcoal"))
    ap.add_argument("--finishes", default=os.path.join(ROOT, "tools", "art", "texture", "finishes.json"))
    a = ap.parse_args(argv)
    if os.path.abspath(a.out) != os.path.abspath(a.masks):
        os.makedirs(a.out, exist_ok=True)
        for fn in os.listdir(a.masks):
            src = os.path.join(a.masks, fn)
            if os.path.isfile(src):
                shutil.copy2(src, os.path.join(a.out, fn))
    man = json.load(open(os.path.join(a.masks, "masks.json")))
    size = int(man["size"])
    L = np.load(a.labels)
    if L["labm"].shape[0] != size:
        sys.exit("labels.py: the labels are %d px, the masks %d px: bake both at one size" % (L["labm"].shape[0], size))
    cov = pngio.read(os.path.join(a.masks, "coverage.png")) > 127
    bpid = pngio.read(os.path.join(a.masks, "part_id.png")).astype(np.int32)
    bparts = man["parts"]
    mat = np.clip(np.rint(L["labm"][..., 0] * 32.0), 0, len(REGIONS) - 1).astype(np.int32)
    reg = np.array(REGIONS)[mat]
    # a texel of the sleeve's bake part is sleeve whatever its label says (a ray that missed reads 0)
    on_sleeve = np.array([p == "sleeve" for p in bparts])[bpid]
    reg = np.where(on_sleeve & ~np.isin(reg, list(SLEEVE_SET)), "sleeve", reg)
    reg = np.where(~on_sleeve & np.isin(reg, ["sleeve", "sleeve_hem", "sleeve_tab"]), "back", reg)
    used = [r for r in REGIONS if ((reg == r) & cov).any()]
    parts = [""] + used
    pid = np.zeros(reg.shape, np.uint8)
    for i, r in enumerate(used, start=1):
        pid[(reg == r) & cov] = i
    fin = finish_map.load(a.finishes)
    over = fin["weapons"]["FPHands"].get("charcoal") if a.scheme == "charcoal" else None
    res = finish_map.resolve(fin, "FPHands", used, over)
    if res["unassigned"]:
        sys.exit("labels.py: regions with no finish: %s" % res["unassigned"])
    finishes = sorted(set(res["finish"].values()))
    fid = np.zeros(reg.shape, np.uint8)
    for i, r in enumerate(used, start=1):
        fid[pid == i] = finishes.index(res["finish"][r]) + 1
    pngio.write(os.path.join(a.out, "part_id.png"), pid, 8)
    pngio.write(os.path.join(a.out, "finish_id.png"), fid, 8)
    man["parts"] = parts
    man["finishes"] = finishes
    man["part_finish"] = res["finish"]
    man["bake_parts"] = bparts
    man["regions_from"] = "tools/art/blender/v2/hands/labels.py (scheme %s)" % a.scheme
    json.dump(man, open(os.path.join(a.out, "masks.json"), "w"), indent=1)
    l0, l1, l2 = L["lab0"], L["lab1"], L["lab2"]
    seam_d = (l0[..., 1] - 0.5) * 16.0
    height = (l0[..., 2] - 0.5) * 4.0
    seam_a = (l1[..., 0] - 0.5) * 2000.0
    contact = np.stack([l1[..., 1], l1[..., 2], l2[..., 0]], -1).clip(0, 1)
    extra = {}
    if "lab3" in L.files:
        l3 = L["lab3"]
        extra = {"print_u": ((l3[..., 0] - 0.5) * 2000.0).astype(np.float32),
                 "print_v": ((l3[..., 1] - 0.5) * 2000.0).astype(np.float32),
                 "print_w": np.clip(l3[..., 2], 0, 1).astype(np.float32)}
    np.savez_compressed(os.path.join(a.out, "hand_fields.npz"), seam_d=seam_d.astype(np.float32),
                        seam_a=seam_a.astype(np.float32), height=height.astype(np.float32),
                        contact=contact.astype(np.float32), mat=mat.astype(np.uint8), **extra)
    wsum = np.clip(contact[..., 0] + contact[..., 1] + 0.5 * contact[..., 2], 0, 1)
    c4 = np.concatenate([contact, wsum[..., None]], -1) * cov[..., None]
    pngio.write(os.path.join(a.out, "contact.png"), c4, 16)
    share = {r: round(100.0 * float(((reg == r) & cov).sum()) / max(int(cov.sum()), 1), 2) for r in used}
    print("[labels] %d regions, share of covered texels %%: %s" % (len(used), share))
    print("[labels] finishes: %s" % res["finish"])


if __name__ == "__main__":
    main()

"""
ASTC round trips for gate v2 and the review board: every map is judged as the phone samples it, after
ASTC compression and decompression, not as the PNG Blender wrote (critique G21: the PNG boards overstate
what ships). Uses Arm's reference encoder, astcenc, from its GitHub release:

    ASTCENC_VERSION 5.7.1, astcenc-5.7.1-linux-x64.zip
      zip sha256          f1d576f0801e7701548da78d782f4bf70dfde3673a238d1a2ac0ebd3511b2f37
      bin/astcenc-avx2    0a48201648cee778cceb114259f9bb2deec845d7d80c5d03135b261cf7108ce8
      bin/astcenc-sse2    8a29b9e8f4bde32c9cb3abf25a62f56fb83613c16de871c32e9c76e361c323f1

The zip is fetched once into <cache>/astcenc-5.7.1/ (default $ROOMFIRE_TOOLS_CACHE, else
~/.cache/roomfire/tools), its sha256 checked before anything is extracted, then the binary's. Nothing
else is downloaded or run. -medium is the stand-in for Unity's default (Normal) compressor quality.

How each map class is compressed. The block is read from Assets/Roomfire/Editor/ArtImportRules.cs
(shipped_blocks: what the phone build gets today); MAP_RULES keeps the plan's block next to it:
  *_BaseColor            sRGB (astcenc -ts: sRGB in, sRGB out), shipped 6x6
  *_MetallicSmoothness   linear RGBA (-tl), smoothness in alpha, shipped 6x6
  *_Occlusion            linear (-tl), shipped 6x6
  *_Normal               linear, shipped 6x6; the plan's 4x4 (G21) is reported next to it until the
                         import rule changes. XYZ encoding (the player setting's default: RGB stored as
                         is). DXT5nm-style encoding would store X and Y only (astcenc -normal); the board
                         can show it with mode "normal_ag".

    python3 -I astc.py <in.png> <out.png> <block 4x4|6x6|...> <srgb|linear|normal_ag> [--cache DIR]
    python3 -I astc.py --memory <w> <h> <block>      bytes of one map with its full mip chain
    python3 -I astc.py --shipped <repo>              the blocks ArtImportRules.cs sets, per map
"""
import hashlib
import math
import os
import re
import shutil
import subprocess
import sys
import urllib.request
import zipfile

ASTCENC_VERSION = "5.7.1"
ASTCENC_ZIP = "astcenc-%s-linux-x64.zip" % ASTCENC_VERSION
ASTCENC_URL = "https://github.com/ARM-software/astc-encoder/releases/download/%s/%s" % (ASTCENC_VERSION, ASTCENC_ZIP)
ASTCENC_ZIP_SHA256 = "f1d576f0801e7701548da78d782f4bf70dfde3673a238d1a2ac0ebd3511b2f37"
ASTCENC_BIN_SHA256 = {
    "bin/astcenc-avx2": "0a48201648cee778cceb114259f9bb2deec845d7d80c5d03135b261cf7108ce8",
    "bin/astcenc-sse2": "8a29b9e8f4bde32c9cb3abf25a62f56fb83613c16de871c32e9c76e361c323f1",
}
QUALITY = "-medium"
MAP_RULES = {                     # suffix: (mode, block today, block planned); today is checked against
                                  # ArtImportRules.cs by shipped_blocks()
    "_BaseColor": ("srgb", "6x6", "6x6"),
    "_MetallicSmoothness": ("linear", "6x6", "6x6"),
    "_Occlusion": ("linear", "6x6", "6x6"),
    "_Normal": ("linear", "6x6", "4x4"),
}


IMPORT_RULES = os.path.join("Assets", "Roomfire", "Editor", "ArtImportRules.cs")


def shipped_blocks(repo):
    """{suffix: "6x6"} as ArtImportRules.OnPreprocessTexture sets the phone format of the weapon and hand
    maps. Understands a plain `s.format = TextureImporterFormat.ASTC_6x6;` and per-suffix choices written
    as `file.EndsWith("_Normal") ? TextureImporterFormat.ASTC_4x4 : TextureImporterFormat.ASTC_6x6`.
    Raises when the rule is written some other way, so the gate never measures a block that does not ship."""
    path = os.path.join(repo, IMPORT_RULES)
    src = open(path, encoding="utf-8").read()
    i = src.find("void OnPreprocessTexture")
    j = src.find("\n        }\n", i)
    body = src[i:j]
    m = re.search(r"\.format\s*=\s*([^;]+);", body)
    if i < 0 or not m:
        raise ValueError("%s: no `.format = ...;` in OnPreprocessTexture" % path)
    expr = m.group(1)
    per = dict(re.findall(r'EndsWith\("(_\w+)"\)\s*\?\s*TextureImporterFormat\.ASTC_(\d+x\d+)', expr))
    tail = re.findall(r"TextureImporterFormat\.ASTC_(\d+x\d+)\s*$", expr.strip())
    if not tail:
        raise ValueError("%s: phone format %r is not ASTC" % (path, expr))
    out = {sfx: per.get(sfx, tail[0]) for sfx in MAP_RULES}
    left = set(per) - set(MAP_RULES)
    if left:
        raise ValueError("%s: format rule for unknown suffixes %s" % (path, sorted(left)))
    return out


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def default_cache():
    return os.environ.get("ROOMFIRE_TOOLS_CACHE") or os.path.join(os.path.expanduser("~"), ".cache", "roomfire", "tools")


def _cpu_has_avx2():
    try:
        with open("/proc/cpuinfo") as f:
            return " avx2" in f.read()
    except OSError:
        return False


def encoder(cache=None):
    """Path of a verified astcenc binary, fetching the pinned release once if it is not cached."""
    cache = os.path.abspath(cache or default_cache())
    root = os.path.join(cache, "astcenc-" + ASTCENC_VERSION)
    member = "bin/astcenc-avx2" if _cpu_has_avx2() else "bin/astcenc-sse2"
    exe = os.path.join(root, member)
    if os.path.isfile(exe) and sha256(exe) == ASTCENC_BIN_SHA256[member]:
        return exe
    os.makedirs(root, exist_ok=True)
    zpath = os.path.join(cache, "astcenc-%s_dl" % ASTCENC_VERSION, ASTCENC_ZIP)
    if not (os.path.isfile(zpath) and sha256(zpath) == ASTCENC_ZIP_SHA256):
        os.makedirs(os.path.dirname(zpath), exist_ok=True)
        print("[astc] fetching %s" % ASTCENC_URL, flush=True)
        with urllib.request.urlopen(ASTCENC_URL, timeout=120) as r:
            data = r.read()
        got = hashlib.sha256(data).hexdigest()
        if got != ASTCENC_ZIP_SHA256:
            raise RuntimeError("astcenc zip sha256 %s, expected %s: not used" % (got, ASTCENC_ZIP_SHA256))
        with open(zpath, "wb") as f:
            f.write(data)
    os.makedirs(os.path.dirname(exe), exist_ok=True)      # bin/ does not exist in an empty cache
    with zipfile.ZipFile(zpath) as z:
        with z.open(member) as src, open(exe + ".part", "wb") as dst:
            shutil.copyfileobj(src, dst)
    if sha256(exe + ".part") != ASTCENC_BIN_SHA256[member]:
        os.remove(exe + ".part")
        raise RuntimeError("%s sha256 mismatch: not used" % member)
    os.replace(exe + ".part", exe)
    os.chmod(exe, 0o755)
    return exe


def roundtrip(src, dst, block, mode, cache=None, threads=2):
    """Compress src to ASTC <block> and decode it again into dst (a PNG). mode: srgb | linear |
    normal_ag (X and Y in the G and A channels, as Unity's DXT5nm-style encoding; Z rebuilt here)."""
    exe = encoder(cache)
    os.makedirs(os.path.dirname(os.path.abspath(dst)), exist_ok=True)
    flag = {"srgb": "-ts", "linear": "-tl", "normal_ag": "-tl"}[mode]
    cmd = [exe, flag, src, dst, block, QUALITY, "-j", str(threads), "-silent"]
    if mode == "normal_ag":
        cmd += ["-normal"]
    subprocess.run(cmd, check=True, stdout=subprocess.DEVNULL)
    if mode == "normal_ag":
        _rebuild_z(dst)
    return dst


def _rebuild_z(path):
    """astcenc -normal decodes to (x, x, x, y) (rrrg): write x, y and the rebuilt z as RGB."""
    import numpy as np
    from PIL import Image
    a = np.asarray(Image.open(path).convert("RGBA"), dtype=np.float64) / 255.0
    x, y = a[..., 0] * 2 - 1, a[..., 3] * 2 - 1
    z = np.sqrt(np.clip(1 - x * x - y * y, 0, 1))
    out = np.stack([x, y, z], -1) * 0.5 + 0.5
    Image.fromarray(np.round(out * 255).astype(np.uint8)).save(path)


def blocks(block):
    bx, by = (int(v) for v in block.split("x"))
    return bx, by


def memory_bytes(w, h, block, mips=True):
    """Bytes of an ASTC texture (16 bytes a block) with its full mip chain down to 1 x 1."""
    bx, by = blocks(block)
    total = 0
    while True:
        total += math.ceil(w / bx) * math.ceil(h / by) * 16
        if not mips or (w == 1 and h == 1):
            break
        w, h = max(1, w // 2), max(1, h // 2)
    return total


def suffix_of(filename):
    for s in MAP_RULES:
        if filename.endswith(s + ".png"):
            return s
    return None


def decode_dir(src_dir, dst_dir, normal_block="4x4", cache=None, prefix=None):
    """Round-trip every map of src_dir (PNG files ending in a MAP_RULES suffix) into dst_dir, under the
    same names; normals at normal_block (\"6x6\" for today's rule), the rest at their rule. Copies
    other files (FBX, rig, poses) unchanged. Re-encodes only when the source changed (sha256 stamp)."""
    os.makedirs(dst_dir, exist_ok=True)
    done = {}
    for f in sorted(os.listdir(src_dir)):
        s = os.path.join(src_dir, f)
        if not os.path.isfile(s) or f.endswith(".meta") or (prefix and not f.startswith(prefix)):
            continue
        d = os.path.join(dst_dir, f)
        sfx = suffix_of(f)
        if sfx is None:
            if not os.path.isfile(d) or os.path.getsize(d) != os.path.getsize(s) or os.path.getmtime(d) < os.path.getmtime(s):
                shutil.copy2(s, d)
            continue
        mode, _, planned = MAP_RULES[sfx]
        block = normal_block if sfx == "_Normal" else planned
        stamp = d + ".src"
        key = "%s %s %s %s %s" % (sha256(s), block, mode, ASTCENC_VERSION, QUALITY)
        if not (os.path.isfile(d) and os.path.isfile(stamp) and open(stamp).read() == key):
            roundtrip(s, d, block, mode, cache)
            with open(stamp, "w") as fh:
                fh.write(key)
        done[f] = block
    return done


if __name__ == "__main__":
    a = sys.argv[1:]
    if a and a[0] == "--shipped":
        print(shipped_blocks(a[1] if len(a) > 1 else "."))
    elif a and a[0] == "--memory":
        w, h, b = int(a[1]), int(a[2]), a[3]
        n = memory_bytes(w, h, b)
        print("%d bytes = %.2f MiB" % (n, n / 2 ** 20))
    else:
        cache = a[a.index("--cache") + 1] if "--cache" in a else None
        print(roundtrip(a[0], a[1], a[2], a[3], cache))

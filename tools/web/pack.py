#!/usr/bin/env python3
"""Makes a page out of a browser build (DECISIONS 168): index.html and everything it fetches, in one folder.

  python3 tools/web/pack.py --build <the build's files> --out <a folder that is new or empty>

The build is what web.yml leaves (ROOMFIRE.loader.js, .framework.js, .data and .wasm, each also as .gz). A page may
hold only a few kinds of files, of 32 MiB at most, and the game's data is of none of them. So the data and the code
are packed with gzip and cut into parts, and each part travels in a WebAssembly file that has nothing else in it (a
"custom section", which every browser skips). The page puts them together again (index.html, "Fetch").
"""
import argparse
import gzip
import json
import pathlib
import re
import shutil

PART = 30 * 1024 * 1024
HERE = pathlib.Path(__file__).resolve().parent


def leb(n):
    out = bytearray()
    while True:
        out.append(n & 127 | (128 if n > 127 else 0))
        n >>= 7
        if not n:
            return bytes(out)


def wrap(payload):
    name = b"\x04part"
    return b"\0asm\x01\0\0\0" + b"\0" + leb(len(name) + len(payload)) + name + payload


def read(build, end):
    """The build's file with this ending, however it came."""
    for path in sorted(build.iterdir()):
        if path.name.endswith(end):
            return path.read_bytes()
        if path.name.endswith(end + ".gz"):
            return gzip.decompress(path.read_bytes())
    raise SystemExit(f"no *{end} in {build}")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--build", required=True, type=pathlib.Path)
    ap.add_argument("--out", required=True, type=pathlib.Path)
    args = ap.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    if any(args.out.iterdir()):
        raise SystemExit(f"{args.out} is not empty")

    parts = {}
    for what, end in (("data", ".data"), ("code", ".wasm")):
        whole = read(args.build, end)
        packed = gzip.compress(whole, 9, mtime=0)
        names = []
        for at in range(0, len(packed), PART):
            names.append(f"{what}-{at // PART}.wasm")
            (args.out / names[-1]).write_bytes(wrap(packed[at:at + PART]))
        parts[what] = {"files": names, "bytes": len(packed)}
        print(f"{what}: {len(whole) / 1e6:.1f} MB, packed {len(packed) / 1e6:.1f} MB in {len(names)}")

    (args.out / "loader.js").write_bytes(read(args.build, ".loader.js"))
    (args.out / "framework.js").write_bytes(read(args.build, ".framework.js"))
    page = (HERE / "index.html").read_text(encoding="utf-8")
    page, n = re.subn(r"(<script id=\"parts\" type=\"application/json\">).*?(</script>)", lambda m: m[1] + json.dumps(parts) + m[2], page)
    if n != 1:
        raise SystemExit("index.html has no place for the list of parts")
    (args.out / "index.html").write_text(page, encoding="utf-8")
    for extra in HERE.glob("page-*"):
        shutil.copy(extra, args.out / extra.name)
    print("page:", args.out, f"{sum(f.stat().st_size for f in args.out.iterdir()) / 1e6:.1f} MB")


if __name__ == "__main__":
    main()

#!/usr/bin/env python3
"""
Fetch the CC0 material library (tools/art/texture/library.json) from Poly Haven.

    python3 tools/art/texture/fetch_cc0.py --out <dir>             # everything in the library
    python3 tools/art/texture/fetch_cc0.py --out <dir> --only rubberized_track,walnut_veneer
    python3 tools/art/texture/fetch_cc0.py --out <dir> --res 1k    # small copies, for a look first
    python3 tools/art/texture/fetch_cc0.py --dry-run               # what would be fetched, and its size

The maps are sources for the texture composer (art pipeline v2): tiling micro-normal and roughness
detail, wood grain, and two HDRIs for look-development renders. None of them is committed: they
stay in the cache directory (--out, else $ROOMFIRE_CC0, else $TMPDIR/roomfire-cc0), which this
script can rebuild at any time.

Layout of the cache:
    <out>/textures/<asset id>/<file as served>     maps at the library's resolution and format
    <out>/hdris/<asset id>/<file as served>
    <out>/manifest.json                            per file: asset, map, url, md5, bytes, licence,
                                                   authors, the asset's files_hash; per asset: mm per px
    <out>/CREDITS.txt                              one line per asset (CC0 needs none; kept anyway)

Every download is checked against the md5 the Poly Haven API lists for it and only then renamed
into place; a file already in the cache with the right md5 is not fetched again. The library pins
each asset's files_hash: when Poly Haven has re-published an asset since the library was written,
the script says so (the maps may differ from the ones the finish table was tuned on) and fetches
the current files.

Downloads are data. This script never imports, executes or unpacks anything it fetches, accepts
download URLs only on https://dl.polyhaven.org/, and keeps only image files (.jpg .png .exr .hdr).
Readers of the cache should open the files with an image library only.
"""
import argparse
import datetime
import hashlib
import json
import os
import re
import sys
import urllib.parse
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
API = "https://api.polyhaven.com"
DL_PREFIX = "https://dl.polyhaven.org/"
USER_AGENT = "roomfire-art-tools/1.0 (texture library fetch)"
IMAGE_EXT = (".jpg", ".png", ".exr", ".hdr")
SAFE_NAME = re.compile(r"^[A-Za-z0-9_.\-]+$")
CHUNK = 1 << 20


def default_out():
    return os.environ.get("ROOMFIRE_CC0") or os.path.join(os.environ.get("TMPDIR", "/tmp"), "roomfire-cc0")


def get_json(path):
    req = urllib.request.Request(API + path, headers={"User-Agent": USER_AGENT})
    with urllib.request.urlopen(req, timeout=60) as r:
        return json.load(r)


def md5_of(path):
    h = hashlib.md5()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(CHUNK), b""):
            h.update(block)
    return h.hexdigest()


def download(url, dst, md5, size):
    if not url.startswith(DL_PREFIX):
        raise RuntimeError("refusing a download URL off %s: %s" % (DL_PREFIX, url))
    tmp = dst + ".part"
    req = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
    h = hashlib.md5()
    got = 0
    with urllib.request.urlopen(req, timeout=120) as r, open(tmp, "wb") as f:
        for block in iter(lambda: r.read(CHUNK), b""):
            f.write(block)
            h.update(block)
            got += len(block)
    if h.hexdigest() != md5 or (size and got != size):
        os.remove(tmp)
        raise RuntimeError("%s: md5 %s (%d bytes), the API lists %s (%d bytes)" % (url, h.hexdigest(), got, md5, size or 0))
    os.replace(tmp, dst)


def pick(files, map_name, res, fmt):
    """The API's file record for one map: files[map][res][fmt] -> {url, md5, size}."""
    by_res = files.get(map_name)
    if not isinstance(by_res, dict):
        raise KeyError("no map %r (the asset has: %s)" % (map_name, ", ".join(sorted(files))))
    if res not in by_res:
        raise KeyError("map %r has no %s (it has: %s)" % (map_name, res, ", ".join(sorted(by_res))))
    rec = by_res[res].get(fmt)
    if rec is None:
        raise KeyError("map %r at %s has no %s (it has: %s)" % (map_name, res, fmt, ", ".join(sorted(by_res[res]))))
    return rec


def plan_asset(kind, entry, res_override):
    """[(map, url, md5, size, file name)] for one library entry, from the live API."""
    files = get_json("/files/" + urllib.parse.quote(entry["id"]))
    res = res_override or entry["resolution"]
    out = []
    if kind == "textures":
        wanted = entry["maps"].items()
    else:
        wanted = [("hdri", entry.get("format", "hdr"))]
    for map_name, fmt in wanted:
        try:
            rec = pick(files, map_name, res, fmt)
        except KeyError as err:
            raise SystemExit("%s: %s" % (entry["id"], err.args[0]))
        name = os.path.basename(urllib.parse.urlparse(rec["url"]).path)
        if not SAFE_NAME.match(name) or not name.lower().endswith(IMAGE_EXT):
            raise RuntimeError("%s: unexpected file name %r" % (entry["id"], name))
        out.append((map_name, rec["url"], rec["md5"], int(rec.get("size") or 0), name))
    return res, out


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("--library", default=os.path.join(HERE, "library.json"))
    ap.add_argument("--out", default=default_out(), help="cache directory (default: $ROOMFIRE_CC0 or $TMPDIR/roomfire-cc0)")
    ap.add_argument("--only", default="", help="comma-separated asset ids")
    ap.add_argument("--res", default="", help="override every asset's resolution (1k, 2k, 4k, 8k)")
    ap.add_argument("--max-mb", type=float, default=1500.0, help="refuse a fetch larger than this")
    ap.add_argument("--dry-run", action="store_true")
    a = ap.parse_args()

    lib = json.load(open(a.library))
    licence = lib["source"]["licence"]
    if licence != "CC0-1.0":
        sys.exit("library source licence is %r; this fetcher only takes CC0-1.0" % licence)
    only = {s.strip() for s in a.only.split(",") if s.strip()}
    entries = [(kind, e) for kind in ("textures", "hdris") for e in lib.get(kind, []) if not only or e["id"] in only]
    unknown = only - {e["id"] for _, e in entries}
    if unknown:
        sys.exit("not in the library: " + ", ".join(sorted(unknown)))

    plans, total, warnings = [], 0, []
    for kind, e in entries:
        info = get_json("/info/" + urllib.parse.quote(e["id"]))
        if e.get("files_hash") and info.get("files_hash") != e["files_hash"]:
            warnings.append("%s: re-published upstream since the library was written (files_hash %s, pinned %s)"
                            % (e["id"], info.get("files_hash"), e["files_hash"]))
        res, files = plan_asset(kind, e, a.res)
        plans.append((kind, e, info, res, files))
        total += sum(f[3] for f in files)
    for w in warnings:
        print("warning:", w)
    print("%d assets, %d files, %.1f MB" % (len(plans), sum(len(p[4]) for p in plans), total / 1e6))
    if a.dry_run:
        for kind, e, info, res, files in plans:
            for map_name, url, md5, size, name in files:
                print("  %-8s %-28s %-12s %-4s %8.1f MB  %s" % (kind, e["id"], map_name, res, size / 1e6, name))
        return
    if total / 1e6 > a.max_mb:
        sys.exit("%.0f MB is over --max-mb %.0f" % (total / 1e6, a.max_mb))

    os.makedirs(a.out, exist_ok=True)
    man_path = os.path.join(a.out, "manifest.json")
    manifest = json.load(open(man_path)) if os.path.exists(man_path) else {"files": {}, "assets": {}}
    fetched = 0
    for kind, e, info, res, files in plans:
        d = os.path.join(a.out, kind, e["id"])
        os.makedirs(d, exist_ok=True)
        authors = sorted(info.get("authors", {}))
        dims = info.get("dimensions")                          # textures: millimetres covered by the map
        for map_name, url, md5, size, name in files:
            dst = os.path.join(d, name)
            if os.path.exists(dst) and md5_of(dst) == md5:
                status = "cached"
            else:
                print("fetch %-28s %-12s %s %.1f MB" % (e["id"], map_name, res, size / 1e6), flush=True)
                download(url, dst, md5, size)
                status = "fetched"
                fetched += 1
            rel = os.path.relpath(dst, a.out)
            manifest["files"][rel] = {"asset": e["id"], "kind": kind, "map": map_name, "resolution": res,
                                      "url": url, "md5": md5, "bytes": size, "status": status}
        px = int(res.rstrip("k")) * 1024
        manifest["assets"][e["id"]] = {
            "kind": kind, "name": info.get("name"), "authors": authors, "licence": licence,
            "licence_url": lib["source"]["licence_url"],
            "page": "https://polyhaven.com/a/" + e["id"], "files_hash": info.get("files_hash"),
            "resolution": res,
            "mm_per_px": [round(v / px, 4) for v in dims] if (kind == "textures" and dims) else None,
            "fetched": datetime.date.today().isoformat()}
    manifest["library"] = os.path.abspath(a.library)
    with open(man_path, "w") as f:
        json.dump(manifest, f, indent=1, sort_keys=True)
    with open(os.path.join(a.out, "CREDITS.txt"), "w") as f:
        f.write("CC0 assets from Poly Haven (https://polyhaven.com), licence CC0 1.0 "
                "(https://creativecommons.org/publicdomain/zero/1.0/). Not redistributed with the game.\n")
        for aid, m in sorted(manifest["assets"].items()):
            f.write("%s | %s | %s | %s | %s\n" % (aid, m["name"], ", ".join(m["authors"]), m["licence"], m["page"]))
    print("done: %d fetched, %d already cached -> %s" % (fetched, sum(len(p[4]) for p in plans) - fetched, a.out))


if __name__ == "__main__":
    main()

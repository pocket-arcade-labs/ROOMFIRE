"""
Re-downloads a weapon reference pack's sources from Wikimedia Commons (or any other recorded URL).

    python3 -I docs/art/reference/fetch_refs.py <Pack> <out dir> [--only <id> ...] [--list]

<Pack> is a folder next to this file (for example CorvinAR7) holding sources.json. Each source
records the exact URL that was fetched ("fetch_url": a standard-size Commons thumbnail, a PDF page
render or the original file) and the name it was saved under ("fetched_as"). Only a few images per
pack are committed (resized; "committed_as"); the rest live outside the repository and this script
brings them back, so every measurement in dimensions.json can be checked against its source.

Downloads are data: the script only writes the bytes it receives to <out dir>; nothing is opened
or executed. It is polite to the Wikimedia servers: one request at a time, at least 3 s apart, and
it waits as long as a 429 answer's Retry-After asks. Commons refuses arbitrary thumbnail widths and
rate-limits originals, which is why the recorded URLs are standard thumbnail sizes (1920, 3840).
Standard library only.
"""
import hashlib
import json
import os
import sys
import time
import urllib.error
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
UA = "RoomfireArtReferenceCollector/1.0 (offline art research; low volume)"
GAP_S = 3.0


def fetch(url, tries=12):
    last = 0.0
    for k in range(tries):
        wait = GAP_S - (time.time() - last)
        if wait > 0:
            time.sleep(wait)
        last = time.time()
        req = urllib.request.Request(url, headers={"User-Agent": UA})
        try:
            with urllib.request.urlopen(req, timeout=120) as r:
                return r.read()
        except urllib.error.HTTPError as e:
            if e.code in (429, 503):
                try:
                    ra = float(e.headers.get("Retry-After", "10"))
                except ValueError:
                    ra = 10.0
                time.sleep(ra + 1.0 + k)
                continue
            raise
    raise RuntimeError("gave up after %d tries: %s" % (tries, url))


def main():
    args = sys.argv[1:]
    if len(args) < 2:
        print(__doc__)
        sys.exit(2)
    pack, out = args[0], os.path.abspath(args[1])
    only = set()
    if "--only" in args:
        only = set(a for a in args[args.index("--only") + 1:] if not a.startswith("--"))
    data = json.load(open(os.path.join(HERE, pack, "sources.json")))
    srcs = [s for s in data["sources"] if not only or s["id"] in only]
    if "--list" in args:
        for s in srcs:
            print("%-28s %-14s %s" % (s["id"], s.get("licence", "?"), s.get("fetch_url", "")))
        return
    os.makedirs(out, exist_ok=True)
    bad = 0
    for s in srcs:
        url = s.get("fetch_url")
        if not url:
            continue
        dst = os.path.join(out, s["fetched_as"])
        if os.path.exists(dst):
            print("have", s["fetched_as"])
            continue
        try:
            blob = fetch(url)
        except Exception as e:      # keep going: one missing source should not stop the rest
            print("FAILED", s["id"], e)
            bad += 1
            continue
        with open(dst, "wb") as f:
            f.write(blob)
        sha = hashlib.sha256(blob).hexdigest()
        rec = s.get("sha256")
        note = "" if not rec or sha == rec else "  (sha256 differs from the recorded one: Commons re-rendered the thumbnail or the file changed)"
        print("got ", s["fetched_as"], len(blob), "bytes" + note)
    sys.exit(1 if bad else 0)


if __name__ == "__main__":
    main()

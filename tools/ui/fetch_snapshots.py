#!/usr/bin/env python3
"""Pull the UI v2 snapshot PNGs out of a CI job log.

The PlayMode test UiV2SnapshotTests renders every page of Resources/UI/v2/Gallery.uxml with UI
Toolkit at 2340x1080 and 1334x750 and prints each PNG (and one element-tree dump) to the Unity log
as base64 between markers:

    RFSNAP1 BEGIN gallery_lobby_2340x1080.png <base64 length> <byte count>
    RFSNAP1 0001 <8000 base64 characters>
    ...
    RFSNAP1 END gallery_lobby_2340x1080.png

GitHub keeps that log with the job ("Unity EditMode + PlayMode" in ci.yml). This script reads it,
checks every chunk is there and in order, and writes the files.

Usage:
  python3 tools/ui/fetch_snapshots.py --job <job id> [--out DIR]     # gh api .../actions/jobs/<id>/logs
  python3 tools/ui/fetch_snapshots.py --run <run id> [--out DIR]     # finds the Unity test job in the run
  python3 tools/ui/fetch_snapshots.py --log job.log [--out DIR]      # a log you already downloaded
  python3 tools/ui/fetch_snapshots.py --self-test

Compare the PNGs with tools/ui/uxml_preview.py output of the same pages (same file names), and the
tree dump with `uxml_preview.py --dump-tree`.
"""
import argparse
import base64
import json
import os
import re
import subprocess
import sys

MARKER = "RFSNAP1"
DEFAULT_REPO = "pocket-arcade-labs/ROOMFIRE"
JOB_NAME = "Unity EditMode + PlayMode"
LINE = re.compile(MARKER + r" (BEGIN|END|DONE|\d{4}) ?(.*)$")


class SnapshotError(Exception):
    pass


def parse(lines):
    """Returns ({file name: bytes}, [problems]). The last complete copy of a file wins."""
    files, problems = {}, []
    cur = None
    for raw in lines:
        m = LINE.search(raw.rstrip("\r\n"))
        if not m:
            continue
        tag, rest = m.group(1), m.group(2).strip()
        if tag == "BEGIN":
            if cur:
                problems.append(f"{cur['name']}: no END before the next BEGIN")
            parts = rest.split()
            if len(parts) != 3 or not parts[1].isdigit() or not parts[2].isdigit():
                problems.append(f"bad BEGIN line: {rest!r}")
                cur = None
                continue
            cur = {"name": parts[0], "b64len": int(parts[1]), "size": int(parts[2]), "chunks": [], "next": 1}
        elif tag == "END":
            if not cur or rest != cur["name"]:
                problems.append(f"END without its BEGIN: {rest!r}")
                cur = None
                continue
            data = "".join(cur["chunks"])
            if len(data) != cur["b64len"]:
                problems.append(f"{cur['name']}: {len(data)} base64 characters, expected {cur['b64len']} (log cut?)")
            else:
                blob = base64.b64decode(data, validate=True)
                if len(blob) != cur["size"]:
                    problems.append(f"{cur['name']}: {len(blob)} bytes, expected {cur['size']}")
                else:
                    files[cur["name"]] = blob
            cur = None
        elif tag == "DONE":
            continue
        else:
            if not cur:
                continue
            n = int(tag)
            if n != cur["next"]:
                problems.append(f"{cur['name']}: chunk {n} where {cur['next']} was expected")
                cur["next"] = n
            cur["chunks"].append(rest)
            cur["next"] += 1
    if cur:
        problems.append(f"{cur['name']}: the log ends before its END line")
    return files, problems


def gh(*args):
    try:
        out = subprocess.run(["gh", *args], capture_output=True, check=True)
    except FileNotFoundError:
        raise SnapshotError("the gh CLI is not installed")
    except subprocess.CalledProcessError as e:
        raise SnapshotError(f"gh {' '.join(args)} failed: {e.stderr.decode(errors='replace').strip()}")
    return out.stdout


def job_log(repo, job):
    return gh("api", f"repos/{repo}/actions/jobs/{job}/logs").decode("utf-8", errors="replace")


def find_job(repo, run):
    data = json.loads(gh("api", f"repos/{repo}/actions/runs/{run}/jobs?per_page=100"))
    for j in data.get("jobs", []):
        if j.get("name") == JOB_NAME:
            return j["id"]
    names = ", ".join(j.get("name", "?") for j in data.get("jobs", []))
    raise SnapshotError(f"run {run} has no job named {JOB_NAME!r} (jobs: {names})")


def write(files, out):
    os.makedirs(out, exist_ok=True)
    for name, blob in sorted(files.items()):
        if os.path.basename(name) != name or not re.fullmatch(r"[A-Za-z0-9_.-]+", name):
            raise SnapshotError(f"refusing to write a file named {name!r}")
        with open(os.path.join(out, name), "wb") as fh:
            fh.write(blob)
        print(f"  {name}  {len(blob):,} bytes")


def self_test():
    import random
    import zlib
    rnd = random.Random(7)
    blobs = {
        "gallery_tree.txt": "VisualElement.rf-v2.rf-gal\n  Label \"\u05e9\u05dc\u05d5\u05dd\"\n".encode("utf-8"),
        "gallery_actions_2340x1080.png": b"\x89PNG\r\n\x1a\n" + zlib.compress(bytes(rnd.randrange(256) for _ in range(30000))),
        "gallery_icons_1334x750.png": b"\x89PNG\r\n\x1a\n" + bytes(rnd.randrange(256) for _ in range(9)),
    }
    lines = ["2026-12-18T20:00:00.0000000Z Unity log noise"]
    for name, blob in blobs.items():
        b64 = base64.b64encode(blob).decode()
        lines.append(f"2026-12-18T20:00:01.0000000Z {MARKER} BEGIN {name} {len(b64)} {len(blob)}")
        for k in range(0, len(b64), 8000):
            lines.append(f"2026-12-18T20:00:01.0000000Z {MARKER} {k // 8000 + 1:04d} {b64[k:k + 8000]}")
        lines.append(f"2026-12-18T20:00:02.0000000Z {MARKER} END {name}")
    lines.append(f"{MARKER} DONE 2 rendered")
    files, problems = parse(lines)
    assert not problems, problems
    assert files == blobs, sorted(files)
    # A cut log and a dropped chunk are reported, not written.
    cut = [ln for ln in lines if f"{MARKER} 0002" not in ln]
    files, problems = parse(cut)
    assert "gallery_actions_2340x1080.png" not in files and any("expected" in p for p in problems), problems
    files, problems = parse(lines[:-3])
    assert any("ends before" in p for p in problems), problems
    print("fetch_snapshots self-test ok")
    return 0


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    src = ap.add_mutually_exclusive_group(required=True)
    src.add_argument("--job", help="GitHub Actions job id")
    src.add_argument("--run", help="GitHub Actions run id (the Unity test job is found by name)")
    src.add_argument("--log", help="a job log already on disk")
    src.add_argument("--self-test", action="store_true")
    ap.add_argument("--repo", default=DEFAULT_REPO)
    ap.add_argument("--out", default=os.path.join("Temp", "ui_snapshots"))
    a = ap.parse_args()
    if a.self_test:
        return self_test()
    try:
        if a.log:
            with open(a.log, encoding="utf-8", errors="replace") as fh:
                text = fh.read()
        else:
            job = a.job or find_job(a.repo, a.run)
            print(f"job {job}")
            text = job_log(a.repo, job)
        files, problems = parse(text.splitlines())
        if files:
            print(f"{len(files)} files -> {a.out}")
            write(files, a.out)
    except SnapshotError as e:
        print(f"fetch_snapshots: {e}", file=sys.stderr)
        return 2
    for p in problems:
        print(f"problem: {p}", file=sys.stderr)
    if not files:
        print(f"fetch_snapshots: no {MARKER} snapshots in the log (did the PlayMode job run?)", file=sys.stderr)
        return 1
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())

#!/usr/bin/env python3
"""The store texts in docs/store/listing.md fit the stores: every "## name (N)" is followed by a block of at
most N characters. Run by repo_checks.py. Exit code 1 when one is too long, empty or missing."""
import os
import re
import sys

FILE = os.path.join(os.path.dirname(__file__), "..", "..", "docs", "store", "listing.md")
WANTED = 6


def problems():
    text = open(FILE, encoding="utf-8").read()
    found = re.findall(r"^## (.+?) \((\d+)\)\n```\n(.*?)\n```$", text, re.M | re.S)
    out = [f"docs/store/listing.md: {len(found)} texts with a limit, expected {WANTED}"] if len(found) != WANTED else []
    for name, limit, body in found:
        if not body.strip() or len(body) > int(limit):
            out.append(f"docs/store/listing.md: {name} has {len(body)} characters, the store takes 1 to {limit}")
    return out


if __name__ == "__main__":
    bad = problems()
    print("\n".join(bad) or "store texts: ok")
    sys.exit(1 if bad else 0)

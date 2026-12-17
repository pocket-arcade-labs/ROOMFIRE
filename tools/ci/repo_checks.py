#!/usr/bin/env python3
"""Repository guard rails for ROOMFIRE (run in CI on every push).

Checks:
  1. No secret or signing files are tracked (keystores, certificates, .env, Unity licenses).
  2. LICENSE is All Rights Reserved.
  3. No real firearm manufacturer names in code, data or UI (weapons are original designs).
  4. No emoji in UI files (spec section 9).
  5. With --release: no asset or reference marked PLACEHOLDER (art bar, DECISIONS.md #8).

Exit code 1 on any failure.
"""
import argparse
import re
import subprocess
import sys

FORBIDDEN_FILE_PATTERNS = [
    r"(^|/)\.env(\.|$)",
    r"\.(keystore|jks|p12|cer|mobileprovision|provisionprofile|ulf|p8|pem|key)$",
    r"(^|/)google-services\.json$",
    r"(^|/)GoogleService-Info\.plist$",
    r"(^|/)Unity_lic",
]

# Real-world manufacturers and trademarked model names. Weapons are modelled on real types
# (DECISIONS 41) but nothing that ships may carry a maker's name, model name or marking.
TRADEMARKS = [
    "glock", "beretta", "colt", "sig sauer", "sig-sauer", "heckler", "h&k", "kalashnikov",
    "remington", "mossberg", "benelli", "smith & wesson", "smith and wesson", "ruger",
    "fn herstal", "steyr", "walther", "barrett", "springfield armory", "kriss", "magpul",
    "izhmash", "taurus", "daniel defense", "desert eagle", "uzi", "ak-47", "ak47", "m4a1",
    "mp5", "aug a3", "scar-h", "scar-l",
]
TRADEMARK_SCAN_EXT = (".cs", ".uxml", ".uss", ".json", ".asset", ".prefab", ".md", ".txt")
TRADEMARK_ALLOW_FILES = {"tools/ci/repo_checks.py", "docs/DECISIONS.md"}
# Reference material and offline art tools name the real firearm they were measured from;
# none of it is built into the game.
TRADEMARK_ALLOW_PREFIXES = ("docs/art/reference/", "tools/art/", "docs/research/")

EMOJI = re.compile(
    "[\U0001F300-\U0001FAFF\U00002600-\U000027BF\U0001F000-\U0001F2FF\U0001F900-\U0001F9FF]"
)
UI_EXT = (".uxml", ".uss", ".cs")


def tracked_files():
    out = subprocess.run(["git", "ls-files"], capture_output=True, text=True, check=True).stdout
    return [f for f in out.splitlines() if f]


def read_text(path):
    try:
        with open(path, "r", encoding="utf-8") as fh:
            return fh.read()
    except (UnicodeDecodeError, FileNotFoundError, IsADirectoryError):
        return None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--release", action="store_true", help="also fail on PLACEHOLDER art")
    args = ap.parse_args()

    errors = []
    files = tracked_files()

    for f in files:
        for pat in FORBIDDEN_FILE_PATTERNS:
            if re.search(pat, f, re.IGNORECASE):
                errors.append(f"secret/signing file is tracked: {f}")

    lic = read_text("LICENSE") or ""
    if "All Rights Reserved" not in lic:
        errors.append("LICENSE must state All Rights Reserved")

    for f in files:
        if f in TRADEMARK_ALLOW_FILES or f.startswith(TRADEMARK_ALLOW_PREFIXES) or not f.endswith(TRADEMARK_SCAN_EXT):
            continue
        text = read_text(f)
        if text is None:
            continue
        low = text.lower()
        for tm in TRADEMARKS:
            if re.search(r"(?<![a-z0-9])" + re.escape(tm) + r"(?![a-z0-9])", low):
                errors.append(f"real manufacturer/trademark '{tm}' in {f}")

    for f in files:
        if not f.endswith(UI_EXT) or "/UI/" not in f:
            continue
        text = read_text(f)
        if text and EMOJI.search(text):
            errors.append(f"emoji in UI file {f}")

    if args.release:
        for f in files:
            if "PLACEHOLDER" in f.upper():
                errors.append(f"placeholder asset still tracked for release: {f}")
            elif f.endswith((".unity", ".prefab", ".asset", ".cs")):
                text = read_text(f)
                if text and "PLACEHOLDER_ART" in text and not f.endswith("repo_checks.py"):
                    errors.append(f"release references placeholder art: {f}")

    if errors:
        for e in errors:
            print(f"::error::{e}")
        print(f"{len(errors)} problem(s) found")
        return 1
    print(f"repo checks passed ({len(files)} files)")
    return 0


if __name__ == "__main__":
    sys.exit(main())

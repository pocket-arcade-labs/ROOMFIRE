#!/usr/bin/env python3
"""What Google Play checks in an Android build of ROOMFIRE, checked here first (run in build.yml).

  1. Every 64-bit library works on phones with 16 KB memory pages: its segments are aligned to 16 KB and,
     where the APK keeps it uncompressed, so is its place in the file.
  2. The app targets Android 16 (API 36) or later, and is not debuggable. It says it is a game: with that
     target Android ignores any other app's landscape lock on tablets and foldables.
  3. The app asks only for the permissions the store forms explain (docs/store/forms.md). A library that
     brings another one fails here, so the forms and the privacy policy never fall behind the build.
  4. It does not require ARCore's depth: Google Play would hide the game from every phone without it, and
     the game plays without it (DECISIONS 154).

An AAB's manifest is in another format, so of an AAB only the libraries are checked here. phone.yml makes an APK out of
it, as Google does, and checks that one whole.
No tools and no packages needed. Usage: store_checks.py <build folder or file>. Exit code 1 on any failure.
"""
import glob
import os
import struct
import sys
import zipfile

PAGE = 16384
TARGET = 36
ANDROID = "http://schemas.android.com/apk/res/android"
PERMISSIONS = {
    "android.permission.CAMERA": "the room, through ARCore",
    "android.permission.RECORD_AUDIO": "the player's voice in a full-match video, asked for when such a match begins",
    "android.permission.MODIFY_AUDIO_SETTINGS": "the engine, with the microphone; granted without a question",
    "android.permission.BLUETOOTH": "the engine, with the microphone: a voice through a wireless headset; granted without a question",
    "android.permission.VIBRATE": "shots, hits and reloads",
    "android.permission.INTERNET": "the phones in the room to each other; ARCore and ML Kit to Google",
    "android.permission.ACCESS_NETWORK_STATE": "which network the room's phones are on; whether there is one, for the same two",
    "android.permission.WAKE_LOCK": "the Wi-Fi does not sleep while a room is open; granted without a question",
    "com.pocketarcade.roomfire.DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION": "AndroidX, inside the app only",
}

OPTIONAL = {"com.google.ar.core.depth"}


def libraries(path):
    """(name, smallest segment alignment, place in the file or None when compressed) of each 64-bit library."""
    with zipfile.ZipFile(path) as z, open(path, "rb") as f:
        for i in z.infolist():
            if not i.filename.endswith(".so") or ("/arm64-v8a/" not in "/" + i.filename and "/x86_64/" not in "/" + i.filename):
                continue
            f.seek(i.header_offset + 26)
            name, extra = struct.unpack("<HH", f.read(4))
            start = i.header_offset + 30 + name + extra
            d = z.read(i)
            if d[:5] != b"\x7fELF\x02":
                continue
            table, = struct.unpack_from("<Q", d, 32)
            size, count = struct.unpack_from("<HH", d, 54)
            loads = [struct.unpack_from("<Q", d, table + k * size + 48)[0] for k in range(count)
                     if struct.unpack_from("<I", d, table + k * size)[0] == 1]
            yield i.filename, min(loads or [0]), None if i.compress_type else start


def strings(d, at):
    """The string pool of a binary XML file."""
    count, _, flags, first = struct.unpack_from("<4I", d, at + 8)
    out = []
    for k in range(count):
        p = at + first + struct.unpack_from("<I", d, at + 28 + 4 * k)[0]
        if flags & 0x100:  # UTF-8: characters, then bytes, each in one or two bytes
            p += 2 if d[p] & 0x80 else 1
            n = d[p]
            p += 1
            if n & 0x80:
                n = (n & 0x7F) << 8 | d[p]
                p += 1
            out.append(d[p:p + n].decode("utf-8", "replace"))
        else:
            n, = struct.unpack_from("<H", d, p)
            p += 2
            if n & 0x8000:
                n = (n & 0x7FFF) << 16 | struct.unpack_from("<H", d, p)[0]
                p += 2
            out.append(d[p:p + 2 * n].decode("utf-16-le", "replace"))
    return out


def elements(d):
    """(tag, {attribute: value}) for each element of a binary AndroidManifest.xml, in order."""
    pool, at = [], struct.unpack_from("<H", d, 2)[0]
    while at + 8 <= len(d):
        kind, head, size = struct.unpack_from("<HHI", d, at)
        if size < 8:
            break
        if kind == 0x0001:
            pool = strings(d, at)
        elif kind == 0x0102:
            e = at + head
            tag, first, each, count = struct.unpack_from("<4xIHHH", d, e)
            got = {}
            for k in range(count):
                _, name, raw, _, _, form, value = struct.unpack_from("<IIIHBBI", d, e + first + k * each)
                got[pool[name]] = pool[raw] if raw != 0xFFFFFFFF else (value != 0 if form == 0x12 else pool[value] if form == 0x03 else value)
            yield pool[tag], got
        at += size


def check(path):
    bad = []
    print(f"== {os.path.basename(path)} ({os.path.getsize(path) / 1e6:.0f} MB)")
    for name, align, start in sorted(libraries(path)):
        ok = align >= PAGE and align % PAGE == 0 and (start is None or start % PAGE == 0 or path.endswith(".aab"))
        print(f"  {'ok  ' if ok else 'FAIL'} {name}: segments {align}, {'compressed' if start is None else 'at +' + str(start % PAGE)}")
        if not ok:
            bad.append(f"{name} does not work on phones with 16 KB pages")
    if path.endswith(".aab"):
        print("  the manifest of an AAB is not read here, but in the APK that phone.yml makes out of it")
        return bad
    with zipfile.ZipFile(path) as z:
        parts = list(elements(z.read("AndroidManifest.xml")))
    for tag, a in parts:
        if tag == "uses-sdk":
            print(f"  runs from API {a.get('minSdkVersion')}, targets API {a.get('targetSdkVersion')}")
            if not isinstance(a.get("targetSdkVersion"), int) or a["targetSdkVersion"] < TARGET:
                bad.append(f"targets API {a.get('targetSdkVersion')}; Google Play takes {TARGET} or later")
        elif tag == "application":
            print("  application: " + ", ".join(f"{k} {a[k]}" for k in ("debuggable", "allowBackup", "isGame", "appCategory", "enableOnBackInvokedCallback") if k in a))
            if a.get("debuggable") is True:
                bad.append("the app is debuggable")
            if a.get("appCategory") not in (0, "game"):
                bad.append(f"appCategory is {a.get('appCategory')}, not game: Android 16 would turn it to portrait on large screens")
        elif tag == "activity" and "resizeableActivity" in a:
            print(f"  {a.get('name')}: resizeableActivity {a['resizeableActivity']}")
            if a["resizeableActivity"] is False:
                bad.append("the window has one size: unfolded phones and tablets would show the game in a phone's frame")
        elif tag == "uses-feature" and a.get("name"):
            needed = a.get("required", True) is True
            print(f"  feature {a['name']}: {'required' if needed else 'optional'}")
            if needed and a["name"] in OPTIONAL:
                bad.append(f"requires {a['name']}: Google Play would hide the game from phones without it")
    for p in sorted({a.get("name", "?") for tag, a in parts if tag.startswith("uses-permission")}):
        print(f"  permission {p}: {PERMISSIONS.get(p, 'NOT EXPLAINED')}")
        if p not in PERMISSIONS:
            bad.append(f"asks for {p}, which docs/store/forms.md does not explain")
    return bad


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    where = sys.argv[1]
    files = [where] if os.path.isfile(where) else sorted(glob.glob(os.path.join(where, "**", "*.a[pa][kb]"), recursive=True))
    if not files:
        sys.exit(f"No APK or AAB in {where}")
    bad = [b for f in files for b in check(f)]
    for b in bad:
        print(f"::error::{b}")
    print("store checks: " + ("FAILED" if bad else "passed"))
    sys.exit(1 if bad else 0)


if __name__ == "__main__":
    main()

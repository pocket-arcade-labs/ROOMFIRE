#!/usr/bin/env python3
"""Starts the game's APK on a virtual Android phone and walks through its first screens (phone.yml, DECISIONS 161).

The Unity tests play the game inside the editor. This starts the very APK a player installs: the built code,
the packed files, the Android side. The phone has no AR, so the room itself can not be tested here. It fails when
the app does not install or start, closes by itself, reports a failed start-up step, or shows an empty screen.

Every picture goes to the job's log, as the test pictures do; tools/ui/fetch_snapshots.py --job <id> gets them out.
Usage: virtual_phone.py <apk>, with adb on the path and one phone attached. No packages needed.
"""
import base64
import re
import struct
import subprocess
import sys
import time

PACKAGE = "com.pocketarcade.roomfire"
ACTIVITY = PACKAGE + "/com.unity3d.player.UnityPlayerGameActivity"
STARTED = "Boot report after start-up"
FATAL = re.compile(r"FATAL EXCEPTION|Fatal signal|\*\*\* \*\*\* \*\*\*|CHECK failed|Force finishing activity")
CHUNK = 8000


class Failed(Exception):
    pass


def adb(*args, timeout=180):
    return subprocess.run(["adb", *args], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=timeout).stdout


def shell(*args):
    return adb("shell", *args).decode("utf-8", "replace").strip()


def log(*filters):
    return adb("logcat", "-d", "-v", "time", *filters).decode("utf-8", "replace")


def picture(name):
    """The screen as a PNG, into the log in the test pictures' format; returns how much of it is light."""
    png = adb("exec-out", "screencap", "-p")
    text = base64.b64encode(png).decode()
    print(f"RFSNAP1 BEGIN {name}.png {len(text)} {len(png)}")
    for n, at in enumerate(range(0, len(text), CHUNK), 1):
        print(f"RFSNAP1 {n:04d} {text[at:at + CHUNK]}")
    print(f"RFSNAP1 END {name}.png")
    raw = adb("exec-out", "screencap")
    w, h = struct.unpack_from("<II", raw)
    px = raw[len(raw) - w * h * 4:]
    lums = [(px[i] * 2 + px[i + 1] * 5 + px[i + 2]) >> 3 for y in range(0, h, 4) for i in range(y * w * 4, (y + 1) * w * 4, 16)]
    light = sum(v > 140 for v in lums) / len(lums)
    print(f"{name}: {w}x{h}, light {light:.2%}, darkest {min(lums)}, lightest {max(lums)}", flush=True)
    return light


def size():
    w, h = map(int, re.search(r"(\d+)x(\d+)", shell("wm", "size").splitlines()[-1]).groups())
    return max(w, h), min(w, h)


def tap(x, y, wait):
    """A place on the screen, in parts of its width and height (landscape)."""
    w, h = size()
    shell("input", "tap", str(int(x * w)), str(int(y * h)))
    time.sleep(wait)


def alive(pid, when):
    now = shell("pidof", PACKAGE)
    if now != pid:
        raise Failed(f"the game closed by itself {when} (process {pid}, now {now or 'none'})")


def start(*extra):
    """Starts the game and waits for its own start-up report; returns the process and the report."""
    shell("am", "force-stop", PACKAGE)
    adb("logcat", "-c")
    print(shell("am", "start", "-W", "-n", ACTIVITY, *extra), flush=True)
    t0, pid = time.time(), ""
    while time.time() - t0 < 240:
        time.sleep(3)
        now = shell("pidof", PACKAGE)
        pid = pid or now
        unity = log("-s", "Unity")
        if STARTED in unity:
            print(f"start-up report after {time.time() - t0:.0f} s", flush=True)
            time.sleep(4)
            return pid, log("-s", "Unity").split(STARTED, 1)[1]
        if pid and now != pid:
            print(f"== everything process {pid} said\n" + "\n".join(line[-260:] for line in log("--pid=" + pid).splitlines()[-70:]), flush=True)
            raise Failed("the game closed by itself while it started")
    raise Failed("no start-up report in 240 seconds")


def walk(pid, report):
    print("== the game's own start-up report")
    print("\n".join(line[-200:] for line in report.splitlines()[:40]), flush=True)
    if picture("phone_1_first") < 0.004:
        raise Failed("the first screen is empty")
    alive(pid, "on the first screen")
    tap(0.905, 0.562, 1.5)  # DON'T RECORD
    tap(0.87, 0.868, 4)     # I UNDERSTAND
    picture("phone_2_home")
    alive(pid, "after the safety screen")
    tap(0.755, 0.823, 15)   # CAM MODE
    picture("phone_3_cam")
    alive(pid, "in Cam Mode")
    shell("input", "keyevent", "KEYCODE_BACK")
    time.sleep(3)
    picture("phone_4_back")
    alive(pid, "after the back button")


def main():
    print("phone:", shell("getprop", "ro.build.fingerprint"), "abis:", shell("getprop", "ro.product.cpu.abilist"), "size:", size(), flush=True)
    done = adb("install", "-r", "-g", sys.argv[1], timeout=600).decode("utf-8", "replace").strip()
    print("install:", done[-300:], flush=True)
    try:
        if "Success" not in done:
            raise Failed("the APK does not install")
        shell("settings", "put", "secure", "immersive_mode_confirmations", "confirmed")
        try:
            pid, report = start()
        except Failed as e:
            print(f"!! {e}. Once more, on the older graphics", flush=True)
            show_log()
            picture("phone_0_vulkan")
            pid, report = start("-e", "unity", "-force-gles30")
        walk(pid, report)
        fatal = [line for line in log().splitlines() if FATAL.search(line)]
        if fatal:
            raise Failed("the log has a crash: " + fatal[0][-200:])
        print("OK: the game starts and its first screens work")
    except Failed as e:
        show_log()
        print(f"::error::{e}")
        return 1
    return 0


def show_log():
    print("== crash log\n" + "\n".join(line[-240:] for line in adb("logcat", "-d", "-b", "crash").decode("utf-8", "replace").splitlines()[-60:]))
    print("== the engine's log\n" + "\n".join(line[-240:] for line in log("Unity:V", "*:S").splitlines()[-90:]))
    print("== everyone's errors\n" + "\n".join(line[-240:] for line in log("*:E").splitlines()[-60:]), flush=True)


if __name__ == "__main__":
    sys.exit(main())

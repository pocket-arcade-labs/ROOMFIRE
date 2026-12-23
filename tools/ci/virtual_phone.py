#!/usr/bin/env python3
"""Starts the game's APK on a virtual Android phone and walks through its first screens (phone.yml, DECISIONS 161).

The Unity tests play the game inside the editor. This starts the very APK a player installs: the built code,
the packed files, the Android side, and a GPU that offers no more than Vulkan promises. The phone has no AR, so
the room itself can not be tested here. It fails when the app does not install or start, closes by itself, logs
any error, or when a press leads to no new screen.

Every picture goes to the job's log, as the test pictures do; tools/ui/fetch_snapshots.py --job <id> gets them out.
Usage: virtual_phone.py <apk> [vulkan|gles30], with adb on the path and one phone attached. No packages needed.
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
GRAPHICS = re.compile(r"vulkan|opengl|renderer|graphics|gpu", re.I)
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
    """The screen as a PNG, into the log in the test pictures' format; returns its brightness, one pixel in 16."""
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
    print(f"{name}: {w}x{h}, light {sum(v > 140 for v in lums) / len(lums):.2%}, darkest {min(lums)}, lightest {max(lums)}", flush=True)
    return lums


def changed(before, after, what):
    """A press must lead somewhere: the share of the screen that is not what it was."""
    share = sum(abs(a - b) > 16 for a, b in zip(before, after)) / len(after)
    print(f"{what}: {share:.1%} of the screen changed", flush=True)
    return [] if share > 0.02 else [f"{what}: the screen stayed as it was"]


def gpu():
    """What the phone's GPU offers; a sample count that is not in the list makes a black screen (DECISIONS 161)."""
    text = shell("cmd", "gpu", "vkjson")
    found = re.findall(r'"(deviceName|framebufferColorSampleCounts|framebufferDepthSampleCounts)"\s*:\s*("[^"]*"|\d+)', text)
    print("gpu:", ", ".join(f"{k} {v}" for k, v in found) or text[:200], flush=True)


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


def start(graphics):
    """Starts the game and waits for its own start-up report; returns the process and the report."""
    adb("logcat", "-G", "8M")
    adb("logcat", "-c")
    print(shell("am", "start", "-W", "-n", ACTIVITY, "-e", "unity", "-force-" + graphics), flush=True)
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
    """Through the first screens; returns what was wrong, so that every picture is taken all the same."""
    print("== the game's own start-up report")
    print("\n".join(line[-200:] for line in report.splitlines()[:40]), flush=True)
    first = picture("phone_1_first")
    alive(pid, "on the first screen")
    tap(0.905, 0.562, 1.5)  # DON'T RECORD
    tap(0.87, 0.868, 4)     # I UNDERSTAND
    home = picture("phone_2_home")
    alive(pid, "after the safety screen")
    tap(0.755, 0.823, 15)   # CAM MODE
    cam = picture("phone_3_cam")
    alive(pid, "in Cam Mode")
    shell("input", "keyevent", "KEYCODE_BACK")
    time.sleep(3)
    picture("phone_4_back")
    alive(pid, "after the back button")
    return changed(first, home, "I UNDERSTAND") + changed(home, cam, "CAM MODE") + errors()


def errors():
    """Every error the engine logged, each once with its count. A build that is right logs none."""
    lines = [line.split("): ", 1)[-1] for line in log("Unity:E", "*:S").splitlines() if "): " in line]
    kinds = {}
    for line in lines:
        if line.strip() and not line.startswith("["):
            kinds[line] = kinds.get(line, 0) + 1
    for line, n in list(kinds.items())[:20]:
        print(f"error, {n} times: {line[:240]}")
    return [f"the game logged {len(kinds)} different errors, first: {next(iter(kinds))[:160]}"] if kinds else []


def main():
    print("phone:", shell("getprop", "ro.build.fingerprint"), "abis:", shell("getprop", "ro.product.cpu.abilist"), "size:", size(), flush=True)
    done = adb("install", "-r", "-g", sys.argv[1], timeout=600).decode("utf-8", "replace").strip()
    print("install:", done[-300:], flush=True)
    try:
        if "Success" not in done:
            raise Failed("the APK does not install")
        shell("settings", "put", "secure", "immersive_mode_confirmations", "confirmed")
        gpu()
        pid, report = start(sys.argv[2] if len(sys.argv) > 2 else "vulkan")
        print("== the engine on the graphics\n" + "\n".join(
            line[-200:] for line in log("-s", "Unity").splitlines() if GRAPHICS.search(line))[:3000], flush=True)
        wrong = walk(pid, report)
        wrong += ["the log has a crash: " + line[-200:] for line in log().splitlines() if FATAL.search(line)][:1]
        if wrong:
            raise Failed("; ".join(wrong))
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

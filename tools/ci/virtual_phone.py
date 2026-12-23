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
FRAME = re.compile(r"^\s*(at )?[\w.<>`/+|]+[:.][\w.<>`|]+\s*\(.*\)|^\[ line|^\(Filename")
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


def changed(before, after):
    """How much of the screen is not what it was."""
    return sum(abs(a - b) > 16 for a, b in zip(before, after)) / len(after)


def gpu():
    """What the phone's GPU offers; a sample count that is not in the list makes a black screen (DECISIONS 161)."""
    text = shell("cmd", "gpu", "vkjson")
    found = re.findall(r'"(deviceName|framebufferColorSampleCounts|framebufferDepthSampleCounts)"\s*:\s*("[^"]*"|\d+)', text)
    print("gpu:", ", ".join(f"{k} {v}" for k, v in found) or text[:200], flush=True)


def size():
    w, h = map(int, re.search(r"(\d+)x(\d+)", shell("wm", "size").splitlines()[-1]).groups())
    return max(w, h), min(w, h)


def hole():
    """The strips the camera hole keeps free on the left and the right, in parts of the width."""
    w, _ = size()
    for left, top, right, _ in re.findall(r"insets=Rect\((\d+), (\d+) - (\d+), (\d+)\)", shell("dumpsys", "window", "displays")):
        if top == "0" and (left != "0" or right != "0"):
            return int(left) / w, int(right) / w
    return 0.0, 0.0


EDGE = 0.018  # the grid's own margin


def press(x, y, sides=(0.0, 0.0), held=500):
    """A finger on a place of the menu pictures, in parts of their width and height. Those have no camera hole; here
    the strip beside it stays free and everything moves in. Held like a real press: "input tap" goes down and up
    within one frame of this slow GPU."""
    w, h = size()
    x = EDGE + sides[0] + (x - EDGE) * (1 - 2 * EDGE - sum(sides)) / (1 - 2 * EDGE)
    at = [str(int(x * w)), str(int(y * h))]
    shell("input", "swipe", *at, *at, str(held))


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
    while time.time() - t0 < 300:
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
    raise Failed("no start-up report in 300 seconds")


# What to press, where, and the picture it should lead to (none: part of the next step). The places are those of
# the menu pictures of the engine tests, which are drawn in this phone's shape.
WALK = [
    ("I UNDERSTAND", 0.870, 0.868, "home"),
    ("the settings button", 0.958, 0.088, "settings"),
    ("the way back", 0.042, 0.090, "home_again"),
    ("CHANGE WEAPON", 0.411, 0.257, "armoury"),
    ("TALLOW DMR", 0.085, 0.700, "armoury_other"),
    ("EQUIP", 0.867, 0.868, "home_other"),
    ("PLAY WITH FRIENDS", 0.755, 0.290, "friends"),
    ("HOST A ROOM", 0.255, 0.562, "lobby"),
    ("CHANGE MODE", 0.843, 0.375, "modes"),
    ("FREE FOR ALL", 0.230, 0.310, None),
    ("USE THIS MODE", 0.866, 0.868, "lobby_other"),
    ("BACK", None, None, "leave"),
    ("LEAVE", 0.600, 0.590, None),
    ("BACK", None, None, "home_after"),
    ("CAM MODE", 0.755, 0.823, "cam"),
]


def walk(pid, report):
    """Through the menus and into Cam Mode; returns what was wrong, so that every picture is taken all the same."""
    print("== the game's own start-up report")
    print("\n".join(line.split("): ", 1)[-1][:200] for line in report.splitlines()[:24]), flush=True)
    for line in [line for line in log("-s", "Unity", "vulkan").splitlines() if "ulkan" in line][:6]:
        print(line[-220:])
    sides = hole()
    print("the camera hole's strips:", sides, flush=True)
    wrong, last = [], picture("phone_01_first")

    # The first screen asks whether to record before it lets anyone on. The answer lights the way on, so where a
    # taller list has pushed the question down it is looked for, from the end of the list up.
    shell("input", "swipe", "1000", "700", "1000", "250", "600")
    time.sleep(2)
    for y in (0.60, 0.56, 0.64, 0.52):
        press(0.905, y, sides)
        time.sleep(2)
        now = picture(f"phone_01_answer_{y * 100:.0f}")
        share, last = changed(last, now), now
        print(f"DON'T RECORD at {y}: {share:.1%} of the screen changed", flush=True)
        if share >= 0.02:
            break
    else:
        wrong.append("DON'T RECORD is not where it should be")

    for n, (what, x, y, to) in enumerate(WALK, 2):
        if x is None:
            shell("input", "keyevent", "KEYCODE_BACK")
        else:
            press(x, y, sides)
        time.sleep(3 if to else 1.5)
        alive(pid, "after " + what)
        if not to:
            continue
        now = picture(f"phone_{n:02d}_{to}")
        share = changed(last, now)
        print(f"{what}: {share:.1%} of the screen changed", flush=True)
        if share < 0.02:
            wrong.append(f"{what} leads nowhere")
        last = now
    return wrong + errors()


def errors():
    """Every error the engine logged, each once with its count. A build that is right logs none."""
    lines = [line.split("): ", 1)[-1] for line in log("Unity:E", "*:S").splitlines() if "): " in line]
    kinds = {}
    for line in lines:
        if line.strip() and not FRAME.search(line):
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

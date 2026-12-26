#!/usr/bin/env python3
"""Starts the game's APK on a virtual Android phone and walks through it (phone.yml, DECISIONS 161, 162, 167 and 175 to 178).

The Unity tests play the game inside the editor. This starts the very APK a player installs: the built code,
the packed files, the Android side, a GPU that offers no more than it must, a screen with a camera hole, the phone's
own video encoder. There is no AR service, so the room itself can not be tested here; what the game says then, can.
The virtual room (DECISIONS 206) needs none: it opens first, and a thumb walks through it. After that the modes open
without a room, which only a test build started with WITHOUT_AR does.
It fails when the app does not install or start, closes by itself, logs an error, leaves for another app, writes no
clip or no recap, or when a press leads nowhere.
With STORE=true in the environment the APK is what players get, and without Google's AR service only the virtual room may open.

Every picture goes to the job's log, as the test pictures do; tools/ui/fetch_snapshots.py --job <id> gets them out.
Usage: virtual_phone.py <apk>, with adb on the path and one phone attached. No packages needed.
"""
import base64
import os
import re
import struct
import subprocess
import sys
import time

PACKAGE = "com.pocketarcade.roomfire"
ACTIVITY = PACKAGE + "/com.unity3d.player.UnityPlayerGameActivity"
WITHOUT_AR = ("--ez", "roomfire.without_ar", "true")  # StartedWith.WithoutAr
STORE = os.environ.get("STORE") == "true"
ONLY = os.environ.get("ONLY", "")  # a part of the walk: "clips", "away" or "name"
# The phone's own apps that come over the game: its share sheet, its keyboard, and the one that asks for the microphone.
SHEET, TYPES = "com.android.intentresolver", "com.google.android.inputmethod.latin"
ASKS = "com.google.android.permissioncontroller"
STARTED = "Boot report after start-up"
READY = "[ROOMFIRE] Rehearsed"  # everything that may appear in play was drawn once (DECISIONS 165)
FATAL = re.compile(r"FATAL EXCEPTION|Fatal signal|CHECK failed|Force finishing activity|ANR in ")
# The errors a build that is right may log here: the AR package's own, when its session finds no AR service, and the
# engine's, when the microphone of this slow machine does not begin. The game films silence then and asks for it again.
NO_AR = re.compile(r"SessionSubsystem failed to start\. Disabling")
NO_MICROPHONE = re.compile(r"Starting microphone failed")
# A line of a stack trace; the log cuts a long one off anywhere.
FRAME = re.compile(r"^\s*(at )?[\w.<>`/+|]+[:.][\w.<>`|]+\s*\(|^\s*(at )?[\w.<>`/+|:]+$|^\[ line|^\(Filename")
CHUNK = 8000
LEADS = 0.02  # a press that changes less of the screen leads nowhere
START = 420  # seconds: it needs about 260 here, most of them for the shaders
MOVING = 20  # seconds for the answer to a press in play, where nothing ever stands still
WALKS = 6  # seconds of a thumb on the move stick: a few steps, at a frame in one or two seconds
WALKED = 0.15  # some steps change more than half of the screen, the weapon of somebody who stands there a few hundredths
# Who asked for the phone's keyboard, who put it away, and what became of the keyboard's own app.
KEYS = re.compile(r"/(imf_\w+|ImeTracker|\w*InputMethod\w*|\w*SoftInput\w*|GameTextInput|InsetsController|Unity) *\(|"
                  r"inputmethod\.latin|am_low_memory|am_anr|lowmemorykiller")
# What the game says about its own work, and the engine about the microphone.
TOLD = re.compile(r"\[ROOMFIRE\] (Rehearsed|Picture at|Video|Recap|The microphone)|Starting microphone failed")


class Failed(Exception):
    pass


def adb(*args, timeout=180):
    return subprocess.run(["adb", *args], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=timeout).stdout


def shell(*args):
    return adb("shell", *args).decode("utf-8", "replace").strip()


def log(*filters):
    return adb("logcat", "-d", "-v", "time", *filters).decode("utf-8", "replace")


def look(most=60):
    """The screen now: its size, and its brightness, one pixel in 16. All black is no picture of the game's: in build #217
    this slow phone took the game off its screen between two names and gave it back; that is waited for, and said."""
    t0 = time.time()
    while True:
        raw = adb("exec-out", "screencap")
        w, h = struct.unpack_from("<II", raw)
        px = raw[len(raw) - w * h * 4:]
        seen = [(px[i] * 2 + px[i + 1] * 5 + px[i + 2]) >> 3 for y in range(0, h, 4) for i in range(y * w * 4, (y + 1) * w * 4, 16)]
        dark = time.time() - t0
        if any(seen) or dark > most:
            if dark > 2.5 or not any(seen):
                print(f"the phone's screen was black, for {dark:.0f} s and more", flush=True)
            return w, h, seen
        time.sleep(2)


def give(name, data):
    """A file into the log, in the test pictures' format."""
    text = base64.b64encode(data).decode()
    print(f"RFSNAP1 BEGIN {name} {len(text)} {len(data)}")
    for n, at in enumerate(range(0, len(text), CHUNK), 1):
        print(f"RFSNAP1 {n:04d} {text[at:at + CHUNK]}")
    print(f"RFSNAP1 END {name}", flush=True)


def read(path):
    """A file on the phone."""
    return adb("exec-out", "cat", path)


def picture(name):
    """The screen, into the log."""
    give(name + ".png", adb("exec-out", "screencap", "-p"))


def keys():
    """Where the phone's own keyboard stands, in pixels: left, top, right, bottom. None while there is none: a low bar is what
    the phone shows for a keyboard that is plugged in."""
    if "mInputShown=true" not in shell("dumpsys", "input_method"):
        return None
    at = re.search(r"touchable region=SkRegion\(\((\d+),(\d+),(\d+),(\d+)\)", shell("dumpsys", "window", "InputMethod"))
    area = tuple(map(int, at.groups())) if at else (0, 0, 0, 0)
    return area if area[3] - area[1] > size()[1] * 0.4 else None


def keyboard(wanted, most=90):
    """Whether the phone's own keyboard comes, or goes, within so many seconds."""
    t0 = time.time()
    while (keys() is not None) != wanted:
        if time.time() - t0 > most:
            return False
        time.sleep(2)
    return True


def unhurried(which):
    """One of the phone's own apps gets all the time it needs, until the next one does. On this slow machine the phone closes
    them for being slow: the share sheet, and the game under it with it; in build #206 the keyboard, twice, before it was
    drawn; in build #210 the question for the microphone, and the game with it. It does not hurry an app that is set to be
    debugged."""
    print("not hurried:", shell("am", "set-debug-app", "--persistent", which), shell("settings", "get", "global", "debug_app"), flush=True)


def clock():
    """The phone's own, as its log writes it."""
    return shell("date", "'+%m-%d %H:%M:%S.000'")


def why_no_keys(since):
    lines = adb("logcat", "-d", "-v", "time", "-b", "events,main,system", "-T", since).decode("utf-8", "replace").splitlines()
    lines = [line[:230] for line in lines if KEYS.search(line) and "/MDD " not in line]  # not what the keyboard's app downloads
    print(f"== what the phone's log has of its keyboard since {since}\n" + "\n".join(lines)[-24000:])
    told = [line.rstrip()[:230] for line in shell("dumpsys", "input_method").splitlines()]
    print("== who asked for it, and who put it away\n" + "\n".join(
        [line for line in told if re.search(r"reason=|PHASE_|WindowName=|startTime=|mInputShown=|#\d+.*(SHOW|HIDE)", line)][-100:]), flush=True)


def asked():
    """How often the game has asked the phone for its keyboard: the number of the last time in the phone's own list."""
    return max([0] + [int(n) for n in re.findall(r"#(\d+) TYPE_SHOW - \w+ - " + re.escape(PACKAGE), shell("dumpsys", "input_method"))])


def tapped(button, most):
    """A finger on a button of the phone's own, by what Android writes of it. False when it does not come."""
    t0 = time.time()
    while time.time() - t0 < most:
        shell("uiautomator", "dump", "--windows", "/data/local/tmp/asks.xml")
        for node in re.findall(r"<node [^>]*>", read("/data/local/tmp/asks.xml").decode("utf-8", "replace")):
            at = re.search(r'bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"', node)
            if re.search(button, node) and at:
                x0, y0, x1, y1 = map(int, at.groups())
                shell("input", "tap", str((x0 + x1) // 2), str((y0 + y1) // 2))
                return True
        time.sleep(3)
    return False


def allowed(most=60):
    """The phone asks whether the game may use something, and a finger says: while it is open. False when nothing is asked."""
    return tapped("permission_allow_foreground_only_button", most)


def answered():
    """One of the phone's own apps was slow while the phone came up, and Android asks what to do about it: its home screen
    "isn't responding" in build #214. The game gets no focus under that question, and the engine waits for it. The finger
    says: wait."""
    for _ in range(4):
        if front() != "Application":  # "Application Not Responding: ...", as that window is called
            return
        found = tapped(r':id/aerr_wait"|text="Wait"', 30)
        print("Android asks about a slow app of its own:", "wait, says the finger" if found else "no button to press", flush=True)
        if not found:
            return
        time.sleep(3)


def sounds(video):
    """How many sounds a video has beside its picture: the game's, and the player's voice. That stands in its index; an
    earlier one, which Android may leave in the file, is marked as free."""
    at = 0
    while at + 16 <= len(video):
        long, kind = struct.unpack_from(">I4s", video, at)
        if long == 1:
            long, = struct.unpack_from(">Q", video, at + 8)
        if kind == b"moov":
            return len(re.findall(rb"hdlr.{8}soun", video[at:at + long], re.S))
        at += max(long, 8)
    return 0


def typed(text, close):
    """Types on the keyboard's own keys, as a finger does, in place of what stands in the field, and closes it with its own
    key or with the phone's Back. Says how that went. Keys that come from anywhere else are those of a keyboard that is
    plugged in, and at the first of them the phone puts its own away. It names its keys to nobody: where they are goes by
    their picture (phone_*_friends_keyboard)."""
    area = keys()
    if area is None:
        return "nowhere: there are no keys"
    x0, y0, x1, y1 = area

    def tap(across, down):  # in keys from the left, and in rows from the top
        x, y = x0 + (x1 - x0) * across / 10, y0 + (y1 - y0) * (0.153 + 0.166 * (down + 0.5))
        return f"input tap {x:.0f} {y:.0f}"

    delete, done = tap(9.25, 2), tap(9.25, 3)
    rows = ((0.5, "qwertyuiop"), (1.0, "asdfghjkl"), (2.0, "zxcvbnm"))
    letters = [tap(left + row.index(c), down) for c in text.lower() for down, (left, row) in enumerate(rows) if c in row]
    shell("; ".join([delete] * 12 + letters))
    time.sleep(8)  # until the game has drawn it
    picture("phone_name_" + text.lower())
    if keys() is None:
        return "on its keys, and they went away by themselves"
    if close == "back":
        shell("input", "keyevent", "KEYCODE_BACK")
    else:
        shell(done)
    return "on its keys"


def part(seen, x0, y0, x1, y1):
    """A part of what look() saw, in shares of the screen."""
    w, h, px = seen
    across, down = w // 4, len(px) // (w // 4)
    return w, h, [v for y in range(int(y0 * down), int(y1 * down)) for v in px[y * across + int(x0 * across):y * across + int(x1 * across)]]


def changed(before, after):
    """How much of the screen is not what it was; all of it when it was turned."""
    if before[:2] != after[:2]:
        return 1.0
    return sum(abs(a - b) > 16 for a, b in zip(before[2], after[2])) / len(after[2])


def settled(last, most=60):
    """The screen once it is another one than before and stands still, or as it is after so many seconds. This GPU
    needs up to a second for a frame, and the answer to a press can take it more than twenty. In play nothing stands
    still: that is not waited for longer than MOVING."""
    t0, other, now = time.time(), None, look()
    while time.time() - t0 < most:
        time.sleep(1)
        before, now = now, look()
        if changed(last, now) < LEADS:
            other = None
            continue
        other = other or time.time()
        if changed(before, now) < 0.002 or time.time() - other > MOVING:
            break
    return now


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


def beside(x, sides):
    """A place across the menu pictures, on this phone: those have no camera hole; here the strips beside it stay
    free and everything moves in."""
    return EDGE + sides[0] + (x - EDGE) * (1 - 2 * EDGE - sum(sides)) / (1 - 2 * EDGE)


def press(x, y, sides=(0.0, 0.0), held=500):
    """A finger on a place of the menu pictures, in parts of their width and height. It moves a little before it goes up,
    as every finger does on glass (DECISIONS 197): "input tap" does not, and "input swipe" moves a hundred times within
    one frame of this slow GPU."""
    w, h = size()
    x, y = int(beside(x, sides) * w), int(y * h)
    shell(f"input motionevent DOWN {x} {y}; sleep 0.1; input motionevent MOVE {x + 4} {y + 3}; "
          f"sleep {held / 1000 - 0.1:.1f}; input motionevent UP {x + 4} {y + 3}")


def thumb(x, y, to, sides=(0.0, 0.0)):
    """A thumb that comes down on a place, goes to another height and stays there for a while: the move stick."""
    w, h = size()
    x, y, to = int(beside(x, sides) * w), int(y * h), int(to * h)
    shell(f"input motionevent DOWN {x} {y}; sleep 0.5; input motionevent MOVE {x} {to}; sleep {WALKS}; input motionevent UP {x} {to}")


def front():
    """Whose window takes the presses now: the app, and which of its screens."""
    found = re.findall(r"mCurrentFocus=Window\{\S+ \S+ ([^\s}]+)", shell("dumpsys", "window"))
    return found[-1] if found else "nothing"


def app(window):
    return window.split("/")[0]


def googles(window):
    """Google's offer of its AR service is a screen of its own inside the game's app."""
    return app(window) == PACKAGE and "/" in window and window != ACTIVITY


def alive(pid, when):
    now = shell("pidof", PACKAGE)
    if now != pid:
        raise Failed(f"the game closed by itself {when} (process {pid}, now {now or 'none'})")
    first = front()
    if app(first) not in (PACKAGE, "nothing"):
        raise Failed(f"{first} is in front of the game {when}")


def leave():
    """The phone's home screen comes up: Android takes the game's window away and has the game sleep."""
    shell("input", "keyevent", "KEYCODE_HOME")
    t0 = time.time()
    while app(front()) in (PACKAGE, "nothing") and time.time() - t0 < 60:
        time.sleep(2)
    print(f"HOME: {front()} is in front after {time.time() - t0:.0f} s", flush=True)
    if app(front()) == PACKAGE:
        raise Failed("the game can not be left")


def back():
    """A tap on the game's icon. The icon does not know the switch for tests, and the game asks for that anew."""
    print(shell("am", "start", "-W", "-a", "android.intent.action.MAIN", "-c", "android.intent.category.LAUNCHER",
                "-f", "0x10200000", "-n", ACTIVITY, *WITHOUT_AR), flush=True)


def start():
    """Starts the game and waits for its own start-up report; returns the process and the report."""
    adb("logcat", "-G", "8M")
    adb("logcat", "-c")
    answered()
    print(shell("am", "start", "-W", "-n", ACTIVITY, *WITHOUT_AR), flush=True)
    t0, pid, asked = time.time(), "", 0
    while time.time() - t0 < START:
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
        # The engine waits for as long as another window has the focus. Build #95's phone never gave it.
        if time.time() - t0 > 30 * (asked + 1) and app(front()) != PACKAGE:
            asked += 1
            print(f"after {time.time() - t0:.0f} s {front()} has the focus, not the game", flush=True)
            if asked == 1:
                picture("phone_00_in_front")
            answered()
            shell("cmd", "statusbar", "collapse")
            shell("am", "start", "-n", ACTIVITY, *WITHOUT_AR)
    raise Failed(f"no start-up report in {START} seconds")


# What to press, where, and the picture it should lead to (none: part of the next step). The places are those of
# the menu pictures of the engine tests, which are drawn in this phone's shape.
MENUS = [
    ("RECORD", 0.745, 0.630, None),
    ("I UNDERSTAND", 0.870, 0.868, "home"),
    ("the settings button", 0.958, 0.088, "settings"),
    ("the way back", 0.042, 0.090, "home_again"),
    ("CHANGE WEAPON", 0.411, 0.257, "armoury"),
    ("TALLOW DMR", 0.085, 0.700, "armoury_other"),
    ("EQUIP", 0.867, 0.868, "home_other"),
]
# Alone, without AR and without the camera (DECISIONS 206), and then the other half of the switch again.
VIRTUAL = [
    ("VIRTUAL ROOM", 0.872, 0.446, None),
    ("CAM MODE", 0.755, 0.843, "virtual"),
]
STICK = (0.200, 0.700, 0.450)
REAL = [
    ("the pause button", 0.954, 0.099, "virtual_menu"),
    ("LEAVE", 0.230, 0.382, "virtual_leave"),
    ("LEAVE", 0.600, 0.590, "home_after_virtual"),
    ("YOUR ROOM", 0.705, 0.446, None),
]
# There is no AR service: the first mode has Google's own window offer it. Turned down, the game is on its home
# screen again, says so, and offers it once more.
OFFERS = [
    ("PLAY WITH FRIENDS", 0.755, 0.290, "no_ar"),
    ("INSTALL", 0.610, 0.610, "no_ar_again"),
]
FRIENDS = [
    ("NOT NOW", 0.345, 0.610, "home_without_ar"),
    ("PLAY WITH FRIENDS", 0.755, 0.290, "friends"),
    ("HOST A ROOM", 0.255, 0.562, "lobby"),
    ("CHANGE MODE", 0.843, 0.375, "modes"),
    ("FREE FOR ALL", 0.230, 0.310, None),
    ("USE THIS MODE", 0.866, 0.868, "lobby_other"),
    ("BACK", None, None, "leave"),
    ("LEAVE", 0.600, 0.590, None),
    ("BACK", None, None, "home_after"),
]
CAM = [("CAM MODE", 0.755, 0.843, "cam")]
AFTER = [
    ("BACK", None, None, "cam_after_clip"),
    ("the pause button", 0.954, 0.099, "cam_menu"),
    ("LEAVE", 0.230, 0.382, "cam_leave"),
    ("LEAVE", 0.600, 0.590, "home_after_cam"),
    ("DEFEND THE ROOM", 0.755, 0.620, "scan"),
    ("START NOW", 0.757, 0.849, "defend"),
    # Back opens the menu in play, too, and nothing happens to the player meanwhile.
    ("BACK", None, None, "defend_menu"),
    ("RESUME", 0.870, 0.868, "defend_again"),
]
END = [
    ("BACK", None, None, "run_over_again"),
    ("MENU", 0.724, 0.686, "home_after_run"),
    ("the settings button", 0.958, 0.088, "settings_later"),
]
# The setting is at the end of the list. It brings two more, so the press shows.
FULL = [
    ("KEEP THE FULL MATCH", 0.962, 0.689, "settings_full"),
    ("the way back", 0.042, 0.090, "home_full"),
    ("DEFEND THE ROOM", 0.755, 0.620, "scan_full"),
    # The scan can be left as well: an iPhone has no other way back than this button.
    ("the pause button", 0.954, 0.099, "scan_full_menu"),
    ("RESUME", 0.870, 0.868, "scan_full_again"),
    ("START NOW", 0.757, 0.849, "defend_full"),
]
RESUME = ("RESUME", 0.870, 0.868, None)
NAME, BOTH = (0.807, 0.233), (0.930, 0.688)
LEFT = [
    ("LEAVE", 0.230, 0.382, "defend_full_leave"),
    ("LEAVE", 0.600, 0.590, "home_last"),
]
REC, FIRE, RECAP = (0.873, 0.099), (0.944, 0.872), (0.724, 0.512)
SAVE, MORE, VERTICAL, FACES = (0.742, 0.637), (0.907, 0.637), (0.742, 0.473), (0.907, 0.473)


class Walk:
    SOUNDS = 2
    """Goes from screen to screen; what is wrong is kept, so that every picture is taken all the same."""

    def __init__(self, pid):
        self.pid, self.sides, self.wrong, self.n = pid, hole(), [], 1
        print("the camera hole's strips:", self.sides, flush=True)
        self.last = look()
        self.show("first")

    def show(self, name):
        picture(f"phone_{self.n:02d}_{name}")
        self.n += 1

    CLOSES = ("back", "done")  # what closes the keyboard; the name stays in both cases

    def keys_come(self, before):
        """The phone's keyboard comes for the name's field and is seen. A second time if need be, and said so."""
        low = (0.1, 0.7, 0.9, 1)
        for time_no in (1, 2):
            since = clock()
            press(*NAME, self.sides)
            there, t0 = keyboard(True), time.time()
            while there and time.time() - t0 < 60:  # it is there long before this phone has drawn it
                if changed(part(before, *low), part(look(), *low)) >= 0.5:
                    return True
                there = keyboard(True, 0)
            print(f"the name's field, press {time_no}: the phone's keyboard", "is there and is not drawn" if there else
                  "does not come, or goes before it is drawn", flush=True)
            why_no_keys(since)
        return False

    def asks_again(self):
        """A press on the field that has the focus asks the phone for its keyboard once more: a phone that was slow with it, or
        has put it away, left a marked field that nobody could type in (DECISIONS 207). A keyboard that is there stays."""
        last, t0 = asked(), time.time()
        press(*NAME, self.sides)
        while asked() <= last and time.time() - t0 < 30:
            time.sleep(2)
        time.sleep(3)
        again, there = asked() > last, keyboard(True, 0)
        print(f"the name's field once more: its keyboard is {'asked for again' if again else 'not asked for'}, and "
              f"{'stays' if there else 'goes'}", flush=True)
        if not again:
            self.wrong.append("a press on the marked field does not ask for the phone's keyboard")
        if not there:
            self.wrong.append("a press on the marked field sends the phone's keyboard away")

    def named(self):
        """Whoever plays with friends types a name first, on the phone's own keyboard."""
        for name, close in zip(("NOA", "DANA"), self.CLOSES):
            since, before = clock(), look()
            if not self.keys_come(before):
                self.wrong.append("the phone's keyboard does not come")
            elif name == "NOA":
                self.asks_again()
            time.sleep(3)
            self.show("friends_keyboard")
            said = typed(name, close)
            print(f"{name} is typed {said}", flush=True)
            if said != "on its keys":
                self.wrong.append(f"{name} is typed {said}")
                why_no_keys(since)
            if not keyboard(False):
                self.wrong.append(f"the phone's keyboard does not go with {close}")
            self.last = settled(look(), 20)
            self.show("friends_named")
            field = (0.67, 0.19, 0.97, 0.28)
            share = changed(part(before, *field), part(self.last, *field))
            print(f"{name}: {share:.1%} of the field changed", flush=True)
            if share < 0.005:
                self.wrong.append(f"the name {name} does not stay when {close} closes the keyboard")
            if changed(before, self.last) > LEADS:
                self.wrong.append("the screen is not where it was before the keyboard came")
            alive(self.pid, "after typing a name")

    def go(self, what, x, y, to):
        # A second time if need be, and said so: at a frame a second a touch can get lost.
        for time_no in (1, 2):
            if x is None:
                shell("input", "keyevent", "KEYCODE_BACK")
            else:
                press(x, y, self.sides)
            if not to:
                self.last = settled(self.last, 12)
                break
            t0 = time.time()
            now = settled(self.last)
            share = changed(self.last, now)
            print(f"{what}, press {time_no}: {share:.1%} of the screen changed in {time.time() - t0:.0f} s", flush=True)
            if share >= LEADS:
                break
        if to:
            self.show(to)
            self.last = look()  # not "now": a slow phone may show the press before last only then
            if share < LEADS:
                self.wrong.append(f"{what} leads nowhere")
        alive(self.pid, "after " + what)

    def virtual_room(self):
        """The photographed room opens at once, the phone is asked for nothing, and a thumb on the left walks through it."""
        for step in VIRTUAL:
            self.go(*step)
        self.unasked()
        self.rehearsed()
        before = look()
        thumb(*STICK, self.sides)
        self.last = look()
        share = changed(before, self.last)
        print(f"a thumb on the move stick: {share:.1%} of the screen changed", flush=True)
        self.show("virtual_walked")
        if share < WALKED:
            self.wrong.append("a thumb on the move stick does not walk")
        for step in REAL:
            self.go(*step)

    def unasked(self):
        if googles(front()):
            self.wrong.append("Google offers its AR service for the virtual room")

    def rehearsed(self):
        t0 = time.time()
        while READY not in log("-s", "Unity") and time.time() - t0 < 90:
            time.sleep(3)
        print(f"waited {time.time() - t0:.0f} s for the effects to be ready", flush=True)

    def wifi(self, awake):
        """The game asks Android to keep the Wi-Fi awake while a room is open, and no longer (RoomNetwork.java)."""
        held = [line.strip() for line in shell("dumpsys", "wifi").splitlines() if "WifiLock{ROOMFIRE" in line]
        print("the Wi-Fi is asked to stay awake:", held or "no", flush=True)
        if awake != any("type=4" in line for line in held):
            self.wrong.append("the Wi-Fi may sleep in an open room" if awake else "the Wi-Fi stays awake after the room")

    def offer(self, what, x, y, to):
        """A press that has Google offer its AR service, which the phone's back button turns down."""
        for time_no in (1, 2):
            press(x, y, self.sides)
            t0 = time.time()
            while not googles(front()) and time.time() - t0 < 40:
                time.sleep(2)
            print(f"{what}, press {time_no}: {front()} is in front after {time.time() - t0:.0f} s", flush=True)
            if googles(front()):
                break
        else:
            self.show("no_offer")
            self.last = look()
            self.wrong.append(f"{what}: Google does not offer its AR service")
            return
        time.sleep(3)
        self.show("google")
        seen = look()
        shell("input", "keyevent", "KEYCODE_BACK")
        t0 = time.time()
        while googles(front()) and time.time() - t0 < 40:
            time.sleep(2)
        self.last = settled(seen)
        self.show(to)
        alive(self.pid, "after " + what)

    def clip(self):
        """Films a few seconds and a shot, with the phone's own video encoder. The file goes into the log too: its
        colours, its shape and its sound are to be looked at."""
        self.rehearsed()
        press(*REC, self.sides)
        time.sleep(8)
        press(*FIRE, self.sides, held=1500)
        time.sleep(3)
        self.show("filming")
        self.go("REC once more", *REC, "share")
        root()
        files = videos()
        print("clips:", files, flush=True)
        if not files:
            self.wrong.append("no clip was written")
        for f in files[:1]:
            give("phone_clip.mp4", read(f))
            self.send()
            self.version("9:16 version of the clip", VERTICAL, f[:-4] + "_9x16.mp4", "upright")
            self.version("one with blurred faces", FACES, f[:-4] + "_9x16_faces.mp4", "faces")

    def send(self):
        """SAVE copies the clip into the phone's gallery, once, and MORE has the phone ask where to send it."""
        def gallery():
            found = shell("find", "/data/media/0/Movies/ROOMFIRE", "-name", "'ROOMFIRE_*.mp4'")
            return [line for line in found.splitlines() if line.startswith("/data")]

        press(*SAVE, self.sides)
        t0, saved = time.time(), []
        while not saved and time.time() - t0 < 60:
            time.sleep(3)
            saved = gallery()
        print(f"SAVE: in the gallery after {time.time() - t0:.0f} s: {saved or 'nothing'}", flush=True)
        if not saved:
            self.wrong.append("SAVE brings nothing into the gallery")
        unhurried(SHEET)
        time.sleep(4)
        self.show("share_saved")
        press(*MORE, self.sides)
        t0 = time.time()
        while app(front()) in (PACKAGE, "nothing") and time.time() - t0 < 60:
            time.sleep(2)
        print(f"MORE: {front()} is in front after {time.time() - t0:.0f} s", flush=True)
        if app(front()) == PACKAGE:
            self.wrong.append("MORE opens no share sheet")
        else:
            time.sleep(15)  # it comes up over the game, and then looks for a picture of the video
            self.show("share_sheet")
            shell("input", "keyevent", "KEYCODE_BACK")
            t0 = time.time()
            while app(front()) != PACKAGE and time.time() - t0 < 60:
                time.sleep(2)
        time.sleep(5)
        alive(self.pid, "after the share sheet")
        if len(gallery()) > 1:
            self.wrong.append(f"the clip is in the gallery more than once: {gallery()}")

    def version(self, what, button, to, name):
        """The same clip once more: the phone's decoder reads it and the encoder writes it anew, as for a recap."""
        press(*button, self.sides)
        self.made(what, to, 480, f"phone_clip_{name}.mp4")
        time.sleep(8)
        self.show("share_" + name)
        self.last = look()
        alive(self.pid, "after the " + what)

    def made(self, what, path, most, name):
        """Waits for a video that the game is making; the part that makes a file one is written last."""
        t0, data = time.time(), b""
        while b"moov" not in data and time.time() - t0 < most:
            time.sleep(5)
            data = read(path)
        done = b"moov" in data
        print(f"the {what}: {'made' if done else 'not made'} after {time.time() - t0:.0f} s, {len(data)} bytes, "
              f"sounds: {sounds(data)}", flush=True)
        if done and name and len(data) < 16e6:
            give(name, data)
        if not done:
            self.wrong.append(f"no {what} was made")
        return sounds(data)

    def new_colours(self):
        """The phone takes other colours, as it does with a new wallpaper. Android closes the screen of every app that
        does not take that itself, and with it a game (DECISIONS 178)."""
        root()
        shell("cmd", "overlay", "fabricate", "--target", "android", "--name", "walk", "android:color/system_accent1_500",
              "0x1c", "0xff2266aa")
        said = shell("cmd", "overlay", "enable", "com.android.shell:walk")
        listed = [line.strip() for line in shell("cmd", "overlay", "list", "android").splitlines() if ":walk" in line]
        print("the phone's new colours:", listed or "not taken", said, flush=True)
        time.sleep(40)
        alive(self.pid, "with the phone's new colours")
        if not any("[x]" in line for line in listed):
            self.wrong.append("the phone takes no new colours")

    def recap(self):
        """Nobody steps aside, so the run ends by itself. While its results show, the phone makes the recap: it decodes
        what it filmed of the run, draws the cards, mixes the sound with the music and encodes all of it."""
        t0, files = time.time(), []
        while not files and time.time() - t0 < 600:
            time.sleep(10)
            files = videos("ROOMFIRE_recap.mp4")
        print(f"the run is over, and its recap begun, after {time.time() - t0:.0f} s: {files}", flush=True)
        self.show("run_over")
        self.last = look()
        if not files:
            self.wrong.append("no recap was begun")
            return
        self.made("recap", files[0], 2400, "phone_recap.mp4")
        self.go("WATCH RECAP", *RECAP, "recap")

    def down(self, times=6):
        """To the end of the list on the screen. A quick swipe is one touch to a phone that draws a picture a second, so
        these are slow ones; and there are more than it takes, as a touch can get lost."""
        w, h = size()
        for _ in range(times):
            shell("input", "swipe", str(w // 2), str(int(h * 0.8)), str(w // 2), str(int(h * 0.25)), "4000")
            time.sleep(3)
        time.sleep(5)
        now = look()
        print(f"down the list: {changed(self.last, now):.1%} of the screen changed", flush=True)
        if changed(self.last, now) < LEADS:
            self.wrong.append("the list does not move")
        self.last = now

    def voice(self):
        """The full match is filmed with the player's voice as well. The phone asks for that as soon as it is chosen."""
        self.down(3)
        unhurried(ASKS)
        press(*BOTH, self.sides)
        asked = allowed(180)
        print("the phone asks for its microphone:", "yes, and it is allowed" if asked else "no", flush=True)
        if not asked:
            self.wrong.append("the voice is chosen, and the phone does not ask for its microphone")
        time.sleep(8)
        self.last = look()
        self.show("settings_voice")
        alive(self.pid, "after the question for the microphone")

    def away(self, part, shown, name=None):
        """A call comes in the middle of a run, or the player looks at another app. What was filmed until then is a whole
        file already, and the run waits for the player on the pause sheet."""
        leave()
        files = videos(f"ROOMFIRE_match{part or ''}_00000.mp4")
        print("filmed before the call:", files, flush=True)
        if files:
            self.made("part before the call", files[0], 60, name)
        else:
            self.wrong.append("nothing is filmed of the match before the call")
        time.sleep(20)  # an app out of sight is put to sleep after ten seconds
        back()
        self.last = settled(look())
        self.show(shown)
        alive(self.pid, "after a call")

    def plays(self, shown=None):
        """A while of the run, before and after the first call."""
        press(*FIRE, self.sides, held=3000)
        time.sleep(3)
        if shown:
            self.show(shown)

    def whole_match(self, full=FULL, left=LEFT):
        """With KEEP THE FULL MATCH a run is one video, with the player's voice beside the game's sound, also one that two
        calls cut in three and that the player leaves. The drones do not wait while this looks at pictures: a minute and a
        half in play, and the run is over."""
        root()
        self.down()
        for step in full:
            self.go(*step)
            if step[-1] == "settings_full":
                self.voice()
        self.plays()
        self.away(0, "defend_full_back", "phone_match_cut.mp4")
        self.go(*RESUME)
        self.plays("defend_full_on")
        self.away(1, "defend_full_menu")
        for step in left:
            self.go(*step)
        whole = "/ROOMFIRE_match.mp4"
        parts = [f for f in videos("ROOMFIRE_match*.mp4") if not f.endswith(whole)]
        print("the match was filmed in", parts, flush=True)
        if len(parts) == 3:
            heard = self.made("whole match", os.path.dirname(parts[0]) + whole, 120, "phone_match.mp4")
            if heard < self.SOUNDS:
                self.wrong.append("the player's voice is not in the video of the whole match")
        else:
            self.wrong.append(f"the match was filmed in {len(parts)} parts, not before, between and after two calls")


def root():
    """The app's own folder is closed to others, and so are the phone's colours."""
    adb("root")
    time.sleep(4)
    adb("wait-for-device")


def videos(name="ROOMFIRE_*.mp4"):
    """The game's own videos on the phone."""
    found = shell("find", "/data/user/0/" + PACKAGE, "/data/media/0/Android/data/" + PACKAGE, "-name", f"'{name}'")
    return [line for line in found.splitlines() if line.startswith("/data")]


def walk(pid, report):
    print("== the game's own start-up report")
    print("\n".join(line.split("): ", 1)[-1][:200] for line in report.splitlines()[:24]), flush=True)
    w = Walk(pid)
    if ONLY == "away":
        for step in MENUS[:2]:
            w.go(*step)
        w.offer(*OFFERS[0])
        for step in FRIENDS[:2]:
            w.go(*step)
        w.named()
        w.go(*FRIENDS[-1])
        w.go(*END[-1])
        w.whole_match()
        return w.wrong + errors()
    if ONLY == "name":  # typed at first, after a look at another app, and after the virtual room
        for step in MENUS[:2]:
            w.go(*step)
        w.offer(*OFFERS[0])
        for step in FRIENDS[:2]:
            w.go(*step)
        w.named()
        leave()
        time.sleep(20)  # an app out of sight is put to sleep after ten seconds
        back()
        w.last = settled(look())
        w.show("friends_back")
        alive(pid, "after a look at another app")
        w.named()
        w.go(*FRIENDS[-1])
        w.virtual_room()
        w.go(*FRIENDS[1])
        w.named()
        return w.wrong + errors()
    for step in MENUS:
        w.go(*step)
    w.virtual_room()
    for step in OFFERS:
        w.offer(*step)
    if STORE:
        # What players get does not know the switch it was started with: also after NOT NOW the offer comes first.
        w.go(*FRIENDS[0])
        w.offer(*OFFERS[0])
        w.new_colours()
        return w.wrong + errors()
    for step in FRIENDS + CAM:
        w.go(*step)
        if step[-1] == "friends":
            w.named()
        if step[-1] in ("lobby", "home_after"):
            w.wifi(step[-1] == "lobby")
    w.clip()
    if ONLY == "clips":
        w.new_colours()
        return w.wrong + errors()
    for step in AFTER:
        w.go(*step)
    press(*FIRE, w.sides, held=20000)
    w.show("defend_later")
    w.recap()
    for step in END:
        w.go(*step)
    w.whole_match()
    w.new_colours()
    return w.wrong + errors()


def errors():
    """Every error the engine logged, each once with its count. A build that is right logs none."""
    lines = [line.split("): ", 1)[-1] for line in log("Unity:E", "*:S").splitlines() if "): " in line]
    kinds = {}
    for line in lines:
        if line.strip() and not any(known.search(line) for known in (FRAME, NO_AR, NO_MICROPHONE)):
            kinds[line] = kinds.get(line, 0) + 1
    for line, n in list(kinds.items())[:20]:
        print(f"error, {n} times: {line[:240]}")
    return [f"the game logged {len(kinds)} different errors, first: {next(iter(kinds))[:160]}"] if kinds else []


def main():
    shell("settings", "put", "global", "hide_error_dialogs", "1")  # no question about its own slow apps, from the start on
    print("phone:", shell("getprop", "ro.build.fingerprint"), "abis:", shell("getprop", "ro.product.cpu.abilist"), "size:", size(), flush=True)
    done = adb("install", "-r", "-g", sys.argv[1], timeout=600).decode("utf-8", "replace").strip()
    shell("pm", "revoke", PACKAGE, "android.permission.RECORD_AUDIO")  # all else is allowed; this the phone shall ask
    print("install:", done[-300:], flush=True)
    try:
        if "Success" not in done:
            raise Failed("the APK does not install")
        shell("settings", "put", "secure", "immersive_mode_confirmations", "confirmed")
        shell("settings", "put", "secure", "show_ime_with_hard_keyboard", "1")  # whatever Android takes for keys here
        unhurried(TYPES)
        gpu()
        pid, report = start()
        wrong = walk(pid, report)
        wrong += ["the log has a crash: " + line[-200:] for line in log().splitlines()
                  if FATAL.search(line) and (PACKAGE in line or f"({pid:>5})" in line)][:1]
        print("\n".join(line.split("): ", 1)[-1][:200] for line in log("-s", "Unity").splitlines() if TOLD.search(line)))
        print("\n".join(line[:240] for line in log("-s", "ROOMFIRE").splitlines()[-60:]), flush=True)  # its Java classes
        if wrong:
            raise Failed("; ".join(wrong))
        print("OK: what players get starts, its menus work, and without the AR service only the virtual room opens" if STORE else
              "OK: the game starts, its menus work, and it can be played")
    except Failed as e:
        print("in front at the end:", front(), flush=True)
        picture("phone_99_at_the_end")
        show_log()
        print(f"::error::{e}")
        return 1
    return 0


def why():
    """What the phone's system did to the game's screen and to its own programs, newest last: this tells a game that
    closes from a phone that closes it."""
    lines = adb("logcat", "-d", "-b", "events", "-v", "time").decode("utf-8", "replace").splitlines()
    names = re.compile(r"/(wm_(relaunch|finish|destroy|restart|stop|on_destroy)\w*|am_(anr|crash|kill|proc_died|low_memory|wtf)|configuration_changed)\b")
    kept = [line for line in lines if names.search(line)
            and (PACKAGE in line or re.search(r"/(am_(anr|crash|low_memory)|configuration_changed)\b", line) or "systemui" in line)]
    print("== what the phone's system did\n" + "\n".join(line[:300] for line in kept[-60:]))


def show_log():
    why()
    print("== crash log\n" + "\n".join(line[-240:] for line in adb("logcat", "-d", "-b", "crash").decode("utf-8", "replace").splitlines()[-60:]))
    print("== the engine's log\n" + "\n".join(line[-240:] for line in log("Unity:V", "*:S").splitlines()[-90:]))
    print("== everyone's errors\n" + "\n".join(line[-240:] for line in log("*:E").splitlines()[-60:]), flush=True)


if __name__ == "__main__":
    sys.exit(main())

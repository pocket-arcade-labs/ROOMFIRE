#!/usr/bin/env python3
"""Starts the game on a virtual iPhone and walks through it (iphone.yml, DECISIONS 184).

The walk is virtual_phone.py's; here is an iPhone's way to look at the screen, to press, to save and to send. Apple's
simulator runs the game's own code for iPhones: the engine on Metal, the recorder, the reader of videos, the face
finder, Photos and the share sheet. It has no AR and no camera, so the modes open without a room
(StartedWith.WithoutAr), and it takes no presses from outside: a UI test gives them, told through files
(finger/Finger.swift).

With two phones they play a match against each other, each with its own game, over the Mac's network: the guest is given the
join code that its camera would read, and stands before the host (StartedWith.JoinCode).

Usage: virtual_iphone.py <ROOMFIRE.app> <the build folder of the finger> <the phone's id> [<another's>], on a Mac. No packages
needed.
"""
import glob
import os
import re
import struct
import shutil
import subprocess
import sys
import time
import traceback

import virtual_phone as phone
from virtual_phone import Failed

FINGER = os.path.join(os.path.dirname(os.path.abspath(__file__)), "finger", "Finger.xcodeproj")
# An iPhone 12 on its side keeps as much free on both sides, and a bar at the bottom: what stands there sits higher.
SIDES = (47 / 844, 47 / 844)
phone.FIRE = (0.944, 0.818)
# It draws nearly thirty frames a second. The answer to a press is there at once, and drones make short work of a player who waits.
phone.MOVING = 3
phone.WALKS = 1
LOWER = {"START NOW": 0.796}
# It has no back button; where the walk uses it, one of the game's own leads on. The arrow, if none is named here.
ARROW, PAUSE, DONE = (0.042, 0.090), (0.954, 0.099), (0.940, 0.287)
BACK = {"cam_after_clip": DONE, "run_over_again": DONE, "defend_menu": PAUSE}
# Lines that tell of a fault: on an iPhone the engine's log does not say which ones are errors.
BAD = re.compile(r"\w*Exception\b|\[ROOMFIRE\].*\b(failed|threw|could not|cannot)\b|\berror\b|render ?pass:", re.I)
# Not faults: no room to scan here, the apps to share with are not installed, and a recap that could read every file.
FINE = re.compile(r"ARKit-Meshing|-canOpenURL: failed|\b0 files could not be read")


def simctl(*args, timeout=300):
    return subprocess.run(["xcrun", "simctl", *args], stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                          timeout=timeout).stdout.decode("utf-8", "replace").strip()


class Finger:
    def __init__(self, udid, built, here):
        self.n, self.here = 0, here
        self.log = os.path.join(here, "finger.log")
        # Two of them at work in one folder would lock each other out.
        built = shutil.copytree(built, os.path.join(here, "finger"), symlinks=True)
        self.test = subprocess.Popen(
            ["xcodebuild", "test-without-building", "-project", FINGER, "-scheme", "Finger", "-destination", "id=" + udid,
             "-derivedDataPath", built, "-parallel-testing-enabled", "NO"],
            stdout=open(self.log, "wb"), stderr=subprocess.STDOUT,
            env=dict(os.environ, TEST_RUNNER_FINGER=here, TEST_RUNNER_GAME=phone.PACKAGE))

    def do(self, *words, most=150):
        """One thing to do, and what came of it."""
        file = os.path.join(self.here, str(self.n))
        self.n += 1
        with open(file + ".new", "w") as f:
            f.write("\t".join(str(word) for word in words))
        os.rename(file + ".new", file + ".do")
        t0 = time.time()
        while not os.path.exists(file + ".done"):
            if self.test.poll() is not None or time.time() - t0 > most:
                raise Failed(f"the finger did not do this in {time.time() - t0:.0f} s: {' '.join(str(word) for word in words)}")
            time.sleep(0.1)
        with open(file + ".done", encoding="utf-8") as f:
            return f.read()


class IPhone:
    """What virtual_phone.py asks a phone for, asked of an iPhone."""

    def __init__(self, app, udid, built, name="phone"):
        self.name, self.here = name, os.path.abspath(os.path.join("iphone", name))
        os.makedirs(self.here)
        self.said = os.path.join(self.here, "game.log")
        self.udid, self.app, self.game = udid, app, None
        self.finger = Finger(udid, built, self.here)
        self.mine()

    def mine(self):
        """From here on virtual_phone.py means this phone."""
        for name in ("look", "picture", "press", "thumb", "hole", "alive", "log", "root", "read", "videos", "leave", "back", "clock",
                     "keyboard", "why_no_keys", "asked", "typed", "allowed", "unhurried"):
            setattr(phone, name, getattr(self, name))

    def start(self, **given):
        """Starts the game and waits for its own start-up report."""
        print("install:", simctl("install", self.udid, self.app) or "done", flush=True)
        given = {"SIMCTL_CHILD_" + name: value for name, value in dict(given, ROOMFIRE_WITHOUT_AR="1").items()}
        self.game = subprocess.Popen(
            ["xcrun", "simctl", "launch", "--console-pty", "--terminate-running-process", self.udid, phone.PACKAGE],
            stdin=subprocess.PIPE, stdout=open(self.said, "wb"), stderr=subprocess.STDOUT, env=dict(os.environ, **given))
        t0 = time.time()
        while phone.STARTED not in self.log():
            time.sleep(2)
            if self.game.poll() is not None:
                raise Failed("the game closed by itself while it started")
            if time.time() - t0 > phone.START:
                raise Failed(f"no start-up report in {phone.START} seconds")
        print(f"start-up report after {time.time() - t0:.0f} s", flush=True)
        time.sleep(5)
        return self.log().split(phone.STARTED, 1)[1]

    def shot(self, kind, most=300):
        path = os.path.join(self.here, "screen." + kind)
        if os.path.exists(path):
            os.remove(path)
        said = simctl("io", self.udid, "screenshot", "--type=" + kind, path, timeout=most)
        if not os.path.exists(path):
            raise Failed("no picture of the screen: " + said)
        return path

    def look(self):
        raw = self.read(self.shot("bmp"))
        (start,), (w, h), (bits,) = struct.unpack_from("<I", raw, 10), struct.unpack_from("<ii", raw, 18), struct.unpack_from("<H", raw, 28)
        step, row, h = bits // 8, (w * bits // 8 + 3) // 4 * 4, abs(h)

        def line(first, by, n):
            return [(raw[i] + raw[i + 1] * 5 + raw[i + 2] * 2) >> 3 for i in range(first, first + by * n, 4 * by)]
        if h > w:  # it lies on its side, as in picture()
            return h, w, [v for x in range(w - 1, -1, -4) for v in line(start + x * step, row, h)]
        return w, h, [v for y in range(0, h, 4) for v in line(start + y * row, step, w)]

    def picture(self, name, most=300):
        """The screen, into the log. The phone lies on its side, and its picture may with it."""
        path = self.shot("png", most)
        w, h = struct.unpack(">II", self.read(path)[16:24])
        if h > w:
            subprocess.run(["sips", "--rotate", "270", path], stdout=subprocess.DEVNULL, check=False)
        phone.give(name.replace("phone", self.name, 1) + ".png", self.read(path))

    def glance(self, name):
        """A picture of a match, which does not wait for it: with two games in play the Mac may not get to one for minutes."""
        try:
            self.picture(name, 40)
        except subprocess.TimeoutExpired:
            print(f"no picture of {name} on the {self.name} in 40 s", flush=True)

    def press(self, x, y, sides=(0.0, 0.0), held=500):
        self.finger.do("press", round(phone.beside(x, sides), 4), y, held / 1000)

    def thumb(self, x, y, to, sides=(0.0, 0.0)):
        x = round(phone.beside(x, sides), 4)
        self.finger.do("drag", x, y, x, to, phone.WALKS)

    def hole(self):
        return SIDES

    def leave(self):
        said = self.finger.do("home")
        print("the home button:", said, flush=True)
        if said != "pressed":
            raise Failed("the game can not be left")
        time.sleep(3)

    def back(self):
        print("the game's icon:", self.finger.do("back"), flush=True)

    def clock(self):
        return ""

    def why_no_keys(self, _):
        print("what is on the screen:\n" + self.finger.do("parts")[:3000], flush=True)

    def asked(self):
        return time.time()  # an iPhone keeps no list of that; the press must leave the keyboard where it is

    def unhurried(self, _):
        """This phone was never seen to close one of its own apps for being slow."""

    def keyboard(self, wanted, most=60):
        t0 = time.time()
        while (self.finger.do("keyboard") == "up") != wanted:
            if time.time() - t0 > most:
                return False
            time.sleep(2)
        return True

    def typed(self, text, _):
        return self.finger.do("type", text, most=300)

    def alive(self, _, when):
        if self.game.poll() is not None:
            raise Failed(f"the game closed by itself {when}")
        state = self.finger.do("state")
        if state != "4":  # XCUIApplication.State.runningForeground
            raise Failed(f"the game is not in front {when} (state {state})")

    def log(self, *_):
        return self.read(self.said).decode("utf-8", "replace").replace("\r", "")

    def root(self):
        """An app's own folder is open to the Mac."""

    def read(self, path):
        if not os.path.exists(path):
            return b""
        with open(path, "rb") as f:
            return f.read()

    def allowed(self, most=180):
        said = self.finger.do("answer", 60, "Allow", "OK", most=most)
        print(said, flush=True)
        return said.startswith(("Allow", "OK"))

    def videos(self, name="ROOMFIRE_*.mp4"):
        """The game's own videos on the phone."""
        return sorted(glob.glob(os.path.join(simctl("get_app_container", self.udid, phone.PACKAGE, "data"), "**", name), recursive=True))

    def photos(self):
        """The videos in the phone's Photos."""
        kept = os.path.expanduser(f"~/Library/Developer/CoreSimulator/Devices/{self.udid}/data/Media/DCIM")
        return [f for f in glob.glob(kept + "/**/*", recursive=True) if f.lower().endswith((".mp4", ".mov"))]


class Walk(phone.Walk):
    CLOSES = ("done",)
    SOUNDS = 1  # it listens with the Mac's microphone, and a Mac in the cloud may have none

    def __init__(self, iphone):
        self.iphone = iphone
        iphone.mine()
        super().__init__(None)

    def go(self, what, x, y, to):
        self.iphone.mine()
        if what in ("START NOW", "START MATCH") or what == "RESUME" and not to:
            # Looking at the screen takes up to 20 s while a recording begins, and minutes with two games in play. By then
            # the drones have won, or the match is over, and what comes next needs it. So its first picture is a later one.
            phone.press(x, y, self.sides)
            time.sleep(1)
            return
        super().go(what, x, y, to)

    def plays(self, shown=None):
        """Unlike the virtual Android phone this one plays at full speed. Whoever only stands there falls twenty seconds
        into the first wave, and a busy Mac needs up to seven of them for a single press: no other one is given in play."""
        time.sleep(1)

    def made(self, what, path, most, name):
        return super().made(what, path, most, name and name.replace("phone", self.iphone.name, 1))

    def answer(self, what, seconds=150):
        """The phone asks before the game may have something: at once, unless a second phone keeps the Mac busy."""
        said = self.iphone.finger.do("answer", seconds, "Allow", "OK", most=seconds + 120)
        print(f"{what}: {said}", flush=True)
        if not said.startswith(("Allow", "OK")):
            self.wrong.append(f"{what}: the phone does not ask")

    def unasked(self):
        said = self.iphone.finger.do("answer", 2, "Allow", "OK")
        print("the virtual room:", said, flush=True)
        if said != "no question":
            self.wrong.append("the virtual room asks for something: " + said)

    def camera(self):
        """The first mode in the player's own room asks for the camera, and opens."""
        phone.press(0.755, 0.290, self.sides)
        time.sleep(5)
        phone.picture("phone_question")
        self.answer("PLAY WITH FRIENDS")
        self.last = settled(self.last)
        self.show("friends")

    def send(self):
        """SAVE puts the clip into Photos, once, and MORE has the phone ask where to send it."""
        phone.press(*phone.SAVE, self.sides)
        self.answer("SAVE")
        t0 = time.time()
        while not self.iphone.photos() and time.time() - t0 < 60:
            time.sleep(2)
        time.sleep(5)
        saved = self.iphone.photos()
        print(f"SAVE: in Photos after {time.time() - t0:.0f} s: {saved or 'nothing'}", flush=True)
        if len(saved) != 1:
            self.wrong.append(f"SAVE brings {len(saved)} videos into Photos")
        self.show("share_saved")
        before = phone.look()
        phone.press(*phone.MORE, self.sides)
        now = settled(before)
        self.show("share_sheet")
        print("the share sheet:\n" + self.iphone.finger.do("parts")[:6000], flush=True)
        if phone.changed(before, now) < phone.LEADS:
            self.wrong.append("MORE opens no share sheet")
        else:
            print("closed by:", self.iphone.finger.do("tap", "header.closeButton", "Close", "PopoverDismissRegion"), flush=True)
            time.sleep(5)
            self.show("share_again")
            # Against the sheet and not against the screen before it: its line "Saved to Photos" goes meanwhile.
            if phone.changed(now, phone.look()) < phone.LEADS:
                self.wrong.append("the share sheet does not close")
        phone.alive(self.pid, "after the share sheet")

    def down(self, times=3):
        """To the end of the list on the screen."""
        for _ in range(times):
            self.iphone.finger.do("drag", 0.5, 0.75, 0.5, 0.25)
        time.sleep(5)
        now = phone.look()
        print(f"down the list: {phone.changed(self.last, now):.1%} of the screen changed", flush=True)
        if phone.changed(self.last, now) < phone.LEADS:
            self.wrong.append("the list does not move")
        self.last = now


def settled(last):
    return phone.settled(last)


def steps(these):
    """The walk's steps on an iPhone."""
    return [(what, x, LOWER.get(what, y), to) if x is not None else ("the way back", *BACK.get(to, ARROW), to) for what, x, y, to in these]


def walk(iphone):
    report = iphone.start()
    print("== the game's own start-up report")
    print("\n".join(line[:200] for line in report.splitlines()[:24]), flush=True)
    w = Walk(iphone)
    if phone.ONLY == "away":
        for step in phone.MENUS[:2]:
            w.go(*step)
        w.camera()
        w.named()
        for step in steps([phone.FRIENDS[-1], phone.END[-1]]):
            w.go(*step)
        w.whole_match(steps(phone.FULL), steps(phone.LEFT))
        return w.wrong + errors(iphone)
    for step in phone.MENUS:
        w.go(*step)
    w.virtual_room()
    w.camera()
    w.named()
    for step in steps(phone.FRIENDS)[2:] + phone.CAM:  # the first two are Android's, whose game says that it has no AR
        w.go(*step)
    w.clip()
    for step in steps(phone.AFTER):
        w.go(*step)
    phone.press(*phone.FIRE, w.sides, held=10000)
    w.show("defend_later")
    w.recap()
    for step in steps(phone.END):
        w.go(*step)
    w.whole_match(steps(phone.FULL), steps(phone.LEFT))
    return w.wrong + errors(iphone)


JOIN = re.compile(r"\[ROOMFIRE\] Join code (\w+)")
DOWN = re.compile(r"\[ROOMFIRE\] Down: (.*)")
WAITS = re.compile(r"Hits confirmed by the host: (.*)")
# Two games in play and two films of them are too much for this Mac. The walk of one phone has every kind of video.
UNFILMED = ("DON'T RECORD", 0.915, 0.630, None)
# Gun Game is over after a few minutes, and has every weapon in both players' hands.
GUN_GAME = [
    ("CHANGE MODE", 0.843, 0.375, "modes"),
    ("GUN GAME", 0.375, 0.610, None),
    ("USE THIS MODE", 0.866, 0.868, "lobby_two"),
    ("SHOW SYNC CODE", 0.875, 0.868, "sync_code"),
    ("DONE", 0.892, 0.500, "lobby_ready"),
    ("PLACE THE BASES", 0.866, 0.868, None),
    ("START MATCH", 0.866, 0.868, None),
]


def until(found, seconds):
    """What there is to find, as soon as there is something, or nothing after so many seconds."""
    t0 = time.time()
    while not found() and time.time() - t0 < seconds:
        time.sleep(1)
    return found()


def into(iphone, what, x, name, **given):
    """From the first start of the game into a room."""
    iphone.start(**given)
    w = Walk(iphone)
    for step in (UNFILMED, phone.MENUS[1]):
        w.go(*step)
    w.camera()
    w.go(what, x, 0.562, name)
    print("the local network:", iphone.finger.do("answer", 8, "Allow", "OK"), flush=True)
    return w


def match(host, guest):
    """Two phones in one room, until one of them has won."""
    a = into(host, "HOST A ROOM", 0.255, "lobby")
    code = until(lambda: JOIN.findall(host.log()), 60)
    if not code:
        raise Failed("the host's room has no join code")
    b = into(guest, "JOIN A ROOM", 0.745, "joined", ROOMFIRE_JOIN=code[-1])
    walks = a, b
    for step in GUN_GAME:
        a.go(*step)
    time.sleep(5)  # 3, 2, 1
    print(subprocess.run("uptime; ps -Arco pcpu,rss,comm | head -12", shell=True, stdout=subprocess.PIPE).stdout.decode(), flush=True)
    fight(host, guest)
    said = until(lambda: WAITS.findall(guest.log()), 20)
    print("the guest's hits:", said or "the match is not over", flush=True)
    if not said:
        b.wrong.append("the match does not end")
    if not until(lambda: DOWN.findall(host.log()) == DOWN.findall(guest.log()), 20):
        b.wrong.append("the two phones tell of different matches")
    time.sleep(10)
    for w in walks:
        w.iphone.mine()
        w.last = phone.look()
        w.show("results")
        if w.iphone.videos("*.mp4"):
            w.wrong.append("it filmed the match of a player who did not want that")
        w.go("BACK TO THE ROOM", 0.866, 0.868, "room_again")
    return [f"{w.iphone.name}: {what}" for w in walks for what in w.wrong + errors(w.iphone)]


def fight(host, guest, most=900):
    """Whoever was hit last shoots back, once they are in play again, and the match goes on until its end."""
    t0, shooter, other, n = time.time(), host, guest, 0
    while not WAITS.search(guest.log()) and time.time() - t0 < most:
        shooter.press(*phone.FIRE, SIDES, held=1000)
        for iphone in (host, guest):
            iphone.alive(None, "in the match")
        downs = DOWN.findall(host.log())
        if not downs and time.time() - t0 > 300:
            raise Failed("nobody is hit: is there a match?")
        if len(downs) == n:
            continue
        n = len(downs)
        print(f"{time.time() - t0:.0f} s, down: {downs[-1]}", flush=True)
        if n in (1, 2):
            for iphone in (host, guest):
                iphone.glance(f"phone_down_{n}")
        shooter, other = other, shooter


def errors(iphone):
    kinds = {}
    for line in iphone.log().splitlines():
        if BAD.search(line) and not FINE.search(line):
            kinds[line.strip()] = kinds.get(line.strip(), 0) + 1
    for line, n in list(kinds.items())[:30]:
        print(f"error, {n} times: {line[:240]}")
    return [f"the game logged {len(kinds)} different errors, first: {next(iter(kinds))[:160]}"] if kinds else []


def show_log(iphone):
    if iphone.game and iphone.game.poll() is not None:
        time.sleep(20)  # until the Mac has written its report on it
    for report in sorted(glob.glob(os.path.expanduser("~/Library/Logs/DiagnosticReports/ROOMFIRE*")))[-1:]:
        print("== crash report\n" + iphone.read(report).decode("utf-8", "replace")[:20000])
    for what, path, most in (("game", iphone.said, 300), ("finger", iphone.finger.log, 60)):
        lines = iphone.read(path).decode("utf-8", "replace").replace("\r", "").splitlines()
        faults = [line for line in lines[:-most] if what == "finger" and "error:" in line]
        print(f"== the {iphone.name}: the {what}'s log, {len(lines)} lines\n" + "\n".join(line[:240] for line in faults + lines[-most:]), flush=True)


def main():
    shutil.rmtree("iphone", ignore_errors=True)
    app, built, *udids = sys.argv[1:]
    iphones = []
    try:
        for udid, name in zip(udids, ("phone",) if len(udids) == 1 else ("host", "guest")):
            iphones.append(IPhone(app, udid, built, name))
            # One after the other, and before a game runs: a finger takes this Mac minutes to wake as it is.
            print(f"the {name}:", iphones[-1].finger.do("hello", most=1500), flush=True)
        wrong = walk(*iphones) if len(iphones) == 1 else match(*iphones)
        if wrong:
            raise Failed("; ".join(wrong))
        for iphone in iphones:
            print("\n".join(line[:200] for line in iphone.log().splitlines() if phone.TOLD.search(line)), flush=True)
        print("OK: the game starts on an iPhone, its menus work, and it can be played" if len(iphones) == 1
              else "OK: two iPhones play a match against each other")
        return 0
    except Exception as e:  # also a fault of this script: the log is what a run is for
        if not isinstance(e, Failed):
            traceback.print_exc(file=sys.stdout)
        for iphone in iphones:
            try:
                iphone.picture("phone_99_at_the_end")
            except Exception as none:
                print("no last picture:", none)
            show_log(iphone)
        print(f"::error::{e}")
        return 1
    finally:
        for iphone in iphones:
            iphone.finger.test.terminate()


if __name__ == "__main__":
    sys.exit(main())

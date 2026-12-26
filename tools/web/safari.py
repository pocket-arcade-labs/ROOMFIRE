#!/usr/bin/env python3
"""Tries the browser version in Safari on a virtual iPhone (web.yml, DECISIONS 215).

It serves the page's folder, with witness.js before the page's own scripts, opens it in Safari and goes through it with the
finger that walks through the app (tools/ci/virtual_iphone.py): first on an upright phone, where the page lays the game
on its side, then on one that lies on its side. The game does not tell a page what it shows, so that is for the eye: a
picture of each step is in the log. Checked here is what Safari can spoil: that the page opens and nothing throws, that it
is not loaded anew (what Safari does to a page that needs too much), that the sound runs, that a finger is where the
game's buttons are, that two of them reach the game at once, and that they do not zoom, move or mark the page. In the
middle of a run Safari is left and opened again; at the end the phone takes the page's picture away, and the page opens anew.
The Macs in the cloud are virtual, and their graphics driver ends at the first thing that a page draws with a uniform block:
Safari hands those over in an argument buffer. That is all of the room, the weapon and the drones, so there they are left out,
and the pictures show the game's screens on black.

Usage: safari.py <the page's folder> <the build folder of the finger> <the phone's id>, on a Mac. No packages needed.
"""
import http.server
import itertools
import json
import os
import pathlib
import queue
import re
import shutil
import subprocess
import sys
import threading
import time
import traceback

HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "ci"))
import virtual_iphone  # noqa: E402
import virtual_phone as phone  # noqa: E402
from virtual_phone import Failed  # noqa: E402

PORT = 8947
# What the engine says in every browser: shaders of the render pipeline that WebGL has no use for, and drones that are out.
FINE = re.compile(r"\bShader\b|not supported|disabled audio source|Tracked Pose Driver")
FOLDER, asks, answers, told, numbers = None, queue.Queue(), queue.Queue(), [], itertools.count(1)
VIRTUAL = os.environ.get("BLOCKLESS") or shutil.which("sysctl") and subprocess.run(
    ["sysctl", "-n", "kern.hv_vmm_present"], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL).stdout.strip() == b"1"


class Page(http.server.SimpleHTTPRequestHandler):
    def __init__(self, *args):
        super().__init__(*args, directory=str(FOLDER))

    def log_message(self, *_):
        pass

    def reply(self, text, kind="text/plain"):
        data = text.encode()
        self.send_response(200)
        self.send_header("Content-Type", kind + "; charset=utf-8")
        self.send_header("Content-Length", str(len(data)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        try:
            self.wfile.write(data)
        except OSError:  # a page that is gone
            pass

    def do_GET(self):
        path = self.path.partition("?")[0]
        if path == "/ask":
            try:
                self.reply(asks.get(timeout=20))
            except queue.Empty:
                self.reply("")
        elif path == "/witness.js":
            self.reply((HERE / "witness.js").read_text(encoding="utf-8"), "text/javascript")
        elif path in ("/", "/index.html"):
            page = (FOLDER / "index.html").read_text(encoding="utf-8")
            left_out = "<script>self.blockless = true</script>" if VIRTUAL else ""
            self.reply(page.replace("<style>", left_out + '<script src="witness.js"></script>\n<style>', 1), "text/html")
        else:
            super().do_GET()

    def do_POST(self):
        said = self.rfile.read(int(self.headers["Content-Length"])).decode("utf-8", "replace")
        what = self.path.partition("?")[2]
        if self.path.startswith("/answer"):
            answers.put((int(what), said))
        else:
            told.append((what, said))
            if what == "lost":
                note(f"the picture was taken away: {said}")
            print(f"  [{what}] {said[:600]}", flush=True)
        self.reply("")


def ask(js, most=60):
    """What the page says to a line of its own language. A question can get lost while the page is out of sight: it is put again."""
    number, t0, again = next(numbers), time.time(), 0
    while time.time() - t0 < most:
        if time.time() >= again:
            asks.put(f"{number} {js}")
            again = time.time() + 25
        try:
            of, said = answers.get(timeout=1)
        except queue.Empty:
            continue
        if of == number:
            return json.loads(said)
    raise Failed(f"the page does not answer in {most} s: {js}")


def note(text):
    """A line of the log that is kept with the run as well: GitHub loses a log now and then."""
    print(f"::notice::{text[:900]}", flush=True)


def until(js, most):
    t0 = time.time()
    while not ask(js, most):
        if time.time() - t0 > most:
            raise Failed(f"not in {most} s: {js}")
        time.sleep(1)
    return time.time() - t0


class Glass:
    """Where the game's screens lie on the phone's glass. Their places are given in their own units (UiScale.cs): across from
    the middle, or from an edge where that is what they keep to; and down from the top, or up from the bottom if negative."""

    def __init__(self, iphone, upright):
        self.finger, self.upright = iphone.finger, upright
        short, long = sorted(ask("[screen.width, screen.height]"))
        self.w, self.h = (short, long) if upright else (long, short)
        self.wide, self.high = ask("(c => [c.clientWidth, c.clientHeight])(document.getElementById('game'))")
        # Where the page begins under Safari's bars, only a finger tells. In the middle of the top it presses nothing.
        for again in range(3):
            ask("seen.at = [], 0")
            self.finger.do("press", 0.5, 0.3, 0.1)
            t0 = time.time()
            while not (at := ask("seen.at")) and time.time() - t0 < 10:  # a busy Mac brings it late
                time.sleep(0.5)
            if at:
                break
            print("no finger is felt; the page is", ask("[innerWidth, innerHeight, screen.orientation?.type, document.hidden, "
                  "document.getElementById('front').hidden]"), flush=True)
            iphone.picture(f"phone_no_finger_{again}")
            what_is_there(iphone)
        else:
            raise Failed("the page feels no finger")
        self.left, self.top = 0.5 * self.w - at[0][0], 0.3 * self.h - at[0][1]
        self.unit = scale(self.wide, self.high)
        print(f"the game is {self.wide:.0f}x{self.high:.0f} points large, on a glass of {self.w}x{self.h} from "
              f"{self.left:.0f},{self.top:.0f} on: {self.wide / self.unit:.0f}x{self.high / self.unit:.0f} units", flush=True)

    def place(self, x, y, edge="middle"):
        x = {"left": 0, "middle": self.wide / 2, "right": self.wide}[edge] + x * self.unit
        y = (self.high if y < 0 else 0) + y * self.unit
        if self.upright:  # it lies on its side: its top is the phone's right edge
            x, y = self.high - y, x
        return round((x + self.left) / self.w, 4), round((y + self.top) / self.h, 4)

    def press(self, *where, held=0.3):
        self.finger.do("press", *self.place(*where), held)

    def drag(self, start, end, stay=1):
        self.finger.do("drag", *self.place(*start), *self.place(*end), stay)


def scale(w, h):
    """UiScale.Of: points to a unit."""
    longest, longer = 19.5 / 9 * 1080 / 1920, w * 1080 / (h * 1920)
    match = 0 if longer < 1 else 0.5 if longer <= longest else (longer - (longest + 1) / 2) / (longer - 1)
    return w / 1920 * (1 - match) + h / 1080 * match


UNDERSTAND, DEFEND, CAM = (-280, -127, "right"), (540, 542), (540, -174)
RESUME = UNDERSTAND
FIRE, PAUSE, LEAVE, SURE, MENU = (-117, -127, "right"), (-97, 67, "right"), (-569, 369), (229, 533), (472, 620)


def pace(seconds=5):
    """Pictures a second."""
    n = ask("seen.frames")
    time.sleep(seconds)
    return (ask("seen.frames") - n) / seconds


def memory(when):
    """What the page takes, which a real iPhone would end for taking too much: the simulator's Safari is made of the Mac's own
    processes, one with the page and the game in it, one that draws for it."""
    said = subprocess.run(["ps", "-axo", "rss=,comm="], stdout=subprocess.PIPE).stdout.decode("utf-8", "replace")
    big = [(int(line.split()[0]) // 1024, line.split("/")[-1]) for line in said.splitlines() if "WebKit" in line]
    note(f"memory {when}: " + ", ".join(f"{name} {mb} MB" for mb, name in sorted(big, reverse=True)[:3]))


def goes_on():
    if not ask("document.getElementById('front').hidden"):
        raise Failed("the browser stopped the game")


def broke_down():
    """The programs of this Mac that ended by themselves, and where: one of them draws for every program of the simulated phone,
    and when it ends, all of their pictures are gone."""
    time.sleep(90)  # a busy Mac takes a while to write about one
    for report in [r for folder in (pathlib.Path.home(), pathlib.Path("/")) for r in folder.glob("Library/Logs/DiagnosticReports/*.ips")]:
        try:
            about = json.loads(report.read_text(encoding="utf-8").partition("\n")[2])
            images, thread = about["usedImages"], about["threads"][about.get("faultingThread", 0)]
            where = [f"{images[f['imageIndex']].get('name')} {f.get('symbol') or f.get('imageOffset')}" for f in thread["frames"][:12]]
            note(f"{about.get('procName')} ended, {about.get('exception')}, in " + " < ".join(where))
        except Exception as e:  # not all of them are of that kind
            print("not to be read:", report, e, flush=True)


def thumbs(iphone, glass, name):
    """In Cam mode: the left one walks, the right one turns, both at once, and FIRE is held."""
    goes_on()
    iphone.picture(f"phone_{name}_cam")
    fast = pace()
    ask("seen.most = seen.taken = 0")
    glass.drag((350, -340, "left"), (350, -560, "left"))
    iphone.picture(f"phone_{name}_walked")
    glass.drag((200, 330), (520, 330), 0.1)
    iphone.picture(f"phone_{name}_turned")
    # Towards each other: Safari shows all of its pages for that, unless the game keeps the fingers.
    print("two fingers:", iphone.finger.do("pinch", "שתי אצבעות"), "at", ask("seen.at"), flush=True)
    most, taken = ask("[seen.most, seen.taken]")
    iphone.picture(f"phone_{name}_both")
    before = ask("seen.sounds")
    hold = threading.Thread(target=glass.press, args=FIRE, kwargs={"held": 6})
    hold.start()
    t0 = time.time()
    while ask("seen.sounds") < before + 10 and time.time() - t0 < 60:
        time.sleep(0.5)
    iphone.picture(f"phone_{name}_fires")
    hold.join()
    shots, sound = ask("seen.sounds") - before, ask("seen.sound?.state ?? 'none'")
    note(f"{name}: {fast:.0f} pictures a second; at most {most} fingers at once, {taken} taken off the game; {shots} sounds while FIRE was held; the sound is {sound}")
    goes_on()
    return [text for text, bad in ((f"{name}: only {most} finger at once", most < 2), (f"{name}: FIRE is not heard", shots < 10),
                                   (f"{name}: Safari took {taken} fingers off the game", taken > 0),
                                   (f"{name}: the sound is {sound}", sound != "running")) if bad]


def what_is_there(iphone):
    """What can be pressed on the phone, by its names."""
    for line in iphone.finger.do("parts").splitlines():
        if re.search(r"\b(Button|Alert|Link|TextField|Switch)\b", line):
            print("   ", re.sub(r"0x[0-9a-f]+, ", "", line.strip())[:160], flush=True)


def loads():
    """How often the page was opened."""
    return sum(what == "page" for what, _ in told)


def opens_again(iphone):
    """Whether the page's button opens the page anew after the browser stopped the game."""
    before, t0 = loads(), time.time()
    print("the page's button:", iphone.finger.do("tap", "לפתוח שוב"), flush=True)
    while loads() == before and time.time() - t0 < 60:
        time.sleep(1)
    time.sleep(5)
    return loads() > before


def in_cam_mode(iphone):
    """Starts the game with the page's button and goes to Cam mode."""
    for i in range(4):
        time.sleep(2)
        # The own room first: there is no camera on a virtual iPhone, so the page has to go on without it.
        print("the page's button:", iphone.finger.do("tap", "לשחק בחדר שלך", "לשחק"), flush=True)
        time.sleep(2)
        if ask("document.getElementById('go').hidden"):
            break
        iphone.picture(f"phone_1_covered_{i}")
        what_is_there(iphone)
        iphone.finger.do("press", 0.9, 0.7, 0.1)  # where that tip has its cross
    else:
        raise Failed("the page's button feels no finger")
    iphone.picture("phone_2_loads")
    # An iPhone asks whether a page may know how it is held, and the page waits for the answer. On a busy Mac the question comes
    # up slowly, and a press that is too early is lost.
    t0 = time.time()
    while not ask("document.getElementById('front').hidden"):
        if time.time() - t0 > 600:
            raise Failed("the game is not there after 600 s")
        print("the phone's question:", iphone.finger.do("tap", "Allow"), flush=True)
        time.sleep(8)
    print("what the page says of the camera:", ask("document.getElementById('mine').textContent"), flush=True)
    print(f"the game is there after {time.time() - t0:.0f} s", flush=True)
    if ask("self.roomfire.own()"):
        raise Failed("the page says it has a camera, and there is none")
    time.sleep(10)
    memory("in the menu")
    print("the game's picture:", ask("seen.picture()"), flush=True)
    iphone.picture("phone_3_upright")
    glass = Glass(iphone, True)
    glass.press(*UNDERSTAND)
    time.sleep(5)
    iphone.picture("phone_4_upright_home")
    glass.press(*CAM)
    time.sleep(10)
    return glass


def play(iphone):
    """Cam mode with each thumb and with both, upright and on the phone's side; then a run of Defend the room, to its results and home."""
    glass = in_cam_mode(iphone)
    wrong = thumbs(iphone, glass, "5_upright")
    print("turned on its side:", iphone.finger.do("turn", "side"), flush=True)
    time.sleep(5)
    glass = Glass(iphone, False)
    wrong += thumbs(iphone, glass, "6_side")
    glass.press(*PAUSE)
    time.sleep(5)
    for place in (LEAVE, SURE):
        glass.press(*place)
        time.sleep(5)
    iphone.picture("phone_7_home")
    goes_on()
    glass.press(*DEFEND)
    time.sleep(8)
    glass.press(*FIRE, held=5)
    iphone.picture("phone_8_defend")
    goes_on()
    print("Safari is left:", iphone.finger.do("home"), flush=True)
    time.sleep(5)
    print("and opened again:", iphone.finger.do("back"), flush=True)
    time.sleep(5)
    iphone.picture("phone_8_waits")
    goes_on()
    glass.press(*RESUME)
    time.sleep(3)
    sound = ask("seen.sound?.state ?? 'none'")
    print(f"the run goes on, and the sound is {sound}", flush=True)
    if sound != "running":
        wrong.append(f"after another app the sound is {sound}")
    iphone.picture("phone_8_goes_on")
    time.sleep(60)  # whoever only stands there falls in the first wave
    iphone.picture("phone_9_over")
    goes_on()
    glass.press(*MENU)
    time.sleep(5)
    iphone.picture("phone_10_home")
    goes_on()
    memory("after a run")
    print("the game's picture:", ask("seen.picture()"), flush=True)
    return wrong


def walk(iphone):
    print("a virtual Mac:", bool(VIRTUAL), flush=True)
    print("turned upright:", iphone.finger.do("turn", "upright", most=1500), flush=True)  # it takes minutes to wake
    print("open:", virtual_iphone.simctl("openurl", iphone.udid, f"http://127.0.0.1:{PORT}/index.html") or "done", flush=True)
    t0 = time.time()
    while not told:
        if time.time() - t0 > 300:
            iphone.picture("phone_no_page")
            raise Failed("the page does not open")
        time.sleep(1)
    time.sleep(5)
    iphone.picture("phone_1_page")
    # The first time, Safari explains its own bar, on top of the page: until that is closed the page feels no finger.
    print("Safari's own tip:", iphone.finger.do("tap", "Close", "close", "Dismiss"), flush=True)
    opened = loads()
    wrong = play(iphone)
    zoom = ask("[visualViewport.scale, scrollX, scrollY, String(getSelection()).length]")
    if zoom != [1, 0, 0, 0]:
        wrong.append(f"the fingers zoomed, moved or marked the page: {zoom}")
    if loads() != opened:
        wrong.append("the page was loaded anew by itself")
    ask("document.getElementById('game').getContext('webgl2').getExtension('WEBGL_lose_context').loseContext(), 0")
    until("!document.getElementById('front').hidden", 30)
    iphone.picture("phone_11_stopped")
    if not opens_again(iphone):
        wrong.append("a page whose picture was taken away does not open again")
    iphone.picture("phone_12_again")
    return wrong


def main():
    global FOLDER
    if len(sys.argv) != 4:
        sys.exit(__doc__)
    FOLDER = pathlib.Path(sys.argv[1]).resolve()
    threading.Thread(target=http.server.ThreadingHTTPServer(("127.0.0.1", PORT), Page).serve_forever, daemon=True).start()
    phone.PACKAGE = "com.apple.mobilesafari"
    iphone = virtual_iphone.IPhone(None, sys.argv[3], sys.argv[2], "safari")
    try:
        wrong = walk(iphone)
    except Exception as e:  # also a fault of this script: the log is what a run is for
        if not isinstance(e, Failed):
            traceback.print_exc(file=sys.stdout)
        wrong = [str(e)]
        try:
            iphone.picture("phone_99_at_the_end")
            what_is_there(iphone)
        except Exception as none:
            print("no last picture:", none)
        broke_down()
        virtual_iphone.show_log(iphone)
    finally:
        iphone.finger.test.terminate()
    wrong += [f"on the page: {said[:300]}" for what, said in told if what == "error" and not FINE.search(said)]
    for line in wrong:
        print(f"::error::{line}", flush=True)
    if not wrong:
        print("OK: the browser version opens in Safari on an iPhone, and two thumbs play it")
    sys.exit(1 if wrong else 0)


if __name__ == "__main__":
    main()

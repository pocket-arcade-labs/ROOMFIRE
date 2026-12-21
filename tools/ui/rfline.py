"""RF Line v2 icon data and an SVG path parser shared by the UI tools.

The canonical glyph table is docs/design/icons/rf-line-v2.json (name -> SVG path on a
24-unit grid; an "F:" prefix marks a filled glyph). Stroked glyphs are drawn with a
constant 3-unit stroke at every size, square caps and miter joins (limit 10).

The parser mirrors Assets/Roomfire/Scripts/Core/Rules/Ui/SvgPath.cs: absolute and
relative M L H V C S Q A Z, arcs converted to cubics (SVG 1.1 F.6).
"""
import json
import math
import os
import re

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ICON_JSON = os.path.join(REPO, "docs", "design", "icons", "rf-line-v2.json")
SIZES = (32, 40, 48, 64, 96)
STROKE_UNITS = 3.0
MITER_LIMIT = 10.0


def load_icons(path=ICON_JSON):
    with open(path, encoding="utf-8") as f:
        data = json.load(f)
    return data["glyphs"]


def icons_from_js(js_text):
    """Read RF_ICONS from icons2.js. Later keys win, as in JavaScript."""
    start = js_text.index("const RF_ICONS = {")
    end = js_text.index("};", start)
    out = {}
    for k, v in re.findall(r"(\w+):'([^']*)'", js_text[start:end]):
        out[k] = v
    return out


_TOKEN = re.compile(r"[MmLlHhVvCcSsQqTtAaZz]|[-+]?(?:\d*\.\d+|\d+\.?)(?:[eE][-+]?\d+)?")


def parse(d):
    """Return (filled, subpaths). Each subpath is (start, closed, segments); a segment
    is ('L', p1) or ('C', c1, c2, p1); points are (x, y) tuples."""
    filled = d.startswith("F:")
    if filled:
        d = d[2:]
    toks = _TOKEN.findall(d)
    i = 0
    subs = []
    cur = None
    x = y = 0.0
    sx = sy = 0.0
    cmd = None
    last_c2 = None
    last_q = None

    def num():
        nonlocal i
        v = float(toks[i])
        i += 1
        return v

    def ensure():
        nonlocal cur
        if cur is None:
            cur = [(x, y), False, []]
            subs.append(cur)

    while i < len(toks):
        t = toks[i]
        if re.match(r"[A-Za-z]", t):
            cmd = t
            i += 1
            if cmd in "Zz":
                if cur is not None:
                    cur[1] = True
                    x, y = sx, sy
                    cur = None
                last_c2 = last_q = None
                continue
        elif cmd is None:
            raise ValueError("path must start with a command")
        rel = cmd.islower()
        c = cmd.upper()
        if c == "M":
            nx, ny = num(), num()
            if rel:
                nx += x
                ny += y
            x, y = nx, ny
            sx, sy = x, y
            cur = [(x, y), False, []]
            subs.append(cur)
            cmd = "l" if rel else "L"
            last_c2 = last_q = None
        elif c in "LHV":
            ensure()
            if c == "L":
                nx, ny = num(), num()
                if rel:
                    nx += x
                    ny += y
            elif c == "H":
                nx = num() + (x if rel else 0)
                ny = y
            else:
                nx = x
                ny = num() + (y if rel else 0)
            cur[2].append(("L", (nx, ny)))
            x, y = nx, ny
            last_c2 = last_q = None
        elif c in "CS":
            ensure()
            if c == "C":
                c1 = (num(), num())
                if rel:
                    c1 = (c1[0] + x, c1[1] + y)
            else:
                c1 = (2 * x - last_c2[0], 2 * y - last_c2[1]) if last_c2 else (x, y)
            c2 = (num(), num())
            p = (num(), num())
            if rel:
                c2 = (c2[0] + x, c2[1] + y)
                p = (p[0] + x, p[1] + y)
            cur[2].append(("C", c1, c2, p))
            last_c2 = c2
            last_q = None
            x, y = p
        elif c in "QT":
            ensure()
            if c == "Q":
                q = (num(), num())
                if rel:
                    q = (q[0] + x, q[1] + y)
            else:
                q = (2 * x - last_q[0], 2 * y - last_q[1]) if last_q else (x, y)
            p = (num(), num())
            if rel:
                p = (p[0] + x, p[1] + y)
            c1 = (x + 2 / 3 * (q[0] - x), y + 2 / 3 * (q[1] - y))
            c2 = (p[0] + 2 / 3 * (q[0] - p[0]), p[1] + 2 / 3 * (q[1] - p[1]))
            cur[2].append(("C", c1, c2, p))
            last_q = q
            last_c2 = None
            x, y = p
        elif c == "A":
            ensure()
            rx, ry, phi = num(), num(), num()
            large, sweep = num() != 0, num() != 0
            p = (num(), num())
            if rel:
                p = (p[0] + x, p[1] + y)
            for seg in arc_to_cubics((x, y), rx, ry, phi, large, sweep, p):
                cur[2].append(seg)
            x, y = p
            last_c2 = last_q = None
        else:
            raise ValueError("unsupported command " + cmd)
    return filled, [(tuple(s[0]), s[1], s[2]) for s in subs]


def arc_to_cubics(p0, rx, ry, phi_deg, large, sweep, p1):
    if p0 == p1:
        return []
    rx, ry = abs(rx), abs(ry)
    if rx == 0 or ry == 0:
        return [("L", p1)]
    phi = math.radians(phi_deg)
    cp, sp = math.cos(phi), math.sin(phi)
    dx, dy = (p0[0] - p1[0]) / 2, (p0[1] - p1[1]) / 2
    x1 = cp * dx + sp * dy
    y1 = -sp * dx + cp * dy
    lam = x1 * x1 / (rx * rx) + y1 * y1 / (ry * ry)
    if lam > 1:
        s = math.sqrt(lam)
        rx *= s
        ry *= s
    num_ = rx * rx * ry * ry - rx * rx * y1 * y1 - ry * ry * x1 * x1
    den = rx * rx * y1 * y1 + ry * ry * x1 * x1
    co = math.sqrt(max(0.0, num_ / den)) if den else 0.0
    if large == sweep:
        co = -co
    cx1 = co * rx * y1 / ry
    cy1 = -co * ry * x1 / rx
    cx = cp * cx1 - sp * cy1 + (p0[0] + p1[0]) / 2
    cy = sp * cx1 + cp * cy1 + (p0[1] + p1[1]) / 2

    def ang(ux, uy, vx, vy):
        a = math.atan2(ux * vy - uy * vx, ux * vx + uy * vy)
        return a

    t1 = ang(1, 0, (x1 - cx1) / rx, (y1 - cy1) / ry)
    dt = ang((x1 - cx1) / rx, (y1 - cy1) / ry, (-x1 - cx1) / rx, (-y1 - cy1) / ry)
    if not sweep and dt > 0:
        dt -= 2 * math.pi
    elif sweep and dt < 0:
        dt += 2 * math.pi
    n = max(1, int(math.ceil(abs(dt) / (math.pi / 2) - 1e-9)))
    step = dt / n
    k = 4 / 3 * math.tan(step / 4)
    out = []

    def pt(t):
        ex, ey = rx * math.cos(t), ry * math.sin(t)
        return (cp * ex - sp * ey + cx, sp * ex + cp * ey + cy)

    def dv(t):
        ex, ey = -rx * math.sin(t), ry * math.cos(t)
        return (cp * ex - sp * ey, sp * ex + cp * ey)

    t = t1
    for j in range(n):
        a, b = t, t + step
        pa, pb = pt(a), pt(b)
        da, db = dv(a), dv(b)
        c1 = (pa[0] + k * da[0], pa[1] + k * da[1])
        c2 = (pb[0] - k * db[0], pb[1] - k * db[1])
        end = p1 if j == n - 1 else pb
        out.append(("C", c1, c2, end))
        t = b
    return out


def fmt(v):
    s = f"{v:.3f}".rstrip("0").rstrip(".")
    return "0" if s in ("-0", "") else s


# ---------------------------------------------------------------- copy

NBSP = "\u00a0"
KEEP_LAST_WORDS = 11  # UiText.KeepLastWords
_MARKS = "\u2066\u2067\u2068\u2069\u200e\u200f\u2060"


def keep(s):
    """UiText.Keep: no-break spaces before a middle dot, between a number and the word after it, and
    between the last two words of a paragraph of three or more (at most 11 letters together). Rich-text
    tags and isolate marks are skipped; idempotent. Both renderers' copy and the gallery's lint use it."""
    if not s or " " not in s:
        return s
    c = list(s)
    visible = [False] * len(c)
    in_tag = False
    for k, ch in enumerate(c):
        if ch == "<" and s.find(">", k) > k:
            in_tag = True
        visible[k] = not in_tag and ch not in _MARKS
        if ch == ">":
            in_tag = False

    def prev(k):
        for j in range(k - 1, -1, -1):
            if visible[j]:
                return j
        return -1

    def nxt(k):
        for j in range(k + 1, len(c)):
            if visible[j]:
                return j
        return -1

    for k, ch in enumerate(c):
        if ch != " " or not visible[k]:
            continue
        p, n = prev(k), nxt(k)
        if p < 0 or n < 0 or c[p] == "\n" or c[n] == "\n":
            continue
        if c[n] == "\u00b7":
            c[k] = NBSP
        elif c[p].isdigit() and c[n].isalpha():
            c[k] = NBSP
    start = 0
    while start <= len(c):
        end = start
        while end < len(c) and c[end] != "\n":
            end += 1
        _keep_last(c, visible, start, end)
        start = end + 1
    return "".join(c)


def _keep_last(c, visible, start, end):
    words = letters = last_letters = gap_spaces = 0
    gap = -1
    in_word = False
    for k in range(end - 1, start - 1, -1):
        if not visible[k]:
            continue
        if c[k] in (" ", NBSP):
            if in_word:
                words += 1
                in_word = False
                if words == 1:
                    last_letters = letters
            if words == 1:
                gap = k
                gap_spaces += 1
            continue
        if not in_word and words == 2:
            words = 3
            break
        in_word = True
        if words < 2:
            letters += 1
    if in_word:
        words += 1
    if words < 3 or gap < 0 or gap_spaces != 1 or c[gap] != " ":
        return
    if letters > KEEP_LAST_WORDS or last_letters == 0:
        return
    c[gap] = NBSP

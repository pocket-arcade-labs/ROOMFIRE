#!/usr/bin/env python3
"""Render ROOMFIRE UI v2 UXML + USS as HTML + CSS and screenshot it with Playwright Chromium.

A review renderer, not the game: it mirrors UI Toolkit's layout model (every element a flex column,
flex-shrink 1, min sizes 0, border-box, absolute children placed against their parent) and expands
each v2 control (RfButton, RfSeat, ...) into the same element and class tree its C# constructor
builds, so the USS applies to identical structure. Fonts are the repo's static Saira instances
with Rubik for Hebrew; icons are RF Line v2 paths with a constant 3-unit stroke.

The ground truth is the PlayMode snapshot test (UiV2SnapshotTests), which renders the same
Gallery.uxml with UI Toolkit in CI; tools/ui/fetch_snapshots.py pulls its PNGs from the job log.
Compare --dump-tree output with the snapshot job's tree dump to check the expansions still match.

Text follows UI Toolkit's two generators: roles on the Advanced Text Generator get the bidi
algorithm and ligatures (--ut-bidi: plaintext), every other label is drawn in logical order with no
ligatures (unicode-bidi: bidi-override), exactly as the Standard generator draws a Hebrew name.

Variants render the same pages with a root class (TEXT SIZE, bright plates, RTL, reduce motion) or
over a room photo kept outside the repo (--backdrop; never commit one: real homes and people):
  default  l  xl  bright  rtl  room  reduce
tools/ui/filmstrip.py plays the Motion.uss transitions on these pages and captures frames.

Usage:
  python3 tools/ui/uxml_preview.py [--uxml Gallery.uxml] [--out DIR] [--sizes 2340x1080,1334x750]
                                   [--pages lobby,modes] [--variants default,l,xl,bright,rtl]
                                   [--backdrop room.jpg] [--html-only] [--dump-tree FILE]
"""
import argparse
import html
import json
import os
import re
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import rfline  # noqa: E402

REPO = rfline.REPO
V2 = os.path.join(REPO, "Assets", "Roomfire", "Resources", "UI", "v2")
DEFAULT_UXML = os.path.join(V2, "Gallery.uxml")
REFERENCE = (1920.0, 1080.0)  # PanelSettings reference resolution, match 0.5
NODE_SCRIPT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "render_pages.js")
RUBIK_FOR = {  # Saira instance -> Rubik Hebrew weight used as its fallback
    "SairaSemiCondensed-Bold": "RubikHebrew-Bold",
    "SairaSemiCondensed-ExtraBold": "RubikHebrew-ExtraBold",
    "SairaSemiExpanded-ExtraBold": "RubikHebrew-ExtraBold",
    "Saira-Medium": "RubikHebrew-Medium",
}
NS_UI = "UnityEngine.UIElements"
NS_RF = "Roomfire.UI.V2"


# ---------------------------------------------------------------- text rules (mirror Roomfire.Core.UiText)

STRINGS_EN = os.path.join(V2, "Strings", "en.txt")
_STRINGS = None


def S(key, *args):
    """A v2 UI string from Resources/UI/v2/Strings/en.txt, as RfStrings.Get / Format read it."""
    global _STRINGS
    if _STRINGS is None:
        _STRINGS = {}
        with open(STRINGS_EN, encoding="utf-8") as fh:
            for line in fh:
                line = line.strip()
                if not line or line.startswith("#") or "=" not in line:
                    continue
                k, v = line.split("=", 1)
                _STRINGS[k.strip()] = v.strip().replace("\\n", "\n")
    v = _STRINGS.get(key, f"[{key}]")
    return v.format(*args) if args else v


UNITS = ("s", "ms", "min", "h", "m", "cm", "mm", "km", "x", "dB", "Hz", "kHz", "fps", "px", "pt", "dp")


def _ascii_letter(c):
    return ("a" <= c <= "z") or ("A" <= c <= "Z")


_CHARSET = None


def name_charset():
    """UiNameCharset.Allowed as a set of code points, read from the generated C# (make_name_charset.py)."""
    global _CHARSET
    if _CHARSET is None:
        src = open(os.path.join(REPO, "Assets", "Roomfire", "Scripts", "Core", "Rules", "Ui", "UiNameCharset.g.cs"),
                   encoding="utf-8").read()
        body = src.split("Ranges =", 1)[1].split("};", 1)[0]
        nums = [int(x, 16) for x in re.findall(r"0x([0-9A-Fa-f]{4})", body)]
        _CHARSET = set()
        for a, z in zip(nums[::2], nums[1::2]):
            _CHARSET.update(range(a, z + 1))
    return _CHARSET


keep = rfline.keep  # UiText.Keep: the controls typeset their copy


def caps(s):
    """UiText.Caps: Latin capitals, except a unit right after a digit ("6 s", "220 rpm" stays as is). A letter
    past ASCII takes its one-character capital when that capital is a name character (UiNameCharset)."""
    if not s:
        return s or ""
    out, keep_until = [], -1
    for k, c in enumerate(s):
        if k > keep_until and _ascii_letter(c) and (k == 0 or not _ascii_letter(s[k - 1])):
            end = k
            while end < len(s) and _ascii_letter(s[end]):
                end += 1
            p = k - 1
            if p >= 0 and s[p] == " ":
                p -= 1
            if p >= 0 and "0" <= s[p] <= "9" and s[k:end] in UNITS:
                keep_until = end - 1
        o = ord(c)
        if k <= keep_until:
            out.append(c)
        elif 0x61 <= o <= 0x7A:
            out.append(chr(o - 32))
        elif o >= 0xDF and len(c.upper()) == 1 and c.upper() != c and ord(c.upper()) in name_charset():
            out.append(c.upper())
        else:
            out.append(c)
    return "".join(out)


def name(s):
    """A name alone in its label (seat, plate): UiText.Caps of the cleaned name, no isolates (they would
    hide the name's own direction from the paragraph, so a long Hebrew name would ellipsise its start)."""
    return caps((s or "").strip())


def clip_name(raw, mx=10):
    """UiText.ClipName: a name inside a title, cut to 10 letters with an ellipsis, never broken."""
    n = caps((raw or "").strip())
    if mx > 0 and len(n) > mx:
        n = n[:mx].rstrip() + "\u2060\u2026"  # a word joiner: no break before the ellipsis
    n = n.replace(" ", "\u00a0")
    return "\u2068" + n + "\u2069" if any(0x590 <= ord(c) <= 0x5FF for c in n) else n


MONTHS = ("January", "February", "March", "April", "May", "June", "July", "August", "September", "October",
          "November", "December")


def glue_dates(p):
    """UiText.GlueDates: no-break spaces join a date's day, month and year (26 February 2007)."""
    words = p.split(" ")
    gaps = [False] * len(words)
    for w in range(len(words) - 2):
        if (re.fullmatch(r"[0-9]{1,2}", words[w]) and words[w + 1] in MONTHS
                and re.fullmatch(r"[0-9]{4}[,.;:)]?", words[w + 2])):
            gaps[w] = gaps[w + 1] = True
    if not any(gaps):
        return p
    return "".join(words[w] + (("\u00a0" if gaps[w] else " ") if w + 1 < len(words) else "") for w in range(len(words)))


def reflow_licence(text):
    """UiText.ReflowLicence: paragraphs joined back from the hard wrap (however deep the source indents
    them), rules dropped; a list item or a line left of its paragraph's first line starts a paragraph; a
    word joiner after each slash and hyphen of a web address; no-break spaces inside a date."""
    paras, cur = [], []
    first = [0]

    def flush():
        p = " ".join(cur).strip()
        cur.clear()
        if p and not all(c in "-=_* " for c in p):
            p = " ".join(re.sub(r"([/-])(?=.)", "\\1\u2060", w) if "://" in w else w for w in p.split(" "))
            paras.append(glue_dates(p))
    for raw in text.replace("\r\n", "\n").split("\n"):
        line = raw.rstrip()
        t = line.strip()
        if not t:
            flush()
            continue
        if len(t) >= 3 and all(c in "-=_*" for c in t):
            flush()
            continue
        indent = len(line) - len(line.lstrip())
        if (t.startswith("- ") or t.startswith("* ") or re.match(r"^(\d+|[A-Za-z])[.)] ", t)
                or re.match(r"^\([A-Za-z0-9]{1,4}\) ", t) or (cur and indent < first[0])):
            flush()
        if not cur:
            first[0] = indent
        cur.append(t)
    flush()
    return paras


def first_strong(s):
    """UiText.FirstStrong (bidi P2/P3): +1 Latin or LRM, -1 Hebrew, Arabic, RLM or ALM, 0 none; text inside
    an isolate (LRI, RLI or FSI up to its PDI) is skipped."""
    isolates = 0
    for c in s or "":
        o = ord(c)
        if o in (0x2066, 0x2067, 0x2068):
            isolates += 1
            continue
        if o == 0x2069:
            isolates = max(0, isolates - 1)
            continue
        if isolates:
            continue
        if o == 0x200E:
            return 1
        if o in (0x200F, 0x061C):
            return -1
        if 0x590 <= o <= 0x8FF or 0xFB1D <= o <= 0xFDFF or 0xFE70 <= o <= 0xFEFE:
            return -1
        if c.isalpha():
            return 1
    return 0


def name_label(parent, raw, classes):
    """RfStatus.SetName: the name alone in its label, laid out in its own direction (languageDirection)."""
    return label(parent, name(raw), classes)


def panel_size(w, h):
    """PanelSettings ScaleWithScreenSize, match 0.5 (PanelSettings.ResolveScale): a LINEAR blend of the
    width and height ratios, scale = lerp(w/1920, h/1080, 0.5); not the geometric mean a Canvas Scaler
    uses (2340x1080: 1.109, a 2109-unit panel; the mean gave 2120 and a band 8 px narrower than Unity's)."""
    scale = (w / REFERENCE[0]) * 0.5 + (h / REFERENCE[1]) * 0.5
    return round(w / scale), round(h / scale), scale


def hairline_class(scale):
    """RfTheme.HairlineClass."""
    if scale < 0.8:
        return "rf-dpr--s"
    if scale < 0.95:
        return "rf-dpr--sm"
    if scale < 1.25:
        return "rf-dpr--m"
    return "rf-dpr--l"


# ---------------------------------------------------------------- element tree

class Node:
    def __init__(self, type_, classes="", text=None, style=None):
        self.type = type_
        self.classes = [c for c in classes.split(" ") if c] if isinstance(classes, str) else list(classes)
        self.text = text
        self.style = dict(style or {})
        self.children = []
        self.content = self  # where UXML children go (contentContainer)
        self.svg = None
        self.name = None
        self.attrs = {}  # extra HTML attributes: dir (a label's language direction), data-* for the page script

    def add(self, n):
        self.children.append(n)
        return n

    def hide(self, hidden=True):
        if hidden:
            self.style["display"] = "none"
        else:
            self.style.pop("display", None)
        return self

    def cls(self, c, on=True):
        if on and c not in self.classes:
            self.classes.append(c)
        if not on and c in self.classes:
            self.classes.remove(c)
        return self


def el(parent, classes=""):
    n = Node("VisualElement", classes)
    if parent is not None:
        parent.add(n)
    return n


def label(parent, text, classes=""):
    """RfDom.Text: a label takes its paragraph direction from its own text (RfDom.Direct)."""
    n = Node("Label", "unity-text-element unity-label " + (classes or ""), text or "")
    d = first_strong(n.text)
    if d:
        n.attrs["dir"] = "rtl" if d < 0 else "ltr"
    if parent is not None:
        parent.add(n)
    return n


def icon(parent, name, size=40, classes="", keyline=0.0, stroke=3.0):
    n = Node("RfIcon", "rf-icon " + (classes or ""))
    n.svg = (name, keyline, stroke)
    if size and size > 0:
        n.style["width"] = f"{size}px"
        n.style["height"] = f"{size}px"
    n.hide(not (name and name in ICONS))
    if parent is not None:
        parent.add(n)
    return n


def hit(parent, visual):
    pad = max(0.0, (128 - visual) / 2)
    n = el(parent, "rf-hit")
    n.style.update({"left": f"{-pad:g}px", "top": f"{-pad:g}px", "width": f"{visual + 2 * pad:g}px", "height": f"{visual + 2 * pad:g}px"})
    return n


def b(a, key, default=False):
    v = a.get(key)
    return default if v is None else v.strip().lower() == "true"


def f(a, key, default):
    v = a.get(key)
    return default if v is None else float(v)


def i(a, key, default):
    v = a.get(key)
    return default if v is None else int(v)


# ---------------------------------------------------------------- control expansions (mirror Scripts/UI/V2)

def x_RfIcon(a):
    size = i(a, "size", 40)
    return icon(None, a.get("icon"), size, keyline=f(a, "keyline", 0.0), stroke=f(a, "stroke", 3.0))


def x_RfBrackets(a, fit=None):
    fit = fit or a.get("fit", "Normal")
    n = Node("RfBrackets", "rf-br")
    n.cls("rf-br--tight", fit == "Tight").cls("rf-br--out", fit == "Out")
    for c in ("tl", "tr", "bl", "br"):
        el(n, "rf-br__c rf-br__c--" + c)
    return n


def x_RfMeter(a):
    n = Node("RfMeter", "rf-meter")
    segs, value = max(1, i(a, "segments", 12)), i(a, "value", 0)
    n.cls("rf-meter--compact", b(a, "compact"))
    for k in range(segs):
        s = el(n, "rf-meter__seg" + (" rf-meter__seg--first" if k == 0 else ""))
        s.cls("rf-meter__seg--on", k < value)
    return n


def x_RfButton(a):
    variant = a.get("variant", "Secondary")
    text, sub, ic = a.get("text", ""), a.get("sub", ""), a.get("icon")
    inline, disabled, loading = b(a, "inline"), b(a, "disabled"), b(a, "loading")
    destructive, progress = b(a, "destructive"), f(a, "progress", -1.0)
    reason = a.get("disabled-reason", "")
    shown_sub = reason if disabled and reason else sub
    n = Node("RfButton", "rf-btn rf-pressable")
    row = el(n, "rf-btn__row")
    shown_ic = "warn" if destructive else ic
    icon(row, shown_ic, 0, "rf-btn__icon rf-ic-40").cls("rf-ic--dir", shown_ic in DIRECTIONAL)
    label(row, keep(caps(text)), "rf-btn__label rf-t-label")
    sub_el = label(n, keep(caps(shown_sub)), "rf-btn__sub rf-t-label").hide(not shown_sub)
    if disabled and reason:
        n.attrs["data-reason"] = reason  # the gate checks a disabled control's reason is drawn
    one = b(a, "sub-one-line")
    n.cls("rf-btn--sub1", one)
    if one and a.get("sub-short"):
        sub_el.attrs["data-sub-short"] = keep(caps(a.get("sub-short")))  # the page script mirrors RfButton.FitSub
    for v in ("Primary", "Secondary", "Tertiary", "Paper"):
        n.cls("rf-btn--" + v.lower(), v == variant)
    n.cls("rf-btn--inline", inline).cls("rf-btn--disabled", disabled).cls("rf-btn--loading", loading)
    n.cls("rf-btn--destructive", destructive).cls("rf-btn--start", b(a, "align-start")).cls("rf-btn--icon-end", b(a, "icon-end"))
    n.cls("rf-pin-pressed", b(a, "pressed")).cls("rf-btn--two", bool(shown_sub))
    # Children in the order the UXML attribute setters create them (inline, loading, progress).
    if inline:
        el(n, "rf-btn__hit")
    if loading:
        # Without a panel (the gallery) the wait ladder shows the meter at once.
        n.cls("rf-btn--metering")
        m = el(n, "rf-btn__meter")
        m.add(x_RfMeter({"segments": "3", "value": "1"}))
    n.cls("rf-btn--progress", progress >= 0)
    if progress >= 0:
        bar = el(n, "rf-btn__bar")
        el(bar, "rf-btn__bar-fill").style["scale"] = f"{min(1, max(0, progress)):g} 1"
    return n


DIRECTIONAL = ("back", "next", "arrowr", "exit", "external", "undo")


def x_RfIconButton(a):
    n = Node("RfIconButton", "rf-ibtn rf-pressable")
    hit(n, 96)
    ic = a.get("icon")
    icon(n, ic, 0, "rf-ic-40").cls("rf-ic--dir", ic in DIRECTIONAL)
    n.cls("rf-ibtn--sec", b(a, "secondary")).cls("rf-ibtn--disabled", b(a, "disabled")).cls("rf-pin-pressed", b(a, "pressed"))
    return n


def x_RfTag(a):
    variant = a.get("variant", "Line")
    n = Node("RfTag", "rf-tag")
    ic = a.get("icon") or ("check" if variant == "Ok" else "warn" if variant == "Warn" else None)
    icon(n, ic, 0, "rf-tag__icon rf-ic-32")
    label(n, caps(a.get("text", "")), "rf-tag__text rf-t-label")
    n.cls("rf-tag--" + variant.lower())
    return n


def x_RfLevelBadge(a):
    large = b(a, "large")
    n = Node("RfLevelBadge", "rf-lvl")
    n.cls("rf-lvl--256", large)
    label(n, a.get("level", "1"), "rf-lvl__text " + ("rf-t-hero" if large else "rf-t-data"))
    if large:
        n.add(x_RfBrackets({}, "Out"))
    return n


def x_RfBar(a):
    n = Node("RfBar", "rf-bar")
    n.cls("rf-bar--stat", b(a, "stat"))
    el(n, "rf-bar__fill").style["scale"] = f"{min(1, max(0, f(a, 'value', 0))):g} 1"
    t = f(a, "tick", -1)
    if t >= 0:
        el(n, "rf-bar__tick").style["left"] = f"{min(1, max(0, t)) * 100:g}%"
    return n


def x_RfStatBar(a):
    n = Node("RfStatBar", "rf-stat")
    hd = el(n, "rf-stat__hd")
    label(hd, caps(a.get("stat", "")), "rf-stat__name rf-t-label")
    v = el(hd, "rf-stat__value")
    label(v, a.get("value", ""), "rf-t-data")
    label(v, a.get("unit", ""), "rf-t-unit").hide(not a.get("unit"))
    d = el(hd, "rf-stat__delta")
    direction = a.get("delta-dir", "None")
    fill, tick = f(a, "fill", 0), f(a, "tick", -1)
    if direction == "None" and tick >= 0 and abs(fill - tick) >= 0.005:
        direction = "Up" if fill > tick else "Down"  # derived: longer is better
    icon(d, {"Up": "up", "Down": "down"}.get(direction), 0, "rf-ic-32")
    label(d, a.get("delta", ""), "rf-t-data")
    d.hide(direction == "None")
    n.cls("rf-stat--better", direction == "Up").cls("rf-stat--worse", direction == "Down")
    n.add(x_RfBar({"stat": "true", "value": a.get("fill", "0"), "tick": a.get("tick", "-1")}))
    return n


def x_RfTopBand(a):
    nav = a.get("nav", "Back")
    n = Node("RfTopBand", "rf-topband")
    n.cls("rf-topband--no-nav", nav == "None")
    n.add(x_RfIconButton({"icon": "close" if nav == "Close" else "back"})).hide(nav == "None")
    t = el(n, "rf-topband__titles")
    eb = label(t, keep(caps(a.get("eyebrow", ""))), "rf-topband__eyebrow rf-t-eyebrow").hide(not a.get("eyebrow"))
    groups = re.split("[ \u00a0]\u00b7[ \u00a0]", eb.text)
    if len(groups) > 1:
        eb.attrs["data-groups"] = json.dumps(groups)  # the page script mirrors RfTopBand.FitEyebrow
    label(t, keep(caps(a.get("title", ""))), "rf-topband__title rf-t-ctitle")
    n.content = el(n, "rf-topband__utils")
    return n


def mark(parent, team):
    ic = "ally" if team == "Ally" else "enemy" if team == "Enemy" else None
    m = icon(parent, ic, 0, "rf-mark")
    m.cls("rf-mark--ally", team == "Ally").cls("rf-mark--enemy", team == "Enemy")
    return m


def x_RfTeamHeader(a):
    team = a.get("team", "Ally")
    n = Node("RfTeamHeader", "rf-thd")
    mark(n, team)
    label(n, caps(a.get("team-name", "")), "rf-thd__name rf-t-label")
    label(n, a.get("count", ""), "rf-thd__count rf-t-data")
    el(n, "rf-thd__u")
    n.cls("rf-thd--ally", team == "Ally").cls("rf-thd--enemy", team == "Enemy")
    return n


STATUS = {
    "NeedsSync": ("Line", "seat.status.needs_sync"), "Syncing": ("Line", "seat.status.syncing"),
    "Synced": ("Ok", "seat.status.synced"), "AtBase": ("Ok", "seat.status.at_base"),
    "Reconnecting": ("Warn", "seat.status.offline"), "Host": ("Line", "seat.status.host"),
}


def status_tag(status, sync=0):
    """RfStatus.Apply: the same tag on seat and AR plate; Syncing says how far (SYNCING 7/12)."""
    v, key = STATUS.get(status, ("Line", None))
    text = (S(key, min(12, max(0, sync))) if status == "Syncing" else S(key)) if key else ""
    return x_RfTag({"variant": v, "text": text}).hide(status == "None")


def x_RfSeat(a):
    """RfSeat as built; the page script (PAGE_SCRIPT seatFit) mirrors RfSeat.Fit after layout: the marks move
    to line 2, the name steps down a size, the kit shows only where it fits whole."""
    status, face, you, is_open = a.get("status", "None"), a.get("face", "Shown"), b(a, "you"), b(a, "open")
    locked, kit, sync = b(a, "locked"), a.get("kit", ""), i(a, "sync", 0)
    n = Node("RfSeat", "rf-seat rf-pressable")
    body = el(n, "rf-seat__body").hide(is_open)
    l1 = el(body, "rf-seat__l1")
    name_label(l1, a.get("player", ""), "rf-seat__name rf-t-name")
    marks = el(l1, "rf-seat__marks")
    icon(marks, "faceblur" if face == "Blurred" else "face", 0, "rf-seat__face rf-ic-32").hide(face == "None")
    icon(marks, "rec", 24, "rf-recdot").hide(not b(a, "rec"))
    l2 = el(body, "rf-seat__l2")
    syncing = status == "Syncing"
    l2.add(status_tag("None" if syncing else status, sync))
    meter = l2.add(x_RfMeter({"compact": "true", "value": str(sync)}))
    meter.cls("rf-seat__meter").hide(not syncing)
    label(l2, S("seat.sync_count", min(12, max(0, sync))), "rf-seat__count rf-t-data").hide(not syncing)
    k = el(l2, "rf-seat__kit").hide(not kit)
    if kit:
        k.cls(kit)
    op = el(n, "rf-seat__open rf-row").hide(not is_open)
    icon(op, "lock" if locked else "plus", 0, "rf-ic-32")
    label(op, caps(S("seat.locked" if locked else "seat.open")), "rf-t-label")
    el(n, "rf-hitband rf-seat__hit")
    n.cls("rf-seat--open", is_open).cls("rf-seat--locked", is_open and locked)
    n.cls("rf-seat--warn", status == "Reconnecting").cls("rf-seat--syncing", status == "Syncing")
    n.cls("rf-seat--static", not b(a, "interactive"))
    if status == "Syncing":
        n.attrs["data-syncing"] = "1"
    if you:
        n.add(x_RfBrackets({}, "Tight")).hide(is_open)
    return n


def x_RfArPlate(a):
    team, status, mvp = a.get("team", "Ally"), a.get("status", "None"), b(a, "mvp")
    n = Node("RfArPlate", "rf-arplate")
    p = el(n, "rf-arplate__plate")
    mark(p, team)
    name_label(p, a.get("player", ""), "rf-arplate__name rf-t-name")
    slot = el(p, "rf-arplate__slot")
    syncing = not mvp and status == "Syncing"
    sync = min(12, max(0, i(a, "sync", 0)))
    slot.add(status_tag("None" if mvp or syncing else status, sync))
    slot.add(x_RfMeter({"compact": "true", "value": str(sync)})).cls("rf-arplate__meter").hide(not syncing)
    label(slot, S("seat.sync_count", sync), "rf-arplate__count rf-t-data").hide(not syncing)
    slot.add(x_RfTag({"variant": "Ink", "text": S("plate.mvp")})).hide(not mvp)
    stem = el(n, "rf-arplate__stem")
    if "stem" in a:
        s = f(a, "stem", 48)
        stem.style["height"] = f"{s:g}px"
        stem.hide(s <= 0)
    if mvp:
        stem.hide()
    icon(n, "crown", 132, "rf-arplate__crown", keyline=3.6, stroke=6).hide(not mvp)  # RfArPlate.Crown*
    n.cls("rf-arplate--mvp", mvp)
    return n


def x_RfProgressStepper(a):
    step = i(a, "step", 0)
    n = Node("RfProgressStepper", "rf-pstep")
    sync_key = "synced" if step > 2 else "syncing"  # RfProgressStepper: done steps in the past tense
    for k, name in enumerate(S(f"join.step.{s}") for s in ("found", "joined", sync_key, "ready")):
        if k > 0:
            el(n, "rf-pstep__sep")
        s = el(n, "rf-pstep__step")
        s.cls("rf-pstep__step--done", k < step).cls("rf-pstep__step--now", k == step).cls("rf-pstep__step--todo", k > step)
        ck = icon(s, "check", 0, "rf-ic-32")
        if not k < step:
            ck.style["visibility"] = "hidden"
        t = label(s, caps(name), "rf-pstep__text rf-t-label")
        if k == 2:
            # RfProgressStepper.FitSyncWidth: as wide as its wider word, SYNCING or SYNCED
            t.attrs["data-widest"] = json.dumps([caps(S("join.step.syncing")), caps(S("join.step.synced"))])
            v = 0 if step < 2 else min(12, max(0, i(a, "sync", 0))) if step == 2 else 12
            n.add(x_RfMeter({"value": str(v)})).cls("rf-pstep__meter")
    return n


def x_RfModeCard(a):
    unavailable, best_for = a.get("unavailable", ""), i(a, "best-for", 0)
    off = bool(unavailable)
    best = not off and best_for > 0
    n = Node("RfModeCard", "rf-mode rf-pressable")
    el(n, "rf-rail").hide(not b(a, "current"))
    el(n, "rf-inset")
    icon(n, a.get("icon"), 64, "rf-mode__icon")
    label(n, keep(caps(a.get("mode", ""))), "rf-mode__name rf-t-ctitle")
    foot = el(n, "rf-mode__foot")
    label(foot, keep(unavailable if off else a.get("rule", "")), "rf-mode__rule rf-t-body").hide(best)
    bb = el(foot, "rf-mode__best").hide(not best)
    icon(bb, "check", 0, "rf-ic-32")
    label(bb, caps(S("mode.best_for", best_for)), "rf-t-label")
    n.cls("rf-mode--unavailable", off).cls("rf-picked", b(a, "picked") and not off)
    return n


def x_RfWeaponCard(a):
    n = Node("RfWeaponCard", "rf-weapon rf-pressable")
    el(n, "rf-rail").hide(not b(a, "equipped"))
    el(n, "rf-inset")
    label(n, caps(a.get("weapon-class", "")), "rf-weapon__class rf-t-eyebrow")
    img = el(n, "rf-weapon__img")
    img.style["width"] = f"{min(1.0, max(0.2, f(a, 'length', 1.0))) * 100:g}%"
    if a.get("image"):
        png = os.path.join(REPO, "Assets", "Roomfire", "Resources", a["image"] + ".png")
        img.style.update({"background-image": f'url("file://{png}")', "background-size": "contain",
                          "background-repeat": "no-repeat", "background-position": "center"})
    label(n, caps(a.get("weapon", "")), "rf-weapon__name rf-t-label")
    n.cls("rf-picked", b(a, "picked"))
    return n


def x_RfValueStepper(a):
    lo, hi, st, raw = i(a, "min", 0), i(a, "max", 10), max(1, i(a, "step", 1)), i(a, "value", 0)
    hi = max(lo, hi)
    v = min(hi, max(lo, raw))
    n = Node("RfValueStepper", "rf-stepper")
    label(n, caps(a.get("label", "")), "rf-stepper__name rf-t-label")
    ctl = el(n, "rf-stepper__ctl")
    off, ro = b(a, "disabled"), b(a, "read-only")
    ctl.add(x_RfIconButton({"icon": "minus", "secondary": "true", "disabled": str(off or not v > lo).lower()})).hide(ro)
    txt = f"{v // 60}:{v % 60:02d}" if a.get("format") == "MinutesSeconds" else str(v)
    label(ctl, txt, "rf-stepper__value rf-t-data rf-t-data--48")
    ctl.add(x_RfIconButton({"icon": "plus", "secondary": "true", "disabled": str(off or not v < hi).lower()})).hide(ro)
    n.cls("rf-stepper--auto", b(a, "auto")).cls("rf-off", off and not ro).cls("rf-stepper--ro", ro)
    if off and not ro:
        n.disabled_reason = a.get("disabled-reason", "")
    return n


def x_RfToggle(a):
    n = Node("RfToggle", "rf-toggle rf-pressable")
    el(n, "rf-toggle__knob")
    hit(n, 96)
    n.cls("rf-toggle--on", b(a, "on")).cls("rf-off", b(a, "disabled"))
    if b(a, "disabled"):
        n.disabled_reason = a.get("disabled-reason", "")
    return n


def x_RfSegmented(a):
    n = Node("RfSegmented", "rf-seg")
    sel = i(a, "selected", -1)  # nothing preselected unless asked (consent is a forced choice)
    samples = b(a, "size-samples")
    n.cls("rf-off", b(a, "disabled")).cls("rf-seg--physical", b(a, "physical"))
    icons = a.get("icons", "").split("|") if a.get("icons") else []
    for k, opt in enumerate(a.get("options", "").split("|")):
        it = el(n, "rf-seg__item rf-pressable" + (" rf-seg__item--first" if k == 0 else ""))
        if k < len(icons) and icons[k] in ICONS:
            it.cls("rf-seg__item--icon")
            icon(it, icons[k], 0, "rf-seg__icon rf-ic-32")
        if samples:
            label(it, opt, f"rf-seg__text rf-t-label rf-seg__text--s{min(k, 2)}")
        else:
            label(it, caps(opt), "rf-seg__text rf-t-label")
        el(it, "rf-seg__under")
        el(it, "rf-hitband rf-seg__hit")
        it.cls("rf-seg__item--on", k == sel)
    if b(a, "disabled"):
        n.disabled_reason = a.get("disabled-reason", "")
    return n


def x_RfTabList(a):
    n = Node("RfTabList", "rf-tabs")
    n.cls("rf-off", b(a, "disabled"))
    if b(a, "disabled"):
        n.disabled_reason = a.get("disabled-reason", "")
    sel = i(a, "selected", 0)
    for k, spec in enumerate(a.get("tabs", "").split("|")):
        bits = spec.split(":")
        t = el(n, "rf-tab rf-pressable")
        el(t, "rf-rail").hide(k != sel)
        icon(t, bits[1] if len(bits) > 1 else None, 0, "rf-ic-40")
        label(t, caps(bits[0]), "rf-tab__text rf-t-label")
        t.cls("rf-tab--on", k == sel)
    return n


def x_RfBandTabs(a):
    n = Node("RfBandTabs", "rf-btabs")
    n.cls("rf-off", b(a, "disabled"))
    sel = i(a, "selected", 0)
    for k, name in enumerate(a.get("tabs", "").split("|")):
        t = el(n, "rf-btab rf-pressable")
        label(t, caps(name), "rf-btab__text rf-t-label")
        el(t, "rf-btab__under")
        el(t, "rf-hitband rf-btab__hit")
        t.cls("rf-btab--on", k == sel)
    return n


def x_RfSlider(a):
    v = min(1, max(0, f(a, "value", 0)))
    steps = max(0, i(a, "steps", 0))
    if steps > 0:
        v = round(v * steps) / steps
    n = Node("RfSlider", "rf-slider")
    n.cls("rf-off", b(a, "disabled"))
    area = el(n, "rf-slider__area")
    el(area, "rf-slider__track")
    el(area, "rf-slider__fill").style["scale"] = f"{v:g} 1"
    ticks = el(area, "rf-slider__ticks")
    count = i(a, "ticks", 0)
    for k in range(count):
        el(ticks, "rf-slider__tick").style["left"] = f"{50 if count == 1 else 100 * k / (count - 1):g}%"
    el(area, "rf-slider__thumb").style["left"] = f"{v * 100:g}%"
    el(n, "rf-hitband rf-slider__hit")
    readout = b(a, "readout")
    label(n, f"{round(v * 100)}%" if readout else "", "rf-slider__readout rf-t-data").hide(not readout)
    if b(a, "disabled"):
        n.disabled_reason = a.get("disabled-reason", "")
    return n


def x_RfField(a):
    value, err, counter, mx = a.get("value", ""), a.get("error", ""), b(a, "counter"), i(a, "max-length", -1)
    n = Node("RfField", "rf-fieldc")
    box = el(n, "rf-field")
    tf = box.add(Node("TextField", "unity-base-field unity-base-text-field unity-text-field rf-field__input rf-t-field"))
    inp = el(tf, "unity-base-text-field__input unity-text-field__input")
    label(inp, value, "")
    label(box, a.get("hint", ""), "rf-field__hint rf-t-field").hide(bool(value))
    icon(box, "warn", 0, "rf-field__erricon rf-ic-32").hide(not err)
    el(box, "rf-hitband rf-field__hit")
    msg = el(n, "rf-field__msg")
    count = counter and mx > 0
    label(msg, err, "rf-field__error rf-t-body").hide(not err)
    label(msg, f"{len(value)}/{mx}" if count else "", "rf-field__count rf-t-data").hide(not count)
    msg.hide(not (err or count))
    box.cls("rf-field--error", bool(err)).cls("rf-field--focus", b(a, "focused"))
    n.cls("rf-fieldc--error", bool(err))
    return n


def x_RfListRow(a):
    n = Node("RfListRow", "rf-lrow")
    t = el(n, "rf-lrow__text")
    label(t, caps(a.get("label", "")), "rf-lrow__name rf-t-label")
    n.descrow = el(t, "rf-lrow__descrow").hide(not a.get("desc"))
    n.lock = icon(n.descrow, "lock", 0, "rf-lrow__lock rf-ic-32").hide(True)
    n.desc = label(n.descrow, keep(a.get("desc", "")), "rf-lrow__desc rf-t-body")
    n.content = el(n, "rf-lrow__ctl")
    n.cls("rf-lrow--wide", b(a, "wide"))
    return n


def x_RfNoticePlate(a):
    compact, two = b(a, "compact"), bool(a.get("text2"))
    n = Node("RfNoticePlate", "rf-notice")
    ic = a.get("icon", "info")
    icon(n, ic, 0, "rf-notice__icon " + ("rf-ic-32" if compact else "rf-ic-40")).cls("rf-notice__icon--rec", ic == "rec").hide(two)
    col = el(n, "rf-notice__col").hide(two)
    label(col, caps(a.get("label", "")), "rf-notice__label rf-t-label").hide(not a.get("label"))
    label(col, keep(a.get("text", "")), "rf-notice__text rf-t-body rf-t-body--ink").hide(not a.get("text"))
    lines = el(n, "rf-notice__lines").hide(not two)
    for ln_icon, ln_text in ((ic, a.get("text", "")), (a.get("icon2"), a.get("text2", ""))):
        r = el(lines, "rf-notice__line")
        icon(r, ln_icon, 0, "rf-notice__lineicon rf-ic-32").cls("rf-notice__icon--rec", ln_icon == "rec")
        label(r, keep(ln_text), "rf-notice__text rf-t-body rf-t-body--ink")
    n.cls("rf-notice--compact", compact).cls("rf-notice--lines", two)
    return n


def x_RfToastHost(a):
    warn = b(a, "preview-warn")
    n = Node("RfToastHost", "rf-toasts")
    t = el(n, "rf-toast").hide(not a.get("preview-text"))
    icon(t, "warn" if warn else "info", 0, "rf-toast__icon rf-ic-40")
    tx = el(t, "rf-toast__text")
    label(tx, keep(caps(a.get("preview-text", ""))), "rf-toast__title rf-t-label")
    label(tx, keep(a.get("preview-detail", "")), "rf-toast__detail rf-t-body").hide(not a.get("preview-detail"))
    t.cls("rf-toast--warn", warn)
    return n


def x_RfDialog(a):
    kind = a.get("action-kind", "Destructive")
    n = Node("RfDialog", "rf-dialog-layer")
    card = el(n, "rf-dialog")
    label(card, keep(caps(a.get("title", ""))), "rf-dialog__title rf-t-title")
    label(card, keep(a.get("body", "")), "rf-dialog__body rf-t-body")
    acts = el(card, "rf-dialog__actions")
    acts.add(x_RfButton({"text": a.get("cancel", S("common.cancel")), "variant": "Tertiary"}))
    el(acts, "rf-dialog__spacer")
    acts.add(x_RfButton({"text": a.get("action", S("common.confirm")), "variant": "Primary" if kind == "Primary" else "Secondary",
                         "destructive": str(kind == "Destructive").lower()}))
    return n


def x_RfErrorCard(a):
    kind = a.get("action-kind", "Primary")
    n = Node("RfErrorCard", "rf-ecard")
    hd = el(n, "rf-ecard__hd")
    icon(hd, a.get("icon"), 48, "rf-ecard__icon")
    label(hd, caps(a.get("kind", "")), "rf-ecard__kind rf-t-eyebrow")
    title = keep(caps(a.get("title", "")))  # typeset before the name goes in (RfErrorCard.RefreshTitle)
    fits = None
    if a.get("title-name") is not None and "{0}" in title:
        # RfErrorCard.FitTitle: the most letters (10 down to 3) for which the name's word fits the line;
        # the page script measures each word and picks, as the card does after layout.
        at = title.index("{0}")
        start = title.rfind(" ", 0, at) + 1
        end = title.find(" ", at + 3)
        before, after = title[start:at], title[at + 3:] if end < 0 else title[at + 3:end]
        fits = [[title.replace("{0}", clip_name(a.get("title-name"), k)), before + clip_name(a.get("title-name"), k) + after]
                for k in range(10, 2, -1)]
        title = fits[0][0]
    t = label(n, title, "rf-ecard__title rf-t-ctitle")
    if fits:
        t.attrs["data-title-fits"] = json.dumps(fits, ensure_ascii=False)
    label(n, keep(a.get("body", "")), "rf-ecard__body rf-t-body")
    acts = el(n, "rf-ecard__actions")
    variant = {"Primary": "Primary", "Tertiary": "Tertiary"}.get(kind, "Secondary")
    acts.add(x_RfButton({"text": a.get("action", S("common.try_again")), "variant": variant, "inline": "true",
                         "align-start": str(kind == "Tertiary").lower()}))
    p = f(a, "progress", -1)
    pr = el(n, "rf-ecard__progress").hide(p < 0)
    pr.style["scale"] = f"{min(1, max(0, p)):g} 1"
    return n


def x_RfScrollClip(a):
    """RfScrollClip: the page script moves its scroll view's clip line off ink, lays the clip over the viewport's
    natural box and shows the MORE cue (a down chevron on a small plate at the view's foot, centred on the ink)
    while content waits below and the top band (an up chevron on a solid band) while the view is scrolled, as
    RfScrollClip.Refresh does."""
    n = Node("RfScrollClip", "rf-scrollclip")
    n.style["margin"] = "0"
    top = el(n, "rf-scrollclip__top").hide()
    icon(top, "up", 0, "rf-ic-32 rf-scrollclip__icon")
    cue = el(n, "rf-scrollclip__cue").hide()
    icon(cue, "down", 0, "rf-ic-32 rf-scrollclip__icon")
    return n


def x_RfScrollFade(a):
    """RfScrollFade: clear to --rf-fade-color (the plate's own colour) over the viewport's bottom 64, while
    16 or more units hide below it, and the content's end padded so its last scroll position starts between
    two lines (the page script places and shows it, as RfScrollFade.Refresh and Pad do)."""
    n = Node("RfScrollFade", "rf-scrollfade")
    # RfScrollFade.Draw: a ramp from clear, then the plate's colour outright for the last quarter (SolidShare).
    n.style["background-image"] = "linear-gradient(rgba(0, 0, 0, 0), var(--rf-fade-color) 75%, var(--rf-fade-color))"
    return n


def x_RfLicences(a):
    """RfLicences: Resources/UI/v2/Legal in index.txt order, a heading and the text, in a scroll view with the fade."""
    n = Node("RfLicences", "rf-licences")
    sv = n.add(Node("ScrollView", "unity-scroll-view unity-scroll-view--vertical rf-licences__scroll"))
    sv.style["overflow"] = "hidden"
    sv.attrs.update({"data-mode": "Vertical", "data-hsv": "Hidden", "data-vsv": "Hidden"})
    vp = el(sv, "unity-scroll-view__content-viewport")
    vp.style.update({"flex-grow": "1", "overflow": "hidden"})
    cc = el(vp, "unity-scroll-view__content-container")
    cc.style["flex-shrink"] = "0"
    legal = os.path.join(V2, "Legal")
    for raw in open(os.path.join(legal, "index.txt"), encoding="utf-8"):
        line = raw.strip()
        if not line or line.startswith("#") or "|" not in line:
            continue
        f, head = (x.strip() for x in line.split("|", 1))
        path = os.path.join(legal, f + ".txt")
        if not os.path.exists(path):
            continue
        item = el(cc, "rf-licences__item")
        item.attrs["data-ut-lp"] = "2"  # _scroll.Add(item): the ScrollView is its logical parent
        label(item, caps(head), "rf-licences__head rf-t-label")
        for para in reflow_licence(open(path, encoding="utf-8").read()):
            label(item, keep(para), "rf-licences__text rf-t-body")  # typeset as all copy (RfLicences)
    n.add(x_RfScrollFade({}))
    return n


def x_RfBackdrop(a):
    return Node("RfBackdrop", "rf-backdrop")


def _find(n, types):
    for c in n.children:
        if c.type in types:
            return c
        r = _find(c, types)
        if r is not None:
            return r
    return None


def reason_line(reason):
    """RfReasonLine: a lock glyph and the reason in body copy, the control's next sibling."""
    n = Node("VisualElement", "rf-reason")
    icon(n, "lock", 0, "rf-reason__icon rf-ic-32")
    label(n, keep(reason), "rf-reason__text rf-t-body")
    return n


def attach_fixups(n, in_row=False):
    """What the C# controls do on AttachToPanel: a list row holding a toggle toggles as a whole; a row whose
    control is disabled says why in its description (RfListRow.RefreshReason); a field row lines its label
    up with the field (rf-lrow--top); a disabled toggle, segmented control or slider outside a row gets a
    reason line right after it, or after its plate when it sits alone on one (RfReasonLine). Every disabled control with a reason carries data-reason, so
    the gate can check the reason is drawn."""
    if n.type == "RfListRow" and any(c.type == "RfToggle" for c in n.content.children):
        n.cls("rf-lrow--toggle").cls("rf-pressable")
    if n.type == "RfListRow":
        ctl = _find(n.content, ("RfToggle", "RfSegmented", "RfSlider"))
        reason = getattr(ctl, "disabled_reason", None) if ctl is not None else None
        if reason:
            n.desc.text = keep(reason)
            n.descrow.hide(False)
            n.lock.hide(False)
            n.cls("rf-lrow--reason")
        n.cls("rf-lrow--top", _find(n.content, ("RfField",)) is not None)
    row = in_row or n.type == "RfListRow"
    # A control framed on its own plate (the gallery's slider sample) takes its reason line under the plate,
    # where a bare control's goes (RfReasonLine.Sync).
    plated = "rf-plate" in n.classes and len(n.children) == 1
    for c in list(n.children):
        reason = getattr(c, "disabled_reason", None)
        if reason:
            c.attrs["data-reason"] = reason
            if not row and not plated:
                n.children.insert(n.children.index(c) + 1, reason_line(reason))
        inner = c.children[0] if "rf-plate" in c.classes and len(c.children) == 1 else None
        inner_reason = getattr(inner, "disabled_reason", None) if inner is not None else None
        if inner_reason and not row:
            n.children.insert(n.children.index(c) + 1, reason_line(inner_reason))
        attach_fixups(c, row)


EXPANDERS = {k[2:]: v for k, v in globals().items() if k.startswith("x_")}


# ---------------------------------------------------------------- UXML

def local(tag):
    return tag.split("}", 1)[1] if "}" in tag else tag.split(":")[-1]


def parse_style(s):
    out = {}
    for part in (s or "").split(";"):
        if ":" in part:
            k, v = part.split(":", 1)
            out[k.strip()] = v.strip()
    return out


def build(xml_el, styles):
    tag = local(xml_el.tag)
    if tag == "Style":
        styles.append(xml_el.get("src"))
        return None
    a = dict(xml_el.attrib)
    if tag in EXPANDERS:
        n = EXPANDERS[tag](a)
    elif tag == "Label":
        n = label(None, a.get("text", ""))
    elif tag in ("VisualElement", "Template", "Instance", "TemplateContainer"):
        n = Node("VisualElement")
    elif tag == "ScrollView":
        # Vertical ScrollView: children go in the content container; the viewport clips.
        n = Node("ScrollView", "unity-scroll-view unity-scroll-view--vertical")
        n.style["overflow"] = "hidden"
        # Scroller visibility (Auto by default): the page script shows a scroller as UI Toolkit would.
        n.attrs.update({"data-mode": a.get("mode", "Vertical"), "data-hsv": a.get("horizontal-scroller-visibility", "Auto"),
                        "data-vsv": a.get("vertical-scroller-visibility", "Auto")})
        vp = el(n, "unity-scroll-view__content-viewport")
        vp.style.update({"flex-grow": "1", "overflow": "hidden"})
        n.content = el(vp, "unity-scroll-view__content-container")
        n.content.style["flex-shrink"] = "0"
    else:
        raise SystemExit(f"uxml_preview: no expansion for <{tag}>: add one mirroring its C# build")
    for c in a.get("class", "").split():
        n.cls(c)
    n.style.update(parse_style(a.get("style")))
    n.name = a.get("name")
    depth = content_depth(n)
    for child in xml_el:
        c = build(child, styles)
        if c is not None:
            n.content.add(c)
            if depth:
                # Added through a custom content container: UI Toolkit's selectors see the control as its
                # parent (the logical parent), never the container; convert_selector reads this mark.
                c.attrs["data-ut-lp"] = str(depth)
    return n


def content_depth(n):
    """How many boxes the content container sits below the control (topband, list row 1; ScrollView 2)."""
    if n.content is n:
        return 0

    def walk(p, d):
        for c in p.children:
            if c is n.content:
                return d
            r = walk(c, d + 1)
            if r:
                return r
        return 0
    return walk(n, 1)


def load_uxml(path):
    root = ET.parse(path).getroot()
    styles = []
    kids = [c for c in (build(x, styles) for x in root) if c is not None]
    for k in kids:
        attach_fixups(k)
    return kids, [os.path.normpath(os.path.join(os.path.dirname(path), s)) for s in styles]


# ---------------------------------------------------------------- USS -> CSS

FONT_INFO = {}


def font_info(path):
    if path in FONT_INFO:
        return FONT_INFO[path]
    from fontTools.ttLib import TTFont
    t = TTFont(path)
    lh = (t["hhea"].ascent - t["hhea"].descent + t["hhea"].lineGap) / t["head"].unitsPerEm
    FONT_INFO[path] = lh
    return lh


def font_family(path):
    stem = os.path.splitext(os.path.basename(path))[0]
    fam = [f'"RF-{stem}"']
    if stem in RUBIK_FOR:
        fam.append(f'"RF-{RUBIK_FOR[stem]}"')
    return ", ".join(fam) + ", sans-serif", font_info(path)


ALIGN_V = {"upper": "flex-start", "middle": "center", "lower": "flex-end"}
DROP = ("-unity-overflow-clip-box", "-unity-paragraph-spacing", "-unity-font-style",
        "-unity-text-overflow-position", "-unity-slice", "-unity-background-image-tint-color", "cursor",
        "-unity-editor-text-rendering-mode", "-unity-text-outline", "-unity-text-auto-size")


# UI Toolkit EasingMode keywords that CSS lacks, as the usual cubic-bezier fits (Penner curves;
# back uses the 1.70158 overshoot UI Toolkit uses). Only the filmstrip sees them move.
EASING = {
    "ease-in-sine": "cubic-bezier(0.12, 0, 0.39, 0)", "ease-out-sine": "cubic-bezier(0.61, 1, 0.88, 1)",
    "ease-in-out-sine": "cubic-bezier(0.37, 0, 0.63, 1)",
    "ease-in-cubic": "cubic-bezier(0.32, 0, 0.67, 0)", "ease-out-cubic": "cubic-bezier(0.33, 1, 0.68, 1)",
    "ease-in-out-cubic": "cubic-bezier(0.65, 0, 0.35, 1)",
    "ease-in-circ": "cubic-bezier(0.55, 0, 1, 0.45)", "ease-out-circ": "cubic-bezier(0, 0.55, 0.45, 1)",
    "ease-in-out-circ": "cubic-bezier(0.85, 0, 0.15, 1)",
    "ease-in-back": "cubic-bezier(0.36, 0, 0.66, -0.56)", "ease-out-back": "cubic-bezier(0.34, 1.56, 0.64, 1)",
    "ease-in-out-back": "cubic-bezier(0.68, -0.6, 0.32, 1.6)",
}


def convert_decl(prop, value, uss_path):
    if prop == "transition-timing-function":
        return [(prop, ", ".join(EASING.get(v.strip(), v.strip()) for v in value.split(",")))]
    if prop in ("-unity-font", "-unity-font-definition"):
        m = re.search(r'url\(\s*["\']?([^"\')]+)["\']?\s*\)', value)
        if not m:
            return []
        p = os.path.normpath(os.path.join(os.path.dirname(uss_path), m.group(1)))
        if not p.endswith((".ttf", ".otf")) or not os.path.exists(p):
            return []
        fam, lh = font_family(p)
        return [("font-family", fam), ("line-height", f"{lh:.4f}")]
    if prop == "-unity-text-align":
        v, h = value.split("-")
        return [("text-align", h), ("--ut-valign", ALIGN_V[v])]
    if prop == "background-image":
        m = re.search(r'url\(\s*["\']?([^"\')]+)["\']?\s*\)', value)
        if m and not m.group(1).startswith(("file:", "project:", "resource(")):
            p = os.path.normpath(os.path.join(os.path.dirname(uss_path), m.group(1)))
            return [(prop, f'url("file://{p}")')]
    if prop == "-unity-background-scale-mode":
        return [("background-size", {"scale-to-fit": "contain", "scale-and-crop": "cover"}.get(value, "100% 100%")),
                ("background-repeat", "no-repeat"), ("background-position", "center")]
    if prop == "-unity-text-generator":
        # Standard: no bidi, no ligatures; Advanced (ICU + HarfBuzz): both.
        if value == "advanced":
            return [("--ut-bidi", "plaintext"), ("--ut-liga", "common-ligatures")]
        return [("--ut-bidi", "bidi-override"), ("--ut-liga", "none")]
    if prop == "white-space":
        return [("white-space", "pre" if value == "nowrap" else "pre-wrap")]
    if prop == "letter-spacing":
        # TextCore reads letter-spacing as hundredths of an em (character spacing x font size x .01), not
        # pixels: BASE_CSS applies --ut-ls at each element's own font size.
        m = re.match(r"^(-?[\d.]+)(px)?$", value)
        return [("--ut-ls", m.group(1) if m else "0")]
    if prop.startswith(DROP):
        return []
    return [(prop, re.sub(r"rgba\(\s*(\d+),\s*(\d+),\s*(\d+),\s*([\d.]+)\s*\)", design_alpha, value))]


def design_alpha(m):
    """A dark see-through colour as a browser must blend it: the sheets carry the alpha for the phones'
    linear light (Tokens.uss, DECISIONS 153), which would come out too dense in sRGB."""
    r, g, b, a = int(m.group(1)), int(m.group(2)), int(m.group(3)), float(m.group(4))
    if max(r, g, b) > 60 or not 0 < a < 1:
        return m.group(0)
    base = (r + g + b) / 3 / 255
    light = base / 12.92 if base <= .04045 else ((base + .055) / 1.055) ** 2.4
    seen = 1 - a + a * light  # over white
    seen = 12.92 * seen if seen <= .0031308 else 1.055 * seen ** (1 / 2.4) - .055
    return f"rgba({r}, {g}, {b}, {(1 - seen) / (1 - base):.3f})"


# Content containers: a control's children sit in these boxes, but UI Toolkit matches selectors against
# the logical parent (the control), so no selector reaches a child through one of them.
CONTAINERS = ("rf-topband__utils", "rf-lrow__ctl", "unity-scroll-view__content-viewport", "unity-scroll-view__content-container")
LP_DEPTHS = (1, 2)  # content_depth values the gallery has (topband and list row 1, ScrollView 2)
DEAD_SELECTORS = []  # selectors that never match in UI Toolkit (reported by main)


def convert_selector(sel):
    """One USS selector as CSS that matches what UI Toolkit matches. Returns "" for a selector that can
    never match on a device (a descendant through a content container)."""
    # USS type selectors (Label, TextField) become custom tag names, so specificity matches USS.
    sel = re.sub(r"(?<![\w.#:-])([A-Z][A-Za-z0-9]*)", lambda m: "ut-" + m.group(1).lower(), sel)
    sel = sel.replace(":checked", ".ut-checked").replace(":disabled", ".ut-disabled")
    sel = sel.replace(":focus", ".ut-focus").replace(":hover", ".ut-hover")
    parts = re.split(r"\s*(>)\s*|\s+", sel.strip())
    parts = [p for p in parts if p]
    compounds, combs = [parts[0]], []
    for p in parts[1:]:
        if p == ">":
            combs.append(">")
        elif len(combs) < len(compounds):
            combs.append(" ")
            compounds.append(p)
        else:
            compounds.append(p)
    # A content container has no logical children, but for the content container of a ScrollView in
    # its viewport: any selector that goes on past one (but to that) never matches.
    for k, c in enumerate(compounds[:-1]):
        names = re.findall(r"\.([\w-]+)", c)
        if any(n in CONTAINERS for n in names):
            nxt = compounds[k + 1]
            if not ("unity-scroll-view__content-viewport" in names and combs[k] == ">"
                    and ".unity-scroll-view__content-container" in nxt and k + 1 == len(compounds) - 1):
                DEAD_SELECTORS.append(sel)
                return ""
    # "A > B": B's logical parent is A. A child added through a content container k boxes below its
    # control is marked data-ut-lp=k; :where keeps USS specificity.
    alts = [compounds[0]]
    for k, comb in enumerate(combs):
        b = compounds[k + 1]
        if comb == " ":
            alts = [a + " " + b for a in alts]
            continue
        nxt = []
        for a in alts:
            nxt.append(f"{a} > {b}:where(:not([data-ut-lp]))")
            for d in LP_DEPTHS:
                nxt.append(f"{a} > {'* > ' * d}{b}:where([data-ut-lp=\"{d}\"])")
        alts = nxt
    return ", ".join(alts)


def uss_to_css(path):
    src = open(path, encoding="utf-8").read()
    src = re.sub(r"/\*.*?\*/", "", src, flags=re.S)
    out = []
    for block in src.split("}"):
        if "{" not in block:
            continue
        sel, body = block.split("{", 1)
        sel = " ".join(sel.split())
        decls = []
        for d in body.split(";"):
            if ":" not in d:
                continue
            k, v = d.split(":", 1)
            for kk, vv in convert_decl(k.strip(), " ".join(v.split()), path):
                decls.append(f"{kk}: {vv}")
        sels = [c for c in (convert_selector(s.strip()) for s in sel.split(",")) if c]
        if decls and sels:
            out.append(", ".join(sels) + " { " + "; ".join(decls) + "; }")
    return "\n".join(out)


BASE_CSS = """
html, body { margin: 0; padding: 0; background: #000; }
#rf-panel { position: relative; overflow: hidden; }
:where(.ut) { display: flex; flex-direction: column; flex-grow: 0; flex-shrink: 1; flex-basis: auto; flex-wrap: nowrap;
      position: relative; box-sizing: border-box; min-width: 0; min-height: 0; margin: 0; padding: 0;
      border: 0 solid #000; align-items: stretch; justify-content: flex-start; align-content: flex-start;
      }
#rf-panel { font-size: 12px; white-space: pre-wrap; -webkit-font-smoothing: antialiased; text-rendering: geometricPrecision;
      font-kerning: normal; font-variant-ligatures: none; color: #000; }
:where(.ut) { letter-spacing: calc(var(--ut-ls, 0) * 0.01em); }
/* Unity's default theme makes a label nowrap unless a rule on the label itself says otherwise. */
:where(.unity-label) { white-space: pre; }
.ut-hscroller { flex-shrink: 0; height: 26px; background: #d9d9d9; border: 2px solid #9a9a9a; box-sizing: border-box; }
.ut-vscroller { position: absolute; right: 0; top: 0; bottom: 0; width: 26px; background: #d9d9d9; border: 2px solid #9a9a9a; box-sizing: border-box; }
/* Yoga measures a label at most as wide as its parent's content box (an align-center child too), and
   TextCore then breaks a word that is wider than the line inside the word: overflow-wrap anywhere, so the
   word's letters, not the whole word, are the label's min-content width (break-word let it overflow). */
:where(ut-label) { justify-content: var(--ut-valign, flex-start); direction: ltr; overflow-wrap: anywhere;
      unicode-bidi: var(--ut-bidi, bidi-override); font-variant-ligatures: var(--ut-liga, none); }
ut-run { display: block; max-width: 100%; overflow: inherit; text-overflow: inherit; unicode-bidi: inherit; }
/* The default theme sets the text input's own alignment, so a -unity-text-align on the TextField never
   reaches the typed text (it is inherited, and the theme's rule on the input wins): only a rule on the
   input, or on its text element, moves it. */
:where(.unity-base-text-field__input) { text-align: left; }
ut-label b { font-family: "RF-SairaSemiCondensed-Bold", "RF-RubikHebrew-Bold", sans-serif; font-weight: normal; }
:where(ut-rficon) > svg { position: absolute; left: 0; top: 0; width: 100%; height: 100%; overflow: visible; }
"""


def font_faces():
    rules = []
    for d in ("Saira", "Rubik"):
        folder = os.path.join(REPO, "Assets", "Roomfire", "Fonts", d)
        for fn in sorted(os.listdir(folder)):
            if fn.endswith(".ttf"):
                rules.append(f'@font-face {{ font-family: "RF-{fn[:-4]}"; src: url("file://{os.path.join(folder, fn)}"); }}')
    return "\n".join(rules)


# ---------------------------------------------------------------- HTML

ICONS = rfline.load_icons()


ALIASES = {"eye": "face", "rec2": "rec"}  # RfIcon.Canonical


def svg_for(name, keyline, stroke=3.0):
    d = ICONS.get(ALIASES.get(name, name))
    if not d:
        return ""
    common = 'vector-effect="non-scaling-stroke" stroke-linecap="square" stroke-linejoin="miter" stroke-miterlimit="10"'
    parts = []
    if d.startswith("F:"):
        if keyline:
            parts.append(f'<path d="{d[2:]}" fill="none" stroke="#0E0F10" stroke-width="{2 * keyline:g}" {common}/>')
        parts.append(f'<path d="{d[2:]}" fill="currentColor"/>')
    else:
        if keyline:
            parts.append(f'<path d="{d}" fill="none" stroke="#0E0F10" stroke-width="{stroke + 2 * keyline:g}" {common}/>')
        parts.append(f'<path d="{d}" fill="none" stroke="currentColor" stroke-width="{stroke:g}" {common}/>')
    return f'<svg viewBox="0 0 24 24" preserveAspectRatio="xMidYMid meet">{"".join(parts)}</svg>'


def to_html(n, depth=0):
    cls = " ".join(["ut"] + n.classes)
    style = "; ".join(f"{k}: {v}" for k, v in n.style.items())
    attrs = f' class="{html.escape(cls)}"'
    if style:
        attrs += f' style="{html.escape(style)}"'
    if n.name:
        attrs += f' data-name="{html.escape(n.name)}"'
    for k, v in n.attrs.items():
        attrs += f' {k}="{html.escape(str(v))}"'
    inner = ""
    if n.type == "RfIcon":
        inner = svg_for(*n.svg)
    elif n.text is not None:
        # Rich text: <b> in body copy is the data weight (the font asset's weight table maps it to
        # SemiCondensed Bold, as in "Holding the room for <b>0:38</b>"). The text sits in one block so
        # inline runs stay in the line (a label is a flex box).
        inner = html.escape(n.text).replace("&lt;b&gt;", "<b>").replace("&lt;/b&gt;", "</b>")
        # One block run per label: inline <b> runs stay in the line, and a label with overflow hidden
        # and text-overflow ellipsis ellipsises its text as UI Toolkit does (a flex box would not).
        inner = f"<ut-run>{inner}</ut-run>" if inner else ""
    inner += "".join(to_html(c, depth + 1) for c in n.children)
    tag = "ut-" + n.type.lower()
    return f"<{tag}{attrs}>{inner}</{tag}>"


def dump(n, depth=0, out=None):
    out = [] if out is None else out
    line = "  " * depth + n.type + "".join("." + c for c in n.classes)
    if n.style.get("display") == "none":
        line += " [hidden]"
    if n.text:
        line += " " + json.dumps(n.text, ensure_ascii=False)
    out.append(line)
    if n.type != "TextField":
        for c in n.children:
            dump(c, depth + 1, out)
    return out


def find_pages(nodes):
    pages = []

    def walk(n):
        if "rf-gal-page" in n.classes:
            pages.append(n)
        for c in n.children:
            walk(c)
    for n in nodes:
        walk(n)
    return pages


# Root classes per variant (RfTheme.SetTextSize / SetBright / SetRtl), and the page ground they need.
VARIANTS = {
    "default": ((), ""),
    "l": (("rf-text--l",), ""),
    "xl": (("rf-text--xl",), ""),
    "bright": (("rf-bright",), ""),  # Gallery.uss sets the bright ground, as on a device
    "rtl": (("rtl",), ""),
    "l_rtl": (("rf-text--l", "rtl"), ""),
    "xl_rtl": (("rf-text--xl", "rtl"), ""),
    "room": (("rf-gal--room",), ".rf-gal-page { background-color: rgba(0, 0, 0, 0); }"),
    "reduce": (("rf-reduce-motion",), ""),
}
VARIANT_CLASSES = sorted({c for classes, _ in VARIANTS.values() for c in classes})


# Runtime behaviour the C# controls run after layout, mirrored so the preview shows what the device shows:
#  - RfSeat.Fit: the name comes first (marks to line 2, the name one step down, the kit only where it fits);
#  - RfButton.FitSub: a one-line sub-line takes its short form when the full one doesn't fit;
#  - RfButton.FitLabel: a label that wraps beside its icon is as wide as its longest line;
#  - RfTopBand.FitWrap: .rf-topband--wrapped when the utilities took a second line;
#  - RfScrollClip.Refresh: a scroll view's clip line moves up off any line of text or glyph it would cut;
#    while content waits below, off any item it would cut, leaving the band its MORE cue takes;
#  - RfScrollFade.Refresh: the fade shows only while 16 or more units hide below the viewport (the last
#    item's border box), and sits over the viewport, ending on its bottom edge; RfScrollFade.Pad: the
#    content's end is padded so its last scroll position starts between two lines of text.
PAGE_SCRIPT = """
(() => {
const meter = document.createElement('span');
meter.style.cssText = 'position:absolute;left:-99999px;top:0;white-space:nowrap;visibility:hidden';
const textWidth = (label, text, size, track) => {
  if (!meter.parentNode) document.body.appendChild(meter);
  const cs = getComputedStyle(label);
  meter.style.fontFamily = cs.fontFamily; meter.style.fontWeight = cs.fontWeight;
  meter.style.fontStretch = cs.fontStretch; meter.style.fontSize = (size || cs.fontSize);
  meter.style.letterSpacing = (track === undefined ? cs.letterSpacing : track + 'px');
  meter.style.fontFeatureSettings = cs.fontFeatureSettings; meter.style.fontVariantLigatures = cs.fontVariantLigatures;
  meter.textContent = text;
  return meter.getBoundingClientRect().width;
};
const shown = e => e && getComputedStyle(e).display !== 'none';
const px = v => parseFloat(v) || 0;
const outerW = e => { const cs = getComputedStyle(e); return e.getBoundingClientRect().width + px(cs.marginLeft) + px(cs.marginRight); };
const ROLE_OVER_STEP = 34 / 32, ROLE_TRACK = 2.94;  // RfSeat: tracking in hundredths of an em
function seatFit(seat) {
  if (seat.classList.contains('rf-seat--open')) return;
  const body = seat.querySelector(':scope > .rf-seat__body');
  if (!shown(body)) return;
  const l1 = body.querySelector('.rf-seat__l1'), l2 = body.querySelector('.rf-seat__l2');
  const name = body.querySelector('.rf-seat__name'), marks = body.querySelector('.rf-seat__marks');
  const bcs = getComputedStyle(body);
  const inner = body.getBoundingClientRect().width - px(bcs.paddingLeft) - px(bcs.paddingRight);
  const text = name.textContent;
  const ncs = getComputedStyle(name);
  const size = px(ncs.fontSize), track = px(ncs.letterSpacing);
  const now = textWidth(name, text);
  const n = [...text].length;
  const glyphs = Math.max(0, now - n * track) / size;
  const stepped = name.classList.contains('rf-seat__name--fit');
  const roleSize = stepped ? size * ROLE_OVER_STEP : size, stepSize = stepped ? size : size / ROLE_OVER_STEP;
  const wRole = glyphs * roleSize + n * ROLE_TRACK * roleSize * 0.01, wFit = glyphs * stepSize;
  let marksW = 0;
  if (shown(marks)) {
    const mcs = getComputedStyle(marks);
    marksW = px(mcs.paddingLeft) + px(mcs.paddingRight);  // the 8 of air: left, or right under .rtl
    for (const c of marks.children) if (shown(c)) marksW += outerW(c);
  }
  let status = 0;
  if (seat.dataset.syncing) {
    const m = l2.querySelector('.rf-seat__meter'), c = l2.querySelector('.rf-seat__count');
    status = outerW(m) + px(getComputedStyle(c).marginLeft) + textWidth(c, c.textContent);
  } else {
    const tag = l2.querySelector(':scope > .rf-tag');
    if (shown(tag)) {
      const tcs = getComputedStyle(tag);
      status = px(tcs.paddingLeft) + px(tcs.paddingRight) + px(tcs.borderLeftWidth) + px(tcs.borderRightWidth);
      const ic = tag.querySelector('.rf-tag__icon'), lb = tag.querySelector('.rf-tag__text');
      if (shown(ic)) status += outerW(ic);
      status += textWidth(lb, lb.textContent);
    }
  }
  const twoTakes = status + marksW <= inner + 0.5, beside = wRole <= inner - marksW + 0.5;
  let down, onTwo;
  if (beside) { down = false; onTwo = false; }
  else if (twoTakes && wRole <= inner + 0.5) { down = false; onTwo = true; }
  else if (wFit <= inner - marksW + 0.5) { down = true; onTwo = false; }
  else { down = true; onTwo = twoTakes; }
  name.classList.toggle('rf-seat__name--fit', down);
  seat.classList.toggle('rf-seat--marks2', onTwo);
  if (onTwo && marks.parentElement !== l2) l2.appendChild(marks);
  if (!onTwo && marks.parentElement !== l1) l1.appendChild(marks);
  const kit = l2.querySelector('.rf-seat__kit');
  const kitSet = kit && kit.style.display !== 'none';
  let kitW = 0;
  if (kitSet) kitW = 56 + px(getComputedStyle(kit).marginLeft);  // RfSeat.KitBox
  seat.classList.toggle('rf-seat--no-kit', onTwo || !kitSet || status + kitW > inner + 0.5);
}
// RfButton.FitLabel: a label that wraps beside its icon is as wide as its longest line (greedy lines at
// plain spaces, 4 of slack), so the icon and the lines centre as one block.
function fitLabel(btn) {
  const lab = btn.querySelector(':scope > .rf-btn__row > .rf-btn__label');
  const ic = btn.querySelector(':scope > .rf-btn__row > .rf-btn__icon');
  if (!lab) return;
  lab.style.width = '';
  if (!shown(ic)) return;
  const bs = getComputedStyle(btn), is = getComputedStyle(ic);
  const room = btn.getBoundingClientRect().width - px(bs.paddingLeft) - px(bs.paddingRight) - px(bs.borderLeftWidth) - px(bs.borderRightWidth)
             - ic.getBoundingClientRect().width - px(is.marginLeft) - px(is.marginRight);
  const text = lab.textContent;
  if (!(room > 0) || !text || textWidth(lab, text) <= room + 0.5) return;
  let widest = 0, line = null;
  for (const w of text.split(' ')) {
    const next = line === null ? w : line + ' ' + w;
    if (line === null || textWidth(lab, next) <= room + 0.5) { line = next; continue; }
    widest = Math.max(widest, textWidth(lab, line));
    line = w;
  }
  widest = Math.max(widest, textWidth(lab, line));
  const target = Math.ceil(widest) + 4;
  if (target < room) lab.style.width = target + 'px';
}
function fitSub(sub) {
  const run = sub.querySelector('ut-run') || sub;
  if (!sub.dataset.full) sub.dataset.full = run.textContent;
  const cs = getComputedStyle(sub);
  const room = sub.getBoundingClientRect().width - px(cs.paddingLeft) - px(cs.paddingRight);
  const short = textWidth(sub, sub.dataset.full) > room + 0.5;
  run.textContent = short ? sub.dataset.subShort : sub.dataset.full;
}
function fade(f) {
  let sv = f.previousElementSibling;
  while (sv && !sv.classList.contains('unity-scroll-view')) sv = sv.previousElementSibling;
  if (!sv) sv = f.parentElement.querySelector('.unity-scroll-view');
  const vp = sv && sv.querySelector('.unity-scroll-view__content-viewport');
  const cc = sv && sv.querySelector('.unity-scroll-view__content-container');
  if (!vp || !cc) { f.style.visibility = 'hidden'; return; }
  let bottom = -1e9;
  for (const c of cc.children) if (shown(c)) bottom = Math.max(bottom, c.getBoundingClientRect().bottom);
  const vr = vp.getBoundingClientRect();
  // RfScrollFade.Pad: the end gets padding so its last scroll position starts between two lines of text.
  const cr = cc.getBoundingClientRect(), ccs = getComputedStyle(cc);
  const base = f.dataset.basePad !== undefined ? parseFloat(f.dataset.basePad) : px(ccs.paddingBottom);
  f.dataset.basePad = base;
  let end = 0;
  for (const c of cc.children) if (shown(c)) end = Math.max(end, c.getBoundingClientRect().bottom + px(getComputedStyle(c).marginBottom) - cr.top);
  const max = end + base + px(ccs.borderBottomWidth) - vr.height;
  let pad = 0;
  if (max > 0.5) {
    const lines = [];
    for (const l of cc.querySelectorAll('ut-label')) {
      if (!shown(l)) continue;
      const w = document.createTreeWalker(l, NodeFilter.SHOW_TEXT);
      for (let t = w.nextNode(); t; t = w.nextNode()) {
        const g = document.createRange(); g.selectNodeContents(t);
        for (const r of g.getClientRects()) if (r.height > 0.5) lines.push([r.top - cr.top, r.bottom - cr.top]);
      }
    }
    let t = max, moved = true;
    while (moved) {
      moved = false;
      for (const [a, b] of lines) if (a < t - 0.5 && b > t + 0.5) { t = b; moved = true; }
    }
    pad = t - max;
    if (pad > vr.height * 0.5) pad = 0;
  }
  f.dataset.endPad = pad.toFixed(2);
  cc.style.paddingBottom = (base + pad) + 'px';
  const hidden = bottom - vr.bottom;
  f.dataset.hidden = hidden.toFixed(1);
  const more = hidden >= 16;
  f.style.visibility = more ? 'visible' : 'hidden';
  if (!more) return;
  const pr = f.parentElement.getBoundingClientRect(), pcs = getComputedStyle(f.parentElement);
  const h = f.getBoundingClientRect().height || 64;
  f.style.left = (vr.left - pr.left - px(pcs.borderLeftWidth)) + 'px';
  f.style.width = vr.width + 'px';
  f.style.top = (vr.bottom - h - pr.top - px(pcs.borderTopWidth)) + 'px';
  f.style.right = 'auto'; f.style.bottom = 'auto';
}
// UI Toolkit's ScrollView: a scroller shows when its visibility is Auto and the content's bounding box
// (every child box, absolutely placed hit boxes included, down to a box that clips) is larger than the
// viewport, or when it is AlwaysVisible. The scroller takes room from the viewport.
function scrollers(sv) {
  const vp = sv.querySelector(':scope > .unity-scroll-view__content-viewport');
  const cc = vp && vp.querySelector(':scope > .unity-scroll-view__content-container');
  if (!cc) return;
  const box = { l: 1e9, t: 1e9, r: -1e9, b: -1e9 };
  const add = e => {
    for (const c of e.children) {
      const cs = getComputedStyle(c);
      if (cs.display === 'none') continue;
      const r = c.getBoundingClientRect();
      box.l = Math.min(box.l, r.left); box.t = Math.min(box.t, r.top); box.r = Math.max(box.r, r.right); box.b = Math.max(box.b, r.bottom);
      if (cs.overflow !== 'hidden') add(c);
    }
  };
  const cr = cc.getBoundingClientRect();
  box.l = cr.left; box.t = cr.top; box.r = cr.right; box.b = cr.bottom;
  add(cc);
  const vr = vp.getBoundingClientRect();
  const need = (vis, over) => vis === 'AlwaysVisible' || (vis !== 'Hidden' && over > 0.5);
  const h = need(sv.dataset.hsv || 'Auto', (box.r - box.l) - vr.width);
  const v = need(sv.dataset.vsv || 'Auto', (box.b - box.t) - vr.height);
  if (h && !sv.querySelector(':scope > .ut-hscroller')) {
    const bar = document.createElement('div'); bar.className = 'ut-hscroller'; sv.appendChild(bar);
  }
  if (v && !sv.querySelector(':scope > .ut-vscroller')) {
    const bar = document.createElement('div'); bar.className = 'ut-vscroller'; sv.appendChild(bar);
  }
  sv.dataset.scrollers = (h ? 'h' : '') + (v ? 'v' : '');
}
// RfPress: .97 when pressed, up to 480 wide (UiMotionSpec.PressScaleMaxWidth), on the layout width.
// A still shows the settled state: the class lands without playing the 70 ms press transition (the
// snapshot test waits frames for it; a screenshot taken mid-transition caught a 0.98 scale).
function pressScale(e) {
  e.style.transition = 'none';
  e.classList.toggle('rf-press-scale', e.offsetWidth <= 480);
  void e.getBoundingClientRect();
  e.style.transition = '';
}
// RfTopBand.FitWrap: the band wraps (flex-wrap) when its utilities can't sit beside a 360 title; wrapped,
// the utilities sit on a second line and get 12 under them.
function bandWrap(band) {
  const t = band.querySelector(':scope > .rf-topband__titles'), u = band.querySelector(':scope > .rf-topband__utils');
  if (!t || !u) return;
  const wrapped = u.children.length > 0 && shown(u) && u.getBoundingClientRect().top >= t.getBoundingClientRect().bottom - 1;
  band.classList.toggle('rf-topband--wrapped', wrapped);
}
// RfScrollClip.Refresh: the viewport's bottom edge moves up off any ink it would cut (a label's text box,
// a glyph, a picture, a control's frame), never by more than half the viewport. While 16 or more units
// wait below, an item is whole or out of view (its border box) and the cut leaves the 56-unit band the
// MORE cue takes; the content's end gets padding so its last scroll position starts on an item's edge.
// The preview is never scrolled (offset 0): the snapshot test's _end captures show the scrolled state.
const CLIP_FRAMES = ['rf-toggle', 'rf-seg', 'rf-ibtn', 'rf-field', 'rf-tag', 'rf-meter', 'rf-slider',
                     'rf-btn--primary', 'rf-btn--secondary', 'rf-btn--paper'];
const CLIP_ITEMS = ['rf-mode', 'rf-weapon', 'rf-seat', 'rf-lrow', 'rf-stepper', 'rf-toast', 'rf-ecard', 'rf-arplate', 'rf-plate'];
const CLIP_MIN_HIDDEN = 16, CLIP_CUE_BAND = 56;
function inkSpans(cc, top) {
  const ink = [], items = [], boxes = [];
  let left = Infinity, right = -Infinity;
  const walk = e => {
    let lo = Infinity, hi = -Infinity;
    for (const c of e.children) {
      const cs = getComputedStyle(c);
      if (cs.display === 'none' || cs.visibility === 'hidden' || parseFloat(cs.opacity) === 0) continue;
      const tag = c.tagName.toLowerCase();
      let isInk = false, text = false;
      if (tag === 'ut-label') { isInk = text = c.textContent.trim().length > 0; }
      else if (tag === 'ut-rficon') isInk = true;
      else if (cs.backgroundImage && cs.backgroundImage !== 'none') isInk = true;
      else isInk = CLIP_FRAMES.some(k => c.classList.contains(k));
      if (isInk) {
        const r = c.getBoundingClientRect();
        let y0 = r.top, y1 = r.bottom;
        if (text) { y0 += px(cs.paddingTop) + px(cs.borderTopWidth); y1 -= px(cs.paddingBottom) + px(cs.borderBottomWidth); }
        if (y1 > y0) {
          ink.push([y0 - top, y1 - top]); lo = Math.min(lo, y0 - top); hi = Math.max(hi, y1 - top);
          left = Math.min(left, r.left); right = Math.max(right, r.right);
        }
      }
      if (tag === 'ut-label') continue;
      const [a, b] = walk(c);
      if (a >= b) continue;
      lo = Math.min(lo, a); hi = Math.max(hi, b);
      if (!CLIP_ITEMS.some(k => c.classList.contains(k))) continue;
      items.push([a, b]);
      const br = c.getBoundingClientRect();
      boxes.push([br.top - top, br.bottom - top]);
      left = Math.min(left, br.left); right = Math.max(right, br.right);
    }
    return [lo, hi];
  };
  walk(cc);
  return { ink, items, boxes, left, right };
}
function clipSnap(spans, from, natural) {
  let y = from, moved = true;
  while (moved) {
    moved = false;
    for (const [a, b] of spans) if (a < y - 0.5 && b > y + 0.5) { y = a; moved = true; }
  }
  return y < natural * 0.5 ? natural : y;
}
// RfScrollClip.Edge and Next: the first position at or after t that no span crosses, then on to where the
// next span starts (the 8 of air under the top band shows the gap between items).
function clipEdge(spans, t) {
  let moved = true;
  while (moved) {
    moved = false;
    for (const [a, b] of spans) if (a < t - 0.5 && b > t + 0.5) { t = b; moved = true; }
  }
  return t;
}
function clipNext(spans, t) {
  let next = Infinity;
  for (const [a] of spans) if (a >= t - 0.5 && a < next) next = a;
  return next;
}
const CLIP_TOP_BAND = 48, CLIP_CUE_W = 96, CLIP_CUE_H = 40, CLIP_CUE_AIR = 8;
function scrollClip(c) {
  let sv = c.previousElementSibling;
  while (sv && !sv.classList.contains('unity-scroll-view')) sv = sv.previousElementSibling;
  const vp = sv && sv.querySelector(':scope > .unity-scroll-view__content-viewport');
  const cc = vp && vp.querySelector(':scope > .unity-scroll-view__content-container');
  if (!cc) return;
  // Natural height from the viewport's box (here the scroll view itself), not its own height plus the
  // margin last set: in Unity two geometry callbacks in one pass read a stale viewport that way.
  const vr = vp.getBoundingClientRect();
  const box = vp.parentElement, bs = getComputedStyle(box);
  const natural = box.getBoundingClientRect().bottom - px(bs.borderBottomWidth) - px(bs.paddingBottom) - vr.top;
  if (!(natural > 0)) return;
  const offset = vp.scrollTop || 0;
  const { ink, items, boxes, left, right } = inkSpans(cc, vr.top - offset);
  // The content's bottom: the lowest item's border box or ink, in the content's own space (not a trailing margin,
  // the container's padding, or the foot of a wrap's own box, which runs past its last row by that row's margins);
  // its end, margin in.
  const cr = cc.getBoundingClientRect();
  let bottom = 0, end = 0;
  for (const k of cc.children) {
    if (!shown(k)) continue;
    const kb = k.getBoundingClientRect().bottom - cr.top;
    bottom = Math.max(bottom, kb);
    end = Math.max(end, kb + px(getComputedStyle(k).marginBottom));
  }
  const inkFoot = ink.concat(boxes).reduce((m, s) => Math.max(m, s[1]), -Infinity);
  if (inkFoot > -Infinity) bottom = inkFoot;
  let cut = clipSnap(ink.concat(items), natural, natural);
  const limit = natural - CLIP_CUE_BAND;
  if (bottom - cut >= CLIP_MIN_HIDDEN && limit >= natural * 0.5) {
    let whole = clipSnap(ink.concat(boxes), limit, natural);
    if (whole >= natural) whole = clipSnap(ink.concat(items), limit, natural);
    if (whole < natural) cut = whole;
  }
  const hides = bottom - cut >= CLIP_MIN_HIDDEN;
  const restMargin = Math.max(0, natural - cut);
  c.dataset.hides = hides ? '1' : '0';
  c.dataset.restMargin = restMargin.toFixed(2);
  c.dataset.natural = natural.toFixed(2);
  c.dataset.bottom = bottom.toFixed(2);
  // RfScrollClip.Pad: the end is seen in the whole view (the band to the natural bottom). Only a list whose
  // rest view hides content, 16 or more from its end, is padded, so that its last scroll position puts an
  // item's edge under the top band, at most 8 below it.
  const base = c.dataset.basePad !== undefined ? parseFloat(c.dataset.basePad) : px(getComputedStyle(cc).paddingBottom);
  c.dataset.basePad = base;
  const height = end + base + px(getComputedStyle(cc).borderBottomWidth);
  const max = height - natural;
  let pad = 0;
  if (hides && max >= CLIP_MIN_HIDDEN && natural > CLIP_CUE_BAND) {
    // Every item whole or out of view; only a last item taller than the view under the band is cut on ink.
    let spans = boxes.concat(ink);
    let t = clipNext(spans, clipEdge(spans, max + CLIP_TOP_BAND));
    if (!(t < end - 0.5)) {
      spans = boxes.filter(([a, b]) => b - a <= natural - CLIP_CUE_BAND + 0.5).concat(ink);
      t = clipNext(spans, clipEdge(spans, max + CLIP_TOP_BAND));
    }
    if (t < end - 0.5) pad = Math.max(0, t - CLIP_CUE_BAND - max);
  }
  c.dataset.endPad = pad.toFixed(2);
  c.dataset.maxEnd = (max + pad).toFixed(2);
  cc.style.paddingBottom = (base + pad) + 'px';
  vp.style.marginBottom = restMargin + 'px';
  c.dataset.applied = restMargin.toFixed(2);
  // Laid over the viewport's natural box: the top band across its top, the cue at its foot on the ink's centre.
  const pr = c.parentElement.getBoundingClientRect(), pcs = getComputedStyle(c.parentElement);
  const v = vp.getBoundingClientRect();
  c.style.left = (v.left - pr.left - px(pcs.borderLeftWidth)) + 'px';
  c.style.width = v.width + 'px';
  c.style.top = (v.top - pr.top - px(pcs.borderTopWidth)) + 'px';
  c.style.height = natural + 'px';
  const cueEl = c.querySelector(':scope > .rf-scrollclip__cue');
  const centre = right > left ? (left + right) / 2 - v.left : v.width / 2;
  cueEl.style.left = Math.min(Math.max(0, centre - CLIP_CUE_W / 2), Math.max(0, v.width - CLIP_CUE_W)) + 'px';
  cueEl.style.top = (natural - CLIP_CUE_AIR - CLIP_CUE_H) + 'px';
  clipCues(c);
}
// RfScrollClip.Apply and ShowCue: scrolled to the position that shows the content's end at the view's natural
// bottom, a list that hid content at rest lets its clip go (the scroll clamps to that end, as Unity's scroller
// does), so its end runs from the band to the natural bottom; then the MORE cue while content waits below
// (and the band holds it), the top band while the view is scrolled at least 16.
function clipCues(c) {
  let sv = c.previousElementSibling;
  while (sv && !sv.classList.contains('unity-scroll-view')) sv = sv.previousElementSibling;
  const vp = sv && sv.querySelector(':scope > .unity-scroll-view__content-viewport');
  if (!vp || c.dataset.natural === undefined) return;
  let offset = vp.scrollTop || 0;
  // A list that shows all of it at rest scrolls no further than its last plate's foot (RfScrollClip.Apply).
  const cap = Math.max(0, parseFloat(c.dataset.bottom) - parseFloat(c.dataset.natural));
  if (c.dataset.hides !== '1' && offset > cap + 0.5) vp.scrollTop = offset = cap;
  const cc = vp.querySelector(':scope > .unity-scroll-view__content-container');
  const laidOut = cc.getBoundingClientRect().height - parseFloat(c.dataset.natural);
  const released = c.dataset.hides === '1' && (offset >= parseFloat(c.dataset.maxEnd) - 0.5 || offset >= laidOut - 0.5);
  const margin = released ? 0 : parseFloat(c.dataset.restMargin);
  vp.style.marginBottom = margin + 'px';
  c.dataset.applied = margin.toFixed(2);
  c.dataset.atEnd = released ? '1' : '0';
  offset = vp.scrollTop || 0;
  const more = parseFloat(c.dataset.bottom) - offset - (parseFloat(c.dataset.natural) - margin) >= CLIP_MIN_HIDDEN;
  c.dataset.more = more ? '1' : '0';
  const cue = more && margin >= CLIP_CUE_BAND - 0.5;
  c.querySelector(':scope > .rf-scrollclip__cue').style.display = cue ? '' : 'none';
  c.querySelector(':scope > .rf-scrollclip__top').style.display = offset >= CLIP_MIN_HIDDEN ? '' : 'none';
}
// The snapshot test's _end captures: every scroll view whose content runs past its viewport, scrolled to its
// end (UiV2SnapshotTests.ScrollToEnd), the cues following the scroll.
window.rfScrollEnd = () => {
  let moved = false;
  for (const sv of document.querySelectorAll('.unity-scroll-view')) {
    if (!shown(sv)) continue;
    const vp = sv.querySelector(':scope > .unity-scroll-view__content-viewport');
    const cc = vp && vp.querySelector(':scope > .unity-scroll-view__content-container');
    if (!cc) continue;
    const end = cc.getBoundingClientRect().height - vp.getBoundingClientRect().height;
    if (!(end >= 1)) continue;
    vp.scrollTop = end;
    moved = true;
  }
  for (const c of document.querySelectorAll('ut-rfscrollclip')) clipCues(c);
  for (const f of document.querySelectorAll('ut-rfscrollfade')) fade(f);
  return moved;
};
// RfTopBand.FitEyebrow: an eyebrow of groups that does not fit on one line breaks only between its groups,
// the dot going at the break.
function fitEyebrow(l) {
  const groups = JSON.parse(l.dataset.groups);
  const run = l.querySelector('ut-run') || l;
  if (l.dataset.full === undefined) l.dataset.full = run.textContent;
  const full = l.dataset.full;
  const cs = getComputedStyle(l);
  const width = l.getBoundingClientRect().width - px(cs.paddingLeft) - px(cs.paddingRight);
  run.textContent = textWidth(l, full) <= width + 0.5 ? full : groups.join('\\n');
}
// RfListRow.FitWide: at LARGE and LARGEST a wide row's control column is 480 (LARGE) or 560 (LARGEST) beside its
// text, and the row stacks its control under its text only when the text does not fit beside that column: its
// name on one line and its description in at most two. If one wide row of a list must stack, its wide
// siblings stack with it.
const CONTROL_GAP = 32;
const block = document.createElement('div');
block.style.cssText = 'position:absolute;left:-99999px;top:0;white-space:normal;visibility:hidden;overflow-wrap:break-word';
function textLines(label, text, width) {
  if (width <= 0) return Infinity;
  if (!block.parentNode) document.body.appendChild(block);
  const cs = getComputedStyle(label);
  for (const k of ['fontFamily', 'fontWeight', 'fontStretch', 'fontSize', 'letterSpacing', 'lineHeight', 'fontFeatureSettings', 'fontVariantLigatures'])
    block.style[k] = cs[k];
  block.style.width = (width - px(cs.paddingLeft) - px(cs.paddingRight)) + 'px';
  block.textContent = 'Ag';
  const one = block.getBoundingClientRect().height;
  block.textContent = text;
  return one > 0 ? Math.round(block.getBoundingClientRect().height / one) : 1;
}
function wideNeed(row) {
  const larger = row.closest('.rf-text--l, .rf-text--xl');
  if (!larger) return false;
  const largest = larger.classList.contains('rf-text--xl');
  const cs = getComputedStyle(row);
  const width = row.getBoundingClientRect().width - px(cs.paddingLeft) - px(cs.paddingRight) - px(cs.borderLeftWidth) - px(cs.borderRightWidth);
  if (!(width > 0)) return null;  // not laid out (a page not shown): FitWide waits for its layout
  const col = width - CONTROL_GAP - (largest ? 560 : 480);
  const name = row.querySelector('.rf-lrow__name'), desc = row.querySelector('.rf-lrow__desc');
  const descRow = row.querySelector('.rf-lrow__descrow'), lock = row.querySelector('.rf-lrow__lock');
  if (col <= 0) return true;
  if (name && name.textContent) {
    const ncs = getComputedStyle(name);
    if (textWidth(name, name.textContent) + px(ncs.paddingLeft) + px(ncs.paddingRight) > col + 0.5) return true;
  }
  if (shown(descRow) && desc && desc.textContent)
    return textLines(desc, desc.textContent, col - (shown(lock) ? outerW(lock) : 0)) > 2;
  return false;
}
function wideFitAll() {
  const lists = new Map();
  for (const r of document.querySelectorAll('.rf-lrow--wide')) {
    const p = r.parentElement;
    if (!lists.has(p)) lists.set(p, []);
    lists.get(p).push(r);
  }
  for (const rows of lists.values()) {
    const need = rows.map(wideNeed);
    if (need.some(n => n === null)) continue;
    const stack = need.some(n => n);
    for (const r of rows) r.classList.toggle('rf-lrow--stack', stack);
  }
}
// RfProgressStepper.FitSyncWidth: the third step's label is as wide as its wider word.
function fitWidest(l) {
  const cs = getComputedStyle(l);
  const w = Math.max(...JSON.parse(l.dataset.widest).map(t => textWidth(l, t)));
  l.style.minWidth = Math.ceil(w + px(cs.paddingLeft) + px(cs.paddingRight) + px(cs.borderLeftWidth) + px(cs.borderRightWidth)) + 'px';
}
// RfErrorCard.FitTitle: the name keeps the most letters for which its word fits the title's line.
function fitTitle(t) {
  const fits = JSON.parse(t.dataset.titleFits);
  const cs = getComputedStyle(t);
  const line = t.getBoundingClientRect().width - px(cs.paddingLeft) - px(cs.paddingRight);
  let pick = fits[fits.length - 1][0];
  for (const [title, word] of fits) if (textWidth(t, word) <= line + 0.5) { pick = title; break; }
  const run = t.querySelector('ut-run') || t;
  run.textContent = pick;
}
// Yoga measures a child of a row (its flex basis) at most as wide as the row's content box, unless the
// child has a width of its own: a button with a long label in an error card's action row wraps its label
// there, where a browser takes the label's one-line width and runs the button past the row.
function yogaClamp() {
  for (const e of document.querySelectorAll('#rf-panel .ut')) {
    const p = e.parentElement;
    if (!p || !p.classList.contains('ut')) continue;
    const pcs = getComputedStyle(p);
    if (!pcs.flexDirection.startsWith('row') || pcs.display !== 'flex' || pcs.overflow === 'scroll') continue;
    const cs = getComputedStyle(e);
    if (cs.position === 'absolute' || cs.display === 'none') continue;
    const m = e.computedStyleMap();
    if (String(m.get('width')) !== 'auto' || String(m.get('flex-basis')) !== 'auto' || String(m.get('max-width')) !== 'none') continue;
    e.style.maxWidth = '100%';
  }
}
window.rfLayout = () => {
  yogaClamp();
  for (const l of document.querySelectorAll('.rf-topband__eyebrow[data-groups]')) fitEyebrow(l);
  for (const b of document.querySelectorAll('.rf-topband')) bandWrap(b);
  for (const e of document.querySelectorAll('.rf-pressable')) pressScale(e);
  for (const t of document.querySelectorAll('[data-title-fits]')) fitTitle(t);
  for (let pass = 0; pass < 2; pass++) for (const s of document.querySelectorAll('.rf-seat')) seatFit(s);
  for (const s of document.querySelectorAll('.rf-btn__sub[data-sub-short]')) fitSub(s);
  for (const b of document.querySelectorAll('.rf-btn')) fitLabel(b);
  wideFitAll();
  for (const l of document.querySelectorAll('[data-widest]')) fitWidest(l);
  for (let pass = 0; pass < 2; pass++) for (const c of document.querySelectorAll('ut-rfscrollclip')) scrollClip(c);
  for (const sv of document.querySelectorAll('.unity-scroll-view')) scrollers(sv);
  for (const f of document.querySelectorAll('ut-rfscrollfade')) fade(f);
};
document.fonts.ready.then(window.rfLayout);
})();
"""


def page_html(nodes, css, panel_w, panel_h, hair, variant="default", backdrop=None):
    classes, extra = VARIANTS[variant]
    for n in nodes:
        if "rf-v2" in n.classes:
            for c in ("rf-dpr--s", "rf-dpr--sm", "rf-dpr--m", "rf-dpr--l"):
                n.cls(c, c == hair)
            for c in VARIANT_CLASSES:
                n.cls(c, c in classes)
    body = "".join(to_html(n) for n in nodes)
    ground = ""
    if variant == "room" and backdrop:
        # The room behind the shell's veil at the Room scrim (.42 in a browser's sRGB, .66 on the phone).
        ground = (f"background: linear-gradient(rgba(14,15,16,.42), rgba(14,15,16,.42)), "
                  f"url('file://{html.escape(os.path.abspath(backdrop))}') center / cover no-repeat;")
    return (f'<!DOCTYPE html><html><head><meta charset="utf-8"><style>{BASE_CSS}\n{font_faces()}\n{css}\n{extra}</style></head>'
            f'<body><ut-panel id="rf-panel" class="ut" style="width:{panel_w}px;height:{panel_h}px;{ground}">{body}</ut-panel>'
            f'<script>{PAGE_SCRIPT}</script></body></html>')


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--uxml", default=DEFAULT_UXML)
    ap.add_argument("--out", default=os.path.join(REPO, "Temp", "uxml_preview"))
    ap.add_argument("--sizes", default="2340x1080,1334x750")
    ap.add_argument("--pages", default="")
    ap.add_argument("--variants", default="default", help="comma list of " + ",".join(VARIANTS))
    ap.add_argument("--backdrop", help="a room photo for the room variant (local only, never committed)")
    ap.add_argument("--html-only", action="store_true")
    ap.add_argument("--dump-tree")
    ap.add_argument("--end", action="store_true",
                    help="also capture each page scrolled to the end (_end), as the snapshot test does at LARGE and LARGEST")
    a = ap.parse_args()

    nodes, sheets = load_uxml(a.uxml)
    css = "\n".join(uss_to_css(s) for s in sheets)
    if DEAD_SELECTORS:
        # A selector through a content container never matches on a device: fail, as the gate does.
        for d in sorted(set(DEAD_SELECTORS)):
            print("uxml_preview: never matches in UI Toolkit (through a content container): " + d, file=sys.stderr)
        return 3
    if a.dump_tree:
        lines = []
        for n in nodes:
            dump(n, 0, lines)
        with open(a.dump_tree, "w", encoding="utf-8") as fh:
            fh.write("\n".join(lines) + "\n")
        print("tree:", a.dump_tree)
    pages = find_pages(nodes)
    wanted = [p for p in a.pages.split(",") if p]
    os.makedirs(a.out, exist_ok=True)
    jobs = []
    stem = os.path.splitext(os.path.basename(a.uxml))[0].lower()
    variants = [v for v in a.variants.split(",") if v]
    for v in variants:
        if v not in VARIANTS:
            raise SystemExit(f"uxml_preview: unknown variant {v}; known: {', '.join(VARIANTS)}")
        if v == "room" and not a.backdrop:
            raise SystemExit("uxml_preview: the room variant needs --backdrop PHOTO")
    for size in a.sizes.split(","):
        w, h = (int(v) for v in size.split("x"))
        pw, ph, scale = panel_size(w, h)
        targets = pages or [None]
        for variant in variants:
            for pg in targets:
                pname = (pg.name or "page").replace("page-", "") if pg else stem
                if wanted and pname not in wanted:
                    continue
                for other in pages:
                    other.cls("rf-gal-page--hidden", other is not pg)
                doc = page_html(nodes, css, pw, ph, hairline_class(scale), variant, a.backdrop)
                base = f"{stem}_{pname}_{w}x{h}" + ("" if variant == "default" else "_" + variant)
                hp = os.path.join(a.out, base + ".html")
                with open(hp, "w", encoding="utf-8") as fh:
                    fh.write(doc)
                jobs.append({"html": hp, "png": os.path.join(a.out, base + ".png"), "width": pw, "height": ph, "scale": scale,
                             "variant": variant})
                if a.end:
                    jobs.append({"html": hp, "png": os.path.join(a.out, base + "_end.png"), "width": pw, "height": ph,
                                 "scale": scale, "variant": variant, "end": True})
    if a.html_only:
        print(f"{len(jobs)} html files in {a.out}")
        return 0
    node = shutil.which("node")
    if not node:
        raise SystemExit("uxml_preview: node is required (with the playwright module) to screenshot")
    job_file = os.path.join(a.out, "jobs.json")
    with open(job_file, "w") as fh:
        json.dump(jobs, fh)
    r = subprocess.run([node, NODE_SCRIPT, job_file], capture_output=True, text=True)
    sys.stdout.write(r.stdout)
    if r.returncode != 0:
        sys.stderr.write(r.stderr)
        return r.returncode
    return 0


if __name__ == "__main__":
    sys.exit(main())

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

Usage:
  python3 tools/ui/uxml_preview.py [--uxml Gallery.uxml] [--out DIR] [--sizes 2340x1080,1334x750]
                                   [--pages lobby,modes] [--html-only] [--dump-tree FILE]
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


def caps(s):
    if not s:
        return s or ""
    out = []
    for c in s:
        o = ord(c)
        if 0x61 <= o <= 0x7A or (0xE0 <= o <= 0xFE and o != 0xF7):
            out.append(chr(o - 32))
        elif 0x100 <= o <= 0x17F:
            out.append(c.upper())
        else:
            out.append(c)
    return "".join(out)


def panel_size(w, h):
    """PanelSettings ScaleWithScreenSize, match 0.5: scale = sqrt(w/1920 * h/1080)."""
    scale = ((w / REFERENCE[0]) * (h / REFERENCE[1])) ** 0.5
    return round(w / scale), round(h / scale), scale


def hairline_class(scale):
    if scale < 0.85:
        return "rf-dpr--s"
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
    n = Node("Label", "unity-text-element unity-label " + (classes or ""), text or "")
    if parent is not None:
        parent.add(n)
    return n


def icon(parent, name, size=40, classes="", keyline=0.0):
    n = Node("RfIcon", "rf-icon " + (classes or ""))
    n.svg = (name, keyline)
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
    return icon(None, a.get("icon"), size, keyline=f(a, "keyline", 0.0))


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
    n = Node("RfButton", "rf-btn")
    for v in ("Primary", "Secondary", "Tertiary", "Paper"):
        n.cls("rf-btn--" + v.lower(), v == variant)
    n.cls("rf-btn--inline", inline).cls("rf-btn--disabled", disabled).cls("rf-btn--loading", loading)
    n.cls("rf-btn--destructive", destructive).cls("rf-btn--start", b(a, "align-start"))
    n.cls("rf-is-pressed", b(a, "pressed")).cls("rf-btn--two", bool(sub)).cls("rf-btn--progress", progress >= 0)
    row = el(n, "rf-btn__row")
    icon(row, "warn" if destructive else ic, 40, "rf-btn__icon")
    label(row, caps(text), "rf-btn__label rf-t-label")
    label(n, caps(sub), "rf-btn__sub rf-t-label").hide(not sub)
    if inline:
        el(n, "rf-btn__hit")
    if progress >= 0:
        bar = el(n, "rf-btn__bar")
        el(bar, "rf-btn__bar-fill").style["scale"] = f"{min(1, max(0, progress)):g} 1"
    if loading:
        m = el(n, "rf-btn__meter")
        m.add(x_RfMeter({"segments": "3", "value": "1"}))
    return n


def x_RfIconButton(a):
    n = Node("RfIconButton", "rf-ibtn")
    hit(n, 96)
    icon(n, a.get("icon"), 40)
    n.cls("rf-ibtn--sec", b(a, "secondary")).cls("rf-ibtn--disabled", b(a, "disabled")).cls("rf-is-pressed", b(a, "pressed"))
    return n


def x_RfTag(a):
    variant = a.get("variant", "Line")
    n = Node("RfTag", "rf-tag rf-tag--" + variant.lower())
    ic = a.get("icon") or ("check" if variant == "Ok" else "warn" if variant == "Warn" else None)
    icon(n, ic, 32, "rf-tag__icon")
    label(n, caps(a.get("text", "")), "rf-tag__text rf-t-label")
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
    icon(d, {"Up": "up", "Down": "down"}.get(direction), 32)
    label(d, a.get("delta", ""), "rf-t-data")
    d.hide(direction == "None")
    n.add(x_RfBar({"stat": "true", "value": a.get("fill", "0"), "tick": a.get("tick", "-1")}))
    return n


def x_RfTopBand(a):
    nav = a.get("nav", "Back")
    n = Node("RfTopBand", "rf-topband")
    n.cls("rf-topband--no-nav", nav == "None")
    n.add(x_RfIconButton({"icon": "close" if nav == "Close" else "back"})).hide(nav == "None")
    t = el(n, "rf-topband__titles")
    label(t, caps(a.get("eyebrow", "")), "rf-topband__eyebrow rf-t-eyebrow").hide(not a.get("eyebrow"))
    label(t, caps(a.get("title", "")), "rf-topband__title rf-t-ctitle")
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
    "NeedsSync": ("Line", "seat.status.needs_sync"), "Synced": ("Ok", "seat.status.synced"),
    "AtBase": ("Ok", "seat.status.at_base"), "Reconnecting": ("Warn", "seat.status.rejoining"),
    "Host": ("Line", "seat.status.host"),
}


def status_tag(status):
    v, key = STATUS.get(status, ("Line", None))
    return x_RfTag({"variant": v, "text": S(key) if key else ""}).hide(status in ("None", "Syncing"))


def x_RfSeat(a):
    status, face, you, is_open = a.get("status", "None"), a.get("face", "Shown"), b(a, "you"), b(a, "open")
    n = Node("RfSeat", "rf-seat")
    n.cls("rf-seat--open", is_open)
    body = el(n, "rf-seat__body").hide(is_open)
    l1 = el(body, "rf-seat__l1")
    label(l1, caps(a.get("player", "")), "rf-seat__name rf-t-name")
    marks = el(l1, "rf-seat__marks")
    icon(marks, "faceblur" if face == "Blurred" else "face", 32, "rf-seat__face").hide(face == "None")
    icon(marks, "rec", 24, "rf-recdot").hide(not b(a, "rec"))
    l2 = el(body, "rf-seat__l2")
    l2.add(status_tag(status))
    meter = l2.add(x_RfMeter({"compact": "true", "value": a.get("sync", "0")}))
    meter.cls("rf-seat__meter").hide(status != "Syncing")
    el(l2, "rf-seat__kit").hide()
    op = el(n, "rf-seat__open rf-row").hide(not is_open)
    icon(op, "plus", 32)
    label(op, caps(S("seat.open")), "rf-t-label")
    if you:
        n.add(x_RfBrackets({}, "Tight")).hide(is_open)
    return n


def x_RfArPlate(a):
    team, status, mvp = a.get("team", "Ally"), a.get("status", "None"), b(a, "mvp")
    n = Node("RfArPlate", "rf-arplate")
    icon(n, "crown", 48, "rf-arplate__crown", keyline=2.4 * 48 / 24 / 2).hide(not mvp)
    p = el(n, "rf-arplate__plate")
    mark(p, team)
    label(p, caps(a.get("player", "")), "rf-arplate__name rf-t-name")
    p.add(status_tag("None" if mvp else status))
    p.add(x_RfTag({"variant": "Ink", "text": S("plate.mvp")})).hide(not mvp)
    stem = el(n, "rf-arplate__stem")
    if "stem" in a:
        s = f(a, "stem", 48)
        stem.style["height"] = f"{s:g}px"
        stem.hide(s <= 0)
    n.cls("rf-arplate--mvp", mvp)
    return n


def x_RfProgressStepper(a):
    step = i(a, "step", 0)
    n = Node("RfProgressStepper", "rf-pstep")
    for k, name in enumerate(S(f"join.step.{s}") for s in ("found", "joined", "syncing", "ready")):
        if k > 0:
            el(n, "rf-pstep__sep")
        s = el(n, "rf-pstep__step")
        s.cls("rf-pstep__step--done", k < step).cls("rf-pstep__step--now", k == step).cls("rf-pstep__step--todo", k > step)
        icon(s, "check", 32).hide(not k < step)
        label(s, caps(name), "rf-pstep__text rf-t-label")
        if k == 2:
            m = n.add(x_RfMeter({"value": a.get("sync", "0")}))
            m.cls("rf-pstep__meter").hide(step != 2)
    return n


def x_RfModeCard(a):
    unavailable, best_for = a.get("unavailable", ""), i(a, "best-for", 0)
    off = bool(unavailable)
    best = not off and best_for > 0
    n = Node("RfModeCard", "rf-mode")
    n.cls("rf-mode--unavailable", off).cls("rf-picked", b(a, "picked") and not off)
    el(n, "rf-rail").hide(not b(a, "current"))
    icon(n, a.get("icon"), 64, "rf-mode__icon")
    label(n, caps(a.get("mode", "")), "rf-mode__name rf-t-ctitle")
    foot = el(n, "rf-mode__foot")
    label(foot, unavailable if off else a.get("rule", ""), "rf-mode__rule rf-t-body").hide(best)
    bb = el(foot, "rf-mode__best").hide(not best)
    icon(bb, "check", 32)
    label(bb, caps(S("mode.best_for", best_for)), "rf-t-label")
    return n


def x_RfWeaponCard(a):
    n = Node("RfWeaponCard", "rf-weapon")
    n.cls("rf-picked", b(a, "picked"))
    el(n, "rf-rail").hide(not b(a, "equipped"))
    label(n, caps(a.get("weapon-class", "")), "rf-weapon__class rf-t-eyebrow")
    el(n, "rf-weapon__img")
    label(n, caps(a.get("weapon", "")), "rf-weapon__name rf-t-label")
    return n


def x_RfValueStepper(a):
    lo, hi, st, raw = i(a, "min", 0), i(a, "max", 10), max(1, i(a, "step", 1)), i(a, "value", 0)
    hi = max(lo, hi)
    v = min(hi, max(lo, raw))
    n = Node("RfValueStepper", "rf-stepper")
    n.cls("rf-stepper--auto", b(a, "auto"))
    label(n, caps(a.get("label", "")), "rf-stepper__name rf-t-label")
    n.add(x_RfIconButton({"icon": "minus", "secondary": "true", "disabled": str(not v > lo).lower()}))
    txt = f"{v // 60}:{v % 60:02d}" if a.get("format") == "MinutesSeconds" else str(v)
    label(n, txt, "rf-stepper__value rf-t-data rf-t-data--48")
    n.add(x_RfIconButton({"icon": "plus", "secondary": "true", "disabled": str(not v < hi).lower()}))
    return n


def x_RfToggle(a):
    n = Node("RfToggle", "rf-toggle")
    el(n, "rf-toggle__knob")
    hit(n, 96)
    n.cls("rf-toggle--on", b(a, "on"))
    return n


def x_RfSegmented(a):
    n = Node("RfSegmented", "rf-seg")
    sel = i(a, "selected", 0)
    for k, opt in enumerate(a.get("options", "").split("|")):
        it = el(n, "rf-seg__item" + (" rf-seg__item--first" if k == 0 else ""))
        label(it, caps(opt), "rf-seg__text rf-t-label")
        el(it, "rf-seg__under")
        it.cls("rf-seg__item--on", k == sel)
    return n


def x_RfTabList(a):
    n = Node("RfTabList", "rf-tabs")
    sel = i(a, "selected", 0)
    for k, spec in enumerate(a.get("tabs", "").split("|")):
        bits = spec.split(":")
        t = el(n, "rf-tab")
        el(t, "rf-rail").hide(k != sel)
        icon(t, bits[1] if len(bits) > 1 else None, 40)
        label(t, caps(bits[0]), "rf-tab__text rf-t-label")
        t.cls("rf-tab--on", k == sel)
    return n


def x_RfSlider(a):
    v = min(1, max(0, f(a, "value", 0)))
    n = Node("RfSlider", "rf-slider")
    el(n, "rf-slider__track")
    el(n, "rf-slider__fill").style["scale"] = f"{v:g} 1"
    ticks = el(n, "rf-slider__ticks")
    count = i(a, "ticks", 0)
    for k in range(count):
        el(ticks, "rf-slider__tick").style["left"] = f"{50 if count == 1 else 100 * k / (count - 1):g}%"
    el(n, "rf-slider__thumb").style["left"] = f"{v * 100:g}%"
    return n


def x_RfField(a):
    n = Node("RfField", "rf-field")
    tf = n.add(Node("TextField", "unity-base-field unity-base-text-field unity-text-field rf-field__input rf-t-field"))
    inp = el(tf, "unity-base-text-field__input unity-text-field__input")
    label(inp, a.get("value", ""), "")
    h = label(n, a.get("hint", ""), "rf-field__hint rf-t-field")
    h.style.update({"position": "absolute", "left": "24px"})
    h.hide(bool(a.get("value")))
    return n


def x_RfListRow(a):
    n = Node("RfListRow", "rf-lrow")
    t = el(n, "rf-lrow__text")
    label(t, caps(a.get("label", "")), "rf-lrow__name rf-t-label")
    label(t, a.get("desc", ""), "rf-lrow__desc rf-t-body").hide(not a.get("desc"))
    n.content = el(n, "rf-lrow__ctl")
    cw = f(a, "control-width", 0)
    if cw > 0:
        n.content.style["width"] = f"{cw:g}px"
    return n


def x_RfNoticePlate(a):
    n = Node("RfNoticePlate", "rf-notice")
    icon(n, a.get("icon", "info"), 40)
    label(n, a.get("text", ""), "rf-notice__text rf-t-body rf-t-body--ink")
    return n


def x_RfToastHost(a):
    n = Node("RfToastHost", "rf-toasts")
    t = el(n, "rf-toast").hide(not a.get("preview-text"))
    icon(t, "info", 40, "rf-toast__icon")
    tx = el(t, "rf-toast__text")
    label(tx, caps(a.get("preview-text", "")), "rf-toast__title rf-t-label")
    label(tx, a.get("preview-detail", ""), "rf-toast__detail rf-t-body").hide(not a.get("preview-detail"))
    return n


def x_RfDialog(a):
    kind = a.get("action-kind", "Destructive")
    n = Node("RfDialog", "rf-dialog-layer")
    card = el(n, "rf-dialog")
    label(card, caps(a.get("title", "")), "rf-dialog__title rf-t-title")
    label(card, a.get("body", ""), "rf-dialog__body rf-t-body")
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
    icon(hd, a.get("icon"), 48)
    label(hd, caps(a.get("kind", "")), "rf-ecard__kind rf-t-eyebrow")
    label(n, caps(a.get("title", "")), "rf-ecard__title rf-t-ctitle")
    label(n, a.get("body", ""), "rf-ecard__body rf-t-body")
    acts = el(n, "rf-ecard__actions")
    variant = {"Primary": "Primary", "Tertiary": "Tertiary"}.get(kind, "Secondary")
    acts.add(x_RfButton({"text": a.get("action", "OK"), "variant": variant, "inline": "true",
                         "align-start": str(kind == "Tertiary").lower()}))
    p = f(a, "progress", -1)
    pr = el(n, "rf-ecard__progress").hide(p < 0)
    pr.style["scale"] = f"{min(1, max(0, p)):g} 1"
    return n


def x_RfBackdrop(a):
    return Node("RfBackdrop", "rf-backdrop")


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
    else:
        raise SystemExit(f"uxml_preview: no expansion for <{tag}>: add one mirroring its C# build")
    for c in a.get("class", "").split():
        n.cls(c)
    n.style.update(parse_style(a.get("style")))
    n.name = a.get("name")
    for child in xml_el:
        c = build(child, styles)
        if c is not None:
            n.content.add(c)
    return n


def load_uxml(path):
    root = ET.parse(path).getroot()
    styles = []
    kids = [c for c in (build(x, styles) for x in root) if c is not None]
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
DROP = ("-unity-text-generator", "-unity-overflow-clip-box", "-unity-paragraph-spacing", "-unity-font-style",
        "-unity-text-overflow-position", "-unity-slice", "-unity-background-image-tint-color", "cursor",
        "-unity-editor-text-rendering-mode", "-unity-text-outline", "-unity-text-auto-size")


def convert_decl(prop, value, uss_path):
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
    if prop == "-unity-background-scale-mode":
        return [("background-size", {"scale-to-fit": "contain", "scale-and-crop": "cover"}.get(value, "100% 100%")),
                ("background-repeat", "no-repeat"), ("background-position", "center")]
    if prop == "white-space":
        return [("white-space", "pre" if value == "nowrap" else "pre-wrap")]
    if prop.startswith(DROP):
        return []
    return [(prop, value)]


def convert_selector(sel):
    # USS type selectors (Label, TextField) become custom tag names, so specificity matches USS.
    sel = re.sub(r"(?<![\w.#:-])([A-Z][A-Za-z0-9]*)", lambda m: "ut-" + m.group(1).lower(), sel)
    sel = sel.replace(":checked", ".ut-checked").replace(":disabled", ".ut-disabled")
    sel = sel.replace(":focus", ".ut-focus").replace(":hover", ".ut-hover")
    return sel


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
        if decls:
            out.append(", ".join(convert_selector(s.strip()) for s in sel.split(",")) + " { " + "; ".join(decls) + "; }")
    return "\n".join(out)


BASE_CSS = """
html, body { margin: 0; padding: 0; background: #000; }
#rf-panel { position: relative; overflow: hidden; }
:where(.ut) { display: flex; flex-direction: column; flex-grow: 0; flex-shrink: 1; flex-basis: auto; flex-wrap: nowrap;
      position: relative; box-sizing: border-box; min-width: 0; min-height: 0; margin: 0; padding: 0;
      border: 0 solid #000; align-items: stretch; justify-content: flex-start; align-content: flex-start;
      }
#rf-panel { font-size: 12px; white-space: pre-wrap; -webkit-font-smoothing: antialiased; text-rendering: geometricPrecision;
      font-kerning: normal; font-variant-ligatures: common-ligatures; color: #000; }
:where(ut-label) { justify-content: var(--ut-valign, flex-start); }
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


def svg_for(name, keyline):
    d = ICONS.get(name)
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
            parts.append(f'<path d="{d}" fill="none" stroke="#0E0F10" stroke-width="{3 + 2 * keyline:g}" {common}/>')
        parts.append(f'<path d="{d}" fill="none" stroke="currentColor" stroke-width="3" {common}/>')
    return f'<svg viewBox="0 0 24 24" preserveAspectRatio="xMidYMid meet">{"".join(parts)}</svg>'


def to_html(n, depth=0):
    cls = " ".join(["ut"] + n.classes)
    style = "; ".join(f"{k}: {v}" for k, v in n.style.items())
    attrs = f' class="{html.escape(cls)}"'
    if style:
        attrs += f' style="{html.escape(style)}"'
    if n.name:
        attrs += f' data-name="{html.escape(n.name)}"'
    inner = ""
    if n.type == "RfIcon":
        inner = svg_for(*n.svg)
    elif n.text is not None:
        inner = html.escape(n.text)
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


def page_html(nodes, css, panel_w, panel_h, hair):
    for n in nodes:
        if "rf-v2" in n.classes:
            for c in ("rf-dpr--s", "rf-dpr--m", "rf-dpr--l"):
                n.cls(c, c == hair)
    body = "".join(to_html(n) for n in nodes)
    return (f'<!DOCTYPE html><html><head><meta charset="utf-8"><style>{BASE_CSS}\n{font_faces()}\n{css}</style></head>'
            f'<body><ut-panel id="rf-panel" class="ut" style="width:{panel_w}px;height:{panel_h}px">{body}</ut-panel></body></html>')


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--uxml", default=DEFAULT_UXML)
    ap.add_argument("--out", default=os.path.join(REPO, "Temp", "uxml_preview"))
    ap.add_argument("--sizes", default="2340x1080,1334x750")
    ap.add_argument("--pages", default="")
    ap.add_argument("--html-only", action="store_true")
    ap.add_argument("--dump-tree")
    a = ap.parse_args()

    nodes, sheets = load_uxml(a.uxml)
    css = "\n".join(uss_to_css(s) for s in sheets)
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
    for size in a.sizes.split(","):
        w, h = (int(v) for v in size.split("x"))
        pw, ph, scale = panel_size(w, h)
        targets = pages or [None]
        for pg in targets:
            pname = (pg.name or "page").replace("page-", "") if pg else stem
            if wanted and pname not in wanted:
                continue
            for other in pages:
                other.cls("rf-gal-page--hidden", other is not pg)
            doc = page_html(nodes, css, pw, ph, hairline_class(scale))
            base = f"{stem}_{pname}_{w}x{h}"
            hp = os.path.join(a.out, base + ".html")
            with open(hp, "w", encoding="utf-8") as fh:
                fh.write(doc)
            jobs.append({"html": hp, "png": os.path.join(a.out, base + ".png"), "width": pw, "height": ph, "scale": scale})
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

"""
One reading of tools/art/texture/finishes.json for every tool of the art pipeline v2: which finish a
part gets, the colour maths the table is written in (linear sRGB, luminance, CIE L*, CIELAB), and the
contrast test of the table's "pairs". bake_masks.py (Blender's Python), compose.py, gate v2
(quality_gate_v2.py) and the review board import it, so the bake, the composer and the gate can never
describe different parts or judge a pair differently, and the colour maths is written once. Standard
library; the colour functions take numpy arrays too when numpy is there.

    python3 -I tools/art/texture/finish_map.py --check      the pairs' at_targets agree with contrast()
    python3 -I tools/art/texture/finish_map.py --update     rewrite at_targets with contrast()
    python3 -I tools/art/texture/finish_map.py --parts <Name> <part ...>   how each part resolves

Part map (finishes.json weapons.<Name>.parts): each key names one or more parts and each value starts
with a finish id ("anod_hardcoat (batch A)"). A key may hold
  a plain part name          "receiver_upper"
  a list                     "hammer, trigger, safety_r/l, slide_stop"
  alternatives               "grip_r / grip_l"
  a side pair                "safety_r/l"           -> safety_r, safety_l
  a glob                     "screw_*"
  the weapon's default       "frame (default)"      -> frame, and every part no other key names
Rules are tried in the table's order; the first match wins; then the default. A part that resolves
only through the default is reported (resolve()["via_default"]) so a reviewer sees it, and a part
with no finish at all fails the bake and the composer.
"""
import fnmatch
import json
import math
import os
import re
import sys

try:
    import numpy as np
except ImportError:                       # the table checks need no numpy
    np = None

HERE = os.path.dirname(os.path.abspath(__file__))
TABLE = os.path.join(HERE, "finishes.json")
LUMA = (0.2126, 0.7152, 0.0722)


def load(path=None):
    with open(path or TABLE) as f:
        return json.load(f)


# ============================================================================= part -> finish


def parse_finish_map(table, name):
    """finishes.json weapons[name].parts -> ([(glob pattern, finish id), ...], (pattern, finish) default or None)."""
    w = table.get("weapons", {}).get(name)
    if not w:
        return [], None
    finishes = set(table["finishes"])
    rules, default = [], None
    for key, val in w.get("parts", {}).items():
        m = re.match(r"[a-z0-9_]+", val.strip())
        fin = m.group(0) if m else None
        if fin not in finishes:
            continue
        is_default = "(default)" in key
        key = re.sub(r"\([^)]*\)", "", key)
        for tok in re.split(r",|\s/\s", key):
            tok = tok.strip()
            if not tok:
                continue
            mm = re.match(r"^(\w+_)([a-z0-9]+)/([a-z0-9]+)$", tok)
            pats = [mm.group(1) + mm.group(2), mm.group(1) + mm.group(3)] if mm else [tok]
            for p in pats:
                rules.append((p, fin))
                if is_default:
                    default = (p, fin)
    return rules, default


def finish_of(part, rules, default):
    for pat, fin in rules:
        if fnmatch.fnmatchcase(part, pat):
            return fin
    return default[1] if default else None


def how_of(part, rules, default):
    """'rule <pattern>' when a key names the part (exactly or by glob), 'default' when only the
    weapon's default applies, None when nothing does."""
    for pat, fin in rules:
        if fnmatch.fnmatchcase(part, pat):
            return "rule " + pat
    return "default" if default else None


def resolve(table, name, parts, overrides=None):
    """{"finish": {part: finish or None}, "how": {part: ...}, "via_default": [...], "unassigned": [...]}.
    overrides ({part: finish}) win over the table (a bake config's finish_override)."""
    rules, default = parse_finish_map(table, name)
    out = {"finish": {}, "how": {}, "via_default": [], "unassigned": []}
    for p in parts:
        if overrides and p in overrides:
            out["finish"][p], out["how"][p] = overrides[p], "override"
            continue
        fin, how = finish_of(p, rules, default), how_of(p, rules, default)
        out["finish"][p], out["how"][p] = fin, how
        if fin is None:
            out["unassigned"].append(p)
        elif how == "default":
            out["via_default"].append(p)
    return out


# ============================================================================= colour


def _arr(v):
    return np is not None and isinstance(v, np.ndarray)


def srgb_to_linear(v):
    """sRGB-encoded 0..1 -> linear (a float, or a numpy array elementwise)."""
    if _arr(v):
        v = v.astype(np.float64, copy=False)
        return np.where(v <= 0.04045, v / 12.92, ((np.maximum(v, 0.04045) + 0.055) / 1.055) ** 2.4)
    v = float(v)
    return v / 12.92 if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4


def linear_to_srgb(v):
    if _arr(v):
        v = np.clip(v.astype(np.float64, copy=False), 0.0, 1.0)
        return np.where(v <= 0.0031308, 12.92 * v, 1.055 * np.power(v, 1 / 2.4) - 0.055)
    v = min(max(float(v), 0.0), 1.0)
    return 12.92 * v if v <= 0.0031308 else 1.055 * v ** (1 / 2.4) - 0.055


def luminance(rgb):
    """Linear sRGB -> relative luminance Y (an (..., 3) array -> (...))."""
    if _arr(rgb):
        return rgb[..., 0] * LUMA[0] + rgb[..., 1] * LUMA[1] + rgb[..., 2] * LUMA[2]
    return sum(c * w for c, w in zip(rgb, LUMA))


def lstar(y):
    """Relative luminance -> CIE L* (0..100)."""
    if _arr(y):
        y = y.astype(np.float64, copy=False)
        return np.where(y > 216.0 / 24389.0, 116.0 * np.cbrt(y) - 16.0, y * 24389.0 / 27.0)
    y = float(y)
    return 116.0 * y ** (1.0 / 3.0) - 16.0 if y > 216.0 / 24389.0 else y * 24389.0 / 27.0


def lab(rgb):
    """CIELAB (D65) of a linear sRGB colour."""
    r, g, b = (float(v) for v in rgb)
    X = (0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.95047
    Y = 0.2126 * r + 0.7152 * g + 0.0722 * b
    Z = (0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.08883

    def f(t):
        return t ** (1.0 / 3.0) if t > 216.0 / 24389.0 else (24389.0 / 27.0 * t + 16.0) / 116.0
    return 116.0 * f(Y) - 16.0, 500.0 * (f(X) - f(Y)), 200.0 * (f(Y) - f(Z))


# ============================================================================= contrast pairs


def judged(pair):
    """A pair the table asks to be judged on base values. "judged": false pairs are separated on screen
    by something the base maps do not carry (shadow, rub lines): reported, never failed."""
    return pair.get("judged", True) is not False


def contrast(pair, rgb_a, rough_a, rgb_b, rough_b):
    """The table's contrast_rule for one pair on two (linear albedo or F0, roughness) medians: CIELAB
    dL*, chroma distance (a*, b*) and roughness difference; passes when any non-zero minimum is met.
    None for a pair that is not judged."""
    la, lb = lab(rgb_a), lab(rgb_b)
    dL = abs(la[0] - lb[0])
    dC = math.hypot(la[1] - lb[1], la[2] - lb[2])
    dR = abs(float(rough_a) - float(rough_b))
    mins = (pair["min_dLstar"], pair["min_dRough"], pair["min_dChroma"])
    if not judged(pair):
        ok = None
    elif mins == (0, 0, 0):
        raise ValueError("pair %s/%s judges nothing (all minimums 0): give a minimum or set judged false"
                         % (pair["a"], pair["b"]))
    else:
        ok = bool((mins[0] > 0 and dL >= mins[0]) or (mins[1] > 0 and dR >= mins[1]) or (mins[2] > 0 and dC >= mins[2]))
    return {"dLstar": dL, "dRough": dR, "dChroma": dC, "min": list(mins), "pass": ok}


def target_values(table, fin):
    f = table["finishes"][fin]
    col = (f.get("albedo_linear") or f.get("f0_linear"))["target_rgb"]
    return col, f["roughness"]["target"]


def at_targets(table):
    """[(pair index, {"dLstar", "dRough", "dChroma", "passes"})] of every pair at the finishes' targets."""
    out = []
    for i, p in enumerate(table.get("pairs", [])):
        ca, ra = target_values(table, p["a"])
        cb, rb = target_values(table, p["b"])
        c = contrast(p, ca, ra, cb, rb)
        out.append((i, {"dLstar": round(c["dLstar"], 1), "dRough": round(c["dRough"], 2),
                        "dChroma": round(c["dChroma"], 1), "passes": c["pass"]}))
    return out


def check_at_targets(table):
    """Pairs whose recorded at_targets disagree with contrast() at the targets: [(a, b, recorded, computed)]."""
    bad = []
    for i, got in at_targets(table):
        p = table["pairs"][i]
        rec = p.get("at_targets", {})
        if any(rec.get(k) != v for k, v in got.items()):
            bad.append((p["a"], p["b"], rec, got))
    return bad


def main(argv):
    if not argv or argv[0] in ("-h", "--help"):
        print(__doc__)
        return 0
    if argv[0] in ("--check", "--update"):
        path = argv[1] if len(argv) > 1 else TABLE
        table = load(path)
        bad = check_at_targets(table)
        if argv[0] == "--check":
            for a, b, rec, got in bad:
                print("pair %s / %s: at_targets %s, contrast() gives %s" % (a, b, rec, got))
            fails = [(table["pairs"][i]["a"], table["pairs"][i]["b"]) for i, v in at_targets(table) if v["passes"] is False]
            for a, b in fails:
                print("pair %s / %s fails at the finishes' own targets" % (a, b))
            print("finish_map: %d pairs, %d stale at_targets, %d failing at targets" % (len(table.get("pairs", [])), len(bad), len(fails)))
            return 1 if bad or fails else 0
        for i, v in at_targets(table):
            table["pairs"][i]["at_targets"] = v
        with open(path, "w") as f:
            f.write(json.dumps(table, indent=1))
        print("finish_map: at_targets rewritten for %d pairs (%d changed)" % (len(table["pairs"]), len(bad)))
        return 0
    if argv[0] == "--parts":
        table = load()
        r = resolve(table, argv[1], argv[2:])
        for p in argv[2:]:
            print("%-24s %-20s %s" % (p, r["finish"][p], r["how"][p]))
        return 1 if r["unassigned"] else 0
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

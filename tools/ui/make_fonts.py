#!/usr/bin/env python3
"""Builds the UI v2 fonts (DECISIONS: UI v2 type) from the official OFL sources.

Saira (Omnibus-Type, OFL) ships as a variable font with width and weight axes. ROOMFIRE uses four
static instances, so each role has a fixed atlas and nothing is interpolated at runtime:

    SairaSemiCondensed-Bold       wdth 87.5  wght 700   labels, buttons, tags, eyebrows, data, names
    SairaSemiCondensed-ExtraBold  wdth 87.5  wght 800   titles, card titles
    Saira-Medium                  wdth 100   wght 500   body, units
    SairaSemiExpanded-ExtraBold   wdth 112.5 wght 800   hero, display, headline

Rubik (OFL) is the fallback for player-typed Hebrew names: 500 / 700 / 800, subset to the Hebrew
block, scaled by 1.06 so its letters sit with Saira's (the mocks' .he rule).

Three changes are frozen into the instances, because UI Toolkit applies no OpenType features and
USS has no line-height:
  * tnum (tabular digits) in both SemiCondensed instances and SemiExpanded 800, so scores, clocks
    and counters never jitter; case (cap-height ! ? and marks) in the SemiCondensed pair.
  * Vertical metrics: hhea = typo, line gap 0, with the line box centred on the capitals and
    1.20 em (SC 700), 1.02 em (SC 800, titles), 1.30 em (Medium, body) or 0.90 em (SemiExpanded,
    hero/display/headline; the spec's .86/.90/.95 in one file) tall. A label's box is then its
    role's line height, in Unity and in the HTML preview alike.
  * Rubik takes its partner Saira instance's line box, so a Hebrew name never changes a row height.
  * Empty, zero-advance glyphs for the bidi and joiner controls (LRM, RLM, LRI, RLI, FSI, PDI, ZWSP,
    ZWNJ, ZWJ, WJ, BOM), so a name isolated with FSI/PDI never draws a missing-glyph box.

Families are named "RF Saira ..." and "RF Rubik Hebrew" (the instances are modified Font Software
under the OFL; neither licence reserves a font name, but a distinct name keeps them from clashing
with an installed Saira or Rubik in the editor and the HTML preview).

Usage:
    python3 tools/ui/make_fonts.py --download --cache <dir> --out Assets/Roomfire/Fonts
    python3 tools/ui/make_fonts.py --src <dir with Saira[wdth,wght].ttf, Rubik[wght].ttf> --out ...
Needs fontTools (pip install fonttools). Deterministic: same sources give byte-identical output
apart from the head.modified timestamp, which is pinned.
"""
import argparse
import hashlib
import os
import shutil
import sys
import urllib.request

from fontTools.ttLib import TTFont
from fontTools.varLib import instancer
from fontTools import subset

# Official sources (google/fonts, OFL). Hashes pin the exact files this build was made from.
SOURCES = {
    "Saira[wdth,wght].ttf": ("https://raw.githubusercontent.com/google/fonts/main/ofl/saira/Saira%5Bwdth,wght%5D.ttf",
                             "9d050fc5a01c85f74c4257c207d50b55d1e40c37308c642f974a2c5003231dde"),
    "Rubik[wght].ttf": ("https://raw.githubusercontent.com/google/fonts/main/ofl/rubik/Rubik%5Bwght%5D.ttf",
                        "1b3a7437ba2af80e465e773ed60c5036d1ba6ace492d89046dbcf18fb31e4e88"),
    "Saira-OFL.txt": ("https://raw.githubusercontent.com/google/fonts/main/ofl/saira/OFL.txt", None),
    "Rubik-OFL.txt": ("https://raw.githubusercontent.com/google/fonts/main/ofl/rubik/OFL.txt", None),
}

CAP_HEIGHT_EM = 0.688  # Saira capHeight 688/1000 at every width

# (file stem, axes, family, subfamily, weight class, width class, frozen features, line box em)
SAIRA = [
    ("SairaSemiCondensed-Bold", {"wdth": 87.5, "wght": 700}, "RF Saira SemiCondensed", "Bold", 700, 4, ("case", "tnum"), 1.20),
    ("SairaSemiCondensed-ExtraBold", {"wdth": 87.5, "wght": 800}, "RF Saira SemiCondensed", "ExtraBold", 800, 4, ("case", "tnum"), 1.02),
    ("Saira-Medium", {"wdth": 100.0, "wght": 500}, "RF Saira", "Medium", 500, 5, (), 1.30),
    ("SairaSemiExpanded-ExtraBold", {"wdth": 112.5, "wght": 800}, "RF Saira SemiExpanded", "ExtraBold", 800, 6, ("tnum",), 0.90),
]
# (file stem, weight, subfamily, partner line box em)
RUBIK = [
    ("RubikHebrew-Medium", 500, "Medium", 1.30),
    ("RubikHebrew-Bold", 700, "Bold", 1.20),
    ("RubikHebrew-ExtraBold", 800, "ExtraBold", 1.02),
]
RUBIK_SCALE = 1.06
# Hebrew block and presentation forms, plus the marks and spaces a name can contain.
HEBREW_UNICODES = list(range(0x0590, 0x0600)) + list(range(0xFB1D, 0xFB50)) + [0x20, 0xA0]
# Invisible controls every face maps to an empty, zero-advance glyph (none of the sources has them).
INVISIBLES = [0x200B, 0x200C, 0x200D, 0x200E, 0x200F, 0x2060, 0x2066, 0x2067, 0x2068, 0x2069, 0xFEFF]
PINNED_TIMESTAMP = 0x00000000E2E0F400  # fixed head.modified so builds are reproducible


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 16), b""):
            h.update(chunk)
    return h.hexdigest()


def fetch(cache):
    os.makedirs(cache, exist_ok=True)
    for name, (url, digest) in SOURCES.items():
        dst = os.path.join(cache, name)
        if not os.path.exists(dst):
            print("download", url)
            with urllib.request.urlopen(url) as r, open(dst, "wb") as f:
                shutil.copyfileobj(r, f)
        if digest and sha256(dst) != digest:
            sys.exit(f"{name}: sha256 {sha256(dst)} does not match the pinned {digest}; check the source before updating the pin.")


def freeze_features(font, tags):
    """Rewrites the cmap so each code point maps straight to its alternate (single substitutions only).

    Features are applied in the order given and chained, so ("case", "tnum") gives the tabular
    digit: Saira's case feature maps zero.tf back to the proportional zero.lf, so tnum must come last.
    """
    if not tags or "GSUB" not in font:
        return []
    gsub = font["GSUB"].table

    def feature_mapping(tag):
        lookups = set()
        for fr in gsub.FeatureList.FeatureRecord:
            if fr.FeatureTag == tag:
                lookups.update(fr.Feature.LookupListIndex)
        steps = []
        for idx in sorted(lookups):
            lk = gsub.LookupList.Lookup[idx]
            m = {}
            for st in lk.SubTable:
                if lk.LookupType == 7:
                    st = st.ExtSubTable
                if hasattr(st, "mapping"):
                    m.update(st.mapping)
            steps.append(m)
        return steps

    steps = [m for tag in tags for m in feature_mapping(tag)]
    # Resolve from one snapshot: cmap subtables can share a dict, and resolving twice would chain
    # zero -> zero.tf (tnum) -> zero.lf (case) on the second pass.
    resolved = {}
    for cp, glyph in font.getBestCmap().items():
        g = glyph
        for m in steps:
            g = m.get(g, g)
        if g != glyph:
            resolved[cp] = g
    for table in font["cmap"].tables:
        if table.isUnicode():
            for cp, g in resolved.items():
                if cp in table.cmap:
                    table.cmap[cp] = g
    return sorted(resolved)


def set_metrics(font, line_em):
    upem = font["head"].unitsPerEm
    asc = round((line_em + CAP_HEIGHT_EM) / 2 * upem)
    desc = -(round(line_em * upem) - asc)
    hhea, os2 = font["hhea"], font["OS/2"]
    hhea.ascent, hhea.descent, hhea.lineGap = asc, desc, 0
    os2.sTypoAscender, os2.sTypoDescender, os2.sTypoLineGap = asc, desc, 0
    os2.fsSelection |= 1 << 7  # USE_TYPO_METRICS: typo == hhea, so every engine agrees
    # Win metrics only clip on Windows; keep them at the glyph bounds so nothing is cut.
    head = font["head"]
    os2.usWinAscent = max(asc, head.yMax)
    os2.usWinDescent = max(-desc, -head.yMin)
    return asc, desc


def set_names(font, family, subfamily, note):
    name = font["name"]
    ribbi = subfamily in ("Regular", "Bold", "Italic", "Bold Italic")
    legacy_family = family if ribbi else f"{family} {subfamily}"
    legacy_sub = subfamily if ribbi else "Regular"
    ps = (family + "-" + subfamily).replace(" ", "")
    version = name.getDebugName(5) or "Version 1.000"
    keep = {0, 7, 8, 9, 11, 12, 13, 14}
    name.names = [n for n in name.names if n.nameID in keep]
    for nid, value in [
        (1, legacy_family), (2, legacy_sub), (3, f"{ps};ROOMFIRE"), (4, f"{family} {subfamily}"),
        (5, f"{version.split(';')[0]}; ROOMFIRE static instance: {note}"), (6, ps), (16, family), (17, subfamily),
    ]:
        name.setName(value, nid, 3, 1, 0x409)
        name.setName(value, nid, 1, 0, 0)


def add_invisibles(font):
    """Maps each INVISIBLES code point to an empty glyph with no advance (added once, shared)."""
    from fontTools.ttLib.tables._g_l_y_f import Glyph
    cmap = font.getBestCmap()
    missing = [cp for cp in INVISIBLES if cp not in cmap]
    if not missing:
        return 0
    name = "rf.invisible"
    order = font.getGlyphOrder()
    if name not in order:
        font.setGlyphOrder(order + [name])
        font["glyf"][name] = Glyph()
        font["hmtx"][name] = (0, 0)
        if "post" in font and hasattr(font["post"], "extraNames"):
            font["post"].extraNames = getattr(font["post"], "extraNames", [])
    for table in font["cmap"].tables:
        if table.isUnicode():
            for cp in missing:
                if table.format != 4 or cp <= 0xFFFF:
                    table.cmap[cp] = name
    font["maxp"].numGlyphs = len(font.getGlyphOrder())
    return len(missing)


def finish(font, path):
    for tag in ("DSIG", "STAT"):
        if tag in font:
            del font[tag]
    font.recalcTimestamp = False
    font["head"].modified = PINNED_TIMESTAMP
    font["head"].created = PINNED_TIMESTAMP
    font.save(path)


def build_saira(src, out_dir):
    for stem, axes, family, sub, wght, wdth_class, frozen, line in SAIRA:
        vf = TTFont(os.path.join(src, "Saira[wdth,wght].ttf"))
        font = instancer.instantiateVariableFont(vf, axes)
        changed = freeze_features(font, frozen)
        asc, desc = set_metrics(font, line)
        font["OS/2"].usWeightClass = wght
        font["OS/2"].usWidthClass = wdth_class
        note = f"wdth {axes['wdth']:g} wght {axes['wght']:g}; frozen {'+'.join(frozen) or 'none'}; line box {line:.2f} em, caps centred"
        set_names(font, family, sub, note)
        inv = add_invisibles(font)
        path = os.path.join(out_dir, stem + ".ttf")
        finish(font, path)
        print(f"{path}: asc {asc} desc {desc}, {len(changed)} code points remapped, {inv} invisibles added")


def build_rubik(src, out_dir):
    for stem, wght, sub, line in RUBIK:
        vf = TTFont(os.path.join(src, "Rubik[wght].ttf"))
        font = instancer.instantiateVariableFont(vf, {"wght": wght})
        opts = subset.Options()
        opts.layout_features = ["*"]
        opts.name_IDs = ["*"]
        opts.name_languages = ["*"]
        opts.notdef_outline = True
        opts.glyph_names = False
        opts.hinting = False
        sub_ = subset.Subsetter(opts)
        sub_.populate(unicodes=HEBREW_UNICODES)
        sub_.subset(font)
        # Scale every glyph by 1.06 without touching outlines: a smaller em square draws them larger.
        old_upem = font["head"].unitsPerEm
        new_upem = round(old_upem / RUBIK_SCALE)
        font["head"].unitsPerEm = new_upem
        asc, desc = set_metrics(font, line)  # in the new em, i.e. the same pixels as the Saira partner
        font["OS/2"].usWeightClass = wght
        set_names(font, "RF Rubik Hebrew", sub, f"wght {wght}; Hebrew subset; scaled {RUBIK_SCALE}; line box {line:.2f} em of Saira")
        add_invisibles(font)
        path = os.path.join(out_dir, stem + ".ttf")
        finish(font, path)
        print(f"{path}: upem {new_upem}, asc {asc} desc {desc}, {len(font.getBestCmap())} code points")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src", help="directory holding the variable sources")
    ap.add_argument("--download", action="store_true", help="fetch the pinned sources into --cache first")
    ap.add_argument("--cache", default=os.path.join(os.environ.get("TMPDIR", "/tmp"), "roomfire-fontsrc"))
    ap.add_argument("--out", default="Assets/Roomfire/Fonts")
    ap.add_argument("--legal", default="Assets/Roomfire/Resources/UI/v2/Legal",
                    help="where the licence texts go for the player build (empty to skip)")
    a = ap.parse_args()
    src = a.src
    if a.download:
        fetch(a.cache)
        src = a.cache
    if not src:
        sys.exit("give --src or --download")
    for name, (_, digest) in SOURCES.items():
        if digest and sha256(os.path.join(src, name)) != digest:
            sys.exit(f"{name} in {src} is not the pinned source")
    saira_dir = os.path.join(a.out, "Saira")
    rubik_dir = os.path.join(a.out, "Rubik")
    os.makedirs(saira_dir, exist_ok=True)
    os.makedirs(rubik_dir, exist_ok=True)
    build_saira(src, saira_dir)
    build_rubik(src, rubik_dir)
    shutil.copyfile(os.path.join(src, "Saira-OFL.txt"), os.path.join(saira_dir, "OFL.txt"))
    shutil.copyfile(os.path.join(src, "Rubik-OFL.txt"), os.path.join(rubik_dir, "OFL.txt"))
    # The OFL travels with the fonts into the player build: Resources text the About screen lists.
    if a.legal:
        os.makedirs(a.legal, exist_ok=True)
        shutil.copyfile(os.path.join(src, "Saira-OFL.txt"), os.path.join(a.legal, "Saira-OFL.txt"))
        shutil.copyfile(os.path.join(src, "Rubik-OFL.txt"), os.path.join(a.legal, "Rubik-OFL.txt"))


if __name__ == "__main__":
    main()

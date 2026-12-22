#!/usr/bin/env python3
"""Repository guard rails for ROOMFIRE (run in CI on every push).

Checks:
  1. No secret or signing files are tracked (keystores, certificates, .env, Unity licenses).
  2. LICENSE is All Rights Reserved.
  3. No real firearm manufacturer names in code, data or UI (weapons are original designs).
  4. No emoji in UI files (spec section 9).
  5. With --release: no asset or reference marked PLACEHOLDER (art bar, DECISIONS.md #8).
  6. The ally and enemy colours in ColorScheme.cs match --rf-ally and --rf-enemy in Tokens.uss
     for every colour preset.
  7. The first-person preview (tools/art/blender/fp_preview.py) uses the weapon shader's constants:
     the property defaults and EnvBRDFApprox / horizon constants in RoomfireWeapon.shader, the
     values ProjectSetup.WeaponLook writes to the materials, and LightMath's reflection clamp,
     tint floor and ambient (DECISIONS 70).
  8. Weapon rig files keep the keys Unity reads and stay within the quality gate's LOD0 budget
     (tools/art/blender/quality_gate.json). The full gate needs Blender and runs by hand:
     tools/art/blender/quality_gate.py.
  9. Every element a UI view looks up by name (root.Q<T>("name")) exists in its UXML with that
     type, and every UXML a view loads is in Resources (DECISIONS 83): a missing element is a
     NullReferenceException in the view's Init on the phone, which loses the whole boot stage.
 10. The game is landscape only (DECISIONS 85): ProjectSetup allows landscape left and right and no
     portrait, the PanelSettings reference resolution is landscape in ProjectSetup and GameConfig,
     and the art tools' view-model camera (tools/art/blender/fp_camera.py) has ArRig.ViewModelFov,
     ViewModelMotion.ReferenceAspect and the hips the game uses: WeaponDefinition's long-gun and
     pistol defaults and every weapon rig file's hip solved from its config (DECISIONS 105).

 11. The preview's animation mirror (tools/art/blender/fp_anim.py, DECISIONS 88) has the game's
     numbers: ViewModelTimeline's constants and the literals of its Reload and Inspect timelines,
     WeaponAnimator.ChargeLower, and WeaponAnimProfile.For per weapon class.

Exit code 1 on any failure.
"""
import argparse
import os
import re
import subprocess
import sys

# Paths below are repo-relative; main() runs from the repository root wherever it is called from.
REPO_ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))

FORBIDDEN_FILE_PATTERNS = [
    r"(^|/)\.env(\.|$)",
    r"\.(keystore|jks|p12|cer|mobileprovision|provisionprofile|ulf|p8|pem|key)$",
    r"(^|/)google-services\.json$",
    r"(^|/)GoogleService-Info\.plist$",
    r"(^|/)Unity_lic",
]

# Real-world manufacturers and trademarked model names. Weapons are modelled on real types
# (DECISIONS 41) but nothing that ships may carry a maker's name, model name or marking.
TRADEMARKS = [
    "glock", "beretta", "colt", "sig sauer", "sig-sauer", "heckler", "h&k", "kalashnikov",
    "remington", "mossberg", "benelli", "smith & wesson", "smith and wesson", "ruger",
    "fn herstal", "steyr", "walther", "barrett", "springfield armory", "kriss", "magpul",
    "izhmash", "taurus", "daniel defense", "desert eagle", "uzi", "ak-47", "ak47", "m4a1",
    "mp5", "aug a3", "scar-h", "scar-l",
]
TRADEMARK_SCAN_EXT = (".cs", ".uxml", ".uss", ".json", ".asset", ".prefab", ".md", ".txt")
TRADEMARK_ALLOW_FILES = {"tools/ci/repo_checks.py", "docs/DECISIONS.md"}
# Reference material and offline art tools name the real firearm they were measured from;
# none of it is built into the game.
TRADEMARK_ALLOW_PREFIXES = ("docs/art/reference/", "tools/art/", "docs/research/")

EMOJI = re.compile(
    "[\U0001F300-\U0001FAFF\U00002600-\U000027BF\U0001F000-\U0001F2FF\U0001F900-\U0001F9FF]"
)
UI_EXT = (".uxml", ".uss", ".cs")


TOKENS_USS = "Assets/Roomfire/Resources/UI/Tokens.uss"
COLOR_SCHEME_CS = "Assets/Roomfire/Scripts/UI/ColorScheme.cs"
# Presets in ColorPreset order, and the USS block that defines each one's tokens.
PALETTE_BLOCKS = [(":root", "Standard"), (".rf-palette--protan", "Protan"),
                  (".rf-palette--deutan", "Deutan"), (".rf-palette--tritan", "Tritan")]


def palette_errors():
    """Ally and enemy are written twice (USS tokens, C# for lines in the room); they must agree."""
    uss, cs = read_text(TOKENS_USS), read_text(COLOR_SCHEME_CS)
    if uss is None or cs is None:
        return [f"missing {TOKENS_USS} or {COLOR_SCHEME_CS}"]
    errors = []
    for token, array in (("ally", "Ally"), ("enemy", "Enemy")):
        m = re.search(r"Color32\[\]\s+" + array + r"\s*=\s*\{(.*?)\};", cs, re.S)
        cs_values = re.findall(r"new Color32\((\d+),\s*(\d+),\s*(\d+),", m.group(1)) if m else []
        if len(cs_values) != len(PALETTE_BLOCKS):
            errors.append(f"{COLOR_SCHEME_CS}: {array} needs one colour per preset")
            continue
        for (selector, preset), rgb in zip(PALETTE_BLOCKS, cs_values):
            block = re.search(re.escape(selector) + r"\s*\{(.*?)\}", uss, re.S)
            value = re.search(r"--rf-" + token + r":\s*rgb\((\d+),\s*(\d+),\s*(\d+)\)", block.group(1)) if block else None
            if value is None:
                errors.append(f"{TOKENS_USS}: {selector} has no --rf-{token}")
            elif value.groups() != rgb:
                errors.append(f"{preset} {token}: Tokens.uss rgb{value.groups()} but ColorScheme.cs {rgb}")
    return errors


WEAPON_SHADER = "Assets/Roomfire/Shaders/RoomfireWeapon.shader"
PROJECT_SETUP_CS = "Assets/Roomfire/Editor/ProjectSetup.cs"
LIGHT_MATH_CS = "Assets/Roomfire/Scripts/Core/Rules/LightMath.cs"
RUNTIME_MATERIALS_CS = "Assets/Roomfire/Scripts/Core/RuntimeMaterials.cs"
FP_PREVIEW = "tools/art/blender/fp_preview.py"
DETAIL_RECIPE = "tools/art/texture/detail_normals.json"
# Preview constant -> (shader property default, WeaponLook entry), for the material properties.
PREVIEW_PROPERTIES = {"SMOOTHNESS_MAX": "_SmoothnessMax", "HIGHLIGHT_KNEE": "_HighlightKnee",
                      "SPECULAR_AA_VARIANCE": "_SpecularAAVariance", "SPECULAR_AA_THRESHOLD": "_SpecularAAThreshold",
                      "RIM_STRENGTH": "_RimStrength", "RIM_POWER": "_RimPower",
                      "GRAIN_BRIGHT": "_GrainBright", "GRAIN_DARK": "_GrainDark",
                      "SKY_OCCLUSION": "_SkyOcclusion", "OVERHEAD_OCCLUSION": "_OverheadOcclusion"}
PREVIEW_LIGHT_MATH = {"MIN_REFLECTION": "MinReflection", "MAX_REFLECTION": "MaxReflection",
                      "MIN_TINT_LUMINANCE": "MinTintLuminance", "AMBIENT_UP": "AmbientUp",
                      "REFLECTION_TINT_SATURATION": "ReflectionTintSaturation",
                      "AMBIENT_DOWN": "AmbientDown", "MIN_LEVEL": "MinLevel", "MAX_LEVEL": "MaxLevel",
                      "NOMINAL_LUMENS": "NominalLumens"}
NUM = r"(-?[0-9]*\.?[0-9]+)"


def _floats(text):
    return [float(v) for v in re.findall(NUM, text)]


def preview_constant_errors():
    """The preview reproduces the weapon shader term for term; its copies of the constants must agree."""
    shader, setup, light, preview = (read_text(p) for p in (WEAPON_SHADER, PROJECT_SETUP_CS, LIGHT_MATH_CS, FP_PREVIEW))
    if None in (shader, setup, light, preview):
        return [f"missing one of {WEAPON_SHADER}, {PROJECT_SETUP_CS}, {LIGHT_MATH_CS}, {FP_PREVIEW}"]
    errors = []

    def pv(name):
        m = re.search(r"^" + name + r"\s*=\s*(.+?)\s*(#.*)?$", preview, re.M)
        if m is None:
            errors.append(f"{FP_PREVIEW}: no constant {name}")
            return None
        return _floats(m.group(1))

    def same(a, b):
        return a is not None and b is not None and len(a) == len(b) and all(abs(x - y) <= 1e-6 for x, y in zip(a, b))

    look = re.search(r"WeaponLook\s*=\s*\{(.*?)\};", setup, re.S)
    look = dict((k, float(v)) for k, v in re.findall(r'\("(_\w+)",\s*' + NUM + r"f?\)", look.group(1))) if look else {}
    for const, prop in PREVIEW_PROPERTIES.items():
        value = pv(const)
        m = re.search(re.escape(prop) + r'\s*\(.*?\)\s*=\s*' + NUM, shader)
        if m is None:
            errors.append(f"{WEAPON_SHADER}: no default for {prop}")
        elif not same(value, [float(m.group(1))]):
            errors.append(f"{prop}: shader default {m.group(1)} but {FP_PREVIEW} {const} {value}")
        if prop not in look:
            errors.append(f"{PROJECT_SETUP_CS}: WeaponLook does not set {prop}")
        elif not same(value, [look[prop]]):
            errors.append(f"{prop}: WeaponLook {look[prop]} but {FP_PREVIEW} {const} {value}")

    for const, name in (("ENV_C0", "c0"), ("ENV_C1", "c1")):
        m = re.search(r"const half4 " + name + r"\s*=\s*half4\(([^)]*)\)", shader)
        if m is None:
            errors.append(f"{WEAPON_SHADER}: no EnvironmentBRDFApprox {name}")
        elif not same(pv(const), _floats(m.group(1))):
            errors.append(f"EnvironmentBRDFApprox {name}: shader ({m.group(1)}) but {FP_PREVIEW} {const} differs")
    m = re.search(r"half\(" + NUM + r"\)\s*\*\s*dot\(R,\s*geometricNormal\)", shader)
    if m is None:
        errors.append(f"{WEAPON_SHADER}: no HorizonFade constant")
    elif not same(pv("HORIZON_FADE"), [float(m.group(1))]):
        errors.append(f"HorizonFade k: shader {m.group(1)} but {FP_PREVIEW} HORIZON_FADE differs")

    for const, name in PREVIEW_LIGHT_MATH.items():
        m = re.search(r"const float " + name + r"\s*=\s*" + NUM + r"f\s*;", light)
        if m is None:
            errors.append(f"{LIGHT_MATH_CS}: no const {name}")
        elif not same(pv(const), [float(m.group(1))]):
            errors.append(f"LightMath.{name} {m.group(1)} but {FP_PREVIEW} {const} {pv(const)}")

    runtime = read_text(RUNTIME_MATERIALS_CS) or ""
    m = re.search(r"const float LitSmoothnessMax\s*=\s*" + NUM + r"f\s*;", runtime)
    if m is None:
        errors.append(f"{RUNTIME_MATERIALS_CS}: no const LitSmoothnessMax")
    elif not same(pv("LIT_SMOOTHNESS_MAX"), [float(m.group(1))]):
        errors.append(f"RuntimeMaterials.LitSmoothnessMax {m.group(1)} but {FP_PREVIEW} LIT_SMOOTHNESS_MAX {pv('LIT_SMOOTHNESS_MAX')}")
    return errors


def detail_normal_errors():
    """The detail normals' recipe, the shader's per-class strengths and ProjectSetup's tile size agree
    (DECISIONS 119): detail_normals.json shader_strength per slice = _DetailStrengths' default =
    ProjectSetup.DetailStrengths, and tile_mm = ProjectSetup.DetailTileMm."""
    import json
    shader, setup = read_text(WEAPON_SHADER), read_text(PROJECT_SETUP_CS)
    try:
        recipe = json.load(open(DETAIL_RECIPE))
    except (OSError, ValueError) as e:
        return [f"{DETAIL_RECIPE}: {e}"]
    if shader is None or setup is None:
        return [f"missing {WEAPON_SHADER} or {PROJECT_SETUP_CS}"]
    errors = []
    strengths = [float(sl["shader_strength"]) for sl in recipe.get("slices", [])]
    m = re.search(r"_DetailStrengths\s*\(.*?\)\s*=\s*\(([^)]*)\)", shader)
    if m is None:
        errors.append(f"{WEAPON_SHADER}: no default for _DetailStrengths")
    elif [round(v, 6) for v in _floats(m.group(1))[:len(strengths)]] != [round(v, 6) for v in strengths]:
        errors.append(f"_DetailStrengths default ({m.group(1)}) but {DETAIL_RECIPE} shader_strength {strengths}")
    m = re.search(r"DetailStrengths\s*=\s*new Vector4\(([^)]*)\)", setup)
    if m is None:
        errors.append(f"{PROJECT_SETUP_CS}: no DetailStrengths")
    elif [round(v, 6) for v in _floats(m.group(1))[:len(strengths)]] != [round(v, 6) for v in strengths]:
        errors.append(f"ProjectSetup.DetailStrengths ({m.group(1)}) but {DETAIL_RECIPE} shader_strength {strengths}")
    m = re.search(r"const float DetailTileMm\s*=\s*" + NUM + r"f\s*;", setup)
    if m is None:
        errors.append(f"{PROJECT_SETUP_CS}: no const DetailTileMm")
    elif abs(float(m.group(1)) - float(recipe.get("tile_mm", -1))) > 1e-6:
        errors.append(f"ProjectSetup.DetailTileMm {m.group(1)} but {DETAIL_RECIPE} tile_mm {recipe.get('tile_mm')}")
    return errors


QUALITY_GATE_JSON = "tools/art/blender/quality_gate.json"
WEAPON_ART = "Assets/Roomfire/Art/Weapons"
RIG_KEYS = ("name", "muzzle", "lengthM", "triangles", "hip", "hipRot")


def weapon_rig_errors():
    """The cheap part of the weapon quality gate: rig keys and the LOD0 triangle budget."""
    import json
    errors = []
    try:
        gate = json.load(open(QUALITY_GATE_JSON))
    except (OSError, ValueError) as e:
        return [f"{QUALITY_GATE_JSON}: {e}"]
    if not os.path.isdir(WEAPON_ART):
        return errors
    for name in sorted(os.listdir(WEAPON_ART)):
        rig_path = os.path.join(WEAPON_ART, name, name + ".rig.json")
        if not os.path.isfile(rig_path):
            continue
        rig = json.load(open(rig_path))
        for key in RIG_KEYS:
            if key not in rig:
                errors.append(f"{rig_path}: no {key}")
        if "aim" in rig and "aimRot" not in rig:
            errors.append(f"{rig_path}: aim without aimRot")
        if rig.get("triangles", 0) > gate["lod0_tris_max"]:
            errors.append(f"{rig_path}: LOD0 {rig['triangles']} triangles over {gate['lod0_tris_max']}")
    return errors


WEAPON_SETTINGS = "Assets/Roomfire/WeaponSettings"
WEAPON_CATALOG_CS = "Assets/Roomfire/Scripts/Core/Rules/WeaponCatalog.cs"
# Key -> (lowest, highest), as WeaponSettings.Parse clamps and the folder's README lists.
WEAPON_SETTINGS_RANGES = {
    "colour.brightness": (0.25, 3), "colour.gloss": (0.3, 1.3), "colour.edgeLight": (0, 2), "size": (0.7, 1.3),
    "hand.rightCm": (-20, 20), "hand.upCm": (-20, 20), "hand.forwardCm": (-20, 20),
    "hand.pitchDeg": (-30, 30), "hand.yawDeg": (-30, 30), "hand.rollDeg": (-30, 30), "aim.forwardCm": (-10, 20),
}


def weapon_settings_errors():
    """One settings file per weapon in the catalog, with only look keys (no damage, fire rate or ammo), in range."""
    import json
    catalog = read_text(WEAPON_CATALOG_CS) or ""
    m = re.search(r"DisplayNames\s*=[^{]*\{([^}]*)\}", catalog)
    names = [n for n in re.findall(r'"([^"]*)"', m.group(1))] if m else []
    names = [n for n in names if n and n.lower() != "none"]
    if not names:
        return [f"{WEAPON_CATALOG_CS}: no DisplayNames"]
    errors = []
    want = {n.replace(" ", "_") + ".json": n for n in names}
    have = {f for f in os.listdir(WEAPON_SETTINGS) if f.endswith(".json")} if os.path.isdir(WEAPON_SETTINGS) else set()
    errors += [f"{WEAPON_SETTINGS}/{f}: missing" for f in sorted(set(want) - have)]
    errors += [f"{WEAPON_SETTINGS}/{f}: no such weapon" for f in sorted(have - set(want))]
    for f in sorted(have & set(want)):
        path = f"{WEAPON_SETTINGS}/{f}"
        try:
            data = json.load(open(path, encoding="utf-8"))
        except ValueError as e:
            errors.append(f"{path}: {e}")
            continue
        flat = {}
        for k, v in data.items():
            flat.update({f"{k}.{k2}": v2 for k2, v2 in v.items()} if isinstance(v, dict) else {k: v})
        if flat.pop("weapon", None) != want[f]:
            errors.append(f"{path}: weapon must be {want[f]!r}")
        if not re.fullmatch(r"#[0-9A-Fa-f]{6}", str(flat.pop("colour.tint", "#FFFFFF"))):
            errors.append(f"{path}: colour.tint must be #RRGGBB")
        for k, v in flat.items():
            if k not in WEAPON_SETTINGS_RANGES:
                errors.append(f"{path}: {k} is not a look setting")
            elif isinstance(v, bool) or not isinstance(v, (int, float)) or not WEAPON_SETTINGS_RANGES[k][0] <= v <= WEAPON_SETTINGS_RANGES[k][1]:
                errors.append(f"{path}: {k} {v} is outside {WEAPON_SETTINGS_RANGES[k]}")
    return errors


FP_CAMERA = "tools/art/blender/fp_camera.py"
AR_RIG_CS = "Assets/Roomfire/Scripts/Camera/ArRig.cs"
GAME_CONFIG_CS = "Assets/Roomfire/Scripts/Core/GameConfig.cs"
LANDSCAPE_SETTINGS = {"allowedAutorotateToPortrait": "false", "allowedAutorotateToPortraitUpsideDown": "false",
                      "allowedAutorotateToLandscapeLeft": "true", "allowedAutorotateToLandscapeRight": "true"}


def landscape_errors():
    """Landscape only, a landscape panel, and one view-model field of view for the game and the art tools."""
    errors = []
    setup, rig, config, camera = (read_text(p) for p in (PROJECT_SETUP_CS, AR_RIG_CS, GAME_CONFIG_CS, FP_CAMERA))
    if None in (setup, rig, config, camera):
        return [f"missing one of {PROJECT_SETUP_CS}, {AR_RIG_CS}, {GAME_CONFIG_CS}, {FP_CAMERA}"]
    for key, want in LANDSCAPE_SETTINGS.items():
        m = re.search(r"PlayerSettings\." + key + r"\s*=\s*(\w+)\s*;", setup)
        if m is None or m.group(1) != want:
            errors.append(f"{PROJECT_SETUP_CS}: PlayerSettings.{key} must be {want} (landscape only)")
    m = re.search(r"defaultInterfaceOrientation\s*=\s*UIOrientation\.(\w+)", setup)
    if m is None or m.group(1) not in ("AutoRotation", "LandscapeLeft", "LandscapeRight"):
        errors.append(f"{PROJECT_SETUP_CS}: defaultInterfaceOrientation must be AutoRotation or a landscape side")
    for path, text in ((PROJECT_SETUP_CS, setup), (GAME_CONFIG_CS, config)):
        for w, h in re.findall(r"referenceResolution\s*=\s*new Vector2Int\((\d+),\s*(\d+)\)", text):
            if int(w) < int(h):
                errors.append(f"{path}: PanelSettings reference resolution {w}x{h} is portrait")
    game = re.search(r"const float ViewModelFov\s*=\s*" + NUM + r"f\s*;", rig)
    tools = re.search(r"^VIEW_MODEL_FOV\s*=\s*" + NUM, camera, re.M)
    if game is None or tools is None:
        errors.append(f"no ViewModelFov in {AR_RIG_CS} or VIEW_MODEL_FOV in {FP_CAMERA}")
    elif abs(float(game.group(1)) - float(tools.group(1))) > 1e-6:
        errors.append(f"ArRig.ViewModelFov {game.group(1)} but {FP_CAMERA} VIEW_MODEL_FOV {tools.group(1)}: art review would not match the game")
    errors.extend(hip_mirror_errors(camera))
    return errors


VIEW_MODEL_MOTION_CS = "Assets/Roomfire/Scripts/Weapons/ViewModelMotion.cs"
WEAPON_CONFIGS = "tools/art/weapons"


def _cs_vector(expr):
    """[x, y, z] of a C# 'new Vector3(1f, -2.5f, 0f)' expression."""
    m = re.search(r"new Vector3\(([^)]*)\)", expr)
    return [float(v.strip().rstrip("f")) for v in m.group(1).split(",")] if m else None


def hip_mirror_errors(camera_source):
    """The hip framing has three copies: fp_camera solves it (review renders, the gate, the hands), the
    rig files carry each weapon's, and WeaponDefinition and ViewModelMotion hold the game's defaults and
    the aspect the hips are framed for. A drift frames the weapon one way in review and another in play."""
    import json
    errors = []
    motion, definition = read_text(VIEW_MODEL_MOTION_CS), read_text(WEAPON_DEFINITION_CS)
    if motion is None or definition is None:
        return [f"missing {VIEW_MODEL_MOTION_CS} or {WEAPON_DEFINITION_CS}"]
    cam = {}
    exec(compile(camera_source, FP_CAMERA, "exec"), cam)  # math only; exec keeps __pycache__ out of tools/

    m = re.search(r"const float ReferenceAspect\s*=\s*([0-9.]+)f?\s*/\s*([0-9.]+)f?\s*;", motion)
    if m is None:
        errors.append(f"no ReferenceAspect = a / b in {VIEW_MODEL_MOTION_CS}")
    elif abs(float(m.group(1)) / float(m.group(2)) - cam["REFERENCE_ASPECT"]) > 1e-6:
        errors.append(f"ViewModelMotion.ReferenceAspect {m.group(1)}/{m.group(2)} but {FP_CAMERA} REFERENCE_ASPECT "
                      f"{cam['REFERENCE_ASPECT']:.4f}: the 16:9 framing would differ between the game and the gate")

    def close(a, b):
        return a is not None and len(a) == len(b) and all(abs(x - y) <= 1e-4 for x, y in zip(a, b))

    long_hip, long_rot = cam["hip_pose"]("long")
    field_hip = re.search(r"public Vector3 HipPosition\s*=\s*(new Vector3\([^)]*\))", definition)
    field_rot = re.search(r"public Vector3 HipRotation\s*=\s*(new Vector3\([^)]*\))", definition)
    for label, found, want in (("HipPosition", field_hip, long_hip), ("HipRotation", field_rot, long_rot)):
        got = _cs_vector(found.group(1)) if found else None
        if not close(got, want):
            errors.append(f"WeaponDefinition.{label} default {got} but fp_camera's long-gun hip is {want}")
    pistol_hip, pistol_rot = cam["hip_pose"]("pistol")
    body = definition[definition.find("CreateRuntimeDefault"):]
    for label, want in (("HipPosition", pistol_hip), ("HipRotation", pistol_rot)):
        found = re.search(r"d\." + label + r"\s*=\s*(new Vector3\([^)]*\))", body)
        got = _cs_vector(found.group(1)) if found else None
        if not close(got, want):
            errors.append(f"WeaponDefinition.CreateRuntimeDefault sidearm {label} {got} but fp_camera's pistol hip is {want}")

    if os.path.isdir(WEAPON_CONFIGS):
        for fname in sorted(os.listdir(WEAPON_CONFIGS)):
            if not fname.endswith(".json"):
                continue
            name = fname[:-5]
            rig_path = os.path.join(WEAPON_ART, name, name + ".rig.json")
            if not os.path.isfile(rig_path):
                continue
            try:
                cfg, rig = json.load(open(os.path.join(WEAPON_CONFIGS, fname))), json.load(open(rig_path))
            except ValueError as e:
                errors.append(f"{name}: {e}")
                continue
            hip, rot = cam["hip_for"](cfg)
            if not close(rig.get("hip"), hip) or not close(rig.get("hipRot"), rot):
                errors.append(f"{rig_path}: hip {rig.get('hip')} {rig.get('hipRot')} but fp_camera solves {hip} {rot} "
                              f"from {WEAPON_CONFIGS}/{fname}: rebuild the rig file")
    return errors


UI_SCRIPTS = "Assets/Roomfire/Scripts/UI"
UI_RESOURCES = "Assets/Roomfire/Resources/UI"
# View script -> the UXML it builds from (HudController takes Hud.uxml through GameConfig).
UI_VIEWS = {"HudController": "Hud", "PveHud": "PveHud", "MpHud": "MpHud", "PauseSheet": "PauseSheet", "ShareScreen": "ShareScreen", "WeaponViewer": "WeaponViewer"}
UI_QUERY = re.compile(r'root\.Q(?:<(\w+)>)?\("([^"]+)"\)')
UXML_NAMED = re.compile(r'<([\w.:]+)\b[^>]*?\bname="([^"]+)"')


VIEW_MODEL_TIMELINE_CS = "Assets/Roomfire/Scripts/Core/Rules/ViewModelTimeline.cs"
WEAPON_ANIMATOR_CS = "Assets/Roomfire/Scripts/Weapons/WeaponAnimator.cs"
WEAPON_DEFINITION_CS = "Assets/Roomfire/Scripts/Weapons/WeaponDefinition.cs"
FP_ANIM = "tools/art/blender/fp_anim.py"
# WeaponAnimProfile field -> fp_anim.profile() key (BreathPitch is not previewed).
ANIM_PROFILE_KEYS = {"ReloadOffset": "reload_offset", "ReloadEuler": "reload_euler", "KickEuler": "kick_euler",
                     "HandAwayOffset": "hand_away", "MagazineAwayOffset": "mag_away", "HandArc": "hand_arc",
                     "InspectOffset": "inspect_offset", "InspectEuler": "inspect_euler",
                     "InspectSeconds": "inspect_seconds", "TriggerCurl": "trigger_curl"}
WEAPON_CLASSES = ["Sidearm", "Smg", "AssaultRifle", "Shotgun", "Marksman", "Lmg"]
CS_NUMBER = re.compile(r"(?<![\w.])(\d+(?:\.\d+)?)[fd]?(?![\w.])")


def _snake(name):
    return re.sub(r"(?<!^)(?=[A-Z])", "_", name).upper()


def _cs_body(text, signature):
    """The text between the braces of the member that starts with signature (comments removed)."""
    i = text.find(signature)
    if i < 0:
        return None
    i = text.index("{", i)
    depth, j = 0, i
    while j < len(text):
        depth += {"{": 1, "}": -1}.get(text[j], 0)
        if depth == 0:
            break
        j += 1
    return re.sub(r"//[^\n]*", "", text[i:j + 1])


def _cs_value(expr):
    vals = [float(v) for v in re.findall(r"-?\d+(?:\.\d+)?", expr.replace("Vector3", ""))]
    return vals if len(vals) > 1 else vals[0]


def _cs_profiles(text):
    """WeaponAnimProfile.For resolved per weapon class: {class: {field: float or [x, y, z]}}."""
    body = _cs_body(text, "public static WeaponAnimProfile For(")
    if body is None:
        return None
    init = body[body.index("new WeaponAnimProfile"):body.index("switch")]
    base = {m.group(1): _cs_value(m.group(2)) for m in re.finditer(r"(\w+)\s*=\s*(new Vector3\([^)]*\)|-?[\d.]+f?)", init)}
    out = {c: dict(base) for c in WEAPON_CLASSES}
    for block in re.split(r"\bbreak\s*;", body[body.index("switch"):]):
        classes = re.findall(r"case\s+WeaponClass\.(\w+)\s*:", block)
        for m in re.finditer(r"\bp\.(\w+)\s*=\s*(new Vector3\([^)]*\)|-?[\d.]+f?)\s*;", block):
            for c in classes:
                out[c][m.group(1)] = _cs_value(m.group(2))
    return out


def _py_literals(node):
    import ast
    return sorted(abs(float(n.value)) for n in ast.walk(node)
                  if isinstance(n, ast.Constant) and isinstance(n.value, (int, float)) and not isinstance(n.value, bool)
                  and float(n.value) not in (0.0, 1.0))


def anim_mirror_errors():
    """fp_anim.py copies the game's animation numbers by hand; a copy that drifts makes reviews lie."""
    import ast
    timeline, animator, definition, mirror = (read_text(p) for p in (VIEW_MODEL_TIMELINE_CS, WEAPON_ANIMATOR_CS,
                                                                     WEAPON_DEFINITION_CS, FP_ANIM))
    if None in (timeline, animator, definition, mirror):
        return [f"missing one of {VIEW_MODEL_TIMELINE_CS}, {WEAPON_ANIMATOR_CS}, {WEAPON_DEFINITION_CS}, {FP_ANIM}"]
    errors = []
    tree = ast.parse(mirror)
    consts, funcs = {}, {}
    for node in tree.body:
        if isinstance(node, ast.Assign):
            for tgt in node.targets:
                names = [tgt] if isinstance(tgt, ast.Name) else list(getattr(tgt, "elts", []))
                vals = [node.value] if isinstance(tgt, ast.Name) else list(getattr(node.value, "elts", []))
                for n, v in zip(names, vals):
                    try:
                        consts[n.id] = float(ast.literal_eval(v))
                    except (ValueError, TypeError, SyntaxError):
                        pass
        elif isinstance(node, ast.FunctionDef):
            funcs[node.name] = node

    cs_consts = {}
    for m in re.finditer(r"public const float ([^;]+);", timeline):
        for part in m.group(1).split(","):
            name, val = part.split("=")
            cs_consts[name.strip()] = float(val.strip().rstrip("f"))
    m = re.search(r"public const float ChargeLower\s*=\s*([\d.]+)f", animator)
    if m:
        cs_consts["ChargeLower"] = float(m.group(1))
    else:
        errors.append(f"{WEAPON_ANIMATOR_CS}: no const ChargeLower")
    for name, val in cs_consts.items():
        py = _snake(name)
        if py not in consts:
            errors.append(f"{FP_ANIM}: no constant {py} (ViewModelTimeline/WeaponAnimator {name})")
        elif abs(consts[py] - val) > 1e-6:
            errors.append(f"{name} {val} in the game but {FP_ANIM} {py} {consts[py]}")

    for cs_sig, py_name in (("public static ReloadPose Reload(", "reload"), ("public static InspectPose Inspect(", "inspect")):
        body = _cs_body(timeline, cs_sig)
        if body is None or py_name not in funcs:
            errors.append(f"no {cs_sig.split()[-1]} in {VIEW_MODEL_TIMELINE_CS} or {py_name}() in {FP_ANIM}")
            continue
        cs_lits = sorted(float(v) for v in CS_NUMBER.findall(body) if float(v) not in (0.0, 1.0))
        if cs_lits != _py_literals(funcs[py_name]):
            errors.append(f"ViewModelTimeline.{py_name.capitalize()} and {FP_ANIM} {py_name}() have different numbers: "
                          f"{cs_lits} vs {_py_literals(funcs[py_name])}")

    cs_prof = _cs_profiles(definition)
    if cs_prof is None or "profile" not in funcs:
        errors.append(f"no WeaponAnimProfile.For in {WEAPON_DEFINITION_CS} or profile() in {FP_ANIM}")
        return errors
    fn = funcs["profile"]
    py_base, branches = None, []
    for st in fn.body:
        if isinstance(st, ast.Assign) and isinstance(st.value, ast.Call) and getattr(st.value.func, "id", "") == "dict":
            py_base = {k.arg: ast.literal_eval(k.value) for k in st.value.keywords}
        node = st if isinstance(st, ast.If) else None
        while node is not None:
            test = node.test
            if isinstance(test, ast.Compare) and getattr(test.left, "id", "") == "cls":
                classes = ast.literal_eval(test.comparators[0])
                classes = [classes] if isinstance(classes, str) else list(classes)
                upd = {}
                for b in node.body:
                    if isinstance(b, ast.Expr) and isinstance(b.value, ast.Call):
                        upd.update({k.arg: ast.literal_eval(k.value) for k in b.value.keywords})
                branches.append((classes, upd))
            node = node.orelse[0] if node.orelse and isinstance(node.orelse[0], ast.If) else None
    if py_base is None:
        errors.append(f"{FP_ANIM}: profile() has no base dict(...)")
        return errors
    for c in WEAPON_CLASSES:
        py = dict(py_base)
        for classes, upd in branches:
            if c in classes:
                py.update(upd)
        for cs_key, py_key in ANIM_PROFILE_KEYS.items():
            a, b = cs_prof[c].get(cs_key), py.get(py_key)
            a_l = a if isinstance(a, list) else [a]
            b_l = list(b) if isinstance(b, (list, tuple)) else [b]
            if a is None or b is None or len(a_l) != len(b_l) or any(abs(float(x) - float(y)) > 1e-6 for x, y in zip(a_l, b_l)):
                errors.append(f"WeaponAnimProfile.For({c}).{cs_key} {a} but {FP_ANIM} profile {py_key} {b}")
    return errors


def ui_query_errors():
    """Static names queried by each view exist in its UXML, with the queried type."""
    errors = []
    for view, tree in sorted(UI_VIEWS.items()):
        src_path = os.path.join(UI_SCRIPTS, view + ".cs")
        uxml_path = os.path.join(UI_RESOURCES, tree + ".uxml")
        src = read_text(src_path)
        uxml = read_text(uxml_path)
        if src is None:
            errors.append(f"{src_path}: missing (listed in repo_checks UI_VIEWS)")
            continue
        if uxml is None:
            errors.append(f"{uxml_path}: missing, {view} builds from it")
            continue
        named = {name: tag.split(":")[-1].split(".")[-1] for tag, name in UXML_NAMED.findall(uxml)}
        for wanted, name in UI_QUERY.findall(src):
            if name not in named:
                errors.append(f"{src_path}: element '{name}' is not in {uxml_path}")
            elif wanted and wanted != "VisualElement" and named[name] != wanted:
                errors.append(f"{src_path}: '{name}' is queried as {wanted} but is a {named[name]} in {uxml_path}")
    for f in sorted(os.listdir(UI_SCRIPTS)) if os.path.isdir(UI_SCRIPTS) else []:
        text = read_text(os.path.join(UI_SCRIPTS, f)) if f.endswith(".cs") else None
        for res in re.findall(r'UiDocuments\.Add\([^;]*?"(UI/[\w/]+)"', text or ""):
            if not os.path.isfile(os.path.join("Assets/Roomfire/Resources", res + ".uxml")):
                errors.append(f"{UI_SCRIPTS}/{f}: loads Resources/{res}.uxml, which is missing")
    return errors


def tracked_files():
    out = subprocess.run(["git", "ls-files"], capture_output=True, text=True, check=True).stdout
    return [f for f in out.splitlines() if f]


def read_text(path):
    try:
        with open(path, "r", encoding="utf-8") as fh:
            return fh.read()
    except (UnicodeDecodeError, FileNotFoundError, IsADirectoryError):
        return None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--release", action="store_true", help="also fail on PLACEHOLDER art")
    args = ap.parse_args()
    os.chdir(REPO_ROOT)

    errors = []
    files = tracked_files()

    for f in files:
        for pat in FORBIDDEN_FILE_PATTERNS:
            if re.search(pat, f, re.IGNORECASE):
                errors.append(f"secret/signing file is tracked: {f}")

    lic = read_text("LICENSE") or ""
    if "All Rights Reserved" not in lic:
        errors.append("LICENSE must state All Rights Reserved")

    for f in files:
        if f in TRADEMARK_ALLOW_FILES or f.startswith(TRADEMARK_ALLOW_PREFIXES) or not f.endswith(TRADEMARK_SCAN_EXT):
            continue
        text = read_text(f)
        if text is None:
            continue
        low = text.lower()
        for tm in TRADEMARKS:
            if re.search(r"(?<![a-z0-9])" + re.escape(tm) + r"(?![a-z0-9])", low):
                errors.append(f"real manufacturer/trademark '{tm}' in {f}")

    for f in files:
        if not f.endswith(UI_EXT) or "/UI/" not in f:
            continue
        text = read_text(f)
        if text and EMOJI.search(text):
            errors.append(f"emoji in UI file {f}")

    errors.extend(palette_errors())
    errors.extend(preview_constant_errors())
    errors.extend(detail_normal_errors())
    errors.extend(weapon_rig_errors())
    errors.extend(weapon_settings_errors())
    errors.extend(ui_query_errors())
    errors.extend(landscape_errors())
    errors.extend(anim_mirror_errors())

    if args.release:
        for f in files:
            if "PLACEHOLDER" in f.upper():
                errors.append(f"placeholder asset still tracked for release: {f}")
            elif f.endswith((".unity", ".prefab", ".asset", ".cs")):
                text = read_text(f)
                if text and "PLACEHOLDER_ART" in text and not f.endswith("repo_checks.py"):
                    errors.append(f"release references placeholder art: {f}")

    if errors:
        for e in errors:
            print(f"::error::{e}")
        print(f"{len(errors)} problem(s) found")
        return 1
    print(f"repo checks passed ({len(files)} files)")
    return 0


if __name__ == "__main__":
    sys.exit(main())

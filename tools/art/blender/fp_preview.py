"""
First-person preview of a built weapon, framed and lit the way the game frames and lights it.

    python -I fp_preview.py <root> <Name> <out.jpg> [--pose hip|aim] [--pos x,y,z] [--rot pitch,yaw,roll]
        [--fov 30] [--size 2340x1080] [--samples 32 (48 for hdri)] [--backdrop room.jpg] [--lod 0]
        [--model game|hdri] [--shader weapon|lit] [--estimate photo|ios|none] [--lumens 1000]
        [--brightness 0.5] [--cct 4000] [--interior file.hdr] [--reflection interior|photo] [--grain 1]
        [--probe x,y;x,y] [--hands | --no-hands] [--hand-poses grip_R,support_L] [--hand-file HandPoses.json]
        [--anim fire|reload|reload-empty|inspect --anim-t 0.35] [--anim-no-offset] [--stats out.json]
        [--smoothness-max 0.7] [--reflection-scale 1] [--mask out.png]
        (--model hdri only:) [--light interior] [--level 0.14] [--tint r,g,b] [--exposure 0]

<root> holds Assets/Roomfire/Art/Weapons/<Name>/ (the repository, or a build's --out-root). The
script reads what Unity reads, the exported FBX and the PNG maps, and places them as the
game does: ArRig's view-model camera (landscape, fp_camera.py: 30 degrees top to bottom on a
19.5:9 phone on its side by default) sits at the origin and ViewModelMotion puts the weapon root
at a position and rotation in camera space. So a weapon that comes out backwards, mirrored or
badly placed here is backwards, mirrored or badly placed on the phone. Poses come from
<Name>.rig.json unless --pos / --rot override them: --pose hip uses hip and hipRot, --pose aim
uses aim and aimRot (the small pitch that puts the rear and front sights on the camera's centre
ray, so both sit on the screen centre where the crosshair and the shots are; zero when the rig
file has none).

Axes. Unity is left handed: +x right, +y up, +z forward, and Quaternion.Euler(pitch, yaw, roll)
turns about z, then x, then y. Unity's importer reads an FBX position (x, y, z) as (-x, y, z).
Blender's importer reads the same file as (x, -z, y), so a point Blender shows at (x, y, z) is at
(-x, z, -y) in Unity. The scene below is laid out as Unity's camera space with y and z swapped
(x right, y forward, z up), which makes the imported weapon a half turn about z away from it.
The phone is taken to be held level, so camera space is also world space (Unity +y is up).

Lighting, --model game (the default). Blender only rasterises: Cycles writes, per pixel, the
base colour, the metallic / smoothness / occlusion maps, the normal-mapped normal, the
interpolated vertex normal, the view direction and the main light's shadow. This script then runs
the Roomfire/Weapon shader's formulas (Assets/Roomfire/Shaders/RoomfireWeapon.shader, DECISIONS
63 to 65) on those values in numpy, with the inputs ArLightEstimator would hand it for the
backdrop photo, and composites the result over the photo in linear light as the phone does
(DECISIONS 66, with the reflection and specular occlusion of entry 67):
  * Estimate (--estimate photo): the level-and-colour branch, which is what ARCore's
    ambient-intensity mode produces (DECISIONS 99). Brightness = mean sRGB-encoded luma of the
    visible camera frame (ARCore's pixel intensity), level L = clamp(brightness / 0.5, 0.5, 2)
    (LightMath.MinLevel / MaxLevel: one stop each way). Colour temperature = McCamy's estimate from
    the frame's mean linear colour (grey world); C = the Planckian locus colour at that temperature
    in linear sRGB. The tint of everything below is T = lerp(1, C / luminance(C), 0.5): unit
    luminance, half the colour (LightMath.RoomTint, DECISIONS 152). --brightness and --cct override
    either.
    --estimate ios is the iPhone's path: ARKit reports the ambient intensity in lumens and the
    colour temperature, L = clamp(lumens / 1000, 0.5, 2); --lumens sets it (default: the photo's
    brightness x 2000, the lumens AR Foundation would derive from it, so the same level as photo).
    The grain darkness is 1 - L before the clamp, as the game sets it.
    --estimate none is the state before any estimate (ArRig): the same light at level 1, white.
  * Main light: Euler(50, -30, 0), over the shoulder, shader colour = T x 0.55 L; soft shadow at
    strength 0.55.
  * Ambient: SH(n) = T x L x (0.30 + 0.06 n.y) on the normal-mapped normal.
  * Sky occlusion of the held weapon (DECISIONS 72, 152, --shader weapon only): the ambient diffuse x
    lerp(1, 0.8, saturate(N.y)) and the main light x lerp(1, 0.8, saturate(L.y)), for the player's
    head and body behind the gun. Lit has no such term: --shader lit keeps the global lighting.
  * Reflection: the generated interior (Resources/Lighting/RoomfireInterior.hdr, mean luminance
    0.46, its windows and lamps at a real room's strength, DECISIONS 152), GGX-prefiltered here into
    the mip chain Unity's specular convolution makes (mip = 6p(1.7 - 0.7p)), times the reflection
    intensity clamp(L, 0.1, 1) and T, as ArLightEstimator writes them. The player looks along +z,
    where a session starts out looking; --yaw D turns the player D degrees to the right in the room
    and its light (the photo behind stays the same).
    --reflection photo stands in for an AR environment probe of the real room (ARKit environment
    texturing; ArRig asks for automatic probes): the backdrop wrapped round the sphere through the
    camera's projection, edges extended, the back mirrored from the front, at its own linear values
    (reflectionIntensity does not scale probes, and the tint is white once a probe exists).
  * BRDF, geometric specular AA (alpha^2 += min(2 x 0.15 x |dN|^2, 0.2^2) from the G-buffer normal's
    pixel-to-pixel change; the tiling detail normal is not emulated) and no smoothness cap (the shader
    keeps one only as the v1 maps' gutter guard; --smoothness-max sets it); reflection = env x EnvBRDFApprox(F0, p, N.V) (Karis' fit) x specular
    occlusion saturate((N.V + AO)^(2^(-16 r - 1)) - 1 + AO) x horizon fade saturate(1 + 1.3 R.Ng)^2;
    highlight shoulder (knee 0.55) on the specular sum, rim 0.25 (1 - Ng.V)^8 SH(N) AO, and grain
    lerp(0.008, 0.035, 1 - L) in gamma-2 space, all as the shader writes them. --shader lit renders
    the stock URP Lit fallback instead (smoothness = map alpha x 0.7, LitSmoothnessMax; URP's own environment term
    lerp(F0, grazing, (1 - N.V)^4) / (r2 + 1) x AO, no reflection tint, shoulder, rim or grain).
  * --probe x,y;... prints, for a 9 x 9 pixel patch at each image point (top left origin), the
    output sRGB value and the shader's terms there (diffuse, reflection, rim, metallic, smoothness,
    occlusion, N.V), for before / after measurements. Check map or lighting changes with both
    --shader weapon and --shader lit (DECISIONS 70): devices without the weapon shader see Lit.
  * No tone mapping, no HDR: the result is clipped to 1 and sRGB-encoded, as the 8-bit target does.
What this cannot match: the full ARCore Environmental HDR branch (reported direction and
harmonics; a photo has none); ARKit's own intensity (it comes from the camera exposure, not the
pixels, so the ARCore pixel-intensity definition stands in for both) and Unity's native
CorrelatedColorTemperatureToRGB (the Planckian locus stands in); AR environment probes of the
real room blending over the interior cubemap (--reflection photo is a rough stand-in); the lat-long to cube orientation of Unity's
importer (taken as the generator's: u = 0.5 looks down +z); the high tier's micro-detail normal;
vertex-interpolated SH; 2x MSAA (Cycles' pixel filter stands in) and the shadow map's bias and
cascades (Cycles traces the shadow); the camera feed's own white balance and exposure response.

Screen aspect. The rig's hip pose is framed for the 19.5:9 reference (fp_camera.REFERENCE_ASPECT);
on a narrower --size the hip x is scaled by min(1, aspect / reference), as ViewModelMotion does, so a
16:9 render (--size 1920x1080) shows what a 16:9 phone shows. --pos is taken as given.

Stats (--model game): the weapon's and the hands' pixels (an object index pass, coverage over 0.5)
are measured on the final image: CIE L* of their luminance (p10, mean, p50, p90), their share of
the frame, and the L* of the camera feed in a 15 px ring round them and over the whole frame. One
"[fp_preview] stats {...}" line, and --stats writes the same JSON to a file. The look-development
switches --smoothness-max (the shader's cap, default 1: none) and --reflection-scale (multiplies the fallback
interior reflection) are for experiments; the defaults are the game's.

Hands (--hands, on by default when Assets/Roomfire/Art/Hands/HandPoses.json has poses for the
weapon; --no-hands turns them off): FPHands.fbx is imported and skinned in numpy from the poses
named by --hand-poses (grip_R and support_L by default; CorvinAR7 also has reload_magazine_L and
reload_charge_L), in the weapon's model space, then placed with the weapon's own transform. The
hands get the same treatment as the weapon (their maps through the same G-buffer and shader), and
the hands look up their files in <root> first, then in the repository (hands_rig.py, DECISIONS 87).

Animation (--anim, DECISIONS 88): the frame the game's procedural animation shows at --anim-t
(fire: seconds after the shot, the bolt carrier back, trigger and trigger finger pulled; reload,
reload-empty and inspect: the fraction 0..1 of the reload or inspect). fp_anim.py mirrors the game's
timeline, sizes, weapon offset, moving parts (a weapon built in parts, CorvinAR7) and hand blends.

--model hdri is the previous preview: a Principled BSDF lit by one of Blender's studio HDRIs at
--level and --tint, with half-strength occlusion on the base colour. It ignores the game's lights.
"""
import json
import math
import os
import struct
import sys

import bpy
import numpy as np
from mathutils import Matrix

ROOT, NAME, OUT = sys.argv[1], sys.argv[2], sys.argv[3]


def opt(flag, default):
    return sys.argv[sys.argv.index(flag) + 1] if flag in sys.argv else default


def floats(text):
    return [float(v) for v in text.split(",")]


REPO = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", ".."))
ART = os.path.join(ROOT, "Assets", "Roomfire", "Art", "Weapons", NAME)
POSE = opt("--pose", "hip")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fp_camera  # noqa: E402  (the game's view-model camera, shared with the builders and the gate)
FOV = float(opt("--fov", fp_camera.VIEW_MODEL_FOV))
W, H = (int(v) for v in opt("--size", "%dx%d" % fp_camera.REVIEW_SIZE).split("x"))
BACKDROP = opt("--backdrop", None)
LOD = int(opt("--lod", 0))
MODEL = opt("--model", "game")
assert MODEL in ("game", "hdri"), "--model is game or hdri"
SAMPLES = int(opt("--samples", 48 if MODEL == "hdri" else 32))
# --model game
SHADER = opt("--shader", "weapon")
assert SHADER in ("weapon", "lit"), "--shader is weapon or lit"
ESTIMATE = opt("--estimate", "photo")
assert ESTIMATE in ("photo", "ios", "none"), "--estimate is photo, ios or none"
LUMENS = opt("--lumens", None)
MASK = opt("--mask", None)                    # PNG: weapon coverage in red, hands in green (HUD overlap checks)
BRIGHTNESS = opt("--brightness", None)
CCT = opt("--cct", None)
INTERIOR = opt("--interior", os.path.join(REPO, "Assets", "Roomfire", "Resources", "Lighting", "RoomfireInterior.hdr"))
PROBES = [tuple(int(v) for v in p.split(",")) for p in opt("--probe", "").split(";") if p]   # x,y;x,y (pixels, top left)
GRAIN = float(opt("--grain", 1.0))           # 0 turns the sensor grain off (for diffing renders)
# interior: the generated cubemap ArRig sets (always there). photo: a stand-in for an AR environment
# probe of the real room (ARKit environment texturing, once a probe covers the weapon), from the backdrop.
REFLECTION = opt("--reflection", "interior")
assert REFLECTION in ("interior", "photo"), "--reflection is interior or photo"

# The game's constants, as RoomfireWeapon.shader, ProjectSetup.WeaponLook and LightMath hold them.
# tools/ci/repo_checks.py fails if any of these no longer matches the game's value.
LUMA = np.array([0.2126, 0.7152, 0.0722])
SMOOTHNESS_MAX = 1.0                          # _SmoothnessMax: no cap (v1 maps' materials set 0.7, a gutter guard)
SMOOTHNESS_CAP = float(opt("--smoothness-max", SMOOTHNESS_MAX))   # look-development experiments only
LIT_SMOOTHNESS_MAX = 0.7                      # RuntimeMaterials.LitSmoothnessMax: the Lit copy's smoothness scale
SPECULAR_AA_VARIANCE = 0.15                   # _SpecularAAVariance (geometric specular AA, DECISIONS 119)
SPECULAR_AA_THRESHOLD = 0.2                   # _SpecularAAThreshold
REFLECTION_SCALE = float(opt("--reflection-scale", 1.0))          # x the fallback interior reflection
STATS = opt("--stats", None)
HIGHLIGHT_KNEE = 0.55                         # _HighlightKnee
RIM_STRENGTH = 0.25                           # _RimStrength
RIM_POWER = 8.0                               # _RimPower
GRAIN_BRIGHT = 0.008                          # _GrainBright
GRAIN_DARK = 0.035                            # _GrainDark
HORIZON_FADE = 1.3                            # HorizonFade's k
ENV_C0 = (-1.0, -0.0275, -0.572, 0.022)       # EnvironmentBRDFApprox's c0
ENV_C1 = (1.0, 0.0425, 1.04, -0.04)           # and c1
MIN_LEVEL = 0.5                               # LightMath.MinLevel: one stop under a normal room
MAX_LEVEL = 2.0                               # LightMath.MaxLevel
NOMINAL_LUMENS = 1000.0                       # LightMath.NominalLumens: ARKit's ambient intensity at level 1
MIN_REFLECTION = 0.1                          # LightMath.MinReflection
MAX_REFLECTION = 1.0                          # LightMath.MaxReflection
MIN_TINT_LUMINANCE = 0.25                     # LightMath.MinTintLuminance
TINT_SATURATION = 0.5                         # LightMath.TintSaturation
ROOM_LIGHT_PER_LEVEL = 0.55                   # LightMath.RoomLightPerLevel: the guessed main light
ROOM_LIGHT_PITCH = 50.0                       # LightMath.RoomLightPitch
ROOM_LIGHT_YAW = -30.0                        # LightMath.RoomLightYaw
AMBIENT_UP = 0.36                             # LightMath.AmbientUp: SH(n) = T L (up + down + (up - down) n.y) / 2
AMBIENT_DOWN = 0.24                           # LightMath.AmbientDown
SKY_OCCLUSION = 0.8                           # _SkyOcclusion: ambient x lerp(1, k, saturate(N.y)) (DECISIONS 72, 152)
OVERHEAD_OCCLUSION = 0.8                      # _OverheadOcclusion: main light x lerp(1, k, saturate(L.y))
PLAYER_YAW = float(opt("--yaw", 0.0))         # where the player looks in the room, degrees right of +z
# --model hdri
LIGHT = opt("--light", "interior")
LEVEL = float(opt("--level", 0.14))          # mean radiance of the room light after scaling
TINT = floats(opt("--tint", "1,1,1"))         # colour of the room's light, e.g. 1,0.86,0.68 for warm lamps
EXPOSURE = float(opt("--exposure", 0.0))

rig = json.load(open(os.path.join(ART, NAME + ".rig.json")))
pos = floats(opt("--pos", ",".join(str(v) for v in rig.get(POSE, [0.0, 0.0, 0.4]))))
if POSE == "hip" and "--pos" not in sys.argv:
    pos = [round(v, 5) for v in fp_camera.hip_on_screen(pos, W / H)]     # ViewModelMotion's narrow-screen scale
rot = floats(opt("--rot", ",".join(str(v) for v in rig.get(POSE + "Rot", [0.0, 0.0, 0.0]))))
ANIM = None
if "--anim" in sys.argv:
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import fp_anim
    ANIM = fp_anim.State(opt("--anim", "fire"), float(opt("--anim-t", 0.0)),
                         fp_anim.CLASS_OF.get(NAME, "AssaultRifle"), rig.get("parts", []))

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = SAMPLES
scene.cycles.use_denoising = True

bpy.ops.import_scene.fbx(filepath=os.path.join(ART, NAME + ".fbx"))
weapon = next((o for o in bpy.data.objects if o.type == "MESH" and o.name.endswith("_LOD%d" % LOD)), None)
assert weapon is not None, "no _LOD%d mesh in the FBX" % LOD
# A weapon built in parts (build_corvin_ar7) has its other LOD0 parts as children of the _LOD0 mesh.
parts = [weapon] + [o for o in weapon.children_recursive if o.type == "MESH"]
for o in list(bpy.data.objects):
    if o not in parts:
        bpy.data.objects.remove(o, do_unlink=True)
if ANIM is not None:
    # Moving parts where the animation has them, before the parts are joined (Unity -> Blender import
    # space: u = BM b, so a model-space map x -> R x + t is b -> BM^T R BM b + BM^T t).
    _bm = np.array([[-1.0, 0.0, 0.0], [0.0, 0.0, 1.0], [0.0, -1.0, 0.0]])
    for name, part in ANIM.parts.items():
        o = next((ob for ob in parts if ob.name.split(".")[0] == part["node"]), None)
        if o is None:
            continue
        R, t = ANIM.part_transform(name)
        m = np.eye(4)
        m[:3, :3] = _bm.T @ R @ _bm
        m[:3, 3] = _bm.T @ t
        o.matrix_world = Matrix(m.tolist()) @ o.matrix_world
        bpy.context.view_layer.update()  # a child (the pistol's safety on its slide) reads its moved parent
    print("[fp_preview] anim %s t=%s reload %s" % (opt("--anim", ""), opt("--anim-t", "0"),
          {k: round(v, 3) for k, v in ANIM.r.items() if v}))
if len(parts) > 1:
    bpy.ops.object.select_all(action="DESELECT")
    for o in parts:
        o.select_set(True)
    bpy.context.view_layer.objects.active = weapon
    bpy.ops.object.join()
    weapon = bpy.context.view_layer.objects.active

# ----------------------------------------------------------------------------- material from the maps


def make_material(art, prefix):
    """The preview material for one asset's maps (<prefix>_BaseColor.png, _MetallicSmoothness.png, _Normal.png)."""
    def image(suffix, color_space):
        img = bpy.data.images.load(os.path.join(art, prefix + suffix))
        img.colorspace_settings.name = color_space
        return img

    mat = bpy.data.materials.new(prefix + "_preview")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]

    def tex(img):
        t = nt.nodes.new("ShaderNodeTexImage")
        t.image = img
        return t

    base = tex(image("_BaseColor.png", "sRGB"))
    ms = tex(image("_MetallicSmoothness.png", "Non-Color"))
    ms.image.alpha_mode = "CHANNEL_PACKED"                       # alpha is smoothness, not coverage
    nrm = tex(image("_Normal.png", "Non-Color"))
    # Occlusion: its own map, or packed into the metallic-smoothness green (DECISIONS 75). Either way
    # the green channel is read.
    occ_file = "_Occlusion.png" if os.path.isfile(os.path.join(art, prefix + "_Occlusion.png")) else "_MetallicSmoothness.png"
    occ = tex(image(occ_file, "Non-Color"))
    occ_g = nt.nodes.new("ShaderNodeSeparateColor")
    nt.links.new(occ.outputs["Color"], occ_g.inputs["Color"])
    nmap = nt.nodes.new("ShaderNodeNormalMap")                   # tangent space, +y up, MikkTSpace: as Unity
    nt.links.new(nrm.outputs["Color"], nmap.inputs["Color"])

    if MODEL == "hdri":
        # URP Lit applies occlusion to ambient light only; half strength on the base colour stands in for it.
        ao = nt.nodes.new("ShaderNodeMixRGB")
        ao.blend_type = "MULTIPLY"
        ao.inputs["Fac"].default_value = 0.5
        nt.links.new(base.outputs["Color"], ao.inputs["Color1"])
        nt.links.new(occ_g.outputs["Green"], ao.inputs["Color2"])
        nt.links.new(ao.outputs["Color"], bsdf.inputs["Base Color"])
        nt.links.new(ms.outputs["Color"], bsdf.inputs["Metallic"])
        inv = nt.nodes.new("ShaderNodeInvert")                   # roughness = 1 - smoothness (alpha)
        nt.links.new(ms.outputs["Alpha"], inv.inputs["Color"])
        nt.links.new(inv.outputs["Color"], bsdf.inputs["Roughness"])
        nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    else:
        # G-buffer: the surface itself is plain white diffuse lit only by the main light (its shadow);
        # everything the shader needs goes out as AOVs.
        nt.nodes.remove(bsdf)
        diff = nt.nodes.new("ShaderNodeBsdfDiffuse")
        diff.inputs["Color"].default_value = (1, 1, 1, 1)
        nt.links.new(diff.outputs["BSDF"], nt.nodes["Material Output"].inputs["Surface"])
        geo = nt.nodes.new("ShaderNodeNewGeometry")
        sep_ms = nt.nodes.new("ShaderNodeSeparateColor")
        nt.links.new(ms.outputs["Color"], sep_ms.inputs["Color"])
        sep_oc = occ_g
        msa = nt.nodes.new("ShaderNodeCombineColor")                 # metallic R, smoothness A, occlusion G
        nt.links.new(sep_ms.outputs["Red"], msa.inputs["Red"])
        nt.links.new(ms.outputs["Alpha"], msa.inputs["Green"])
        nt.links.new(sep_oc.outputs["Green"], msa.inputs["Blue"])
        for name, socket in (("alb", base.outputs["Color"]), ("nrm", nmap.outputs["Normal"]),
                             ("geo", geo.outputs["Normal"]), ("inc", geo.outputs["Incoming"]),
                             ("msa", msa.outputs["Color"])):
            if name not in scene.view_layers[0].aovs:
                aov = scene.view_layers[0].aovs.add()
                aov.name, aov.type = name, "COLOR"
            out_node = nt.nodes.new("ShaderNodeOutputAOV")
            out_node.aov_name = name
            nt.links.new(socket, out_node.inputs["Color"])
    return mat


mat = make_material(ART, NAME)
weapon.data.materials.clear()
weapon.data.materials.append(mat)
weapon.pass_index = 1                                          # stats: weapon 1, hands 2

# ----------------------------------------------------------------------------- pose, as Unity applies it


def unity_euler(pitch, yaw, roll):
    """Quaternion.Euler(pitch, yaw, roll) as a matrix on Unity coordinates: about z, then x, then y."""
    x, y, z = (math.radians(v) for v in (pitch, yaw, roll))
    rx = np.array([[1, 0, 0], [0, math.cos(x), -math.sin(x)], [0, math.sin(x), math.cos(x)]])
    ry = np.array([[math.cos(y), 0, math.sin(y)], [0, 1, 0], [-math.sin(y), 0, math.cos(y)]])
    rz = np.array([[math.cos(z), -math.sin(z), 0], [math.sin(z), math.cos(z), 0], [0, 0, 1]])
    return ry @ rx @ rz


SWAP = np.array([[1.0, 0, 0], [0, 0, 1], [0, 1, 0]])          # Unity (x, y, z) <-> scene (x, z, y)
# --anim-no-offset keeps the weapon at --pose (or --pos/--rot) to look at the parts and hands alone.
_anim_pos, _anim_euler = ANIM.offset() if ANIM is not None and "--anim-no-offset" not in sys.argv else (np.zeros(3), np.zeros(3))
# ViewModelMotion: localRotation = sway/recoil * animation * base pose; position = base + animation.
r = SWAP @ unity_euler(*_anim_euler) @ unity_euler(*rot) @ SWAP
p = SWAP @ (np.array(pos) + _anim_pos)
pose = Matrix.Translation(p.tolist()) @ Matrix([list(row) for row in r]).to_4x4()
weapon.matrix_world = pose @ Matrix.Rotation(math.pi, 4, "Z") @ weapon.matrix_world

# ----------------------------------------------------------------------------- first-person hands


def add_hands():
    """FPHands posed from HandPoses.json in the weapon's space, so they ride with the weapon's pose."""
    import hands_rig as hr
    with open(HANDS_JSON) as f:
        poses = json.load(f)["weapons"][NAME]["poses"]
    hands, objs, new = hr.load(os.path.join(HANDS_ART, "FPHands.fbx"), os.path.join(HANDS_ART, "FPHands.rig.json"))
    hmat = make_material(HANDS_ART, "FPHands")
    used = set()
    posed = {}
    if ANIM is not None:
        with open(os.path.join(HANDS_ART, "FPHands.rig.json")) as f:
            rb = json.load(f)["bones"]
        with open(HANDS_JSON) as f:
            order = json.load(f)["bones"]
        posed = ANIM.hands(poses, order, {b: rb[b]["parent"] for b in order}, {b: rb[b]["head"] for b in order}, hr.quat_matrix)
    for key in (["anim_" + s for s in posed] if posed else HAND_POSES):
        if posed:
            side = key[-1]
            D, P = posed[side]
        else:
            pz = poses[key]
            side = pz["hand"]
            D = {b: hr.quat_matrix(v["delta"]) for b, v in pz["bones"].items()}
            P = {b: np.array(v["position"]) for b, v in pz["bones"].items()}
        h, ob = hands[side], objs[side]
        co = h.skin(D, P) @ hr.BM                                # Unity -> Blender import space
        ob.parent = None
        ob.modifiers.clear()
        ob.matrix_world = pose @ Matrix.Rotation(math.pi, 4, "Z")
        ob.data.vertices.foreach_set("co", co.ravel())
        ob.data.update()
        ob.data.materials.clear()
        ob.data.materials.append(hmat)
        ob.pass_index = 2
        used.add(ob)
    for o in new:
        if o not in used:
            bpy.data.objects.remove(o, do_unlink=True)
    print("[fp_preview] hands: %s" % ", ".join(HAND_POSES))


HANDS_ART = os.path.join(ROOT, "Assets", "Roomfire", "Art", "Hands")
if not os.path.isfile(os.path.join(HANDS_ART, "FPHands.fbx")):
    HANDS_ART = os.path.join(REPO, "Assets", "Roomfire", "Art", "Hands")
HANDS_JSON = opt("--hand-file", os.path.join(HANDS_ART, "HandPoses.json"))
HAND_POSES = opt("--hand-poses", "grip_R,support_L").split(",")
_has_poses = os.path.isfile(HANDS_JSON) and NAME in json.load(open(HANDS_JSON)).get("weapons", {})
HANDS = ("--hands" in sys.argv or _has_poses) and "--no-hands" not in sys.argv
if HANDS:
    assert _has_poses, "--hands: no poses for %s in %s" % (NAME, HANDS_JSON)
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    add_hands()

cam_data = bpy.data.cameras.new("eye")
cam_data.sensor_fit = "VERTICAL"
cam_data.angle_y = math.radians(FOV)
cam_data.clip_start = 0.01
cam = bpy.data.objects.new("eye", cam_data)
bpy.context.collection.objects.link(cam)
cam.rotation_euler = (math.radians(90), 0, 0)                  # looks down +y with z up
scene.camera = cam
scene.render.resolution_x, scene.render.resolution_y = W, H
scene.render.resolution_percentage = 100
scene.render.film_transparent = True
scene.view_settings.view_transform = "Standard"                # no tone mapping, as URP renders the view model

# ----------------------------------------------------------------------------- backdrop (sRGB values)


def load_backdrop():
    if not BACKDROP:
        return None
    photo = bpy.data.images.load(BACKDROP)
    pw, ph = photo.size
    k = max(W / pw, H / ph)                                    # cover the frame, crop the overflow
    photo.scale(max(W, int(round(pw * k))), max(H, int(round(ph * k))))
    pw, ph = photo.size
    bgp = np.empty(pw * ph * 4, dtype=np.float32)
    photo.pixels.foreach_get(bgp)
    bgp = bgp.reshape(ph, pw, 4)
    y0, x0 = (ph - H) // 2, (pw - W) // 2
    return bgp[y0:y0 + H, x0:x0 + W, :3]                       # rows bottom to top, sRGB-encoded


def save(rgb_srgb):
    out = np.concatenate([np.clip(rgb_srgb, 0, 1), np.ones((H, W, 1), dtype=np.float32)], axis=2)
    res = bpy.data.images.new("out", W, H, alpha=False)
    res.pixels.foreach_set(out.astype(np.float32).ravel())
    res.file_format = "JPEG" if OUT.lower().endswith((".jpg", ".jpeg")) else "PNG"
    res.filepath_raw = OUT
    res.save(quality=90)


def to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((np.maximum(c, 0.04045) + 0.055) / 1.055) ** 2.4)


def to_srgb(c):
    c = np.clip(c, 0.0, 1.0)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(np.maximum(c, 0.0031308), 1 / 2.4) - 0.055)


# ============================================================================= --model hdri (the old preview)


def render_hdri():
    world = bpy.data.worlds.new("room")
    world.use_nodes = True
    wn, wl = world.node_tree.nodes, world.node_tree.links
    bg = wn["Background"]
    env = wn.new("ShaderNodeTexEnvironment")
    env.image = bpy.data.images.load(os.path.join(bpy.utils.system_resource("DATAFILES"), "studiolights", "world",
                                                  LIGHT + ".exr"))
    # Scale the map to a known level and take out its colour cast, as a phone camera's auto exposure and
    # white balance do before AR light estimation hands the room's light to the weapon.
    ew, eh = env.image.size
    texels = np.empty(ew * eh * 4, dtype=np.float32)
    env.image.pixels.foreach_get(texels)
    texels = np.minimum(texels.reshape(eh, ew, 4)[:, :, :3], 50.0)
    solid = np.cos((np.arange(eh) + 0.5) / eh * math.pi - math.pi / 2)[:, None, None]
    mean = (texels * solid).sum((0, 1)) / (solid.sum() * ew)
    balance = wn.new("ShaderNodeMixRGB")
    balance.blend_type = "MULTIPLY"
    balance.inputs["Fac"].default_value = 1.0
    balance.inputs["Color2"].default_value = (*(LEVEL / mean * np.array(TINT)).tolist(), 1.0)
    wl.new(env.outputs["Color"], balance.inputs["Color1"])
    wl.new(balance.outputs["Color"], bg.inputs["Color"])
    bg.inputs["Strength"].default_value = 1.0
    scene.world = world
    scene.view_settings.exposure = EXPOSURE
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    tmp = OUT + ".layer.png"
    scene.render.filepath = tmp
    bpy.ops.render.render(write_still=True)

    layer = bpy.data.images.load(tmp)
    fg = np.empty(W * H * 4, dtype=np.float32)
    layer.pixels.foreach_get(fg)
    fg = fg.reshape(H, W, 4)
    back = load_backdrop()
    if back is None:
        back = np.full((H, W, 3), 0.115, dtype=np.float32)
    a = fg[:, :, 3:4]
    save(fg[:, :, :3] * a + back * (1.0 - a))
    os.remove(tmp)
    print("[fp_preview] %s %s pos %s rot %s -> %s (hdri)" % (NAME, POSE, pos, rot, OUT))


# ============================================================================= --model game


def read_exr(path):
    """Channels of an uncompressed scanline OpenEXR, single or multipart (Blender 5 writes one part per
    pass with codec NONE), as {channel name: rows top first}."""
    data = open(path, "rb").read()
    magic, version = struct.unpack_from("<II", data, 0)
    assert magic == 20000630, "not an OpenEXR file"
    multipart = bool(version & 0x1000)
    at, parts = 8, []
    while True:
        if data[at] == 0:                                     # empty header: end of the header list
            at += 1
            break
        attrs = {}
        while True:
            end = data.index(b"\0", at)
            name = data[at:end].decode()
            at = end + 1
            if not name:
                break
            end = data.index(b"\0", at)
            size = struct.unpack_from("<i", data, end + 1)[0]
            attrs[name] = data[end + 5:end + 5 + size]
            at = end + 5 + size
        assert attrs["compression"][0] == 0, "EXR must be uncompressed"
        channels, c, value = [], 0, attrs["channels"]
        while value[c] != 0:
            e = value.index(b"\0", c)
            channels.append((value[c:e].decode(), struct.unpack_from("<i", value, e + 1)[0]))
            c = e + 17
        parts.append((channels, struct.unpack_from("<4i", attrs["dataWindow"])))
        if not multipart:
            break
    out = {}
    tables = []
    for channels, (x0, y0, x1, y1) in parts:
        h = y1 - y0 + 1
        tables.append(np.frombuffer(data, dtype="<u8", count=h, offset=at))
        at += 8 * h
        for n, _ in channels:
            out[n] = np.empty((h, x1 - x0 + 1), dtype=np.float32)
    for index, (channels, (x0, y0, x1, y1)) in enumerate(parts):
        w = x1 - x0 + 1
        for off in tables[index]:
            c = int(off) + (4 if multipart else 0)
            y = struct.unpack_from("<i", data, c)[0] - y0
            c += 8
            for n, t in channels:
                dt, nb = ("<f2", 2) if t == 1 else ("<f4", 4)
                out[n][y] = np.frombuffer(data, dtype=dt, count=w, offset=c)
                c += w * nb
    return out


def planck_tint(kelvin):
    """Linear sRGB colour of the Planckian locus at kelvin (Kim et al. cubic fit), largest channel 1."""
    t = float(np.clip(kelvin, 1667.0, 25000.0))
    if t <= 4000:
        x = -0.2661239e9 / t ** 3 - 0.2343589e6 / t ** 2 + 0.8776956e3 / t + 0.179910
    else:
        x = -3.0258469e9 / t ** 3 + 2.1070379e6 / t ** 2 + 0.2226347e3 / t + 0.240390
    if t <= 2222:
        y = -1.1063814 * x ** 3 - 1.34811020 * x ** 2 + 2.18555832 * x - 0.20219683
    elif t <= 4000:
        y = -0.9549476 * x ** 3 - 1.37418593 * x ** 2 + 2.09137015 * x - 0.16748867
    else:
        y = 3.0817580 * x ** 3 - 5.87338670 * x ** 2 + 3.75112997 * x - 0.37001483
    rgb = np.linalg.inv(XYZ_FROM_RGB) @ np.array([x / y, 1.0, (1 - x - y) / y])
    rgb = np.maximum(rgb, 0.0)
    return rgb / rgb.max()


XYZ_FROM_RGB = np.array([[0.4124, 0.3576, 0.1805], [0.2126, 0.7152, 0.0722], [0.0193, 0.1192, 0.9505]])


def estimate_from_photo(back_srgb):
    """What the brightness-and-colour branch of ArLightEstimator would get from this camera frame."""
    luma = back_srgb @ np.array([0.2126, 0.7152, 0.0722])
    brightness = float(luma.mean()) if BRIGHTNESS is None else float(BRIGHTNESS)
    if CCT is None:
        mean = to_linear(back_srgb).reshape(-1, 3).mean(0)
        X, Y, Z = XYZ_FROM_RGB @ mean
        x, y = X / (X + Y + Z), Y / (X + Y + Z)
        n = (x - 0.3320) / (0.1858 - y)
        kelvin = float(np.clip(449 * n ** 3 + 3525 * n ** 2 + 6823.3 * n + 5520.33, 1700, 12000))
    else:
        kelvin = float(CCT)
    return brightness, kelvin


def equirect_dirs(w, h):
    """Unit direction per pixel of the generator's lat-long layout (u = 0.5 is +z, u grows to +x, v = 0 up)."""
    u = (np.arange(w) + 0.5) / w
    v = (np.arange(h) + 0.5) / h
    phi, theta = np.meshgrid((u - 0.5) * 2 * np.pi, (0.5 - v) * np.pi)
    return np.stack([np.cos(theta) * np.sin(phi), np.sin(theta), np.cos(theta) * np.cos(phi)], -1), np.cos(theta)


def box_down(img, f):
    h, w, c = img.shape
    return img.reshape(h // f, f, w // f, f, c).mean((1, 3))


def load_interior(path):
    """The interior as a lat-long array, top row first."""
    img = bpy.data.images.load(path)
    iw, ih = img.size
    px = np.empty(iw * ih * 4, dtype=np.float32)
    img.pixels.foreach_get(px)
    return px.reshape(ih, iw, 4)[::-1, :, :3].astype(np.float64)


def photo_probe(back_srgb, w=1024, h=512):
    """A stand-in for an AR environment probe of the real room, from the one frame we have: each
    direction in front looks the photo up through the view-model camera's projection, directions
    off the frame take its nearest edge, directions behind mirror the front. Linear, as captured."""
    img = to_linear(back_srgb[::-1])                              # top row first
    ph, pw, _ = img.shape
    d, _ = equirect_dirs(w, h)
    dz = np.maximum(np.abs(d[..., 2]), 1e-3)
    tv = math.tan(math.radians(FOV) / 2)
    th = tv * pw / ph
    u = np.clip(0.5 + d[..., 0] / dz / (2 * th), 0, 1) * (pw - 1)
    v = np.clip(0.5 - d[..., 1] / dz / (2 * tv), 0, 1) * (ph - 1)
    return img[np.round(v).astype(int), np.round(u).astype(int)].astype(np.float64)


def prefilter(env):
    """Mips 0..6 of a lat-long map as Unity's GGX specular convolution makes them, as lat-long maps."""
    iw = env.shape[1]
    sharp = box_down(env, iw // 256)                              # 256 x 128: about a 256 px cube face's detail
    src = box_down(env, iw // 128)
    sdirs, scos = equirect_dirs(src.shape[1], src.shape[0])
    sdirs = sdirs.reshape(-1, 3)
    sw = (scos * (2 * np.pi / src.shape[1]) * (np.pi / src.shape[0])).reshape(-1)
    srad = src.reshape(-1, 3)
    mips = [sharp, sharp]
    for m in range(2, 7):
        pr = solve_mip(m)
        a2 = max(pr * pr, 2 ** -7) ** 2
        out = np.empty_like(srad)
        for c0 in range(0, len(sdirs), 1024):
            cos = np.clip(sdirs[c0:c0 + 1024] @ sdirs.T, -1, 1)
            noh2 = (1 + cos) * 0.5                                # cos(theta / 2)^2
            d = a2 / (np.pi * (noh2 * (a2 - 1) + 1) ** 2)
            wgt = d * np.maximum(cos, 0) * sw
            out[c0:c0 + 1024] = (wgt @ srad) / wgt.sum(1, keepdims=True)
        mips.append(out.reshape(src.shape))
    return mips


def solve_mip(m):
    """Perceptual roughness p with 6 p (1.7 - 0.7 p) = m."""
    if m >= 6:
        return 1.0
    a, b, c = -4.2, 10.2, -float(m)
    return (-b + math.sqrt(b * b - 4 * a * c)) / (2 * a)


def sample_latlong(img, d):
    h, w, _ = img.shape
    u = (np.arctan2(d[:, 0], d[:, 2]) / (2 * np.pi) + 0.5) * w - 0.5
    v = (0.5 - np.arcsin(np.clip(d[:, 1], -1, 1)) / np.pi) * h - 0.5
    x0 = np.floor(u).astype(int)
    y0 = np.clip(np.floor(v).astype(int), 0, h - 1)
    y1 = np.clip(y0 + 1, 0, h - 1)
    fx, fy = (u - x0)[:, None], np.clip(v - np.floor(v), 0, 1)[:, None]
    x0m, x1m = x0 % w, (x0 + 1) % w
    return ((img[y0, x0m] * (1 - fx) + img[y0, x1m] * fx) * (1 - fy) +
            (img[y1, x0m] * (1 - fx) + img[y1, x1m] * fx) * fy)


def room_tint(c):
    """The room light's tint from a reported colour (LightMath.RoomTint): unit luminance, part of the
    way to white; colour only, the level is separate."""
    c = np.asarray(c, dtype=np.float64)
    c = c / c.max()
    return 1.0 + TINT_SATURATION * (c / max(float(c @ LUMA), MIN_TINT_LUMINANCE) - 1.0)


def env_brdf_approx(f0, perceptual, nov):
    """Karis' fit of the split-sum environment BRDF (Unreal's EnvBRDFApprox), as the shader writes it."""
    c0 = np.array(ENV_C0)
    c1 = np.array(ENV_C1)
    r = perceptual[:, None] * c0 + c1
    a004 = np.minimum(r[:, 0] * r[:, 0], np.exp2(-9.28 * nov)) * r[:, 0] + r[:, 1]
    a = -1.04 * a004 + r[:, 2]
    b = 1.04 * a004 + r[:, 3]
    return f0 * a[:, None] + b[:, None]


def specular_occlusion(nov, ao, rough):
    """Lagarde and de Rousiers' specular occlusion from the ambient occlusion, N.V and roughness."""
    return np.clip((nov + ao) ** np.exp2(-16.0 * rough - 1.0) - 1.0 + ao, 0.0, 1.0)


def horizon_fade(r, ng):
    """Reflections that point under the geometric surface fade out (normal maps tilt N past it)."""
    h = np.clip(1.0 + HORIZON_FADE * np.sum(r * ng, -1), 0.0, 1.0)
    return h * h


def shoulder(x, k=HIGHLIGHT_KNEE):
    rng = max(1.0 - k, 0.01)
    return np.minimum(x, k) + rng * (1.0 - np.exp(-np.maximum(x - k, 0.0) / rng))


def norm(v):
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-8)


def lstar(y):
    """CIE L* of relative luminance."""
    y = np.asarray(y, dtype=np.float64)
    return np.where(y > 216 / 24389, 116 * np.cbrt(y) - 16, y * 24389 / 27)


def tone_stats(out, back_lin, cov, index, note):
    """L* of the weapon's and the hands' pixels on the final image against the feed round them."""
    Y = out @ LUMA
    feed = back_lin @ LUMA
    solid = cov > 0.5
    res = {"name": NAME, "pose": POSE, "size": [W, H], "pos": pos, "rot": rot, "estimate": note,
           "smoothness_max": SMOOTHNESS_CAP, "reflection_scale": REFLECTION_SCALE,
           "anim": opt("--anim", None), "anim_t": float(opt("--anim-t", 0)) if ANIM is not None else None}
    for key, ids in (("weapon", (1,)), ("hands", (2,)), ("both", (1, 2))):
        m = solid & np.isin(index, ids)
        if m.sum() < 20:
            continue
        L = lstar(Y[m])
        res[key] = {"cover_pct": round(100.0 * float(m.mean()), 2),
                    "L_p10": round(float(np.percentile(L, 10)), 1), "L_mean": round(float(L.mean()), 1),
                    "L_p50": round(float(np.percentile(L, 50)), 1), "L_p90": round(float(np.percentile(L, 90)), 1),
                    "dark_pct": round(100.0 * float((Y[m] < 0.01).mean()), 1)}
    any_ = cov > 0.02
    if any_.any():
        # a 15 px ring of feed round the silhouette (a box dilation, separable)
        d = any_.astype(np.float32)
        k = 15
        for ax in (0, 1):
            c = np.cumsum(np.pad(d, [(k + 1, k) if a == ax else (0, 0) for a in (0, 1)]), axis=ax)
            d = (np.take(c, range(2 * k + 1, c.shape[ax]), axis=ax) - np.take(c, range(0, c.shape[ax] - 2 * k - 1), axis=ax)) > 0
            d = d.astype(np.float32)
        ring = (d > 0) & ~any_
        res["feed_ring_L"] = round(float(lstar(feed[ring].mean())), 1)
    res["feed_L"] = round(float(lstar(feed.mean())), 1)
    print("[fp_preview] stats " + json.dumps(res))
    if STATS:
        with open(STATS, "w") as f:
            json.dump(res, f, indent=1)


def render_game():
    back = load_backdrop()
    if back is None:
        back = np.full((H, W, 3), 0.115, dtype=np.float32)

    # The estimate ArLightEstimator would settle on, and what it hands the shader.
    if ESTIMATE in ("photo", "ios"):
        brightness, kelvin = estimate_from_photo(back)
        if ESTIMATE == "ios":
            lumens = float(LUMENS) if LUMENS is not None else brightness * 2000.0
            raw = lumens / NOMINAL_LUMENS
            source = "lumens %.0f" % lumens
        else:
            raw = brightness / 0.5
            source = "brightness %.3f" % brightness
        level = float(np.clip(raw, MIN_LEVEL, MAX_LEVEL))
        tint = room_tint(planck_tint(kelvin))
        darkness = float(np.clip(1.0 - raw, 0.0, 1.0))
        note = "%s level %.3f (raw %.3f), %d K tint %s" % (source, level, raw, kelvin, np.round(tint, 3))
    else:
        level, darkness, tint = 1.0, 0.0, np.ones(3)
        note = "no estimate yet: ArRig defaults"
    light_rot = (ROOM_LIGHT_PITCH, ROOM_LIGHT_YAW - PLAYER_YAW, 0.0)       # into the view's axes
    light_color = tint * ROOM_LIGHT_PER_LEVEL * level
    sh_tint = refl_tint = tint
    reflection = float(np.clip(level, MIN_REFLECTION, MAX_REFLECTION))
    to_light = -(unity_euler(*light_rot) @ np.array([0.0, 0.0, 1.0]))   # Unity world, towards the light

    # Sun along the same direction, only for the main light's shadow.
    sun_data = bpy.data.lights.new("main", "SUN")
    sun_data.energy = 1.0
    sun_data.angle = math.radians(2.0)
    sun = bpy.data.objects.new("main", sun_data)
    bpy.context.collection.objects.link(sun)
    d = SWAP @ (-to_light)                                     # scene direction the light travels
    sun.matrix_world = _look_along(d)
    world = bpy.data.worlds.new("black")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.0
    scene.world = world
    scene.render.use_compositing = False
    scene.view_layers[0].use_pass_object_index = True
    s = scene.render.image_settings
    if hasattr(s, "media_type"):                               # Blender 5: multilayer is a media type
        s.media_type = "MULTI_LAYER_IMAGE"
    s.file_format = "OPEN_EXR_MULTILAYER"
    s.color_depth = "32"
    s.exr_codec = "NONE"
    tmp = OUT + ".gbuffer.exr"
    scene.render.filepath = tmp
    bpy.ops.render.render(write_still=True)
    ch = read_exr(tmp)
    os.remove(tmp)

    def get(name, n=3):
        key = [k for k in ch if k.split(".")[-2:-1] == [name]]
        comps = "RGB" if n == 3 else "A"
        arr = [ch[[k for k in key if k.endswith("." + c)][0]] for c in comps]
        return np.stack(arr, -1)[::-1]                          # bottom row first, as bpy images

    alpha = get("Combined", 1)[..., 0]
    mask = alpha > 1e-3
    a = alpha[mask][:, None]
    alb = get("alb")[mask] / a
    nrm_s = norm(get("nrm")[mask])
    geo_s = norm(get("geo")[mask])
    inc_s = norm(get("inc")[mask])
    msa = get("msa")[mask] / a
    lit = get("Combined")[mask][:, 0] / a[:, 0]

    N, Ng, V = (norm(v @ SWAP.T) for v in (nrm_s, geo_s, inc_s))   # into Unity axes
    metallic = np.clip(msa[:, 0], 0, 1)
    smooth = np.clip(msa[:, 1], 0, 1)
    occlusion = np.clip(msa[:, 2], 0, 1)[:, None]
    if SHADER == "weapon":
        # Geometric specular AA as the shader's SpecularAntiAliasing: the shading normal's change to the
        # next pixel (the GPU's per-quad differences, emulated by forward differences, backward at the
        # coverage's edge, where the GPU's helper pixels would extrapolate instead) widens the lobe.
        # The tiling detail normal is not in the G-buffer, so its share of the variance is not here.
        nf = norm(get("nrm") @ SWAP.T)
        inside = mask
        var = np.zeros(mask.shape)
        for ax in (0, 1):
            fwd = np.zeros_like(nf)
            ok = np.zeros(mask.shape, bool)
            sl_a = [slice(None)] * 2
            sl_b = [slice(None)] * 2
            sl_a[ax], sl_b[ax] = slice(None, -1), slice(1, None)
            pair = inside[tuple(sl_a)] & inside[tuple(sl_b)]
            d = nf[tuple(sl_b)] - nf[tuple(sl_a)]
            fwd[tuple(sl_a)] = np.where(pair[..., None], d, 0.0)       # forward difference
            ok[tuple(sl_a)] = pair
            bwd = np.zeros_like(nf)                                  # (not "back": that is the room plate)
            bwd[tuple(sl_b)] = np.where(pair[..., None], d, 0.0)       # backward, where forward leaves
            var += np.sum(np.where(ok[..., None], fwd, bwd) ** 2, -1)
        kernel = np.minimum(2.0 * SPECULAR_AA_VARIANCE * var[mask], SPECULAR_AA_THRESHOLD ** 2)
        smooth = np.minimum(smooth, SMOOTHNESS_CAP)
        r = (1.0 - smooth) ** 2
        smooth = 1.0 - np.clip(r * r + kernel, 0.0, 1.0) ** 0.25
    else:                                                       # the Lit copy (RuntimeMaterials.LitFallback)
        smooth = smooth * min(SMOOTHNESS_CAP, LIT_SMOOTHNESS_MAX)

    # Shadow: Cycles' white diffuse under a strength-1 sun is N.L / pi times the light that gets there.
    ngl = Ng @ to_light
    shadow = np.where(ngl > 0.02, np.clip(lit * math.pi / np.maximum(ngl, 1e-3), 0, 1), 0.0)
    shadow = 1.0 - 0.55 * (1.0 - shadow)                        # shadowStrength 0.55

    # URP BRDF data.
    one_minus_refl = 0.96 * (1 - metallic)
    diff_col = alb * one_minus_refl[:, None]
    f0 = 0.04 * (1 - metallic)[:, None] + alb * metallic[:, None]
    grazing = np.clip(smooth + 1 - one_minus_refl, 0, 1)[:, None]
    perceptual = 1 - smooth
    rough = np.maximum(perceptual ** 2, 2 ** -7)
    rough2 = np.maximum(rough ** 2, 2 ** -14)

    # Main light.
    ndl = np.clip(N @ to_light, 0, 1)
    radiance = light_color[None, :] * (shadow * ndl)[:, None]
    Hv = norm(to_light[None, :] + V)
    noh = np.clip(np.sum(N * Hv, -1), 0, 1)
    loh = np.clip(Hv @ to_light, 0, 1)
    dd = noh * noh * (rough2 - 1) + 1.00001
    spec_term = np.clip(rough2 / (dd * dd * np.maximum(0.1, loh * loh) * (rough * 4 + 2)), 0, 100)
    if SHADER == "weapon":                                      # the player's head and body (DECISIONS 72)
        radiance = radiance * (1.0 + (OVERHEAD_OCCLUSION - 1.0) * max(float(to_light[1]), 0.0))
    diffuse = diff_col * radiance
    specular = f0 * spec_term[:, None] * radiance

    # Ambient probe and the interior reflection.
    sh = sh_tint[None, :] * level * (0.5 * (AMBIENT_UP + AMBIENT_DOWN) + 0.5 * (AMBIENT_UP - AMBIENT_DOWN) * N[:, 1:2])
    sky = 1.0 + (SKY_OCCLUSION - 1.0) * np.clip(N[:, 1:2], 0, 1) if SHADER == "weapon" else 1.0
    diffuse += sh * sky * diff_col * occlusion
    if REFLECTION == "photo":
        mips = prefilter(photo_probe(back))
        reflection = 1.0                                       # reflectionIntensity scales only the custom cubemap
    else:
        mips = prefilter(load_interior(INTERIOR))
    Rv = norm(2 * np.sum(N * V, -1, keepdims=True) * N - V)
    into = Rv if REFLECTION == "photo" else Rv @ unity_euler(0.0, PLAYER_YAW, 0.0).T      # the room's axes
    mip = perceptual * (1.7 - 0.7 * perceptual) * 6
    lo = np.clip(np.floor(mip).astype(int), 0, 6)
    hi = np.clip(lo + 1, 0, 6)
    t = (mip - lo)[:, None]
    env = np.zeros_like(diffuse)
    for m in range(7):
        sel = (lo == m) | (hi == m)
        if not sel.any():
            continue
        val = sample_latlong(mips[m], into[sel])
        wgt = np.where(lo[sel] == m, 1 - t[sel, 0], 0) + np.where(hi[sel] == m, t[sel, 0], 0)
        env[sel] += val * wgt[:, None]
    if REFLECTION == "interior":
        env *= reflection * REFLECTION_SCALE                   # reflectionIntensity: the custom cubemap only
        if SHADER == "weapon":
            env *= refl_tint[None, :]                          # Lit does not read the tint
    else:
        refl_tint = np.ones(3)                                 # probes of the real room stay as captured
    nov = np.clip(np.sum(N * V, -1), 0, 1)
    if SHADER == "lit":
        fres = (1 - nov) ** 4
        env_brdf = (f0 * (1 - fres[:, None]) + grazing * fres[:, None]) / (rough2 + 1)[:, None]
        spec_occ = occlusion
    else:
        env_brdf = env_brdf_approx(f0, perceptual, nov)
        spec_occ = (specular_occlusion(nov, occlusion[:, 0], rough) * horizon_fade(Rv, Ng))[:, None]
    env_term = env * env_brdf * spec_occ
    specular += env_term

    if SHADER == "weapon":
        color = diffuse + shoulder(specular)
        rim = (1 - np.clip(np.sum(Ng * V, -1), 0, 1)) ** RIM_POWER * RIM_STRENGTH
        color += rim[:, None] * sh * occlusion
        rng = np.random.default_rng(1)
        g = rng.uniform(-1, 1, size=(len(color), 1)) * GRAIN
        amount = GRAIN_BRIGHT + (GRAIN_DARK - GRAIN_BRIGHT) * darkness
        gc = np.sqrt(np.maximum(color, 0)) + g * amount
        color = np.where(gc > 0, gc * gc, 0)
    else:
        color = diffuse + specular
    color = np.clip(color, 0, 1)                                 # 8-bit target, no HDR

    fg = np.zeros((H, W, 3))
    fg[mask] = color
    cov = np.clip(alpha, 0, 1)[..., None]
    out = fg * cov + to_linear(back) * (1 - cov)
    save(to_srgb(out))
    index = None
    for k in ch:
        if ".IndexOB." in k or ".Object Index." in k:
            index = np.round(ch[k][::-1]).astype(int)          # bottom row first, as the arrays above
            break
    if index is not None:
        tone_stats(out, to_linear(back), np.clip(alpha, 0, 1), index, note)
        if MASK:
            m = np.zeros((H, W, 4), dtype=np.float32)
            solid = np.clip(alpha, 0, 1)
            m[..., 0] = np.where(index == 1, solid, 0)
            m[..., 1] = np.where(index == 2, solid, 0)
            m[..., 3] = 1
            img = bpy.data.images.new("mask", W, H, alpha=False)
            img.pixels.foreach_set(m.ravel())
            img.file_format = "PNG"
            img.filepath_raw = MASK
            img.save()
    else:
        print("[fp_preview] no object index pass, no stats (channels %s)" % sorted(ch)[:12])
    if PROBES:
        terms = {"diffuse": diffuse, "reflection": env_term, "rim": rim[:, None] * sh * occlusion if SHADER == "weapon"
                 else np.zeros_like(diffuse), "metallic": metallic[:, None], "smooth": smooth[:, None],
                 "ao": occlusion, "N.V": nov[:, None]}
        idx = np.zeros((H, W), dtype=np.int64) - 1                # pixel -> index into the masked arrays
        idx[mask] = np.arange(mask.sum())
        for x, y in PROBES:
            rows = slice(H - 1 - y - 4, H - 1 - y + 5)            # image rows top first; arrays bottom first
            cols = slice(x - 4, x + 5)
            px = np.round(to_srgb(out)[rows, cols].reshape(-1, 3).mean(0) * 255).astype(int)
            sel = idx[rows, cols].ravel()
            sel = sel[sel >= 0]
            parts = " ".join("%s %s" % (k, np.round(v[sel].mean(0), 4).tolist()) for k, v in terms.items()) if len(sel) else ""
            print("[fp_preview] probe %d,%d sRGB %s %s" % (x, y, px.tolist(), parts))
    print("[fp_preview] %s %s pos %s rot %s -> %s (game, %s shader; %s; reflection %.2f x %s, darkness %.2f)"
          % (NAME, POSE, pos, rot, OUT, SHADER, note, reflection, np.round(refl_tint, 3).tolist(), darkness))


def _look_along(d):
    """Rotation whose -z axis (a Blender light's direction) points along d."""
    d = np.asarray(d, dtype=float)
    d = d / np.linalg.norm(d)
    z = -d
    up = np.array([0.0, 0.0, 1.0]) if abs(z[2]) < 0.99 else np.array([0.0, 1.0, 0.0])
    x = np.cross(up, z)
    x /= np.linalg.norm(x)
    y = np.cross(z, x)
    return Matrix([list(x), list(y), list(z)]).transposed().to_4x4()


if MODEL == "hdri":
    render_hdri()
else:
    render_game()

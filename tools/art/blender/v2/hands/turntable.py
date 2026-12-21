"""
FPHands v2 review renders under neutral studio light (round 2 review: the matched views showed the
pose, not the glove, and docs/art/turntables/hands_*.jpg still showed v1). Reads the shipped files as
Unity reads them (FPHands.fbx, FPHands.rig.json, the three PNG maps) and poses them with the game's own
linear blend skinning (hands_rig.py) from HandPoses.json.

    <blender python> -I tools/art/blender/v2/hands/turntable.py <repo root> --hands <dir> --out <dir>
        [--size 1600x1200] [--samples 64]

<dir> holds FPHands.fbx, FPHands.rig.json and FPHands_{BaseColor,MetallicSmoothness,Normal}.png (the
repository's Assets/Roomfire/Art/Hands, or a make.py --out with its tex/ maps copied in). Writes
hands_back.jpg (right hand at rest, back), hands_palm.jpg, hands_detail.jpg (guard, pads and cuff,
close), hands_fist.jpg (Bastion12 grip_R, the weapon in dark clay), hands_pistol.jpg (WaspVK9 grip_R
and support_L with the pistol in dark clay) and hands_turntable.jpg (the right hand at rest from six
sides). Material: Principled, base colour sRGB, metallic = R and roughness = 1 - A of
MetallicSmoothness, the tangent-space normal map (OpenGL, as Unity imports it). Light: a neutral
5500 K key, fill and rim over a mid-grey ground, so form and facets read without the room's colour.
"""
import json
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix, Vector

args = sys.argv[1:]
ROOT = os.path.abspath(args[0])


def opt(flag, default):
    return args[args.index(flag) + 1] if flag in args else default


HANDS = os.path.abspath(opt("--hands", os.path.join(ROOT, "Assets", "Roomfire", "Art", "Hands")))
OUT = os.path.abspath(opt("--out", os.path.join(ROOT, "docs", "art", "turntables")))
W, H = (int(v) for v in opt("--size", "1600x1200").split("x"))
SAMPLES = int(opt("--samples", 64))
EXPOSURE = float(opt("--exposure", -2.0))   # the area lights are bright; calibrated so the coyote back reads near its albedo L*
QUICK = "--quick" in args                    # only hands_back, for calibrating
sys.path.insert(0, os.path.join(ROOT, "tools", "art", "blender"))
import hands_rig  # noqa: E402

os.makedirs(OUT, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.samples = SAMPLES
scene.cycles.use_denoising = True
scene.render.resolution_x, scene.render.resolution_y = W, H
scene.render.image_settings.file_format = "JPEG"
scene.render.image_settings.quality = 90
scene.view_settings.view_transform = "AgX"
scene.view_settings.look = "AgX - Base Contrast"
scene.view_settings.exposure = EXPOSURE
COLL = scene.collection

world = bpy.data.worlds.new("studio")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.045, 0.046, 0.05, 1)
scene.world = world

hands, objs, new = hands_rig.load(os.path.join(HANDS, "FPHands.fbx"), os.path.join(HANDS, "FPHands.rig.json"))
POSES = json.load(open(os.path.join(ROOT, "Assets", "Roomfire", "Art", "Hands", "HandPoses.json")))
for o in new:
    if o.type == "MESH":
        o.modifiers.clear()
REST = {s: np.array([v.co[:] for v in objs[s].data.vertices]) for s in "RL"}


def image(fn, colour):
    img = bpy.data.images.load(os.path.join(HANDS, fn))
    img.colorspace_settings.name = "sRGB" if colour else "Non-Color"
    return img


def glove_material():
    m = bpy.data.materials.new("FPHands")
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    bc = nt.nodes.new("ShaderNodeTexImage")
    bc.image = image("FPHands_BaseColor.png", True)
    ms = nt.nodes.new("ShaderNodeTexImage")
    ms.image = image("FPHands_MetallicSmoothness.png", False)
    nm = nt.nodes.new("ShaderNodeTexImage")
    nm.image = image("FPHands_Normal.png", False)
    sep = nt.nodes.new("ShaderNodeSeparateColor")
    inv = nt.nodes.new("ShaderNodeMath")
    inv.operation = "SUBTRACT"
    inv.inputs[0].default_value = 1.0
    nmap = nt.nodes.new("ShaderNodeNormalMap")
    nt.links.new(bc.outputs["Color"], bsdf.inputs["Base Color"])
    nt.links.new(ms.outputs["Color"], sep.inputs["Color"])
    nt.links.new(sep.outputs["Red"], bsdf.inputs["Metallic"])
    nt.links.new(ms.outputs["Alpha"], inv.inputs[1])
    nt.links.new(inv.outputs[0], bsdf.inputs["Roughness"])
    nt.links.new(nm.outputs["Color"], nmap.inputs["Color"])
    nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    return m


def clay(rgb, rough):
    m = bpy.data.materials.new("clay")
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*rgb, 1)
    b.inputs["Roughness"].default_value = rough
    return m


GLOVE = glove_material()
WEAPON_CLAY = clay((0.035, 0.036, 0.04), 0.55)
GROUND = clay((0.18, 0.18, 0.185), 0.8)
for s in "RL":
    objs[s].data.materials.clear()
    objs[s].data.materials.append(GLOVE)
    for p in objs[s].data.polygons:
        p.use_smooth = True


def set_pose(side, posed_unity):
    """Posed Unity-space points into the object's local frame (Blender import frame: b = BM^T u)."""
    o = objs[side]
    b = posed_unity @ hands_rig.BM               # rows: u @ BM = (BM^T u)^T
    inv = np.array(o.matrix_world.inverted())
    loc = b @ inv[:3, :3].T + inv[:3, 3]
    o.data.vertices.foreach_set("co", loc.ravel())
    o.data.update()


def rest(side):
    objs[side].data.vertices.foreach_set("co", REST[side].ravel())
    objs[side].data.update()


def pose(wname, pname):
    p = POSES["weapons"][wname]["poses"][pname]
    h = hands[p["hand"]]
    D, P = {}, {}
    for bn, v in p["bones"].items():
        D[bn] = hands_rig.quat_matrix(v["delta"])
        P[bn] = np.array(v["position"])
    set_pose(p["hand"], h.skin(D, P))


def weapon(wname):
    path = os.path.join(ROOT, "Assets", "Roomfire", "Art", "Weapons", wname, wname + ".fbx")
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    got = [o for o in bpy.data.objects if o not in before]

    def lod0(o):
        while o is not None:
            if "_LOD0" in o.name:
                return True
            o = o.parent
        return False
    keep = [o for o in got if o.type == "MESH" and lod0(o)] or [o for o in got if o.type == "MESH"]
    for o in got:
        if o.type == "MESH" and o not in keep:
            o.hide_render = True
        if o.type == "MESH" and o in keep:
            o.data.materials.clear()
            o.data.materials.append(WEAPON_CLAY)
    return got


def bbox(objs_):
    pts = []
    for o in objs_:
        if o.type != "MESH" or o.hide_render:
            continue
        mw = o.matrix_world
        pts += [mw @ v.co for v in o.data.vertices]
    a = np.array(pts)
    return a.min(0), a.max(0)


cam_d = bpy.data.cameras.new("cam")
cam_d.lens = 70
cam = bpy.data.objects.new("cam", cam_d)
COLL.objects.link(cam)
scene.camera = cam
rig = bpy.data.objects.new("lights", None)
COLL.objects.link(rig)
LIGHTS = []
for name, e, size, col in (("key", 60.0, 0.35, (1.0, 0.985, 0.96)), ("fill", 18.0, 0.8, (0.96, 0.98, 1.0)),
                           ("rim", 45.0, 0.25, (1.0, 1.0, 1.0))):
    ld = bpy.data.lights.new(name, "AREA")
    ld.energy, ld.size, ld.color = e, size, col
    lo = bpy.data.objects.new(name, ld)
    COLL.objects.link(lo)
    LIGHTS.append(lo)
gd = bpy.data.meshes.new("ground")
gd.from_pydata([(-2, -2, 0), (2, -2, 0), (2, 2, 0), (-2, 2, 0)], [], [(0, 1, 2, 3)])
ground = bpy.data.objects.new("ground", gd)
ground.data.materials.append(GROUND)
COLL.objects.link(ground)


def aim(o, loc, target):
    o.location = loc
    d = Vector(target) - Vector(loc)
    o.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()


def shot(path, subjects, direction, fill=0.78, focus=None, radius=None):
    """Camera along `direction` from the focus (default: the subjects' centre) at the distance that puts a
    sphere of `radius` (default: half the subjects' diagonal) across `fill` of the frame's height; key
    light from the camera's upper side, fill opposite, rim from behind; no ground under a camera below."""
    lo, hi = bbox(subjects)
    c = (lo + hi) / 2 if focus is None else np.array(focus)
    r = float(np.linalg.norm(hi - lo)) / 2 if radius is None else radius
    d = np.array(direction, float)
    d /= np.linalg.norm(d)
    fov_v = 2 * np.arctan(18.0 * H / W / cam_d.lens)  # sensor 36 mm wide
    dist = r / np.tan(fov_v / 2 * fill)
    loc = c + d * dist
    ground.hide_render = bool(d[2] < 0.05)
    aim(cam, tuple(loc), tuple(c))
    side = np.cross(d, [0, 0, 1.0])
    side = side / (np.linalg.norm(side) + 1e-9)
    aim(LIGHTS[0], tuple(c + 0.6 * d + 0.5 * side + np.array([0, 0, 0.6])), tuple(c))
    aim(LIGHTS[1], tuple(c + 0.7 * d - 0.7 * side + np.array([0, 0, 0.1])), tuple(c))
    aim(LIGHTS[2], tuple(c - 0.7 * d + np.array([0, 0, 0.5])), tuple(c))
    ground.location = (0, 0, float(lo[2]) - 0.08)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("[turntable] %s" % path, flush=True)


def only(visible):
    for o in bpy.data.objects:
        if o.type == "MESH" and o is not ground:
            o.hide_render = o not in visible


# ---------------------------------------------------------------- right hand at rest
rest("R")
rest("L")
R = objs["R"]
only([R])
hr = hands["R"]
B = lambda u: np.asarray(u) @ hands_rig.BM     # noqa: E731  Unity -> Blender import frame
wrist, knuck, tip = B(hr.head["wrist_R"]), B(hr.head["middle_01_R"]), B(hr.head["middle_03_R"])
hand_c = (wrist * 0.35 + knuck * 0.45 + tip * 0.2)
shot(os.path.join(OUT, "hands_back.jpg"), [R], (0.25, -0.55, 0.8), focus=hand_c, radius=0.11)
if QUICK:
    sys.exit(0)
shot(os.path.join(OUT, "hands_palm.jpg"), [R], (0.35, -0.45, -0.75), focus=hand_c, radius=0.11)
# detail: the guard, the finger pads and the cuff from the back, close
shot(os.path.join(OUT, "hands_detail.jpg"), [R], (0.45, -0.35, 0.7), focus=knuck * 0.8 + wrist * 0.2, radius=0.05)
tiles = []
scene.render.resolution_percentage = 50
for k, dvec in enumerate(((0, -1, 0.5), (1, 0, 0.4), (0, 1, 0.5), (-1, 0, 0.4), (0.3, -0.3, 1.0), (0.3, -0.3, -1.0))):
    p = os.path.join(OUT, "_tt_%d.jpg" % k)
    shot(p, [R], dvec, focus=hand_c, radius=0.13)
    tiles.append(p)
scene.render.resolution_percentage = 100

# ---------------------------------------------------------------- fist on the Bastion12, pistol on the WaspVK9
pose("Bastion12", "grip_R")
got = weapon("Bastion12")
only([R] + [o for o in got if o.type == "MESH" and not o.hide_render and o.data.materials and o.data.materials[0] is WEAPON_CLAY])
posed_wr = np.array([objs["R"].matrix_world @ objs["R"].data.vertices[i].co for i in range(0, len(objs["R"].data.vertices), 7)])
shot(os.path.join(OUT, "hands_fist.jpg"), [R], (0.55, -0.35, 0.6), focus=np.median(posed_wr, 0), radius=0.13)
for o in got:
    bpy.data.objects.remove(o, do_unlink=True)
pose("WaspVK9", "grip_R")
pose("WaspVK9", "support_L")
got = weapon("WaspVK9")
L = objs["L"]
vis = [R, L] + [o for o in got if o.type == "MESH" and not o.hide_render and o.data.materials and o.data.materials[0] is WEAPON_CLAY]
only(vis)
grip_pt = np.array(B(POSES["weapons"]["WaspVK9"]["poses"]["grip_R"]["bones"]["palm_R"]["position"]))
shot(os.path.join(OUT, "hands_pistol.jpg"), [R, L], (0.75, -0.2, 0.35), focus=grip_pt, radius=0.12)

# ---------------------------------------------------------------- the six tiles into one sheet
imgs = []
for p in tiles:
    im = bpy.data.images.load(p)
    a = np.array(im.pixels[:], dtype=np.float32).reshape(im.size[1], im.size[0], 4)
    imgs.append(a)
    bpy.data.images.remove(im)
    os.remove(p)
th, tw = imgs[0].shape[:2]
sheet = np.zeros((2 * th, 3 * tw, 4), np.float32)
for k, a in enumerate(imgs):
    r_, c_ = divmod(k, 3)
    sheet[(1 - r_) * th:(2 - r_) * th, c_ * tw:(c_ + 1) * tw] = a
out = bpy.data.images.new("sheet", 3 * tw, 2 * th, alpha=False)
out.pixels.foreach_set(sheet.ravel())
small = os.path.join(OUT, "hands_turntable.jpg")
out.filepath_raw = small
out.file_format = "JPEG"
out.save()
print("[turntable] %s" % small, flush=True)

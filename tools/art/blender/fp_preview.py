"""
First-person preview of a built weapon, framed the way the game frames it.

    python -I fp_preview.py <root> <Name> <out.jpg> [--pose hip|aim] [--pos x,y,z] [--rot pitch,yaw,roll]
        [--fov 52] [--size 1080x2340] [--samples 48] [--backdrop room.jpg] [--light interior]
        [--level 0.14] [--tint r,g,b] [--exposure 0] [--lod 0]

<root> holds Assets/Roomfire/Art/Weapons/<Name>/ (the repository, or a build's --out-root). The
script reads what Unity reads, the exported FBX and the four PNG maps, and places them as the
game does: ArRig's view-model camera (portrait, 52 degrees top to bottom) sits at the origin and
ViewModelMotion puts the weapon root at a position and rotation in camera space. So a weapon
that comes out backwards, mirrored or badly placed here is backwards, mirrored or badly placed
on the phone. Poses come from <Name>.rig.json unless --pos / --rot override them: --pose hip
uses hip and hipRot, --pose aim uses aim and aimRot (the small pitch that puts the rear and front
sights on the camera's centre ray, so both sit on the screen centre where the crosshair and the
shots are; zero when the rig file has none).

Axes. Unity is left handed: +x right, +y up, +z forward, and Quaternion.Euler(pitch, yaw, roll)
turns about z, then x, then y. Unity's importer reads an FBX position (x, y, z) as (-x, y, z).
Blender's importer reads the same file as (x, -z, y), so a point Blender shows at (x, y, z) is at
(-x, z, -y) in Unity. The scene below is laid out as Unity's camera space with y and z swapped
(x right, y forward, z up), which makes the imported weapon a half turn about z away from it.
"""
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix

ROOT, NAME, OUT = sys.argv[1], sys.argv[2], sys.argv[3]


def opt(flag, default):
    return sys.argv[sys.argv.index(flag) + 1] if flag in sys.argv else default


def floats(text):
    return [float(v) for v in text.split(",")]


ART = os.path.join(ROOT, "Assets", "Roomfire", "Art", "Weapons", NAME)
POSE = opt("--pose", "hip")
FOV = float(opt("--fov", 52.0))
W, H = (int(v) for v in opt("--size", "1080x2340").split("x"))
SAMPLES = int(opt("--samples", 48))
BACKDROP = opt("--backdrop", None)
LIGHT = opt("--light", "interior")
LEVEL = float(opt("--level", 0.14))          # mean radiance of the room light after scaling
TINT = floats(opt("--tint", "1,1,1"))         # colour of the room's light, e.g. 1,0.86,0.68 for warm lamps
EXPOSURE = float(opt("--exposure", 0.0))
LOD = int(opt("--lod", 0))

rig = json.load(open(os.path.join(ART, NAME + ".rig.json")))
pos = floats(opt("--pos", ",".join(str(v) for v in rig.get(POSE, [0.0, 0.0, 0.4]))))
rot = floats(opt("--rot", ",".join(str(v) for v in rig.get(POSE + "Rot", [0.0, 0.0, 0.0]))))

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = SAMPLES
scene.cycles.use_denoising = True

bpy.ops.import_scene.fbx(filepath=os.path.join(ART, NAME + ".fbx"))
weapon = None
for o in list(bpy.data.objects):
    if o.type == "MESH" and o.name.endswith("_LOD%d" % LOD):
        weapon = o
    else:
        bpy.data.objects.remove(o, do_unlink=True)
assert weapon is not None, "no _LOD%d mesh in the FBX" % LOD

# ----------------------------------------------------------------------------- material from the maps


def image(suffix, color_space):
    img = bpy.data.images.load(os.path.join(ART, NAME + suffix))
    img.colorspace_settings.name = color_space
    return img


mat = bpy.data.materials.new(NAME + "_preview")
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
occ = tex(image("_Occlusion.png", "Non-Color"))
# URP Lit applies occlusion to ambient light only; half strength on the base colour stands in for it.
ao = nt.nodes.new("ShaderNodeMixRGB")
ao.blend_type = "MULTIPLY"
ao.inputs["Fac"].default_value = 0.5
nt.links.new(base.outputs["Color"], ao.inputs["Color1"])
nt.links.new(occ.outputs["Color"], ao.inputs["Color2"])
nt.links.new(ao.outputs["Color"], bsdf.inputs["Base Color"])
nt.links.new(ms.outputs["Color"], bsdf.inputs["Metallic"])
inv = nt.nodes.new("ShaderNodeInvert")                       # roughness = 1 - smoothness (alpha)
nt.links.new(ms.outputs["Alpha"], inv.inputs["Color"])
nt.links.new(inv.outputs["Color"], bsdf.inputs["Roughness"])
nmap = nt.nodes.new("ShaderNodeNormalMap")
nt.links.new(nrm.outputs["Color"], nmap.inputs["Color"])
nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
weapon.data.materials.clear()
weapon.data.materials.append(mat)

# ----------------------------------------------------------------------------- pose, as Unity applies it


def unity_euler(pitch, yaw, roll):
    """Quaternion.Euler(pitch, yaw, roll) as a matrix on Unity coordinates: about z, then x, then y."""
    x, y, z = (math.radians(v) for v in (pitch, yaw, roll))
    rx = np.array([[1, 0, 0], [0, math.cos(x), -math.sin(x)], [0, math.sin(x), math.cos(x)]])
    ry = np.array([[math.cos(y), 0, math.sin(y)], [0, 1, 0], [-math.sin(y), 0, math.cos(y)]])
    rz = np.array([[math.cos(z), -math.sin(z), 0], [math.sin(z), math.cos(z), 0], [0, 0, 1]])
    return ry @ rx @ rz


SWAP = np.array([[1.0, 0, 0], [0, 0, 1], [0, 1, 0]])          # Unity (x, y, z) <-> scene (x, z, y)
r = SWAP @ unity_euler(*rot) @ SWAP
p = SWAP @ np.array(pos)
pose = Matrix.Translation(p.tolist()) @ Matrix([list(row) for row in r]).to_4x4()
weapon.matrix_world = pose @ Matrix.Rotation(math.pi, 4, "Z") @ weapon.matrix_world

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

# ----------------------------------------------------------------------------- light, backdrop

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
scene.render.film_transparent = True
scene.view_settings.view_transform = "Standard"                # no tone mapping, as URP renders the view model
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
if BACKDROP:
    photo = bpy.data.images.load(BACKDROP)
    pw, ph = photo.size
    k = max(W / pw, H / ph)                                    # cover the frame, crop the overflow
    photo.scale(max(W, int(round(pw * k))), max(H, int(round(ph * k))))
    pw, ph = photo.size
    bgp = np.empty(pw * ph * 4, dtype=np.float32)
    photo.pixels.foreach_get(bgp)
    bgp = bgp.reshape(ph, pw, 4)
    y0, x0 = (ph - H) // 2, (pw - W) // 2
    back = bgp[y0:y0 + H, x0:x0 + W, :3]
else:
    back = np.full((H, W, 3), 0.115, dtype=np.float32)
a = fg[:, :, 3:4]
out = np.concatenate([fg[:, :, :3] * a + back * (1.0 - a), np.ones((H, W, 1), dtype=np.float32)], axis=2)
res = bpy.data.images.new("out", W, H, alpha=False)
res.pixels.foreach_set(out.ravel())
res.file_format = "JPEG" if OUT.lower().endswith((".jpg", ".jpeg")) else "PNG"
res.filepath_raw = OUT
res.save(quality=90)
os.remove(tmp)
print("[fp_preview] %s %s pos %s rot %s -> %s" % (NAME, POSE, pos, rot, OUT))

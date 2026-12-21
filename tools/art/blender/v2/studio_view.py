"""
Studio beauty render of a weapon on a reference pack's canvas: orthographic from the weapon's right,
the same millimetres per pixel and frame as the pack's rectified photo or side silhouette, so the board
can put it next to the photo pixel for pixel (v2/review_board.py). Run with Blender's Python (bpy):

    <blender python> -I studio_view.py <root> <Name> <out.png> --canvas u0,du,W,v0,dv,H
        --frame fz,oz,fy,oy [--samples 64] [--hdri file.hdr|exr] [--smoothness-max 1]

<root> holds Assets/Roomfire/Art/Weapons/<Name>/ (the board passes its ASTC-decoded copy, so the render
shows the maps as the phone decodes them). Canvas: column c is forward = u0 + du (c + 0.5) mm, row r is
up = v0 + dv (r + 0.5) mm, in the pack's frame; --frame maps it to Unity model space: forward = fz
Unity z (mm) + oz, up = fy Unity y (mm) + oy (quality_gate_v2.json's "frame"). Light: a studio HDRI
(--hdri, else Blender's bundled studio.exr) at low strength with a large soft key, a rim, a fill and a
top light: the asset's best case, for judging shape and material against the photo. The game's
smoothness cap is gone (DECISIONS 118: geometric specular AA instead, which acts on the normal's change
within a pixel, and Cycles' pixel filter integrates that itself), so --smoothness-max defaults to 1. An
18 % grey card (diffuse, facing the camera, in the canvas's bottom-right corner, outside the weapon) sets the exposure: the board scales the linear render so the card reads 0.18,
which puts a diffuse surface at its albedo under the key, so a near-black finish reads near-black.
Outputs: <out.png> (RGBA, Standard view, unscaled, for a quick look), <out>.npy (H x W x 4 float16,
scene-linear, premultiplied alpha, rows top to bottom) and <out>.json (canvas, card box in pixels).
"""
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix, Vector

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
ROOT, NAME, OUT = os.path.abspath(args[0]), args[1], os.path.abspath(args[2])


def opt(flag, default):
    return args[args.index(flag) + 1] if flag in args else default


u0, du, W, v0, dv, H = (float(v) for v in opt("--canvas", "").split(","))
W, H = int(W), int(H)
fz, oz, fy, oy = (float(v) for v in opt("--frame", "1,0,1,-35").split(","))
SAMPLES = int(opt("--samples", 64))
HDRI = opt("--hdri", None)
SMAX = float(opt("--smoothness-max", 1.0))
ART = os.path.join(ROOT, "Assets", "Roomfire", "Art", "Weapons", NAME)

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = SAMPLES
scene.cycles.use_denoising = True
scene.render.resolution_x, scene.render.resolution_y = W, H
scene.render.resolution_percentage = 100
scene.render.film_transparent = True
scene.render.image_settings.file_format = "PNG"
scene.render.image_settings.color_mode = "RGBA"

bpy.ops.import_scene.fbx(filepath=os.path.join(ART, NAME + ".fbx"))
lod0 = next(o for o in bpy.data.objects if o.type == "MESH" and o.name.endswith("_LOD0"))
parts = [lod0] + [o for o in lod0.children_recursive if o.type == "MESH"]
for o in list(bpy.data.objects):
    if o not in parts:
        bpy.data.objects.remove(o, do_unlink=True)
bpy.ops.object.select_all(action="DESELECT")
for o in parts:
    o.select_set(True)
bpy.context.view_layer.objects.active = lod0
if len(parts) > 1:
    bpy.ops.object.join()
weapon = bpy.context.view_layer.objects.active


def img(suffix, cs):
    i = bpy.data.images.load(os.path.join(ART, NAME + suffix))
    i.colorspace_settings.name = cs
    return i


mat = bpy.data.materials.new("studio")
mat.use_nodes = True
nt = mat.node_tree
nodes, links = nt.nodes, nt.links
bsdf = nodes["Principled BSDF"]
t_base = nodes.new("ShaderNodeTexImage")
t_base.image = img("_BaseColor.png", "sRGB")
t_ms = nodes.new("ShaderNodeTexImage")
t_ms.image = img("_MetallicSmoothness.png", "Non-Color")
t_ms.image.alpha_mode = "CHANNEL_PACKED"
t_n = nodes.new("ShaderNodeTexImage")
t_n.image = img("_Normal.png", "Non-Color")
sep = nodes.new("ShaderNodeSeparateColor")
links.new(t_ms.outputs["Color"], sep.inputs["Color"])
cap = nodes.new("ShaderNodeMath")
cap.operation = "MINIMUM"
cap.inputs[1].default_value = SMAX
links.new(t_ms.outputs["Alpha"], cap.inputs[0])
rough = nodes.new("ShaderNodeMath")
rough.operation = "SUBTRACT"
rough.inputs[0].default_value = 1.0
links.new(cap.outputs[0], rough.inputs[1])
nmap = nodes.new("ShaderNodeNormalMap")
links.new(t_n.outputs["Color"], nmap.inputs["Color"])
links.new(t_base.outputs["Color"], bsdf.inputs["Base Color"])
links.new(sep.outputs["Red"], bsdf.inputs["Metallic"])
links.new(rough.outputs[0], bsdf.inputs["Roughness"])
links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
weapon.data.materials.clear()
weapon.data.materials.append(mat)

# Blender import space: Unity (x, y, z) -> Blender (-x, -z, y). The canvas centre in Unity, then Blender.
fwd_c = u0 + du * W / 2.0
up_c = v0 + dv * H / 2.0
uz = (fwd_c - oz) / fz / 1000.0
uy = (up_c - oy) / fy / 1000.0
centre = Vector((0.0, -uz, uy))
cam_data = bpy.data.cameras.new("cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = max(W * abs(du), H * abs(dv)) / 1000.0
cam_data.clip_start, cam_data.clip_end = 0.01, 10.0
cam = bpy.data.objects.new("cam", cam_data)
scene.collection.objects.link(cam)
# Looking from the weapon's right (Unity +x = Blender -x) towards +x; image right = forward (Blender -y),
# image up = Blender +z.
rot = Matrix(((0.0, 0.0, -1.0), (-1.0, 0.0, 0.0), (0.0, 1.0, 0.0)))
cam.matrix_world = Matrix.Translation(centre + Vector((-2.0, 0.0, 0.0))) @ rot.to_4x4()
scene.camera = cam

F, U, R = Vector((0, -1, 0)), Vector((0, 0, 1)), Vector((-1, 0, 0))
C = centre
w = bpy.data.worlds.new("W")
scene.world = w
w.use_nodes = True
wn, wl = w.node_tree.nodes, w.node_tree.links
wn.clear()
env = wn.new("ShaderNodeTexEnvironment")
env.image = bpy.data.images.load(HDRI or os.path.join(bpy.utils.system_resource("DATAFILES", path="studiolights/world"), "studio.exr"))
bg = wn.new("ShaderNodeBackground")
bg.inputs["Strength"].default_value = 0.35
o = wn.new("ShaderNodeOutputWorld")
wl.new(env.outputs["Color"], bg.inputs["Color"])
wl.new(bg.outputs["Background"], o.inputs["Surface"])


def area(name, loc, energy, size, colour=(1, 1, 1)):
    d = bpy.data.lights.new(name, "AREA")
    d.energy, d.size, d.color = energy, size, colour
    ob = bpy.data.objects.new(name, d)
    scene.collection.objects.link(ob)
    ob.location = loc
    ob.rotation_euler = (C - Vector(loc)).to_track_quat("-Z", "Y").to_euler()


area("key", C + U * 0.9 + R * 0.7 + F * 0.3, 45, 1.2)
area("rim", C + U * 0.6 - R * 0.6 - F * 0.5, 30, 0.8, (0.92, 0.96, 1.0))
area("fill", C - U * 0.3 + R * 1.0 - F * 0.4, 10, 1.5)
area("top", C + U * 1.2, 14, 2.0)
# the 18 % grey card: a square of CARD_MM in the bottom-right corner of the canvas, MARGIN_PX in
CARD_MM = min(30.0, 0.12 * W * abs(du))
cpx = CARD_MM / abs(du)
MARGIN_PX = 0.03 * W
cu = u0 + du * (W - MARGIN_PX - cpx / 2.0)
cv = v0 + dv * (H - MARGIN_PX - cpx / 2.0)
bpy.ops.mesh.primitive_plane_add(size=CARD_MM / 1000.0, location=(0.0, -((cu - oz) / fz) / 1000.0, ((cv - oy) / fy) / 1000.0),
                                 rotation=(0.0, -math.pi / 2.0, 0.0))
card = bpy.context.active_object
cm = bpy.data.materials.new("card18")
cm.use_nodes = True
cb = cm.node_tree.nodes["Principled BSDF"]
cb.inputs["Base Color"].default_value = (0.18, 0.18, 0.18, 1.0)
cb.inputs["Roughness"].default_value = 1.0
cb.inputs["Metallic"].default_value = 0.0
cb.inputs["IOR"].default_value = 1.0          # no specular: a diffuse 18 % card
card.data.materials.append(cm)
x0 = int(round(W - MARGIN_PX - cpx))
y0 = int(round(H - MARGIN_PX - cpx))
box = [x0, y0, int(round(W - MARGIN_PX)), int(round(H - MARGIN_PX))]

scene.view_settings.view_transform = "Standard"
scene.view_settings.look = "None"
scene.render.filepath = OUT
bpy.ops.render.render(write_still=True)
# the scene-linear pixels, for the board's exposure (the PNG went through the view transform)
exr = OUT[:-4] + ".exr"
scene.render.image_settings.file_format = "OPEN_EXR"
scene.render.image_settings.color_depth = "32"
bpy.data.images["Render Result"].save_render(exr, scene=scene)
im = bpy.data.images.load(exr)
px = np.empty(W * H * 4, dtype=np.float32)
im.pixels.foreach_get(px)
np.save(OUT[:-4] + ".npy", px.reshape(H, W, 4)[::-1].astype(np.float16))
os.remove(exr)
lin = px.reshape(H, W, 4)[::-1]
card_lin = float(np.median(lin[box[1] + 2:box[3] - 2, box[0] + 2:box[2] - 2, 1]))
with open(OUT[:-4] + ".json", "w") as f:
    json.dump({"name": NAME, "canvas": [u0, du, W, v0, dv, H], "frame": [fz, oz, fy, oy], "card_px": box,
               "card_albedo": 0.18, "card_linear_g": round(card_lin, 4), "samples": SAMPLES}, f, indent=1)
print("[studio_view] %s -> %s (%d x %d, %.3f mm/px), card %.4f" % (NAME, OUT, W, H, abs(du), card_lin))

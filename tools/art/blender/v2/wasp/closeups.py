"""
WaspVK9 v2 close-ups: perspective studio renders of every area the first-person view shows (sights,
slide rear with hammer and safety, serrations, grip checkering, open top and barrel, muzzle, trigger
and controls, magazine), in the rest state and in the moving parts' other states (slide locked back,
safety down, magazine out), with the shipped maps. For looking, next to review_board.py's board.

    <blender python> -I tools/art/blender/v2/wasp/closeups.py <root> <out dir> [--views a,b] [--samples 48]
        [--size 1200x800]

<root> holds Assets/Roomfire/Art/Weapons/WaspVK9/ (WaspVK9.fbx, WaspVK9.rig.json and the three maps).
The moving parts are posed from rig.json (pivot, axis, travel; Unity's left-handed rule) before the
render, so the states are the ones integration will drive. Light: Blender's bundled studio HDRI at low
strength, a soft key from the camera's upper side, a rim and a fill (studio_view.py's rig, aimed per
view); Standard view transform with one exposure for every view, so finishes compare across views.
Outputs <out dir>/<view>.png and closeups.json (view -> state, label); make.py lays them out as
closeups.jpg.
"""
import json
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
ROOT, OUT = os.path.abspath(args[0]), os.path.abspath(args[1])


def opt(flag, default):
    return args[args.index(flag) + 1] if flag in args else default


NAME = "WaspVK9"
SAMPLES = int(opt("--samples", 48))
W, H = (int(v) for v in opt("--size", "1200x800").split("x"))
ART = os.path.join(ROOT, "Assets", "Roomfire", "Art", "Weapons", NAME)

# name: (state, camera Unity mm, target Unity mm, lens mm, label). Unity model space: x right, y up,
# z forward, origin on the trigger blade.
VIEWS = {
    "sights": ("rest", (0.0, 50.5, -330.0), (0.0, 47.0, 104.0), 135, "sight picture from the eye (3 dots)"),
    "slide_rear": ("rest", (55.0, 85.0, -150.0), (4.0, 33.0, -62.0), 70, "slide rear: hammer, safety, rear sight, serrations"),
    "serrations_left": ("rest", (-95.0, 45.0, -95.0), (-10.0, 33.0, -52.0), 70, "left: serrations, safety, slide markings"),
    "grip_right": ("rest", (110.0, -30.0, -20.0), (8.0, -42.0, -62.0), 55, "right grip panel checkering"),
    "grip_left": ("rest", (-110.0, -30.0, -20.0), (-8.0, -42.0, -62.0), 55, "left grip panel, magazine release"),
    "open_top": ("rest", (45.0, 125.0, 15.0), (0.0, 40.0, 25.0), 60, "open top: barrel, chamber, extractor"),
    "muzzle": ("rest", (45.0, 65.0, 230.0), (0.0, 30.0, 112.0), 70, "muzzle, front sight, dust cover"),
    "trigger": ("rest", (85.0, -5.0, 40.0), (2.0, -2.0, -2.0), 60, "trigger, guard, slide stop, takedown"),
    "locked_back": ("locked", (90.0, 95.0, -20.0), (0.0, 30.0, 0.0), 50, "empty: slide locked back, magazine out"),
    "safe": ("safe", (60.0, 80.0, -140.0), (4.0, 33.0, -62.0), 70, "safety down, hammer decocked"),
    "decocking": ("decocking", (60.0, 80.0, -140.0), (4.0, 33.0, -62.0), 70, "mid decock: hammer and safety half way"),
}
STATES = {
    "rest": {},
    "locked": {"slide": 1.0, "barrel": 1.0, "slide_stop": 1.0, "magazine": 1.0},
    "safe": {"safety": 1.0, "hammer": 1.0, "trigger": -6.5 / 12.0},
    "decocking": {"safety": 0.5, "hammer": 0.5, "trigger": -3.25 / 12.0},
}
pick = opt("--views", None)
names = pick.split(",") if pick else list(VIEWS)


def ub(p, scale=0.001):
    """Unity model (mm) -> Blender import space (m): (x, y, z) -> (-x, -z, y)."""
    return Vector((-p[0], -p[2], p[1])) * scale


def setup(state):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=os.path.join(ART, NAME + ".fbx"))
    lod0 = next(o for o in bpy.data.objects if o.name.endswith("_LOD0"))
    keep = {lod0} | set(lod0.children_recursive)
    for o in list(bpy.data.objects):
        if o not in keep:
            bpy.data.objects.remove(o, do_unlink=True)
    rig = json.load(open(os.path.join(ART, NAME + ".rig.json")))
    bpy.context.view_layer.update()
    for part in rig.get("parts", []):
        k = STATES[state].get(part["name"])
        if not k or "move" not in part:
            continue
        o = bpy.data.objects.get(part["node"])
        if o is None:
            continue
        a = Vector(part["axis"])
        b = Vector((-a.x, -a.z, a.y))
        if part["move"] == "slide":
            m = Matrix.Translation(b * part["travel"] * k)
        else:
            piv = ub(part["pivot"], 1.0)
            m = Matrix.Translation(piv) @ Matrix.Rotation(-math.radians(part["travel"] * k), 4, b) @ Matrix.Translation(-piv)
        o.matrix_world = m @ o.matrix_world
        bpy.context.view_layer.update()
    mat = material()
    for o in keep:
        if o.type == "MESH":
            o.data.materials.clear()
            o.data.materials.append(mat)


def img(suffix, cs):
    i = bpy.data.images.load(os.path.join(ART, NAME + suffix))
    i.colorspace_settings.name = cs
    return i


def material():
    mat = bpy.data.materials.new("closeup")
    mat.use_nodes = True
    nodes, links = mat.node_tree.nodes, mat.node_tree.links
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
    rough = nodes.new("ShaderNodeMath")
    rough.operation = "SUBTRACT"
    rough.inputs[0].default_value = 1.0
    links.new(t_ms.outputs["Alpha"], rough.inputs[1])
    nmap = nodes.new("ShaderNodeNormalMap")
    links.new(t_n.outputs["Color"], nmap.inputs["Color"])
    links.new(t_base.outputs["Color"], bsdf.inputs["Base Color"])
    links.new(sep.outputs["Red"], bsdf.inputs["Metallic"])
    links.new(rough.outputs[0], bsdf.inputs["Roughness"])
    links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


def lights_and_camera(cam_u, tgt_u, lens):
    scene = bpy.context.scene
    E, C = ub(cam_u), ub(tgt_u)
    F = (C - E).normalized()
    Up = Vector((0, 0, 1))
    R = F.cross(Up)
    if R.length < 1e-6:
        R = Vector((1, 0, 0))
    R.normalize()
    U = R.cross(F).normalized()
    cd = bpy.data.cameras.new("cam")
    cd.lens = lens
    cd.sensor_width = 36.0
    cd.clip_start, cd.clip_end = 0.005, 10.0
    cam = bpy.data.objects.new("cam", cd)
    scene.collection.objects.link(cam)
    cam.location = E
    cam.rotation_euler = F.to_track_quat("-Z", "Y").to_euler()
    scene.camera = cam
    w = bpy.data.worlds.new("W")
    scene.world = w
    w.use_nodes = True
    wn, wl = w.node_tree.nodes, w.node_tree.links
    wn.clear()
    env = wn.new("ShaderNodeTexEnvironment")
    env.image = bpy.data.images.load(os.path.join(bpy.utils.system_resource("DATAFILES", path="studiolights/world"), "studio.exr"))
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
    area("key", C + U * 0.8 + R * 0.6 - F * 0.5, 40, 1.0)
    area("rim", C + U * 0.6 - R * 0.7 + F * 0.6, 30, 0.8, (0.92, 0.96, 1.0))
    area("fill", C - U * 0.3 - R * 0.9 - F * 0.5, 9, 1.5)
    area("top", C + Up * 1.2, 12, 2.0)


def render(name):
    state, cam_u, tgt_u, lens, label = VIEWS[name]
    setup(state)
    lights_and_camera(cam_u, tgt_u, lens)
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = SAMPLES
    scene.cycles.use_denoising = True
    scene.render.resolution_x, scene.render.resolution_y = W, H
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = False
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "None"
    scene.view_settings.exposure = 0.0
    scene.render.image_settings.file_format = "PNG"
    scene.render.filepath = os.path.join(OUT, name + ".png")
    bpy.ops.render.render(write_still=True)
    print("[closeups] %s (%s): %s" % (name, state, label), flush=True)


os.makedirs(OUT, exist_ok=True)
for n in names:
    render(n)
with open(os.path.join(OUT, "closeups.json"), "w") as f:
    json.dump({n: {"state": VIEWS[n][0], "label": VIEWS[n][4], "lens_mm": VIEWS[n][3]} for n in names}, f, indent=1)

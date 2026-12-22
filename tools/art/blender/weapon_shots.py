"""
Studio pictures of the shipped weapons, all in one light: the armoury's side view and a three-quarter view.

    <blender python> -I tools/art/blender/weapon_shots.py menu   <repo root> <out dir> [--weapons A,B] [--samples 64]
    <blender python> -I tools/art/blender/weapon_shots.py beauty <repo root> <out dir> [--weapons A,B] [--samples 64]

menu writes weapon_<catalogue id>.png, 1024 x 512 on a transparent ground, muzzle to the right (the files in
Assets/Roomfire/Resources/UI/v2/Menu). beauty writes <Name>.png, 1920 x 860 on a dark ground. Both read
Assets/Roomfire/Art/Weapons/<Name>/ (LOD0 and the three maps) as they ship, every weapon in the same light and
exposure per kind, so finishes compare. A long softbox over the weapon draws its upper edges, a weak one behind the camera
opens its side, a cool strip from below and behind parts a black weapon from a dark page.
"""
import json
import math
import os
import sys

import bpy
from mathutils import Vector

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
KIND, ROOT, OUT = args[0], os.path.abspath(args[1]), os.path.abspath(args[2])


def opt(flag, default):
    return args[args.index(flag) + 1] if flag in args else default


# catalogue ids (WeaponCatalog.cs)
IDS = {"WaspVK9": 1, "HaldenPDW4": 2, "CorvinAR7": 3, "Bastion12": 4, "TallowDMR": 5, "MorrowM60R": 6}
SAMPLES = int(opt("--samples", 64))
NAMES = opt("--weapons", ",".join(IDS)).split(",")
SCALE = float(opt("--scale", 1.0))


def image(path, cs):
    i = bpy.data.images.load(path)
    i.colorspace_settings.name = cs
    return i


def material(art, name):
    mat = bpy.data.materials.new("shot")
    mat.use_nodes = True
    nodes, links = mat.node_tree.nodes, mat.node_tree.links
    bsdf = nodes["Principled BSDF"]
    tex = {}
    for suffix, cs in (("BaseColor", "sRGB"), ("MetallicSmoothness", "Non-Color"), ("Normal", "Non-Color")):
        t = tex[suffix] = nodes.new("ShaderNodeTexImage")
        t.image = image(os.path.join(art, "%s_%s.png" % (name, suffix)), cs)
        t.image.alpha_mode = "CHANNEL_PACKED"
    sep = nodes.new("ShaderNodeSeparateColor")
    links.new(tex["MetallicSmoothness"].outputs["Color"], sep.inputs["Color"])
    rough = nodes.new("ShaderNodeMath")
    rough.operation = "SUBTRACT"
    rough.inputs[0].default_value = 1.0
    links.new(tex["MetallicSmoothness"].outputs["Alpha"], rough.inputs[1])
    nmap = nodes.new("ShaderNodeNormalMap")
    links.new(tex["Normal"].outputs["Color"], nmap.inputs["Color"])
    links.new(tex["BaseColor"].outputs["Color"], bsdf.inputs["Base Color"])
    links.new(sep.outputs["Red"], bsdf.inputs["Metallic"])
    links.new(rough.outputs[0], bsdf.inputs["Roughness"])
    links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


def load(name):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    art = os.path.join(ROOT, "Assets", "Roomfire", "Art", "Weapons", name)
    bpy.ops.import_scene.fbx(filepath=os.path.join(art, name + ".fbx"))
    lod0 = next(o for o in bpy.data.objects if o.name.endswith("_LOD0"))
    keep = {lod0} | set(lod0.children_recursive)
    for o in list(bpy.data.objects):
        if o not in keep:
            bpy.data.objects.remove(o, do_unlink=True)
    bpy.context.view_layer.update()
    mat = material(art, name)
    pts = []
    for o in keep:
        if o.type == "MESH":
            o.data.materials.clear()
            o.data.materials.append(mat)
            pts += [o.matrix_world @ v.co for v in o.data.vertices]
    return pts


def strip(name, at, target, energy, sx, sy, colour, along):
    d = bpy.data.lights.new(name, "AREA")
    d.shape, d.size, d.size_y, d.energy, d.color = "RECTANGLE", sx, sy, energy, colour
    o = bpy.data.objects.new(name, d)
    bpy.context.scene.collection.objects.link(o)
    f = (target - at).normalized()                     # the lamp shines along its own -z, its long side along x
    x = (along - f * along.dot(f)).normalized()
    y = (-f).cross(x)
    m = o.matrix_world.copy()
    for i, a in enumerate((x, y, -f)):
        m.col[i][:3] = a
    m.translation = at
    o.matrix_world = m
    o.visible_camera = False
    return o


def shot(name):
    pts = load(name)
    lo = Vector([min(p[i] for p in pts) for i in range(3)])
    hi = Vector([max(p[i] for p in pts) for i in range(3)])
    mid, length = (lo + hi) / 2, hi.y - lo.y
    scene = bpy.context.scene
    # Blender import space: the weapon's right side is -x, its muzzle -y, up +z
    side, muzzle, up = Vector((-1, 0, 0)), Vector((0, -1, 0)), Vector((0, 0, 1))
    cd = bpy.data.cameras.new("cam")
    cam = bpy.data.objects.new("cam", cd)
    scene.collection.objects.link(cam)
    scene.camera = cam
    if KIND == "menu":
        w, h = 1024, 512
        view = (side * 5.0 + up * 0.35 - muzzle * 0.35).normalized()
        cd.type = "ORTHO"
        cam.location = mid + view * 3.0
    else:
        w, h = 1920, 860
        view = (side * 1.0 + up * 0.42 + muzzle * 0.62).normalized()
        cd.lens = 85.0
        cam.location = mid + view * (2.55 * length)
    f = -view
    r = f.cross(up).normalized()
    u = r.cross(f)
    cam.rotation_euler = f.to_track_quat("-Z", "Y").to_euler()
    bpy.context.view_layer.update()
    if KIND == "menu":
        xs, ys = [(p - mid).dot(r) for p in pts], [(p - mid).dot(u) for p in pts]
        wide = max(max(xs) - min(xs), (max(ys) - min(ys)) * w / h) * 1.03
        cd.ortho_scale = wide
        cam.location += r * (max(xs) + min(xs)) / 2 + u * (max(ys) + min(ys)) / 2
    else:                                              # move and pull back until the weapon fills the frame
        for _ in range(6):
            bpy.context.view_layer.update()
            inv = cam.matrix_world.inverted()
            k = 2 * cd.lens / cd.sensor_width
            q = [inv @ p for p in pts]
            px, py = [-p.x / p.z * k for p in q], [-p.y / p.z * k * w / h for p in q]
            size = max((max(px) - min(px)) / 2, (max(py) - min(py)) / 2) / 0.90
            d = (cam.location - mid).length
            cam.location += r * (max(px) + min(px)) / 2 * d / k + u * (max(py) + min(py)) / 2 * d / k * h / w
            cam.location += f * d * (1 - size)
    s = length / 0.9                                   # the light rig grows with the weapon, its light stays even
    e = s * s
    strip("top", mid + up * 0.70 * s + side * 0.30 * s, mid, 17 * e, 1.8 * s, 0.14 * s, (1.0, 0.96, 0.91), muzzle)
    strip("front", mid + side * 1.4 * s + up * 1.25 * s + muzzle * 0.7 * s, mid, 9 * e, 1.0 * s, 0.6 * s, (1.0, 0.98, 0.96), muzzle)
    strip("back", mid - side * 0.70 * s + up * 0.42 * s, mid, 20 * e, 1.8 * s, 0.12 * s, (0.78, 0.89, 1.0), muzzle)
    strip("low", mid + side * 0.55 * s - up * 0.80 * s, mid, 3.2 * e, 1.7 * s, 0.12 * s, (0.74, 0.86, 1.0), muzzle)
    world = bpy.data.worlds.new("W")
    scene.world = world
    world.use_nodes = True
    wn, wl = world.node_tree.nodes, world.node_tree.links
    ground = wn["Background"].inputs["Color"]
    ground.default_value = (0.016, 0.017, 0.019, 1)
    if KIND != "menu":                                 # a pool of light behind the weapon, darker to the corners
        tc, off, grad, ramp = (wn.new("ShaderNode" + t) for t in ("TexCoord", "Mapping", "TexGradient", "ValToRGB"))
        grad.gradient_type = "SPHERICAL"
        off.inputs["Location"].default_value = (-0.72, -0.78, 0)
        off.inputs["Scale"].default_value = (1.45, 1.45, 1)
        ramp.color_ramp.elements[0].color = (0.006, 0.0065, 0.0075, 1)
        ramp.color_ramp.elements[1].color = (0.060, 0.063, 0.069, 1)
        wl.new(tc.outputs["Window"], off.inputs["Vector"])
        wl.new(off.outputs["Vector"], grad.inputs["Vector"])
        wl.new(grad.outputs["Color"], ramp.inputs["Fac"])
        wl.new(ramp.outputs["Color"], ground)
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = SAMPLES
    scene.cycles.use_denoising = True
    scene.render.resolution_x, scene.render.resolution_y = int(w * SCALE), int(h * SCALE)
    scene.render.film_transparent = KIND == "menu"
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.look = "AgX - High Contrast"
    scene.view_settings.exposure = 0.9 if KIND == "menu" else 0.15          # small on a phone, on a dark page
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA" if KIND == "menu" else "RGB"
    fn = "weapon_%d.png" % IDS[name] if KIND == "menu" else name + ".png"
    scene.render.filepath = os.path.join(OUT, fn)
    bpy.ops.render.render(write_still=True)
    print("[shots] %s %s -> %s" % (KIND, name, fn), flush=True)


os.makedirs(OUT, exist_ok=True)
for weapon in NAMES:
    shot(weapon)

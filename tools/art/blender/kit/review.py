"""
Review renders for kit parts and high-poly bodies: a matcap pass (form only: is it machined or
blobby?) and a PBR studio pass (the finish table's albedo and roughness under a soft studio light).
Cycles on the CPU, so it runs in the headless Blender module (Workbench and EEVEE need a GPU
context). Boards (side by side with the reference photos) are composed outside Blender with PIL.

    from kit import review
    review.scene(1600, 1000, samples=48)
    review.matcap(objs)                       # or review.studio(objs, finish="anod_hardcoat")
    review.camera(target, direction, width_mm=60)
    review.render(path)

Scene units are millimetres (the kit's frame); the camera is orthographic by default (width_mm is
the frame width) so shots can sit next to rectified reference photos at a known scale.
"""
import json
import os

import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", "..", ".."))
DATA = bpy.utils.system_resource("DATAFILES", path="studiolights")
FINISHES = os.path.join(REPO, "tools", "art", "texture", "finishes.json")
MATCAP = "basic_grey.exr"   # any image in Blender's datafiles/studiolights/matcap
SMOOTHNESS_CAP = None    # set to 0.7 to mimic the current RoomfireWeapon cap (roughness >= 0.3)

_LIGHTS = []


def scene(width=1600, height=1000, samples=48, transparent=False):
    s = bpy.context.scene
    s.render.engine = "CYCLES"
    s.cycles.device = "CPU"
    s.cycles.samples = samples
    s.cycles.use_denoising = True
    s.render.resolution_x, s.render.resolution_y = width, height
    s.render.resolution_percentage = 100
    s.render.image_settings.file_format = "PNG"
    s.render.film_transparent = transparent
    s.unit_settings.system = "METRIC"
    s.unit_settings.scale_length = 0.001
    return s


def _world(exr, strength, rot_z=0.0):
    s = bpy.context.scene
    w = bpy.data.worlds.get("review") or bpy.data.worlds.new("review")
    s.world = w
    w.use_nodes = True
    n, l = w.node_tree.nodes, w.node_tree.links
    n.clear()
    tc = n.new("ShaderNodeTexCoord")
    mp = n.new("ShaderNodeMapping")
    mp.inputs["Rotation"].default_value = (0, 0, rot_z)
    env = n.new("ShaderNodeTexEnvironment")
    env.image = bpy.data.images.load(os.path.join(DATA, "world", exr), check_existing=True)
    bg = n.new("ShaderNodeBackground")
    bg.inputs["Strength"].default_value = strength
    o = n.new("ShaderNodeOutputWorld")
    l.new(tc.outputs["Generated"], mp.inputs["Vector"])
    l.new(mp.outputs["Vector"], env.inputs["Vector"])
    l.new(env.outputs["Color"], bg.inputs["Color"])
    l.new(bg.outputs["Background"], o.inputs["Surface"])


def _assign(objs, mat):
    for o in objs:
        o.data.materials.clear()
        o.data.materials.append(mat)


def matcap_material(image=None):
    """Emission of a matcap image looked up by the camera-space shading normal: the Workbench matcap,
    rebuilt for Cycles."""
    image = image or MATCAP
    m = bpy.data.materials.get("matcap_" + image)
    if m:
        return m
    m = bpy.data.materials.new("matcap_" + image)
    m.use_nodes = True
    n, l = m.node_tree.nodes, m.node_tree.links
    n.clear()
    geo = n.new("ShaderNodeNewGeometry")
    vt = n.new("ShaderNodeVectorTransform")
    vt.vector_type, vt.convert_from, vt.convert_to = "NORMAL", "WORLD", "CAMERA"
    mp = n.new("ShaderNodeMapping")
    mp.vector_type = "POINT"
    mp.inputs["Location"].default_value = (0.5, 0.5, 0.0)
    mp.inputs["Scale"].default_value = (0.5, 0.5, 1.0)
    tex = n.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(os.path.join(DATA, "matcap", image), check_existing=True)
    tex.extension = "EXTEND"
    em = n.new("ShaderNodeEmission")
    out = n.new("ShaderNodeOutputMaterial")
    l.new(geo.outputs["Normal"], vt.inputs["Vector"])
    # Camera space looks down -z: x right, y up, which is the matcap's own uv after the 0.5 remap.
    l.new(vt.outputs["Vector"], mp.inputs["Vector"])
    l.new(mp.outputs["Vector"], tex.inputs["Vector"])
    l.new(tex.outputs["Color"], em.inputs["Color"])
    l.new(em.outputs["Emission"], out.inputs["Surface"])
    return m


def matcap(objs, image=None):
    s = bpy.context.scene
    s.view_settings.view_transform = "Standard"
    s.view_settings.look = "None"
    s.view_settings.exposure = 0.0
    _clear_lights()
    _world("studio.exr", 0.0)
    _assign(objs, matcap_material(image))
    s.cycles.samples = min(s.cycles.samples, 16)


def finish(name):
    """(base colour linear RGB, roughness, metallic) of a finish in tools/art/texture/finishes.json."""
    f = json.load(open(FINISHES))["finishes"][name]
    if f.get("metallic", 0):
        rgb = f.get("f0_linear", {}).get("target_rgb") or f.get("albedo_linear", {}).get("target_rgb")
    else:
        rgb = f["albedo_linear"]["target_rgb"]
    return tuple(rgb), float(f["roughness"]["target"]), float(f.get("metallic", 0))


def pbr_material(finish_name, roughness=None):
    rgb, rough, metal = finish(finish_name)
    if roughness is not None:
        rough = roughness
    if SMOOTHNESS_CAP is not None:
        rough = max(rough, 1.0 - SMOOTHNESS_CAP)
    m = bpy.data.materials.new("pbr_%s" % finish_name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*rgb, 1.0)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    b.inputs["Specular IOR Level"].default_value = 0.5      # F0 0.04
    return m


def studio(objs, finish_name="anod_hardcoat", materials=None, exposure=0.0, key=1.0):
    """Soft studio: Blender's studio.exr low, a large key above-front-right, a cool rim, a fill, a top
    light; AgX so highlights roll off. materials: {object name: finish name} overrides."""
    s = bpy.context.scene
    s.view_settings.view_transform = "AgX"
    try:
        s.view_settings.look = "AgX - Medium High Contrast"
    except TypeError:
        pass
    s.view_settings.exposure = exposure
    _world("studio.exr", 0.2)
    cache = {}
    for o in objs:
        fn = (materials or {}).get(o.name, finish_name)
        if fn not in cache:
            cache[fn] = pbr_material(fn)
        _assign([o], cache[fn])
    lo, hi = _bounds(objs)
    c = (lo + hi) / 2
    size = max((hi - lo).length, 1.0)
    _clear_lights()
    # Energies scale with distance squared (the scene is in millimetres), so the irradiance is the same
    # whatever the part size: black anodise (albedo 0.045) reads near black with grey highlights.
    e = key * size * size
    _area("key", c + Vector((0.45, -0.9, 0.9)) * size * 1.6, c, 15.0 * e, size * 1.2)
    _area("rim", c + Vector((-0.8, 0.6, 0.5)) * size * 1.6, c, 11.0 * e, size * 0.7, (0.92, 0.96, 1.0))
    _area("fill", c + Vector((0.9, -0.3, -0.3)) * size * 1.6, c, 3.0 * e, size * 1.5)
    _area("top", c + Vector((0.0, 0.0, 1.0)) * size * 1.8, c, 5.0 * e, size * 2.0)


def _bounds(objs):
    lo = Vector((1e9, 1e9, 1e9))
    hi = -lo
    for o in objs:
        for corner in o.bound_box:
            p = o.matrix_world @ Vector(corner)
            lo = Vector(map(min, lo, p))
            hi = Vector(map(max, hi, p))
    return lo, hi


def _clear_lights():
    for o in _LIGHTS:
        if o.name in bpy.data.objects:
            bpy.data.objects.remove(o, do_unlink=True)
    _LIGHTS.clear()


def _area(name, loc, target, energy, size, colour=(1, 1, 1)):
    d = bpy.data.lights.new(name, "AREA")
    d.energy, d.size, d.color = energy, size, colour
    o = bpy.data.objects.new(name, d)
    bpy.context.scene.collection.objects.link(o)
    o.location = loc
    o.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
    _LIGHTS.append(o)


def camera(target, direction, width_mm=60.0, ortho=True, lens=85.0, distance=None, up=(0.0, 0.0, 1.0)):
    """Point the camera at target from direction (a vector from the target towards the camera)."""
    s = bpy.context.scene
    cam = s.camera
    if cam is None:
        cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
        s.collection.objects.link(cam)
        s.camera = cam
    d = Vector(direction).normalized()
    t = Vector(target)
    cd = cam.data
    cd.clip_start, cd.clip_end = 0.1, 1e5
    if ortho:
        cd.type = "ORTHO"
        cd.ortho_scale = width_mm
        cam.location = t + d * (distance or 2000.0)
    else:
        cd.type = "PERSP"
        cd.lens = lens
        cd.sensor_width = 36.0
        dist = distance or width_mm * lens / 36.0
        cam.location = t + d * dist
    upv = Vector(up)
    if abs(d.dot(upv.normalized())) > 0.999:
        upv = Vector((0.0, 1.0, 0.0))
    right = (-d).cross(upv).normalized()
    cam_up = right.cross(-d).normalized()
    cam.matrix_world = Matrix((right, cam_up, d)).transposed().to_4x4()
    cam.location = t + d * ((distance or 2000.0) if ortho else (distance or width_mm * lens / 36.0))
    return cam


def render(path):
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    s = bpy.context.scene
    s.render.filepath = path
    bpy.ops.render.render(write_still=True)
    return path

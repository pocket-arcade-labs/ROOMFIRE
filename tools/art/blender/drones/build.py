"""
The three drones of "Defend the Room": Skitter, Warden, Breacher (spec section 4), built from code; and
Plates, the broken armour of a player who goes down (DECISIONS 132); and Sentry and Objectives, what stands
in the room in a match (gear.py, DECISIONS 142).

    <blender python> -I tools/art/blender/drones/build.py <Skitter|Warden|Breacher|Plates|Sentry|Objectives|all> --work DIR
        [--stages draft,bake,export,look] [--views front,back,side,ahead] [--size N] [--samples N] [--ship]

(always) designs.py's parts: a low mesh per moving part (bevelled, weighted normals, hidden faces
         removed) and its high (rounder bevels, plus bolts, seams, vents, paint and stencils that lie on
         the surface and exist only for the bake); one UV atlas per drone.
draft    Cycles pictures of the high parts in their finishes, before any bake: <work>/<Name>/draft_*.png.
bake     Cycles: tangent normal, occlusion, colour, metallic and smoothness from the highs onto the
         lows. The finishes are node materials in object space (finishes.py), so wear and dirt run
         across UV seams and parts.
export   <work>/<Name>/<Name>.fbx and the three maps; --ship copies them into
         Assets/Roomfire/Art/Enemies/<Name>/ (Plates: Art/Fx/Plates/, gear.py's: Art/Gear/<Name>/).
look     Cycles pictures of the exported lows with the baked maps: <work>/<Name>/look_*.png.

Frame while building: millimetres, +z up, -y forward (the drone faces -y), origin at the enemy's root
(EnemyDefinition.BodyHeight above the floor; the Warden's own centre). ArtImportRules turns the import
so that forward is Unity's +z and Blender's +x is Unity's -x, the weapons' convention.

Node names are what EnemyRig.cs looks for; designs.py lists them per drone.
"""
import json
import math
import os
import shutil
import sys
import time

import bpy                      # first: it brings bmesh and mathutils with it
import bmesh
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", "..", ".."))
sys.path[:0] = [HERE, os.path.join(REPO, "tools", "art", "blender")]
from kit import core  # noqa: E402
import designs  # noqa: E402
import finishes  # noqa: E402
import gear  # noqa: E402,F401  (adds the turret and the modes' objects to designs.BUILD)


def opt(flag, default):
    return sys.argv[sys.argv.index(flag) + 1] if flag in sys.argv else default


T0 = time.time()


def log(*a):
    print("[drones %5.0fs]" % (time.time() - T0), *a, flush=True)


# ----------------------------------------------------------------------------- shape

def hidden_faces(o, rays=40, reach=60.0):
    """Faces of a rigid part no eye can reach: every ray from just off the face hits the part itself
    within reach (mm). Another part may move away, so only the part's own shells count."""
    me = o.data
    tree = BVHTree.FromPolygons([v.co for v in me.vertices], [tuple(p.vertices) for p in me.polygons])
    rng = np.random.default_rng(3)
    out = []
    for p in me.polygons:
        n = p.normal
        t = n.orthogonal().normalized()
        b = n.cross(t)
        pts = [p.center + n * 0.05]
        for vi in p.vertices:
            pts.append(p.center.lerp(me.vertices[vi].co, 0.92) + n * 0.05)
        seen = False
        for q in pts:
            for _ in range(max(6, rays // len(pts))):
                a, r2 = rng.uniform(0, 2 * math.pi), rng.uniform(0, 0.97)
                r = math.sqrt(r2)
                d = t * (r * math.cos(a)) + b * (r * math.sin(a)) + n * math.sqrt(1 - r2)
                if tree.ray_cast(q, d, reach)[0] is None:
                    seen = True
                    break
            if seen:
                break
        if not seen:
            out.append(p.index)
    return out


def drop_faces(o, idx):
    if not idx:
        return
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bm.faces.ensure_lookup_table()
    bmesh.ops.delete(bm, geom=[bm.faces[i] for i in idx], context="FACES")
    bm.to_mesh(o.data)
    bm.free()


def finish(o, solid, high):
    """Bevel, material slot and weighted normals of one solid. A solid without a bevel of its own still
    gets a hair of one in the high, so its edge catches light in the normal map."""
    width = solid.bevel or (0.55 if high else 0.0)
    if width > 0:
        core.bevel(o, width, segments=3 if high else 1, angle=solid.angle, harden=False)
    o.data.materials.clear()
    o.data.materials.append(finishes.material(solid.finish))
    core.weighted_normals(o, keep_sharp=True, angle=52.0)
    return o


def shape(design):
    lows, highs = {}, {}
    for part in design.parts:
        if part.copy_of:
            continue
        lo, hi = [], []
        for s in part.solids:
            if s.low:
                lo.append(finish(core.duplicate(s.obj, "lo"), s, False))
            hi.append(finish(core.duplicate(s.obj, "hi"), s, True))
        for f in part.floats:
            f.obj.data.materials.clear()
            f.obj.data.materials.append(finishes.material(f.finish))
            core.weighted_normals(f.obj, keep_sharp=True, angle=40.0)
            hi.append(core.duplicate(f.obj, "hi"))
        low = join(lo, part.name)
        gone = [] if part.emissive else hidden_faces(low, reach=design.reach)
        drop_faces(low, gone)
        if part.rests:
            drop_faces(low, [p.index for p in low.data.polygons if p.normal.z < -0.99 and p.center.z < 1.0])
        core.triangulate(low)
        lows[part.name] = low
        highs[part.name] = join(hi, part.name + "_high")
        for s in part.solids + part.floats:
            core.remove([s.obj])
        log("%-9s %5d triangles (%d hidden faces removed), high %d" % (part.name, core.tri_count(low), len(gone), core.tri_count(highs[part.name])))
    return lows, highs


def join(objs, name):
    """bpy's join: keeps material slots, UVs and custom normals."""
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    if len(objs) > 1:
        bpy.ops.object.join()
    o = bpy.context.view_layer.objects.active
    o.name = o.data.name = name
    return o


def atlas(lows, design, size):
    objs = [lows[p.name] for p in design.parts if p.name in lows and not p.emissive]
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        if not o.data.uv_layers:
            o.data.uv_layers.new(name="UVMap")
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(58), island_margin=0.0, area_weight=0.0, correct_aspect=True, scale_to_bounds=False)
    bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.average_islands_scale()
    if any(p.dense != 1.0 for p in design.parts):
        bpy.ops.object.mode_set(mode="OBJECT")
        for p in design.parts:
            if p.name in lows and lows[p.name] in objs:
                layer = lows[p.name].data.uv_layers.active.data
                uv = np.empty(len(layer) * 2)
                layer.foreach_get("uv", uv)
                layer.foreach_set("uv", uv * p.dense)
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.pack_islands(udim_source="CLOSEST_UDIM", rotate=True, rotate_method="AXIS_ALIGNED", scale=True, merge_overlap=False,
                            margin_method="ADD", margin=5.0 / size, shape_method="CONCAVE")
    bpy.ops.object.mode_set(mode="OBJECT")
    used = area = 0.0
    for o in objs:
        me = o.data
        me.calc_loop_triangles()
        uv = np.empty(len(me.loops) * 2)
        me.uv_layers.active.data.foreach_get("uv", uv)
        uv = uv.reshape(-1, 2)
        L = np.array([t.loops[:] for t in me.loop_triangles])
        a, b, c = uv[L[:, 0]], uv[L[:, 1]], uv[L[:, 2]]
        used += float(np.abs((b - a)[:, 0] * (c - a)[:, 1] - (b - a)[:, 1] * (c - a)[:, 0]).sum() / 2)
        area += sum(t.area for t in me.loop_triangles)
    density = math.sqrt(used / area) * size
    log("atlas %d: %.0f %% used, %.2f px/mm" % (size, used * 100, density))
    return {"used": round(used, 3), "px_per_mm": round(density, 2)}


# ----------------------------------------------------------------------------- bake

def new_image(name, size, floats=False):
    img = bpy.data.images.new(name, size, size, alpha=False, float_buffer=floats)
    img.colorspace_settings.name = "Non-Color"
    return img


def bake(lows, highs, design, size, samples, out):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.use_denoising = False
    target = bpy.data.materials.new("_target")
    target.use_nodes = True
    node = target.node_tree.nodes.new("ShaderNodeTexImage")
    target.node_tree.nodes.active = node
    keep = {n: list(o.data.materials) for n, o in lows.items()}
    for o in lows.values():
        for i in range(len(o.data.materials)):
            o.data.materials[i] = target
        o.hide_render = True
    b = scene.render.bake
    b.use_selected_to_active = True
    b.use_clear = False
    b.margin = 0
    images = {}
    for kind in ("normal", "ao", "color", "surface"):
        img = images[kind] = new_image("%s_%s" % (design.name, kind), size, floats=True)
        node.image = img
        finishes.output(kind)
        scene.cycles.samples = {"normal": max(8, samples // 4), "ao": samples * 2}.get(kind, samples)
        t = time.time()
        for part in design.parts:
            if part.name not in lows or part.emissive:
                continue
            bpy.ops.object.select_all(action="DESELECT")
            highs[part.name].select_set(True)
            lows[part.name].select_set(True)
            lows[part.name].hide_render = False
            bpy.context.view_layer.objects.active = lows[part.name]
            b.cage_extrusion = part.cage
            b.max_ray_distance = part.cage * 2.2
            bpy.ops.object.bake(type="NORMAL" if kind == "normal" else "EMIT")
            lows[part.name].hide_render = True
        log("baked %-8s %4.0f s" % (kind, time.time() - t))
    for n, o in lows.items():
        for i, m in enumerate(keep[n]):
            o.data.materials[i] = m
        o.hide_render = False

    px = {k: pixels(i, size) for k, i in images.items()}
    # A ray that met nothing leaves black, which no normal is: such texels are filled like the gutters.
    cover = coverage(lows, design, size) & (px["normal"].sum(-1) > 0.1)
    for k in px:
        px[k] = fill(px[k], cover, (0.5, 0.5, 1.0) if k == "normal" else None)
    save(os.path.join(out, design.name + "_Normal.png"), px["normal"])
    save(os.path.join(out, design.name + "_BaseColor.png"), srgb(px["color"]))
    ao = np.clip(px["ao"][..., 0], 0, 1)
    packed = np.stack([px["surface"][..., 0], ao, np.zeros_like(ao), px["surface"][..., 1]], -1)
    save(os.path.join(out, design.name + "_MetallicSmoothness.png"), packed)


def pixels(img, size):
    a = np.empty(size * size * 4, np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(size, size, 4)[..., :3]


def coverage(lows, design, size):
    """Texels whose centre a UV triangle covers."""
    mask = np.zeros((size, size), bool)
    for part in design.parts:
        if part.name not in lows or part.emissive:
            continue
        me = lows[part.name].data
        me.calc_loop_triangles()
        uv = np.empty(len(me.loops) * 2)
        me.uv_layers.active.data.foreach_get("uv", uv)
        uv = uv.reshape(-1, 2) * size - 0.5
        for t in me.loop_triangles:
            a, b, c = (uv[i] for i in t.loops)
            x0, y0 = np.floor(np.minimum(np.minimum(a, b), c)).astype(int)
            x1, y1 = np.ceil(np.maximum(np.maximum(a, b), c)).astype(int)
            x0, y0, x1, y1 = max(x0, 0), max(y0, 0), min(x1, size - 1), min(y1, size - 1)
            if x1 < x0 or y1 < y0:
                continue
            X, Y = np.meshgrid(np.arange(x0, x1 + 1), np.arange(y0, y1 + 1))
            d = (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])
            if abs(d) < 1e-9:
                continue
            u = ((b[0] - X) * (c[1] - Y) - (b[1] - Y) * (c[0] - X)) / d
            v = ((c[0] - X) * (a[1] - Y) - (c[1] - Y) * (a[0] - X)) / d
            mask[y0:y1 + 1, x0:x1 + 1] |= (u >= 0) & (v >= 0) & (u + v <= 1)
    return mask


def fill(a, mask, flat):
    """Gutters: each empty texel takes the mean of its covered neighbours, ring by ring, 16 deep; the
    rest the mean (or flat). Mips then blend an island only with its own colours."""
    a = a.copy()
    m = mask.copy()
    a[~m] = 0
    for _ in range(16):
        s = np.zeros_like(a)
        n = np.zeros(m.shape, np.float32)
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (1, -1), (-1, 1), (-1, -1)):
            r = np.roll(m, (dy, dx), (0, 1))
            s += np.roll(a, (dy, dx), (0, 1)) * r[..., None]
            n += r
        new = ~m & (n > 0)
        a[new] = s[new] / n[new][:, None]
        m |= new
    a[~m] = flat if flat is not None else a[mask].mean(0)
    return a


def srgb(c):
    c = np.clip(c, 0, 1)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * c ** (1 / 2.4) - 0.055)


def save(path, a):
    """8-bit PNG, ordered-dither free; rows bottom-up in Blender, top-down in the file."""
    from PIL import Image
    q = (np.clip(a[::-1], 0, 1) * 255 + 0.5).astype(np.uint8)
    Image.fromarray(q, "RGBA" if q.shape[-1] == 4 else "RGB").save(path, optimize=True)


# ----------------------------------------------------------------------------- export

def placed(meshes, design, finished=False):
    """The model as the game holds it: every part an object of its own with its origin at its joint, all
    side by side at the top (EnemyRig poses them from code), in metres. Copies (the other legs, the
    other fan) use the first one's texels. finished keeps the finishes (draft pictures)."""
    nodes = {}
    for part in design.parts:
        o = core.duplicate(meshes[part.copy_of or part.name], part.name)
        o.data.transform(Matrix.Translation(-Vector(part.pivot)) @ part.placing())
        core.to_metres(o)
        slot = part.emissive or design.name
        if part.emissive or not finished:
            mat = bpy.data.materials.get(slot) or bpy.data.materials.new(slot)
            o.data.materials.clear()
            o.data.materials.append(mat)
            o.data.polygons.foreach_set("material_index", [0] * len(o.data.polygons))
        o.location = Vector(part.pivot) / 1000.0
        o.hide_render = False
        nodes[part.name] = o
    for name, at in design.points.items():
        e = bpy.data.objects.new(name, None)
        bpy.context.collection.objects.link(e)
        e.location = Vector(at) / 1000.0
        nodes[name] = e
    for name, o in nodes.items():                     # the exact name: Blender appends .001 while the source exists
        other = bpy.data.objects.get(name)
        if other is not None and other is not o:
            other.name = name + "_source"
        o.name = name
        if o.type == "MESH":
            o.data.name = name
    bpy.context.view_layer.update()
    return nodes


def export(nodes, design, out):
    for o in bpy.context.scene.objects:
        o.select_set(o.name in nodes and nodes[o.name] is o)
    path = os.path.join(out, design.name + ".fbx")
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, apply_scale_options="FBX_SCALE_UNITS", axis_forward="-Z", axis_up="Y",
                             bake_space_transform=True, object_types={"MESH", "EMPTY"}, mesh_smooth_type="OFF", use_tspace=True,
                             path_mode="STRIP", embed_textures=False)
    return path


# ----------------------------------------------------------------------------- pictures

def baked_material(design, out):
    """The three maps on a Principled shader, read as URP Lit reads them."""
    maps = {k: bpy.data.images.load(os.path.join(out, "%s_%s.png" % (design.name, k))) for k in ("BaseColor", "Normal", "MetallicSmoothness")}
    for k in ("Normal", "MetallicSmoothness"):
        maps[k].colorspace_settings.name = "Non-Color"
    maps["MetallicSmoothness"].alpha_mode = "CHANNEL_PACKED"
    m = bpy.data.materials[design.name]
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    N, L = nt.nodes.new, nt.links.new
    out_n, bsdf = N("ShaderNodeOutputMaterial"), N("ShaderNodeBsdfPrincipled")
    tex = {}
    for k, img in maps.items():
        tex[k] = N("ShaderNodeTexImage")
        tex[k].image = img
    nm, sep, inv, mul = N("ShaderNodeNormalMap"), N("ShaderNodeSeparateColor"), N("ShaderNodeMath"), N("ShaderNodeMix")
    inv.operation = "SUBTRACT"
    inv.inputs[0].default_value = 1.0
    mul.data_type = "RGBA"
    mul.blend_type = "MULTIPLY"
    mul.inputs["Factor"].default_value = 0.8
    L(tex["Normal"].outputs[0], nm.inputs["Color"])
    L(tex["MetallicSmoothness"].outputs[0], sep.inputs[0])
    L(tex["MetallicSmoothness"].outputs[1], inv.inputs[1])
    L(tex["BaseColor"].outputs[0], mul.inputs[6])
    L(sep.outputs[1], mul.inputs[7])
    L(mul.outputs[2], bsdf.inputs["Base Color"])
    L(sep.outputs[0], bsdf.inputs["Metallic"])
    L(inv.outputs[0], bsdf.inputs["Roughness"])
    L(nm.outputs[0], bsdf.inputs["Normal"])
    L(bsdf.outputs[0], out_n.inputs[0])


def pictures(nodes, design, out, tag, samples=48, views=None, mm=0.001):
    """The model on a floor under a soft key, a cool fill and a rim light. mm: scene units per millimetre."""
    if design.groups:                                  # things of their own: a picture of each
        groups, design.groups = design.groups, {}
        for name, parts in groups.items():
            pictures({k: nodes[k] for k in parts}, design, out, tag + "_" + name, samples, views, mm)
        design.groups = groups
        return
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    extra = []
    for o in list(scene.objects):
        o.hide_render = not (o.name in nodes and nodes[o.name] is o)
    for name, (rgb, power) in finishes.LIGHTS.items():
        e = bpy.data.materials.get(name)
        if e is None:
            continue
        e.use_nodes = True
        e.node_tree.nodes.clear()
        em, eo = e.node_tree.nodes.new("ShaderNodeEmission"), e.node_tree.nodes.new("ShaderNodeOutputMaterial")
        em.inputs[0].default_value = (*rgb, 1)
        em.inputs[1].default_value = power
        e.node_tree.links.new(em.outputs[0], eo.inputs[0])

    lo, hi = np.full(3, 1e9), np.full(3, -1e9)
    for o in nodes.values():
        if o.type != "MESH":
            continue
        co = np.array([o.matrix_world @ v.co for v in o.data.vertices])
        lo, hi = np.minimum(lo, co.min(0)), np.maximum(hi, co.max(0))
    mid, span = (lo + hi) / 2, float(np.linalg.norm(hi - lo))
    bpy.ops.mesh.primitive_plane_add(size=60 * span, location=(0, 0, design.floor * mm if design.floor is not None else lo[2] - 0.6 * span))
    floor = bpy.context.active_object
    extra.append(floor)
    fm = bpy.data.materials.new("_floor")
    fm.use_nodes = True
    fm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.42, 0.37, 0.31, 1)
    fm.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.6
    floor.data.materials.append(fm)
    w = scene.world or bpy.data.worlds.new("w")
    scene.world = w
    w.use_nodes = True
    w.node_tree.nodes["Background"].inputs[0].default_value = (0.62, 0.60, 0.57, 1)
    w.node_tree.nodes["Background"].inputs[1].default_value = 0.55
    for loc, e, s, c in (((1.4, -1.6, 2.2), 70, 1.2, (1, 0.93, 0.84)), ((-1.8, -0.6, 1.2), 22, 1.6, (0.82, 0.9, 1)), ((0.4, 1.9, 1.8), 40, 1.0, (1, 1, 1))):
        bpy.ops.object.light_add(type="AREA", location=Vector(mid) + Vector(loc) * span)
        l = bpy.context.active_object
        extra.append(l)
        l.data.energy, l.data.size, l.data.color = e * span * span * 4, s * span, c
        l.rotation_euler = (Vector(mid) - l.location).to_track_quat("-Z", "Y").to_euler()
    bpy.ops.object.camera_add()
    cam = bpy.context.active_object
    extra.append(cam)
    cam.data.lens = 70
    cam.data.clip_start, cam.data.clip_end = 0.02 * span, 100 * span
    scene.camera = cam
    scene.render.resolution_x, scene.render.resolution_y = 1200, 1000
    scene.cycles.samples = samples
    scene.cycles.use_denoising = True
    scene.view_settings.view_transform = "AgX"
    for name, d in (views or [v for v in (("front", (0.75, -1.0, 0.42)), ("back", (-0.8, 1.0, 0.5)), ("side", (1.0, -0.06, 0.12)), ("ahead", (0.05, -1.0, 0.16))) if v[0] in opt("--views", "front,back,side,ahead").split(",")]):
        cam.location = Vector(mid) + Vector(d).normalized() * span * 2.35
        cam.rotation_euler = (Vector(mid) - cam.location).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = os.path.join(out, "%s_%s.png" % (tag, name))
        bpy.ops.render.render(write_still=True)
    for o in extra:
        bpy.data.objects.remove(o, do_unlink=True)
    scene.cycles.use_denoising = False
    log("pictures", tag, "in", out)


# ----------------------------------------------------------------------------- main

def run(name):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    finishes.reset()
    stages = opt("--stages", "bake,export,look").split(",")
    work = os.path.join(os.path.abspath(opt("--work", "drones_work")), name)
    os.makedirs(work, exist_ok=True)
    design = designs.make(name)
    size = int(opt("--size", design.size))
    lows, highs = shape(design)
    count = {p.name: core.tri_count(lows[p.copy_of or p.name]) for p in design.parts}
    log(name, sum(count.values()), "triangles of", design.budget)
    if "draft" in stages:
        for o in list(lows.values()) + list(highs.values()):
            o.hide_render = True
        finishes.output("seen")
        nodes = placed(highs, design, finished=True)
        for o in nodes.values():                       # the finishes are functions of the design's millimetres
            o.data and o.data.transform(Matrix.Scale(1000.0, 4))
            o.location = o.location * 1000.0
        bpy.context.view_layer.update()
        pictures(nodes, design, work, "draft", int(opt("--samples", "24")), mm=1.0)
        core.remove([o for o in nodes.values() if o.type == "MESH"])
        for e in [o for o in bpy.data.objects if o.type == "EMPTY"]:
            bpy.data.objects.remove(e, do_unlink=True)
        for part in design.parts:
            for d in (lows, highs):
                if part.name in d:
                    d[part.name].name = part.name + ("_high" if d is highs else "")
    if stages == ["draft"]:
        return
    if sum(count.values()) > design.budget:
        raise SystemExit("%s: %d triangles, over its %d" % (name, sum(count.values()), design.budget))
    report = {"name": name, "size": size, "triangles": sum(count.values()), "parts": count, "atlas": atlas(lows, design, size)}
    if "bake" in stages:
        for part in design.parts:           # everything else on the drone throws occlusion while a part is baked
            if part.name in highs:
                highs[part.name].hide_render = False
        bake(lows, highs, design, size, int(opt("--samples", "24")), work)
    nodes = placed(lows, design)
    if "export" in stages:
        export(nodes, design, work)
    with open(os.path.join(work, name + ".report.json"), "w") as f:
        json.dump(report, f, indent=1)
    if "look" in stages:
        baked_material(design, work)
        pictures(nodes, design, work, "look")
    if "--ship" in sys.argv:
        art = os.path.join(REPO, "Assets", "Roomfire", "Art", design.home, name)
        os.makedirs(art, exist_ok=True)
        for f in (name + ".fbx", name + "_BaseColor.png", name + "_Normal.png", name + "_MetallicSmoothness.png"):
            shutil.copyfile(os.path.join(work, f), os.path.join(art, f))
        log("shipped to", art)


for n_ in (list(designs.BUILD) if sys.argv[1] == "all" else sys.argv[1].split(",")):
    run(n_)

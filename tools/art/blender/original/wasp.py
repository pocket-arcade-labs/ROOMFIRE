"""
VK-9 Wasp, original design: a made-up sidearm drawn for ROOMFIRE, not traced or measured from a real one.
From the shipped model it keeps only the overall size and where the hand goes, so the game's hands fit.
Game art: outside surfaces only, nothing inside works.

    python3 -I tools/art/blender/original/wasp.py <out dir> [classic] [bake] [look] [ai]

bake   maps, FBX (parts as nodes) and rig.json in <out dir>; nothing in Assets is touched
look   pictures of the files bake wrote
ai     the same pictures of the model in the game today

Frame: metres, x right, y forward, z up, origin at the trigger.
"""
import json
import math
import os
import sys

import bpy
import bmesh
from mathutils import Vector

OUT = os.path.abspath(sys.argv[1])
DO = sys.argv[2:]
CLASSIC = "classic" in DO  # the familiar service-pistol shape of the shipped Wasp; without it, the angular one
REPO = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..", ".."))
os.makedirs(OUT, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
SC = bpy.context.scene
MM = 0.001

# name: colour (linear), metal, roughness, edge wear colour, wear amount
FINISH = {
    "shell": ((0.36, 0.345, 0.31), 0.0, 0.42, (0.20, 0.20, 0.20), 0.55),   # warm ceramic white
    "steel": ((0.075, 0.080, 0.088), 0.9, 0.36, (0.42, 0.42, 0.42), 0.8),  # dark slide steel
    "poly": ((0.022, 0.024, 0.027), 0.0, 0.62, (0.075, 0.078, 0.08), 0.5),   # frame and grip polymer
    "amber": ((0.80, 0.33, 0.012), 0.0, 0.45, (0.30, 0.13, 0.02), 0.5),   # the wasp's bands
    "grip": ((0.017, 0.017, 0.018), 0.0, 0.66, (0.05, 0.05, 0.05), 0.35),   # chequered panels
    "barrel": ((0.16, 0.165, 0.17), 1.0, 0.27, (0.45, 0.45, 0.45), 0.5),
    "white": ((0.62, 0.62, 0.58), 0.0, 0.5, (0.4, 0.4, 0.4), 0.0),
    "dark": ((0.006, 0.006, 0.007), 0.2, 0.7, (0.006, 0.006, 0.007), 0.0),  # recesses
}
MATS = {}


if CLASSIC:
    FINISH["steel"] = ((0.040, 0.041, 0.043), 0.85, 0.40, (0.30, 0.30, 0.30), 0.7)
    FINISH["poly"] = ((0.020, 0.020, 0.021), 0.35, 0.50, (0.12, 0.12, 0.12), 0.6)


def mat(name):
    if name in MATS:
        return MATS[name]
    col, metal, rough, wear, amount = FINISH[name]
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    n, l = m.node_tree.nodes, m.node_tree.links
    b = next(x for x in n if x.type == "BSDF_PRINCIPLED")
    # Edges: the difference between the true and a rounded normal; broken up by noise.
    bev = n.new("ShaderNodeBevel"); bev.samples = 8; bev.inputs["Radius"].default_value = 0.0007
    geo = n.new("ShaderNodeNewGeometry")
    dot = n.new("ShaderNodeVectorMath"); dot.operation = "DOT_PRODUCT"
    l.new(bev.outputs[0], dot.inputs[0]); l.new(geo.outputs["Normal"], dot.inputs[1])
    edge = n.new("ShaderNodeMapRange"); edge.inputs[1].default_value = 0.995; edge.inputs[2].default_value = 0.90
    l.new(dot.outputs["Value"], edge.inputs[0])
    tc = n.new("ShaderNodeTexCoord")
    noise = n.new("ShaderNodeTexNoise"); noise.inputs["Scale"].default_value = 170; noise.inputs["Detail"].default_value = 6
    l.new(tc.outputs["Object"], noise.inputs["Vector"])
    brk = n.new("ShaderNodeMapRange"); brk.inputs[1].default_value = 0.46; brk.inputs[2].default_value = 0.62
    l.new(noise.outputs[0], brk.inputs[0])
    mul = n.new("ShaderNodeMath"); mul.operation = "MULTIPLY"
    l.new(edge.outputs[0], mul.inputs[0]); l.new(brk.outputs[0], mul.inputs[1])
    amt = n.new("ShaderNodeMath"); amt.operation = "MULTIPLY"; amt.inputs[1].default_value = amount
    l.new(mul.outputs[0], amt.inputs[0])
    ao = n.new("ShaderNodeAmbientOcclusion"); ao.inputs["Distance"].default_value = 0.006; ao.samples = 8
    grime = n.new("ShaderNodeMapRange"); grime.inputs[3].default_value = 0.55
    l.new(ao.outputs["AO"], grime.inputs[0])
    mix = n.new("ShaderNodeMix"); mix.data_type = "RGBA"
    mix.inputs["A"].default_value = (*col, 1); mix.inputs["B"].default_value = (*wear, 1)
    l.new(amt.outputs[0], mix.inputs["Factor"])
    dirt = n.new("ShaderNodeMix"); dirt.data_type = "RGBA"; dirt.blend_type = "MULTIPLY"; dirt.inputs["Factor"].default_value = 1
    l.new(mix.outputs["Result"], dirt.inputs["A"]); l.new(grime.outputs[0], dirt.inputs["B"])
    l.new(dirt.outputs["Result"], b.inputs["Base Color"])
    big = n.new("ShaderNodeTexNoise"); big.inputs["Scale"].default_value = 60; big.inputs["Detail"].default_value = 8
    l.new(tc.outputs["Object"], big.inputs["Vector"])
    ro = n.new("ShaderNodeMapRange"); ro.inputs[1].default_value = 0.3; ro.inputs[2].default_value = 0.7
    ro.inputs[3].default_value = rough - 0.06; ro.inputs[4].default_value = rough + 0.08
    l.new(big.outputs[0], ro.inputs[0]); l.new(ro.outputs[0], b.inputs["Roughness"])
    b.inputs["Metallic"].default_value = metal
    if name == "grip":  # diamond chequering, in the normal map only
        sep = n.new("ShaderNodeSeparateXYZ"); l.new(tc.outputs["Object"], sep.inputs[0])
        waves = []
        for k in (1, -1):
            a = n.new("ShaderNodeMath"); a.operation = "MULTIPLY_ADD"; a.inputs[1].default_value = k * 1.5
            l.new(sep.outputs["Y"], a.inputs[0]); l.new(sep.outputs["Z"], a.inputs[2])
            f = n.new("ShaderNodeMath"); f.operation = "PINGPONG"; f.inputs[1].default_value = .0011; l.new(a.outputs[0], f.inputs[0])
            waves.append(f)
        lo = n.new("ShaderNodeMath"); lo.operation = "MINIMUM"
        l.new(waves[0].outputs[0], lo.inputs[0]); l.new(waves[1].outputs[0], lo.inputs[1])
        bump = n.new("ShaderNodeBump"); bump.inputs["Distance"].default_value = .8; bump.inputs["Strength"].default_value = .8
        flat = n.new("ShaderNodeSeparateXYZ"); l.new(geo.outputs["Normal"], flat.inputs[0])
        face = n.new("ShaderNodeMath"); face.operation = "ABSOLUTE"; l.new(flat.outputs["X"], face.inputs[0])
        on = n.new("ShaderNodeMath"); on.operation = "GREATER_THAN"; on.inputs[1].default_value = .95; l.new(face.outputs[0], on.inputs[0])
        l.new(on.outputs[0], bump.inputs["Strength"])
        l.new(lo.outputs[0], bump.inputs["Height"]); l.new(bump.outputs[0], b.inputs["Normal"])
    m["colour_from"] = dirt.name; m["rough_from"] = ro.name; m["metal"] = metal
    MATS[name] = m
    return m


def obj(name, verts, faces, finish):
    me = bpy.data.meshes.new(name)
    me.from_pydata([[c * MM for c in v] for v in verts], [], faces)
    bm = bmesh.new(); bm.from_mesh(me); bmesh.ops.recalc_face_normals(bm, faces=bm.faces); bm.to_mesh(me); bm.free()
    o = bpy.data.objects.new(name, me)
    SC.collection.objects.link(o)
    me.materials.append(mat(finish))
    return o


def side(name, pts, half, finish, x=0.0, taper=None):
    """A side outline [(y, z)] given a width. taper(y, z) scales the half width at a point."""
    n = len(pts)
    w = [half * (taper(*p) if taper else 1) for p in pts]
    v = [(x - w[i], *pts[i]) for i in range(n)] + [(x + w[i], *pts[i]) for i in range(n)]
    f = [list(range(n)), list(range(n, 2 * n))] + [[i, (i + 1) % n, n + (i + 1) % n, n + i] for i in range(n)]
    return obj(name, v, f, finish)


def loft(name, rings, finish):
    """Rings [(y, [(x, z)...])] joined front to back."""
    n = len(rings[0][1]); v = [(x, y + (z * r[2] if len(r) > 2 else 0), z) for r in rings for y in (r[0],) for x, z in r[1]]
    f = [list(range(n)), list(range(len(v) - n, len(v)))]
    for r in range(len(rings) - 1):
        f += [[r * n + i, r * n + (i + 1) % n, (r + 1) * n + (i + 1) % n, (r + 1) * n + i] for i in range(n)]
    return obj(name, v, f, finish)


def apply(o, m):
    bpy.context.view_layer.objects.active = o
    bpy.ops.object.modifier_apply(modifier=m.name)


def cut(o, *cutters):
    for c in cutters:
        m = o.modifiers.new("cut", "BOOLEAN"); m.object = c; m.operation = "DIFFERENCE"; m.solver = "EXACT"
        apply(o, m)
        bpy.data.objects.remove(c)
    return o


def bevel(o, mm, seg=2, angle=9):
    if CLASSIC and mm < .85:
        seg = 1
    bm = bmesh.new(); bm.from_mesh(o.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=0.00002)
    bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(1), verts=bm.verts, edges=bm.edges)
    bm.to_mesh(o.data); bm.free()
    m = o.modifiers.new("bevel", "BEVEL"); m.width = mm * MM; m.segments = seg; m.limit_method = "ANGLE"
    m.angle_limit = math.radians(angle); m.use_clamp_overlap = True; m.miter_outer = "MITER_ARC"; m.face_strength_mode = "FSTR_ALL"
    apply(o, m)
    return o


def join(name, parts):
    bpy.ops.object.select_all(action="DESELECT")
    for p in parts:
        p.select_set(True)
    bpy.context.view_layer.objects.active = parts[0]
    bpy.ops.object.join()
    o = bpy.context.view_layer.objects.active
    o.name = o.data.name = name
    return o


def slant(y, z0, z1, width, rake, x0, x1, name="c"):
    """A raked slot cutter from height z0 to z1."""
    k = (z1 - z0) * rake
    return side(name, [(y, z0), (y + width, z0), (y + width + k, z1), (y + k, z1)], (x1 - x0) / 2, "dark", x=(x0 + x1) / 2)


# ------------------------------------------------------------------ slide: a six-sided spear that rakes forward
def slide():
    def sec(w, lo, hi, top, waist):
        return [(-w * .86, lo), (w * .86, lo), (w, waist), (top, hi), (-top, hi), (-w, waist)]
    body = loft("Slide", [
        (-92, sec(10.6, 19, 38, 6.0, 27), -0.32), (-60, sec(13.0, 19, 43, 6.8, 28), -0.32 * .4),
        (70, sec(13.0, 19, 43, 6.8, 28), .30), (98, sec(10.8, 20.5, 38.5, 5.2, 28), .30)], "steel")
    cut(body, side("c", [(-70, 40.6), (62, 40.6), (66, 50), (-74, 50)], 3.6, "dark"))      # sight channel
    for s in (-1, 1):
        x = (s * 11.6, s * 20); x = (min(x), max(x))
        for i in range(5):                                                                   # rear grip cuts
            cut(body, slant(-84 + i * 6.6, 21.5, 38, 2.9, .55, *x))
        for i in range(3):                                                                   # front vents, longer to the nose
            cut(body, slant(40 + i * 10.5, 22.5 + i * .8, 36.5 - i * .6, 4.6, .8, *x))
    cut(body, side("c", [(-10, 29.5), (24, 29.5), (30, 39), (-4, 39)], 6, "dark", x=12.5))     # ejection window
    bevel(body, .7)
    parts = [body]
    for s in (-1, 1):                                                                        # pale cheek plates
        p = side("cheek", [(-46, 21.2), (31, 21.2), (35.5, 27.2), (-42.5, 27.2)], 1.1, "shell", x=s * 12.4)
        cut(p, side("c", [(-40, 23.9), (18, 23.9), (18, 24.5), (-40, 24.5)], .5, "dark", x=s * 13.5),
            slant(21, 20, 29, 1.0, .75, *sorted((s * 12.9, s * 15))))
        parts.append(bevel(p, .35))
    core = side("core", [(-44, 21), (74, 23), (78, 36), (-38, 36)], 7.8, "dark")               # seen through vents and window
    parts.append(core)
    lid = side("lid", [(-8, 30.2), (22.5, 30.2), (27.5, 38), (-3.4, 38)], 1.0, "shell", x=9.1)
    parts.append(bevel(lid, .3))
    strip = side("strip", [(-40, 40.3), (60, 40.3), (60, 41.5), (-40, 41.5)], 1.5, "amber")
    parts.append(bevel(strip, .3))
    # Back plate: a pale wedge with two amber studs.
    back = loft("back", [(-93.6, sec(7.2, 21.5, 35.5, 4.0, 27.5), -.32), (-91.4, sec(8.4, 20.5, 36.8, 4.8, 27.3), -.32)], "shell")
    parts.append(bevel(back, .4))
    for x in (-3.4, 3.4):
        parts.append(bevel(loft("stud", [(-103.4, [(x + a, 28.3 + b) for a, b in ((-1.1, -1.1), (1.1, -1.1), (1.1, 1.1), (-1.1, 1.1))]),
                                         (-100.5, [(x + a, 28.3 + b) for a, b in ((-1.1, -1.1), (1.1, -1.1), (1.1, 1.1), (-1.1, 1.1))])], "amber"), .25))
    rear = side("rear", [(-73, 40.4), (-60, 40.4), (-62.5, 47.6), (-70, 47.6)], 6.4, "poly")
    cut(rear, side("c", [(-90, 44.4), (-50, 44.4), (-50, 60), (-90, 60)], 1.7, "dark"))
    front = side("front", [(66, 41), (81, 41), (75, 47.6), (71.5, 47.6)], 1.5, "poly")
    parts += [bevel(rear, .5), bevel(front, .4)]
    for x in (-4.1, 4.1):
        parts.append(side("dot", [(-73.0, 44.6), (-69.4, 44.6), (-69.4, 46.4), (-73.0, 46.4)], .9, "amber", x=x))
    return join("Slide", parts)


# ------------------------------------------------------------------ frame
def ring8(r, z, squash=1.0):
    return [(r * math.cos(math.radians(22.5 + 45 * i)), z + squash * r * math.sin(math.radians(22.5 + 45 * i))) for i in range(8)]


def frame():
    parts = []
    # Nose: an eight-sided shroud with a dark recess that ends after a few millimetres.
    nose = loft("nose", [(84, ring8(8.6, 29.5)), (112, ring8(8.6, 29.5)), (118, ring8(7.2, 29.5))], "steel")
    cut(nose, loft("c", [(113, ring8(4.9, 29.5)), (125, ring8(4.9, 29.5))], "dark"))
    parts.append(bevel(nose, .6))
    parts.append(loft("plug", [(112.5, ring8(4.85, 29.5)), (113.4, ring8(4.85, 29.5))], "dark"))
    band = loft("band", [(105.6, ring8(9.15, 29.5)), (108.8, ring8(9.15, 29.5))], "amber")
    parts.append(bevel(band, .4))
    # Body: runs under the slide and drops into a chin ahead of the guard.
    body = side("body", [(-86, 18.6), (92, 18.6), (101, 11), (97, 1), (84, -6.5), (52, -6.5), (44, 1.5), (-24, 1.5), (-62, 1.5),
                         (-78, 6), (-97, 12.5), (-98, 16)], 12.2, "poly",
                taper=lambda y, z: (.80 if y > 80 else .6 if y < -90 else 1.0) * (.86 if z < 0 else 1))
    for s in (-1, 1):
        x = (s * 10.6, s * 18); x = (min(x), max(x))
        cut(body, side("c", [(-54, 6.2), (34, 6.2), (39, 13.6), (-50, 13.6)], 3.7, "dark", x=s * 14.6))   # long side panel recess
        for i in range(3):
            cut(body, slant(60 + i * 8.5, -2.5, 7.5, 3.4, .8, *x))                              # chin gills
    parts.append(bevel(body, 1.0))
    for s in (-1, 1):
        parts.append(bevel(side("panel", [(-52, 7.2), (12, 7.2), (15.6, 12.6), (-49, 12.6)], .8, "shell", x=s * 11.2), .4))
        for i in range(3):                                                                     # three bands: the wasp
            y = 18.6 + i * 6
            parts.append(bevel(side("stripe", [(y, 7.2), (y + 3.4, 7.2), (y + 7, 12.6), (y + 3.6, 12.6)], .8, "amber", x=s * 11.2), .35))
    # Guard: an angular loop, cut open.
    guard = side("guard", [(-30, 3), (54, 3), (54, -6), (42, -27.5), (35, -31.5), (-10, -31.5), (-36, -21)], 5.0, "poly")
    cut(guard, side("c", [(-17.5, 0.8), (44.5, 0.8), (44.5, -5.5), (36, -23.5), (32, -26.6), (-6, -26.6), (-17.5, -19)], 20, "dark"))
    parts.append(bevel(guard, 1.1))
    # Grip: raked, waisted, with a flared heel; chevrons cut in the sides.
    # A closed 14-sided ring at each height, so the palm side is round and the front is a flat edge.
    def ring(z, yb, yf, w):
        pts = [(-w * .55, yf), (w * .55, yf), (w * .92, yf - 5), (w, yf - 13), (w, yb + 14), (w * .86, yb + 6), (w * .5, yb + 1.2)]
        return [(x, y, z) for x, y in pts] + [(-x, y, z) for x, y in reversed(pts[2:])] + []
    lev = [(4, -72, -20, 12.4), (-12, -75, -23.5, 13.6), (-36, -78.5, -31.5, 14.4), (-62, -86.5, -38.5, 14.2), (-80, -92.5, -42, 14.6), (-90, -96.5, -42.5, 15.2)]
    rings = [ring(*a) for a in lev]; n = len(rings[0])
    v = [p for r in rings for p in r]
    f = [list(range(n)), list(range(len(v) - n, len(v)))]
    for r in range(len(rings) - 1):
        f += [[r * n + i, r * n + (i + 1) % n, (r + 1) * n + (i + 1) % n, (r + 1) * n + i] for i in range(n)]
    grip = obj("grip", v, f, "poly")
    for s in (-1, 1):
        for i in range(9):
            z = -13 - i * 7.6; y = -63.5 - (i * 7.6) * .27
            c = side("c", [(y, z), (y + 13, z - 6), (y + 26, z), (y + 26, z - 2.6), (y + 13, z - 8.6), (y, z - 2.6)], 3, "dark", x=s * 16.4)
            cut(grip, c)
    # The well the magazine leaves from.
    cut(grip, side("c", [(-85.5, -120), (-52.5, -120), (-44.5, -86), (-77.0, -86)], 9.6, "dark"))
    parts.append(bevel(grip, .75, seg=1, angle=24))
    parts.append(side("well", [(-78.5, -86.4), (-45, -86.4), (-45, -85.6), (-78.5, -85.6)], 9.7, "dark"))
    # Thumb lever and pins, both sides.
    for s in (-1, 1):
        parts.append(bevel(side("lever", [(-34, 2), (-14, 2), (-12, 4.8), (-31, 5.6)], 1.3, "steel", x=s * 12.6), .5))
        for y, z in ((-66, 9.6), (47, 9.6)):
            ring_ = [(y + 2.3 * math.cos(a * math.pi / 5), z + 2.3 * math.sin(a * math.pi / 5)) for a in range(10)]
            parts.append(bevel(side("pin", ring_, .7, "steel", x=s * 12.3), .3))
    return join("WaspOriginal_LOD0", parts)


def trigger():
    t = side("Trigger", [(-6, 4), (3, 4), (3.4, -5), (6.4, -14), (9.4, -20.5), (5.6, -21.5), (0.4, -14), (-3, -5)], 3.0, "amber")
    return bevel(t, .9)


def magazine():
    """Slides along the grip. Only its shell; the floor plate closes the heel."""
    def at(d):  # centre of the grip at depth d
        return -61.5 - (d - 40) * .25 if d < 200 else 0
    box = side("Magazine", [(at(20) - 14, -20), (at(20) + 14, -20), (at(92) + 14, -92), (at(92) - 14, -92)], 8.6, "steel")
    for s in (-1, 1):
        for i in range(4):
            z = -36 - i * 12; y = at(-z)
            cut(box, side("c", [(y - 4, z), (y + 4, z), (y + 3, z - 6), (y - 5, z - 6)], 1.5, "dark", x=s * 9.2))
    bevel(box, .8)
    plate = side("plate", [(-97.5, -90.4), (-41.5, -90.4), (-40.2, -95), (-45, -100.5), (-95, -100.5), (-100.5, -96)], 15.0, "amber",
                 taper=lambda y, z: .8 if y > -50 else .84 if y < -96 else 1)
    lip = side("lip", [(-90, -99), (-52, -99), (-56, -103), (-87, -103)], 8, "poly")
    tip = side("tip", [(at(20) - 9, -20), (at(20) + 12, -20), (at(20) + 9, -15.5), (at(20) - 6, -15.5)], 5, "amber")
    return join("Magazine", [box, bevel(plate, 1.2), bevel(lip, .8), bevel(tip, .8)])


def finish(o):
    for p in o.data.polygons:
        p.use_smooth = True
    bpy.context.view_layer.objects.active = o
    m = o.modifiers.new("tri", "TRIANGULATE"); m.keep_custom_normals = True
    apply(o, m)
    o.data.validate()
    bm = bmesh.new(); bm.from_mesh(o.data)
    bmesh.ops.dissolve_degenerate(bm, dist=1e-6, edges=bm.edges)
    for e in bm.edges:
        if e.is_manifold and e.calc_face_angle(0) > math.radians(50):
            e.smooth = False
    bm.to_mesh(o.data); bm.free()
    m = o.modifiers.new("wn", "WEIGHTED_NORMAL"); m.keep_sharp = True; m.weight = 90; m.use_face_influence = True
    apply(o, m)


# ------------------------------------------------------------------ the classic shape
def curve(pts, n=3):
    """A closed outline smoothed through its points (Catmull-Rom); a point with a third value stays a corner."""
    out = []; k = len(pts)
    for i in range(k):
        a, b, c, d = (pts[(i + j) % k] for j in (-1, 0, 1, 2))
        ta = (0, 0) if len(b) > 2 else ((c[0] - a[0]) / 2, (c[1] - a[1]) / 2)
        tb = (0, 0) if len(c) > 2 else ((d[0] - b[0]) / 2, (d[1] - b[1]) / 2)
        steps = 1 if len(b) > 2 and len(c) > 2 else n
        for q in range(steps):
            t = q / steps; h = (2 * t**3 - 3 * t**2 + 1, t**3 - 2 * t**2 + t, -2 * t**3 + 3 * t**2, t**3 - t**2)
            out.append(tuple(h[0] * b[e] + h[1] * ta[e] + h[2] * c[e] + h[3] * tb[e] for e in (0, 1)))
    return out


def disc(y, z, rad, n=16):
    return [(y + rad * math.cos(a * 2 * math.pi / n), z + rad * math.sin(a * 2 * math.pi / n)) for a in range(n)]


def tube(name, y0, y1, rad, z, finish, n=22):
    return loft(name, [(y, disc(0, z, rad, n)) for y in (y0, y1)], finish)


def c_slide():
    def sec(w, lo, hi, side_top=32.5, n=6):
        """Flat sides under a rounded back."""
        right = [(w, lo), (w, side_top)] + [(5.4 + (w - 5.4) * math.cos(a * math.pi / 2 / n), side_top + (hi - side_top) * math.sin(a * math.pi / 2 / n)) for a in range(1, n + 1)]
        return right + [(-x, z) for x, z in reversed(right)]
    body = loft("Slide", [(-77, sec(12.6, 17.4, 40.5, 31.5)), (-70, sec(13.1, 17.4, 42.6)), (106, sec(13.1, 17.4, 42.6)), (112.5, sec(12.0, 18.4, 41.2, 32))], "steel")
    cut(body, side("c", curve([(-4, 34.4, 1), (84, 34.4, 1), (89, 45), (89, 60, 1), (-9, 60, 1), (-9, 45)]), 8.9, "dark"))   # open top over the barrel
    for s in (-1, 1):
        cut(body, side("c", [(-1, 24.6), (103, 24.6), (103, 25.5), (-1, 25.5)], .6, "dark", x=s * 13.2))      # long line down the side
        for i in range(9):
            cut(body, slant(-52 + i * 3.7, 19.5, 33, 1.7, .22, *sorted((s * 12.4, s * 18))))
    bevel(body, .55)
    parts = [body]
    parts.append(bevel(side("lug", curve([(84, 18.5, 1), (93, 11.5), (108, 10.8), (111.2, 14), (111.6, 24, 1), (84, 24, 1)]), 11.7, "steel"), .6))
    parts.append(side("bed", [(-6, 28), (90, 28), (90, 34.7), (-6, 34.7)], 8.7, "dark"))
    rear = side("rear", [(-71, 41), (-57, 41), (-59, 47.6), (-69.5, 47.6)], 8.2, "steel")
    cut(rear, side("c", [(-90, 44.4), (-50, 44.4), (-50, 60), (-90, 60)], 1.7, "dark"))
    front = side("front", curve([(92, 41, 1), (108, 41, 1), (104, 46.4), (101.5, 47.6, 1), (99.5, 47.6, 1)], 4), 1.5, "steel")
    parts += [bevel(rear, .5), bevel(front, .35)]
    for x in (-4.2, 4.2):
        parts.append(loft("dot", [(y, disc(x, 45.7, 1.05, 12)) for y in (-70.6, -69)], "white"))
    # Lever on the slide's shoulder, both sides, and its hub.
    for s in (-1, 1):
        parts.append(bevel(side("hub", disc(-61.5, 30.5, 4.6, 18), 1.3, "steel", x=s * 13.4), .5))
        parts.append(bevel(side("lever", curve([(-64, 33), (-58.5, 32), (-57.6, 27), (-60.5, 20.6), (-64.4, 20.8), (-64.6, 27)]), 1.0, "steel", x=s * 14.6), .5))
    parts.append(bevel(side("claw", [(-2, 27.5), (17, 27.5), (17, 30.7), (-2, 30.7)], .7, "barrel", x=13.1), .3))
    return join("Slide", parts)


def c_frame():
    parts = []
    barrel = tube("barrel", -10, 119, 7.3, 32.6, "barrel")
    cut(barrel, tube("c", 114, 130, 4.9, 32.6, "dark"))                                       # a dark dimple, five millimetres deep
    parts.append(bevel(barrel, .7, angle=40)); parts.append(tube("plug", 113.6, 114.3, 4.95, 32.6, "dark"))
    outline = curve([(-79, 17.0, 1), (90, 17.0, 1), (90.5, 5.4), (86, 3.0), (52, 2.0), (30, .6, 1), (-26, .6, 1), (-66, .6, 1), (-79, 3), (-89, 9.2), (-97, 11.4), (-96.6, 14), (-88, 15.4)])
    body = side("body", outline, 11.9, "poly", taper=lambda y, z: .62 if y < -86 else 1)
    for s in (-1, 1):
        cut(body, side("c", [(36, 8.4), (86, 8.4), (86, 10.6), (36, 10.6)], 1.0, "dark", x=s * 12.2))
    parts.append(bevel(body, 1.0, angle=24))
    guard = side("guard", curve([(-32, 2, 1), (44, 2, 1), (34.5, -5), (30.6, -16), (28.6, -28), (23, -32.6), (6, -33), (-14, -31.6), (-28, -25), (-36, -20, 1)]), 4.7, "poly")
    cut(guard, side("c", curve([(-17, 0), (6, .9), (29, -.4), (28.2, -10), (24.6, -22), (17, -28), (2, -28.6), (-12, -26), (-19, -14)]), 20, "dark"))
    parts.append(bevel(guard, .9, angle=24))
    # Grip: the palm swells at the back; an oval ring at each height.
    lev = [(3, -76, -24, 11.6), (-8, -77.5, -25, 11.8), (-20, -83, -28.5, 12.2), (-34, -88.5, -31.5, 12.8), (-52, -93, -34.5, 13.2), (-70, -95.5, -37, 13.2), (-84, -94.5, -39, 12.8), (-92, -92.5, -40, 12.4)]
    rings = []
    for z, yb, yf, w in lev:
        c, h = (yb + yf) / 2, (yf - yb) / 2; ring = []
        for a in range(24):
            t = 2 * math.pi * a / 24; sx, sy = math.sin(t), math.cos(t); e = .62
            ring.append((w * math.copysign(abs(sx) ** e, sx), c + h * math.copysign(abs(sy) ** (e + .12), sy), z))
        rings.append(ring)
    n = 24; v = [p for r_ in rings for p in r_]
    f = [list(range(n)), list(range(len(v) - n, len(v)))]
    for r_ in range(len(rings) - 1):
        f += [[r_ * n + i, r_ * n + (i + 1) % n, (r_ + 1) * n + (i + 1) % n, (r_ + 1) * n + i] for i in range(n)]
    grip = obj("grip", v, f, "poly")
    for i in range(6):                                                                         # finger lines on the front edge
        z = -34 - i * 8.5; y = -31.5 - (i * 8.5) * .16
        cut(grip, side("c", [(y - 1.0, z), (y + 5, z), (y + 5, z - 1.7), (y - 1.0, z - 1.7)], 6.5, "dark"))
    cut(grip, side("c", [(-86, -120), (-53, -120), (-45.5, -84), (-78.5, -84)], 9.0, "dark"))
    parts.append(bevel(grip, .6, seg=1, angle=40))
    parts.append(side("well", [(-80, -85), (-44, -85), (-44, -84.2), (-80, -84.2)], 9.1, "dark"))
    for s in (-1, 1):
        panel = side("panel", curve([(-68, -3, 1), (-33, -3, 1), (-37.5, -17), (-41.5, -44), (-46.5, -86, 1), (-86, -86, 1), (-86.5, -66), (-81.5, -38), (-73, -18)]), 2.4, "grip", x=s * 13.0)
        parts.append(bevel(panel, 1.1, angle=40))
        for y, z in ((-55, -14), (-67, -76)):
            sc = side("screw", disc(y, z, 3.3, 18), .9, "barrel", x=s * 15.2)
            cut(sc, side("c", [(y - 4, z - .45), (y + 4, z - .45), (y + 4, z + .45), (y - 4, z + .45)], .5, "dark", x=s * 16.2))
            parts.append(bevel(sc, .3, angle=40))
        parts.append(bevel(side("catch", curve([(-32, 14.6), (-8, 15), (2, 12), (-3, 8.6), (-14, 10), (-32, 10.4)]), 1.1, "steel", x=s * 12.4), .5, angle=40))
        for y, z, q in ((14, 9.2, 3.6), (-56, 8, 2.2), (-13, 4.6, 1.8)):
            parts.append(bevel(side("pin", disc(y, z, q, 18), .9, "steel", x=s * 12.1), .4, angle=40))
        parts.append(bevel(side("button", disc(-29.5, -22.5, 4.1, 20), 1.6, "steel", x=s * 12.2), .6, angle=40))
    # Hammer: a ring with a spur, at rest.
    ham = side("hammer", curve([(-78, 16), (-74, 24), (-77, 32), (-82, 40.5), (-89, 42.4), (-92.5, 39), (-88, 33), (-85, 24), (-84, 16)]), 3.5, "steel")
    cut(ham, side("c", disc(-84.4, 37, 2.3, 16), 9, "dark"))
    parts.append(bevel(ham, .6, angle=40))
    return join("WaspOriginal_LOD0", parts)


def c_trigger():
    return bevel(side("Trigger", curve([(-7, 4, 1), (3, 4, 1), (2.2, -5), (3.4, -13), (8.4, -21), (6.4, -23.4), (1.4, -19.6), (-3, -12), (-5, -4)]), 3.2, "steel"), .8, angle=40)


def c_magazine():
    box = side("Magazine", [(-67, -18), (-41, -18), (-57, -90), (-84, -90)], 8.2, "steel")
    for s in (-1, 1):
        for i in range(6):
            z = -30 - i * 9; cut(box, side("c", disc(-60 + (z + 30) * .23, z, 1.7, 14), 1.2, "dark", x=s * 8.8))
    plate = side("plate", curve([(-94, -91.2, 1), (-39.5, -91.2, 1), (-38.4, -94), (-41, -96.4), (-92, -96.4), (-95.4, -94)]), 12.6, "poly",
                 taper=lambda y, z: .74 if y > -42 or y < -91 else 1)
    tip = side("tip", [(-63, -18), (-42, -18), (-44, -13.5), (-59, -13.5)], 5, "barrel")
    return join("Magazine", [bevel(box, .8, angle=40), bevel(plate, .9, angle=30), bevel(tip, .8)])


PARTS = [c_frame(), c_slide(), c_trigger(), c_magazine()] if CLASSIC else [frame(), slide(), trigger(), magazine()]
for p_ in PARTS:
    finish(p_)
PARTS[0].name = ("WaspClassic" if CLASSIC else "WaspOriginal") + "_LOD0"
TRIS = {p_.name: len(p_.data.polygons) for p_ in PARTS}
print("TRIS", TRIS, sum(TRIS.values()))
bb = [[f(((p_.matrix_world @ v.co)[i]) for p_ in PARTS for v in p_.data.vertices) for f in (min, max)] for i in range(3)]
print("BOX mm", [[round(c * 1000, 1) for c in b] for b in bb])


# ------------------------------------------------------------------ look
def aim(o, at):
    o.rotation_euler = (Vector(at) - o.location).to_track_quat("-Z", "Y").to_euler()


def studio():
    w = bpy.data.worlds.new("w"); SC.world = w; w.use_nodes = True
    next(n for n in w.node_tree.nodes if n.type == "BACKGROUND").inputs[0].default_value = (.16, .17, .18, 1)
    for loc, size, power in (((.35, .25, .55), .35, 9), ((.7, -.3, .15), .5, 6), ((-.45, .3, .3), .25, 5), ((.2, .7, .05), .2, 3)):
        L = bpy.data.lights.new("a", "AREA"); L.size = size; L.energy = power
        o = bpy.data.objects.new("a", L); SC.collection.objects.link(o); o.location = loc; aim(o, (0, 0, 0))
    SC.render.engine = "CYCLES"; SC.cycles.samples = 24; SC.cycles.use_denoising = True; SC.cycles.device = "CPU"
    SC.view_settings.view_transform = "Standard"
    SC.render.film_transparent = False


def shot(name, loc, at, lens=70, res=(1170, 760)):
    c = bpy.data.cameras.new("c"); c.lens = lens; c.clip_start = .005
    o = bpy.data.objects.new("c", c); SC.collection.objects.link(o); o.location = loc; aim(o, at)
    SC.camera = o; SC.render.resolution_x, SC.render.resolution_y = res
    SC.render.filepath = os.path.join(OUT, name + ".png"); bpy.ops.render.render(write_still=True)


VIEWS = {"side": ((.62, .10, .05), (0, .012, -.025)), "front": ((.36, .42, .14), (0, .012, -.022)), "back": ((-.36, -.50, .20), (0, .005, -.03))}
SIZE = 2048
NAME = "WaspClassic" if CLASSIC else "WaspOriginal"
PARTS[0].name = NAME + "_LOD0"
RIG = json.load(open(os.path.join(REPO, "Assets/Roomfire/Art/Weapons/WaspVK9/WaspVK9.rig.json")))


def bake():
    import numpy as np
    bpy.ops.object.select_all(action="DESELECT")
    for o in PARTS:
        o.select_set(True)
    bpy.context.view_layer.objects.active = PARTS[0]
    bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(50), island_margin=0.0025, area_weight=0.3)
    bpy.ops.object.mode_set(mode="OBJECT")
    # Apart, so no part shades the one it comes out of.
    bpy.data.objects["Magazine"].location = (.3, 0, 0); bpy.data.objects["Slide"].location = (-.3, 0, 0)
    SC.render.engine = "CYCLES"; SC.cycles.device = "CPU"; SC.cycles.samples = 8; SC.render.bake.margin = 6
    got = {}
    for what in ("colour", "rough", "metal", "ao"):
        img = bpy.data.images.new(what, SIZE, SIZE, float_buffer=True); img.colorspace_settings.name = "Non-Color"
        for m in MATS.values():
            n, l = m.node_tree.nodes, m.node_tree.links
            out = next(x for x in n if x.type == "OUTPUT_MATERIAL")
            em = n.get("bake") or n.new("ShaderNodeEmission"); em.name = "bake"
            for k in list(em.inputs["Color"].links):
                l.remove(k)
            if what == "metal":
                em.inputs["Color"].default_value = (m["metal"],) * 3 + (1,)
            else:
                node = n[m["colour_from"]] if what == "colour" else n[m["rough_from"]] if what == "rough" else next(x for x in n if x.type == "AMBIENT_OCCLUSION")
                l.new(node.outputs["Result"] if what != "ao" else node.outputs["AO"], em.inputs["Color"])
            l.new(em.outputs[0], out.inputs["Surface"])
            t = n.get("target") or n.new("ShaderNodeTexImage"); t.name = "target"; t.image = img; n.active = t
        bpy.ops.object.bake(type="EMIT")
        a = np.empty(SIZE * SIZE * 4, np.float32); img.pixels.foreach_get(a); got[what] = a.reshape(SIZE, SIZE, 4)[..., :3].clip(0, 1)
    nrm = bpy.data.images.new("nrm", SIZE, SIZE, float_buffer=True); nrm.colorspace_settings.name = "Non-Color"
    for m in MATS.values():
        n, l = m.node_tree.nodes, m.node_tree.links
        l.new(next(x for x in n if x.type == "BSDF_PRINCIPLED").outputs[0], next(x for x in n if x.type == "OUTPUT_MATERIAL").inputs["Surface"])
        n["target"].image = nrm
    bpy.ops.object.bake(type="NORMAL")
    a = np.empty(SIZE * SIZE * 4, np.float32); nrm.pixels.foreach_get(a); got["nrm"] = a.reshape(SIZE, SIZE, 4)[..., :3].clip(0, 1)
    bpy.data.objects["Magazine"].location = (0, 0, 0); bpy.data.objects["Slide"].location = (0, 0, 0)

    def save(kind, rgba):
        im = bpy.data.images.new(kind, SIZE, SIZE, alpha=True); im.colorspace_settings.name = "Non-Color"
        im.alpha_mode = "CHANNEL_PACKED"
        im.pixels.foreach_set(rgba.astype(np.float32).ravel()); im.filepath_raw = os.path.join(OUT, NAME + "_" + kind + ".png")
        im.file_format = "PNG"; im.save()
    one = np.ones((SIZE, SIZE, 1), np.float32); c = got["colour"]
    save("BaseColor", np.concatenate([np.where(c <= .0031308, c * 12.92, 1.055 * c ** (1 / 2.4) - .055), one], 2))
    save("MetallicSmoothness", np.concatenate([got["metal"][..., :1], one * 0, one * 0, 1 - got["rough"][..., :1]], 2))
    save("Occlusion", np.concatenate([got["ao"], one], 2))
    save("Normal", np.concatenate([got["nrm"], one], 2))


def export():
    """One material, parts as nodes under LOD0, merged lower levels, and the rig file the game reads."""
    m = bpy.data.materials.new(NAME)
    for o in PARTS:
        o.data.materials.clear(); o.data.materials.append(m)
        for p in o.data.polygons:
            p.material_index = 0
    root = PARTS[0]; lods = []
    for i, ratio in ((1, .5), (2, .22)):
        bpy.ops.object.select_all(action="DESELECT")
        dup = [o.copy() for o in PARTS]
        for d in dup:
            d.data = d.data.copy(); SC.collection.objects.link(d)
        o = join(NAME + "_LOD%d" % i, dup)
        d = o.modifiers.new("d", "DECIMATE"); d.ratio = ratio; apply(o, d); lods.append(o)
    for o in PARTS[1:]:
        o.parent = root
    # The exporter's forward is -y here; turn the lot half round.
    for o in [root] + lods:
        o.rotation_euler = (0, 0, math.pi)
    bpy.ops.object.select_all(action="DESELECT")
    for o in PARTS + lods:
        o.select_set(True)
    bpy.context.view_layer.objects.active = root
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, NAME + ".fbx"), use_selection=True, apply_scale_options="FBX_SCALE_UNITS",
                             axis_forward="-Z", axis_up="Y", bake_space_transform=True, object_types={"MESH"},
                             mesh_smooth_type="OFF", use_tspace=True, path_mode="STRIP", embed_textures=False)
    rig = {k: v for k, v in RIG.items()}
    rig.update(name=NAME, muzzle=[0.0, 0.0326, 0.119] if CLASSIC else [0.0, 0.0295, 0.118], lengthM=round(bb[1][1] - bb[1][0], 4), triangles=sum(TRIS.values()), eject=[0.012, 0.034, 0.01])
    rig["parts"] = [
        {"name": "frame", "node": root.name, "triangles": TRIS[root.name]},
        {"name": "bolt_carrier", "node": "Slide", "triangles": TRIS["Slide"], "pivot": [0, .03, 0], "move": "slide", "axis": [0, 0, -1], "travel": .026, "units": "metres"},
        {"name": "trigger", "node": "Trigger", "triangles": TRIS["Trigger"], "pivot": [0, .003, 0], "move": "rotate", "axis": [1, 0, 0], "travel": 12, "units": "degrees"},
        {"name": "magazine", "node": "Magazine", "triangles": TRIS["Magazine"], "pivot": [0, -.06, -.066], "move": "slide", "axis": [0, -.97, -.243], "travel": .12, "units": "metres"},
    ]
    json.dump(rig, open(os.path.join(OUT, NAME + ".rig.json"), "w"), indent=2)
    print("LODS", [len(o.data.polygons) for o in lods])


def load(d, name):
    """A game model with its own maps, turned into this frame: the exported files, not the scene they came from."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.join(d, name + ".fbx"))
    new = [o for o in bpy.data.objects if o not in before]
    keep = [o for o in new if "_LOD1" not in o.name and "_LOD2" not in o.name]
    for o in [o for o in new if o not in keep]:
        bpy.data.objects.remove(o)
    top = bpy.data.objects.new("top", None); SC.collection.objects.link(top)
    for o in keep:
        if o.parent is None:
            o.parent = top
    top.rotation_euler = (0, 0, math.pi)
    m = bpy.data.materials.new(name + "_view"); m.use_nodes = True; n, l = m.node_tree.nodes, m.node_tree.links
    b = next(x for x in n if x.type == "BSDF_PRINCIPLED")

    def tex(kind, data):
        t = n.new("ShaderNodeTexImage"); t.image = bpy.data.images.load(os.path.join(d, name + "_" + kind + ".png"))
        t.image.alpha_mode = "CHANNEL_PACKED"
        if data:
            t.image.colorspace_settings.name = "Non-Color"
        return t
    l.new(tex("BaseColor", False).outputs[0], b.inputs["Base Color"])
    ms = tex("MetallicSmoothness", True); sep = n.new("ShaderNodeSeparateColor"); l.new(ms.outputs[0], sep.inputs[0])
    l.new(sep.outputs[0], b.inputs["Metallic"])
    inv = n.new("ShaderNodeMath"); inv.operation = "SUBTRACT"; inv.inputs[0].default_value = 1; l.new(ms.outputs[1], inv.inputs[1])
    l.new(inv.outputs[0], b.inputs["Roughness"])
    nm = n.new("ShaderNodeNormalMap"); l.new(tex("Normal", True).outputs[0], nm.inputs["Color"]); l.new(nm.outputs[0], b.inputs["Normal"])
    for o in keep:
        if o.type == "MESH":
            o.data.materials.clear(); o.data.materials.append(m)
    return {o.name.split(".")[0]: o for o in keep}


if "bake" in DO:
    bake()
    export()
for what in ("look", "ai"):
    if what not in DO:
        continue
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o)
    studio()
    if what == "ai":
        load(os.path.join(REPO, "Assets/Roomfire/Art/Weapons/WaspVK9"), "WaspVK9")
    else:
        got = load(OUT, NAME)
        print("NODES", sorted(got))
    for k, (loc, at) in VIEWS.items():
        shot(("own_" if what == "look" else "ai_") + k, loc, at)
    if what == "look":
        bpy.context.view_layer.update()
        for name, move in (("Magazine", Vector((0, -.243, -.97)) * .062), ("Slide", Vector((0, -.026, 0)))):
            o = got[name]; w = o.matrix_world.copy(); w.translation += move; o.matrix_world = w
        shot("own_reload", (.70, .08, .0), (0, .0, -.05))
if "web" in DO:
    # Shapes only for the viewer page, parts as nodes; the page takes the maps from the pictures.
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o)
    if "ai" in DO:
        got = load(os.path.join(REPO, "Assets/Roomfire/Art/Weapons/WaspVK9"), "WaspVK9"); name = "WaspVK9"
    else:
        got = load(OUT, NAME); name = NAME
    bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, name + ".glb"), export_format="GLB", export_materials="NONE", export_texcoords=True, export_yup=True)

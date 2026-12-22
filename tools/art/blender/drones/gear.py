"""
What stands in the room in a match with friends (DECISIONS 142): the turret of the Sentry Drop killstreak,
and the things the modes are played for: a flag on its stand, a fallen player's tags, the charge of
Search and Destroy. The drones' family, built by the same build.py:

    <blender python> -I tools/art/blender/drones/build.py Sentry,Objectives --work DIR [--stages ...] [--ship]

Frame: millimetres, +z up, facing -y, origin on the floor. Team colour is never baked: the parts named
Light glow in it, TagRims are pale to be tinted, and a flag's cloth is the game's own (Roomfire/Flag).
"""
import math

import bpy
from mathutils import Matrix, Vector

from kit import core
import designs as D
import finishes
from designs import X, Y, Z, Design, arc3, beam, bolts, box, hull, louvre, mirror, ring, rod, seam, slab, tube, turned

finishes.FINISH.update({
    # Tinted in the game: pale, so that a team's colour stays that colour.
    "tint": dict(color=(0.78, 0.78, 0.78), metal=0.0, smooth=0.30, chip=0.0, under=None, dust=0.35, dent=0.0),
    # Waxed paper round the blocks of the charge.
    "wrap": dict(color=(0.235, 0.190, 0.112), metal=0.0, smooth=0.34, chip=0.0, under=None, dust=0.6, dent=0.35),
    "tape": dict(color=(0.330, 0.300, 0.225), metal=0.0, smooth=0.42, chip=0.0, under=None, dust=0.5, dent=0.1),
    "signal": dict(color=(0.560, 0.150, 0.020), metal=0.0, smooth=0.36, chip=0.0, under=None, dust=0.3, dent=0.0),
    "alloy": dict(color=(0.560, 0.555, 0.540), metal=1.0, smooth=0.58, chip=0.0, under=None, dust=0.5, dent=0.03),
    "red": dict(color=(0.300, 0.020, 0.014), metal=0.0, smooth=0.45, chip=0.0, under=None, dust=0.4, dent=0.0),
})


def lettering(text, height, at, right, normal, depth=0.7):
    """Raised letters in the game's own face, height mm tall, starting at at."""
    import os
    font = None
    for root, _, files in os.walk(os.path.join(finishes.REPO, "Assets", "Roomfire")):
        for f in sorted(files):
            if f.lower().endswith(".ttf") and "saira" in f.lower() and any(k in f.lower() for k in ("semibold", "bold", "600", "700")):
                font = font or os.path.join(root, f)
    c = bpy.data.curves.new("text", "FONT")
    c.body, c.size, c.extrude, c.bevel_depth, c.resolution_u = text, height * 1.38, depth, 0.18, 3
    c.font = bpy.data.fonts.load(font, check_existing=True)
    o = bpy.data.objects.new("text", c)
    bpy.context.collection.objects.link(o)
    bpy.context.view_layer.update()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(bpy.context.evaluated_depsgraph_get()))
    bpy.data.objects.remove(o, do_unlink=True)
    m = bpy.data.objects.new("letters", me)
    bpy.context.collection.objects.link(m)
    n, r = Vector(normal).normalized(), Vector(right).normalized()
    t = Matrix((r, n.cross(r), n)).transposed().to_4x4()
    t.translation = Vector(at)
    return core.transform(m, t)


# ----------------------------------------------------------------------------- the turret

def sentry():
    d = Design("Sentry", 1024, 6400, 0.0)
    d.home = "Gear"
    hub, trunnion = 236.0, 432.0

    # ---- tripod: one leg back, two spread to the front, on rubber feet
    b = d.new("Base", cage=2.4)
    b.add(turned([(0, 17), (6, 22), (196, 22), (200, 27), (214, 27)], (0, 0, 118), Z, 18), "steel", 0)
    b.add(turned([(0, 30), (4, 34), (24, 34), (28, 30)], (0, 0, 132), Z, 18), "cast", 0)
    b.add(hull("hub", None, None, [(62 * math.cos(math.radians(a)), 62 * math.sin(math.radians(a))) for a in (10, 50, 70, 110, 130, 170, 190, 230, 250, 290, 310, 350)]), "cast", 2.2)
    core.boolean(b.solids[-1].obj, [box(-90, 90, -90, 90, hub + 26, 5000), box(-90, 90, -90, 90, -5000, hub - 26)])
    b.add(turned([(0, 58), (3, 61), (12, 61), (16, 52)], (0, 0, hub + 25), Z, 20), "armour", 0)
    for k, a in enumerate((90, 218, 322)):
        a = math.radians(a)
        out, side = Vector((math.cos(a), math.sin(a), 0)), Vector((-math.sin(a), math.cos(a), 0))

        def P(r, z, s=0.0):
            return out * r + side * s + Z * z
        top, foot = P(66, hub - 2), P(258, 22)
        down = (foot - top).normalized()
        up = side.cross(down)
        up = up if up.z > 0 else -up
        b.add(turned([(-23, 15), (-20, 18), (20, 18), (23, 15)], P(66, hub - 2), side, 14), "cast", 0)
        for s in (-1, 1):
            b.add(turned([(0, 9), (3, 9), (4, 7)], P(66, hub - 2, s * 23), side * s, 8), "steel", 0)
        b.add(beam(top + down * 8, top + down * 176, 34, 26, 28, 22, side), "cast", 1.6)
        b.add(slab([(-70, -11), (58, -13), (70, 0), (58, 13), (-70, 11)], 5.0, top + down * 92 + up * 16.4, up, up=side), "armour", 1.4)
        b.add(rod(top + down * 150, foot - down * 6, 9.5, 12), "steel", 0)
        b.add(turned([(-8, 12), (-4, 15.5), (10, 15.5), (14, 12)], top + down * 176, down, 14), "polymer", 0)
        b.add(box(-6, 6, -5, 5, -9, 9), "orange", 1.2)          # the clamp's lever
        core.transform(b.solids[-1].obj, Matrix.Translation(top + down * 179 + up * 19) @ Matrix((side, down, up)).transposed().to_4x4())
        b.add(turned([(-20, 10), (-16, 13), (-8, 13), (-4, 9)], P(258, 26), Z, 12), "steel", 0)
        b.add(turned([(-22, 31), (-19, 35), (-11, 35), (-6, 24), (-4, 14)], P(258, 22), Z, 18), "rubber", 0)
        b.add(rod(P(30, 146), top + down * 108 - up * 11, 5.2, 8), "alloy", 0)
        b.add(turned([(-9, 6), (-7, 8), (7, 8), (9, 6)], top + down * 108 - up * 12, side, 10), "cast", 0)
        bolts(b, [top + down * (92 + q) + up * 16.4 + side * s for q in (-52, 44) for s in (-6, 6)], up, 5.0)
    bolts(b, [(46 * math.cos(math.radians(q)), 46 * math.sin(math.radians(q)), hub + 41) for q in range(0, 360, 60)], Z, 5.6)
    seam(b, [(40 * math.cos(math.radians(q)), 40 * math.sin(math.radians(q)), hub + 41.0) for q in range(0, 361, 15)], Z, 2.0)

    # ---- yoke on its turntable, the battery behind it as counterweight
    h = d.new("Head", pivot=(0, 0, 332), cage=2.4)
    h.add(turned([(0, 60), (3, 66), (13, 66), (17, 60), (22, 46)], (0, 0, 332), Z, 28), "cast", 0)
    h.add(hull("plate", None, None, [(66, -44), (66, 48), (40, 62), (-40, 62), (-66, 48), (-66, -44), (-46, -60), (46, -60)]), "armour", 2.0)
    core.boolean(h.solids[-1].obj, [box(-90, 90, -90, 90, 366, 5000), box(-90, 90, -90, 90, -5000, 350)])
    for s in (-1, 1):
        h.add(slab([(-46, 0), (46, 0), (41, 46), (24, 94), (-20, 94), (-34, 56)], 11.0, (s * 77, 0, 354), (s, 0, 0)), "armour", 2.0)
        h.add(turned([(-14, 22), (-11, 25), (9, 25), (12, 21)], (s * 77, 0, trunnion), (s, 0, 0), 20), "cast", 0)
        bolts(h, [(s * 77.2, y, z) for y, z in ((-34, 366), (34, 366))], (s, 0, 0), 7.0)
    h.add(turned([(0, 11), (5, 11), (7, 8)], (-88, 0, trunnion), -X, 12), "steel", 0)
    bolts(h, [(-89.2, 17 * math.cos(math.radians(q)), trunnion + 17 * math.sin(math.radians(q))) for q in range(30, 390, 60)], -X, 4.0)
    h.add(box(-30, 30, 50, 76, 328, 352), "cast", 1.8)
    h.add(hull("pack", [(62, 266), (58, 276), (58, 326), (68, 337), (112, 334), (125, 321), (125, 279), (113, 266)], mirror([(46, 256), (54, 274), (54, 324), (45, 342)]), None), "polymer", 2.2)
    h.add(box(-17, 17, 116, 131, 311, 323), "orange", 1.6)
    h.add(tube([(-40, 120, 318), (-40, 137, 316), (-34, 141, 315), (34, 141, 315), (40, 137, 316), (40, 120, 318)], 4.0, 8, up=(0, 0, 1)), "steel", 0)
    h.add(tube(arc3((50, 96, 324), (66, 32, 372), (16, 30, 6)), 4.6, 7), "rubber", 0)
    louvre(h, (0, 125.2, 290), Y, X, 3, 7.0, 46, 3.2)
    bolts(h, [(s * 43, 125, z) for s in (-1, 1) for z in (279, 300)], Y, 5.2)
    bolts(h, [(s * 56, y, 366) for s in (-1, 1) for y in (-34, 38)], Z, 5.4)
    finishes.mark(finishes.stripes(92, 12, 8), (0, -60, 358), X, -Y, 92, 14, (0.56, 0.15, 0.022), reach=9)

    # ---- the gun: a boxy receiver, a jacketed barrel, a drum on its left, the eye on top
    g = d.new("Gun", pivot=(0, 0, trunnion), cage=2.4)
    t = trunnion
    g.add(hull("receiver", [(-148, t - 24), (-154, t + 6), (-136, t + 37), (44, t + 42), (132, t + 28), (140, t + 4), (132, t - 24), (92, t - 40), (-116, t - 40)],
               mirror([(27, t - 44), (45, t - 28), (48, t + 12), (35, t + 46)]), [(38, -160), (50, -132), (50, 96), (36, 146), (-36, 146), (-50, 96), (-50, -132), (-38, -160)]), "armour", 2.6)
    g.add(ring([(0, 14), (0, 27), (4, 30), (112, 30), (118, 26), (118, 14)], (0, -146, t - 2), -Y, 20), "cast", 0)
    g.add(ring([(0, 7.5), (0, 13.5), (152, 13.5), (154, 20), (158, 21.5), (194, 21.5), (199, 17), (199, 7.5), (150, 7.5)], (0, -150, t - 2), -Y, 18), "steel", 0)
    g.add(turned([(0, 7.6), (52, 7.6)], (0, -292, t - 2), -Y, 10), "void", 0)
    for q in range(0, 360, 60):                                   # the jacket's cooling slots
        n = Vector((math.cos(math.radians(q + 30)), 0, math.sin(math.radians(q + 30))))
        for y in (-176, -218):
            c = core.transform(core.prism("slot", core.stadium(-14, 14, 0.0, 8.0), 0.0, 0.3, "z"), Matrix((Y, n.cross(Y), n)).transposed().to_4x4())
            g.lay(core.transform(c, Matrix.Translation(Vector((0, y, t - 2)) + n * 30.1)), "void")
    for s in (-1, 1):                                             # the brake's ports
        for y in (-318, -334):
            c = core.transform(core.prism("port", core.stadium(-8, 8, 0.0, 7.0), 0.0, 0.25, "z"), Matrix((Z * s, Y, X * s)).transposed().to_4x4())
            g.lay(core.transform(c, Matrix.Translation(Vector((s * 21.3, y, t - 2)))), "void")
    # shafts in the cheeks; the drum outside the left one, feeding over it
    for s in (-1, 1):
        g.add(turned([(0, 15), (24, 15)], (s * 46, 0, t), X * s, 14), "steel", 0)
    g.add(turned([(0, 46), (4, 54), (42, 54), (48, 48), (50, 30)], (91, 0, t), X, 26), "polymer", 0)
    g.add(turned([(0, 25), (5, 25), (8, 20)], (139, 0, t), X, 14), "cast", 0)
    g.add(hull("chute", None, [(26, t + 32), (112, t + 32), (126, t + 40), (126, t + 50), (114, t + 58), (26, t + 58)], [(20, -24), (118, -24), (127, -14), (127, 6), (118, 16), (20, 16)]), "cast", 2.0)
    for q in range(0, 360, 45):
        a = math.radians(q)
        g.lay(core.transform(box(139.6, 141.6, -2.2, 2.2, 28, 47), Matrix.Translation(Vector((0, 0, t))) @ Matrix.Rotation(a, 4, "X")), "polymer")
    # eye: a hooded lens beside the light
    g.add(hull("eye", [(-126, t + 36), (-130, t + 52), (-122, t + 88), (-40, t + 84), (-24, t + 60), (-24, t + 36)], mirror([(30, t + 34), (30, t + 78), (23, t + 90)]), None), "cast", 2.0)
    g.add(slab([(-31, -5), (31, -5), (26, 5), (-26, 5)], 26.0, (0, -140, t + 90.5), (0, -0.96, 0.10)), "armour", 1.4)
    g.add(ring([(0, 13), (0, 19), (6, 19), (8, 17), (8, 14.5), (4, 13)], (-9, -126, t + 70), -Y, 20), "steel", 0)
    g.add(turned([(0, 14), (3, 13), (5, 9), (6, 3)], (-9, -126, t + 70), -Y, 16), "glass", 0)
    g.add(turned([(0, 6.5), (4, 6.5), (5, 5)], (17, -126, t + 76), -Y, 12), "glass", 0)
    # cocking handle, rear grip plate, cover latch
    g.add(box(-62, -47, -30, -12, t + 6, t + 18), "steel", 1.4)
    g.add(hull("rear", [(128, t - 20), (128, t + 24), (146, t + 18), (152, t + 2), (146, t - 16)], mirror([(26, t - 20), (30, t), (26, t + 24)]), None), "polymer", 1.8)
    g.add(box(-15, 15, 92, 112, t + 30, t + 42), "orange", 1.4)
    seam(g, [(-49, 60, t - 8), (-49, -112, t - 8)], -X, 2.4)
    seam(g, [(-34, 66, t + 40.4), (34, 66, t + 40.4)], (0, 0.1, 1))
    louvre(g, (-49.4, 34, t + 9), -X, Y, 3, 7.0, 40, 3.2)
    bolts(g, [(-49.2, y, t + z) for y, z in ((-122, -20), (-122, 14), (84, -20))], -X, 5.6)
    bolts(g, [(49.2, y, t + z) for y, z in ((-122, -20), (-122, 14), (88, -20), (88, 14))], X, 5.6)
    bolts(g, [(s * 24, y, t + 85.8) for s in (-1, 1) for y in (-100, -52)], (0, 0.05, 1), 4.4)
    finishes.mark(finishes.stencil("04"), (-49, -76, t + 6), -Y, -X, 44, 27, (0.62, 0.61, 0.56), reach=6)

    l = d.new("Light", pivot=(0, -129, t + 47), emissive="DroneSensor")
    l.add(hull("slit", [(-131.4, t + 43), (-131.4, t + 51), (-126, t + 52), (-126, t + 42)], mirror([(19, t + 42), (22, t + 47), (19, t + 52)]), None), "light", 0)
    d.points["Muzzle"] = (0, -352, t - 2)
    return d


# ----------------------------------------------------------------------------- flag, tags, charge

def outline(w, h, r, n=6):
    """A dog tag: a rounded box standing up, (x, z)."""
    pts = []
    for cx, cz, a0 in ((w / 2 - r, h / 2 - r, 0), (-w / 2 + r, h / 2 - r, 90), (-w / 2 + r, -h / 2 + r, 180), (w / 2 - r, -h / 2 + r, 270)):
        pts += [(cx + r * math.cos(math.radians(a0 + 90 * k / n)), cz + r * math.sin(math.radians(a0 + 90 * k / n))) for k in range(n + 1)]
    return pts


def objectives():
    """Each thing is a part of its own with its origin where the game holds it; they stand apart here only so
    that none throws occlusion on another."""
    d = Design("Objectives", 1024, 5600, 0.0)
    d.home = "Gear"
    d.groups = {"flag": ("FlagStand", "FlagPole"), "tags": ("Tags", "TagRims"), "charge": ("Charge", "ChargeLight")}

    # ---- a flag's stand: a cast disc a hand could lift, a socket with a clamp
    s = d.new("FlagStand", pivot=(0, 0, 0), cage=2.6, rests=True)
    s.add(turned([(0, 146), (3, 150), (15, 150), (22, 140), (30, 60), (34, 40)], (0, 0, 0), Z, 36), "cast", 0)
    s.add(ring([(0, 17), (0, 32), (4, 35), (58, 35), (64, 30), (64, 17)], (0, 0, 28), Z, 20), "armour", 0)
    s.add(turned([(0, 9), (22, 9), (24, 7)], (33, 0, 72), X, 12), "steel", 0)
    s.add(slab([(-8, -34), (8, -34), (10, 8), (0, 14), (-10, 8)], 7.0, (60, 0, 72), (1, 0, 0)), "orange", 1.6)
    for q in range(3):
        a = math.radians(60 + 120 * q)
        n = Vector((math.cos(a), math.sin(a), 0))
        s.add(core.transform(box(30, 66, -4, 4, 26, 60), Matrix.Rotation(a, 4, "Z")), "cast", 1.4)
        bolts(s, [n * 104 + Z * 25.6], (n * 0.105 + Z).normalized(), 11.0)
    seam(s, [(125 * math.cos(math.radians(q)), 125 * math.sin(math.radians(q)), 23.4) for q in range(0, 361, 10)], Z, 2.4)

    # ---- the pole, with the two clips that hold the cloth
    p = d.new("FlagPole", pivot=(0, 600, 0), cage=2.0, dense=0.6)
    at = Vector((0, 600, 0))
    p.add(turned([(0, 11), (6, 14), (810, 14), (812, 16), (846, 16), (848, 13), (1628, 13)], at + Z * 24, Z, 12), "alloy", 0)
    p.add(turned([(0, 13), (3, 17), (16, 17), (24, 11), (28, 4)], at + Z * 1650, Z, 12), "cast", 0)
    for z in (1212, 1606):
        p.add(ring([(0, 13), (0, 19), (18, 19), (18, 13)], at + Z * (z - 9), Z, 12), "polymer", 0)
        p.add(tube([tuple(at + Vector(v) + Z * z) for v in ((18, 0, 0), (28, 0, 5), (36, 0, 2), (36, 0, -4), (28, 0, -6), (18, 0, 0))], 2.3, 6, up=(0, 1, 0)), "steel", 0)

    # ---- two tags on a bead chain, a hand's width tall so they read across a room
    c = Vector((600, 0, 300))
    tags = d.new("Tags", pivot=c, cage=2.0, dense=2.4)      # they are read from a step away
    rims = d.new("TagRims", pivot=c, cage=1.6)
    shape = outline(74, 128, 33)
    for k, (dx, dy, dz, roll, yaw) in enumerate(((-9, -6, -26, 7, 9), (12, 7, -31, -11, -8))):
        m = Matrix.Translation(c + Vector((dx, dy, dz))) @ Matrix.Rotation(math.radians(yaw), 4, "Z") @ Matrix.Rotation(math.radians(roll), 4, "Y")
        o = core.prism("tag", shape, -2.4, 2.4, "y")
        tags.add(core.transform(o, m), "alloy", 0.7)
        for face in (-1, 1):
            rolled = [(x * 0.90, face * 2.4, z * 0.94) for x, z in shape]
            tags.lay(core.transform(core.sweep("roll", rolled, core.circle((0, 0), 1.5, 6), closed_path=True, up=(0, 1, 0)), m), "alloy")
            tags.lay(core.transform(turned([(0, 7.4), (0.9, 7.4), (1.0, 6.4)], (0, face * 2.3, 49), Y * face, 16), m), "alloy")
            tags.lay(core.transform(turned([(0, 5.0), (1.2, 5.0)], (0, face * 2.3, 49), Y * face, 16), m), "void")
            for i, text in enumerate(("ROOMFIRE", "NO 41877", "SQUAD 02", "ROOM 1")):
                right, x = X if face < 0 else -X, -24
                tags.lay(core.transform(lettering(text, 8.2, (x * right.x, face * 2.3, 22 - i * 15), right, Y * face), m), "alloy")
        path = [(x, 0.0, z) for x, z in shape]
        prof = [(-4.2, -2.6), (-4.2, 3.6), (4.2, 3.6), (4.2, -2.6), (2.5, -2.6), (2.5, 0.2), (-2.5, 0.2), (-2.5, -2.6)]
        o = core.sweep("rim", path, prof, closed_path=True, up=(0, 1, 0))
        rims.add(core.transform(o, m), "tint", 0)
    loop = [Vector((-6, -4, 24)), Vector((-20, -3, 62)), Vector((-25, 0, 100)), Vector((-14, 2, 134)), Vector((2, 2, 143)), Vector((18, 1, 131)), Vector((26, 0, 98)), Vector((19, 2, 58)), Vector((8, 5, 20))]
    fine = []
    for i in range(len(loop) - 1):
        a, b_, e, f = loop[max(i - 1, 0)], loop[i], loop[i + 1], loop[min(i + 2, len(loop) - 1)]
        for j in range(4):
            u = j / 4
            fine.append(0.5 * ((2 * b_) + (e - a) * u + (2 * a - 5 * b_ + 4 * e - f) * u * u + (3 * b_ - a - 3 * e + f) * u ** 3))
    fine.append(loop[-1])
    tags.add(tube([tuple(c + v) for v in fine[::2]], 3.3, 5, up=(0, 1, 0)), "alloy", 0)
    walked, step, last = 0.0, 7.6, fine[0]
    for v in fine[1:]:
        while (v - last).length >= step - walked:
            last = last + (v - last).normalized() * (step - walked)
            walked = 0.0
            tags.lay(core.uv_sphere("bead", 3.7, 12, 8, tuple(c + last)), "alloy")
        walked += (v - last).length
        last = v

    # ---- the charge: three wrapped blocks strapped into a tray, a keypad with a screen on top
    o_ = Vector((1200, 0, 0))

    def at_(x, y, z):
        return o_ + Vector((x, y, z))
    ch = d.new("Charge", pivot=o_, cage=2.4, rests=True)

    def put(obj, finish, bevel):
        return ch.add(core.transform(obj, Matrix.Translation(o_)), finish, bevel)
    put(hull("tray", None, mirror([(150, 0), (166, 6), (170, 30), (164, 30), (158, 12)]), [(170, -96), (170, 96), (154, 112), (-154, 112), (-170, 96), (-170, -96), (-154, -112), (154, -112)]), "cast", 1.4)
    for k, x in enumerate((-104, 0, 104)):
        ends, askew = (-92 + 3 * k, 90 - 4 * (k % 2)), Matrix.Rotation(math.radians((1.2, -0.8, 0.9)[k]), 4, "Z")
        put(core.transform(box(x - 48, x + 48, ends[0], ends[1], 12, 74), askew), "wrap", 3.4)
        for s_, y in zip((-1, 1), ends):                        # folded ends of the paper: a flap, and the tape that holds it
            ch.lay(core.transform(slab([(-43, -27), (43, -27), (4, 13), (-4, 13)], 1.2, (x, y + s_ * 0.5, 43), (0, s_, 0)), Matrix.Translation(o_) @ askew), "wrap")
            ch.lay(core.transform(slab([(-9, -17), (9, -17), (9, 17), (-9, 17)], 0.7, (x, y + s_ * 1.3, 54), (0, s_, 0)), Matrix.Translation(o_) @ askew), "tape")
    for y in (-58, 56):
        pts = [(-170, 20), (-162, 60), (-152, 76), (-100, 78), (100, 78), (152, 76), (162, 60), (170, 20)]
        put(core.sweep("strap", [(x, y, z) for x, z in pts], [(-0.6, -13), (1.8, -13), (1.8, 13), (-0.6, 13)], up=(0, 1, 0)), "rubber", 0)
        put(slab([(-18, -15), (18, -15), (18, 15), (-18, 15)], 6.0, (-122, y, 83), Z, up=Y), "steel", 1.4)
        for s_ in (-1, 1):
            ch.lay(core.transform(slab([(-4.5, -11), (4.5, -11), (4.5, 11), (-4.5, 11)], 0.8, (-122 + s_ * 8, y, 83.6), Z, up=Y), Matrix.Translation(o_)), "void")
    # control box: leans towards who has to type on it
    put(hull("box", [(-52, 74), (-58, 84), (-54, 104), (44, 130), (54, 122), (54, 74)], None, [(74, -60), (84, -46), (84, 48), (74, 58), (-74, 58), (-84, 48), (-84, -46), (-74, -60)]), "graphite", 2.2)
    n = Vector((0, -26, 98)).normalized()
    face = Vector((0, -5, 117.2)) + n * 0.2
    u, v_ = X, n.cross(X)
    put(slab([(-29, -40), (29, -40), (29, 40), (-29, 40)], 5.0, face + u * 44 + n * 2.6, n, up=v_), "polymer", 1.2)
    for r_ in range(4):
        for q in range(3):
            k_ = slab([(-6.6, -6.4), (6.6, -6.4), (6.6, 6.4), (-6.6, 6.4)], 3.2, face + u * (44 + (q - 1) * 17.4) + v_ * (27.6 - r_ * 18.4) + n * 4.8, n, up=v_)
            put(k_, "tint" if (r_, q) != (3, 2) else "signal", 1.0)
    put(slab([(-46, -21), (46, -21), (46, 21), (-46, 21)], 4.0, face - u * 32 + v_ * 17 + n * 2.2, n, up=v_), "polymer", 1.4)
    put(slab([(-39, -14), (39, -14), (39, 14), (-39, 14)], 2.0, face - u * 32 + v_ * 17 + n * 2.5, n, up=v_), "glass", 0)
    put(turned([(-2, 12), (4, 12), (7, 9)], face - u * 60 - v_ * 24, n, 16), "steel", 0)          # key switch
    put(slab([(-1.8, -9), (1.8, -9), (1.8, 9), (-1.8, 9)], 9.0, face - u * 60 - v_ * 24 + n * 15, n, up=(u + v_).normalized()), "steel", 0.6)
    put(turned([(-2, 8.6), (3, 8.6), (4, 7)], face - u * 22 - v_ * 24, n, 14), "cast", 0)
    put(rod((70, 46, 118), (70, 50, 138), 5.5, 10, 4.5), "cast", 0)
    put(rod((70, 50, 138), (78, 66, 262), 1.9, 6, 1.4), "polymer", 0)
    for k, (x, col) in enumerate(((-104, "red"), (-88, "polymer"), (4, "red"), (18, "polymer"), (118, "red"), (104, "polymer"))):
        end = Vector((x, 18 + 6 * (k % 2), 74))
        start = Vector((-52 + 22 * k, 53, 88))
        put(turned([(0, 5.4), (14, 5.4), (17, 3.2)], tuple(end), Z, 10), "alloy", 0)
        put(tube(arc3(tuple(start), tuple(end + Z * 15), (0, 24, 26 + 5 * (k % 3)), 8), 2.5, 6, up=(0, 1, 0.3)), col, 0)
    bolts(ch, [tuple(o_ + face + u * x + v_ * y) for x, y in ((-76, 40), (76, 46), (-76, -44), (8, -44))], n, 5.6)
    finishes.mark(finishes.stencil("CHARGE"), tuple(o_ + Vector((0, -57, 92))), X, -Y, 74, 13, (0.62, 0.61, 0.56), reach=8)
    l = d.new("ChargeLight", pivot=o_, emissive="DroneSensor")
    l.add(core.transform(turned([(0, 7), (3, 6.6), (6, 4), (7, 1.5)], face - u * 22 - v_ * 24 + n * 2, n, 12), Matrix.Translation(o_)), "light", 0)
    l.add(core.transform(slab([(-30, -5), (30, -5), (30, 5), (-30, 5)], 0.6, face - u * 32 + v_ * 17 + n * 2.9, n, up=v_), Matrix.Translation(o_)), "light", 0)
    return d


D.BUILD.update({"Sentry": sentry, "Objectives": objectives})

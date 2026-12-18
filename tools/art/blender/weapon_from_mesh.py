"""
Game asset from a high-poly weapon mesh (a scan-style GLB, hundreds of thousands of triangles).

    python -I weapon_from_mesh.py <repo root> <tools/art/weapons/Name.json> --stage ingest|measure|build|rig
        [--size 4096] [--samples 16] [--tris 14800] [--no-render] [--out-root <dir>]

ingest    --raw <generated.glb>: strip textures and UVs, weld, and store the geometry at the
          config's "source" path (kept in the repo as the high-poly source).
measure   Orthographic clay views (right, left, top) plus a sidecar with the pixel scale, so
          tools/art/measure_grid.py can lay a millimetre grid over them. Regions, the trigger and
          the sight landmarks in the config are read off those sheets.
build     Scale to the real overall length, assign finishes by region, compute curvature for wear
          and dirt, decimate to the LOD0 budget, unwrap (xatlas), bake base colour / normal /
          metallic-smoothness / occlusion from the high poly, make LOD1-2, export FBX + PNG and a
          rig file with the muzzle, ejection port, sight and hand positions, then review renders.
rig       Rewrites only "hip" and "hipRot" of the built weapon's <out-root>/.../<Name>.rig.json from
          the config and fp_camera (hip_for), leaving everything else as built: a framing change
          needs no rebuild, and no rig file's pose is typed in by hand. Works for any weapon with a
          config, CorvinAR7 included (its builder reads the same keys). Seconds, no import.

Frames. "Measure" frame, millimetres: y from the butt (rearmost point) to the muzzle, z up from
the lowest point, x from the bore plane, positive to the weapon's right. The working model is in
metres, y forward from the trigger, z up with the bore 35 mm over the origin, and mirrored in x
(-x is the weapon's right). Unity reads an FBX written here as (-x, z, -y), so the export negates
y first: in Unity the muzzle is on +z, the weapon's right on +x and the rig file's numbers hold.

Poses. The game is landscape (DECISIONS 85) and fp_camera.py holds its view-model camera. The hip
position (metres, camera space, where the trigger sits) is solved from a place on the screen:
"hip_screen" [x, y, depth] is the trigger's position as fractions of the half-extents of the 19.5:9
reference phone (fp_camera.REFERENCE_ASPECT; x right, y up, -1 the bottom edge) at a depth in
metres, and "hip_rot" [pitch, yaw, roll] (Unity euler degrees) turns it; both default to the
class's in fp_camera.HIP_TARGETS, and "class" is "pistol" or "long" (pistol under 320 mm overall).
fp_camera.hip_for does the solve for every builder. A pistol is held further out and nearer the
centre line than a long gun, so the slide's side, the muzzle and both hands show. The aim pose is
computed: the rear sight goes on the eye line at "eye_relief_mm" (260) ahead of the eye and the
weapon is pitched ("aimRot" in the rig) by the sight line's own pitch, so the rear-to-front sight
line is the camera's centre ray: aperture centre (notch top) and front tip both on the crosshair,
where shots and hit rays go. "aim_drop_mm" (default 0) lowers the rear sight under the eye line,
which puts the sight picture under the crosshair and makes a player who aims with the sights
miss high: leave it at 0.
The pitch is on for configs with "sights" and otherwise off (pose parallel to the bore, as before);
"aim_pitch" true or false overrides that.
Landmarks: "rear_sight" is the point the front tip lines up with (aperture centre, top of the
notch), "front_sight" the tip of the post or blade (bead centre); both [y, z] or [x, y, z] in mm.

Sights. Generated meshes melt sights, so "sights" rebuilds them as clean bevelled parts, a list of
objects in the measure frame (mm). Keys every part takes:
    type        aperture | ghost_ring | drum | notch | post | blade | bead | muzzle | box
    name        for the log;  role: "rear" | "front" (default from the type) for the landmarks
    y, x        centre of the part along the weapon and across it (x default 0, the bore plane)
    clear       [y0, y1, z0, z1] or a list of them: generated faces whose centre falls inside are
                deleted first, and the holes that leaves are closed with a smooth patch;
                clear_x: [x0, x1] limits every box of the part across
    material    palette finish (default "steel");  wear: wear boost (default 0.5)
    bevel       chamfer in mm on edges sharper than 40 degrees (0.25);  bevel_segments (1)
    boxes       extra blocks [x0, x1, y0, y1, z0, z1] (bases, hinges);  box: one block (type box)
    ears        protective ears either side: {gap (inner spacing, 9), thick (2), depth (y, 4),
                y (part y), z0 (part z0), top (tip + 1)}
Per type (defaults in brackets):
    aperture    z (aperture centre), outer_d (11), inner_d (5), thick (y, 3), z0 (bottom of the
                plate under the ring, z - outer_d/2), base_w (plate width, 0.8 outer_d, at most
                outer_d)
    ghost_ring  as aperture with outer_d (10), inner_d (6.4), thick (2.5), base_w (0.45 outer_d),
                and ears by default (gap outer_d + 3, up to 1.5 mm over the ring)
    drum        upright cylinder with a hole along the bore: z (hole centre), d (16), height (12),
                z0 (z - height/2), inner_d (3)
    notch       pistol rear blade: z0, z1 (top), width (x, 22), thick (y, 4), notch_w (3.4),
                notch_d (2.6), notch_shape "square" | "U", dots (false), dot_d (1.6), dot_z
    post        z (tip), z0 (bottom), width (1.8 at the tip), base_w (1.4 width), depth (y, 2.5),
                dot (false), dot_d, hood {z, outer_d (16), inner_d (outer_d - 3), thick (4), y}
    blade       z (tip), z0, width (2.2), length_top (2), length_base (8): upright face towards the
                eye at y - length_top/2, front sloping
    bead        z (centre), d (3.2), ramp {z0, length (10), width (0.8 d)}
    muzzle      a muzzle device turned about the bore: z (bore centre), profiles: a list of closed
                outlines [[y, r], ...] in mm (r from the bore axis, every r > 0), each revolved into
                its own shell (a sleeve over the barrel's end, a crown ring with the bore through
                it), segments (32); bars {count, y0, y1, r0, r1, width (deg), angle0 (deg from up,
                the first bar's centre)}: the cage's bars between them, so the slots of a birdcage
                are real openings. With r1 the rings' radius, a width of whole facets (360/segments)
                and angle0 on a facet edge or centre to match, the bars' outer faces lie on the
                rings' facets and the cage reads as one turned part. Clear the generated barrel
                it covers. It defines no sight landmark; the rig's muzzle socket (the front of
                LOD0) moves to the device's front.
Dots are a region of their own (palette "dot", matte off-white, no wear). The other faces take the
part's material and wear before any config region; their own low version replaces them in LOD0
after decimation (within the triangle budget), so they stay crisp. Rear and front landmarks
default to the parts' (aperture or drum centre, notch top, post/blade tip, bead centre).

Finishes. "edge_wear" (0.55) scales bare metal on worn edges of coated finishes; "wear" in a
region (1 = default) still brings it out on high-contact parts. Which parts are metal follows from
the finish each region (and sight part) names: steel, blued, anod, anod_dark, mag and bare are
metallic (0.95 to 1, dark steel or aluminium colour), polymer, rubber, wood and dot are not.
"""
import functools
import json
import math
import os
import sys

import bpy
import bmesh  # noqa: E402  (bmesh only exists once bpy is loaded)
import numpy as np
from mathutils import Matrix, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fp_camera  # noqa: E402  (the game's view-model camera, shared with fp_preview and the gate)

print = functools.partial(print, flush=True)  # the log is read while a long bake is running

ROOT = sys.argv[1]
CFG_PATH = sys.argv[2]


def opt(flag, default):
    return sys.argv[sys.argv.index(flag) + 1] if flag in sys.argv else default


STAGE = opt("--stage", "build")
CFG = json.load(open(CFG_PATH))
SIZE = int(opt("--size", CFG.get("texture_size", 4096)))      # a pistol does not need the 4K of a rifle
SAMPLES = int(opt("--samples", 16))
TARGET_TRIS = int(opt("--tris", CFG.get("lod0_tris", 14800)))
OUT_ROOT = opt("--out-root", ROOT)
RENDER = "--no-render" not in sys.argv
DETAIL_FACTOR = float(opt("--detail-factor", CFG.get("detail_factor", 0.006)))   # 0 spreads triangles evenly
REVIEW_SAMPLES = int(opt("--review-samples", 128))
REVIEW_SCALE = int(opt("--review-scale", 100))     # per cent of 2560 x 1440, for a quick look while tuning

NAME = CFG["name"]
TAG = "[%s]" % NAME
OUT_DIR = os.path.join(OUT_ROOT, "Assets", "Roomfire", "Art", "Weapons", NAME)
REVIEW_DIR = os.path.join(OUT_ROOT, "docs", "art", "turntables")
MEASURE_DIR = os.path.join(OUT_ROOT, "measure")
BORE_OVER_ORIGIN = 0.035


def M(mm):
    return mm / 1000.0


# ----------------------------------------------------------------------------- stage: rig (no import)

if STAGE == "rig":
    rig_path = os.path.join(OUT_DIR, NAME + ".rig.json")
    with open(rig_path) as f:
        rig = json.load(f)
    hip, hip_rot = fp_camera.hip_for(CFG)
    print(TAG, "hip %s -> %s, hipRot %s -> %s" % (rig.get("hip"), hip, rig.get("hipRot"), hip_rot))
    rig["hip"], rig["hipRot"] = hip, hip_rot
    with open(rig_path, "w") as f:
        json.dump(rig, f, indent=2)
    sys.exit(0)

# ----------------------------------------------------------------------------- import, orient, scale

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = SAMPLES

src = CFG["source"] if os.path.isabs(CFG["source"]) else os.path.join(ROOT, CFG["source"])
bpy.ops.import_scene.gltf(filepath=opt("--raw", src))
meshes = [o for o in bpy.data.objects if o.type == "MESH"]
bpy.ops.object.select_all(action="DESELECT")
for o in meshes:
    o.select_set(True)
bpy.context.view_layer.objects.active = meshes[0]
if len(meshes) > 1:
    bpy.ops.object.join()
high = bpy.context.view_layer.objects.active
bpy.ops.object.parent_clear(type="CLEAR_KEEP_TRANSFORM")
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
for o in [o for o in bpy.data.objects if o is not high]:
    bpy.data.objects.remove(o, do_unlink=True)
high.name = NAME + "_high"
bpy.ops.mesh.customdata_custom_splitnormals_clear()

if STAGE == "ingest":
    # Keep only the geometry of a raw generated file: welded, no textures. A fifth of the size.
    bm = bmesh.new()
    bm.from_mesh(high.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
    bm.to_mesh(high.data)
    bm.free()
    for uv in list(high.data.uv_layers):
        high.data.uv_layers.remove(uv)
    high.data.materials.clear()
    os.makedirs(os.path.dirname(src), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    high.select_set(True)
    bpy.ops.export_scene.gltf(filepath=src, export_format="GLB", use_selection=True, export_materials="NONE",
                              export_normals=False, export_texcoords=False, export_apply=True, export_yup=True)
    print(TAG, "ingested %d triangles -> %s (%.1f MB)" % (sum(len(p.vertices) - 2 for p in high.data.polygons), src,
                                                           os.path.getsize(src) / 1e6))
    sys.exit(0)

AXIS = {"+x": (1, 0, 0), "-x": (-1, 0, 0), "+y": (0, 1, 0), "-y": (0, -1, 0), "+z": (0, 0, 1), "-z": (0, 0, -1)}
R = np.array([AXIS[CFG["axes"]["right"]], AXIS[CFG["axes"]["forward"]], AXIS[CFG["axes"]["up"]]], dtype=np.float64)
assert round(float(np.linalg.det(R))) == 1, "axes in the config are not a rotation (they would mirror the weapon)"


def get_co(me):
    a = np.empty(len(me.vertices) * 3, dtype=np.float64)
    me.vertices.foreach_get("co", a)
    return a.reshape(-1, 3)


def set_co(me, a):
    me.vertices.foreach_set("co", np.ascontiguousarray(a, dtype=np.float32).ravel())
    me.update()


real = get_co(high.data) @ R.T                       # x right, y forward, z up, as the source scaled it
real *= M(CFG["overall_length_mm"]) / (real[:, 1].max() - real[:, 1].min())
ym = real[:, 1] - real[:, 1].min()
zm = real[:, 2] - real[:, 2].min()
tip = ym > ym.max() - M(20)
bore_x = (real[tip, 0].min() + real[tip, 0].max()) / 2 if CFG.get("bore_x_mm") is None else M(CFG["bore_x_mm"]) + (real[:, 0].min() + real[:, 0].max()) / 2
bore_z = (zm[tip].min() + zm[tip].max()) / 2 if CFG.get("bore_z_mm") is None else M(CFG["bore_z_mm"])
trigger_y = M(CFG.get("trigger_y_mm") or 0.0)
xm = real[:, 0] - bore_x
print(TAG, "measure frame: length %.1f mm, height %.1f mm, width %.1f mm, bore z %.1f mm (auto %.1f)" % (
    ym.max() * 1000, zm.max() * 1000, (xm.max() - xm.min()) * 1000, bore_z * 1000,
    (zm[tip].min() + zm[tip].max()) / 2 * 1000))


def to_measure(authored):
    """Authored coordinates (m) -> measure frame (m): x to the weapon's right, y from the butt, z from the lowest point."""
    return np.stack([-authored[:, 0], authored[:, 1] + trigger_y, authored[:, 2] + bore_z - BORE_OVER_ORIGIN], axis=1)


def from_measure_mm(x, y, z):
    """Measure frame (mm) -> authored coordinates (m)."""
    return Vector((-M(x), M(y) - trigger_y, M(z) - bore_z + BORE_OVER_ORIGIN))


set_co(high.data, np.stack([-xm, ym - trigger_y, zm - bore_z + BORE_OVER_ORIGIN], axis=1))

# Weld the UV-split vertices, then turn the faces the right way out (the x mirror inverted them).
bm = bmesh.new()
bm.from_mesh(high.data)
bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=2e-5)
bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
bm.to_mesh(high.data)
bm.free()
for uv in list(high.data.uv_layers):
    high.data.uv_layers.remove(uv)
high.data.materials.clear()
high.data.polygons.foreach_set("use_smooth", [True] * len(high.data.polygons))
high.data.update()


def tris(o):
    return sum(len(p.vertices) - 2 for p in o.data.polygons)


def signed_volume(me):
    co = get_co(me)
    idx = np.empty(len(me.polygons) * 3, dtype=np.int32)
    me.polygons.foreach_get("vertices", idx)
    a, b, c = (co[idx.reshape(-1, 3)[:, k]] for k in range(3))
    return float(np.einsum("ij,ij->i", a, np.cross(b, c)).sum() / 6.0)


assert signed_volume(high.data) > 0, "high poly is inside out"
print(TAG, "high poly: %d triangles, %d vertices" % (tris(high), len(high.data.vertices)))

# ----------------------------------------------------------------------------- sight kit
#
# Generated meshes melt sights: apertures close up, posts and blades go missing, a bead is a pimple.
# In first person the sights are what the player looks at most, so they are rebuilt here as clean,
# bevelled parts from real dimensions (config "sights", see the docstring). Each part first deletes
# the generated geometry in its "clear" boxes. A dense copy of the parts joins the high poly before
# regions, curvature and the bake, so the parts take finishes, wear and dirt like everything else;
# the same parts at their own low resolution replace them in LOD0 after decimation, so they stay
# crisp whatever the triangle budget does to the rest.

SIGHTS = CFG.get("sights", []) if STAGE == "build" else []
SIGHT_LM = {}             # landmarks the parts define: rear = aperture centre or notch top, front = tip


def sight_landmark(part):
    t = part["type"]
    if t in ("muzzle", "box"):
        return
    x, y = float(part.get("x", 0.0)), float(part["y"])
    role = part.get("role", "rear" if t in ("aperture", "ghost_ring", "drum", "notch") else "front")
    if t == "notch":
        z = float(part["z1"])
    elif t in ("aperture", "ghost_ring", "drum", "post", "blade", "bead"):
        z = float(part["z"])
    else:
        return
    SIGHT_LM.setdefault(role + "_sight", [x, y, z])


def _circle(cx, cz, r, n, a0=0.0):
    return [(cx + r * math.cos(a0 + 2 * math.pi * i / n), cz + r * math.sin(a0 + 2 * math.pi * i / n)) for i in range(n)]


class SightKit:
    """Shells in measure-frame millimetres: (x right, y forward, z up)."""

    def __init__(self):
        self.bm = bmesh.new()
        self.dot = self.bm.faces.layers.int.new("sight_dot")
        self.later = []          # shells that come chamfered already, added after the bevel

    def shell(self, verts, faces, dot=False):
        vs = [self.bm.verts.new(v) for v in verts]
        for f in faces:
            self.bm.faces.new([vs[i] for i in f])[self.dot] = int(dot)

    def prism_xz(self, poly, y0, y1, dot=False):
        """Outline in the x-z plane (seen from behind), extruded from y0 to y1."""
        n = len(poly)
        verts = [(x, y0, z) for x, z in poly] + [(x, y1, z) for x, z in poly]
        faces = [list(range(n)), list(range(2 * n - 1, n - 1, -1))]
        faces += [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)]
        self.shell(verts, faces, dot)

    def prism_yz(self, poly, x0, x1):
        """Outline in the y-z plane (seen from the side), extruded from x0 to x1."""
        n = len(poly)
        verts = [(x0, y, z) for y, z in poly] + [(x1, y, z) for y, z in poly]
        faces = [list(range(n)), list(range(2 * n - 1, n - 1, -1))]
        faces += [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)]
        self.shell(verts, faces)

    def box(self, x0, x1, y0, y1, z0, z1):
        self.prism_xz([(x0, z0), (x1, z0), (x1, z1), (x0, z1)], y0, y1)

    def holed(self, outline, hole, y_front, y_back, rings=0, bev=0.25):
        """A plate with a through hole along y. outline and hole are matched point for point (the
        outline is star shaped around the hole); y_front / y_back give each face's y at (x, z).
        Chamfered as it is built (bmesh's bevel tears this topology): one closed tube of loops."""
        n = len(outline)
        d = []
        for h, o in zip(hole, outline):
            ln = math.hypot(o[0] - h[0], o[1] - h[1]) + 1e-12
            d.append(((o[0] - h[0]) / ln, (o[1] - h[1]) / ln))
        b = min(bev, 0.3 * min(math.hypot(o[0] - h[0], o[1] - h[1]) for h, o in zip(hole, outline)))
        h1 = [(h[0] + u[0] * b, h[1] + u[1] * b) for h, u in zip(hole, d)]
        o1 = [(o[0] - u[0] * b, o[1] - u[1] * b) for o, u in zip(outline, d)]
        face = []
        for k in range(rings + 2):
            t = k / (rings + 1)
            face.append([(p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t) for p, q in zip(h1, o1)])
        loops = [[(x, y_front(x, z), z) for x, z in lp] for lp in face]
        if b > 0:
            loops.append([(x, y_front(x, z) + b, z) for x, z in outline])
            loops.append([(x, y_back(x, z) - b, z) for x, z in outline])
        loops += [[(x, y_back(x, z), z) for x, z in lp] for lp in reversed(face)]
        if b > 0:
            loops.append([(x, y_back(x, z) - b, z) for x, z in hole])
            loops.append([(x, y_front(x, z) + b, z) for x, z in hole])
        L = len(loops)
        verts = [p for lp in loops for p in lp]
        faces = []
        for k in range(L):
            k2 = (k + 1) % L
            for i in range(n):
                j = (i + 1) % n
                faces.append((k * n + i, k * n + j, k2 * n + j, k2 * n + i))
        self.later.append((verts, faces))

    def lathe(self, outline, x, z, n=32):
        """A closed outline [(y, r), ...] (r > 0) revolved about the axis through (x, z) along y."""
        m = len(outline)
        verts = []
        for k in range(n):
            a = 2 * math.pi * k / n
            for y_, r_ in outline:
                verts.append((x + r_ * math.sin(a), y_, z + r_ * math.cos(a)))
        faces = []
        for k in range(n):
            k2 = (k + 1) % n
            for i in range(m):
                j = (i + 1) % m
                faces.append((k * m + i, k * m + j, k2 * m + j, k2 * m + i))
        self.shell(verts, faces)

    def sector(self, x, z, a0, a1, y0, y1, r0, r1, n):
        """An annular sector between radii r0 and r1 and angles a0..a1 (rad, 0 up, as lathe) about the
        axis through (x, z), in n facets, from y0 to y1."""
        outer = [(x + r1 * math.sin(a0 + (a1 - a0) * k / n), z + r1 * math.cos(a0 + (a1 - a0) * k / n)) for k in range(n + 1)]
        inner = [(x + r0 * math.sin(a0 + (a1 - a0) * k / n), z + r0 * math.cos(a0 + (a1 - a0) * k / n)) for k in range(n, -1, -1)]
        self.prism_xz(outer + inner, y0, y1)

    def sphere(self, cx, cy, cz, r, seg=16, rings=10):
        verts = [(cx, cy, cz - r)]
        for k in range(1, rings):
            phi = -math.pi / 2 + math.pi * k / rings
            for i in range(seg):
                th = 2 * math.pi * i / seg
                verts.append((cx + r * math.cos(phi) * math.cos(th), cy + r * math.cos(phi) * math.sin(th), cz + r * math.sin(phi)))
        verts.append((cx, cy, cz + r))
        top = len(verts) - 1
        faces = [(0, 1 + (i + 1) % seg, 1 + i) for i in range(seg)]
        for k in range(rings - 2):
            for i in range(seg):
                a, b = 1 + k * seg + i, 1 + k * seg + (i + 1) % seg
                faces.append((a, b, b + seg, a + seg))
        last = 1 + (rings - 2) * seg
        faces += [(last + i, last + (i + 1) % seg, top) for i in range(seg)]
        self.shell(verts, faces)

    def ears(self, part, x, y, z_default_top):
        e = part.get("ears")
        if not e:
            return
        gap, th = float(e.get("gap", 9.0)), float(e.get("thick", 2.0))
        depth = float(e.get("depth", 4.0))
        ye = float(e.get("y", y))
        z0, z1 = float(e.get("z0", part.get("z0", z_default_top - 10.0))), float(e.get("top", z_default_top + 1.0))
        for s in (-1, 1):
            xa = x + s * gap / 2
            self.box(min(xa, xa + s * th), max(xa, xa + s * th), ye - depth / 2, ye + depth / 2, z0, z1)


def star_outline(cx, cz, R, hw, z0, n=48):
    """Circle of radius R round the aperture centre joined to a plate of half width hw below it down
    to z0, sampled along rays from the centre (corners included), with the hole on the same rays."""
    hw = min(hw, R)
    angles = [2 * math.pi * i / n - math.pi for i in range(n)]
    if z0 < cz - R + 1e-6 or hw > 0:
        dz = cz - z0
        if hw > 0 and dz > 0:
            for s in (-1, 1):
                angles.append(math.atan2(-dz, s * hw))                                   # bottom corners
                if hw < R and dz > math.sqrt(R * R - hw * hw):
                    angles.append(math.atan2(-math.sqrt(R * R - hw * hw), s * hw))      # where side meets circle
    angles = sorted(set(round(a, 9) for a in angles))
    out = []
    for a in angles:
        dx, dz_ = math.cos(a), math.sin(a)
        r = R
        if dz_ < -1e-9 and hw > 0 and cz - z0 > 0:
            t = (cz - z0) / -dz_
            if abs(dx) > 1e-9:
                t = min(t, hw / abs(dx))
            r = max(r, t)
        out.append((a, r))
    return out


def build_sight(part):
    """One part: (bmesh in measure millimetres, bevelled; dots unbevelled), or raises on a bad entry."""
    t = part["type"]
    kit = SightKit()
    x, y = float(part.get("x", 0.0)), float(part["y"]) if t != "muzzle" else 0.0    # a muzzle device is placed by its profiles
    dots = []
    if t in ("aperture", "ghost_ring"):
        ring = t == "ghost_ring"
        z = float(part["z"])
        od = float(part.get("outer_d", 10.0 if ring else 11.0))
        idd = float(part.get("inner_d", 6.4 if ring else 5.0))
        th = float(part.get("thick", 2.5 if ring else 3.0))
        z0 = float(part.get("z0", z - od / 2))
        bw = float(part.get("base_w", (0.45 if ring else 0.8) * od))
        rays = star_outline(x, z, od / 2, bw / 2, z0, int(part.get("segments", 48)))
        outline = [(x + r * math.cos(a), z + r * math.sin(a)) for a, r in rays]
        hole = [(x + idd / 2 * math.cos(a), z + idd / 2 * math.sin(a)) for a, r in rays]
        kit.holed(outline, hole, lambda px, pz: y - th / 2, lambda px, pz: y + th / 2, bev=float(part.get("bevel", 0.25)))
        if ring and "ears" not in part:
            part = dict(part, ears={"gap": od + 3.0, "thick": 2.2, "depth": 6.0, "top": z + od / 2 + 1.5, "z0": z0})
        kit.ears(part, x, y, z + od / 2)
    elif t == "drum":
        z = float(part["z"])
        D = float(part.get("d", 16.0))
        H = float(part.get("height", 12.0))
        idd = float(part.get("inner_d", 3.0))
        z0 = float(part.get("z0", z - H / 2))
        z1 = z0 + H
        R = D / 2
        corners = [(R, z0), (R, z1), (-R, z1), (-R, z0)]
        n = int(part.get("segments", 48))
        angles = sorted(set([2 * math.pi * i / n - math.pi for i in range(n)] +
                            [math.atan2(cz_ - z, cx_) for cx_, cz_ in corners]))
        outline = []
        for a in angles:
            dx, dz_ = math.cos(a), math.sin(a)
            ts = [R / abs(dx)] if abs(dx) > 1e-9 else []
            ts += [(z1 - z) / dz_] if dz_ > 1e-9 else ([(z0 - z) / dz_] if dz_ < -1e-9 else [])
            r = min(ts)
            outline.append((x + r * dx, z + r * dz_))
        hole = [(x + idd / 2 * math.cos(a), z + idd / 2 * math.sin(a)) for a in angles]

        def half(px, pz):
            return math.sqrt(max(R * R - (px - x) ** 2, (0.2 * R) ** 2))
        kit.holed(outline, hole, lambda px, pz: y - half(px, pz), lambda px, pz: y + half(px, pz), rings=5,
                  bev=float(part.get("bevel", 0.25)))
    elif t == "notch":
        z0, z1 = float(part["z0"]), float(part["z1"])
        w, th = float(part.get("width", 22.0)), float(part.get("thick", 4.0))
        nw, nd = float(part.get("notch_w", 3.4)), float(part.get("notch_d", 2.6))
        poly = [(x - w / 2, z0), (x + w / 2, z0), (x + w / 2, z1), (x + nw / 2, z1)]
        if part.get("notch_shape", "square") == "U" and nd > nw / 2:
            poly.append((x + nw / 2, z1 - nd + nw / 2))
            for i in range(1, 8):
                a = -math.pi * i / 8
                poly.append((x + nw / 2 * math.cos(a), z1 - nd + nw / 2 + nw / 2 * math.sin(a)))
            poly.append((x - nw / 2, z1 - nd + nw / 2))
        else:
            poly += [(x + nw / 2, z1 - nd), (x - nw / 2, z1 - nd)]
        poly += [(x - nw / 2, z1), (x - w / 2, z1)]
        kit.prism_xz(poly, y - th / 2, y + th / 2)
        if part.get("dots"):
            dd = float(part.get("dot_d", 1.6))
            dz = float(part.get("dot_z", z1 - nd * 0.55))
            dx = nw / 2 + (w - nw) / 4
            dots += [(x - dx, dz, dd, y - th / 2), (x + dx, dz, dd, y - th / 2)]
    elif t in ("post", "blade"):
        z, z0 = float(part["z"]), float(part["z0"])
        w = float(part.get("width", 1.8 if t == "post" else 2.2))
        if t == "post":
            bw = float(part.get("base_w", w * 1.4))
            dp = float(part.get("depth", 2.5))
            kit.prism_xz([(x - bw / 2, z0), (x + bw / 2, z0), (x + w / 2, z), (x - w / 2, z)], y - dp / 2, y + dp / 2)
        else:
            lt, lb = float(part.get("length_top", 2.0)), float(part.get("length_base", 8.0))
            yr = y - lt / 2               # the face towards the eye stands upright; the front slopes
            kit.prism_yz([(yr, z0), (yr + lb, z0), (yr + lt, z), (yr, z)], x - w / 2, x + w / 2)
        if part.get("dot"):
            dd = float(part.get("dot_d", min(1.6, w * 0.8)))
            rear_face = y - (float(part.get("depth", 2.5)) if t == "post" else float(part.get("length_top", 2.0))) / 2
            dots.append((x, z - dd * 0.9, dd, rear_face))
        h = part.get("hood")
        if h:
            hz, hod = float(h.get("z", z)), float(h.get("outer_d", 16.0))
            hid, hth = float(h.get("inner_d", hod - 3.0)), float(h.get("thick", 4.0))
            hy = float(h.get("y", y))
            angles = [2 * math.pi * i / 40 for i in range(40)]
            kit.holed([(x + hod / 2 * math.cos(a), hz + hod / 2 * math.sin(a)) for a in angles],
                      [(x + hid / 2 * math.cos(a), hz + hid / 2 * math.sin(a)) for a in angles],
                      lambda px, pz: hy - hth / 2, lambda px, pz: hy + hth / 2, bev=float(part.get("bevel", 0.25)))
        kit.ears(part, x, y, z)
    elif t == "bead":
        z, d = float(part["z"]), float(part.get("d", 3.2))
        kit.sphere(x, y, z, d / 2)
        rp = part.get("ramp")
        if rp:
            rz0, ln, rw = float(rp["z0"]), float(rp.get("length", 10.0)), float(rp.get("width", d * 0.8))
            kit.prism_yz([(y - ln * 0.7, rz0), (y + ln * 0.3, rz0), (y + d * 0.3, z), (y - d * 0.3, z)], x - rw / 2, x + rw / 2)
    elif t == "muzzle":
        z = float(part["z"])
        n = int(part.get("segments", 32))
        for outline in part["profiles"]:
            kit.lathe([(float(a), float(b)) for a, b in outline], x, z, n)
        b = part.get("bars")
        if b:
            w = math.radians(float(b["width"]))
            facets = max(1, int(round(float(b["width"]) / (360.0 / n))))
            for k in range(int(b["count"])):
                a = math.radians(float(b.get("angle0", 0.0))) + 2 * math.pi * k / int(b["count"])
                kit.sector(x, z, a - w / 2, a + w / 2, float(b["y0"]), float(b["y1"]), float(b["r0"]), float(b["r1"]), facets)
    elif t != "box":
        raise ValueError("unknown sight type %r" % t)
    for b in ([part["box"]] if "box" in part else []) + part.get("boxes", []):
        kit.box(*[float(v) for v in b])
    bm = kit.bm
    bev = float(part.get("bevel", 0.25))
    if bev > 0:
        # The prisms come with their caps and sides wound opposite ways. Bevel takes every edge of an
        # inconsistently wound shell for a reflex edge and grows a lip outwards (a 1.8 mm post came out
        # 2.3 mm wide), so the winding is made consistent and outward first.
        bm.normal_update()                                   # recalc reads the stored normals
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        bm.normal_update()
        edges = [e for e in bm.edges if len(e.link_faces) == 2 and e.calc_face_angle(0.0) > math.radians(40)]
        bmesh.ops.bevel(bm, geom=edges, offset=bev, offset_type="OFFSET", segments=int(part.get("bevel_segments", 1)),
                        profile=0.5, affect="EDGES", clamp_overlap=True)
    for verts, faces in kit.later:
        kit.shell(verts, faces)
    for dx_, dz_, dd, yface in dots:
        kit.prism_xz(_circle(dx_, dz_, dd / 2, 16), yface - 0.25, yface + 0.1, dot=True)
    bmesh.ops.triangulate(bm, faces=bm.faces)
    bm.normal_update()
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def sight_meshes():
    """(low bmesh, high bmesh) of every part in working coordinates, faces tagged sight_part and
    sight_dot. The high copy is a voxel remesh of each part (sight_voxel_mm, 0.2): even, dense
    triangles, so the curvature that drives wear and dirt reads the parts like the rest of the mesh."""
    low = bmesh.new()
    lp, ld = low.faces.layers.int.new("sight_part"), low.faces.layers.int.new("sight_dot")
    high_bm = bmesh.new()
    hp, hd = high_bm.faces.layers.int.new("sight_part"), high_bm.faces.layers.int.new("sight_dot")
    voxel = M(float(CFG.get("sight_voxel_mm", 0.2)))
    for k, part in enumerate(SIGHTS):
        bm = build_sight(part)
        dl = bm.faces.layers.int["sight_dot"]
        for v in bm.verts:
            v.co = from_measure_mm(*v.co)
        bm.normal_update()                                   # recalc reads the stored normals
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)     # the x mirror turned them inside out
        bad = sum(not e.is_manifold for e in bm.edges)
        if bad:
            print(TAG, "WARNING: sight %s has %d open edges" % (part.get("name", part["type"]), bad))

        def copy_into(dst, layer_p, layer_d, faces, dot_of):
            vmap = {}
            for f in faces:
                for v in f.verts:
                    if v not in vmap:
                        vmap[v] = dst.verts.new(v.co)
                g = dst.faces.new([vmap[v] for v in f.verts])
                g[layer_p], g[layer_d] = k + 1, dot_of(f)
        copy_into(low, lp, ld, bm.faces, lambda f: f[dl])
        # High: the body remeshed, the dots as they are (they carry no wear).
        body = bmesh.new()
        copy_into(body, body.faces.layers.int.new("p"), body.faces.layers.int.new("d"),
                  [f for f in bm.faces if not f[dl]], lambda f: 0)
        tmp = bm_object(body, "sight_tmp")
        rm = tmp.modifiers.new("remesh", "REMESH")
        rm.mode = "VOXEL"
        rm.voxel_size = voxel
        rm.adaptivity = 0.0
        dense = bmesh.new()
        dense.from_object(tmp, bpy.context.evaluated_depsgraph_get())
        bpy.data.objects.remove(tmp, do_unlink=True)
        bmesh.ops.triangulate(dense, faces=dense.faces)
        copy_into(high_bm, hp, hd, dense.faces, lambda f: 0)
        copy_into(high_bm, hp, hd, [f for f in bm.faces if f[dl]], lambda f: 1)
        print(TAG, "sight %-14s %-10s %5d triangles in LOD0, %6d in the high poly" % (
            part.get("name", part["type"]), part["type"], len(bm.faces), len(dense.faces)))
        dense.free()
        bm.free()
    high_bm.normal_update()
    bmesh.ops.recalc_face_normals(high_bm, faces=high_bm.faces)
    low.normal_update()
    for e in low.edges:
        e.smooth = not (len(e.link_faces) == 2 and e.calc_face_angle(0.0) > math.radians(35))
    for b in (low, high_bm):
        for f in b.faces:
            f.smooth = True
    return low, high_bm


def bm_object(bm, name):
    me_ = bpy.data.meshes.new(name)
    bm.to_mesh(me_)
    bm.free()
    o = bpy.data.objects.new(name, me_)
    bpy.context.collection.objects.link(o)
    return o


def join_into(target, other):
    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    other.select_set(True)
    bpy.context.view_layer.objects.active = target
    bpy.ops.object.join()


def rim_loops(edges):
    """Open edges walked into simple closed vertex loops (a rim that touches itself at a vertex is
    split there into its loops)."""
    left, loops = set(edges), []
    for e in edges:                          # in mesh order, so a build is repeatable
        if e not in left:
            continue
        left.discard(e)
        loop, pos, v = [e.verts[0]], {e.verts[0]: 0}, e.verts[1]
        while True:
            if v in pos:                     # closed a loop: cut it off, carry on from v
                i = pos[v]
                if len(loop) - i >= 3:
                    loops.append(loop[i:])
                for u in loop[i + 1:]:
                    del pos[u]
                loop = loop[:i + 1]
            else:
                pos[v] = len(loop)
                loop.append(v)
            e = next((g for g in loop[-1].link_edges if g in left), None)
            if e is None:
                break
            left.discard(e)
            v = e.other_vert(loop[-1])
    return loops


def close_cleared(bm, rim):
    """Close the holes the clear boxes leave. A clear box is larger than the part's own footprint, so
    without this the shell stays open round the part: the inside shows as black slots, the bake rays
    fall through the rim (a jagged dark tear) and wear and dirt read the open edge as a sharp ridge.
    Each hole is triangulated on the rim's best-fit plane (constrained Delaunay over a grid at the
    rim's own edge length, so the triangles are even and none folds), and the patch's height over
    that plane is relaxed with the rim fixed: a smooth membrane that carries on the surrounding
    surface. Only rims the clearing made are closed (rim: verts of the deleted faces). Returns
    (holes closed, patch triangles)."""
    from mathutils.geometry import delaunay_2d_cdt

    def open_edges():
        return [e for e in bm.edges if e.is_boundary and e.verts[0] in rim and e.verts[1] in rim]

    # Slivers left standing in the hole (a face with all its verts on the rim) go first: an edge
    # of theirs joins two rim verts, and a patch triangle could land on it (an edge with four faces).
    for _ in range(8):
        edges = open_edges()
        on_rim = {v for e in edges for v in e.verts}
        ears = {f for e in edges for f in e.link_faces if all(v in on_rim for v in f.verts)}
        if not ears:
            break
        bmesh.ops.delete(bm, geom=list(ears), context="FACES_ONLY")
        bmesh.ops.delete(bm, geom=[e for e in bm.edges if not e.link_faces], context="EDGES")
        bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
    edges = open_edges()
    if not edges:
        return 0, 0
    many = sum(1 for e in bm.edges if len(e.link_faces) > 2)        # the source's own, if any
    target = float(np.mean([e.calc_length() for e in edges]))
    holes, patch, groups = 0, [], []
    for loop in rim_loops(edges):
        P = np.array([u.co[:] for u in loop])
        c = P.mean(axis=0)
        ax = np.linalg.svd(P - c)[2]                         # in-plane axes, then the normal
        uv = (P - c) @ ax[:2].T
        if 0.5 * np.sum(uv[:, 0] * np.roll(uv[:, 1], -1) - np.roll(uv[:, 0], -1) * uv[:, 1]) < 0:
            loop, uv = loop[::-1], uv[::-1]
        # Grid points inside the rim, at least half a step clear of it.
        lo, hi = uv.min(axis=0), uv.max(axis=0)
        gu, gv = np.meshgrid(np.arange(lo[0] + target / 2, hi[0], target), np.arange(lo[1] + target / 2, hi[1], target))
        q = np.stack([gu.ravel(), gv.ravel()], axis=1)
        a_, b_ = uv, np.roll(uv, -1, axis=0)
        inside = np.zeros(len(q), dtype=bool)
        dmin = np.full(len(q), np.inf)
        for (ax_, ay_), (bx_, by_) in zip(a_, b_):
            if (ay_ > q[:, 1]).any() or (by_ > q[:, 1]).any():
                cross = ((ay_ > q[:, 1]) != (by_ > q[:, 1])) & (
                    q[:, 0] < ax_ + (q[:, 1] - ay_) * (bx_ - ax_) / ((by_ - ay_) or 1e-30))
                inside ^= cross
            d = np.array([bx_ - ax_, by_ - ay_])
            t = np.clip(((q - [ax_, ay_]) @ d) / max(d @ d, 1e-30), 0, 1)
            dmin = np.minimum(dmin, np.linalg.norm(q - ([ax_, ay_] + t[:, None] * d), axis=1))
        q = q[inside & (dmin > 0.5 * target)]
        n = len(loop)
        pts = [Vector(p_) for p_ in uv] + [Vector(p_) for p_ in q]
        out, _, tris_, orig, _, _ = delaunay_2d_cdt(pts, [], [list(range(n))], 1, target * 1e-3)
        vmap = []
        for k, o in enumerate(orig):
            if o and o[0] < n:
                vmap.append(loop[o[0]])
            else:
                w = out[k]
                vmap.append(bm.verts.new(Vector(c + w[0] * ax[0] + w[1] * ax[1])))
        free = [vm for vm, o in zip(vmap, orig) if not (o and o[0] < n)]
        grp = []
        for t in tris_:
            vs = [vmap[i] for i in t]
            if len(set(vs)) < 3:
                continue
            full = any(len(g.link_faces) >= 2 for g in (bm.edges.get((vs[i - 1], vs[i])) for i in range(3)) if g)
            if not full and bm.faces.get(vs) is None:
                grp.append(bm.faces.new(vs))
        patch += grp
        groups.append(grp)
        # Height over the plane: harmonic (each free vert the mean of its neighbours), rim fixed.
        if free:
            nv = ax[2]
            idx = {vm: i for i, vm in enumerate(vmap)}
            h = np.array([float(np.dot(np.array(vm.co[:]) - c, nv)) for vm in vmap])
            fi = np.array([idx[vm] for vm in free])
            nb = [[idx[g.other_vert(vm)] for g in vm.link_edges] for vm in free]
            deg = max(len(x) for x in nb)
            nbm = np.array([x + [x[0]] * (deg - len(x)) for x in nb])
            wts = np.array([[1.0] * len(x) + [0.0] * (deg - len(x)) for x in nb])
            for _ in range(2000):
                h[fi] = (h[nbm] * wts).sum(axis=1) / wts.sum(axis=1)
            for vm, hv in zip(free, h[fi]):
                vm.co = Vector(np.array(vm.co[:]) + nv * (hv - float(np.dot(np.array(vm.co[:]) - c, nv))))
        holes += 1
    # Whatever the plane could not take (a rim that folds over itself seen along the normal leaves
    # a small gap) is closed with a fan from its centre.
    rim = rim | {v for f in patch for v in f.verts}
    for loop in rim_loops(open_edges()):
        if len(set(loop)) == len(loop) and bm.faces.get(loop) is None:
            f = bm.faces.new(loop)
            grp = bmesh.ops.poke(bm, faces=[f], center_mode="MEAN")["faces"]
            patch += grp
            groups.append(grp)
    # The clear box cuts the generated walls through their triangles, so the rim is a sawtooth.
    # Relax the seam: the patch, the rim and two rings of the surrounding surface.
    seam = {v for f in patch for v in f.verts}
    for _ in range(2):
        seam |= {g.other_vert(v) for v in seam for g in v.link_edges}
    for _ in range(6):
        bmesh.ops.smooth_vert(bm, verts=list(seam), factor=0.5, use_axis_x=True, use_axis_y=True, use_axis_z=True)
    for f in patch:
        f.smooth = True
    # Wind each patch like the surface round it, in the order they were made (a fan's neighbours
    # include the patch it finishes). Not a recalc of the whole mesh: on a generated shell that
    # crosses itself its outward guess can turn a whole block inside out.
    for grp in groups:
        gset, agree = set(grp), 0
        for f in grp:
            for lp in f.loops:
                for g in lp.edge.link_faces:
                    if g not in gset:
                        other = next(l2 for l2 in g.loops if l2.edge is lp.edge)
                        agree += 1 if other.vert is not lp.vert else -1
        if agree < 0:
            bmesh.ops.reverse_faces(bm, faces=grp)
    bm.normal_update()
    bad = sum(1 for e in bm.edges if len(e.link_faces) > 2) - many + len(open_edges())
    if bad:
        print(TAG, "WARNING: closing the cleared holes left %d open or non-manifold edges" % bad)
    return holes, len(patch)


SIGHT_LOW_BM = None
if SIGHTS:
    clear = []
    for part in SIGHTS:
        boxes = part.get("clear") or []
        if boxes and not isinstance(boxes[0], (list, tuple)):
            boxes = [boxes]
        clear += [(b, part.get("clear_x")) for b in boxes]
        sight_landmark(part)
    if clear:
        nf0 = len(high.data.polygons)
        cen = np.empty(nf0 * 3, dtype=np.float64)
        high.data.polygons.foreach_get("center", cen)
        cmm = to_measure(cen.reshape(-1, 3)) * 1000.0
        kill = np.zeros(nf0, dtype=bool)
        for (y0, y1, z0, z1), xr in clear:
            m = (cmm[:, 1] >= y0) & (cmm[:, 1] <= y1) & (cmm[:, 2] >= z0) & (cmm[:, 2] <= z1)
            if xr:
                m &= (cmm[:, 0] >= xr[0]) & (cmm[:, 0] <= xr[1])
            kill |= m
        bm = bmesh.new()
        bm.from_mesh(high.data)
        bm.faces.ensure_lookup_table()
        gone = [bm.faces[i] for i in np.nonzero(kill)[0]]
        rim = {v for f in gone for v in f.verts}
        bmesh.ops.delete(bm, geom=gone, context="FACES_ONLY")
        bmesh.ops.delete(bm, geom=[e for e in bm.edges if not e.link_faces], context="EDGES")
        bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
        holes, patch = close_cleared(bm, rim)
        bm.to_mesh(high.data)
        bm.free()
        print(TAG, "sight kit: cleared %d generated faces, closed %d holes with %d patch triangles" % (
            int(kill.sum()), holes, patch))
    SIGHT_LOW_BM, hb = sight_meshes()
    join_into(high, bm_object(hb, "sights_high"))
    high.name = NAME + "_high"
    print(TAG, "sight kit: %d parts, %d triangles in LOD0, high poly now %d triangles; landmarks from parts %s" % (
        len(SIGHTS), len(SIGHT_LOW_BM.faces), tris(high), json.dumps(SIGHT_LM)))

# ----------------------------------------------------------------------------- shared review rig


def flip_parent(obj):
    """The mesh is mirrored for Unity; mirror it back for pictures so they show the real right side."""
    flip = bpy.data.objects.new("review_flip", None)
    bpy.context.collection.objects.link(flip)
    obj.parent = flip
    flip.scale = (-1, 1, 1)
    return flip


def review_world(strength=0.35, backdrop=(0.045, 0.046, 0.048)):
    world = bpy.data.worlds.new("review")
    world.use_nodes = True
    wn, wl = world.node_tree.nodes, world.node_tree.links
    bg = wn["Background"]
    env = wn.new("ShaderNodeTexEnvironment")
    env.image = bpy.data.images.load(os.path.join(bpy.utils.system_resource("DATAFILES"), "studiolights", "world", "studio.exr"))
    wl.new(env.outputs["Color"], bg.inputs["Color"])
    bg.inputs["Strength"].default_value = strength
    back = wn.new("ShaderNodeBackground")
    back.inputs["Color"].default_value = (*backdrop, 1)
    lp = wn.new("ShaderNodeLightPath")
    mix = wn.new("ShaderNodeMixShader")
    wl.new(lp.outputs["Is Camera Ray"], mix.inputs[0])
    wl.new(bg.outputs[0], mix.inputs[1])
    wl.new(back.outputs[0], mix.inputs[2])
    wl.new(mix.outputs[0], wn["World Output"].inputs["Surface"])
    scene.world = world


def look(cam, loc, target):
    cam.location = loc
    cam.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()


def area_light(loc, energy, size, target=(0, 0, 0)):
    d = bpy.data.lights.new("l", "AREA")
    d.energy = energy
    d.size = size
    o = bpy.data.objects.new("l", d)
    bpy.context.collection.objects.link(o)
    look(o, loc, target)
    return o


def new_camera(ortho=False):
    cd = bpy.data.cameras.new("cam")
    cd.lens = 55
    if ortho:
        cd.type = "ORTHO"
    cam = bpy.data.objects.new("cam", cd)
    bpy.context.collection.objects.link(cam)
    scene.camera = cam
    return cam


def extents(obj):
    co = get_co(obj.data)
    return co.min(axis=0), co.max(axis=0)


# ----------------------------------------------------------------------------- stage: measure

if STAGE == "measure":
    os.makedirs(MEASURE_DIR, exist_ok=True)
    clay = bpy.data.materials.new("clay")
    clay.use_nodes = True
    b = clay.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (0.55, 0.55, 0.55, 1)
    b.inputs["Roughness"].default_value = 0.55
    high.data.materials.append(clay)
    flip_parent(high)
    world = bpy.data.worlds.new("flat")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (1, 1, 1, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.55
    scene.world = world
    scene.view_settings.view_transform = "Standard"
    scene.render.film_transparent = True
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.cycles.samples = 24
    scene.cycles.use_denoising = True
    mn, mx = extents(high)
    cy, cz = (mn[1] + mx[1]) / 2, (mn[2] + mx[2]) / 2
    span = (mx[1] - mn[1]) + 0.06
    W = 3600
    ppm = W / span
    cam = new_camera(ortho=True)
    cam.data.ortho_scale = span
    sun = bpy.data.lights.new("s", "SUN")
    sun.energy = 3.0
    sun.angle = math.radians(8)
    so = bpy.data.objects.new("s", sun)
    bpy.context.collection.objects.link(so)
    sidecar = {"px_per_mm": ppm / 1000.0, "trigger_y_mm": trigger_y * 1000, "bore_z_mm": bore_z * 1000,
               "length_mm": float(ym.max() * 1000), "height_mm": float(zm.max() * 1000), "views": {}}
    for view in ("right", "left", "top"):
        if view == "top":
            Hm = (mx[0] - mn[0]) + 0.06
            cam.location = (0, cy, 2)
            # Looking down -z, a turn of +90 degrees about z puts the camera's right on +y (muzzle to
            # the right) and its up on -x of the mirrored-back weapon (the weapon's left at the top).
            cam.rotation_euler = (0, 0, math.radians(90))
            look(so, (0.3, cy - 0.4, 2), (0, cy, 0))
            origin = (W / 2 - (cy + trigger_y) * ppm, None)     # pixel x of measure y = 0
        else:
            Hm = (mx[2] - mn[2]) + 0.06
            sx = 1.0 if view == "right" else -1.0
            look(cam, (2 * sx, cy, cz), (0, cy, cz))
            look(so, (2 * sx, cy - 0.5 * sx, cz + 1.2), (0, cy, cz))
        H = int(round(Hm * ppm))
        scene.render.resolution_x, scene.render.resolution_y = W, H
        path = os.path.join(MEASURE_DIR, "%s_%s.png" % (NAME, view))
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        # Pixel of the measure-frame origin (y = 0 at the butt, z = 0 at the lowest point) and the axis directions.
        if view == "top":
            sidecar["views"][view] = {"image": os.path.basename(path), "size": [W, H],
                                      "y0_px": W / 2 - (cy + trigger_y) * ppm, "x0_px": H / 2, "y_dir": 1, "x_down": 1,
                                      "top_v2": 1}    # sheets without this were rendered turned a half turn
        else:
            sx = 1 if view == "right" else -1
            sidecar["views"][view] = {"image": os.path.basename(path), "size": [W, H],
                                      "y0_px": W / 2 - sx * (cy + trigger_y) * ppm,
                                      "z0_px": H / 2 + (cz + bore_z - BORE_OVER_ORIGIN) * ppm, "y_dir": sx}
    with open(os.path.join(MEASURE_DIR, NAME + "_measure.json"), "w") as f:
        json.dump(sidecar, f, indent=2)
    print(TAG, "measure sheets in", MEASURE_DIR)
    sys.exit(0)

# ----------------------------------------------------------------------------- finishes by region

os.makedirs(OUT_DIR, exist_ok=True)
os.makedirs(REVIEW_DIR, exist_ok=True)

PALETTE = {
    # base colour (linear), roughness, bare-metal colour on worn edges (None: no metal under it),
    # how far wear can go (0..1), metallic of the finish itself.
    # Coated metal is dielectric (DECISIONS 70): manganese phosphate, type III hard anodising and
    # dry-film paint are coatings with F0 about 0.04, so they are metallic 0 with a dark base colour
    # and part from the polymer by roughness instead (coated 0.50 to 0.55, polymer 0.70). At metallic
    # 0.95 and F0 0.2 (entry 68) tops reflected about twice what they should at grazing angles, and
    # URP Lit's grazing term (smoothness + reflectivity, about 1 for a metal) made the fallback chalky.
    # Blued steel and bare steel stay metal: blued at metallic 1 with F0 about 0.09, near neutral
    # (black oxide and nitride reflect little; at 0.14 a blued top at a grazing angle mirrored the
    # room like a bronze plate, DECISIONS 71).
    # Worn edges still go to bare metal (metallic 1) where the coating is worn through.
    "anod": ((0.038, 0.039, 0.040), 0.50, (0.36, 0.37, 0.38), 0.75, 0.0),    # type III hard-coat anodised aluminium
    "anod_dark": ((0.026, 0.027, 0.028), 0.52, (0.34, 0.35, 0.36), 0.65, 0.0),
    "steel": ((0.033, 0.032, 0.031), 0.55, (0.40, 0.40, 0.40), 0.70, 0.0),   # manganese phosphate (parkerised) steel
    "blued": ((0.088, 0.090, 0.097), 0.53, (0.34, 0.34, 0.35), 0.60, 1.0),   # blued, nitrided or Bruniton: satin
    "bare": ((0.45, 0.45, 0.46), 0.32, (0.52, 0.52, 0.53), 0.30, 1.0),       # bolt carrier, chromed or polished steel
    "mag": ((0.045, 0.048, 0.047), 0.50, (0.34, 0.35, 0.36), 0.85, 0.0),     # aluminium magazine, dry-film grey
    "polymer": ((0.020, 0.020, 0.021), 0.70, None, 0.0, 0.0),                # glass-filled nylon furniture
    "polymer_tan": ((0.23, 0.17, 0.10), 0.72, None, 0.0, 0.0),
    "rubber": ((0.026, 0.026, 0.026), 0.88, None, 0.0, 0.0),
    "wood": ((0.120, 0.048, 0.018), 0.64, None, 0.0, 0.0),                   # oiled walnut
    "dot": ((0.80, 0.80, 0.76), 0.70, None, 0.0, 0.0),                       # sight dots: matte off-white paint
}
METAL_BARE = {"bare"}        # finishes that are bare metal to begin with


def in_poly(y, z, poly):
    inside = np.zeros(len(y), dtype=bool)
    n = len(poly)
    for i in range(n):
        y0, z0 = poly[i]
        y1, z1 = poly[(i + 1) % n]
        if z0 == z1:
            continue
        hit = ((z0 > z) != (z1 > z)) & (y < (y1 - y0) * (z - z0) / (z1 - z0) + y0)
        inside ^= hit
    return inside


me = high.data
nf = len(me.polygons)
centre = np.empty(nf * 3, dtype=np.float64)
me.polygons.foreach_get("center", centre)
cm = to_measure(centre.reshape(-1, 3)) * 1000.0            # mm, measure frame
cats = [CFG.get("default_material", "anod")]
face_cat = np.zeros(nf, dtype=np.int32)
face_wear = np.full(nf, float(CFG.get("default_wear", 1.0)))
face_checker = np.zeros(nf)
face_detail = np.zeros(nf)
todo = np.ones(nf, dtype=bool)


def face_int(name):
    out = np.zeros(nf, dtype=np.int32)
    a = me.attributes.get(name)
    if a is not None:
        a.data.foreach_get("value", out)
    return out


# Sight parts are regions of their own and come first: steel unless the part says otherwise, dots
# matte off-white and never worn, and the view importance at its highest.
sight_face = face_int("sight_part")
sight_dot = face_int("sight_dot")
for k, part in enumerate(SIGHTS):
    for dot in (0, 1):
        m = (sight_face == k + 1) & (sight_dot == dot)
        if not m.any():
            continue
        mat = "dot" if dot else part.get("material", "steel")
        if mat not in cats:
            cats.append(mat)
        face_cat[m] = cats.index(mat)
        face_wear[m] = 0.0 if dot else float(part.get("wear", 0.5))
        face_detail[m] = 1.0
        todo &= ~m
        print(TAG, "region %-16s %-10s %6d faces" % ("sight:" + part.get("name", part["type"]), mat, int(m.sum())))
for reg in CFG.get("regions", []):
    if "box" in reg:
        y0, y1, z0, z1 = reg["box"]
        poly = [[y0, z0], [y1, z0], [y1, z1], [y0, z1]]
    else:
        poly = reg["poly"]
    m = in_poly(cm[:, 1], cm[:, 2], poly) & todo
    if "x" in reg:
        m &= (cm[:, 0] >= reg["x"][0]) & (cm[:, 0] <= reg["x"][1])
    if reg["material"] not in cats:
        cats.append(reg["material"])
    face_cat[m] = cats.index(reg["material"])
    face_wear[m] = float(reg.get("wear", 1.0))
    face_checker[m] = 1.0 if reg.get("checker") else 0.0
    face_detail[m] = float(reg.get("detail", 0.0))
    todo &= ~m
    print(TAG, "region %-16s %-10s %6d faces" % (reg["name"], reg["material"], int(m.sum())))
me.polygons.foreach_set("material_index", face_cat)

tri_v = np.empty(nf * 3, dtype=np.int32)
me.polygons.foreach_get("vertices", tri_v)
tri_v = tri_v.reshape(-1, 3)
co = get_co(me)
nv = len(co)


def face_to_point(values):
    out = np.zeros(nv)
    for k in range(3):
        np.maximum.at(out, tri_v[:, k], values)
    return out


def point_attr(name, values):
    a = me.attributes.get(name) or me.attributes.new(name, "FLOAT", "POINT")
    a.data.foreach_set("value", np.ascontiguousarray(values, dtype=np.float32))


point_attr("wear_boost", face_to_point(face_wear))
point_attr("checker", face_to_point(face_checker))

# Curvature, the way a baker's curvature map does it: signed, convex positive, at two scales.
# Fine drives the bright line on a worn edge, broad drives the rubbed zone around it and, negative,
# the dirt that sits in recesses.
fn = np.cross(co[tri_v[:, 1]] - co[tri_v[:, 0]], co[tri_v[:, 2]] - co[tri_v[:, 0]])
vn = np.zeros((nv, 3))
for k in range(3):
    np.add.at(vn, tri_v[:, k], fn)
vn /= np.linalg.norm(vn, axis=1, keepdims=True) + 1e-12
e = np.concatenate([tri_v[:, [0, 1]], tri_v[:, [1, 2]], tri_v[:, [2, 0]]])
e = np.concatenate([e, e[:, ::-1]])                          # both directions; duplicates only reweight evenly
deg = np.bincount(e[:, 0], minlength=nv).astype(np.float64)


def neighbour_mean(values):
    if values.ndim == 1:
        return np.bincount(e[:, 0], weights=values[e[:, 1]], minlength=nv) / np.maximum(deg, 1)
    return np.stack([neighbour_mean(values[:, k]) for k in range(values.shape[1])], axis=1)


def diffuse(values, radius, lazy=0.0):
    """Neighbour averaging until the spread (RMS) reaches `radius` metres, whatever the mesh density."""
    steps = max(1, int(round((radius / edge_len) ** 2 / (1.0 - lazy))))
    for _ in range(steps):
        values = lazy * values + (1.0 - lazy) * neighbour_mean(values)
    return values


edge_len = float(np.linalg.norm(co[e[:, 0]] - co[e[:, 1]], axis=1).mean())
curv = -np.einsum("ij,ij->i", vn, neighbour_mean(co) - co) / edge_len
fine = diffuse(curv, M(CFG.get("wear_fine_mm", 1.9)), lazy=0.5)
broad = diffuse(fine, M(CFG.get("wear_broad_mm", 5.9)))
scale_f = float(np.percentile(np.abs(fine), 97)) + 1e-9
scale_b = float(np.percentile(np.abs(broad), 97)) + 1e-9
point_attr("curv_fine", np.clip(fine / scale_f, -1, 1))
point_attr("curv_broad", np.clip(broad / scale_b, -1, 1))
print(TAG, "curvature: mean edge %.2f mm, fine p97 %.3f, broad p97 %.3f" % (edge_len * 1000, scale_f, scale_b))

# ----------------------------------------------------------------------------- materials (procedural, baked)

WEAR = float(CFG.get("wear_amount", 1.0))
# Bare metal on worn edges, as a share of the full effect. At 1.0 every edge of a parkerised or
# anodised part read as chrome trim; real service wear is a dark part with a faint rub on the
# edges the hands and the holster reach, which "wear" above 1 in a region still brings out.
EDGE_WEAR = float(CFG.get("edge_wear", 0.55))


def make_material(cat):
    base, rough, bare, wear_max, finish_metal = PALETTE[cat]
    m = bpy.data.materials.new("%s_%s" % (NAME, cat))
    m.use_nodes = True
    nt = m.node_tree
    n, l = nt.nodes, nt.links
    n.clear()
    out = n.new("ShaderNodeOutputMaterial")
    bsdf = n.new("ShaderNodeBsdfPrincipled")
    emit = n.new("ShaderNodeEmission")
    emit.name = "BAKE_EMIT"
    # Base colour is baked from emission too: Cycles' diffuse colour pass is base x (1 - metallic),
    # which baked every metallic texel near black.
    emit_col = n.new("ShaderNodeEmission")
    emit_col.name = "BAKE_COLOR"
    if cat == "dot":
        # Paint dots: flat colour, no wear, no dust (they are a few pixels and must read white).
        bsdf.inputs["Base Color"].default_value = (*base, 1)
        bsdf.inputs["Roughness"].default_value = rough
        bsdf.inputs["Metallic"].default_value = 0.0
        emit.inputs["Color"].default_value = (0, 0, 0, 1)
        emit_col.inputs["Color"].default_value = (*base, 1)
        l.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
        return m
    tex = n.new("ShaderNodeTexCoord")
    geo = n.new("ShaderNodeNewGeometry")

    def attr(name):
        a = n.new("ShaderNodeAttribute")
        a.attribute_type = "GEOMETRY"
        a.attribute_name = name
        return a.outputs["Fac"]

    def noise(scale, detail=2.0, roughness=0.5, vector=None):
        t = n.new("ShaderNodeTexNoise")
        t.inputs["Scale"].default_value = scale
        t.inputs["Detail"].default_value = detail
        t.inputs["Roughness"].default_value = roughness
        l.new(vector or tex.outputs["Object"], t.inputs["Vector"])
        return t.outputs["Fac"]

    def ramp(value, lo, hi, to_lo=0.0, to_hi=1.0):
        r = n.new("ShaderNodeMapRange")
        r.interpolation_type = "SMOOTHSTEP" if lo < hi else "LINEAR"
        r.inputs["From Min"].default_value = lo
        r.inputs["From Max"].default_value = hi
        r.inputs["To Min"].default_value = to_lo
        r.inputs["To Max"].default_value = to_hi
        l.new(value, r.inputs["Value"])
        return r.outputs["Result"]

    def math2(op, a, b, clamp=False):
        x = n.new("ShaderNodeMath")
        x.operation = op
        x.use_clamp = clamp
        for sock, v in ((x.inputs[0], a), (x.inputs[1], b)):
            if isinstance(v, (int, float)):
                sock.default_value = v
            else:
                l.new(v, sock)
        return x.outputs[0]

    def mix_colour(fac, a, b, blend="MIX"):
        x = n.new("ShaderNodeMix")
        x.data_type = "RGBA"
        x.blend_type = blend
        for sock, v in ((x.inputs["Factor"], fac), (x.inputs[6], a), (x.inputs[7], b)):
            if isinstance(v, (int, float)):
                sock.default_value = v
            elif isinstance(v, tuple):
                sock.default_value = (*v, 1)
            else:
                l.new(v, sock)
        return x.outputs[2]

    def mix_value(fac, a, b):
        x = n.new("ShaderNodeMix")
        x.data_type = "FLOAT"
        for sock, v in ((x.inputs["Factor"], fac), (x.inputs[2], a), (x.inputs[3], b)):
            if isinstance(v, (int, float)):
                sock.default_value = v
            else:
                l.new(v, sock)
        return x.outputs[0]

    cf, cb, boost = attr("curv_fine"), attr("curv_broad"), attr("wear_boost")

    # Where the weapon is handled: a low-frequency gate keeps most edges clean.
    gate = ramp(noise(5.0, 2.0), 0.40, 0.62)
    amount = math2("MULTIPLY", math2("MULTIPLY", gate, boost), WEAR, clamp=True)
    # Sharp line on convex edges, broken up so it never reads as an outline.
    line = math2("MULTIPLY", ramp(cf, 0.45, 0.85), ramp(noise(90.0, 6.0, 0.6), 0.42, 0.60))
    # Rubbed zone around edges and on proud surfaces.
    rub = math2("MULTIPLY", ramp(cb, 0.25, 0.9), ramp(noise(26.0, 5.0, 0.6), 0.35, 0.70))
    # Fine scratches: stretched noise, thresholded, along the weapon.
    mp = n.new("ShaderNodeMapping")
    mp.inputs["Scale"].default_value = (520.0, 38.0, 520.0)
    mp.inputs["Rotation"].default_value = (0.35, 0.15, 0.6)
    l.new(tex.outputs["Object"], mp.inputs["Vector"])
    scratch = ramp(noise(1.0, 2.0, 0.5, mp.outputs["Vector"]), 0.78, 0.81, 0.0, 0.25)

    wear_line = math2("MULTIPLY", line, amount, clamp=True)
    wear_rub = math2("MULTIPLY", rub, amount, clamp=True)
    wear_metal = math2("MULTIPLY", math2("MAXIMUM", wear_line, math2("MULTIPLY", scratch, amount)),
                       wear_max * (1.0 if cat in METAL_BARE else EDGE_WEAR), clamp=True)

    # Recesses: occlusion and concave curvature. Dry dust and lint, a touch lighter and matte.
    ao = n.new("ShaderNodeAmbientOcclusion")
    ao.inputs["Distance"].default_value = 0.012
    ao.samples = 8
    cavity = math2("MAXIMUM", ramp(ao.outputs["AO"], 0.9, 0.4), ramp(cb, -0.25, -0.9))
    nsep = n.new("ShaderNodeSeparateXYZ")
    l.new(geo.outputs["Normal"], nsep.inputs[0])
    up = ramp(nsep.outputs["Z"], 0.15, 0.9, 0.2, 1.0)
    # Oiled wood does not hold a dust film on its upper faces (it read pale grey-pink at grazing
    # angles); it only collects dirt in the recesses.
    dust = math2("MULTIPLY", math2("MAXIMUM", math2("MULTIPLY", cavity, 0.9),
                                   math2("MULTIPLY", ramp(noise(34.0, 9.0, 0.6), 0.50, 0.74), up)),
                 0.35 if cat == "wood" else 1.0, clamp=True)

    # Colour: base, large soft mottling so a flat is never one value, recess darkening, dust, wear.
    mottle = noise(4.0, 3.0)
    col = n.new("ShaderNodeVectorMath")
    col.operation = "SCALE"
    col.inputs[0].default_value = base
    l.new(ramp(mottle, 0.3, 0.7, 0.82, 1.16), col.inputs["Scale"])
    c = mix_colour(math2("MULTIPLY", cavity, 0.55), col.outputs["Vector"], (0.5, 0.49, 0.47), "MULTIPLY")
    c = mix_colour(math2("MULTIPLY", dust, 0.20), c, (0.045, 0.028, 0.016) if cat == "wood" else (0.105, 0.10, 0.09))
    rough_v = math2("ADD", rough, ramp(noise(18.0, 8.0, 0.65), 0.0, 1.0, -0.16, 0.10), clamp=True)
    rough_v = math2("ADD", rough_v, ramp(mottle, 0.0, 1.0, -0.07, 0.07), clamp=True)
    # Handling polish: smoother where it is rubbed, on every finish.
    # (wood barely: a polished sheen on oiled walnut reads as a grey film at grazing angles)
    rough_v = math2("SUBTRACT", rough_v, math2("MULTIPLY", wear_rub, 0.04 if cat == "wood" else 0.16), clamp=True)
    rough_v = math2("ADD", rough_v, math2("MULTIPLY", dust, 0.16), clamp=True)

    if bare is not None:
        # Thinning finish first (lighter, same dielectric), bare metal only where it is worn through.
        c = mix_colour(math2("MULTIPLY", wear_rub, 0.35 * (1.0 if cat in METAL_BARE else EDGE_WEAR)), c,
                       tuple(0.5 * (a + b) for a, b in zip(base, bare)))
        c = mix_colour(wear_metal, c, bare)
        if cat in METAL_BARE:
            metal = None
        else:
            # The finish's own metallic, rising to bare metal where it is worn through, and a little
            # less under the dust film (dust is mixed into the colour at 0.2 x dust above). At most a
            # tenth less, so a metal stays at 0.9 or more: in between, URP gives the metal's light base
            # colour to the diffuse and dusty metal came out lighter than the polymer.
            metal = math2("MAXIMUM", ramp(wear_metal, 0.45 * EDGE_WEAR, 0.9 * EDGE_WEAR), finish_metal)
            metal = math2("MULTIPLY", metal, math2("SUBTRACT", 1.0, math2("MULTIPLY", dust, 0.10)), clamp=True)
        rough_v = mix_value(wear_metal, rough_v, 0.40)
    else:
        # Polymer and rubber burnish instead: a little lighter on the edges.
        c = mix_colour(math2("MULTIPLY", wear_line, 0.5), c, tuple(min(1.0, v * 2.6 + 0.01) for v in base))
        metal = None
        if cat.startswith("polymer"):
            st = n.new("ShaderNodeTexVoronoi")
            st.inputs["Scale"].default_value = 900.0
            l.new(tex.outputs["Object"], st.inputs["Vector"])
            bump = n.new("ShaderNodeBump")
            bump.inputs["Strength"].default_value = 0.22
            bump.inputs["Distance"].default_value = 0.0002
            l.new(st.outputs["Distance"], bump.inputs["Height"])
            waves = []
            for vz in (1.0, -1.0):
                d = n.new("ShaderNodeVectorMath")
                d.operation = "DOT_PRODUCT"
                d.inputs[1].default_value = (0.0, 0.7071, 0.7071 * vz)
                l.new(tex.outputs["Object"], d.inputs[0])
                waves.append(math2("SINE", math2("MULTIPLY", d.outputs["Value"], 2 * math.pi / 0.0018), 0.0))
            bump2 = n.new("ShaderNodeBump")
            bump2.inputs["Strength"].default_value = 1.0
            bump2.inputs["Distance"].default_value = 0.0005
            l.new(math2("MULTIPLY", math2("MINIMUM", waves[0], waves[1]), attr("checker")), bump2.inputs["Height"])
            l.new(bump.outputs["Normal"], bump2.inputs["Normal"])
            l.new(bump2.outputs["Normal"], bsdf.inputs["Normal"])
        if cat == "wood":
            # Grain runs along the weapon (y). On faces across it (the butt, the ends of the forend)
            # the stretched noise turned into speckle, so the streaks fade out there to a slightly
            # darker even end-grain tone.
            grain = n.new("ShaderNodeMapping")
            grain.inputs["Scale"].default_value = (60.0, 3.0, 60.0)
            l.new(tex.outputs["Object"], grain.inputs["Vector"])
            sep = n.new("ShaderNodeSeparateXYZ")
            l.new(geo.outputs["Normal"], sep.inputs[0])
            side_grain = ramp(math2("ABSOLUTE", sep.outputs["Y"], 0.0), 0.45, 0.85, 1.0, 0.0)
            streak = math2("MULTIPLY", ramp(noise(8.0, 6.0, 0.6, grain.outputs["Vector"]), 0.35, 0.7), side_grain)
            c = mix_colour(streak, c, tuple(v * 0.5 for v in base))
            c = mix_colour(math2("SUBTRACT", 1.0, side_grain), c, tuple(v * 0.8 for v in base))

    if metal is None:
        mv = n.new("ShaderNodeValue")
        mv.outputs[0].default_value = finish_metal
        metal = mv.outputs[0]
    l.new(c, bsdf.inputs["Base Color"])
    l.new(metal, bsdf.inputs["Metallic"])
    l.new(rough_v, bsdf.inputs["Roughness"])
    l.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    l.new(metal, emit.inputs["Color"])      # the metallic bake reads emission
    l.new(c, emit_col.inputs["Color"])      # and so does the base colour bake
    return m


MATS = [make_material(c) for c in cats]
for m in MATS:
    me.materials.append(m)

# ----------------------------------------------------------------------------- low poly: decimate, unwrap


def duplicate(obj, name):
    d = obj.copy()
    d.data = obj.data.copy()
    d.name = name
    bpy.context.collection.objects.link(d)
    return d


def apply_modifier(obj, mod):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.modifier_apply(modifier=mod.name)


# Where the game holds the weapon, in camera space: position in metres, Unity euler angles in degrees
# (pitch, yaw, roll). The view-model camera is a landscape phone (fp_camera: 30 degrees top to
# bottom, 60 across on 19.5:9), so the hip pose brings the weapon up from the lower right corner,
# turned and leaned a little inwards, and the aim pose centres the weapon with the rear sight well
# ahead of the eye.
LM = dict(CFG.get("landmarks", {}))
for key, p in SIGHT_LM.items():
    if key not in LM:
        LM[key] = p
    elif abs(LM[key][-1] - p[-1]) > 1.0 or abs(LM[key][-2] - p[-2]) > 1.0:
        print(TAG, "WARNING: landmark %s %s is more than 1 mm from the sight part's %s" % (key, LM[key], p))
WEAPON_CLASS = fp_camera.weapon_class(CFG)
HIP, HIP_ROT = fp_camera.hip_for(CFG)


def lm(name, x=0.0):
    p = LM[name]
    return from_measure_mm(p[0] if len(p) == 3 else x, p[-2], p[-1])


def unity(v):
    return [round(-v.x, 4), round(v.z, 4), round(v.y, 4)]


def unity_rot(euler):
    """Quaternion.Euler(pitch, yaw, roll) as a matrix on Unity coordinates: about z, then x, then y."""
    ex, ey, ez = (math.radians(v) for v in euler)
    rx = np.array([[1, 0, 0], [0, math.cos(ex), -math.sin(ex)], [0, math.sin(ex), math.cos(ex)]])
    ry = np.array([[math.cos(ey), 0, math.sin(ey)], [0, 1, 0], [-math.sin(ey), 0, math.cos(ey)]])
    rz = np.array([[math.cos(ez), -math.sin(ez), 0], [math.sin(ez), math.cos(ez), 0], [0, 0, 1]])
    return ry @ rx @ rz


# Aim pose. Shots and multiplayer hit rays go along the camera's centre ray (the crosshair), so the
# aimed sight line must be that ray: the rear sight sits on the eye line at eye_relief_mm and the
# weapon is pitched (aimRot) by the sight line's own pitch, so the line from the rear sight to the
# front sight runs straight down the screen centre. The front tip then sits in the middle of the
# aperture (level with the notch top) and both on the crosshair. aim_drop_mm (default 0) puts the
# rear sight under the eye line and tilts the sight line up through the eye to match; the sight
# picture then sits under the crosshair and a player who aims with the sights misses high, so no
# weapon sets it (DECISIONS 62). Positive pitch is nose down (Unity: +x turns +z towards -y).
# The pitch is on by default only for weapons with a sight kit: older configs tuned their landmarks
# (stand-ins for missing leaves, notch bottoms, drum tops) for a pose parallel to the bore, and keep
# it unless they set "aim_pitch": true (re-measure rear_sight as the aperture centre or notch top
# first).
AIM_PITCH = bool(CFG.get("aim_pitch", bool(SIGHT_LM)))
AIM, AIM_ROT = None, [0.0, 0.0, 0.0]
if "rear_sight" in LM:
    rear = lm("rear_sight")
    drop, relief = M(float(CFG.get("aim_drop_mm", 0.0))), M(float(CFG.get("eye_relief_mm", 260.0)))
    if AIM_PITCH and "front_sight" in LM:
        front = lm("front_sight")
        pitch = math.atan2(front.z - rear.z, front.y - rear.y) + math.atan2(drop, relief)
        AIM_ROT = [round(math.degrees(pitch), 3), 0.0, 0.0]
    aim = np.array([0.0, -drop, relief]) - unity_rot(AIM_ROT) @ np.array(unity(rear))
    AIM = [round(float(v), 4) for v in aim]
VIEW_HALF_V = fp_camera.half_v()
VIEW_HALF_H = fp_camera.half_h()


def seen(points, normals, position, euler):
    """0..1 for each point: how much one game camera cares about it. Facing the eye or on the
    silhouette, inside the frame with a margin, and near: a rear sight at 20 cm matters more than a
    muzzle at 70. Points and normals are in working coordinates (x mirrored, y forward, z up)."""
    r = unity_rot(euler)
    cam = np.stack([-points[:, 0], points[:, 2], points[:, 1]], axis=1) @ r.T + np.array(position)
    ncam = np.stack([-normals[:, 0], normals[:, 2], normals[:, 1]], axis=1) @ r.T
    dist = np.linalg.norm(cam, axis=1) + 1e-9
    facing = np.clip(-(ncam * cam).sum(1) / dist * 2.5 + 0.6, 0.0, 1.0)
    depth = np.maximum(cam[:, 2], 1e-6)
    inside = (cam[:, 2] > 0.02) & (np.abs(cam[:, 0]) / depth < VIEW_HALF_H * 1.25) & (np.abs(cam[:, 1]) / depth < VIEW_HALF_V * 1.15)
    return facing * np.clip(0.30 / dist, 0.0, 1.0) * inside


def importance(points, normals):
    out = seen(points, normals, HIP, HIP_ROT)
    if AIM is not None:
        out = np.maximum(out, seen(points, normals, AIM, AIM_ROT))
    return out


# A first-person weapon is looked at from behind and above, from 20 to 70 cm. Fifteen thousand
# triangles spread evenly leave the rear sight a lump and spend most of the budget on the far side
# and the underside, so the decimator is told where the player looks: a vertex group whose weight
# falls as the importance rises (weight 0 would freeze a vertex, so it stops at 0.1).
if DETAIL_FACTOR > 0:
    imp = np.maximum(diffuse(importance(co, vn), M(4.0), lazy=0.5), face_to_point(face_detail))
    vg = high.vertex_groups.new(name="decimate")
    level = np.round(np.clip(imp, 0.0, 1.0) * 9.0).astype(np.int32)
    for k in range(10):
        ids = np.nonzero(level == k)[0]
        if len(ids):
            vg.add(ids.tolist(), 1.0 - 0.1 * k, "REPLACE")
    print(TAG, "view importance: %.1f%% of vertices above 0.5" % (100.0 * float((imp > 0.5).mean())))

low = duplicate(high, NAME + "_LOD0")
budget = TARGET_TRIS
if SIGHT_LOW_BM is not None:
    # The dense sight parts leave; their clean low versions come back after decimation.
    bm = bmesh.new()
    bm.from_mesh(low.data)
    lay = bm.faces.layers.int["sight_part"]
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if f[lay]], context="FACES_ONLY")
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
    bm.to_mesh(low.data)
    bm.free()
    budget -= len(SIGHT_LOW_BM.faces)
ratio = budget / tris(low)
for attempt in range(4):
    dm = low.modifiers.new("dec", "DECIMATE")
    dm.ratio = ratio if attempt == 0 else budget / tris(low) * 0.995
    dm.use_collapse_triangulate = True
    if DETAIL_FACTOR > 0:
        dm.vertex_group = "decimate"
        dm.vertex_group_factor = DETAIL_FACTOR
    apply_modifier(low, dm)
    bm = bmesh.new()
    bm.from_mesh(low.data)
    bmesh.ops.dissolve_degenerate(bm, edges=bm.edges, dist=1e-6)
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
    bmesh.ops.triangulate(bm, faces=bm.faces)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(low.data)
    bm.free()
    if tris(low) <= budget + 150:
        break
low.vertex_groups.clear()
if SIGHT_LOW_BM is not None:
    join_into(low, bm_object(SIGHT_LOW_BM, "sights_low"))
    low.name = NAME + "_LOD0"
print(TAG, "LOD0 triangles:", tris(low), "vertices:", len(low.data.vertices))
assert tris(low) <= 15000, "LOD0 over the 15k triangle budget"
assert signed_volume(low.data) > 0


def density_report(me):
    """Triangles per square centimetre where the player looks and where they do not."""
    c = get_co(me)
    idx = np.empty(len(me.loops), dtype=np.int32)
    me.loops.foreach_get("vertex_index", idx)
    t = idx.reshape(-1, 3)
    cross = np.cross(c[t[:, 1]] - c[t[:, 0]], c[t[:, 2]] - c[t[:, 0]])
    area = np.linalg.norm(cross, axis=1) / 2
    n = cross / (np.linalg.norm(cross, axis=1, keepdims=True) + 1e-12)
    i = importance(c[t].mean(1), n)
    hot, cold = i > 0.5, i < 0.1
    return (hot.sum() / max(area[hot].sum(), 1e-9) / 1e4, cold.sum() / max(area[cold].sum(), 1e-9) / 1e4,
            100.0 * area[hot].sum() / area.sum())


d_hot, d_cold, hot_area = density_report(low.data)
print(TAG, "triangles per cm2: %.2f where the player looks (%.0f%% of the surface), %.2f elsewhere" % (d_hot, hot_area, d_cold))

import xatlas  # noqa: E402  (pip install xatlas into Blender's Python)

lme = low.data
for a in ("wear_boost", "checker", "curv_fine", "curv_broad"):
    if lme.attributes.get(a):
        lme.attributes.remove(lme.attributes[a])
lco = get_co(lme).astype(np.float32)
loops = np.empty(len(lme.loops), dtype=np.int32)
lme.loops.foreach_get("vertex_index", loops)
faces = loops.reshape(-1, 3).astype(np.uint32)
atlas = xatlas.Atlas()
atlas.add_mesh(lco, faces)
chart_opt = xatlas.ChartOptions()
chart_opt.max_cost = float(CFG.get("uv_chart_cost", 2.0))
pack_opt = xatlas.PackOptions()
pack_opt.resolution = SIZE
pack_opt.padding = max(2, SIZE // 256)
pack_opt.bruteForce = True
pack_opt.create_image = False
atlas.generate(chart_options=chart_opt, pack_options=pack_opt)
vmap, idx, uvs = atlas[0]
assert np.array_equal(vmap[idx], faces), "xatlas changed the face order"
for uv in list(lme.uv_layers):
    lme.uv_layers.remove(uv)
uvl = lme.uv_layers.new(name="UVMap")
uvl.data.foreach_set("uv", np.ascontiguousarray(uvs[idx.ravel()], dtype=np.float32).ravel())
print(TAG, "UV atlas: %d charts, %.1f%% of the texture used" % (atlas.chart_count, atlas.utilization * 100))

# Hard edges only where the unwrap already cut: a hard edge inside a UV island cannot hold a baked normal.
bm = bmesh.new()
bm.from_mesh(lme)
uvlay = bm.loops.layers.uv.active
splay = bm.faces.layers.int.get("sight_part")
sharp = 0
for edge in bm.edges:
    edge.smooth = True
    if len(edge.link_faces) != 2:
        continue
    if splay is not None and all(f[splay] for f in edge.link_faces) and edge.calc_face_angle(0.0) > math.radians(35):
        edge.smooth = False          # the sight parts keep their machined edges
        sharp += 1
        continue
    lo = {}
    for face in edge.link_faces:
        for loop in face.loops:
            if loop.vert in edge.verts:
                lo.setdefault(loop.vert.index, []).append(tuple(round(c, 6) for c in loop[uvlay].uv))
    seam = any(len(set(v)) > 1 for v in lo.values())
    if seam and edge.calc_face_angle(0.0) > math.radians(38):
        edge.smooth = False
        sharp += 1
for face in bm.faces:
    face.smooth = True
bm.to_mesh(lme)
bm.free()
for a in ("sight_part", "sight_dot"):
    if lme.attributes.get(a):
        lme.attributes.remove(lme.attributes[a])
print(TAG, "hard edges on UV seams and sight parts:", sharp)
wnm = low.modifiers.new("wn", "WEIGHTED_NORMAL")
wnm.keep_sharp = True
apply_modifier(low, wnm)

# ----------------------------------------------------------------------------- bake

target_mat = bpy.data.materials.new(NAME + "_bake_target")
target_mat.use_nodes = True
target_node = target_mat.node_tree.nodes.new("ShaderNodeTexImage")
target_mat.node_tree.nodes.active = target_node
low.data.materials.clear()
low.data.materials.append(target_mat)
low.data.polygons.foreach_set("material_index", [0] * len(low.data.polygons))


def new_image(name, color_space, fill=(0, 0, 0, 1)):
    img = bpy.data.images.new(name, SIZE, SIZE, alpha=False, float_buffer=False)
    img.generated_color = fill
    img.colorspace_settings.name = color_space
    return img


def output_emission(node):
    """Route each material's output through its emission node `node` (BAKE_EMIT: metallic,
    BAKE_COLOR: base colour) for an EMIT bake, or back to the BSDF when `node` is None."""
    for mat in MATS:
        nt = mat.node_tree
        out = next(x for x in nt.nodes if x.type == "OUTPUT_MATERIAL")
        srcn = nt.nodes[node].outputs[0] if node else next(x for x in nt.nodes if x.type == "BSDF_PRINCIPLED").outputs[0]
        nt.links.new(srcn, out.inputs["Surface"])


bake = scene.render.bake
bake.margin = max(2, SIZE // 256)
bake.margin_type = "EXTEND"


def run_bake(kind, img, pass_filter=None):
    target_node.image = img
    bpy.ops.object.select_all(action="DESELECT")
    high.select_set(True)
    low.select_set(True)
    bpy.context.view_layer.objects.active = low
    bake.use_selected_to_active = True
    bake.cage_extrusion = M(float(CFG.get("bake_cage_mm", 2.0)))
    bake.max_ray_distance = M(float(CFG.get("bake_ray_mm", 5.0)))
    kw = {"type": kind}
    if pass_filter:
        kw["pass_filter"] = pass_filter
    bpy.ops.object.bake(**kw)


img_color = new_image(NAME + "_BaseColor", "sRGB")
img_rough = new_image(NAME + "_Rough", "Non-Color", (0.8, 0.8, 0.8, 1))
img_metal = new_image(NAME + "_Metal", "Non-Color")
img_ao = new_image(NAME + "_Occlusion", "Non-Color", (1, 1, 1, 1))
img_normal = new_image(NAME + "_Normal", "Non-Color", (0.5, 0.5, 1, 1))

run_bake("ROUGHNESS", img_rough)
output_emission("BAKE_COLOR")
run_bake("EMIT", img_color)
output_emission("BAKE_EMIT")
run_bake("EMIT", img_metal)
output_emission(None)
run_bake("AO", img_ao)
run_bake("NORMAL", img_normal)


def pixels(img):
    a = np.empty(SIZE * SIZE * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(SIZE, SIZE, 4)


# Bake health: a tangent-space normal that points sideways or inwards means the ray hit the wrong surface.
nz = pixels(img_normal)[:, :, 2]
uvd = np.empty(len(low.data.loops) * 2, dtype=np.float32)
low.data.uv_layers.active.data.foreach_get("uv", uvd)
fuv = uvd.reshape(-1, 3, 2).mean(axis=1)
area = np.empty(len(low.data.polygons), dtype=np.float32)
low.data.polygons.foreach_get("area", area)
bad = nz[np.clip((fuv[:, 1] * SIZE).astype(int), 0, SIZE - 1), np.clip((fuv[:, 0] * SIZE).astype(int), 0, SIZE - 1)] < 0.63
bad_area = float((area * bad).sum() / area.sum())
print(TAG, "bake health by surface area: %.2f%% bad" % (bad_area * 100))


def save(img, path):
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()


save(img_color, os.path.join(OUT_DIR, NAME + "_BaseColor.png"))
save(img_normal, os.path.join(OUT_DIR, NAME + "_Normal.png"))
save(img_ao, os.path.join(OUT_DIR, NAME + "_Occlusion.png"))
ms = np.zeros((SIZE, SIZE, 4), dtype=np.float32)       # URP Lit metallic map: R = metallic, A = smoothness
ms[..., 0] = pixels(img_metal)[..., 0]
ms[..., 1] = ms[..., 0]
ms[..., 2] = ms[..., 0]
ms[..., 3] = 1.0 - pixels(img_rough)[..., 0]
img_ms = bpy.data.images.new(NAME + "_MetallicSmoothness", SIZE, SIZE, alpha=True)
img_ms.colorspace_settings.name = "Non-Color"
img_ms.pixels.foreach_set(ms.ravel())
save(img_ms, os.path.join(OUT_DIR, NAME + "_MetallicSmoothness.png"))

# ----------------------------------------------------------------------------- final material, LODs, export

final = bpy.data.materials.new(NAME)
final.use_nodes = True
fnt = final.node_tree
fb = fnt.nodes["Principled BSDF"]


def tex_node(img):
    t = fnt.nodes.new("ShaderNodeTexImage")
    t.image = img
    return t


fnt.links.new(tex_node(img_color).outputs[0], fb.inputs["Base Color"])
fnt.links.new(tex_node(img_metal).outputs[0], fb.inputs["Metallic"])
fnt.links.new(tex_node(img_rough).outputs[0], fb.inputs["Roughness"])
nmap = fnt.nodes.new("ShaderNodeNormalMap")
fnt.links.new(tex_node(img_normal).outputs[0], nmap.inputs["Color"])
fnt.links.new(nmap.outputs[0], fb.inputs["Normal"])
low.data.materials.clear()
low.data.materials.append(final)
bpy.data.objects.remove(high, do_unlink=True)

lods = [low]
for i, r in ((1, 0.5), (2, 0.22)):
    d = duplicate(low, "%s_LOD%d" % (NAME, i))
    dm = d.modifiers.new("dec", "DECIMATE")
    dm.ratio = r
    dm.use_collapse_triangulate = True
    apply_modifier(d, dm)
    lods.append(d)
for o in lods:
    o.data.name = o.name
    print(TAG, "%s triangles: %d" % (o.name, tris(o)))

mn, mx = extents(low)
print(TAG, "overall %.1f mm, height %.1f mm, width %.1f mm" % ((mx[1] - mn[1]) * 1000, (mx[2] - mn[2]) * 1000, (mx[0] - mn[0]) * 1000))



def turn_for_unity(objs):
    """Negate y and restore the winding. The exporter writes Blender (x, y, z) as (x, z, -y) and
    Unity's importer negates x, so Unity sees (-x, z, -y): the muzzle must point down -Y in the
    file. The mesh here is mirrored in x with the muzzle on +Y; negating y turns that into the
    unmirrored weapon facing -Y. Calling it twice puts everything back."""
    for o in objs:
        c = get_co(o.data)
        c[:, 1] *= -1.0
        set_co(o.data, c)
        o.data.flip_normals()


bpy.ops.object.select_all(action="DESELECT")
for o in lods:
    o.select_set(True)
turn_for_unity(lods)
bpy.ops.export_scene.fbx(
    filepath=os.path.join(OUT_DIR, NAME + ".fbx"),
    use_selection=True,
    apply_scale_options="FBX_SCALE_UNITS",
    axis_forward="-Z",
    axis_up="Y",
    bake_space_transform=True,
    object_types={"MESH"},
    mesh_smooth_type="OFF",
    use_tspace=True,
    path_mode="STRIP",
    embed_textures=False,
)
turn_for_unity(lods)

# Rig file, read by ProjectSetup. Muzzle, eject and the hands are in Unity model space (metres; +x
# right, +y up, +z forward); hip and aim are where the model's origin sits in camera space.


rig = {"name": NAME, "muzzle": [0.0, BORE_OVER_ORIGIN, round(float(mx[1]), 4)],
       "lengthM": round(float(mx[1] - mn[1]), 4), "triangles": tris(low), "hip": HIP, "hipRot": HIP_ROT}
if AIM is not None:
    rig["aim"] = AIM
    rig["aimRot"] = AIM_ROT
if "eject" in LM:
    rig["eject"] = unity(lm("eject"))
if "grip" in LM:
    rig["gripHand"] = unity(lm("grip"))
if "support" in LM:
    rig["supportHand"] = unity(lm("support"))
with open(os.path.join(OUT_DIR, NAME + ".rig.json"), "w") as f:
    json.dump(rig, f, indent=2)
print(TAG, "rig:", json.dumps(rig))

# ----------------------------------------------------------------------------- review renders

if RENDER:
    for o in lods[1:]:
        o.hide_render = True
    flip_parent(low)
    review_world()
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.exposure = -0.7
    for lk in ("AgX - Medium High Contrast", "Medium High Contrast"):
        try:
            scene.view_settings.look = lk
            break
        except TypeError:
            pass
    cy, cz = float(mn[1] + mx[1]) / 2, float(mn[2] + mx[2]) / 2
    target = (0, cy, cz)
    k = max(float(mx[1] - mn[1]) / 0.7745, 0.45)         # the rig was tuned on a 775 mm carbine
    area_light((0.9 * k, cy - 0.58 * k, cz + 1.13 * k), 48 * k * k, 1.4 * k, target)
    area_light((-1.0 * k, cy + 0.32 * k, cz + 0.53 * k), 10 * k * k, 1.8 * k, target)
    area_light((0.1 * k, cy + 1.12 * k, cz + 0.63 * k), 45 * k * k, 0.6 * k, target)
    cam = new_camera()
    scene.render.resolution_x, scene.render.resolution_y = 2560, 1440
    scene.render.resolution_percentage = REVIEW_SCALE
    scene.cycles.samples = REVIEW_SAMPLES
    scene.cycles.use_denoising = True
    scene.render.image_settings.file_format = "JPEG"
    scene.render.image_settings.quality = 88
    views = {
        "right": (1.5 * k, cy, cz),
        "left_front": (-0.95 * k, cy + 0.87 * k, cz + 0.33 * k),
        "right_rear": (0.95 * k, cy - 0.93 * k, cz + 0.33 * k),
        "top": (0.02, cy, cz + 1.5 * k),
    }
    for vname, loc in views.items():
        look(cam, loc, target)
        scene.render.filepath = os.path.join(REVIEW_DIR, "%s_%s.jpg" % (NAME.lower(), vname))
        bpy.ops.render.render(write_still=True)

    # What the player sees: the game's view-model camera (ArRig, fp_camera: a landscape phone,
    # 30 degrees top to bottom) with the weapon at its hip and aim poses. The weapon stays where the lights are, so the
    # camera takes the inverse of the pose. Unity is x right, y up, z forward; here it is x right,
    # y forward, z up once the mirror is undone, and Quaternion.Euler turns about z, then x, then y.
    def unity_pose(position, euler):
        swap = np.array([[1.0, 0, 0], [0, 0, 1], [0, 1, 0]])
        r = swap @ unity_rot(euler) @ swap
        return Matrix.Translation((swap @ np.array(position)).tolist()) @ Matrix([list(row) for row in r]).to_4x4()

    lens, clip, fit = cam.data.lens, cam.data.clip_start, cam.data.sensor_fit
    cam.data.sensor_fit = "VERTICAL"
    cam.data.angle_y = math.radians(fp_camera.VIEW_MODEL_FOV)
    cam.data.clip_start = 0.01
    scene.render.resolution_x, scene.render.resolution_y = fp_camera.REVIEW_SIZE
    for vname, position, euler in (("fp_hip", rig["hip"], rig["hipRot"]), ("fp_aim", rig.get("aim"), rig.get("aimRot", (0.0, 0.0, 0.0)))):
        if position is None:
            continue
        cam.matrix_world = unity_pose(position, euler).inverted() @ Matrix.Rotation(math.radians(90.0), 4, "X")
        scene.render.filepath = os.path.join(REVIEW_DIR, "%s_%s.jpg" % (NAME.lower(), vname))
        bpy.ops.render.render(write_still=True)
    cam.data.sensor_fit, cam.data.lens, cam.data.clip_start = fit, lens, clip

    # Orthographic silhouettes for 1:1 overlays on reference photos, with the muzzle and butt pixels.
    cam.data.type = "ORTHO"
    span = float(mx[1] - mn[1]) * 1.22
    cam.data.ortho_scale = span
    scene.render.resolution_x, scene.render.resolution_y = 2400, 1100
    scene.render.resolution_percentage = 100        # the sidecar below is in pixels of the full frame
    scene.render.film_transparent = True
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    ppm = 2400 / span
    sidecar = {}
    for side, sx in (("right", 1.0), ("left", -1.0)):
        look(cam, (1.5 * sx, cy, cz), target)
        path = os.path.join(REVIEW_DIR, "%s_ortho_%s.png" % (NAME.lower(), side))
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        sidecar[side] = {"image": os.path.basename(path),
                         "muzzle": [1200 + sx * (float(mx[1]) - cy) * ppm, 550 - (BORE_OVER_ORIGIN - cz) * ppm],
                         "butt": [1200 + sx * (float(mn[1]) - cy) * ppm, 550 - (BORE_OVER_ORIGIN - cz) * ppm],
                         "px_per_mm": ppm / 1000.0}
    with open(os.path.join(REVIEW_DIR, "%s_ortho.json" % NAME.lower()), "w") as f:
        json.dump(sidecar, f, indent=2)

print(TAG, "done:", OUT_DIR)

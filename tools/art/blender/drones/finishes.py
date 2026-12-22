"""
The drones' finishes as Cycles node materials, evaluated in design space (millimetres), for build.py's
bake. Everything is a function of position, normal and the surrounding geometry, so chips, dust and
streaks run across UV seams and from part to part.

Edge wear comes from the ambient occlusion node cast INTO the solid: a ray that starts under a flat
face meets nothing within reach, one that starts by a convex edge meets the other side of the edge.
That marks convex edges on any mesh and leaves concave corners alone; the same node cast outwards
finds the corners where dust stays.

    material(name)    the finish as a material (built once per run)
    mark(...)         a stencil or a stripe band painted on the armour, under the chips
    output(kind)      point every finish at what is baked next: normal, ao, color or surface
                      (surface: r metallic, g smoothness); "seen" shades it, for the draft pictures
"""
import math
import os

import bpy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", "..", "..", ".."))

# Emissive parts: colour (linear) and strength in the look pictures; the game makes its own materials
# from these names (ProjectSetup.DroneArt).
LIGHTS = {"DroneSensor": ((1.0, 0.27, 0.05), 5.0), "DroneCore": ((1.0, 0.36, 0.06), 6.0)}

# base colour (linear), metallic, smoothness, chip amount (0 none), what shows under a chip, dust, dents
FINISH = {
    "armour": dict(color=(0.083, 0.093, 0.076), metal=0.0, smooth=0.40, chip=1.0, under=(0.36, 0.35, 0.33), dust=0.9, dent=0.10),
    # Panel gaps and vent rims are thin strips laid on the surface while baking: the paint without its chips
    # (a ray cast into a strip meets its other side at once and would call all of it an edge).
    "seam": dict(color=(0.070, 0.079, 0.064), metal=0.0, smooth=0.38, chip=0.0, under=None, dust=1.1, dent=0.0),
    # What players wear (designs.plates): dark grey paint, and the ceramic under it where the plate broke.
    "graphite": dict(color=(0.050, 0.053, 0.058), metal=0.0, smooth=0.42, chip=1.0, under=(0.33, 0.325, 0.31), dust=0.5, dent=0.10),
    "ceramic": dict(color=(0.300, 0.288, 0.262), metal=0.0, smooth=0.24, chip=0.0, under=None, dust=0.5, dent=0.30),
    "orange": dict(color=(0.560, 0.150, 0.022), metal=0.0, smooth=0.42, chip=1.25, under=(0.34, 0.33, 0.31), dust=0.9, dent=0.06),
    "cast": dict(color=(0.026, 0.027, 0.029), metal=0.35, smooth=0.44, chip=0.55, under=(0.24, 0.235, 0.225), dust=1.0, dent=0.05),
    "polymer": dict(color=(0.017, 0.0175, 0.019), metal=0.0, smooth=0.36, chip=0.25, under=(0.05, 0.05, 0.052), dust=1.0, dent=0.0),
    "steel": dict(color=(0.330, 0.322, 0.305), metal=1.0, smooth=0.56, chip=0.0, under=None, dust=0.7, dent=0.05),
    "chrome": dict(color=(0.520, 0.520, 0.510), metal=1.0, smooth=0.80, chip=0.0, under=None, dust=0.25, dent=0.0),
    "rubber": dict(color=(0.0125, 0.0125, 0.013), metal=0.0, smooth=0.20, chip=0.0, under=None, dust=1.4, dent=0.0),
    "glass": dict(color=(0.006, 0.007, 0.010), metal=0.0, smooth=0.93, chip=0.0, under=None, dust=0.1, dent=0.0),
    "void": dict(color=(0.004, 0.004, 0.004), metal=0.0, smooth=0.12, chip=0.0, under=None, dust=0.0, dent=0.0),
    "light": dict(color=(0.02, 0.01, 0.005), metal=0.0, smooth=0.6, chip=0.0, under=None, dust=0.0, dent=0.0),
}
DUST = (0.205, 0.180, 0.145)

_mats, _marks = {}, []


def reset():
    _mats.clear()
    _marks.clear()


class Graph:
    """Just enough sugar to write a node graph as expressions: a value is a socket or a number."""

    def __init__(self, tree):
        self.t = tree

    def node(self, kind, **props):
        n = self.t.nodes.new(kind)
        for k, v in props.items():
            setattr(n, k, v)
        return n

    def put(self, sock, v):
        if isinstance(v, bpy.types.NodeSocket):
            self.t.links.new(v, sock)
        else:
            sock.default_value = v

    def math(self, op, a, b=0.0, c=0.0, clamp=False):
        n = self.node("ShaderNodeMath", operation=op, use_clamp=clamp)
        for s, v in zip(n.inputs, (a, b, c)):
            self.put(s, v)
        return n.outputs[0]

    def add(self, a, b):
        return self.math("ADD", a, b)

    def sub(self, a, b):
        return self.math("SUBTRACT", a, b)

    def mul(self, a, b, clamp=False):
        return self.math("MULTIPLY", a, b, clamp=clamp)

    def step(self, x, lo, hi):
        """Smooth 0 to 1 as x goes from lo to hi."""
        n = self.node("ShaderNodeMapRange", interpolation_type="SMOOTHSTEP", clamp=True)
        for s, v in zip(n.inputs, (x, lo, hi, 0.0, 1.0)):
            self.put(s, v)
        return n.outputs[0]

    def vec(self, op, a, b=(0, 0, 0)):
        n = self.node("ShaderNodeVectorMath", operation=op)
        self.put(n.inputs[0], a)
        if op == "SCALE":
            self.put(n.inputs[3], b)
        else:
            self.put(n.inputs[1], b)
        return n.outputs[1] if op in ("DOT_PRODUCT", "LENGTH") else n.outputs[0]

    def mix(self, a, b, f):
        n = self.node("ShaderNodeMix", data_type="RGBA")
        self.put(n.inputs["Factor"], f)
        self.put(n.inputs[6], a if isinstance(a, bpy.types.NodeSocket) else (*a, 1.0))
        self.put(n.inputs[7], b if isinstance(b, bpy.types.NodeSocket) else (*b, 1.0))
        return n.outputs[2]

    def noise(self, p, scale, detail=4.0, rough=0.55, seed=0.0):
        """Fractal noise 0..1 (mean 0.5) with features of 1/scale mm; scale may be per axis."""
        q = self.vec("MULTIPLY", p, scale if isinstance(scale, tuple) else (scale, scale, scale))
        n = self.node("ShaderNodeTexNoise", noise_dimensions="4D")
        self.put(n.inputs["Vector"], q)
        self.put(n.inputs["W"], seed)
        n.inputs["Scale"].default_value = 1.0
        n.inputs["Detail"].default_value = detail
        n.inputs["Roughness"].default_value = rough
        return n.outputs[0]

    def occlusion(self, distance, inside=False, samples=8):
        n = self.node("ShaderNodeAmbientOcclusion", inside=inside, only_local=inside, samples=samples)
        n.inputs["Distance"].default_value = distance
        return n.outputs["AO"]


# ----------------------------------------------------------------------------- marks

def mark(image, at, u, normal, w, h, color, reach=14.0, opacity=0.94):
    """A stencil on the armour: image (rows top-down, 0..1 coverage) centred on at, its x axis along u,
    its up axis normal x u, w x h mm, on faces that look along normal within reach mm of at."""
    _marks.append(dict(image=np.asarray(image, np.float32), at=at, u=u, n=normal, w=w, h=h, color=color, reach=reach, opacity=opacity))


def stencil(text, height_px=240, bridges=True):
    """Spray-stencil lettering in the game's own face (Saira, OFL): heavy, with the bridges a cut
    stencil needs."""
    from PIL import Image, ImageDraw, ImageFont
    font = None
    for root, _, files in os.walk(os.path.join(REPO, "Assets", "Roomfire")):
        for f in sorted(files):
            if f.lower().endswith(".ttf") and "saira" in f.lower() and any(k in f.lower() for k in ("bold", "700", "800")):
                font = font or os.path.join(root, f)
    f = ImageFont.truetype(font, height_px)
    x0, y0, x1, y1 = f.getbbox(text)
    pad = height_px // 12
    im = Image.new("L", (x1 - x0 + 2 * pad, y1 - y0 + 2 * pad), 0)
    d = ImageDraw.Draw(im)
    d.text((pad - x0, pad - y0), text, font=f, fill=255)
    if bridges:
        x = pad - x0
        for ch in text:
            adv = f.getlength(ch)
            if ch in "0689BDOPQR4A":
                cx = x + adv / 2
                d.rectangle([cx - height_px * 0.028, 0, cx + height_px * 0.028, im.height], fill=0)
            x += adv
    return np.asarray(im, np.float32) / 255.0


def stripes(w, h, n, lean=1.0, px=4):
    """Diagonal hazard bars, n of them over w mm."""
    X, Y = np.meshgrid(np.arange(int(w * px)) / px, np.arange(int(h * px)) / px)
    p = w / n
    t = ((X + lean * Y) / p) % 1.0
    d = np.minimum(t, 1 - t) * p                      # mm from a bar's middle line
    return np.clip((p / 4 - d) * px * 0.7 + 0.5, 0, 1).astype(np.float32)


def _paint_marks(g, p, n, color):
    for i, m in enumerate(_marks):
        a = m["image"]
        h, w = a.shape
        img = bpy.data.images.new("_mark%d" % i, w, h, alpha=False, float_buffer=True)
        img.colorspace_settings.name = "Non-Color"
        px = np.ones((h, w, 4), np.float32)
        px[..., :3] = a[::-1, :, None]
        img.pixels.foreach_set(px.ravel())
        img.pack()
        nv = np.array(m["n"], float)
        nv /= np.linalg.norm(nv)
        uv = np.array(m["u"], float)
        uv = uv - nv * uv.dot(nv)
        uv /= np.linalg.norm(uv)
        vv = np.cross(nv, uv)
        rel = g.vec("SUBTRACT", p, tuple(m["at"]))
        comb = g.node("ShaderNodeCombineXYZ")
        g.put(comb.inputs[0], g.add(g.mul(g.vec("DOT_PRODUCT", rel, tuple(uv)), 1.0 / m["w"]), 0.5))
        g.put(comb.inputs[1], g.add(g.mul(g.vec("DOT_PRODUCT", rel, tuple(vv)), 1.0 / m["h"]), 0.5))
        tex = g.node("ShaderNodeTexImage", extension="CLIP", interpolation="Cubic")
        tex.image = img
        g.put(tex.inputs[0], comb.outputs[0])
        bw = g.node("ShaderNodeRGBToBW")
        g.put(bw.inputs[0], tex.outputs[0])
        near = g.sub(1.0, g.step(g.math("ABSOLUTE", g.vec("DOT_PRODUCT", rel, tuple(nv))), m["reach"] * 0.9, m["reach"]))
        faces = g.step(g.vec("DOT_PRODUCT", n, tuple(nv)), 0.55, 0.65)
        # A stencilled coat is thin: the grain of the paint under it shows through in places.
        thin = g.step(g.noise(p, 0.20, 5, 0.7, seed=3.1 + i), 0.26, 0.42)
        color = g.mix(color, m["color"], g.mul(g.mul(g.mul(bw.outputs[0], near), g.mul(faces, thin)), m["opacity"]))
    return color


# ----------------------------------------------------------------------------- finishes

def material(name):
    if name in _mats:
        return _mats[name][0]
    f = FINISH[name]
    m = bpy.data.materials.new("F_" + name)
    m.use_nodes = True
    m.node_tree.nodes.clear()
    g = Graph(m.node_tree)
    geo = g.node("ShaderNodeNewGeometry")
    p, n = geo.outputs["Position"], geo.outputs["Normal"]
    sep = g.node("ShaderNodeSeparateXYZ")
    g.put(sep.inputs[0], n)
    up = sep.outputs[2]

    # The coat: slow fading over a palm's width, vertical runs, a fine grain.
    fade = g.noise(p, 0.011, 3, 0.5, seed=1.0)
    runs = g.noise(p, (0.085, 0.085, 0.006), 4, 0.6, seed=2.0)
    grain = g.noise(p, 0.55, 3, 0.6, seed=4.0)
    tone = g.add(g.add(g.mul(fade, 0.42), g.mul(runs, 0.34)), g.add(g.mul(grain, 0.10), 0.57))   # mean about 1
    color = f["color"]
    if name in ("armour", "graphite"):
        color = _paint_marks(g, p, n, color if not _marks else g.mix(color, color, 0.0))
    scale = g.node("ShaderNodeCombineXYZ")
    for s in scale.inputs:
        g.put(s, tone)
    color = g.vec("MULTIPLY", color, scale.outputs[0])
    metal, smooth = f["metal"], g.add(f["smooth"], g.add(g.mul(runs, -0.09), g.add(g.mul(grain, 0.07), 0.01)))

    if f["metal"] >= 1.0 and name == "steel":
        # Drawn and handled steel: long scratches, a brown-grey bloom in the hollows of the noise.
        scr = g.step(g.noise(p, (0.9, 0.03, 0.9), 3, 0.7, seed=6.0), 0.60, 0.74)
        smooth = g.sub(smooth, g.mul(scr, 0.16))
        color = g.mix(color, (0.115, 0.088, 0.064), g.mul(g.step(g.noise(p, 0.045, 6, 0.72, seed=7.0), 0.52, 0.72), 0.62))

    if f["chip"] > 0:
        edge = g.mul(g.sub(1.0, g.occlusion(f.get("reach", 2.6), inside=True, samples=10)), 2.0, clamp=True)
        broad = g.mul(g.sub(1.0, g.occlusion(5.0, inside=True, samples=8)), 2.0, clamp=True)
        ragged = g.noise(p, 0.16, 7, 0.74, seed=8.0)
        zone = g.step(g.noise(p, 0.018, 2, 0.5, seed=9.0), 0.34, 0.62)          # some corners took more knocks
        wear = g.add(g.add(g.mul(edge, 0.62), g.mul(broad, 0.20)), g.add(g.mul(ragged, 0.72), g.mul(zone, 0.20)))
        wear = g.sub(wear, 0.79 + 0.12 * (1.0 - min(f["chip"], 1.3)) * 2.0)
        nick = g.mul(g.step(g.noise(p, 0.30, 2, 0.5, seed=11.0), 0.755, 0.775), g.step(zone, 0.3, 0.7))   # stray nicks on the flats
        bare = g.math("MAXIMUM", g.step(wear, 0.250, 0.285), g.mul(nick, 0.9 if f["chip"] >= 1 else 0.0))
        primer = g.math("MAXIMUM", g.step(wear, 0.165, 0.195), g.mul(nick, 0.0))
        color = g.mix(color, (0.150, 0.140, 0.120) if name in ("armour", "graphite", "orange") else f["under"], g.mul(primer, 0.75))
        color = g.mix(color, f["under"], bare)
        metal = g.add(g.mul(bare, 1.0 - f["metal"] if name != "polymer" else 0.0), f["metal"])
        smooth = g.add(g.mul(smooth, g.sub(1.0, bare)), g.mul(bare, 0.50 if name != "polymer" else 0.30))

    if f["dust"] > 0:
        hollow = g.sub(1.0, g.occlusion(16.0, samples=10))
        cling = g.noise(p, 0.05, 6, 0.65, seed=12.0)
        lie = g.mul(g.step(up, 0.25, 1.0), 0.16)
        amount = g.mul(g.add(g.mul(g.step(hollow, 0.30, 0.95), 0.62), lie), g.mul(g.step(cling, 0.30, 0.66), f["dust"]), clamp=True)
        color = g.mix(color, DUST, amount)
        metal = g.mul(metal, g.sub(1.0, amount)) if not isinstance(metal, float) or metal > 0 else metal
        smooth = g.mul(smooth, g.sub(1.0, g.mul(amount, 0.65)))

    normal = None
    if f["dent"] > 0:
        # Plate never stays flat: shallow dents a few centimetres across.
        b = g.node("ShaderNodeBump")
        b.inputs["Strength"].default_value = 1.0
        b.inputs["Distance"].default_value = f["dent"] * 9.0
        g.put(b.inputs["Height"], g.noise(p, 0.022, 2, 0.45, seed=14.0))
        normal = b.outputs[0]
    _mats[name] = (m, g, dict(color=color, metal=metal, smooth=smooth, normal=normal))
    return m


def output(kind):
    for m, g, s in _mats.values():
        for n in [n for n in g.t.nodes if n.name.startswith("OUT")]:
            g.t.nodes.remove(n)
        out = g.node("ShaderNodeOutputMaterial")
        out.name = "OUT_material"
        if kind == "seen":
            sh = g.node("ShaderNodeBsdfPrincipled")
            sh.name = "OUT_shader"
            c = s["color"]
            g.put(sh.inputs["Base Color"], (*c, 1.0) if isinstance(c, tuple) else c)
            g.put(sh.inputs["Metallic"], s["metal"])
            r = g.node("ShaderNodeMath", operation="SUBTRACT")
            r.name = "OUT_rough"
            g.put(r.inputs[0], 1.0)
            g.put(r.inputs[1], s["smooth"])
            g.t.links.new(r.outputs[0], sh.inputs["Roughness"])
            if s["normal"] is not None:
                g.put(sh.inputs["Normal"], s["normal"])
            g.t.links.new(sh.outputs[0], out.inputs[0])
            continue
        if kind == "normal":
            sh = g.node("ShaderNodeBsdfDiffuse")
            sh.name = "OUT_shader"
            if s["normal"] is not None:
                g.put(sh.inputs["Normal"], s["normal"])
            g.t.links.new(sh.outputs[0], out.inputs[0])
            continue
        em = g.node("ShaderNodeEmission")
        em.name = "OUT_shader"
        if kind == "color":
            v = s["color"]
            if isinstance(v, tuple):
                v = (*v, 1.0)
        else:
            c = g.node("ShaderNodeCombineXYZ")
            c.name = "OUT_values"
            if kind == "ao":
                ao = g.node("ShaderNodeAmbientOcclusion", samples=12)
                ao.name = "OUT_ao"
                ao.inputs["Distance"].default_value = 90.0
                for i in range(3):
                    g.t.links.new(ao.outputs["AO"], c.inputs[i])
            else:
                g.put(c.inputs[0], s["metal"])
                g.put(c.inputs[1], s["smooth"])
            v = c.outputs[0]
        g.put(em.inputs[0], v)
        g.t.links.new(em.outputs[0], out.inputs[0])

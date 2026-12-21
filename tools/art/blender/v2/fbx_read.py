"""
Read a binary FBX as the game holds it (Unity's import, then ArtImportRules), with numpy and the
standard library only (no Blender), for gate v2 and the review board.

    import fbx_read
    mesh = fbx_read.load_lod("Assets/Roomfire/Art/Weapons/CorvinAR7/CorvinAR7.fbx", lod=0)
    mesh.co (V, 3) m, mesh.tri (T, 3) vertex ids, mesh.corner (T, 3) corner ids into the per-corner
    arrays: mesh.uv (C, 2), mesh.normal (C, 3), mesh.tangent (C, 3) and mesh.binormal (C, 3) when
    the file has them, mesh.node (T,) node name of each triangle's mesh.

    python3 -I fbx_read.py <file.fbx> [--lod 0]      prints the nodes, layers and counts

Space. Unity model space: metres, x right, y up, z forward. The files are Blender exports that declare
the standard axis system (Y up, Z front, X coord, right handed) and UnitScaleFactor 100. This reader
returns a position (x, y, z) as (-x, y, z), a mirror, which is where the model ends up in the game.
Unity's own import gives (x, y, -z) (DECISIONS 113, which corrects 43); ArtImportRules then turns
every model under Art/ back with R = diag(-1, 1, -1), and the two together are this mirror. Every
vector (normals, tangents, binormals) is mirrored the same way: a tangent-space normal composes as
t x + b y + n z in either space. Node transforms are translations only in these files (rotation 0,
scale 1, asserted: a file that breaks this fails loudly rather than measuring the wrong shape). A weapon built in parts carries its other parts as children of
the _LOD<n> node; every mesh under that node is read, each triangle tagged with its node's name.
Polygons are fan-triangulated as the exporter's triangles already are (the builders export triangles).

Format: the binary FBX node tree (the binary header, version 7100 to 7700: 32-bit offsets
before 7500, 64-bit from it), property codes Y C I F D L S R and the arrays f d l i b, zlib-compressed
when the encoding is 1. Written for this project from the public format description; it reads what the
project's exporters write and is not a general FBX loader.
"""
import struct
import sys
import zlib

import numpy as np

MAGIC = b"Kaydara FBX Binary  \x00"
_ARRAY = {b"f": ("<f4", 4), b"d": ("<f8", 8), b"l": ("<i8", 8), b"i": ("<i4", 4), b"b": ("<u1", 1)}


class Node:
    __slots__ = ("name", "props", "children")

    def __init__(self, name, props, children):
        self.name, self.props, self.children = name, props, children

    def child(self, name):
        for c in self.children:
            if c.name == name:
                return c
        return None

    def all(self, name):
        return [c for c in self.children if c.name == name]


def _read_props(buf, pos, n):
    props = []
    for _ in range(n):
        code = buf[pos:pos + 1]
        pos += 1
        if code == b"Y":
            props.append(struct.unpack_from("<h", buf, pos)[0]); pos += 2
        elif code == b"C":
            props.append(bool(buf[pos])); pos += 1
        elif code == b"I":
            props.append(struct.unpack_from("<i", buf, pos)[0]); pos += 4
        elif code == b"F":
            props.append(struct.unpack_from("<f", buf, pos)[0]); pos += 4
        elif code == b"D":
            props.append(struct.unpack_from("<d", buf, pos)[0]); pos += 8
        elif code == b"L":
            props.append(struct.unpack_from("<q", buf, pos)[0]); pos += 8
        elif code in (b"S", b"R"):
            ln = struct.unpack_from("<I", buf, pos)[0]; pos += 4
            props.append(bytes(buf[pos:pos + ln])); pos += ln
        elif code in _ARRAY:
            count, enc, clen = struct.unpack_from("<III", buf, pos); pos += 12
            raw = bytes(buf[pos:pos + clen]); pos += clen
            if enc == 1:
                raw = zlib.decompress(raw)
            dt, size = _ARRAY[code]
            assert len(raw) == count * size, "FBX array size mismatch"
            props.append(np.frombuffer(raw, dtype=dt).copy())
        else:
            raise ValueError("FBX: unknown property code %r at %d" % (code, pos - 1))
    return props, pos


def _read_node(buf, pos, wide):
    if wide:
        end, nprops, plen = struct.unpack_from("<QQQ", buf, pos); pos += 24
    else:
        end, nprops, plen = struct.unpack_from("<III", buf, pos); pos += 12
    nlen = buf[pos]; pos += 1
    if end == 0:
        return None, pos
    name = bytes(buf[pos:pos + nlen]).decode("ascii", "replace"); pos += nlen
    props, ppos = _read_props(buf, pos, nprops)
    assert ppos == pos + plen, "FBX: property list length mismatch in %s" % name
    pos = ppos
    children = []
    while pos < end:
        c, pos = _read_node(buf, pos, wide)
        if c is None:
            break
        children.append(c)
    return Node(name, props, children), end


def parse(path):
    """The FBX file's top-level node list as a root Node, and its version."""
    with open(path, "rb") as f:
        buf = memoryview(f.read())
    assert bytes(buf[:21]) == MAGIC, "%s: not a binary FBX" % path
    version = struct.unpack_from("<I", buf, 23)[0]
    wide = version >= 7500
    pos, top = 27, []
    while pos < len(buf):
        n, pos = _read_node(buf, pos, wide)
        if n is None:
            break
        top.append(n)
    return Node("root", [], top), version


def _p70(node):
    out = {}
    p = node.child("Properties70") if node is not None else None
    for e in (p.children if p is not None else []):
        out[e.props[0].decode()] = e.props[4:]
    return out


def _layer(geom, kind, data_name, index_name, n_corners, poly_vertex):
    """Per-corner values of a LayerElement<kind> (Normal, UV, Tangent, Binormal), or None."""
    layers = geom.all("LayerElement" + kind)
    if not layers:
        return None
    L = layers[0]
    mapping = L.child("MappingInformationType").props[0]
    ref = L.child("ReferenceInformationType").props[0]
    data = L.child(data_name).props[0].astype(np.float64)
    width = 2 if kind == "UV" else 3
    data = data.reshape(-1, width)
    if ref == b"IndexToDirect":
        data = data[L.child(index_name).props[0].astype(np.int64)]
    if mapping == b"ByPolygonVertex":
        assert len(data) == n_corners, "FBX: %s count" % kind
        return data
    if mapping in (b"ByVertice", b"ByVertex"):
        return data[poly_vertex]
    raise ValueError("FBX: %s mapping %r not supported" % (kind, mapping))


class Mesh:
    pass


def load_lod(path, lod=0):
    """Every mesh under the _LOD<lod> node, in Unity model space, as one triangle list (see the module doc)."""
    root, version = parse(path)
    gs = _p70(root.child("GlobalSettings"))
    axes = [gs[k][0] for k in ("UpAxis", "UpAxisSign", "FrontAxis", "FrontAxisSign", "CoordAxis", "CoordAxisSign")]
    assert axes == [1, 1, 2, 1, 0, 1], "%s: unexpected axis system %s" % (path, axes)
    unit = float(gs["UnitScaleFactor"][0]) / 100.0
    objs = root.child("Objects")
    models, geoms = {}, {}
    for e in objs.children:
        if e.name == "Model":
            p = _p70(e)
            models[e.props[0]] = {"name": e.props[1].split(b"\x00")[0].decode(),
                                  "T": np.array([float(v) for v in p.get("Lcl Translation", [0, 0, 0])]),
                                  "R": [float(v) for v in p.get("Lcl Rotation", [0, 0, 0])],
                                  "S": [float(v) for v in p.get("Lcl Scaling", [1, 1, 1])]}
        elif e.name == "Geometry" and e.child("Vertices") is not None:
            geoms[e.props[0]] = e
    parent, geo_of = {}, {}
    for c in root.child("Connections").children:
        if c.props[0] != b"OO":
            continue
        a, b = c.props[1], c.props[2]
        if a in models and b in models:
            parent[a] = b
        elif a in geoms and b in models:
            geo_of[b] = a
    lods = [k for k, m in models.items() if m["name"].endswith("_LOD%d" % lod)]
    assert lods, "%s: no _LOD%d node" % (path, lod)
    lod_node = lods[0]

    def under(k):
        while k is not None:
            if k == lod_node:
                return True
            k = parent.get(k)
        return False

    def world_t(k):
        t = np.zeros(3)
        while k is not None:
            m = models[k]
            assert max(abs(v) for v in m["R"]) < 1e-6 and max(abs(v - 1) for v in m["S"]) < 1e-6, \
                "%s: node %r has a rotation or scale (only translations are read)" % (path, m["name"])
            t = t + m["T"]
            k = parent.get(k)
        return t

    mirror = np.array([-1.0, 1.0, 1.0])
    CO, TRI, CORNER, NODE = [], [], [], []
    PER = {"uv": [], "normal": [], "tangent": [], "binormal": []}
    have = {k: True for k in PER}
    vbase = cbase = 0
    for k, m in models.items():
        if not under(k) or k not in geo_of:
            continue
        g = geoms[geo_of[k]]
        v = g.child("Vertices").props[0].astype(np.float64).reshape(-1, 3)
        idx = g.child("PolygonVertexIndex").props[0].astype(np.int64)
        pv = np.where(idx < 0, ~idx, idx)
        ends = np.nonzero(idx < 0)[0]
        starts = np.concatenate([[0], ends[:-1] + 1])
        tris, corners = [], []
        for s, e in zip(starts, ends):
            for j in range(s + 1, e):
                tris.append((pv[s], pv[j], pv[j + 1]))
                corners.append((s, j, j + 1))
        n_c = len(idx)
        CO.append((v + world_t(k)) * unit * mirror)
        TRI.append(np.array(tris, dtype=np.int64).reshape(-1, 3) + vbase)
        CORNER.append(np.array(corners, dtype=np.int64).reshape(-1, 3) + cbase)
        NODE += [m["name"]] * len(tris)
        for key, kind, dn, ixn in (("uv", "UV", "UV", "UVIndex"), ("normal", "Normal", "Normals", "NormalsIndex"),
                                   ("tangent", "Tangent", "Tangents", "TangentsIndex"),
                                   ("binormal", "Binormal", "Binormals", "BinormalsIndex")):
            a = _layer(g, kind, dn, ixn, n_c, pv)
            if a is None:
                have[key] = False
                a = np.zeros((n_c, 2 if key == "uv" else 3))
            elif key != "uv":
                a = a * mirror
            PER[key].append(a)
        vbase += len(v)
        cbase += n_c
    assert CO, "%s: no mesh under the _LOD%d node" % (path, lod)
    mesh = Mesh()
    mesh.path, mesh.version, mesh.lod = path, version, lod
    mesh.co = np.concatenate(CO)
    mesh.tri = np.concatenate(TRI)
    mesh.corner = np.concatenate(CORNER)
    mesh.node = np.array(NODE, dtype=object)
    for key in PER:
        setattr(mesh, key, np.concatenate(PER[key]) if have[key] else None)
    return mesh


def lod_triangle_counts(path):
    """Triangles under each _LOD<n> node of the file, {n: count}."""
    out, n = {}, 0
    while True:
        try:
            out[n] = len(load_lod(path, n).tri)
        except AssertionError:
            break
        n += 1
    return out


if __name__ == "__main__":
    p = sys.argv[1]
    lod = int(sys.argv[sys.argv.index("--lod") + 1]) if "--lod" in sys.argv else 0
    m = load_lod(p, lod)
    names, counts = np.unique(m.node, return_counts=True)
    print("version %d, LOD%d: %d vertices, %d triangles" % (m.version, lod, len(m.co), len(m.tri)))
    print("layers: uv %s normal %s tangent %s binormal %s" % tuple(
        getattr(m, k) is not None for k in ("uv", "normal", "tangent", "binormal")))
    lo, hi = m.co.min(0), m.co.max(0)
    print("extent (m): x %.4f..%.4f  y %.4f..%.4f  z %.4f..%.4f" % (lo[0], hi[0], lo[1], hi[1], lo[2], hi[2]))
    for nm, c in zip(names, counts):
        print("  %-28s %6d" % (nm, c))

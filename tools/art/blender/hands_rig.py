"""
FPHands in Unity numbers, for the grip-pose solver (hand_poses.py) and the first-person preview
(fp_preview.py --hands). Runs inside Blender (bpy) but does its own skinning in numpy, with the
same linear blend Unity's SkinnedMeshRenderer does, so a pose shown here is the pose the game shows.

Spaces. Everything is Unity model space in metres (x right, y up, z forward). Blender's FBX
importer reads a point of these files at (x, -z, y), so a point Blender shows at b is at
BM @ b in Unity (DECISIONS 43; the same mapping the weapons use). BM has determinant -1, so
triangles change winding: tris() returns them in Unity's winding (outward normals by the
right-hand rule on Unity numbers).

Pose form (HandPoses.json, DECISIONS 85). A pose gives, per bone b, a delta rotation D_b and a head
position P_b, both in the space the pose is expressed in (a weapon's model space). With rest head
h_b, a rest point v skinned to b moves to D_b (v - h_b) + P_b; a bone's posed world rotation is
D_b times its rest rotation (both relative to the FPHands root). Bones chain: a child's
D = D_parent R(child), P_child = P_parent + D_parent (h_child - h_parent).
"""
import json
import math
import os

import bpy
import numpy as np

BM = np.array([[-1.0, 0.0, 0.0], [0.0, 0.0, 1.0], [0.0, -1.0, 0.0]])   # Blender import -> Unity
FINGERS = ("index", "middle", "ring", "pinky")
CHAINS = {f: ["%s_0%d" % (f, k) for k in (1, 2, 3)] for f in FINGERS + ("thumb",)}


def rot(axis, deg):
    """Rotation matrix about a unit axis by deg degrees (right-hand rule on the numbers)."""
    a = np.asarray(axis, dtype=float)
    a = a / np.linalg.norm(a)
    t = math.radians(deg)
    k = np.array([[0, -a[2], a[1]], [a[2], 0, -a[0]], [-a[1], a[0], 0]])
    return np.eye(3) + math.sin(t) * k + (1 - math.cos(t)) * (k @ k)


def swing(a, b):
    """Smallest rotation taking unit vector a onto unit vector b."""
    a = np.asarray(a, float) / np.linalg.norm(a)
    b = np.asarray(b, float) / np.linalg.norm(b)
    c = np.cross(a, b)
    s, d = np.linalg.norm(c), float(np.dot(a, b))
    if s < 1e-9:
        if d > 0:
            return np.eye(3)
        p = np.cross(a, [1.0, 0, 0] if abs(a[0]) < 0.9 else [0, 1.0, 0])
        return rot(p, 180.0)
    return rot(c / s, math.degrees(math.atan2(s, d)))


def quat(m):
    """Unit quaternion (x, y, z, w) of a rotation matrix, as UnityEngine.Quaternion holds it."""
    m = np.asarray(m, float)
    t = np.trace(m)
    if t > 0:
        s = math.sqrt(t + 1.0) * 2
        q = [(m[2, 1] - m[1, 2]) / s, (m[0, 2] - m[2, 0]) / s, (m[1, 0] - m[0, 1]) / s, 0.25 * s]
    elif m[0, 0] > m[1, 1] and m[0, 0] > m[2, 2]:
        s = math.sqrt(1.0 + m[0, 0] - m[1, 1] - m[2, 2]) * 2
        q = [0.25 * s, (m[0, 1] + m[1, 0]) / s, (m[0, 2] + m[2, 0]) / s, (m[2, 1] - m[1, 2]) / s]
    elif m[1, 1] > m[2, 2]:
        s = math.sqrt(1.0 + m[1, 1] - m[0, 0] - m[2, 2]) * 2
        q = [(m[0, 1] + m[1, 0]) / s, 0.25 * s, (m[1, 2] + m[2, 1]) / s, (m[0, 2] - m[2, 0]) / s]
    else:
        s = math.sqrt(1.0 + m[2, 2] - m[0, 0] - m[1, 1]) * 2
        q = [(m[0, 2] + m[2, 0]) / s, (m[1, 2] + m[2, 1]) / s, 0.25 * s, (m[1, 0] - m[0, 1]) / s]
    q = np.array(q)
    q /= np.linalg.norm(q)
    if q[3] < 0:
        q = -q
    return q


def quat_matrix(q):
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


class Hand:
    """One side of FPHands: rest vertices, weights and bones in Unity numbers."""

    def __init__(self, side, co, faces, weights, bones, uv=None):
        self.side = side                       # "R" or "L"
        self.co = co                           # (n, 3) rest positions
        self.faces = faces                     # triangles, Unity winding
        self.w = weights                       # {bone: (n,) weights}
        self.uv = uv
        self.bones = bones                     # {bone: dict(parent, head, tail, up)} (side-suffixed names)
        self.names = list(bones)
        self.head = {b: np.array(v["head"]) for b, v in bones.items()}
        self.tail = {b: np.array(v["tail"]) for b, v in bones.items()}
        self.dir = {b: (self.tail[b] - self.head[b]) / np.linalg.norm(self.tail[b] - self.head[b]) for b in bones}
        self.up = {}
        for b, v in bones.items():
            u = np.array(v["up"], float)
            u = u - self.dir[b] * np.dot(u, self.dir[b])
            self.up[b] = u / np.linalg.norm(u)
        # flexion turns about cross(up, dir) by a positive angle on both sides (the mirror keeps it)
        self.flex = {b: np.cross(self.up[b], self.dir[b]) for b in bones}
        self.flex = {b: a / np.linalg.norm(a) for b, a in self.flex.items()}
        s = "_" + side
        self.s = s
        # hand axes at rest: fingers along the middle metacarpal, dorsal up, radial towards the thumb
        self.finger_axis = self.dir["palm" + s]
        self.dorsal_axis = self.up["palm" + s]
        rad = self.head["index_01" + s] - self.head["pinky_01" + s]
        rad -= self.finger_axis * np.dot(rad, self.finger_axis) + self.dorsal_axis * np.dot(rad, self.dorsal_axis)
        self.radial_axis = rad / np.linalg.norm(rad)
        # spread: a positive angle moves a finger towards the thumb side
        # (turning about up by +a moves a bone towards its flex axis, which points ulnar on fingers)
        self.spread_sign = {b: float(np.sign(np.dot(self.flex[b], self.radial_axis)) or 1.0) for b in bones}
        dom = np.argmax(np.stack([self.w.get(b, np.zeros(len(co))) for b in self.names], 1), 1)
        self.dominant = np.array(self.names)[dom]

    def b(self, name):
        return name + self.s

    def rest_frame(self):
        """Columns: radial, finger, dorsal axes at rest."""
        return np.stack([self.radial_axis, self.finger_axis, self.dorsal_axis], 1)

    def to_rest(self, p_hand_mm):
        """A point given in the hand frame (mm: +x radial, +y fingers, +z dorsal, wrist origin) at rest."""
        p = np.asarray(p_hand_mm, float) / 1000.0
        return self.head["wrist" + self.s] + self.rest_frame() @ p

    def fk(self, R, t, ang, forearm=None):
        """
        Pose from the hand's rotation R (applied to the rest hand), the posed wrist head t, joint angles
        ang {short bone name: (flex, spread[, twist])} in degrees and the forearm rotation (defaults to R).
        Returns D, P: {bone: 3x3}, {bone: head position}.
        """
        s = self.s
        D, P = {}, {}
        D["wrist" + s] = R
        P["wrist" + s] = np.asarray(t, float)
        D["palm" + s] = R
        P["palm" + s] = P["wrist" + s] + R @ (self.head["palm" + s] - self.head["wrist" + s])
        Rf = R if forearm is None else forearm
        D["forearm" + s] = Rf
        P["forearm" + s] = P["wrist" + s] - Rf @ (self.head["wrist" + s] - self.head["forearm" + s])
        for chain in CHAINS.values():
            parent = "palm" + s
            for short in chain:
                bn = short + s
                a = ang.get(short, (0.0, 0.0))
                local = rot(self.flex[bn], a[0])
                if len(a) > 1 and a[1]:
                    local = local @ rot(self.up[bn], a[1] * self.spread_sign[bn])
                if len(a) > 2 and a[2]:
                    local = local @ rot(self.dir[bn], a[2])
                D[bn] = D[parent] @ local
                P[bn] = P[parent] + D[parent] @ (self.head[bn] - self.head[parent])
                parent = bn
        return D, P

    def skin(self, D, P, idx=None):
        co = self.co if idx is None else self.co[idx]
        out = np.zeros_like(co)
        for bn, w in self.w.items():
            ww = w if idx is None else w[idx]
            nz = ww > 0
            if not nz.any():
                continue
            out[nz] += ww[nz, None] * ((co[nz] - self.head[bn]) @ D[bn].T + P[bn])
        return out


def load(fbx_path, rig_path):
    """Imports FPHands.fbx into the current scene and returns {"R": Hand, "L": Hand} and the objects."""
    rig = json.load(open(rig_path))
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=fbx_path)
    new = [o for o in bpy.data.objects if o not in before]
    hands, objs = {}, {}
    for side in "RL":
        ob = next(o for o in new if o.type == "MESH" and o.name.startswith("Hand_" + side))
        me = ob.data
        mw = np.array(ob.matrix_world)
        co = np.empty(len(me.vertices) * 3)
        me.vertices.foreach_get("co", co)
        co = co.reshape(-1, 3) @ mw[:3, :3].T + mw[:3, 3]
        co = co @ BM.T
        me.calc_loop_triangles()
        tri = np.empty(len(me.loop_triangles) * 3, dtype=np.int64)
        me.loop_triangles.foreach_get("vertices", tri)
        tri = tri.reshape(-1, 3)[:, ::-1]
        names = {g.index: g.name for g in ob.vertex_groups}
        w = {}
        for v in me.vertices:
            for g in v.groups:
                n = names[g.group]
                w.setdefault(n, np.zeros(len(me.vertices)))[v.index] = g.weight
        tot = sum(w.values())
        for n in w:
            w[n] = w[n] / np.maximum(tot, 1e-9)
        bones = {n: v for n, v in rig["bones"].items() if n.endswith("_" + side)}
        hands[side] = Hand(side, co, tri, w, bones)
        objs[side] = ob
    # the rest geometry must agree with the rig file the poses are written against
    for side, h in hands.items():
        wr = h.head["wrist_" + side]
        near = h.co[np.linalg.norm(h.co - wr, axis=1) < 0.06]
        assert len(near) > 20, "FPHands.fbx rest pose does not sit on the rig file's wrist (%s)" % side
    return hands, objs, new

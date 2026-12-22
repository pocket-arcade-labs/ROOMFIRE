using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Roomfire.CameraRig;
using Roomfire.Weapons;
using UnityEditor;
using UnityEngine;

namespace Roomfire.Tests
{
    /// <summary>
    /// The weapons as Unity imports them, against their rig files: the one check that runs Unity's own
    /// FBX importer. WeaponRig instantiates the imported model at identity under the view-model root and
    /// WeaponEffects puts the muzzle and ejection port there at the rig's muzzle and eject (ProjectSetup
    /// copies them), so the rig numbers, the builder's turn for Unity and the importer's axis conversion
    /// must all agree: the muzzle socket on the barrel's front face, the model the right length, the
    /// right way up and not mirrored, and the hip pose keeping the muzzle on a 16:9 and a 19.5:9 screen
    /// through the view-model camera, the way ViewModelMotion places it. A model turned round, upside
    /// down, mirrored or in the wrong units, or a socket from the butt, fails here, not on the phone.
    /// CI is the only Unity the project has, so every failure prints the imported LOD0 bounds, and
    /// <see cref="ImportFitsTheRigUnturned"/> names the turns or mirrors that fit a wrong import
    /// (the import these tests failed on from 6c7ed4c to build #11 was turned half about y:
    /// ArtImportRules, DECISIONS 113).
    /// </summary>
    public sealed class WeaponSocketTests
    {
        private static readonly string[] Weapons = { "WaspVK9", "HaldenPDW4", "CorvinAR7", "Bastion12", "TallowDMR", "MorrowM60R" };
        private const string Art = "Assets/Roomfire/Art/Weapons/";

        [System.Serializable]
        private sealed class Part { public string name; public string node; public float[] pivot; }

        [System.Serializable]
        private sealed class Rig
        {
            public float[] muzzle;
            public float[] eject;
            public float[] hip;
            public float[] hipRot;
            public float lengthM;
            public float front;             // model z of the mesh's front face where a part reaches past the muzzle; 0: the muzzle itself
            public Part[] parts;
        }

        private static Vector3 V(float[] a) => new Vector3(a[0], a[1], a[2]);

        private static bool Load(string name, out GameObject model, out Rig rig)
        {
            model = AssetDatabase.LoadAssetAtPath<GameObject>(Art + name + "/" + name + ".fbx");
            string rigPath = Art + name + "/" + name + ".rig.json";
            rig = File.Exists(rigPath) ? JsonUtility.FromJson<Rig>(File.ReadAllText(rigPath)) : null;
            return model != null && rig != null;
        }

        private static Transform Find(Transform t, System.Predicate<Transform> match)
        {
            if (match(t)) return t;
            foreach (Transform c in t)
            {
                var hit = Find(c, match);
                if (hit != null) return hit;
            }
            return null;
        }

        /// <summary>Every vertex of <paramref name="node"/> and its children, in the model root's space.</summary>
        /// <param name="own">Only the part's own mesh, without the parts that hang on it (the belt on its bandoleer).</param>
        private static List<Vector3> Vertices(GameObject model, Transform node, bool own = false)
        {
            var list = new List<Vector3>();
            foreach (var mf in own ? node.GetComponents<MeshFilter>() : node.GetComponentsInChildren<MeshFilter>(true))
            {
                var m = model.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                foreach (var v in mf.sharedMesh.vertices) list.Add(m.MultiplyPoint3x4(v));
            }
            return list;
        }

        private static Bounds BoundsOf(List<Vector3> points)
        {
            var b = new Bounds(points[0], Vector3.zero);
            for (int i = 1; i < points.Count; i++) b.Encapsulate(points[i]);
            return b;
        }

        private static string Describe(Bounds b) =>
            $"min ({b.min.x:F4}, {b.min.y:F4}, {b.min.z:F4}) max ({b.max.x:F4}, {b.max.y:F4}, {b.max.z:F4})";

        private static float Nearest(List<Vector3> points, Vector3 p)
        {
            float best = float.MaxValue;
            foreach (var v in points) best = Mathf.Min(best, (v - p).sqrMagnitude);
            return Mathf.Sqrt(best);
        }

        private static List<Vector3> Lod0(GameObject model, string name)
        {
            var lod0 = Find(model.transform, t => t.name.EndsWith("_LOD0"));
            Assert.IsNotNull(lod0, name + ": no _LOD0 node");
            var verts = Vertices(model, lod0);
            Assert.That(verts.Count, Is.GreaterThan(0), name + ": LOD0 has no vertices");
            return verts;
        }

        /// <summary>
        /// WeaponRig instantiates the prefab with Instantiate(prefab, root, false), which keeps the prefab
        /// root's own transform, and every other test here measures in that root's space. A root that took
        /// the axis conversion or the file's units as a rotation or scale (an importer setting changed)
        /// would pass them all and still be wrong in the game: the root must be identity.
        /// </summary>
        [Test]
        public void ImportedModelRootIsIdentity([ValueSource(nameof(Weapons))] string name)
        {
            if (!Load(name, out var model, out _)) Assert.Ignore(name + " is not built");
            var t = model.transform;
            Assert.That(t.localPosition.magnitude, Is.LessThan(1e-4f), $"{name}: root at {t.localPosition}");
            Assert.That(Quaternion.Angle(t.localRotation, Quaternion.identity), Is.LessThan(0.01f), $"{name}: root turned {t.localEulerAngles}");
            Assert.That((t.localScale - Vector3.one).magnitude, Is.LessThan(1e-4f), $"{name}: root scaled {t.localScale}");
        }

        [Test]
        public void MuzzleSocketIsOnTheFrontOfTheImportedMesh([ValueSource(nameof(Weapons))] string name)
        {
            if (!Load(name, out var model, out var rig)) Assert.Ignore(name + " is not built");
            var verts = Lod0(model, name);
            var b = BoundsOf(verts);
            var muzzle = V(rig.muzzle);
            string lod0 = $"; imported LOD0 bounds {Describe(b)}, muzzle socket ({muzzle.x:F4}, {muzzle.y:F4}, {muzzle.z:F4})";

            // Units: the imported model is as long as the builder measured it (a centimetre or inch import
            // is 100 or 39 times off).
            Assert.That(b.size.z, Is.EqualTo(rig.lengthM).Within(0.005f), $"{name}: imported length {b.size.z:F4} m, rig says {rig.lengthM:F4} m" + lod0);
            // Turned round: the muzzle socket is on the mesh's front face (+z), not 0.2-1.1 m away at the butt.
            // Where a part reaches past the muzzle, the rig says how far ("front"): the pump gun's sling stud.
            float front = rig.front > 0f ? rig.front : muzzle.z;
            Assert.That(front - muzzle.z, Is.InRange(0f, 0.02f), $"{name}: the front {front:F4} is not just past the muzzle {muzzle.z:F4}");
            Assert.That(Mathf.Abs(front - b.max.z), Is.LessThan(0.003f), $"{name}: front z {front:F4} vs mesh front {b.max.z:F4} (rear {b.min.z:F4})" + lod0);
            Assert.That(muzzle.x, Is.InRange(b.min.x, b.max.x), name + ": muzzle x outside the mesh" + lod0);
            Assert.That(muzzle.y, Is.InRange(b.min.y, b.max.y), name + ": muzzle y outside the mesh" + lod0);
            // Upside down: the socket on the bore sits on the barrel's end (within 14 mm on all six); with
            // the model flipped it is 30-61 mm from any vertex.
            float gap = Nearest(verts, muzzle);
            Assert.That(gap, Is.LessThan(0.02f), $"{name}: nearest vertex {gap * 1000f:F1} mm from the muzzle socket" + lod0);

            if (rig.eject != null && rig.eject.Length == 3)
            {
                var e = V(rig.eject);
                string port = $"; ejection port ({e.x:F4}, {e.y:F4}, {e.z:F4})" + lod0;
                Assert.That(e.z, Is.InRange(b.min.z, muzzle.z), name + ": ejection port not between butt and muzzle" + port);
                Assert.That(e.x, Is.GreaterThanOrEqualTo(-0.002f), name + ": ejection port on the left" + port);
                float eg = Nearest(verts, e);
                Assert.That(eg, Is.LessThan(0.015f), $"{name}: ejection port {eg * 1000f:F1} mm from the receiver" + port);
            }
        }

        /// <summary>
        /// Mirrored left to right: the weapons are nearly symmetric, so bounds cannot tell; the parts of a
        /// weapon built in parts can. Each part whose pivot the builder put clearly on one side (the
        /// CorvinAR7's dust cover and magazine release on the right, selector and bolt catch on the left)
        /// must be on that side of the imported model.
        /// </summary>
        [Test]
        public void SidedPartsAreOnTheirSideOfTheImportedModel()
        {
            int checkedParts = 0;
            foreach (var name in Weapons)
            {
                if (!Load(name, out var model, out var rig) || rig.parts == null) continue;
                foreach (var part in rig.parts)
                {
                    if (part.pivot == null || part.pivot.Length != 3 || Mathf.Abs(part.pivot[0]) < 0.005f) continue;
                    var node = Find(model.transform, t => t.name == part.node);
                    Assert.IsNotNull(node, $"{name}: no node {part.node} for part {part.name}");
                    var b = BoundsOf(Vertices(model, node, own: true));
                    string where = $"; {part.name} bounds {Describe(b)}, pivot ({part.pivot[0]:F4}, {part.pivot[1]:F4}, {part.pivot[2]:F4}); " +
                                   $"imported LOD0 bounds {Describe(BoundsOf(Lod0(model, name)))}";
                    Assert.That(Mathf.Sign(b.center.x), Is.EqualTo(Mathf.Sign(part.pivot[0])),
                        $"{name}: {part.name} centre x {b.center.x:F4}, pivot x {part.pivot[0]:F4}: the model is mirrored" + where);
                    Assert.That(b.center.x, Is.EqualTo(part.pivot[0]).Within(0.005f), $"{name}: {part.name} is not at its pivot's side" + where);
                    checkedParts++;
                }
            }
            if (checkedParts == 0) Assert.Ignore("no weapon is built in parts with a part on one side");
        }

        /// <summary>The ways an import can be the rig's model turned or mirrored: each scales the model's axes.</summary>
        private static readonly (string Name, Vector3 Axes)[] Candidates =
        {
            ("as built (identity)", new Vector3(1f, 1f, 1f)),
            ("turned half about y", new Vector3(-1f, 1f, -1f)),
            ("mirrored in x", new Vector3(-1f, 1f, 1f)),
            ("mirrored in z", new Vector3(1f, 1f, -1f)),
            ("point inversion", new Vector3(-1f, -1f, -1f)),
        };

        /// <summary>
        /// How well the import fits the rig's model with its axes scaled by <paramref name="axes"/>: the worst
        /// of the rig's expectations, each miss over its tolerance (1 = at the tolerance): the muzzle socket (or
        /// the rig's "front") on the mesh's front face (3 mm), the socket on the barrel's end (nearest vertex,
        /// 20 mm), the ejection port on the receiver (15 mm), each part built on one side on that side (centre x
        /// at its pivot's, 5 mm).
        /// </summary>
        private static float FitScore(GameObject model, Rig rig, List<Vector3> verts, Bounds b, Vector3 axes, out string detail)
        {
            var parts = new List<string>();
            float worst = 0f;
            void Miss(string what, float metres, float tolerance)
            {
                worst = Mathf.Max(worst, metres / tolerance);
                parts.Add($"{what} {metres * 1000f:F1} mm");
            }
            var muzzle = Vector3.Scale(axes, V(rig.muzzle));
            float front = axes.z * (rig.front > 0f ? rig.front : rig.muzzle[2]);
            Miss("front", Mathf.Abs(front - (axes.z > 0f ? b.max.z : b.min.z)), 0.003f);
            Miss("muzzle", Nearest(verts, muzzle), 0.02f);
            if (rig.eject != null && rig.eject.Length == 3) Miss("port", Nearest(verts, Vector3.Scale(axes, V(rig.eject))), 0.015f);
            if (rig.parts != null)
                foreach (var part in rig.parts)
                {
                    if (part.pivot == null || part.pivot.Length != 3 || Mathf.Abs(part.pivot[0]) < 0.005f) continue;
                    var node = Find(model.transform, t => t.name == part.node);
                    if (node == null) continue;
                    Miss(part.name, Mathf.Abs(BoundsOf(Vertices(model, node, own: true)).center.x - axes.x * part.pivot[0]), 0.005f);
                }
            detail = string.Join(", ", parts);
            return worst;
        }

        /// <summary>
        /// The import is the rig's model as built: not turned or mirrored. Scores the import against the rig as
        /// each candidate turn or mirror of it (<see cref="FitScore"/>) and prints them all with the LOD0 bounds
        /// and every candidate that fits (score at most 1), so a wrong import names the transforms that fit it.
        /// A weapon without parts on one side barely tells a mirror in x from the model as built, or a mirror in
        /// z from a half turn about y: on build #11's import the half turn fitted all six and the model as built
        /// none, and a mirror in z fitted too on all but the CorvinAR7 and the MorrowM60R (DECISIONS 113).
        /// </summary>
        [Test]
        public void ImportFitsTheRigUnturned([ValueSource(nameof(Weapons))] string name)
        {
            if (!Load(name, out var model, out var rig)) Assert.Ignore(name + " is not built");
            var verts = Lod0(model, name);
            var b = BoundsOf(verts);
            var scores = new float[Candidates.Length];
            var lines = new List<string>();
            var fits = new List<string>();
            for (int i = 0; i < Candidates.Length; i++)
            {
                scores[i] = FitScore(model, rig, verts, b, Candidates[i].Axes, out var detail);
                if (scores[i] <= 1f) fits.Add(Candidates[i].Name);
                lines.Add($"{Candidates[i].Name} {scores[i]:F2} ({detail})");
            }
            string report = $"{name}: imported LOD0 bounds {Describe(b)}; fit to the rig (1 = at the tolerance): " +
                            string.Join("; ", lines) + "; fits: " + (fits.Count > 0 ? string.Join(", ", fits) : "none");
            TestContext.WriteLine(report);
            Assert.That(scores[0], Is.LessThanOrEqualTo(1f), report);
        }

        [Test]
        public void HipPoseKeepsTheMuzzleOnScreen([ValueSource(nameof(Weapons))] string name,
                                                  [Values(16f / 9f, 19.5f / 9f)] float aspect)
        {
            string path = Art + name + "/" + name + ".rig.json";
            if (!File.Exists(path)) Assert.Ignore(name + " is not built");
            var rig = JsonUtility.FromJson<Rig>(File.ReadAllText(path));
            // ViewModelMotion at rest: localPosition = the hip for this screen, localRotation = Euler(hipRot).
            var hip = ViewModelMotion.HipForAspect(V(rig.hip), aspect);
            var p = hip + Quaternion.Euler(V(rig.hipRot)) * V(rig.muzzle);
            Assert.That(p.z, Is.GreaterThan(0.05f), name + ": muzzle behind the eye");
            float tanV = Mathf.Tan(ArRig.ViewModelFov * 0.5f * Mathf.Deg2Rad);
            float sx = p.x / (p.z * tanV * aspect), sy = p.y / (p.z * tanV);   // -1..1 across the screen
            // At least 5% of the screen from every edge.
            Assert.That(Mathf.Abs(sx), Is.LessThan(0.9f), $"{name}: muzzle at {50 + 50 * sx:F0}% of the width on {aspect:F2}:1");
            Assert.That(Mathf.Abs(sy), Is.LessThan(0.9f), $"{name}: muzzle at {50 - 50 * sy:F0}% of the height on {aspect:F2}:1");
        }
    }
}

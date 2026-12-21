using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Roomfire.Core;
using UnityEditor;
using UnityEngine;

namespace Roomfire.Tests
{
    /// <summary>
    /// The first-person hands as Unity imports them, against their rig file: the hands' counterpart of
    /// WeaponSocketTests. HandPoses.json (every weapon's grip, support and reload poses) and the hand pose
    /// solver work in the rig's 'Unity model space of FPHands.fbx'; ViewModelHands puts each forearm at its
    /// pose's position and turns every bone from its bind pose, so the import's bones and skin must be where
    /// the rig says or every pose lands wrong. FPHands.fbx is a Blender export with the weapons' axes and
    /// importer settings: Unity imported it with the same half turn about y as them until ArtImportRules
    /// turned it back, as these tests measured on their first run (4aa7bd1: as built 0.0 mm, turned half
    /// about y 979 mm; DECISIONS 113). Nothing else tests the hands' import. Measured in the rest pose: the
    /// imported prefab's own transforms (the poses are written to instances at runtime, never to the asset)
    /// and, independently, each skin's bind poses.
    /// Every message lists each candidate turn or mirror of the rig against the import and the ones that fit.
    /// </summary>
    public sealed class FPHandsImportTests
    {
        private const string Fbx = "Assets/Roomfire/Art/Hands/FPHands.fbx";
        private const float Tolerance = 0.002f;

        private static readonly (string Name, Vector3 Axes)[] Candidates =
        {
            ("as built (identity)", new Vector3(1f, 1f, 1f)),
            ("turned half about y", new Vector3(-1f, 1f, -1f)),
            ("mirrored in x", new Vector3(-1f, 1f, 1f)),
            ("mirrored in z", new Vector3(1f, 1f, -1f)),
            ("point inversion", new Vector3(-1f, -1f, -1f)),
        };

        /// <summary>The rig file beside the FBX: FPHands.rig.json, bone heads in the FBX's Unity model space.</summary>
        private static string RigPath => Path.Combine(Path.GetDirectoryName(Fbx), Path.GetFileNameWithoutExtension(Fbx) + ".rig.json").Replace('\\', '/');

        private static bool Load(out GameObject model, out Dictionary<string, Vector3> heads)
        {
            model = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);
            heads = new Dictionary<string, Vector3>();
            if (model == null || !File.Exists(RigPath)) return false;
            var bones = JsonLite.Get(JsonLite.Parse(File.ReadAllText(RigPath)), "bones");
            foreach (var name in JsonLite.Keys(bones))
            {
                var h = JsonLite.Floats(JsonLite.Get(JsonLite.Get(bones, name), "head"));
                if (h != null && h.Length == 3) heads[name] = new Vector3(h[0], h[1], h[2]);
            }
            return heads.Count > 0;
        }

        private static string F(Vector3 v) => $"({v.x:F4}, {v.y:F4}, {v.z:F4})";

        /// <summary>
        /// Each candidate's worst distance between the imported bone positions and the rig's heads with their
        /// axes scaled by it, as lines for a message ending with every candidate within the tolerance.
        /// </summary>
        private static void Fit(Dictionary<string, Vector3> imported, Dictionary<string, Vector3> heads, out float[] worst, out string report)
        {
            worst = new float[Candidates.Length];
            var lines = new List<string>();
            var fits = new List<string>();
            for (int i = 0; i < Candidates.Length; i++)
            {
                string at = "";
                foreach (var kv in imported)
                {
                    float d = (kv.Value - Vector3.Scale(Candidates[i].Axes, heads[kv.Key])).magnitude;
                    if (d >= worst[i]) { worst[i] = d; at = kv.Key; }
                }
                if (worst[i] <= Tolerance) fits.Add(Candidates[i].Name);
                lines.Add($"{Candidates[i].Name} {worst[i] * 1000f:F1} mm (worst {at})");
            }
            report = string.Join("; ", lines) + "; fits: " + (fits.Count > 0 ? string.Join(", ", fits) : "none");
        }

        [Test]
        public void BonesAreAtTheRigsHeads()
        {
            if (!Load(out var model, out var heads)) Assert.Ignore("the hands are not built");
            var root = model.transform;
            var byName = new Dictionary<string, Transform>();
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
                if (t != root && !byName.ContainsKey(t.name)) byName.Add(t.name, t);

            // The rest pose: each bone's position in the model root's space.
            var imported = new Dictionary<string, Vector3>();
            var missing = new List<string>();
            foreach (var bone in heads.Keys)
            {
                if (byName.TryGetValue(bone, out var t)) imported[bone] = root.InverseTransformPoint(t.position);
                else missing.Add(bone);
            }
            Assert.That(missing, Is.Empty, "FPHands.fbx has no bone " + string.Join(", ", missing));
            Fit(imported, heads, out var worst, out var report);
            string sample = "; forearm_R imported " + F(imported["forearm_R"]) + ", rig " + F(heads["forearm_R"]);
            TestContext.WriteLine("FPHands bones (transforms): " + report + sample);
            Assert.That(worst[0], Is.LessThanOrEqualTo(Tolerance), "FPHands bones (transforms) against the rig's heads: " + report + sample);
        }

        [Test]
        public void BindPosesAreAtTheRigsHeads()
        {
            if (!Load(out var model, out var heads)) Assert.Ignore("the hands are not built");
            var root = model.transform;
            // Where each skin was bound to each bone, as ViewModelHands reads the rest rotations: root from
            // renderer times the inverse bind pose is the bone's bind frame in the root's space.
            var imported = new Dictionary<string, Vector3>();
            int skins = 0;
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (mesh == null) continue;
                skins++;
                var bindposes = mesh.bindposes;
                var bones = smr.bones;
                Matrix4x4 rootFromRenderer = root.worldToLocalMatrix * smr.transform.localToWorldMatrix;
                for (int k = 0; k < bones.Length && k < bindposes.Length; k++)
                {
                    if (bones[k] == null || !heads.ContainsKey(bones[k].name) || imported.ContainsKey(bones[k].name)) continue;
                    imported[bones[k].name] = (rootFromRenderer * bindposes[k].inverse).GetColumn(3);
                }
            }
            Assert.That(skins, Is.GreaterThan(0), "FPHands.fbx has no skinned mesh");
            Assert.That(imported.Count, Is.EqualTo(heads.Count), $"FPHands skins are bound to {imported.Count} of the rig's {heads.Count} bones");
            Fit(imported, heads, out var worst, out var report);
            TestContext.WriteLine("FPHands bind poses: " + report);
            Assert.That(worst[0], Is.LessThanOrEqualTo(Tolerance), "FPHands bind poses against the rig's heads: " + report);
        }

        /// <summary>
        /// Each hand's mesh, in its bind pose, on its own side (Hand_R wholly at +x, Hand_L at -x) and around its
        /// own bones: every one of that side's rig heads inside the mesh's box.
        /// </summary>
        [Test]
        public void EachHandsMeshIsOnItsSideAroundItsBones([Values("Hand_R", "Hand_L")] string hand)
        {
            if (!Load(out var model, out var heads)) Assert.Ignore("the hands are not built");
            SkinnedMeshRenderer smr = null;
            foreach (var r in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (r.name == hand) smr = r;
            Assert.IsNotNull(smr, "FPHands.fbx has no skinned mesh " + hand);
            Matrix4x4 m = model.transform.worldToLocalMatrix * smr.transform.localToWorldMatrix;
            var verts = smr.sharedMesh.vertices;
            var b = new Bounds(m.MultiplyPoint3x4(verts[0]), Vector3.zero);
            foreach (var v in verts) b.Encapsulate(m.MultiplyPoint3x4(v));
            string side = hand.EndsWith("_R") ? "_R" : "_L";

            var lines = new List<string>();
            int[] outside = new int[Candidates.Length];
            for (int i = 0; i < Candidates.Length; i++)
            {
                float far = 0f;
                foreach (var kv in heads)
                {
                    if (!kv.Key.EndsWith(side)) continue;
                    var p = Vector3.Scale(Candidates[i].Axes, kv.Value);
                    float d = (b.ClosestPoint(p) - p).magnitude;
                    if (d > Tolerance) outside[i]++;
                    far = Mathf.Max(far, d);
                }
                lines.Add($"{Candidates[i].Name}: {outside[i]} heads outside, farthest {far * 1000f:F1} mm");
            }
            string report = $"{hand} bind-pose bounds min {F(b.min)} max {F(b.max)}; the rig's {side} heads against it as " + string.Join("; ", lines);
            TestContext.WriteLine(report);
            if (side == "_R") Assert.That(b.min.x, Is.GreaterThan(0f), hand + " is not wholly on the right (+x): " + report);
            else Assert.That(b.max.x, Is.LessThan(0f), hand + " is not wholly on the left (-x): " + report);
            Assert.That(outside[0], Is.EqualTo(0), hand + " does not hold its bones: " + report);
        }
    }
}

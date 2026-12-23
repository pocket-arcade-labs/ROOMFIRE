using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.Enemies;
using UnityEditor;
using UnityEngine;

namespace Roomfire.Tests
{
    /// <summary>
    /// The three drones as Unity imports them, moved by <see cref="EnemyRig"/>: every part and point is
    /// there, plain (no turn or scale of its own) and readable; each machine faces +z, stands on its feet at
    /// its definition's height and has its right on the right; feet on the ground stay put while the body
    /// walks over them, and never sink; the ram arrives on the frame the blow lands; a shot meets the mesh.
    /// </summary>
    public sealed class EnemyRigTests
    {
        private const string Art = "Assets/Roomfire/Art/Enemies/";
        private const float Step = 1f / 60f;

        private static readonly EnemyKind[] Kinds = { EnemyKind.Skitter, EnemyKind.Warden, EnemyKind.Breacher };

        private GameObject _host;

        [TearDown]
        public void Clean()
        {
            if (_host != null) Object.DestroyImmediate(_host);
        }

        private static GameObject Model(EnemyKind kind)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Art + kind + "/" + kind + ".fbx");
            Assert.IsNotNull(model, "no imported model for " + kind);
            return model;
        }

        private EnemyRig Rig(EnemyKind kind, out Transform root, out Transform model, out float height)
        {
            var def = EnemyDefinition.CreateDefault(kind);
            height = def.BodyHeight;
            Object.DestroyImmediate(def);
            _host = new GameObject("Host");
            root = _host.transform;
            root.position = new Vector3(0f, height, 0f);
            model = Object.Instantiate(Model(kind), root, false).transform;
            var rig = new EnemyRig(kind, root, model, height);
            rig.Restore(0f);
            return rig;
        }

        [Test]
        public void EveryPartIsThereAndPlain([ValueSource(nameof(Kinds))] EnemyKind kind)
        {
            var root = Model(kind).transform;
            Assert.Less(Quaternion.Angle(root.localRotation, Quaternion.identity), 0.01f, "root turned");
            Assert.Less((root.localScale - Vector3.one).magnitude, 1e-4f, "root scaled");
            foreach (var name in EnemyRig.PartsOf(kind))
            {
                var t = root.Find(name);
                Assert.IsNotNull(t, kind + " has no part " + name);
                Assert.Less(Quaternion.Angle(t.localRotation, Quaternion.identity), 0.05f, name + " has a turn of its own");
                Assert.Less((t.localScale - Vector3.one).magnitude, 1e-3f, name + " is scaled");
                var mesh = t.GetComponent<MeshFilter>().sharedMesh;
                Assert.IsTrue(mesh.isReadable, name + "'s mesh is not readable (ArtImportRules)");
                Assert.AreEqual(1, mesh.subMeshCount, name + " has more than one material");
                string slot = t.GetComponent<MeshRenderer>().sharedMaterial.name;
                Assert.IsTrue(slot == kind.ToString() || slot == "DroneSensor" || slot == "DroneCore", name + " has the material " + slot);
            }
            foreach (var name in EnemyRig.PointsOf(kind)) Assert.IsNotNull(root.Find(name), kind + " has no point " + name);
        }

        [Test]
        public void FacesForwardAndStandsOnItsFeet([ValueSource(nameof(Kinds))] EnemyKind kind)
        {
            Rig(kind, out _, out var model, out float height);
            Assert.Greater(model.Find("Telegraph").localPosition.z, 0.1f, "the sensor looks forward");
            var renderers = model.GetComponentsInChildren<MeshRenderer>();
            var box = renderers[0].bounds;
            foreach (var r in renderers) box.Encapsulate(r.bounds);
            TestContext.WriteLine($"{kind}: {box.min:F3} to {box.max:F3}");
            if (kind == EnemyKind.Warden)
            {
                Assert.Greater(model.Find("RotorR").localPosition.x, 0.05f);
                Assert.Greater(model.Find("Muzzle").localPosition.z, 0.1f);
                return;
            }
            foreach (var name in EnemyRig.PointsOf(kind))
                Assert.AreEqual(-height, model.Find(name).localPosition.y, 0.002f, name + " is not on the floor");
            Assert.AreEqual(0f, box.min.y, 0.006f, "stands in or over the floor");
            Assert.Greater(model.Find(kind == EnemyKind.Skitter ? "FootFR" : "SoleR").localPosition.x, 0.05f, "right is right");
            if (kind == EnemyKind.Breacher)
            {
                Assert.Less(model.Find("WeakPoint").localPosition.z, -0.1f, "the power cell is at the back");
                Assert.Greater(model.Find("ArmR").localPosition.x, 0.1f);
            }
        }

        [TestCase(EnemyKind.Skitter, 1.6f)]
        [TestCase(EnemyKind.Breacher, 0.45f)]
        public void FeetStayPutAndNeverSink(EnemyKind kind, float speed)
        {
            var rig = Rig(kind, out var root, out var model, out _);
            int legs = kind == EnemyKind.Skitter ? 4 : 2;
            var last = new Vector3[legs];
            var foot = new Transform[legs];
            var sole = new Vector3[legs];
            for (int i = 0; i < legs; i++)
            {
                string point = EnemyRig.PointsOf(kind)[i];
                foot[i] = model.Find(kind == EnemyKind.Skitter ? "Leg" + point.Substring(4) + "_Lower" : "Leg" + point.Substring(4) + "_Foot");
                sole[i] = Model(kind).transform.Find(point).localPosition - Model(kind).transform.Find(foot[i].name).localPosition;
                last[i] = foot[i].TransformPoint(sole[i]);
            }
            float slid = 0f, travelled = 0f, lifted = 0f;
            int planted = 0;
            for (int f = 0; f < 240; f++)
            {
                root.position += Vector3.forward * (speed * Step);
                rig.Tick(Step, new EnemyMotion { FloorY = 0f, LookAt = new Vector3(0f, 1.6f, 20f), Windup = -1f });
                if (f < 30) { for (int i = 0; i < legs; i++) last[i] = foot[i].TransformPoint(sole[i]); continue; } // off the mark
                travelled += speed * Step;
                for (int i = 0; i < legs; i++)
                {
                    Vector3 p = foot[i].TransformPoint(sole[i]);
                    Assert.Greater(p.y, -0.004f, foot[i].name + " sank into the floor");
                    lifted = Mathf.Max(lifted, p.y);
                    if (p.y < 0.001f && last[i].y < 0.001f)
                    {
                        planted++;
                        slid += new Vector2(p.x - last[i].x, p.z - last[i].z).magnitude;
                    }
                    last[i] = p;
                }
            }
            TestContext.WriteLine($"{kind}: planted {planted} foot-frames, slid {slid * 1000f:F1} mm over {travelled:F2} m, lifted {lifted * 1000f:F0} mm");
            Assert.Greater(planted, 210 * legs / 4, "feet are hardly ever on the ground");
            Assert.Less(slid / legs, travelled * 0.02f, "planted feet slide");
            Assert.Greater(lifted, 0.02f, "feet drag");
        }

        [Test]
        public void TheRamLandsWithTheBlow()
        {
            var rig = Rig(EnemyKind.Breacher, out _, out var model, out _);
            var ram = model.Find("RamHead");
            float rest = ram.localPosition.z, back = rest, full = 0f;
            var m = new EnemyMotion { FloorY = 0f, LookAt = new Vector3(0f, 1.6f, 1f) };
            for (float t = Step; t <= 0.8f + 1e-4f; t += Step)
            {
                m.Windup = Mathf.Min(1f, t / 0.8f);
                rig.Tick(Step, m);
                back = Mathf.Min(back, ram.localPosition.z);
                full = ram.localPosition.z;
            }
            rig.Attack();
            m.Windup = -1f;
            rig.Tick(Step, m);
            full = Mathf.Max(full, ram.localPosition.z);
            Assert.Less(back, rest - 0.06f, "no wind-up to read");
            Assert.Greater(full, rest + 0.15f, "the ram does not reach out");
            for (int i = 0; i < 90; i++) rig.Tick(Step, m);
            Assert.AreEqual(rest, ram.localPosition.z, 0.05f, "the ram does not come back");
        }

        [Test]
        public void ShotsMeetTheMesh([ValueSource(nameof(Kinds))] EnemyKind kind)
        {
            var rig = Rig(kind, out var root, out var model, out _);
            var body = model.Find("Body").GetComponent<MeshRenderer>().bounds;
            var from = body.center + new Vector3(0f, 0f, 2f);
            Assert.IsTrue(rig.Trace(new Ray(from, Vector3.back), 5f, out Vector3 point, out Vector3 normal, out Transform part), "a shot at the middle misses");
            Assert.IsNotNull(part);
            Assert.Less(Vector3.Dot(normal, Vector3.back), 0f, "the face looks away from the shot");
            Assert.AreEqual(1f, normal.magnitude, 1e-3f);
            Assert.That(point.z, Is.InRange(root.position.z - 0.1f, root.position.z + 0.5f));
            Assert.IsFalse(rig.Trace(new Ray(from + Vector3.up * 3f, Vector3.back), 5f, out _, out _, out _), "a shot over it hits");
        }

        [Test]
        public void AWardenKeepsInFrontOfAWall()
        {
            var wall = new RoomWall { Center = new Vector3(0f, 1.2f, 2f), Normal = Vector3.back, Right = Vector3.left, HalfWidth = 1.5f, HalfHeight = 1.2f };
            var ctx = new PveContext { Walls = new List<RoomWall> { wall } };
            Assert.AreEqual(1.6f, ctx.InRoom(Vector3.zero, new Vector3(0f, 0f, 3f), 0.4f).z, 1e-3f, "it goes through the wall");
            foreach (var free in new[] { new Vector3(0f, 0f, 1.5f), new Vector3(3f, 0f, 3f), new Vector3(0f, 0f, -3f) })
                Assert.AreEqual(free, ctx.InRoom(Vector3.zero, free, 0.4f), "a wall that is not in the way");
            Assert.AreEqual(3f, ctx.InRoom(new Vector3(0f, 0f, 2.5f), new Vector3(0f, 0f, 3f), 0.4f).z, 1e-3f, "the player stands behind the plane, so the plane is wrong");
        }
    }
}

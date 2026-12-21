using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.Weapons;
using UnityEditor;
using UnityEngine;

namespace Roomfire.Tests
{
    /// <summary>
    /// One shot's recoil on screen, through ViewModelMotion's own kick, settle and pivot code, on the
    /// weapons as Unity imports them at their rig hip and aim poses. Turned about the trigger, the receiver
    /// and rear sight moved further on screen than the muzzle on every weapon and the shot read as coming
    /// from the back of the gun; turned about the shoulder (the wrist for the pistol), the muzzle leads at
    /// the hip. Aimed, the rear sight is a few centimetres from the eye and the shoulder 10 cm behind it,
    /// so the long guns turn about the line of sight by the rear sight instead (RecoilProfile.AimPivotDepth).
    /// </summary>
    public sealed class WeaponRecoilTests
    {
        private static readonly string[] Weapons = { "WaspVK9", "HaldenPDW4", "CorvinAR7", "Bastion12", "TallowDMR", "MorrowM60R" };
        private static readonly Dictionary<string, WeaponClass> Class = new Dictionary<string, WeaponClass>
        {
            { "WaspVK9", WeaponClass.Sidearm }, { "HaldenPDW4", WeaponClass.Smg }, { "CorvinAR7", WeaponClass.AssaultRifle },
            { "Bastion12", WeaponClass.Shotgun }, { "TallowDMR", WeaponClass.Marksman }, { "MorrowM60R", WeaponClass.Lmg },
        };
        private const string Art = "Assets/Roomfire/Art/Weapons/";
        private const float Aspect = 19.5f / 9f;
        private const float ScreenHeight = 1080f;

        [System.Serializable]
        private sealed class Rig
        {
            public float[] muzzle;
            public float[] hip;
            public float[] hipRot;
            public float[] aim;
            public float[] aimRot;
        }

        private static Vector3 V(float[] a) => a != null && a.Length == 3 ? new Vector3(a[0], a[1], a[2]) : Vector3.zero;

        /// <summary>A view-model camera space point in pixels from the screen centre (x right, y up).</summary>
        private static Vector2 ScreenPx(Vector3 p)
        {
            float tanV = Mathf.Tan(ArRig.ViewModelFov * 0.5f * Mathf.Deg2Rad);
            return new Vector2(p.x, p.y) / (p.z * tanV) * (ScreenHeight * 0.5f);
        }

        private static bool OnScreen(Vector3 p)
        {
            if (p.z <= 0.01f) return false;
            Vector2 s = ScreenPx(p) / (ScreenHeight * 0.5f);
            return Mathf.Abs(s.x) <= Aspect && Mathf.Abs(s.y) <= 1f;
        }

        [Test]
        public void EveryClassHasAPivotBehindTheTriggerAndAnAimTime()
        {
            foreach (WeaponClass c in System.Enum.GetValues(typeof(WeaponClass)))
            {
                var r = RecoilProfile.For(c);
                Assert.That(r.Pivot.z, Is.LessThan(-0.1f), c + ": recoil pivot not behind the trigger");
                Assert.That(r.Pivot.y, Is.LessThan(0f), c + ": recoil pivot not under the bore");
                Assert.That(WeaponAnimProfile.For(c).AimSeconds, Is.InRange(0.15f, 0.3f), c + ": aim time");
            }
        }

        [Test]
        public void HipRecoilMovesTheMuzzleFurtherThanTheBackOfTheWeapon([ValueSource(nameof(Weapons))] string name)
        {
            OneShot(name, aimed: false);
        }

        [Test]
        public void AimedRecoilMovesTheMuzzleFurtherThanTheBackOfTheWeapon([ValueSource(nameof(Weapons))] string name)
        {
            OneShot(name, aimed: true);
        }

        [Test]
        public void AimedPivotIsOnTheLineOfSightInFrontOfTheEye()
        {
            var r = RecoilProfile.For(WeaponClass.AssaultRifle);
            var aim = new Vector3(0f, -0.1f, 0.29f);
            Vector3 pivot = ViewModelMotion.RecoilPivot(r, aim, Vector3.zero, 1f);
            Vector3 cam = aim + pivot;
            Assert.That(cam.x, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(cam.y, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(cam.z, Is.EqualTo(RecoilProfile.SightPivotDepth).Within(1e-5f));
            Assert.That(ViewModelMotion.RecoilPivot(r, aim, Vector3.zero, 0f), Is.EqualTo(r.Pivot));
            var pistol = RecoilProfile.For(WeaponClass.Sidearm);
            Assert.That(ViewModelMotion.RecoilPivot(pistol, aim, Vector3.zero, 1f), Is.EqualTo(pistol.Pivot));
        }

        /// <summary>
        /// The weapons whose hip leaves nothing behind the trigger on screen, so their back is the rear
        /// quarter of what shows (DECISIONS 105, 108: TallowDMR's hip now shows its rear sight). Any other
        /// weapon that falls back, or one of these that no longer does, fails: the framing moved.
        /// </summary>
        private static readonly HashSet<string> RearQuarterAtHip = new HashSet<string> { "Bastion12" };

        /// <summary>
        /// One shot at the hip (19.5:9 framing) or aimed: the largest on-screen move of the muzzle against
        /// that of every vertex behind the trigger on screen at rest (in front of the near plane), or of the
        /// rear quarter of what is on screen when nothing behind the trigger is.
        /// </summary>
        private static void OneShot(string name, bool aimed)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Art + name + "/" + name + ".fbx");
            string rigPath = Art + name + "/" + name + ".rig.json";
            if (model == null || !File.Exists(rigPath)) Assert.Ignore(name + " is not built");
            var rig = JsonUtility.FromJson<Rig>(File.ReadAllText(rigPath));
            if (aimed && (rig.aim == null || rig.aim.Length != 3)) Assert.Ignore(name + " has no aim pose");

            Transform lod0 = null;
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
                if (t.name.EndsWith("_LOD0")) lod0 = t;
            Assert.IsNotNull(lod0, name + ": no _LOD0 node");
            var verts = new List<Vector3>();
            foreach (var mf in lod0.GetComponentsInChildren<MeshFilter>(true))
            {
                var m = model.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                foreach (var v in mf.sharedMesh.vertices) verts.Add(m.MultiplyPoint3x4(v));
            }

            var recoil = RecoilProfile.For(Class[name]);
            Vector3 basePos = aimed ? V(rig.aim) : ViewModelMotion.HipForAspect(V(rig.hip), Aspect);
            Quaternion baseRot = Quaternion.Euler(aimed ? V(rig.aimRot) : V(rig.hipRot));
            Vector3 pivot = ViewModelMotion.RecoilPivot(recoil, V(rig.aim), V(rig.aimRot), aimed ? 1f : 0f);
            // ViewModelMotion.OnFired: the kick is 0.6 of the hip's when aimed.
            float aimScale = aimed ? 0.6f : 1f;
            Vector3 muzzle = V(rig.muzzle);

            // The back of the weapon: every vertex behind the trigger that is on screen at rest. A hip that
            // leaves all of that under the screen's edge (Bastion12 at its nose-up hip, RearQuarterAtHip) has
            // no back on screen to lead the muzzle, so there the back is the rear quarter of what shows,
            // from its rearmost point to the muzzle.
            var rear = new List<Vector3>();
            var rearRest = new List<Vector2>();
            var shown = new List<Vector3>();
            float zMin = float.MaxValue;
            foreach (var v in verts)
            {
                Vector3 p = basePos + baseRot * v;
                if (!OnScreen(p)) continue;
                shown.Add(v);
                zMin = Mathf.Min(zMin, v.z);
                if (v.z < 0f) { rear.Add(v); rearRest.Add(ScreenPx(p)); }
            }
            Assert.That(shown.Count, Is.GreaterThan(0), name + ": nothing of the weapon on screen");
            bool rearQuarter = rear.Count == 0;
            bool expected = !aimed && RearQuarterAtHip.Contains(name);
            Assert.That(rearQuarter, Is.EqualTo(expected),
                $"{name} {(aimed ? "aimed" : "at the hip")}: {(rearQuarter ? "nothing behind the trigger is on screen, so the back would be the rear quarter" : "the back behind the trigger is on screen")}, " +
                $"expected {(expected ? "the rear quarter" : "the back")} (RearQuarterAtHip)");
            if (rearQuarter)
            {
                float zCut = zMin + 0.25f * (muzzle.z - zMin);
                foreach (var v in shown)
                    if (v.z < zCut) { rear.Add(v); rearRest.Add(ScreenPx(basePos + baseRot * v)); }
            }
            Assert.That(rear.Count, Is.GreaterThan(0), name + ": nothing behind the trigger on screen");

            Spring3 pos = default, rot = default;
            ViewModelMotion.Kick(recoil, aimScale, 0f, 0f, ref pos, ref rot);
            Vector2 muzzleRest = ScreenPx(basePos + baseRot * muzzle);
            float muzzleMax = 0f, rearMax = 0f;
            for (int frame = 0; frame < 18; frame++)
            {
                ViewModelMotion.Settle(recoil, 1f / 60f, ref pos, ref rot);
                ViewModelMotion.TurnAboutPivot(basePos + pos.Value, baseRot, Quaternion.identity, Quaternion.Euler(rot.Value),
                                               pivot, out var lp, out var lr);
                muzzleMax = Mathf.Max(muzzleMax, (ScreenPx(lp + lr * muzzle) - muzzleRest).magnitude);
                for (int i = 0; i < rear.Count; i++)
                    rearMax = Mathf.Max(rearMax, (ScreenPx(lp + lr * rear[i]) - rearRest[i]).magnitude);
            }
            Assert.That(muzzleMax, Is.GreaterThanOrEqualTo(rearMax),
                $"{name} {(aimed ? "aimed" : "at the hip")}: one shot moves the muzzle {muzzleMax:F0} px and the back of the weapon " +
                $"({(rearQuarter ? "rear quarter of what shows" : "behind the trigger")}) {rearMax:F0} px (of {ScreenHeight:F0} px high)");
        }
    }
}

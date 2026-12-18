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
    /// weapons as Unity imports them at their rig hip poses. Turned about the trigger, the receiver and
    /// rear sight moved further on screen than the muzzle on every weapon and the shot read as coming
    /// from the back of the gun; turned about the shoulder (the wrist for the pistol), the muzzle leads.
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
        }

        private static Vector3 V(float[] a) => new Vector3(a[0], a[1], a[2]);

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
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Art + name + "/" + name + ".fbx");
            string rigPath = Art + name + "/" + name + ".rig.json";
            if (model == null || !File.Exists(rigPath)) Assert.Ignore(name + " is not built");
            var rig = JsonUtility.FromJson<Rig>(File.ReadAllText(rigPath));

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
            Vector3 hip = ViewModelMotion.HipForAspect(V(rig.hip), Aspect);
            Quaternion baseRot = Quaternion.Euler(V(rig.hipRot));
            Vector3 muzzle = V(rig.muzzle);

            // The back of the weapon: every vertex behind the trigger that is on screen at rest.
            var rear = new List<Vector3>();
            var rearRest = new List<Vector2>();
            foreach (var v in verts)
            {
                Vector3 p = hip + baseRot * v;
                if (v.z < 0f && OnScreen(p)) { rear.Add(v); rearRest.Add(ScreenPx(p)); }
            }
            Assert.That(rear.Count, Is.GreaterThan(0), name + ": nothing behind the trigger on screen");

            Spring3 pos = default, rot = default;
            ViewModelMotion.Kick(recoil, 1f, 0f, 0f, ref pos, ref rot);
            Vector2 muzzleRest = ScreenPx(hip + baseRot * muzzle);
            float muzzleMax = 0f, rearMax = 0f;
            for (int frame = 0; frame < 18; frame++)
            {
                ViewModelMotion.Settle(recoil, 1f / 60f, ref pos, ref rot);
                ViewModelMotion.TurnAboutPivot(hip + pos.Value, baseRot, Quaternion.identity, Quaternion.Euler(rot.Value),
                                               recoil.Pivot, out var lp, out var lr);
                muzzleMax = Mathf.Max(muzzleMax, (ScreenPx(lp + lr * muzzle) - muzzleRest).magnitude);
                for (int i = 0; i < rear.Count; i++)
                    rearMax = Mathf.Max(rearMax, (ScreenPx(lp + lr * rear[i]) - rearRest[i]).magnitude);
            }
            Assert.That(muzzleMax, Is.GreaterThanOrEqualTo(rearMax),
                $"{name}: one shot moves the muzzle {muzzleMax:F0} px and the back of the weapon {rearMax:F0} px (of {ScreenHeight:F0} px high)");
        }
    }
}

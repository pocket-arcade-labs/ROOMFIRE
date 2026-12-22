using System.IO;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.Weapons;
using UnityEngine;

namespace Roomfire.Tests
{
    /// <summary>The per-weapon settings files: neutral ones change nothing, none touches the rules, the sights stay lined up.</summary>
    public sealed class WeaponSettingsTests
    {
        private const string Folder = "Assets/Roomfire/WeaponSettings/";

        [Test]
        public void EveryWeaponHasAFileAndNoneTouchesItsStats()
        {
            for (int id = WeaponCatalog.WaspSidearm; id <= WeaponCatalog.MorrowLmg; id++)
            {
                string path = Folder + WeaponCatalog.DisplayNames[id].Replace(' ', '_') + ".json";
                Assert.IsTrue(File.Exists(path), path);
                var def = WeaponDefinition.CreateRuntimeDefault(id);
                WeaponSettings.Parse(File.ReadAllText(path)).ApplyTo(def);
                Assert.AreEqual(WeaponCatalog.Get(id), def.Stats, path);
                Object.DestroyImmediate(def);
            }
        }

        [Test]
        public void NeutralSettingsKeepThePose()
        {
            var a = WeaponDefinition.CreateRuntimeDefault(WeaponCatalog.CorvinRifle);
            var b = WeaponDefinition.CreateRuntimeDefault(WeaponCatalog.CorvinRifle);
            WeaponSettings.Parse("{}").ApplyTo(b);
            Assert.AreEqual(1f, b.ViewScale);
            Assert.AreEqual(a.HipPosition, b.HipPosition);
            Assert.AreEqual(a.HipRotation, b.HipRotation);
            Assert.AreEqual(a.AimPosition, b.AimPosition);
            Assert.AreEqual(a.MuzzleOffset, b.MuzzleOffset);
            Object.DestroyImmediate(a);
            Object.DestroyImmediate(b);
        }

        [Test]
        public void SizeKeepsTheSightLineOnTheEye()
        {
            var def = WeaponDefinition.CreateRuntimeDefault(WeaponCatalog.CorvinRifle);
            def.AimRotation = new Vector3(1.5f, 0f, 0f);
            // A sight point on the camera's axis at the built size: aim + R * p = (0, 0, z).
            var turn = Quaternion.Euler(def.AimRotation);
            Vector3 sight = Quaternion.Inverse(turn) * (new Vector3(0f, 0f, 0.3f) - def.AimPosition);
            WeaponSettings.Parse("{\"size\": 1.2, \"aim\": {\"forwardCm\": 3}}").ApplyTo(def);
            Vector3 seen = def.AimPosition + turn * (sight * def.ViewScale);
            Assert.AreEqual(0f, seen.x, 1e-5f);
            Assert.AreEqual(0f, seen.y, 1e-5f);
            Object.DestroyImmediate(def);
        }
    }
}

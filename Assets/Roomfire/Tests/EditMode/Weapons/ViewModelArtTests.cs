using System.Linq;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.Weapons;
using UnityEditor;
using UnityEngine;

namespace Roomfire.Tests
{
    /// <summary>
    /// View-model art loads on equip (DECISIONS 119). Setup Project leaves WeaponDefinition.ViewModelPrefab
    /// empty and names a WeaponViewArt under Resources instead, so the game config, which every scene loads
    /// from Resources, no longer drags every weapon's model and 4K maps into memory. Built here the same
    /// way from the real imported models in a throwaway folder (CI's test run has no Setup Project):
    /// the config's dependency closure holds no model or map, the holder's does, and ViewModelArt loads a
    /// weapon's art on equip and lets the previous one go (pinned default, equipped, one preload).
    /// </summary>
    public sealed class ViewModelArtTests
    {
        private const string Tmp = "Assets/RoomfireViewArtTestTmp";
        private const string ResourcesDir = Tmp + "/Resources";
        private const string Sub = "RfViewArtTest";
        private static readonly (int Id, string Art)[] Weapons =
        {
            (WeaponCatalog.WaspSidearm, "WaspVK9"), (WeaponCatalog.HaldenSmg, "HaldenPDW4"), (WeaponCatalog.CorvinRifle, "CorvinAR7"),
        };

        private static string Fbx(string art) => $"Assets/Roomfire/Art/Weapons/{art}/{art}.fbx";

        [SetUp]
        public void SetUp()
        {
            TearDown();
            AssetDatabase.CreateFolder("Assets", "RoomfireViewArtTestTmp");
            AssetDatabase.CreateFolder(Tmp, "Resources");
            AssetDatabase.CreateFolder(ResourcesDir, Sub);
            ViewModelArt.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            ViewModelArt.Clear();
            if (AssetDatabase.IsValidFolder(Tmp)) AssetDatabase.DeleteAsset(Tmp);
        }

        /// <summary>A definition saved in the throwaway folder, its art named as Setup Project names it.</summary>
        private static WeaponDefinition Definition(int id, string art)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx(art));
            Assert.That(model, Is.Not.Null, "no imported model at " + Fbx(art));
            var holder = ScriptableObject.CreateInstance<WeaponViewArt>();
            holder.Prefab = model;
            AssetDatabase.CreateAsset(holder, $"{ResourcesDir}/{Sub}/{art}.asset");
            var def = ScriptableObject.CreateInstance<WeaponDefinition>();
            def.Stats = WeaponCatalog.Get(id);
            def.ViewArtResource = Sub + "/" + art;
            AssetDatabase.CreateAsset(def, $"{Tmp}/{art}.asset");
            return def;
        }

        /// <summary>What an equip gets that nothing preloaded: it never has to wait.</summary>
        private static GameObject Acquired(WeaponDefinition def)
        {
            Assert.That(ViewModelArt.TryAcquire(def, out var prefab), Is.True, def.name + " is not loading in the background");
            return prefab;
        }

        [Test]
        public void TheConfigNoLongerDependsOnAnyWeaponArt()
        {
            var config = ScriptableObject.CreateInstance<GameConfig>();
            config.Weapons = Weapons.Select(w => Definition(w.Id, w.Art)).ToArray();
            AssetDatabase.CreateAsset(config, Tmp + "/Config.asset");
            AssetDatabase.SaveAssets();

            var deps = AssetDatabase.GetDependencies(Tmp + "/Config.asset", true);
            var art = deps.Where(d => d.StartsWith("Assets/Roomfire/Art/")).ToArray();
            Assert.That(art, Is.Empty, "the config still loads weapon art:\n" + string.Join("\n", art));

            var held = AssetDatabase.GetDependencies($"{ResourcesDir}/{Sub}/WaspVK9.asset", true);
            // (the maps hang off the model's remapped material, which only Setup Project makes)
            Assert.That(held, Does.Contain(Fbx("WaspVK9")), "the holder must reach the model:\n" + string.Join("\n", held));
        }

        [Test]
        public void EquipLoadsTheArtAndLetsThePreviousWeaponGo()
        {
            var wasp = Definition(WeaponCatalog.WaspSidearm, "WaspVK9");
            var halden = Definition(WeaponCatalog.HaldenSmg, "HaldenPDW4");
            var corvin = Definition(WeaponCatalog.CorvinRifle, "CorvinAR7");
            AssetDatabase.SaveAssets();
            ViewModelArt.Init(WeaponCatalog.CorvinRifle);

            Assert.That(ViewModelArt.HasArt(wasp), Is.True);
            Assert.That(Acquired(corvin), Is.SameAs(AssetDatabase.LoadAssetAtPath<GameObject>(Fbx("CorvinAR7"))), "default");
            Assert.That(ViewModelArt.ResidentCount, Is.EqualTo(1));

            Assert.That(Acquired(wasp), Is.SameAs(AssetDatabase.LoadAssetAtPath<GameObject>(Fbx("WaspVK9"))), "not preloaded");
            Assert.That(ViewModelArt.ResidentCount, Is.EqualTo(2), "default + equipped: " + ViewModelArt.ResidentIds());

            Assert.That(Acquired(halden), Is.SameAs(AssetDatabase.LoadAssetAtPath<GameObject>(Fbx("HaldenPDW4"))), "the next one");
            Assert.That(ViewModelArt.ResidentIds().Split(',').OrderBy(s => s).ToArray(),
                        Is.EqualTo(new[] { WeaponCatalog.HaldenSmg.ToString(), WeaponCatalog.CorvinRifle.ToString() }.OrderBy(s => s).ToArray()),
                        "the wasp is let go, the default stays");

            Assert.That(Acquired(corvin), Is.Not.Null);
            Assert.That(ViewModelArt.ResidentIds(), Is.EqualTo(WeaponCatalog.CorvinRifle.ToString()), "back home: the default alone");
        }

        [Test]
        public void ADefinitionWithItsOwnPrefabOrNoArtBypassesTheLoader()
        {
            var own = ScriptableObject.CreateInstance<WeaponDefinition>();
            own.Stats = WeaponCatalog.Get(WeaponCatalog.WaspSidearm);
            own.ViewModelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx("WaspVK9"));
            Assert.That(Acquired(own), Is.SameAs(own.ViewModelPrefab));
            Assert.That(ViewModelArt.ResidentCount, Is.EqualTo(0));

            var none = ScriptableObject.CreateInstance<WeaponDefinition>();
            none.Stats = WeaponCatalog.Get(WeaponCatalog.HaldenSmg);
            Assert.That(ViewModelArt.HasArt(none), Is.False);
            Assert.That(Acquired(none), Is.Null, "placeholder");
            Object.DestroyImmediate(own);
            Object.DestroyImmediate(none);
        }
    }
}

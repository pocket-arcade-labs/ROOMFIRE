using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.TestTools;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// The six weapons in the hands as the game draws them, at the hip and aimed, framed as on a phone: its own
    /// view-model camera, shader, hands and the room's light before any estimate (DECISIONS 152). The art gate judges
    /// the same from Blender (tools/art/blender/fp_preview.py); this is the engine's word on it. Checked: the art and
    /// the weapon shader are in use, and at the hip every weapon is dark metal with highlights, the gate's rule.
    /// </summary>
    public sealed class WeaponSnapshotTests : ArtScene
    {
        private PlayerInputState _input;
        private WeaponRig _rig;

        protected override string Builder => "WeaponsForTests";
        protected override Vector2Int Size => new Vector2Int(1560, 720);

        protected override void Dress(Transform root)
        {
            var config = GameConfig.Instance;
            _input = new PlayerInputState();
            _rig = WeaponRig.Create(Eye, _input, Framed(config.GetWeapon(config.DefaultWeaponId)), config);
        }

        [UnityTest, Timeout(1200000)]
        public IEnumerator EveryWeaponReadsAsLitMetal()
        {
            Aim(new Vector3(0f, 1.5f, 0f), new Vector3(0f, 1.42f, WallZ));
            for (int id = WeaponCatalog.WaspSidearm; id <= WeaponCatalog.MorrowLmg; id++)
            {
                var def = Framed(GameConfig.Instance.GetWeapon(id));
                string art = System.IO.Path.GetFileName(def.ViewArtResource);
                _rig.Equip(def);
                yield return Run(0.5f);
                var model = _rig.transform.Find(art + "(Clone)");
                Assert.IsNotNull(model, WeaponCatalog.DisplayNames[id] + " is drawn as a placeholder");
                Assert.IsTrue(_rig.Hands.Active, art + " has no hands");
                foreach (var r in model.GetComponentsInChildren<Renderer>())
                    Assert.AreEqual(RuntimeMaterials.WeaponShader, r.sharedMaterial.shader.name, art + "/" + r.name);

                Capture("weapon_" + id + "_" + art + "_hip.png");
                var seen = Lightness(model);
                float median = At(seen, 0.5f), highlights = At(seen, 0.99f) - median;
                Debug.Log($"[weapon light] {art}: {seen.Count} px, L* p10 {At(seen, 0.1f):0.0}, p50 {median:0.0}, p90 {At(seen, 0.9f):0.0}, p99 {At(seen, 0.99f):0.0}");
                Assert.Greater(seen.Count, 20000, art + " is hardly on the screen");
                Assert.Greater(highlights, 12f, art + " is a cut-out: no highlights");
                Assert.That(median, Is.InRange(8f, 40f), art + " is not dark metal");

                _input.Aiming = true;
                yield return Run(0.6f);
                Capture("weapon_" + id + "_" + art + "_aim.png");
                _input.Aiming = false;
                yield return Run(0.4f);
            }
        }

        /// <summary>
        /// The engine's loader has gone wrong twice: CI #132's editor closed over an art that was loaded twice at once
        /// (DECISIONS 186), build #253 failed while one was loaded anew and its old copy cleaned up (222). Here weapons
        /// change as in the game and faster. Nothing is loaded ahead; or something else is, and the weapon that was just let go is
        /// wanted again at once; or the weapon itself is, by up to three pictures. Every other round goes to and fro between two.
        /// </summary>
        [UnityTest, Timeout(1200000)]
        public IEnumerator WeaponsChangeWhileTheirArtIsOnItsWay()
        {
            const int Changes = 180; // 2000 went well
            int[] ids = { WeaponCatalog.WaspSidearm, WeaponCatalog.HaldenSmg, WeaponCatalog.BastionShotgun, WeaponCatalog.TallowMarksman, WeaponCatalog.MorrowLmg };
            var whole = new int[ids.Length]; // how many parts each has, from the first round
            int waited = 0, before = 0;
            for (int n = 0; n < Changes; n++)
            {
                int round = n / ids.Length, turn = n % ids.Length;
                int which = round % 2 == 0 ? turn : turn % 2;
                int ahead = round / 2 % 6 - 2;
                var def = GameConfig.Instance.GetWeapon(ids[which]);
                if (ahead == -2) yield return Rested();
                if (ahead == -1) _rig.Preload(GameConfig.Instance.GetWeapon(ids[(which + 3) % ids.Length]));
                if (ahead >= 0) _rig.Preload(def);
                for (int i = 0; i < ahead; i++) yield return null;
                _rig.Equip(def);
                if (ahead == -1) _rig.Preload(GameConfig.Instance.GetWeapon(ids[before]));
                if (ahead == -2) Assert.IsTrue(_rig.Drawn, def.name + ", which nothing loaded ahead, is not there at once");
                if (!_rig.Drawn) waited++;
                for (int i = 0; !_rig.Drawn; i++)
                {
                    Assert.Less(i, 2000, def.name + " never came into the hands");
                    yield return null;
                }
                var model = _rig.transform.Find(System.IO.Path.GetFileName(def.ViewArtResource) + "(Clone)");
                Assert.IsNotNull(model, def.name + " is drawn as a placeholder");
                int parts = model.GetComponentsInChildren<Transform>(true).Length;
                if (n < ids.Length) whole[n] = parts;
                Assert.AreEqual(whole[which], parts, "parts of " + def.name);
                before = which;
                yield return null;
                Assert.LessOrEqual(ViewModelArt.ResidentCount, ViewArtResidency.MaxResident, ViewModelArt.ResidentIds());
            }
            yield return Rested();
            int kept = Resources.FindObjectsOfTypeAll<WeaponViewArt>().Length;
            Debug.Log($"[weapon changes] {Changes}, {waited} of them before the art was there; {kept} weapons' art is in the memory at the end");
            Assert.Greater(waited, 0, "no change came before the art was there");
            Assert.LessOrEqual(kept, ViewArtResidency.MaxResident, "what is let go stays in the memory");
        }

        /// <summary>Until the loader has nothing left to do.</summary>
        private static IEnumerator Rested()
        {
            for (int i = 0; !ViewModelArt.Idle; i++)
            {
                Assert.Less(i, 2000, "the loader does not come to rest: " + ViewModelArt.ResidentIds());
                yield return null;
            }
        }

        /// <summary>The definition with its hip pose where a phone's wide screen puts it, whatever shape the test's window has.</summary>
        private WeaponDefinition Framed(WeaponDefinition def)
        {
            var copy = Keep(Object.Instantiate(def));
            copy.name = def.name;
            float share = ViewModelMotion.HipForAspect(Vector3.one, (float)Screen.width / Screen.height).x;
            copy.HipPosition.x /= share;
            return copy;
        }

        /// <summary>L* of the weapon's own pixels, in rising order: those that change when it is not drawn.</summary>
        private List<float> Lightness(Transform model)
        {
            var parts = model.GetComponentsInChildren<Renderer>();
            var with = Luma(out _, out _);
            foreach (var r in parts) r.forceRenderingOff = true;
            var without = Luma(out _, out _);
            foreach (var r in parts) r.forceRenderingOff = false;
            var seen = new List<float>();
            for (int i = 0; i < with.Length; i++)
                if (Mathf.Abs(with[i] - without[i]) > 1) seen.Add(LStar(with[i]));
            seen.Sort();
            return seen;
        }

        private static float At(List<float> sorted, float share) => sorted.Count == 0 ? 0f : sorted[(int)(share * (sorted.Count - 1))];

        private static float LStar(byte grey)
        {
            float y = Mathf.GammaToLinearSpace(grey / 255f);
            return y > 0.008856f ? 116f * Mathf.Pow(y, 1f / 3f) - 16f : 903.3f * y;
        }
    }
}

using NUnit.Framework;
using Roomfire.Weapons;
using UnityEngine;

namespace Roomfire.Tests
{
    /// <summary>
    /// The parts of a shot's flash as WeaponEffects switches them (its own SetFlashParts, on real
    /// renderers and a light): reduce flashing leaves the light and the glow off and keeps the burst and
    /// flames, the sight burst shows only while aiming, and nothing shows once the flash is over.
    /// </summary>
    public sealed class WeaponEffectsFlashTests
    {
        private GameObject _root;
        private Renderer[] _quads;
        private Renderer _sight, _glow;
        private Light _light;

        [SetUp]
        public void Build()
        {
            _root = new GameObject("FlashTest");
            _quads = new Renderer[3];
            for (int i = 0; i < _quads.Length; i++) _quads[i] = Part("Quad" + i);
            _sight = Part("Sight");
            _glow = Part("Glow");
            var lightGo = new GameObject("Light");
            lightGo.transform.SetParent(_root.transform, false);
            _light = lightGo.AddComponent<Light>();
            _light.enabled = false;
        }

        private Renderer Part(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            go.AddComponent<MeshFilter>();
            var r = go.AddComponent<MeshRenderer>();
            r.enabled = false;
            return r;
        }

        [TearDown]
        public void Destroy() => Object.DestroyImmediate(_root);

        private void AssertQuads(bool on)
        {
            foreach (var q in _quads) Assert.That(q.enabled, Is.EqualTo(on), q.name);
        }

        [Test]
        public void ReduceFlashingLeavesTheLightAndGlowOff()
        {
            WeaponEffects.SetFlashParts(true, true, false, _quads, _sight, _glow, _light);
            AssertQuads(true);
            Assert.That(_glow.enabled, Is.False, "glow with reduce flashing");
            Assert.That(_light.enabled, Is.False, "light with reduce flashing");

            WeaponEffects.SetFlashParts(true, false, false, _quads, _sight, _glow, _light);
            AssertQuads(true);
            Assert.That(_glow.enabled, Is.True, "glow");
            Assert.That(_light.enabled, Is.True, "light");
        }

        [Test]
        public void TheSightBurstShowsOnlyWhileAiming()
        {
            WeaponEffects.SetFlashParts(true, false, false, _quads, _sight, _glow, _light);
            Assert.That(_sight.enabled, Is.False, "at the hip");
            WeaponEffects.SetFlashParts(true, false, true, _quads, _sight, _glow, _light);
            Assert.That(_sight.enabled, Is.True, "aiming");
            // The sight burst is the aimed burst, not the glow: reduce flashing keeps it.
            WeaponEffects.SetFlashParts(true, true, true, _quads, _sight, _glow, _light);
            Assert.That(_sight.enabled, Is.True, "aiming with reduce flashing");
        }

        [Test]
        public void NothingShowsOnceTheFlashIsOver()
        {
            WeaponEffects.SetFlashParts(true, false, true, _quads, _sight, _glow, _light);
            WeaponEffects.SetFlashParts(false, false, true, _quads, _sight, _glow, _light);
            AssertQuads(false);
            Assert.That(_sight.enabled || _glow.enabled || _light.enabled, Is.False);
        }
    }
}

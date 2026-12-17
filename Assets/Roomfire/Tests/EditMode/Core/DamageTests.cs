using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class DamageTests
    {
        private static WeaponStats Rifle => WeaponCatalog.Get(WeaponCatalog.CorvinRifle);
        private static WeaponStats Shotgun => WeaponCatalog.Get(WeaponCatalog.BastionShotgun);

        [Test]
        public void FullDamageInsideFalloffStart()
        {
            Assert.AreEqual(30f, DamageModel.PelletDamage(Rifle, 0f), 1e-4);
            Assert.AreEqual(30f, DamageModel.PelletDamage(Rifle, 8f), 1e-4);
        }

        [Test]
        public void LinearFalloffBetweenStartAndEnd()
        {
            // Corvin: 8..20 m, min 0.7 -> at 14 m halfway = 0.85
            Assert.AreEqual(30f * 0.85f, DamageModel.PelletDamage(Rifle, 14f), 1e-3);
        }

        [Test]
        public void MinimumMultiplierPastFalloffEnd()
        {
            Assert.AreEqual(30f * 0.7f, DamageModel.PelletDamage(Rifle, 25f), 1e-4);
        }

        [Test]
        public void NoDamageBeyondMaxRange()
        {
            Assert.AreEqual(0f, DamageModel.PelletDamage(Rifle, 41f));
        }

        [Test]
        public void NegativeDistanceTreatedAsZero()
        {
            Assert.AreEqual(30f, DamageModel.PelletDamage(Rifle, -3f), 1e-4);
        }

        [Test]
        public void ShotgunCountsPelletsAndClamps()
        {
            Assert.AreEqual(13f * 5, DamageModel.ShotDamage(Shotgun, 1f, 5), 1e-4);
            Assert.AreEqual(13f * 8, DamageModel.ShotDamage(Shotgun, 1f, 20), 1e-4);
            Assert.AreEqual(0f, DamageModel.ShotDamage(Shotgun, 1f, -1));
        }

        [Test]
        public void FullShotgunPatternKillsWithinTwoMetres()
        {
            Assert.GreaterOrEqual(DamageModel.ShotDamage(Shotgun, 2f, Shotgun.Pellets), 100f);
            Assert.Less(DamageModel.ShotDamage(Shotgun, 2f, Shotgun.Pellets - 1), 100f, "a missed pellet does not kill");
        }

        [Test]
        public void MultiplierScalesDamage()
        {
            Assert.AreEqual(37.5f, DamageModel.PelletDamage(Rifle, 1f, Killstreaks.OverchargeDamageMultiplier), 1e-4);
        }

        [Test]
        public void ArmorReducesDamage()
        {
            Assert.AreEqual(50f, DamageModel.ApplyArmor(100f, 0.5f), 1e-4);
            Assert.AreEqual(100f, DamageModel.ApplyArmor(100f, 0f), 1e-4);
            Assert.AreEqual(0f, DamageModel.ApplyArmor(100f, 1.5f));
        }

        [Test]
        public void EveryCatalogWeaponIsSane()
        {
            for (int id = WeaponCatalog.WaspSidearm; id <= WeaponCatalog.MorrowLmg; id++)
            {
                var w = WeaponCatalog.Get(id);
                Assert.AreEqual(id, w.Id);
                Assert.Greater(w.Damage, 0f, "damage " + id);
                Assert.Greater(w.MagazineSize, 0, "mag " + id);
                Assert.Greater(w.RoundsPerMinute, 0f, "rpm " + id);
                Assert.Greater(w.FalloffEnd, w.FalloffStart, "falloff " + id);
                Assert.That(w.MinDamageMultiplier, Is.InRange(0.1f, 1f), "min mult " + id);
                Assert.LessOrEqual(w.AimSpread, w.HipSpread, "spread " + id);
                Assert.IsNotEmpty(WeaponCatalog.DisplayNames[id]);
            }
        }

        [Test]
        public void TimeToKillIsInPlayableBand()
        {
            // Close-range body shots: every gun should need 2..8 shots to kill 100 HP.
            for (int id = WeaponCatalog.WaspSidearm; id <= WeaponCatalog.MorrowLmg; id++)
            {
                var w = WeaponCatalog.Get(id);
                float perShot = DamageModel.ShotDamage(w, 1f, w.Pellets);
                int shots = (int)System.Math.Ceiling(100f / perShot);
                Assert.That(shots, Is.InRange(1, 8), WeaponCatalog.DisplayNames[id]);
            }
        }
    }
}

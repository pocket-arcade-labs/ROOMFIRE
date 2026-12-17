using NUnit.Framework;
using Roomfire.Core;
using static Roomfire.Tests.MatchTestUtil;

namespace Roomfire.Tests
{
    public class RespawnTests
    {
        [Test]
        public void DeathStartsKillCamThenWalkBack()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            double t = Kill(m, 1, 2, AfterProtection);
            var v = m.Get(2);
            Assert.AreEqual(LifeState.KillCam, v.Life);
            m.Tick(t + 1);
            Assert.AreEqual(LifeState.KillCam, v.Life, "kill-cam lasts 3 s");
            m.Tick(t + 3.1);
            Assert.AreEqual(LifeState.WalkingBack, v.Life);
        }

        [Test]
        public void CannotRespawnDuringKillCam()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            double t = Kill(m, 1, 2, AfterProtection);
            Assert.AreEqual(0f, m.UpdateBasePresence(2, true, t + 0.5));
            Assert.AreEqual(0f, m.UpdateBasePresence(2, true, t + 2.9));
            Assert.AreEqual(LifeState.KillCam, m.Get(2).Life);
        }

        [Test]
        public void HoldInsideBaseForThreeSecondsRespawns()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            int respawned = 0;
            m.Respawned += id => respawned = id;
            double t = Kill(m, 1, 2, AfterProtection) + 3.1;
            Assert.AreEqual(0f, m.UpdateBasePresence(2, true, t));
            Assert.AreEqual(0.5f, m.UpdateBasePresence(2, true, t + 1.5), 1e-3);
            Assert.AreEqual(LifeState.WalkingBack, m.Get(2).Life);
            Assert.AreEqual(1f, m.UpdateBasePresence(2, true, t + 3.0));
            var v = m.Get(2);
            Assert.AreEqual(LifeState.Alive, v.Life);
            Assert.AreEqual(100f, v.Health);
            Assert.AreEqual(2, respawned);
        }

        [Test]
        public void LeavingBaseResetsHold()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            double t = Kill(m, 1, 2, AfterProtection) + 3.1;
            m.UpdateBasePresence(2, true, t);
            m.UpdateBasePresence(2, true, t + 2.5);
            m.UpdateBasePresence(2, false, t + 2.6);
            Assert.AreEqual(0f, m.UpdateBasePresence(2, true, t + 2.7));
            Assert.Less(m.UpdateBasePresence(2, true, t + 5.0), 1f);
            Assert.AreEqual(1f, m.UpdateBasePresence(2, true, t + 5.8));
        }

        [Test]
        public void RespawnGrantsSpawnProtectionForThreeSeconds()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            double t = Respawn(m, 2, Kill(m, 1, 2, AfterProtection));
            Assert.IsTrue(m.Get(2).IsProtected(t + 2.0));
            Assert.AreEqual(ShotVerdict.TargetProtected, m.ProcessShot(Shot(m, 1, 2), t + 1.0, out _));
            Assert.IsFalse(m.Get(2).IsProtected(t + 3.1));
        }

        [Test]
        public void RespawnRefillsAmmo()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            m.Get(2).AmmoInMag = 3;
            m.Get(2).AmmoReserve = 0;
            Respawn(m, 2, Kill(m, 1, 2, AfterProtection));
            Assert.AreEqual(30, m.Get(2).AmmoInMag);
            Assert.AreEqual(120, m.Get(2).AmmoReserve);
        }

        [Test]
        public void HealthRegeneratesAfterDelay()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            m.Tick(AfterProtection);
            m.ProcessShot(Shot(m, 1, 2), AfterProtection, out _);
            m.Tick(AfterProtection + 3.9);
            Assert.AreEqual(70f, m.Get(2).Health, 1e-3, "no regen before 4 s");
            m.Tick(AfterProtection + 4.5);
            Assert.AreEqual(80f, m.Get(2).Health, 1e-3);
            m.Tick(AfterProtection + 10);
            Assert.AreEqual(100f, m.Get(2).Health, 1e-3);
        }

        [Test]
        public void NoRespawnModeGoesToSpectator()
        {
            var m = NewMatch(GameModeKind.SearchAndDestroy, 4);
            double t = Kill(m, 1, 2, AfterProtection);
            m.Tick(t + 3.1);
            Assert.AreEqual(LifeState.Spectating, m.Get(2).Life);
            Assert.AreEqual(0f, m.UpdateBasePresence(2, true, t + 4));
            Assert.AreEqual(0f, m.UpdateBasePresence(2, true, t + 8));
            Assert.AreEqual(LifeState.Spectating, m.Get(2).Life);
        }

        [Test]
        public void LoadoutChangeOnlyWhileDead()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            Assert.IsFalse(m.SetLoadout(2, WeaponCatalog.BastionShotgun));
            double t = Kill(m, 1, 2, AfterProtection);
            Assert.IsTrue(m.SetLoadout(2, WeaponCatalog.BastionShotgun));
            Respawn(m, 2, t);
            Assert.AreEqual(WeaponCatalog.BastionShotgun, m.Get(2).WeaponId);
            Assert.AreEqual(6, m.Get(2).AmmoInMag);
        }
    }
}

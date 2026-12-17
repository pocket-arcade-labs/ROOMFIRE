using NUnit.Framework;
using Roomfire.Core;
using static Roomfire.Tests.MatchTestUtil;

namespace Roomfire.Tests
{
    public class ShotValidationTests
    {
        [Test]
        public void RejectsBeforeStart()
        {
            var m = new Match(MatchRules.For(GameModeKind.TeamDeathmatch));
            m.AddPlayer(1, Team.Alpha);
            m.AddPlayer(2, Team.Bravo);
            Assert.AreEqual(ShotVerdict.MatchNotRunning, m.ProcessShot(Shot(m, 1, 2), 0, out _));
        }

        [Test]
        public void AcceptedHitAppliesHostComputedDamage()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            Assert.AreEqual(ShotVerdict.Accepted, m.ProcessShot(Shot(m, 1, 2), AfterProtection, out var r));
            Assert.AreEqual(2, r.VictimId);
            Assert.AreEqual(30f, r.Damage, 1e-4);
            Assert.AreEqual(70f, m.Get(2).Health, 1e-4);
        }

        [Test]
        public void MissConsumesAmmo()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            int before = m.Get(1).AmmoInMag;
            Assert.AreEqual(ShotVerdict.Accepted, m.ProcessShot(Shot(m, 1, -1), 1, out var r));
            Assert.AreEqual(-1, r.VictimId);
            Assert.AreEqual(before - 1, m.Get(1).AmmoInMag);
        }

        [Test]
        public void SpawnProtectedTargetTakesNoDamage()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            Assert.AreEqual(ShotVerdict.TargetProtected, m.ProcessShot(Shot(m, 1, 2), 1.0, out _));
            Assert.AreEqual(100f, m.Get(2).Health);
        }

        [Test]
        public void ProtectedVerdictOnlyForShotsThatWouldOtherwiseLand()
        {
            // At t = 1 every player is still spawn protected; only a shot that passes every other
            // target check reports TargetProtected (the shooter is then told it was blocked).
            var m = NewMatch(GameModeKind.TeamDeathmatch, 6); // 1,3,5 Alpha; 2,4,6 Bravo
            Assert.IsTrue(m.Get(3).IsProtected(1.0));
            Assert.AreEqual(ShotVerdict.FriendlyFire, m.ProcessShot(Shot(m, 1, 3), 1.0, out _));
            Assert.AreEqual(ShotVerdict.OutOfRange, m.ProcessShot(Shot(m, 2, 3, 60f), 1.0, out _));
            var unseen = Shot(m, 4, 3);
            unseen.BodyConfirmed = false;
            Assert.AreEqual(ShotVerdict.NotConfirmed, m.ProcessShot(unseen, 1.0, out _));
            Assert.IsTrue(m.Get(3).IsProtected(1.0));
            Assert.AreEqual(ShotVerdict.TargetProtected, m.ProcessShot(Shot(m, 6, 3), 1.0, out _));
            Assert.AreEqual(100f, m.Get(3).Health);
        }

        [Test]
        public void FiringEndsOwnSpawnProtection()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            Assert.IsTrue(m.Get(2).IsProtected(1.0));
            m.ProcessShot(Shot(m, 2, -1), 1.0, out _);
            Assert.IsFalse(m.Get(2).IsProtected(1.1));
            Assert.AreEqual(ShotVerdict.Accepted, m.ProcessShot(Shot(m, 1, 2), 1.1, out _));
        }

        [Test]
        public void NoFriendlyFireInTeamModes()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 4); // 1,3 Alpha; 2,4 Bravo
            Assert.AreEqual(ShotVerdict.FriendlyFire, m.ProcessShot(Shot(m, 1, 3), AfterProtection, out _));
            Assert.AreEqual(100f, m.Get(3).Health);
        }

        [Test]
        public void FfaHasNoTeams()
        {
            var m = NewMatch(GameModeKind.FreeForAll, 3);
            Assert.AreEqual(Team.None, m.Get(1).Team);
            Assert.AreEqual(ShotVerdict.Accepted, m.ProcessShot(Shot(m, 1, 3), AfterProtection, out _));
        }

        [Test]
        public void RejectsFireFasterThanWeaponAllows()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            double t = AfterProtection;
            Assert.AreEqual(ShotVerdict.Accepted, m.ProcessShot(Shot(m, 1, -1), t, out _));
            Assert.AreEqual(ShotVerdict.FireRateExceeded, m.ProcessShot(Shot(m, 1, -1), t + 0.01, out _));
        }

        [Test]
        public void ToleratesNetworkJitterOnFireRate()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            double interval = WeaponCatalog.Get(WeaponCatalog.CorvinRifle).SecondsBetweenShots;
            m.ProcessShot(Shot(m, 1, -1), 4, out _);
            Assert.AreEqual(ShotVerdict.Accepted, m.ProcessShot(Shot(m, 1, -1), 4 + interval * 0.8, out _));
        }

        [Test]
        public void AcceptsFrameRateIndependentFireAtUnevenFrameRates()
        {
            // The phone fires on the first frame after each shot is due (FireCadence). Frames here
            // alternate 25 and 42 ms (about 30 fps, uneven), the worst steady case for the schedule.
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            var p = m.Get(1);
            p.AmmoInMag = 1000;
            double interval = WeaponCatalog.Get(p.WeaponId).SecondsBetweenShots;
            var cadence = new FireCadence();
            double now = AfterProtection;
            int shots = 0;
            for (int f = 0; f < 300; f++)
            {
                now += f % 2 == 0 ? 0.025 : 0.042;
                if (!cadence.Ready(now)) continue;
                cadence.Fire(now, interval);
                shots++;
                Assert.AreEqual(ShotVerdict.Accepted, m.ProcessShot(Shot(m, 1, -1), now, out _), "shot " + shots);
            }
            Assert.Greater(shots, 100);
        }

        [Test]
        public void AcceptsSteadyFireThroughNetworkJitter()
        {
            // The phone fires on its own schedule; each shot reaches the host after 30 ms plus up to
            // 100 ms of jitter, in order. The host checks the fired time, so no shot is refused.
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            var p = m.Get(1);
            p.WeaponId = WeaponCatalog.HaldenSmg;
            p.AmmoInMag = 1000;
            double interval = WeaponCatalog.Get(p.WeaponId).SecondsBetweenShots;
            var rng = new System.Random(7);
            var cadence = new FireCadence();
            double now = AfterProtection, arrival = 0;
            int shots = 0;
            for (int f = 0; f < 600; f++)
            {
                now += f % 2 == 0 ? 0.012 : 0.021;
                if (!cadence.Ready(now)) continue;
                cadence.Fire(now, interval);
                shots++;
                arrival = System.Math.Max(arrival, now + 0.03 + rng.NextDouble() * 0.1);
                Assert.AreEqual(ShotVerdict.Accepted, m.ProcessShot(Shot(m, 1, -1), arrival, now, out _), "shot " + shots);
            }
            Assert.Greater(shots, 100);
        }

        [Test]
        public void AcceptsOnTimeShotsAfterOneLatePacket()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            var p = m.Get(1);
            p.WeaponId = WeaponCatalog.HaldenSmg;
            double interval = WeaponCatalog.Get(p.WeaponId).SecondsBetweenShots;
            double t = AfterProtection;
            Assert.AreEqual(ShotVerdict.Accepted, m.ProcessShot(Shot(m, 1, -1), t + 0.14, t, out _), "late shot");
            for (int i = 1; i <= 5; i++)
            {
                double fired = t + i * interval;
                Assert.AreEqual(ShotVerdict.Accepted, m.ProcessShot(Shot(m, 1, -1), fired + 0.02, fired, out _), "shot " + i);
            }
        }

        [Test]
        public void RejectsFastFireBackdatedPastTheRewindLimit()
        {
            // Shots arrive twice as fast as the weapon fires, with claimed times spaced at the
            // weapon's rate and starting in the past so they catch up with the last arrival. The
            // claims older than the rewind limit are clamped forward and refused.
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            var p = m.Get(1);
            p.AmmoInMag = 1000;
            double interval = WeaponCatalog.Get(p.WeaponId).SecondsBetweenShots;
            int rejected = 0;
            for (int i = 0; i < 40; i++)
            {
                double arrival = AfterProtection + i * interval * 0.5;
                double claimed = AfterProtection + (i - 20) * interval;
                if (m.ProcessShot(Shot(m, 1, -1), arrival, claimed, out _) == ShotVerdict.FireRateExceeded)
                    rejected++;
            }
            Assert.GreaterOrEqual(rejected, 10);
        }

        [Test]
        public void RejectsSustainedFireAboveWeaponRate()
        {
            // Each gap alone is inside the jitter allowance; together they outrun the weapon.
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            var p = m.Get(1);
            p.AmmoInMag = 1000;
            double interval = WeaponCatalog.Get(p.WeaponId).SecondsBetweenShots;
            int rejected = 0;
            for (int i = 0; i < 20; i++)
                if (m.ProcessShot(Shot(m, 1, -1), AfterProtection + i * interval * 0.8, out _) == ShotVerdict.FireRateExceeded)
                    rejected++;
            Assert.GreaterOrEqual(rejected, 3);
        }

        [Test]
        public void EmptyMagazineRejectsUntilReloaded()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            var p = m.Get(1);
            p.AmmoInMag = 0;
            Assert.AreEqual(ShotVerdict.OutOfAmmo, m.ProcessShot(Shot(m, 1, -1), 4, out _));
            Assert.IsTrue(m.Reload(1, 4));
            Assert.AreEqual(ShotVerdict.OutOfAmmo, m.ProcessShot(Shot(m, 1, -1), 5, out _), "still reloading");
            Assert.AreEqual(ShotVerdict.Accepted, m.ProcessShot(Shot(m, 1, -1), 4 + 2.3, out _));
            Assert.AreEqual(29, p.AmmoInMag);
            Assert.AreEqual(90, p.AmmoReserve);
        }

        [Test]
        public void ShotSentAsTheClientReloadEndsIsAccepted()
        {
            // The reload message and the first shot after it cross the network separately; a shot
            // that arrives a little before the host's reload timer ends is still the client's first.
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            var p = m.Get(1);
            p.AmmoInMag = 0;
            double reload = WeaponCatalog.Get(p.WeaponId).ReloadSeconds;
            Assert.IsTrue(m.Reload(1, 4));
            Assert.AreEqual(ShotVerdict.Accepted, m.ProcessShot(Shot(m, 1, -1), 4 + reload - m.Rules.ReloadToleranceSeconds * 0.5, out _));
            Assert.AreEqual(WeaponCatalog.Get(p.WeaponId).MagazineSize - 1, p.AmmoInMag);
        }

        [Test]
        public void ShotWellBeforeTheReloadEndsIsRejected()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            var p = m.Get(1);
            p.AmmoInMag = 0;
            double reload = WeaponCatalog.Get(p.WeaponId).ReloadSeconds;
            Assert.IsTrue(m.Reload(1, 4));
            Assert.AreEqual(ShotVerdict.OutOfAmmo, m.ProcessShot(Shot(m, 1, -1), 4 + reload - m.Rules.ReloadToleranceSeconds * 2, out _));
            Assert.AreEqual(0, p.AmmoInMag);
        }

        [Test]
        public void EmptyReserveRefusesReloadAndShots()
        {
            // The reserve is finite on the host, so the client's counter must run dry with it.
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            var p = m.Get(1);
            p.AmmoInMag = 0;
            p.AmmoReserve = 0;
            Assert.IsFalse(m.Reload(1, 4));
            Assert.AreEqual(ShotVerdict.OutOfAmmo, m.ProcessShot(Shot(m, 1, -1), 4, out _));
        }

        [Test]
        public void ReloadTakesOnlyWhatTheReserveHolds()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            var p = m.Get(1);
            p.AmmoInMag = 0;
            p.AmmoReserve = 7;
            double reload = WeaponCatalog.Get(p.WeaponId).ReloadSeconds;
            Assert.IsTrue(m.Reload(1, 4));
            Assert.AreEqual(ShotVerdict.Accepted, m.ProcessShot(Shot(m, 1, -1), 4 + reload + 0.01, out _));
            Assert.AreEqual(6, p.AmmoInMag);
            Assert.AreEqual(0, p.AmmoReserve);
        }

        [Test]
        public void ShotsFiredAndHitAreCountedForAccuracy()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            var p = m.Get(1);
            double interval = WeaponCatalog.Get(p.WeaponId).SecondsBetweenShots + 0.01;
            m.ProcessShot(Shot(m, 1, -1), AfterProtection, out _);
            m.ProcessShot(Shot(m, 1, 2), AfterProtection + interval, out _);
            Assert.AreEqual(2, p.ShotsFired);
            Assert.AreEqual(1, p.ShotsHit);
            Assert.AreEqual(0.5f, p.Accuracy, 1e-6);
        }

        [Test]
        public void ReloadWithFullMagIsRefused()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            Assert.IsFalse(m.Reload(1, 4));
        }

        [Test]
        public void WrongWeaponIdRejected()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            var c = Shot(m, 1, 2);
            c.WeaponId = WeaponCatalog.TallowMarksman;
            Assert.AreEqual(ShotVerdict.WrongWeapon, m.ProcessShot(c, 4, out _));
        }

        [Test]
        public void BodyCheckRequiredWhenAvailable()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            var c = Shot(m, 1, 2);
            c.BodyConfirmed = false;
            Assert.AreEqual(ShotVerdict.NotConfirmed, m.ProcessShot(c, 4, out _));
            Assert.AreEqual(100f, m.Get(2).Health);
        }

        [Test]
        public void CapsuleOnlyHitAcceptedWhenDeviceLacksBodyCheck()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            var c = Shot(m, 1, 2);
            c.BodyCheckAvailable = false;
            c.BodyConfirmed = false;
            Assert.AreEqual(ShotVerdict.Accepted, m.ProcessShot(c, 4, out _));
        }

        [Test]
        public void OutOfRangeRejected()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            Assert.AreEqual(ShotVerdict.OutOfRange, m.ProcessShot(Shot(m, 1, 2, 60f), 4, out _));
        }

        [Test]
        public void SelfHitAndUnknownTargetRejected()
        {
            var m = NewMatch(GameModeKind.FreeForAll, 2);
            Assert.AreEqual(ShotVerdict.SelfHit, m.ProcessShot(Shot(m, 1, 1), 4, out _));
            Assert.AreEqual(ShotVerdict.UnknownPlayer, m.ProcessShot(Shot(m, 1, 99), 5, out _));
        }

        [Test]
        public void DeadShooterAndDeadTargetRejected()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            double t = Kill(m, 1, 2, AfterProtection);
            Assert.AreEqual(ShotVerdict.TargetDead, m.ProcessShot(Shot(m, 1, 2), t, out _));
            Assert.AreEqual(ShotVerdict.ShooterDead, m.ProcessShot(Shot(m, 2, 1), t + 1, out _));
        }

        [Test]
        public void OverchargeBoostsDamage()
        {
            var m = NewMatch(GameModeKind.FreeForAll, 2);
            var p = m.Get(1);
            p.EarnedStreakMask = 1 << (int)Killstreak.Overcharge;
            Assert.IsTrue(m.ActivateKillstreak(1, Killstreak.Overcharge, 4));
            m.ProcessShot(Shot(m, 1, 2), 4, out var r);
            Assert.AreEqual(37.5f, r.Damage, 1e-4);
            Assert.IsFalse(m.ActivateKillstreak(1, Killstreak.Overcharge, 5), "consumed");
        }
    }
}

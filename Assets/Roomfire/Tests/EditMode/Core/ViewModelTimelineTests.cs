using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class ViewModelTimelineTests
    {
        private static float[] Channels(ReloadPose p) => new[]
        {
            p.Weapon, p.Kick, p.HandToMagazine, p.HandToCharge, p.HandAway, p.MagazineSlide,
            p.MagazineAway, p.MagRelease, p.Charge, p.BoltOpen, p.BoltCatch, p.Pump, p.Cover, p.HandToCover,
        };

        [Test]
        public void RampAndWindowAreClampedAndSmooth()
        {
            Assert.AreEqual(0f, ViewModelTimeline.Ramp(-1f, 0.2f, 0.4f));
            Assert.AreEqual(1f, ViewModelTimeline.Ramp(2f, 0.2f, 0.4f));
            Assert.AreEqual(0.5f, ViewModelTimeline.Ramp(0.3f, 0.2f, 0.4f), 1e-6f);
            Assert.AreEqual(1f, ViewModelTimeline.Window(0.5f, 0.1f, 0.2f, 0.6f, 0.7f));
            Assert.AreEqual(0f, ViewModelTimeline.Window(0.8f, 0.1f, 0.2f, 0.6f, 0.7f));
            Assert.AreEqual(1f, ViewModelTimeline.Ramp(0.5f, 0.5f, 0.5f), "a zero-length ramp is a step");
        }

        [Test]
        public void ReloadStartsAndEndsAtRest([Values(false, true)] bool parts, [Values(false, true)] bool empty)
        {
            foreach (float t in new[] { -0.1f, 0f, 1f, 1.2f })
                foreach (float c in Channels(ViewModelTimeline.Reload(t, parts, empty)))
                    Assert.AreEqual(0f, c, "t=" + t);
            // Within a frame of either end every channel is close to rest, so nothing pops; an empty
            // weapon with a bolt starts with it locked back, as the last shot left it.
            foreach (float t in new[] { 0.005f, 0.995f })
            {
                float[] c = Channels(ViewModelTimeline.Reload(t, parts, empty));
                for (int j = 0; j < c.Length; j++)
                {
                    bool lockedBack = parts && empty && t < 0.5f && (j == 9 || j == 10);
                    Assert.AreEqual(lockedBack ? 1f : 0f, c[j], 0.02f, "t=" + t + " channel " + j);
                }
            }
        }

        [Test]
        public void ChannelsStayInRange([Values(false, true)] bool parts, [Values(false, true)] bool empty)
        {
            for (int k = 0; k <= 1000; k++)
            {
                var p = ViewModelTimeline.Reload(k / 1000f, parts, empty);
                float[] c = Channels(p);
                for (int j = 0; j < c.Length; j++)
                {
                    if (j == 1) { Assert.That(c[j], Is.InRange(-1f, 1.2f)); continue; }
                    Assert.That(c[j], Is.InRange(0f, 1f), "channel " + j + " at " + k);
                }
            }
        }

        [Test]
        public void BeltReloadLiftsTheCoverBeforeTheBeltMovesAndShutsItAfter([Values(false, true)] bool empty)
        {
            for (int k = 0; k <= 1000; k++)
            {
                float t = k / 1000f;
                var p = ViewModelTimeline.Reload(t, true, empty, false, true);
                float[] c = Channels(p);
                for (int j = 0; j < c.Length; j++)
                {
                    if (j == 1) Assert.That(c[j], Is.InRange(-1f, 1.2f), "kick at " + t);
                    else Assert.That(c[j], Is.InRange(0f, 1f), "channel " + j + " at " + t);
                }
                if (p.MagazineSlide > 0f || p.MagazineAway > 0f)
                {
                    Assert.AreEqual(1f, p.Cover, 1e-4f, "the belt runs under a cover that is up, " + t);
                    Assert.AreEqual(1f, p.HandToMagazine, 1e-4f, "the hand has the bandoleer, " + t);
                    if (p.MagazineSlide > 0.02f && t < ViewModelTimeline.BeltSeated - 0.01f)
                        Assert.AreEqual(0f, p.HandToCover, 1e-4f, "and is off the cover, " + t);
                }
                if (p.Cover > 0.001f && p.Cover < 0.999f) Assert.AreEqual(1f, p.HandToCover, 1e-4f, "the cover moves in the hand, " + t);
                if (p.MagazineAway > 0f) Assert.Greater(p.MagazineSlide, 0.9f, "carried off only once it is clear of the tray, " + t);
            }
            Assert.AreEqual(1f, ViewModelTimeline.Reload(0.5f, true, empty, false, true).MagazineAway, 1e-4f, "changed out of view");
            foreach (float t in new[] { 0f, 1f })
                foreach (float c in Channels(ViewModelTimeline.Reload(t, true, empty, false, true))) Assert.AreEqual(0f, c);
        }

        [Test]
        public void ABeltGunThatRanDryIsCockedBeforeItsCoverIsLifted()
        {
            Assert.AreEqual(1f, ViewModelTimeline.Reload(0.01f, true, true, false, true).BoltOpen, 1e-4f, "still forward, as the last shot left it");
            Assert.AreEqual(0f, ViewModelTimeline.Reload(ViewModelTimeline.CoverLift, true, true, false, true).BoltOpen, 1e-4f);
            Assert.AreEqual(0f, ViewModelTimeline.Reload(0.01f, true, false, false, true).BoltOpen, "with rounds left it is cocked already");
        }

        [Test]
        public void MagazineOnlyMovesWhileTheHandHoldsIt([Values(false, true)] bool empty)
        {
            for (int k = 0; k <= 1000; k++)
            {
                var p = ViewModelTimeline.Reload(k / 1000f, true, empty);
                if (p.MagazineSlide > 0.001f || p.MagazineAway > 0.001f)
                    Assert.Greater(p.HandToMagazine, 0.999f, "magazine moved without the hand at " + k);
                Assert.AreEqual(0f, p.HandAway, "a parts reload keeps the hand in view");
            }
            var mid = ViewModelTimeline.Reload(0.38f, true, empty);
            Assert.AreEqual(1f, mid.MagazineSlide, 1e-6f, "fully out while it is away");
            Assert.AreEqual(1f, mid.MagazineAway, 1e-6f);
            var seated = ViewModelTimeline.Reload(ViewModelTimeline.MagSeated + 0.01f, true, empty);
            Assert.AreEqual(0f, seated.MagazineSlide, "seated again");
        }

        [Test]
        public void EmptyReloadChargesAndReleasesTheBolt()
        {
            var tactical = ViewModelTimeline.Reload(0.75f, true, false);
            Assert.AreEqual(0f, tactical.Charge);
            Assert.AreEqual(0f, tactical.BoltOpen);
            Assert.AreEqual(0f, tactical.HandToCharge);

            // Locked back from the start until the charging handle lets it go.
            Assert.AreEqual(1f, ViewModelTimeline.Reload(0.3f, true, true).BoltOpen, 1e-6f);
            Assert.AreEqual(1f, ViewModelTimeline.Reload(0.3f, true, true).BoltCatch, 1e-6f);
            var pulled = ViewModelTimeline.Reload(0.77f, true, true);
            Assert.AreEqual(1f, pulled.Charge, 1e-6f);
            Assert.AreEqual(1f, pulled.HandToCharge, 1e-6f);
            Assert.AreEqual(1f, pulled.BoltOpen, 1e-6f);
            var home = ViewModelTimeline.Reload(ViewModelTimeline.ChargeHome + 0.005f, true, true);
            Assert.AreEqual(0f, home.Charge);
            Assert.AreEqual(0f, home.BoltOpen);
            Assert.AreEqual(0f, home.BoltCatch);
        }

        [Test]
        public void PlainReloadSendsTheSupportHandAwayAndBack()
        {
            Assert.AreEqual(1f, ViewModelTimeline.Reload(0.45f, false, true).HandAway, 1e-6f);
            Assert.AreEqual(1f, ViewModelTimeline.Reload(0.5f, false, false).Weapon, 1e-6f);
            Assert.AreEqual(0f, ViewModelTimeline.Reload(0.5f, false, false).MagazineSlide);
            // The hand is off the handguard whenever the weapon is rolled at all: holding on while the weapon
            // rolled swung the support forearm's cut end into the view (DECISIONS 108).
            for (int k = 0; k <= 200; k++)
            {
                var p = ViewModelTimeline.Reload(k / 200f, false, false);
                Assert.GreaterOrEqual(p.HandAway + 1e-6f, p.Weapon, "t=" + k / 200f);
            }
        }

        [Test]
        public void PartsReloadRollsBackBeforeTheEnd([Values(false, true)] bool empty)
        {
            Assert.AreEqual(0f, ViewModelTimeline.Reload(ViewModelTimeline.PartsLowerEnd, true, empty).Weapon);
            Assert.AreEqual(1f, ViewModelTimeline.Reload(ViewModelTimeline.PartsLowerStart, true, empty).Weapon, 1e-6f);
        }

        [Test]
        public void TheSupportHandStaysOnTheMagazineUntilTheWeaponHasRolledBack()
        {
            // Leaving the magazine mid-roll, the hand floated open beside the gun (review round 3).
            for (int k = 0; k <= 200; k++)
            {
                float t = k / 200f;
                var p = ViewModelTimeline.Reload(t, true, false);
                if (t >= 0.15f && t <= ViewModelTimeline.PartsLowerEnd)
                    Assert.AreEqual(1f, p.HandToMagazine, 1e-6f, "t=" + t);
            }
            Assert.AreEqual(0f, ViewModelTimeline.Reload(ViewModelTimeline.ChargeHandHome, true, false).HandToMagazine);
        }

        [Test]
        public void ThePumpGoesBackThrowsTheHullAndIsHomeBeforeTheNextShot([Values(0.75f, 0.45f)] float between)
        {
            float pace = ViewModelTimeline.PumpPace(between);
            Assert.AreEqual(0f, ViewModelTimeline.PumpStroke(-1f, between));
            Assert.AreEqual(0f, ViewModelTimeline.PumpStroke(0.1f * pace, between), "the recoil comes first");
            Assert.AreEqual(1f, ViewModelTimeline.PumpStroke(ViewModelTimeline.PumpBack * pace + 0.001f, between), 1e-3f);
            Assert.Greater(ViewModelTimeline.PumpStroke(ViewModelTimeline.PumpEject * pace, between), 0.9f, "the port is open when the hull leaves");
            Assert.AreEqual(0f, ViewModelTimeline.PumpStroke(between, between), "home before the next shot");
            Assert.AreEqual(1f, ViewModelTimeline.PumpPace(0.75f), "the shotgun's own rate needs no hurry");
        }

        [Test]
        public void AnEmptyPumpGunIsRackedWithTheHandBackOnTheForend()
        {
            float most = 0f;
            for (int k = 0; k <= 1000; k++)
            {
                float t = k / 1000f;
                var p = ViewModelTimeline.Reload(t, false, true, true);
                foreach (float c in new[] { p.Weapon, p.HandAway, p.Pump }) Assert.That(c, Is.InRange(0f, 1f), "t=" + t);
                if (p.Pump > 0f) Assert.AreEqual(0f, p.HandAway, 1e-6f, "the forend moved without the hand at " + t);
                Assert.GreaterOrEqual(p.HandAway + 1e-6f, p.Weapon, "the hand holds on while the weapon is rolled at " + t);
                Assert.AreEqual(0f, ViewModelTimeline.Reload(t, false, false, true).Pump, "a shell in the chamber already");
                most = System.Math.Max(most, p.Pump);
            }
            Assert.AreEqual(1f, most, 1e-3f);
            Assert.AreEqual(0f, ViewModelTimeline.Reload(0.999f, false, true, true).Pump);
        }

        [Test]
        public void PlainReloadTipsTheWeaponWhileTheMagazineIsOut()
        {
            // Held still from 0.3 to 0.75 the frames were all the same: the muzzle dips with the magazine
            // out and comes up as the new one seats.
            float early = ViewModelTimeline.Reload(0.35f, false, false).Kick;
            float mid = ViewModelTimeline.Reload(0.47f, false, false).Kick;
            float late = ViewModelTimeline.Reload(0.75f, false, false).Kick;
            Assert.Less(mid, -0.55f, "down while the magazine is out");
            Assert.Less(early, 0f);
            Assert.AreNotEqual(early, mid);
            Assert.AreEqual(0f, late, 0.01f, "settled once the magazine is in");
            Assert.Greater(ViewModelTimeline.Reload(0.64f, false, false).Kick, 0.9f, "a jolt up as it seats");
        }

        [Test]
        public void BoltCyclesBackAndHomeWithinTheShotInterval()
        {
            for (int id = WeaponCatalog.WaspSidearm; id <= WeaponCatalog.MorrowLmg; id++)
            {
                float interval = WeaponCatalog.Get(id).SecondsBetweenShots;
                float cycle = ViewModelTimeline.BoltCycleSeconds(interval);
                Assert.LessOrEqual(cycle, interval, "the bolt is home before the next shot");
                Assert.AreEqual(0f, ViewModelTimeline.BoltCycle(0f, cycle));
                Assert.AreEqual(1f, ViewModelTimeline.BoltCycle(cycle * ViewModelTimeline.BoltBackShare, cycle), 1e-5f);
                Assert.AreEqual(0f, ViewModelTimeline.BoltCycle(cycle, cycle));
                Assert.AreEqual(0f, ViewModelTimeline.BoltCycle(-0.01f, cycle));
            }
        }

        [Test]
        public void TriggerSqueezesThenReturns()
        {
            Assert.AreEqual(0f, ViewModelTimeline.TriggerSqueeze(-1f));
            Assert.AreEqual(1f, ViewModelTimeline.TriggerSqueeze(0f));
            Assert.AreEqual(1f, ViewModelTimeline.TriggerSqueeze(ViewModelTimeline.TriggerHold));
            Assert.AreEqual(0f, ViewModelTimeline.TriggerSqueeze(ViewModelTimeline.TriggerHold + ViewModelTimeline.TriggerRelease));
            float prev = 1f;
            for (int k = 0; k < 50; k++)
            {
                float v = ViewModelTimeline.TriggerSqueeze(k * 0.004f);
                Assert.LessOrEqual(v, prev + 1e-6f);
                prev = v;
            }
        }

        [Test]
        public void InspectTurnsOutAndBack()
        {
            Assert.AreEqual(0f, ViewModelTimeline.Inspect(0f).Turn);
            Assert.AreEqual(1f, ViewModelTimeline.Inspect(0.5f).Turn, 1e-6f);
            Assert.AreEqual(0f, ViewModelTimeline.Inspect(1f).Turn);
            Assert.Less(ViewModelTimeline.Inspect(0.99f).Turn, 0.01f);
            for (int k = 0; k <= 100; k++)
                Assert.That(ViewModelTimeline.Inspect(k / 100f).Wobble, Is.InRange(-1f, 1f));
        }

        [Test]
        public void BreathAndAimTransitionStayBounded()
        {
            for (int k = 0; k < 400; k++)
                Assert.That(ViewModelTimeline.Breath(k * 0.05f), Is.InRange(-1f, 1f));
            Assert.AreEqual(0f, ViewModelTimeline.AimTransition(0f));
            Assert.AreEqual(0f, ViewModelTimeline.AimTransition(1f));
            Assert.AreEqual(1f, ViewModelTimeline.AimTransition(0.5f), 1e-6f);
        }
    }
}

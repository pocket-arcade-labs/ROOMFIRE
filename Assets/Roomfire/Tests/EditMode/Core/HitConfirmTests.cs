using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class HitConfirmTests
    {
        [Test]
        public void MarkerPopsThenRestsAndIsGoneBy180Ms([Values(HitConfirmKind.Hit, HitConfirmKind.Blocked)] HitConfirmKind kind)
        {
            Assert.That(HitConfirm.Scale(kind, 0f), Is.EqualTo(1.3f).Within(1e-4f));
            Assert.That(HitConfirm.Scale(kind, 0.03f), Is.EqualTo(1.15f).Within(1e-4f));
            Assert.That(HitConfirm.Scale(kind, 0.06f), Is.EqualTo(1f).Within(1e-4f));
            Assert.That(HitConfirm.Scale(kind, 0.15f), Is.EqualTo(1f).Within(1e-4f));
            Assert.That(HitConfirm.Alpha(kind, 0f), Is.EqualTo(1f));
            Assert.That(HitConfirm.Alpha(kind, 0.12f), Is.EqualTo(1f).Within(1e-4f));
            Assert.That(HitConfirm.Alpha(kind, 0.15f), Is.EqualTo(0.5f).Within(1e-3f));
            Assert.That(HitConfirm.Visible(kind, 0.179f), Is.True);
            Assert.That(HitConfirm.Visible(kind, 0.18f), Is.False);
            Assert.That(HitConfirm.Alpha(kind, 0.18f), Is.Zero);
        }

        [Test]
        public void EliminationGrowsTo150PercentAndStaysLonger()
        {
            var k = HitConfirmKind.Elimination;
            Assert.That(HitConfirm.Scale(k, 0f), Is.EqualTo(1.3f).Within(1e-4f));
            Assert.That(HitConfirm.Scale(k, 0.06f), Is.EqualTo(1f).Within(1e-4f));
            Assert.That(HitConfirm.Scale(k, 0.18f), Is.GreaterThan(1.2f));
            Assert.That(HitConfirm.Scale(k, 0.3f), Is.EqualTo(1.5f).Within(1e-4f));
            Assert.That(HitConfirm.Visible(k, 0.25f), Is.True);
            Assert.That(HitConfirm.Visible(k, 0.3f), Is.False);
        }

        [Test]
        public void FastestAutomaticReadsAsSeparateHits()
        {
            // Each confirm restarts the marker; the next one arrives after the pop has settled.
            for (int id = WeaponCatalog.WaspSidearm; id <= WeaponCatalog.MorrowLmg; id++)
            {
                var w = WeaponCatalog.Get(id);
                Assert.That(w.SecondsBetweenShots, Is.GreaterThan(HitConfirm.PopSeconds), "weapon " + id);
            }
            Assert.That(HitConfirm.Replaces(HitConfirmKind.Hit, 0.071f, HitConfirmKind.Hit), Is.True);
            Assert.That(HitConfirm.Replaces(HitConfirmKind.Hit, 0.071f, HitConfirmKind.Blocked), Is.True);
        }

        [Test]
        public void HitDoesNotCutEliminationShort()
        {
            Assert.That(HitConfirm.Replaces(HitConfirmKind.Elimination, 0.1f, HitConfirmKind.Hit), Is.False);
            Assert.That(HitConfirm.Replaces(HitConfirmKind.Elimination, 0.1f, HitConfirmKind.Blocked), Is.False);
            Assert.That(HitConfirm.Replaces(HitConfirmKind.Elimination, 0.1f, HitConfirmKind.Elimination), Is.True);
            Assert.That(HitConfirm.Replaces(HitConfirmKind.Elimination, 0.3f, HitConfirmKind.Hit), Is.True);
            Assert.That(HitConfirm.Replaces(HitConfirmKind.Hit, 0.05f, HitConfirmKind.Elimination), Is.True);
        }

        [Test]
        public void HapticOnEliminationsOnlyForAutomatics()
        {
            Assert.That(HitConfirm.WantsHaptic(HitConfirmKind.Elimination, FireMode.Auto), Is.True);
            Assert.That(HitConfirm.WantsHaptic(HitConfirmKind.Hit, FireMode.Auto), Is.False);
            Assert.That(HitConfirm.WantsHaptic(HitConfirmKind.Hit, FireMode.Semi), Is.True);
            Assert.That(HitConfirm.WantsHaptic(HitConfirmKind.Hit, FireMode.Pump), Is.True);
            Assert.That(HitConfirm.WantsHaptic(HitConfirmKind.Elimination, FireMode.Semi), Is.True);
            foreach (FireMode m in System.Enum.GetValues(typeof(FireMode)))
                Assert.That(HitConfirm.WantsHaptic(HitConfirmKind.Blocked, m), Is.False);
        }

        [Test]
        public void CuePitchStaysWithinSpreadAndIsDistinctForEveryPlayerId()
        {
            var seen = new System.Collections.Generic.List<float>();
            for (int id = 0; id < 8; id++)
            {
                float p = HitConfirm.CuePitch(id);
                Assert.That(p, Is.InRange(1f - HitConfirm.PitchSpread - 1e-5f, 1f + HitConfirm.PitchSpread + 1e-5f));
                foreach (float q in seen) Assert.That(System.Math.Abs(p - q), Is.GreaterThan(0.005f));
                seen.Add(p);
            }
            Assert.That(System.Math.Abs(HitConfirm.CuePitch(0) - HitConfirm.CuePitch(1)), Is.GreaterThan(HitConfirm.PitchSpread));
            Assert.That(HitConfirm.CuePitch(-1), Is.InRange(0.96f, 1.04f));
        }
    }
}

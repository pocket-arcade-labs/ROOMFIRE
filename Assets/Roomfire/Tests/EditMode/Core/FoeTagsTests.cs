using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class FoeTagsTests
    {
        [Test]
        public void OwnTeamIsAllyOnEitherSideAndEveryoneIsAnEnemyWithoutTeams()
        {
            Assert.That(FoeTags.SideOf(Team.Alpha, Team.Alpha, true), Is.EqualTo(Allegiance.Ally));
            Assert.That(FoeTags.SideOf(Team.Bravo, Team.Bravo, true), Is.EqualTo(Allegiance.Ally));
            Assert.That(FoeTags.SideOf(Team.Bravo, Team.Alpha, true), Is.EqualTo(Allegiance.Enemy));
            Assert.That(FoeTags.SideOf(Team.Alpha, Team.Bravo, true), Is.EqualTo(Allegiance.Enemy));
            Assert.That(FoeTags.SideOf(Team.None, Team.Alpha, true), Is.EqualTo(Allegiance.Neutral));
            Assert.That(FoeTags.SideOf(Team.None, Team.None, false), Is.EqualTo(Allegiance.Enemy));
            Assert.That(FoeTags.SideOf(Team.Alpha, Team.Alpha, false), Is.EqualTo(Allegiance.Enemy));
        }

        [Test]
        public void OnlyPlayersInPlayAreTagged()
        {
            Assert.That(FoeTags.Tagged(LifeState.Alive), Is.True);
            Assert.That(FoeTags.Tagged(LifeState.KillCam), Is.False);
            Assert.That(FoeTags.Tagged(LifeState.WalkingBack), Is.False);
            Assert.That(FoeTags.Tagged(LifeState.Spectating), Is.False);
        }

        [Test]
        public void PoseOlderThanHalfASecondIsStale()
        {
            Assert.That(FoeTags.IsStale(10.0, 10.4), Is.False);
            Assert.That(FoeTags.IsStale(10.0, 10.5), Is.False);
            Assert.That(FoeTags.IsStale(10.0, 10.51), Is.True);
        }

        [Test]
        public void AimDistanceIsTheGapFromTheRayToTheBodyAxis()
        {
            // Vertical body 0.4 m right of the ray, from 1.2 m below to 0.3 m above it.
            Assert.That(FoeTags.AimDistance(0.4f, -1.2f, 0.4f, 0.3f), Is.EqualTo(0.4f).Within(1e-5f));
            // Ray passes over the head: nearest point is the top end.
            Assert.That(FoeTags.AimDistance(0f, -2f, 0f, -0.8f), Is.EqualTo(0.8f).Within(1e-5f));
            // Ray through the body.
            Assert.That(FoeTags.AimDistance(0f, -1f, 0f, 1f), Is.EqualTo(0f).Within(1e-5f));
            // Degenerate axis.
            Assert.That(FoeTags.AimDistance(3f, 4f, 3f, 4f), Is.EqualTo(5f).Within(1e-5f));
        }

        [Test]
        public void PlateFadesOutInsideAboutAMetreOfTheCrosshair()
        {
            Assert.That(FoeTags.AimAlpha(0f), Is.Zero);
            Assert.That(FoeTags.AimAlpha(0.6f), Is.Zero);
            Assert.That(FoeTags.AimAlpha(0.8f), Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(FoeTags.AimAlpha(1f), Is.EqualTo(1f));
            Assert.That(FoeTags.AimAlpha(5f), Is.EqualTo(1f));
        }

        [Test]
        public void OpacityStepsAtTheFadeRateWithoutOvershoot()
        {
            Assert.That(FoeTags.StepAlpha(0f, 1f, 0.1f), Is.EqualTo(0.6f).Within(1e-5f));
            Assert.That(FoeTags.StepAlpha(0.9f, 1f, 0.1f), Is.EqualTo(1f));
            Assert.That(FoeTags.StepAlpha(1f, 0f, 0.05f), Is.EqualTo(0.7f).Within(1e-5f));
            Assert.That(FoeTags.StepAlpha(0.1f, 0f, 0.1f), Is.EqualTo(0f));
        }

        [Test]
        public void ShapeSizeIsClampedBothWays()
        {
            Assert.That(FoeTags.ShapeSize(100f), Is.EqualTo(FoeTags.ShapeMin));
            Assert.That(FoeTags.ShapeSize(500f), Is.EqualTo(50f).Within(1e-4f));
            Assert.That(FoeTags.ShapeSize(5000f), Is.EqualTo(FoeTags.ShapeMax));
        }

        [Test]
        public void AllyNameAlwaysShowsAndEnemyNameOnlyBrieflyAfterAHit()
        {
            Assert.That(FoeTags.ShowsName(Allegiance.Ally, float.PositiveInfinity), Is.True);
            Assert.That(FoeTags.ShowsName(Allegiance.Enemy, float.PositiveInfinity), Is.False);
            Assert.That(FoeTags.ShowsName(Allegiance.Enemy, 0f), Is.True);
            Assert.That(FoeTags.ShowsName(Allegiance.Enemy, 2.4f), Is.True);
            Assert.That(FoeTags.ShowsName(Allegiance.Enemy, 2.5f), Is.False);
            Assert.That(FoeTags.ShowsName(Allegiance.Neutral, 0f), Is.False);
        }

        [Test]
        public void SmoothingConvergesAndIsFrameRateIndependent()
        {
            float a = 0f, b = 0f;
            for (int i = 0; i < 2; i++) a = FoeTags.SmoothToward(a, 100f, 1f / 60f);
            b = FoeTags.SmoothToward(b, 100f, 1f / 30f);
            Assert.That(a, Is.EqualTo(b).Within(1e-3f));
            Assert.That(a, Is.GreaterThan(0f).And.LessThan(100f));
            Assert.That(FoeTags.SmoothToward(0f, 100f, 1f), Is.EqualTo(100f).Within(1e-3f));
        }

        [Test]
        public void SnapsOnlyOnAJumpOverAMetre()
        {
            Assert.That(FoeTags.Snaps(0.05f, 0.02f, 0.03f), Is.False);
            Assert.That(FoeTags.Snaps(0.6f, 0f, 0.6f), Is.False);
            Assert.That(FoeTags.Snaps(0.8f, 0f, 0.8f), Is.True);
            Assert.That(FoeTags.Snaps(0f, -1.5f, 0f), Is.True);
        }

        [Test]
        public void UnitsPerMeterFollowsTheProjectionScale()
        {
            // A 60 degree vertical field of view: m11 = 1 / tan(30 deg).
            float m11 = 1f / (float)System.Math.Tan(System.Math.PI / 6.0);
            // At 1 m the full 1920-unit panel height spans 2 tan(30 deg) = 1.155 m.
            Assert.That(FoeTags.UnitsPerMeter(1920f, m11, 1f), Is.EqualTo(1920f / 1.1547f).Within(0.5f));
            Assert.That(FoeTags.UnitsPerMeter(1920f, m11, 4f), Is.EqualTo(FoeTags.UnitsPerMeter(1920f, m11, 1f) / 4f).Within(1e-3f));
            Assert.That(FoeTags.UnitsPerMeter(1920f, m11, 0f), Is.EqualTo(0f));
        }
    }

    public class DamageFeedbackTests
    {
        [Test]
        public void ScreenAngleIsClockwiseFromUp()
        {
            Assert.That(DamageFeedback.ScreenAngle(0f, 1f), Is.EqualTo(0f).Within(1e-4f));
            Assert.That(DamageFeedback.ScreenAngle(1f, 0f), Is.EqualTo(90f).Within(1e-4f));
            Assert.That(DamageFeedback.ScreenAngle(-1f, 0f), Is.EqualTo(-90f).Within(1e-4f));
            Assert.That(System.Math.Abs(DamageFeedback.ScreenAngle(0f, -1f)), Is.EqualTo(180f).Within(1e-4f));
            Assert.That(DamageFeedback.ScreenAngle(1f, 1f), Is.EqualTo(45f).Within(1e-4f));
            Assert.That(DamageFeedback.ScreenAngle(0f, 0f), Is.EqualTo(0f));
        }

        [Test]
        public void ArcThicknessFollowsDamage()
        {
            Assert.That(DamageFeedback.ArcThickness(0f), Is.EqualTo(DamageFeedback.ArcThinnest));
            Assert.That(DamageFeedback.ArcThickness(10f), Is.EqualTo(DamageFeedback.ArcThinnest));
            Assert.That(DamageFeedback.ArcThickness(35f), Is.EqualTo(13f).Within(1e-4f));
            Assert.That(DamageFeedback.ArcThickness(104f), Is.EqualTo(DamageFeedback.ArcThickest));
        }

        [Test]
        public void ArcHoldsThenFadesOutByOneSecond()
        {
            Assert.That(DamageFeedback.ArcAlpha(-0.01f), Is.Zero);
            Assert.That(DamageFeedback.ArcAlpha(0f), Is.EqualTo(1f));
            Assert.That(DamageFeedback.ArcAlpha(0.2f), Is.EqualTo(1f));
            Assert.That(DamageFeedback.ArcAlpha(0.6f), Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(DamageFeedback.ArcAlpha(1f), Is.Zero);
        }

        [Test]
        public void EdgeFlashIsBriefAndScalesWithDamage()
        {
            Assert.That(DamageFeedback.FlashAlpha(0f, 0f), Is.EqualTo(DamageFeedback.FlashMin).Within(1e-5f));
            Assert.That(DamageFeedback.FlashAlpha(0f, 200f), Is.EqualTo(DamageFeedback.FlashMax).Within(1e-5f));
            Assert.That(DamageFeedback.FlashAlpha(0.15f, 200f), Is.EqualTo(DamageFeedback.FlashMax * 0.5f).Within(1e-4f));
            Assert.That(DamageFeedback.FlashAlpha(0.3f, 200f), Is.Zero);
        }

        [Test]
        public void ReduceFlashingRestartsTheEdgeFlashAtMostThreeTimesASecond()
        {
            Assert.That(DamageFeedback.CanRestartFlash(0.05f, false), Is.True);
            Assert.That(DamageFeedback.CanRestartFlash(0.05f, true), Is.False);
            Assert.That(DamageFeedback.CanRestartFlash(0.33f, true), Is.False);
            Assert.That(DamageFeedback.CanRestartFlash(0.34f, true), Is.True);
            Assert.That(DamageFeedback.CanRestartFlash(float.PositiveInfinity, true), Is.True);
            // Hits every 0.1 s for 3 s: at most 3 starts in any second.
            float last = float.NegativeInfinity;
            var starts = new System.Collections.Generic.List<float>();
            for (int i = 0; i < 30; i++)
            {
                float now = i * 0.1f;
                if (!DamageFeedback.CanRestartFlash(now - last, true)) continue;
                last = now;
                starts.Add(now);
            }
            for (int i = 0; i < starts.Count; i++)
                Assert.That(starts.FindAll(t => t >= starts[i] && t < starts[i] + 1f).Count, Is.LessThanOrEqualTo(3));
        }

        [Test]
        public void HapticGrowsWithDamage()
        {
            Assert.That(DamageFeedback.HapticIntensity(0f), Is.EqualTo(0.4f).Within(1e-5f));
            Assert.That(DamageFeedback.HapticIntensity(12f), Is.EqualTo(0.7f).Within(1e-5f));
            Assert.That(DamageFeedback.HapticIntensity(100f), Is.EqualTo(1f));
        }
    }
}

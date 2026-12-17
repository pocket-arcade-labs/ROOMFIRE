using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class ShotResolverTests
    {
        private static PoseHistory Still(V3 pos, V3 fwd, double from = 0, double to = 1)
        {
            var h = new PoseHistory();
            for (double t = from; t <= to + 1e-9; t += 1.0 / 30) h.Add(new PoseSample { Time = t, Position = pos, Forward = fwd });
            return h;
        }

        [Test]
        public void AimedStraightAtTarget_Hits_AtTheHostMeasuredDistance()
        {
            var shooter = Still(new V3(0, 1.5f, 0), new V3(0, 0, 1));
            var target = Still(new V3(0, 1.5f, 5), new V3(0, 0, -1));
            Assert.That(ShotResolver.Resolve(shooter, target, 1.0, 1.0, 0f, 0f, true, out var d), Is.True);
            // Target's body sits 0.2 m behind its phone, i.e. further away: ~5.2 m minus the capsule radius.
            Assert.That(d, Is.InRange(4.7f, 5.3f));
        }

        [Test]
        public void AimedOneMetreWide_Misses()
        {
            var shooter = Still(new V3(0, 1.5f, 0), new V3(0, 0, 1));
            var target = Still(new V3(1f, 1.5f, 5), new V3(0, 0, -1));
            Assert.That(ShotResolver.Resolve(shooter, target, 1.0, 1.0, 0f, 0f, true, out _), Is.False);
        }

        [Test]
        public void TighterCapsuleWithoutBodyCheck_RejectsAGrazingShot()
        {
            // Axis passes 0.34 m from the body centre: inside 0.25+0.12, outside 0.2+0.12.
            var shooter = Still(new V3(0.34f, 1.5f, 0), new V3(0, 0, 1));
            var target = Still(new V3(0, 1.5f, 5), new V3(0, 0, -1));
            Assert.That(ShotResolver.Resolve(shooter, target, 1.0, 1.0, 0f, 0f, true, out _), Is.True);
            Assert.That(ShotResolver.Resolve(shooter, target, 1.0, 1.0, 0f, 0f, false, out _), Is.False);
        }

        [Test]
        public void RewindsTheTargetToTheShotTime()
        {
            // Target strafes from x=0 (t=0.9) to x=2 (t=1.0). The shooter fired at t=0.9 at x=0.
            var shooter = Still(new V3(0, 1.5f, 0), new V3(0, 0, 1));
            var target = new PoseHistory();
            for (int i = 0; i <= 3; i++)
            {
                double t = 0.9 + i / 30.0;
                target.Add(new PoseSample { Time = t, Position = new V3((float)((t - 0.9) * 20), 1.5f, 5), Forward = new V3(0, 0, -1) });
            }
            Assert.That(ShotResolver.Resolve(shooter, target, 0.9, 1.0, 0f, 0f, true, out _), Is.True);
            Assert.That(ShotResolver.Resolve(shooter, target, 1.0, 1.0, 0f, 0f, true, out _), Is.False);
        }

        [Test]
        public void NeverRewindsMoreThan150ms()
        {
            // Claimed shot time 0.5 s ago: clamped to now-0.15, where the target has already moved away.
            var shooter = Still(new V3(0, 1.5f, 0), new V3(0, 0, 1));
            var target = new PoseHistory();
            for (int i = 0; i <= 30; i++)
            {
                double t = i / 30.0;
                target.Add(new PoseSample { Time = t, Position = new V3(t < 0.6 ? 0f : 3f, 1.5f, 5), Forward = new V3(0, 0, -1) });
            }
            Assert.That(ShotResolver.Resolve(shooter, target, 0.5, 1.0, 0f, 0f, true, out _), Is.False);
        }

        [Test]
        public void BeyondWeaponRange_Misses()
        {
            var shooter = Still(new V3(0, 1.5f, 0), new V3(0, 0, 1));
            var target = Still(new V3(0, 1.5f, 20), new V3(0, 0, -1));
            Assert.That(ShotResolver.Resolve(shooter, target, 1.0, 1.0, 0f, 10f, true, out _), Is.False);
        }
    }
}

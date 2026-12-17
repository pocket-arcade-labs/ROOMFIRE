using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class LagCompensationTests
    {
        private static PoseSample At(double t, float x) => new PoseSample { Time = t, Position = new V3(x, 1.5f, 5f), Forward = new V3(0f, 0f, -1f) };

        [Test]
        public void History_InterpolatesBetweenSamples_AndClampsRewindTo150ms()
        {
            var h = new PoseHistory();
            for (int i = 0; i <= 30; i++) h.Add(At(i / 30.0, i * 0.1f)); // moving 3 m/s on x
            double now = 1.0;
            Assert.That(h.Sample(0.95, now, out var p), Is.True);
            Assert.That(p.Position.X, Is.EqualTo(2.85f).Within(0.01f));
            h.Sample(0.2, now, out p); // asks for 800 ms ago: clamped to 150 ms
            Assert.That(p.Position.X, Is.EqualTo(2.55f).Within(0.01f));
            h.Sample(2.0, now, out p); // future: latest
            Assert.That(p.Position.X, Is.EqualTo(3f).Within(0.001f));
        }

        [Test]
        public void History_IgnoresOutOfOrderSamples()
        {
            var h = new PoseHistory();
            h.Add(At(1.0, 1f));
            h.Add(At(0.5, 9f));
            Assert.That(h.Count, Is.EqualTo(1));
        }

        [Test]
        public void Capsule_HitsTorso_MissesBeside_AndRespectsRange()
        {
            var pose = At(0, 0f); // device at (0,1.5,5), facing -z toward the shooter
            PlayerCapsule.Axis(pose, 0f, out var bottom, out var top);
            Assert.That(bottom.Z, Is.EqualTo(5.2f).Within(1e-4f)); // body behind the phone
            var origin = new V3(0f, 1.4f, 0f);
            Assert.That(PlayerCapsule.Raycast(origin, new V3(0f, 0f, 1f), 30f, bottom, top, PlayerCapsule.Radius, out float d), Is.True);
            Assert.That(d, Is.EqualTo(5.2f).Within(0.01f));
            var aside = new V3(0.6f, 0f, 5.2f);
            float len = aside.Length;
            Assert.That(PlayerCapsule.Raycast(origin, aside * (1f / len), 30f, bottom, top, PlayerCapsule.Radius, out _), Is.False);
            Assert.That(PlayerCapsule.Raycast(origin, new V3(0f, 0f, 1f), 3f, bottom, top, PlayerCapsule.Radius, out _), Is.False);
            Assert.That(PlayerCapsule.Raycast(origin, new V3(0f, 0f, -1f), 30f, bottom, top, PlayerCapsule.Radius, out _), Is.False, "behind the shooter");
        }

        [Test]
        public void Capsule_UnconfirmedRadiusIsTighter()
        {
            var pose = At(0, 0f);
            PlayerCapsule.Axis(pose, 0f, out var bottom, out var top);
            var origin = new V3(0f, 1.0f, 0f);
            // Passes 0.35 m from the axis: inside 0.25+0.12, outside 0.2+0.12.
            var target = new V3(0.35f, 1.0f, 5.2f) - origin;
            var dir = target * (1f / target.Length);
            Assert.That(PlayerCapsule.Raycast(origin, dir, 30f, bottom, top, PlayerCapsule.Radius, out _), Is.True);
            Assert.That(PlayerCapsule.Raycast(origin, dir, 30f, bottom, top, PlayerCapsule.RadiusUnconfirmed, out _), Is.False);
        }
    }
}

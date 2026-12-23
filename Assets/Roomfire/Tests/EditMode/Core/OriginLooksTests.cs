using System;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class OriginLooksTests
    {
        // Where the shared space really begins on this phone, and how it is turned.
        private const float X = 1.2f, Y = -0.4f, Z = 2.5f, Yaw = 170f;

        private static V3 Here(V3 shared)
        {
            double a = Yaw * Math.PI / 180, s = Math.Sin(a), c = Math.Cos(a);
            return new V3((float)(X + shared.X * c + shared.Z * s), Y + shared.Y, (float)(Z + shared.Z * c - shared.X * s));
        }

        [Test]
        public void TheyAgreeWhileTheHostsPhoneMovesInTheHand()
        {
            var looks = new OriginLooks(8);
            var rng = new Random(4);
            double Off(double most) => (rng.NextDouble() * 2 - 1) * most;
            for (int i = 0; i < 8; i++)
            {
                // The host stands 2 m from where the code was shown first and turns slowly.
                var shared = new V3(2f + i * 0.01f, 0.1f, 0.3f);
                float turned = 175f + i * 2f;
                var h = Here(shared);
                var seen = new V3((float)(h.X + Off(0.01)), (float)(h.Y + Off(0.01)), (float)(h.Z + Off(0.01)));
                bool agreed = looks.Add(seen, Yaw + turned + (float)Off(1), shared, turned, out var origin, out float yaw);
                Assert.That(agreed, Is.EqualTo(i == 7));
                if (!agreed) continue;
                Assert.That(origin.X, Is.EqualTo(X).Within(0.03));
                Assert.That(origin.Y, Is.EqualTo(Y).Within(0.01));
                Assert.That(origin.Z, Is.EqualTo(Z).Within(0.03));
                Assert.That(Math.IEEERemainder(yaw - Yaw, 360), Is.EqualTo(0).Within(0.6));
            }
        }

        [Test]
        public void OneBadLookOnlyDelaysThem()
        {
            var looks = new OriginLooks(4);
            var zero = new V3(0f, 0f, 0f);
            bool Look(float x, float yaw) => looks.Add(new V3(x, 0f, 1f), yaw, zero, 0f, out _, out _);
            Assert.That(Look(0f, 0f) || Look(0f, 0f) || Look(0f, 0f), Is.False);
            Assert.That(Look(0.2f, 0f), Is.False, "20 cm away from the others");
            Assert.That(Look(0f, 0f) || Look(0f, 0f) || Look(0f, 0f), Is.False);
            Assert.That(Look(0f, 0f), Is.True, "it is out of the last four");
            Assert.That(Look(0f, 12f), Is.False, "turned by 12 degrees");
            looks.Clear();
            Assert.That(looks.Count, Is.Zero);
            Assert.That(Look(0f, 0f), Is.False);
        }
    }
}

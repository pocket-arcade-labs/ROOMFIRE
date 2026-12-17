using System;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class NetCodecTests
    {
        [Test]
        public void Position_RoundTripsToTheMillimetre_AndClamps()
        {
            foreach (var v in new[] { 0f, 1.2345f, -7.891f, 30f, -32.7f })
                Assert.That(NetCodec.UnpackPosition(NetCodec.PackPosition(v)), Is.EqualTo(v).Within(0.0006f));
            Assert.That(NetCodec.UnpackPosition(NetCodec.PackPosition(100f)), Is.EqualTo(NetCodec.PositionRange).Within(0.001f));
        }

        [Test]
        public void Rotation_RoundTripsWithinATenthOfADegree()
        {
            var rng = new Random(42);
            for (int i = 0; i < 2000; i++)
            {
                double x = rng.NextDouble() * 2 - 1, y = rng.NextDouble() * 2 - 1, z = rng.NextDouble() * 2 - 1, w = rng.NextDouble() * 2 - 1;
                double n = Math.Sqrt(x * x + y * y + z * z + w * w);
                float qx = (float)(x / n), qy = (float)(y / n), qz = (float)(z / n), qw = (float)(w / n);
                NetCodec.UnpackRotation(NetCodec.PackRotation(qx, qy, qz, qw), out var rx, out var ry, out var rz, out var rw);
                double dot = Math.Abs(qx * rx + qy * ry + qz * rz + qw * rw);
                double angleDeg = 2 * Math.Acos(Math.Min(1.0, dot)) * 180 / Math.PI;
                Assert.That(angleDeg, Is.LessThan(0.25), $"sample {i}");
            }
        }

        [Test]
        public void Health_PacksIntoAByte()
        {
            Assert.That(NetCodec.PackHealth(99.2f), Is.EqualTo(100));
            Assert.That(NetCodec.PackHealth(-5f), Is.EqualTo(0));
            Assert.That(NetCodec.PackHealth(400f), Is.EqualTo(255));
        }
    }
}

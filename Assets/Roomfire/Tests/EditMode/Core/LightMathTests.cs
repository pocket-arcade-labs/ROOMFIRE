using System;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class LightMathTests
    {
        [Test]
        public void BrightnessHalfIsLevelOneAndClamps()
        {
            Assert.That(LightMath.LevelFromBrightness(0.5f), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(LightMath.LevelFromBrightness(0.25f), Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(LightMath.LevelFromBrightness(0f), Is.EqualTo(LightMath.MinLevel));
            Assert.That(LightMath.LevelFromBrightness(5f), Is.EqualTo(LightMath.MaxLevel));
        }

        [Test]
        public void InteriorGradientIsBrighterFromTheCeiling()
        {
            LightMath.InteriorGradient(1f, out float c0, out float c1);
            var c = new float[9];
            c[0] = c0; c[1] = c1;
            Assert.That(LightMath.EvaluateSh(c, 0, 0f, 1f, 0f), Is.EqualTo(0.36f).Within(1e-6f));
            Assert.That(LightMath.EvaluateSh(c, 0, 1f, 0f, 0f), Is.EqualTo(0.30f).Within(1e-6f));
            Assert.That(LightMath.EvaluateSh(c, 0, 0f, -1f, 0f), Is.EqualTo(0.24f).Within(1e-6f));

            LightMath.InteriorGradient(0.5f, out float d0, out float d1);
            Assert.That(d0 + d1, Is.EqualTo(0.18f).Within(1e-6f));
        }

        [Test]
        public void TheGuessedLightIsAsStrongAsRealRooms()
        {
            // Light on a surface facing up, down, and to the lit and the unlit side, per unit of level, between
            // the quarter and three quarter marks of 17 real rooms seen in eight directions
            // (tools/lighting/measure_rooms.py). Before DECISIONS 152 the held weapon got 0.15 on every side.
            double pitch = LightMath.RoomLightPitch * Math.PI / 180;
            float sideways = LightMath.RoomLightPerLevel * (float)Math.Cos(pitch), down = LightMath.RoomLightPerLevel * (float)Math.Sin(pitch);
            Assert.That(LightMath.AmbientUp + down, Is.InRange(0.28f, 1.48f));
            Assert.That(LightMath.AmbientDown, Is.InRange(0.15f, 0.33f));
            Assert.That(LightMath.NeutralAmbient + sideways, Is.InRange(0.48f, 1.55f));
            Assert.That(LightMath.NeutralAmbient, Is.InRange(0.16f, 0.41f));
        }

        [Test]
        public void TintKeepsHueWithLargestChannelOne()
        {
            float r = 0.5f, g = 0.25f, b = 0.1f;
            LightMath.NormalizeTint(ref r, ref g, ref b);
            Assert.That(r, Is.EqualTo(1f).Within(1e-6f));
            Assert.That(g, Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(b, Is.EqualTo(0.2f).Within(1e-6f));

            r = g = b = 0f;
            LightMath.NormalizeTint(ref r, ref g, ref b);
            Assert.That(new[] { r, g, b }, Is.EqualTo(new[] { 1f, 1f, 1f }));
        }

        [Test]
        public void ReflectionFollowsTheLevelUpToOne()
        {
            Assert.That(LightMath.ReflectionIntensity(0.648f), Is.EqualTo(0.648f).Within(1e-6f));
            Assert.That(LightMath.ReflectionIntensity(1.6f), Is.EqualTo(1f));
            Assert.That(LightMath.ReflectionIntensity(0.05f), Is.EqualTo(0.1f));
        }

        [Test]
        public void RoomTintHasUnitLuminanceAndIsDesaturated()
        {
            float r = 1f, g = 0.59f, b = 0.284f;               // a 3600 K estimate
            LightMath.RoomTint(ref r, ref g, ref b);
            Assert.That(0.2126f * r + 0.7152f * g + 0.0722f * b, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(r, Is.EqualTo(1f + 0.5f * 0.527f).Within(2e-3f));   // lerp(white, 1.527, 0.5)
            Assert.That(r > g && g > b, Is.True);                            // still warm
            Assert.That(b, Is.EqualTo(0.717f).Within(2e-3f));

            float r2 = 0.2f, g2 = 0.118f, b2 = 0.0568f;        // the same colour, reported darker
            LightMath.RoomTint(ref r2, ref g2, ref b2);
            Assert.That(new[] { r2, g2, b2 }, Is.EqualTo(new[] { r, g, b }).Within(1e-5f));

            r = g = b = 1f;
            LightMath.RoomTint(ref r, ref g, ref b);
            Assert.That(new[] { r, g, b }, Is.EqualTo(new[] { 1f, 1f, 1f }).Within(1e-5f));

            r = g = b = 0f;                                    // nothing in it: white
            LightMath.RoomTint(ref r, ref g, ref b);
            Assert.That(new[] { r, g, b }, Is.EqualTo(new[] { 1f, 1f, 1f }).Within(1e-5f));

            r = 1f; g = 0f; b = 0f;                            // pure red: luminance floored, at most 4x
            LightMath.RoomTint(ref r, ref g, ref b);
            Assert.That(r, Is.EqualTo(1f + 0.5f * 3f).Within(1e-5f));
            Assert.That(g, Is.EqualTo(0.5f).Within(1e-5f));
        }

        [Test]
        public void AutoTierNeedsAboutSixGigabytes()
        {
            Assert.That(LightMath.AutoPicksHighTier(3800), Is.False);  // a 4 GB phone
            Assert.That(LightMath.AutoPicksHighTier(5600), Is.True);   // a 6 GB phone reports a little under 6144
        }

        [Test]
        public void ShRotationMovesTheLightingWithTheRotation()
        {
            var rnd = new Random(7);
            var c = new float[9];
            for (int i = 0; i < 9; i++) c[i] = (float)(rnd.NextDouble() * 2 - 1);
            var rotated = (float[])c.Clone();

            // Yaw 40 degrees about y, then pitch 25 about x: R = Rx * Ry.
            double ay = 40 * Math.PI / 180, ax = 25 * Math.PI / 180;
            float cy = (float)Math.Cos(ay), sy = (float)Math.Sin(ay), cx = (float)Math.Cos(ax), sx = (float)Math.Sin(ax);
            float[] ry = { cy, 0, sy, 0, 1, 0, -sy, 0, cy };
            float[] rx = { 1, 0, 0, 0, cx, -sx, 0, sx, cx };
            var r = new float[9];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    r[3 * i + j] = rx[3 * i] * ry[j] + rx[3 * i + 1] * ry[3 + j] + rx[3 * i + 2] * ry[6 + j];
            LightMath.RotateSh(rotated, 0, r);

            for (int k = 0; k < 50; k++)
            {
                float x = (float)(rnd.NextDouble() * 2 - 1), y = (float)(rnd.NextDouble() * 2 - 1), z = (float)(rnd.NextDouble() * 2 - 1);
                float len = (float)Math.Sqrt(x * x + y * y + z * z);
                if (len < 0.1f) continue;
                x /= len; y /= len; z /= len;
                float rxv = r[0] * x + r[1] * y + r[2] * z;
                float ryv = r[3] * x + r[4] * y + r[5] * z;
                float rzv = r[6] * x + r[7] * y + r[8] * z;
                Assert.That(LightMath.EvaluateSh(rotated, 0, rxv, ryv, rzv),
                    Is.EqualTo(LightMath.EvaluateSh(c, 0, x, y, z)).Within(1e-4f));
            }
        }

        [Test]
        public void IdentityRotationLeavesShUnchanged()
        {
            var c = new float[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 };
            var copy = (float[])c.Clone();
            LightMath.RotateSh(c, 0, new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 });
            for (int i = 0; i < 9; i++) Assert.That(c[i], Is.EqualTo(copy[i]).Within(1e-5f));
        }
    }
}

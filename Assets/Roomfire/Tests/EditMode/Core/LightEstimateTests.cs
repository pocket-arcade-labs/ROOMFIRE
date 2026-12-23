using System;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    /// <summary>The light level per platform, its one-stop range and smoothing (DECISIONS 99).</summary>
    public class LightEstimateTests
    {
        // AR Foundation fills averageBrightness and averageIntensityInLumens from each other: lumens = brightness x 2000.
        private static LightReading Iphone(float lumens) => new LightReading
        {
            Lumens = lumens, Brightness = Math.Min(lumens / 2000f, 1f), MainLightBrightness = float.NaN, LumensNative = true,
        };

        private static LightReading ArCoreAmbient(float brightness) => new LightReading
        {
            Lumens = brightness * 2000f, Brightness = brightness, MainLightBrightness = float.NaN, LumensNative = false,
        };

        private static LightReading ArCoreHdr(float mainLightLumens) => new LightReading
        {
            Lumens = float.NaN, Brightness = float.NaN, MainLightBrightness = Math.Min(mainLightLumens / 2000f, 1f), LumensNative = false,
        };

        [Test]
        public void IphoneLevelIsLumensOverAThousand()
        {
            Assert.That(LightMath.PickLevel(Iphone(1000f), out float level), Is.EqualTo(LevelSource.Lumens));
            Assert.That(level, Is.EqualTo(1f).Within(1e-6f));
            LightMath.PickLevel(Iphone(650f), out level);
            Assert.That(level, Is.EqualTo(0.65f).Within(1e-6f));
            // Within one stop: a dim room holds at half, a bright one at double.
            LightMath.PickLevel(Iphone(120f), out level);
            Assert.That(level, Is.EqualTo(0.5f));
            LightMath.PickLevel(Iphone(4000f), out level);
            Assert.That(level, Is.EqualTo(2f));
        }

        [Test]
        public void ArCoreAmbientLevelIsBrightnessOverAHalf()
        {
            Assert.That(LightMath.PickLevel(ArCoreAmbient(0.311f), out float level), Is.EqualTo(LevelSource.Brightness));
            Assert.That(level, Is.EqualTo(0.622f).Within(1e-5f));
        }

        [Test]
        public void ArCoreHdrLevelComesFromTheMainLight()
        {
            // Environmental HDR reports no average brightness: before, the level never moved from 1.
            Assert.That(LightMath.PickLevel(ArCoreHdr(700f), out float level), Is.EqualTo(LevelSource.MainLight));
            Assert.That(level, Is.EqualTo(0.7f).Within(1e-5f));
            // The reported brightness is the light's intensity, within one stop of a half.
            Assert.That(LightMath.ReportedLightIntensity(0.35f), Is.EqualTo(0.35f).Within(1e-5f));
            Assert.That(LightMath.ReportedLightIntensity(0.05f), Is.EqualTo(0.25f));
            Assert.That(LightMath.ReportedLightIntensity(1f), Is.EqualTo(1f));
        }

        [Test]
        public void NothingReportedKeepsLevelOne()
        {
            Assert.That(LightMath.PickLevel(LightReading.None, out float level), Is.EqualTo(LevelSource.None));
            Assert.That(level, Is.EqualTo(1f));
            Assert.That(LightMath.ClampLevel(float.NaN), Is.EqualTo(1f));
        }

        [Test]
        public void LumensWithoutBrightnessCountEvenWhenNotNative()
        {
            var r = LightReading.None;
            r.Lumens = 800f;
            Assert.That(LightMath.PickLevel(r, out float level), Is.EqualTo(LevelSource.Lumens));
            Assert.That(level, Is.EqualTo(0.8f).Within(1e-6f));
        }

        [Test]
        public void GrainFollowsTheRoomNotTheClampedLevel()
        {
            LightMath.PickLevel(Iphone(120f), out float level, out float raw);
            Assert.That(level, Is.EqualTo(0.5f));
            Assert.That(raw, Is.EqualTo(0.12f).Within(1e-6f));
            Assert.That(LightMath.DarknessFromLevel(raw), Is.EqualTo(0.88f).Within(1e-6f));
            Assert.That(LightMath.DarknessFromLevel(1.4f), Is.EqualTo(0f));
            Assert.That(LightMath.DarknessFromLevel(-1f), Is.EqualTo(1f));
            LightMath.PickLevel(LightReading.None, out _, out raw);
            Assert.That(raw, Is.EqualTo(1f));
        }

        [Test]
        public void ReportedAmbientIsHeldWithinOneStopOfNeutral()
        {
            float neutral = LightMath.NeutralAmbient;
            Assert.That(neutral, Is.EqualTo(0.30f).Within(1e-6f));
            Assert.That(LightMath.AmbientStopScale(neutral), Is.EqualTo(1f));
            Assert.That(LightMath.AmbientStopScale(0.6f), Is.EqualTo(1f));
            Assert.That(LightMath.AmbientStopScale(0.07f) * 0.07f, Is.EqualTo(neutral * 0.5f).Within(1e-6f));
            Assert.That(LightMath.AmbientStopScale(3.5f) * 3.5f, Is.EqualTo(neutral * 2f).Within(1e-5f));
            Assert.That(LightMath.AmbientStopScale(0f), Is.EqualTo(0f));
            Assert.That(LightMath.AmbientStopScale(float.NaN), Is.EqualTo(0f));
        }

        [Test]
        public void SmoothingFollowsALampWithinASecond()
        {
            Assert.That(LightMath.SmoothingFactor(0f), Is.EqualTo(0f));
            Assert.That(LightMath.SmoothingFactor(LightMath.SmoothingSeconds), Is.EqualTo(1f - (float)Math.Exp(-1)).Within(1e-6f));
            // 60 frames of 1/60 s close 94% of a step.
            float x = 0f;
            for (int i = 0; i < 60; i++) x += (1f - x) * LightMath.SmoothingFactor(1f / 60f);
            Assert.That(x, Is.GreaterThan(0.93f).And.LessThan(0.96f));
            Assert.That(LightMath.SmoothingSeconds, Is.InRange(0.3f, 0.5f));
        }
    }
}

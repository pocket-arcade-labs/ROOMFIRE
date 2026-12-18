using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class MuzzleFlashTests
    {
        [Test]
        public void FlashIsOnForTheShotsFrameAndTheNext()
        {
            Assert.That(MuzzleFlash.Visible(100, 99), Is.False);
            Assert.That(MuzzleFlash.Visible(100, 100), Is.True);
            Assert.That(MuzzleFlash.Visible(100, 101), Is.True);
            Assert.That(MuzzleFlash.Visible(100, 102), Is.False);
            Assert.That(MuzzleFlash.FramesOn, Is.EqualTo(2));
        }

        [Test]
        public void AWeaponThatHasNotFiredShowsNoFlash()
        {
            Assert.That(MuzzleFlash.Visible(MuzzleFlash.NeverFired, 0), Is.False);
            Assert.That(MuzzleFlash.Visible(MuzzleFlash.NeverFired, 1), Is.False);
            Assert.That(MuzzleFlash.Visible(MuzzleFlash.NeverFired, int.MaxValue), Is.False);
        }

        [Test]
        public void LightStaysInRangeForEveryClassAndFlicker()
        {
            foreach (WeaponClass c in System.Enum.GetValues(typeof(WeaponClass)))
            {
                float baseLight = MuzzleFlash.LightIntensity(c);
                Assert.That(baseLight, Is.InRange(MuzzleFlash.LightMin, MuzzleFlash.LightMax), c.ToString());
                foreach (double r in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
                {
                    float v = MuzzleFlash.LightIntensity(c, r);
                    Assert.That(v, Is.InRange(MuzzleFlash.LightMin, MuzzleFlash.LightMax), $"{c} at {r}");
                    Assert.That(v, Is.EqualTo(baseLight).Within(baseLight * MuzzleFlash.LightFlicker + 1e-5f), $"{c} at {r}");
                }
            }
            // A pistol flashes least and a shotgun most.
            Assert.That(MuzzleFlash.LightIntensity(WeaponClass.Sidearm), Is.LessThan(MuzzleFlash.LightIntensity(WeaponClass.AssaultRifle)));
            Assert.That(MuzzleFlash.LightIntensity(WeaponClass.Shotgun), Is.GreaterThan(MuzzleFlash.LightIntensity(WeaponClass.AssaultRifle)));
        }

        [Test]
        public void FlashSizeMakesUpForHowDeepTheHeavyGunsSit()
        {
            foreach (WeaponClass c in System.Enum.GetValues(typeof(WeaponClass)))
            {
                Assert.That(MuzzleFlash.Scale(c), Is.InRange(0.5f, 2.5f), c.ToString());
                Assert.That(MuzzleFlash.SightBurstDegrees(c), Is.InRange(1f, 4f), c.ToString());
                // The pistol's flash is the smallest, at the hip and aiming.
                if (c == WeaponClass.Sidearm) continue;
                Assert.That(MuzzleFlash.Scale(c), Is.GreaterThan(MuzzleFlash.Scale(WeaponClass.Sidearm)), c.ToString());
                Assert.That(MuzzleFlash.SightBurstDegrees(c), Is.GreaterThan(MuzzleFlash.SightBurstDegrees(WeaponClass.Sidearm)), c.ToString());
            }
            // The guns whose muzzles sit 1.1-1.2 m from the eye at the hip get 1.6-2.2 times the flash.
            foreach (var c in new[] { WeaponClass.Shotgun, WeaponClass.Marksman, WeaponClass.Lmg })
                Assert.That(MuzzleFlash.Scale(c), Is.InRange(1.6f, 2.2f), c.ToString());
        }

        [Test]
        public void ReduceFlashingTurnsLightAndGlowOff()
        {
            Assert.That(MuzzleFlash.LightOn(false), Is.True);
            Assert.That(MuzzleFlash.GlowOn(false), Is.True);
            Assert.That(MuzzleFlash.LightOn(true), Is.False);
            Assert.That(MuzzleFlash.GlowOn(true), Is.False);
        }

        [Test]
        public void TracerStartsAtTheMuzzleOnTheShotsFrame()
        {
            Assert.That(MuzzleFlash.TracerSpan(30f, 0f, 0, out float tail, out float head), Is.True);
            Assert.That(tail, Is.EqualTo(0f));
            Assert.That(head, Is.EqualTo(MuzzleFlash.TracerLength));
            // A path shorter than the streak is drawn whole.
            Assert.That(MuzzleFlash.TracerSpan(0.9f, 0f, 0, out tail, out head), Is.True);
            Assert.That((tail, head), Is.EqualTo((0f, 0.9f)));
        }

        [Test]
        public void RoomShotTracerShowsTwoFramesAndEndsAtTheHit()
        {
            const float dt = 1f / 60f, total = 3f;
            Assert.That(MuzzleFlash.TracerSpan(total, 0f, 0, out _, out _), Is.True);
            // At 240 m/s it is past a 3 m hit within the next frame: the end of the path is shown once.
            Assert.That(MuzzleFlash.TracerSpan(total, dt, 1, out float tail, out float head), Is.True);
            Assert.That(head, Is.EqualTo(total));
            Assert.That(tail, Is.EqualTo(total - MuzzleFlash.TracerLength * MuzzleFlash.TracerEndShare).Within(1e-5f));
            Assert.That(MuzzleFlash.TracerSpan(total, 2f * dt, 2, out _, out _), Is.False);
        }

        [Test]
        public void LongShotTracerFliesAtItsSpeedAndNeverPassesTheEnd()
        {
            const float dt = 1f / 60f, total = 40f;
            float lastTail = -1f;
            int frames = 0;
            for (int f = 0; f < 60; f++)
            {
                if (!MuzzleFlash.TracerSpan(total, f * dt, f, out float tail, out float head)) break;
                frames++;
                Assert.That(head, Is.LessThanOrEqualTo(total));
                Assert.That(head - tail, Is.LessThanOrEqualTo(MuzzleFlash.TracerLength + 1e-4f));
                Assert.That(tail, Is.GreaterThanOrEqualTo(lastTail));
                if (f > 0) Assert.That(tail, Is.EqualTo(MuzzleFlash.TracerSpeed * f * dt).Within(1e-3f));
                lastTail = tail;
            }
            // 40 m at 240 m/s is 1/6 s: 10 frames at 60 fps.
            Assert.That(frames, Is.EqualTo(10));
        }

        [Test]
        public void TracerWithNoPathIsNotDrawn()
        {
            Assert.That(MuzzleFlash.TracerSpan(0f, 0f, 0, out _, out _), Is.False);
            Assert.That(MuzzleFlash.TracerSpan(5f, 0f, -1, out _, out _), Is.False);
        }
    }
}

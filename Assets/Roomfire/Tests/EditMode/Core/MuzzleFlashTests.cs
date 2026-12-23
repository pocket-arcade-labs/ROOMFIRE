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
                // Wide enough for its tongues to show round the rear sight; under a third of the 30 degree view.
                Assert.That(MuzzleFlash.SightBurstDegrees(c), Is.InRange(6f, 10f), c.ToString());
                // The pistol's flash is the smallest, at the hip and aiming.
                if (c == WeaponClass.Sidearm) continue;
                Assert.That(MuzzleFlash.Scale(c), Is.GreaterThan(MuzzleFlash.Scale(WeaponClass.Sidearm)), c.ToString());
                Assert.That(MuzzleFlash.SightBurstDegrees(c), Is.GreaterThan(MuzzleFlash.SightBurstDegrees(WeaponClass.Sidearm)), c.ToString());
            }
            // Aimed, the muzzle's own burst shrinks but does not vanish: it still shows past the front sight.
            Assert.That(MuzzleFlash.AimedBurstShare, Is.InRange(0.3f, 0.8f));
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
        public void ThePhysicalCapKeepsTheFlashPhoneSizedOnLargerScreens()
        {
            // Landscape heights in pixels and ppi: iPhone 12, 6.7 inch iPhone, Pixel 6, iPad mini, iPad 11, iPad Pro 12.9.
            Assert.That(MuzzleFlash.PhysicalScale(1170f, 460f), Is.EqualTo(1f));
            Assert.That(MuzzleFlash.PhysicalScale(1080f, 411f), Is.EqualTo(1f));
            Assert.That(MuzzleFlash.PhysicalScale(1284f, 458f), Is.InRange(0.95f, 1f));
            Assert.That(MuzzleFlash.PhysicalScale(1488f, 326f), Is.EqualTo(0.6f).Within(0.02f));
            Assert.That(MuzzleFlash.PhysicalScale(1640f, 264f), Is.EqualTo(0.44f).Within(0.02f));
            Assert.That(MuzzleFlash.PhysicalScale(2048f, 264f), Is.EqualTo(0.355f).Within(0.01f));
            // Unknown size: as on a small tablet, never the full phone flash.
            Assert.That(MuzzleFlash.PhysicalScale(2048f, 0f), Is.EqualTo(MuzzleFlash.UnknownScreenScale));
            Assert.That(MuzzleFlash.UnknownScreenScale, Is.LessThan(1f));
            // On every screen the flash is at most as tall (cm) as on the reference phone, so it never
            // covers a larger visual angle from the same distance.
            for (float cm = 4f; cm <= 40f; cm += 0.5f)
            {
                float px = cm / 2.54f * 300f;
                Assert.That(MuzzleFlash.PhysicalScale(px, 300f) * cm, Is.LessThanOrEqualTo(MuzzleFlash.ReferenceScreenCm + 1e-3f), cm + " cm");
            }
        }

        [Test]
        public void AndroidsPanelDpiComesFromTheDisplayMetricsWhenTheyAreSane()
        {
            // Pixel 6: a 411 ppi panel in the 420 bucket (Screen.dpi on Android is the bucket).
            Assert.That(MuzzleFlash.PanelDpi(411.0f, 411.4f, 420f), Is.EqualTo(411.2f).Within(0.01f));
            // Display zoom moves the bucket, not the panel.
            Assert.That(MuzzleFlash.PanelDpi(425f, 425f, 360f), Is.EqualTo(425f));
            // A device that reports the default 160, axes that disagree or nothing: the bucket.
            Assert.That(MuzzleFlash.PanelDpi(160f, 160f, 420f), Is.EqualTo(420f));
            Assert.That(MuzzleFlash.PanelDpi(400f, 520f, 440f), Is.EqualTo(440f));
            Assert.That(MuzzleFlash.PanelDpi(0f, 0f, 420f), Is.EqualTo(420f));
            Assert.That(MuzzleFlash.PanelDpi(float.NaN, 400f, 420f), Is.EqualTo(420f));
            // No bucket either: unknown (PhysicalScale then uses UnknownScreenScale).
            Assert.That(MuzzleFlash.PanelDpi(0f, 0f, 0f), Is.EqualTo(0f));
            Assert.That(MuzzleFlash.PanelDpi(300f, 300f, 0f), Is.EqualTo(300f));
        }

        [Test]
        public void APhoneSetToFewerPixelsThanItsPanelHasIsMeasuredByWhatItShows()
        {
            // A 6.8 inch panel of 1440 pixels across at 515 per inch that shows 1080 of them: 386 per inch, whichever it reports.
            Assert.That(MuzzleFlash.PanelDpi(515f, 515f, 450f, 1080f, 1440f), Is.EqualTo(386.25f).Within(0.01f));
            Assert.That(MuzzleFlash.PanelDpi(386f, 386f, 450f, 1080f, 1440f), Is.EqualTo(386f));
            // The same phone at its full resolution, and a small phone at its own.
            Assert.That(MuzzleFlash.PanelDpi(515f, 515f, 600f, 1440f, 1440f), Is.EqualTo(515f));
            Assert.That(MuzzleFlash.PanelDpi(476f, 476f, 480f, 1080f, 1080f), Is.EqualTo(476f));
        }

        [Test]
        public void ATabletFlashStaysWellUnderTheGeneralFlashLimit()
        {
            // WCAG 2.3.1: under 25 % of any 10 x 7.5 degree field. The flash is a fixed share of the
            // screen, so its share of the field grows with the square of the screen's height as seen; the
            // worst share measured on an iPhone 12 (6.46 cm, 30 cm away, MorrowM60R aimed, default
            // settings) was 3.7 % (DECISIONS 111). On a 12.9 inch 4:3 iPad (19.7 cm) at 30 cm:
            const float phoneCm = 6.46f, phoneShare = 0.037f;
            float ipadCm = MuzzleFlash.ScreenHeightCm(2048f, 264f);
            float size = MuzzleFlash.PhysicalScale(2048f, 264f) * ipadCm;
            float share = phoneShare * (size / phoneCm) * (size / phoneCm);
            Assert.That(share, Is.LessThanOrEqualTo(0.12f));
            // Without the cap it would have been 9 times the phone's.
            Assert.That(phoneShare * (ipadCm / phoneCm) * (ipadCm / phoneCm), Is.GreaterThan(0.25f));
        }

        private static int MaxOnsetsInAnySecond(System.Collections.Generic.List<double> onsets)
        {
            int best = 0;
            for (int i = 0; i < onsets.Count; i++)
            {
                int n = 0;
                for (int j = i; j < onsets.Count && onsets[j] < onsets[i] + 1.0; j++) n++;
                if (n > best) best = n;
            }
            return best;
        }

        /// <summary>Holds the trigger (or taps at the weapon's rate) for <paramref name="seconds"/> at <paramref name="fps"/>; flash onsets (s).</summary>
        private static System.Collections.Generic.List<double> Fire(float rpm, float fps, bool reduce, double seconds, out int shown, out int shots)
        {
            var gate = new MuzzleFlash.FlashGate();
            var onsets = new System.Collections.Generic.List<double>();
            double interval = 60.0 / rpm, nextShot = 0.0;
            bool was = false;
            shown = shots = 0;
            int frames = (int)(seconds * fps) + (int)fps;
            for (int f = 0; f < frames; f++)
            {
                double t = f / (double)fps;
                // As WeaponController: at most one shot a frame, the cadence carried over.
                if (t < seconds && t >= nextShot)
                {
                    shots++;
                    if (gate.Shot(t, f, reduce)) shown++;
                    nextShot += interval;
                    if (nextShot < t) nextShot = t + interval;
                }
                bool on = gate.Visible(t, f, reduce);
                if (on && !was) onsets.Add(t);
                was = on;
            }
            return onsets;
        }

        [Test]
        public void ReduceFlashingStartsAFlashAtMostThreeTimesASecond(
            [Values(600f, 700f, 850f, 400f, 220f, 80f)] float rpm, [Values(30f, 60f)] float fps)
        {
            var onsets = Fire(rpm, fps, true, 3.0, out int shown, out int shots);
            Assert.That(MaxOnsetsInAnySecond(onsets), Is.LessThanOrEqualTo(3), $"{rpm} rpm at {fps} fps");
            Assert.That(onsets.Count, Is.GreaterThanOrEqualTo(1));
            // Automatic fire holds one steady flame for the whole burst.
            if (rpm >= 600f) Assert.That(onsets.Count, Is.EqualTo(1), $"{rpm} rpm at {fps} fps");
            // A slow weapon (the pump shotgun, 80 rpm) still flashes with every shot.
            if (rpm <= 120f) Assert.That(shown, Is.EqualTo(shots));
        }

        [Test]
        public void ByDefaultEveryShotFlashesForTwoFrames([Values(600f, 850f)] float rpm)
        {
            var onsets = Fire(rpm, 60f, false, 1.0, out int shown, out int shots);
            Assert.That(shown, Is.EqualTo(shots));
            Assert.That(onsets.Count, Is.EqualTo(shots));
            var gate = new MuzzleFlash.FlashGate();
            Assert.That(gate.Visible(0.0, 0, false), Is.False, "before the first shot");
            Assert.That(gate.Shot(1.0, 60, false), Is.True);
            Assert.That(gate.Visible(1.0, 60, false) && gate.Visible(1.016, 61, false), Is.True);
            Assert.That(gate.Visible(1.033, 62, false), Is.False);
        }

        [Test]
        public void ReduceFlashingKeepsTheFlashUnchangedWhileItIsHeld()
        {
            var gate = new MuzzleFlash.FlashGate();
            Assert.That(gate.Visible(0.0, 0, true), Is.False, "before the first shot");
            Assert.That(gate.Shot(0.0, 0, true), Is.True, "the first shot starts a flash");
            Assert.That(gate.Shot(0.1, 6, true), Is.False, "held: the same shape, no new roll");
            Assert.That(gate.Visible(0.25, 15, true), Is.True, "held after the last shot");
            Assert.That(gate.Visible(0.27, 16, true), Is.False, "off once shots stop");
            Assert.That(gate.Shot(0.30, 18, true), Is.False, "too soon after the last start");
            Assert.That(gate.Visible(0.30, 18, true), Is.False);
            Assert.That(gate.Shot(0.40, 24, true), Is.True, "a third of a second on");
        }

        [Test]
        public void AStoppedClockDoesNotHoldTheFlashForGood()
        {
            // The pause sets the time scale to 0, so on the scaled clock a flash held by reduce flashing
            // stayed on until the game resumed. WeaponEffects passes the unscaled clock, and the gate also
            // lets go a number of frames after the last shot whatever the clock says.
            var gate = new MuzzleFlash.FlashGate();
            Assert.That(gate.Shot(5.0, 300, true), Is.True);
            int f = 301;
            for (; f <= 300 + MuzzleFlash.ReduceHoldMaxFrames; f++)
                Assert.That(gate.Visible(5.0, f, true), Is.True, "held for a few frames: " + f);
            Assert.That(gate.Visible(5.0, f, true), Is.False, "let go with the clock stopped");
            Assert.That(gate.Visible(5.0, f + 100, true), Is.False);
            // With a running clock the time ends the hold first, even at 120 frames a second.
            Assert.That(MuzzleFlash.ReduceHoldMaxFrames / 120f, Is.GreaterThan(MuzzleFlash.ReduceHold));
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

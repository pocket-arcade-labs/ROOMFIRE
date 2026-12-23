namespace Roomfire.Core
{
    /// <summary>
    /// Timing, light and tracer path of a shot's muzzle effects (WeaponEffects, DECISIONS 92),
    /// engine-free so it is unit tested.
    /// <list type="bullet">
    /// <item>The flash is on for <see cref="FramesOn"/> rendered frames counted from the shot's frame,
    /// so it is the same whatever order the scripts run in. It was 1 or 2: the controller fires in its
    /// Update and the effects' own Update turned it off a frame later, before or after that.</item>
    /// <item>The muzzle light is 0.5-0.8 by weapon class. At 2.5-3.5 it put 12-16 times the room's
    /// light on the receiver and 55-78 times on the handguard for a frame or two, which clips: the
    /// near half of the gun flashed, the back of the gun lit up with every shot.</item>
    /// <item>Reduce flashing (a player setting) turns the light and the glow off and holds the burst and
    /// flames steady through a burst of fire (<see cref="FlashGate"/>): automatic fire is 10-14.2 shots
    /// a second (600-850 rounds a minute), inside the 3-30 Hz band where flashing is a seizure risk, so
    /// with the setting on a new flash starts at most three times a second (WCAG 2.3.2).</item>
    /// <item>The flash's size is per class (<see cref="Scale"/>) and capped by the screen's physical size
    /// (<see cref="PhysicalScale"/>), and while aiming a wider burst is drawn at the muzzle's depth on the
    /// line of sight, behind the sights, so it shows round them while they stand dark in front of it
    /// (<see cref="SightBurstDegrees"/>, <see cref="AimedBurstShare"/>; DECISIONS 108, 111).</item>
    /// <item>A tracer streak shows the shot leaving the muzzle: on the shot's frame from the muzzle
    /// out, then at <see cref="TracerSpeed"/> to the hit. Room shots land in 2-6 m, under one frame at
    /// that speed, so it stays at least <see cref="TracerMinFrames"/> frames, the second one at the
    /// end of its path.</item>
    /// </list>
    /// </summary>
    public static class MuzzleFlash
    {
        /// <summary>Rendered frames a flash is on: the shot's frame and the next.</summary>
        public const int FramesOn = 2;

        /// <summary>Muzzle light intensity is kept in this range (per class, with a small flicker).</summary>
        public const float LightMin = 0.5f, LightMax = 0.8f;
        /// <summary>Shot-to-shot flicker of the light, ± this fraction.</summary>
        public const float LightFlicker = 0.06f;

        /// <summary>Tracer speed (m/s), streak length (m), and the fewest frames a tracer is on screen.</summary>
        public const float TracerSpeed = 240f, TracerLength = 1.4f;
        public const int TracerMinFrames = 2;
        /// <summary>The share of the streak's length left at the end of a short path on its last frame.</summary>
        public const float TracerEndShare = 0.5f;

        /// <summary>A shot frame for a weapon that has not fired: never visible.</summary>
        public const int NeverFired = int.MinValue;

        /// <summary>
        /// True while a flash fired on frame <paramref name="firedFrame"/> is on screen in <paramref name="frame"/>.
        /// The difference is taken in 64 bits: in 32, <see cref="NeverFired"/> wrapped round and showed the flash.
        /// </summary>
        public static bool Visible(int firedFrame, int frame) => frame >= firedFrame && (long)frame - firedFrame < FramesOn;

        /// <summary>
        /// The class's muzzle light: a pistol's short barrel flashes least, a shotgun's charge most.
        /// Tuned on device within <see cref="LightMin"/>-<see cref="LightMax"/>.
        /// </summary>
        public static float LightIntensity(WeaponClass c)
        {
            switch (c)
            {
                case WeaponClass.Sidearm: return 0.55f;
                case WeaponClass.Smg: return 0.6f;
                case WeaponClass.Shotgun: return 0.75f;
                case WeaponClass.Marksman: return 0.7f;
                case WeaponClass.Lmg: return 0.7f;
                default: return 0.65f;
            }
        }

        /// <summary>
        /// The flash's size by class (WeaponEffects multiplies it by the definition's MuzzleFlashScale, 1
        /// unless a weapon sets its own). At one size for all, the heavy guns' flash was the smallest on
        /// screen, because their muzzles sit furthest from the eye at the hip (1.1-1.2 m against the
        /// pistol's 0.67 m). These make up the depth: at the hip the pistol's is the smallest (about 1.3k
        /// hot px on a 2340 x 1080 phone, in linear light), then the SMG, the rifle, the shotgun and the
        /// long barrels (about 2.4k) (DECISIONS 105, 108).
        /// </summary>
        public static float Scale(WeaponClass c)
        {
            switch (c)
            {
                case WeaponClass.Sidearm: return 0.8f;
                case WeaponClass.Smg: return 1.25f;
                case WeaponClass.Shotgun: return 1.8f;
                case WeaponClass.Marksman: return 1.9f;
                case WeaponClass.Lmg: return 1.9f;
                default: return 1.3f;
            }
        }

        /// <summary>
        /// How wide (degrees, as seen) the aimed burst is. Aiming, the rear sight and the receiver hide the
        /// muzzle and most of its flash from the eye, so only a faint glow showed in the rear sight and
        /// aimed fire read as coming from the back of the gun (41-148 hot pixels on the SMG, rifle and
        /// marksman rifle). The aimed burst is drawn on the eye's line through the front sight's tip at the
        /// muzzle's depth and depth-tested, so the sights stand dark in front of it; at this width its
        /// tongues reach past the rear sight's sides and top on all six weapons, and its dim core
        /// (MuzzleFlashTexture.GetSight) keeps the point of aim readable through the aperture. Drawn 5 cm
        /// from the eye at 2.9-3.4 degrees instead it was painted over the rear sight (DECISIONS 108,
        /// review round 3; DECISIONS 111). The pistol's own flash shows over its slide, so its burst is the
        /// smallest.
        /// </summary>
        public static float SightBurstDegrees(WeaponClass c)
        {
            switch (c)
            {
                case WeaponClass.Sidearm: return 8f;
                case WeaponClass.Smg: return 10f;
                case WeaponClass.Shotgun: return 9f;
                case WeaponClass.Marksman: return 10f;
                case WeaponClass.Lmg: return 10f;
                default: return 10f;
            }
        }

        /// <summary>
        /// The muzzle's own burst and flames, aimed, as a share of their size at the hip (they shrink with
        /// the pose's aim blend). Seen past the rear sight at full size their hot cores lit the notch and
        /// the ghost ring: 26-38 % of the 25 px round the crosshair on the WaspVK9 and Bastion12 (L* up by
        /// more than 30; at this share 0-10 %). The aimed burst behind the sights carries the shot instead.
        /// </summary>
        public const float AimedBurstShare = 0.5f;

        /// <summary>
        /// The physical screen height (cm) the flash is sized for: about a 6.1-6.7 inch phone on its side
        /// (6.5-7.1 cm). The view-model camera's field of view is fixed (30 degrees top to bottom), so the
        /// flash is the same share of the screen on every device and its visual angle grows with the
        /// screen: on a 12.9 inch tablet the aimed flash covered 31.3 % of a 10 x 7.5 degree field at
        /// 30 cm, over the 25 % general flash limit (WCAG 2.3.1; DECISIONS 108).
        /// </summary>
        public const float ReferenceScreenCm = 7.0f;

        /// <summary>The flash scale on a screen whose physical size is unknown (no dpi): as on an 8 inch tablet.</summary>
        public const float UnknownScreenScale = 0.6f;

        /// <summary>Physical height (cm) of a screen <paramref name="heightPx"/> pixels high at <paramref name="dpi"/>; 0 if unknown.</summary>
        public static float ScreenHeightCm(float heightPx, float dpi) => dpi > 0f && heightPx > 0f ? heightPx / dpi * 2.54f : 0f;

        /// <summary>
        /// The flash's size on a screen <paramref name="heightPx"/> pixels high at <paramref name="dpi"/>:
        /// 1 on a phone, smaller on a larger screen so the flash never looks bigger than it does on a
        /// <see cref="ReferenceScreenCm"/> screen held as far away; <see cref="UnknownScreenScale"/> when
        /// the size cannot be told (dpi 0).
        /// </summary>
        public static float PhysicalScale(float heightPx, float dpi)
        {
            float cm = ScreenHeightCm(heightPx, dpi);
            if (cm <= 0f) return UnknownScreenScale;
            return cm <= ReferenceScreenCm ? 1f : ReferenceScreenCm / cm;
        }

        /// <summary>The short side of the smallest screens the game runs on is 57 mm.</summary>
        public const float NarrowestPhoneInches = 2.2f;

        /// <summary>
        /// The panel's dots per inch from Android's DisplayMetrics: the mean of <paramref name="xdpi"/> and
        /// <paramref name="ydpi"/> when they agree with each other (within 10 %) and with the density bucket
        /// (0.6-1.6 times <paramref name="densityDpi"/>, as display zoom moves the bucket), else the bucket;
        /// 0 if neither is known. Android's Screen.dpi is the bucket, not the panel (420 on a Pixel 6
        /// whose panel is 411), and some devices report a default 160 for xdpi and ydpi.
        /// A phone set to fewer pixels than its panel has (<paramref name="shownPx"/> of <paramref name="modePx"/> on
        /// the short side) may still report the panel's dpi. Then its screen would come out narrower than
        /// <see cref="NarrowestPhoneInches"/>, and the dpi is brought down to the pixels that are shown.
        /// </summary>
        public static float PanelDpi(float xdpi, float ydpi, float densityDpi, float shownPx = 0f, float modePx = 0f)
        {
            float bucket = densityDpi > 0f ? densityDpi : 0f;
            if (!(xdpi > 0f) || !(ydpi > 0f)) return bucket;
            float mean = 0.5f * (xdpi + ydpi);
            if (System.Math.Abs(xdpi - ydpi) > 0.1f * mean) return bucket;
            if (shownPx > 0f && shownPx < 0.95f * modePx && shownPx / mean < NarrowestPhoneInches) mean *= shownPx / modePx;
            if (bucket > 0f && (mean < 0.6f * bucket || mean > 1.6f * bucket)) return bucket;
            return mean;
        }

        /// <summary>One shot's light: the class's, ± <see cref="LightFlicker"/> by <paramref name="random01"/> (0..1), kept in range.</summary>
        public static float LightIntensity(WeaponClass c, double random01)
        {
            float k = 1f + LightFlicker * (2f * (float)random01 - 1f);
            float v = LightIntensity(c) * k;
            return v < LightMin ? LightMin : v > LightMax ? LightMax : v;
        }

        /// <summary>The muzzle light shows unless the player asked for reduced flashing.</summary>
        public static bool LightOn(bool reduceFlashing) => !reduceFlashing;

        /// <summary>The glow round the flash (the wide, faint card) shows unless the player asked for reduced flashing.</summary>
        public static bool GlowOn(bool reduceFlashing) => !reduceFlashing;

        /// <summary>Reduce flashing: the fewest seconds between two flashes starting (at most three a second, WCAG 2.3.2).</summary>
        public const float ReduceMinOnsetGap = 0.34f;
        /// <summary>
        /// Reduce flashing: seconds the burst and flames stay on after a shot. Longer than the slowest
        /// automatic weapon's and the pistol's fastest shot gap (0.1 and 0.15 s), so a burst of fire holds
        /// one steady flame instead of switching it on and off with every shot.
        /// </summary>
        public const float ReduceHold = 0.16f;
        /// <summary>
        /// Reduce flashing: the most rendered frames a flash is held after a shot, whatever the clock says.
        /// The caller passes an unscaled clock (the pause sets the time scale to 0), and this guards any
        /// clock that stops: a held flash never stays on for good. More than <see cref="ReduceHold"/> at
        /// 120 frames a second (19 frames), so with a running clock the time always ends the hold first.
        /// </summary>
        public const int ReduceHoldMaxFrames = 24;

        /// <summary>
        /// When a weapon's flash is on. By default every shot shows its flash for <see cref="FramesOn"/>
        /// frames (<see cref="Visible(int, int)"/>). With reduce flashing a shot starts a flash only
        /// <see cref="ReduceMinOnsetGap"/> or more after the last one started; while shots keep coming
        /// within <see cref="ReduceHold"/> the flash stays on, unchanged (the caller keeps its roll), and
        /// a shot in between shows nothing new; the hold also ends <see cref="ReduceHoldMaxFrames"/> frames
        /// after the last shot if the clock has stopped. No allocations; one per weapon.
        /// </summary>
        public struct FlashGate
        {
            private int _shotFrame;
            private double _shotAt, _onsetAt;
            private bool _held, _started;

            /// <summary>
            /// Records a shot fired at <paramref name="time"/> (s, on a clock that keeps running while the
            /// game is paused: Time.unscaledTimeAsDouble) on <paramref name="frame"/>. True when it
            /// starts a new flash (the caller rolls a new shape and light); false when reduce flashing holds
            /// the flash that is on or skips this one.
            /// </summary>
            public bool Shot(double time, int frame, bool reduceFlashing)
            {
                if (!_started) { _started = true; _shotFrame = NeverFired; _onsetAt = double.NegativeInfinity; }
                _shotFrame = frame;
                _shotAt = time;
                if (!reduceFlashing)
                {
                    _held = false;
                    _onsetAt = time;
                    return true;
                }
                if (_held) return false;
                if (time - _onsetAt < ReduceMinOnsetGap) return false;
                _held = true;
                _onsetAt = time;
                return true;
            }

            /// <summary>Whether the flash shows in <paramref name="frame"/> at <paramref name="time"/> (s). Call once a frame.</summary>
            public bool Visible(double time, int frame, bool reduceFlashing)
            {
                if (!_started) return false;
                if (!reduceFlashing)
                {
                    _held = false;
                    return MuzzleFlash.Visible(_shotFrame, frame);
                }
                if (_held && (time - _shotAt > ReduceHold || (long)frame - _shotFrame > ReduceHoldMaxFrames)) _held = false;
                return _held;
            }
        }

        /// <summary>
        /// Where a tracer is along a path <paramref name="total"/> metres long (muzzle to hit),
        /// <paramref name="age"/> seconds and <paramref name="ageFrames"/> frames after the shot: from
        /// <paramref name="tail"/> to <paramref name="head"/> metres along it. False once it is gone.
        /// </summary>
        public static bool TracerSpan(float total, float age, int ageFrames, out float tail, out float head)
        {
            tail = head = 0f;
            if (total <= 0f || ageFrames < 0) return false;
            if (ageFrames == 0)
            {
                head = total < TracerLength ? total : TracerLength;
                return true;
            }
            tail = TracerSpeed * (age > 0f ? age : 0f);
            head = tail + TracerLength;
            if (tail >= total)
            {
                if (ageFrames >= TracerMinFrames) return false;
                tail = total - TracerLength * TracerEndShare;
                if (tail < 0f) tail = 0f;
                head = total;
                return true;
            }
            if (head > total) head = total;
            return true;
        }
    }
}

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
    /// <item>Reduce flashing (a player setting) turns the light and the glow off, leaving the small
    /// burst and flames at the muzzle: automatic fire is 10-13 flashes a second, inside the 3-30 Hz band
    /// where large flashing areas are a seizure risk.</item>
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

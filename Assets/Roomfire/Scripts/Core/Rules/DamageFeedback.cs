using System;

namespace Roomfire.Core
{
    /// <summary>
    /// Damage direction feedback, engine-free so it is unit tested: an arc
    /// <see cref="ArcRadius"/> units from the screen centre pointing at whoever did the damage,
    /// held briefly and faded out by <see cref="ArcSeconds"/>, thicker for bigger hits; a short
    /// flash on the screen edge; and a damage haptic. Multiplayer points at the attacker's synced
    /// position, Defend the Room at the enemy.
    /// </summary>
    public static class DamageFeedback
    {
        /// <summary>Arc centre-line distance from the screen centre, in panel units.</summary>
        public const float ArcRadius = 180f;
        /// <summary>Angle each arc spans, in degrees.</summary>
        public const float ArcSweep = 44f;
        /// <summary>An arc is gone this long (seconds) after the hit.</summary>
        public const float ArcSeconds = 1f;
        /// <summary>An arc stays at full strength this long before fading.</summary>
        public const float ArcHoldSeconds = 0.2f;
        /// <summary>Arc stroke width in panel units for small and big hits.</summary>
        public const float ArcThinnest = 6f, ArcThickest = 20f;
        /// <summary>Damage at or under which the arc is thinnest, and at or over which it is thickest.</summary>
        public const float ArcLightDamage = 10f, ArcHeavyDamage = 60f;
        /// <summary>Two hits from sources this close (metres) share one arc, which restarts.</summary>
        public const float MergeDistance = 0.5f;
        /// <summary>The edge flash is gone this long (seconds) after the hit.</summary>
        public const float FlashSeconds = 0.3f;
        /// <summary>Edge flash peak opacity for the smallest and the biggest hits.</summary>
        public const float FlashMin = 0.25f, FlashMax = 0.6f;
        /// <summary>Damage haptic sharpness (0..1): a dull thud, unlike the sharp hit-confirm tick.</summary>
        public const float HapticSharpness = 0.2f;

        /// <summary>
        /// Screen angle of a source at camera-space (<paramref name="x"/>, <paramref name="z"/>) with
        /// height ignored: degrees clockwise from screen-up, so 0 is ahead, 90 right, 180 behind,
        /// -90 left. A source straight above or below reads as ahead.
        /// </summary>
        public static float ScreenAngle(float x, float z)
        {
            if (x * x + z * z < 1e-8f) return 0f;
            return (float)(Math.Atan2(x, z) * (180.0 / Math.PI));
        }

        /// <summary>Arc stroke width in panel units for <paramref name="damage"/>.</summary>
        public static float ArcThickness(float damage)
        {
            float t = (damage - ArcLightDamage) / (ArcHeavyDamage - ArcLightDamage);
            t = Math.Max(0f, Math.Min(1f, t));
            return ArcThinnest + (ArcThickest - ArcThinnest) * t;
        }

        /// <summary>Arc opacity <paramref name="age"/> seconds after the hit: held, then a linear fade.</summary>
        public static float ArcAlpha(float age)
        {
            if (age < 0f || age >= ArcSeconds) return 0f;
            if (age <= ArcHoldSeconds) return 1f;
            return 1f - (age - ArcHoldSeconds) / (ArcSeconds - ArcHoldSeconds);
        }

        /// <summary>
        /// Whether a hit <paramref name="sinceLast"/> seconds after the edge flash last started may start it
        /// again. With reduce flashing at most 3 starts a second (WCAG 2.3.2), as the muzzle flash
        /// (MuzzleFlash.ReduceMinOnsetGap, DECISIONS 108): a stream of hits keeps one flash fading. The
        /// crosshair's hit cross uses the same rule (HudController).
        /// </summary>
        public static bool CanRestartFlash(float sinceLast, bool reduceFlashing) =>
            !reduceFlashing || !(sinceLast < MuzzleFlash.ReduceMinOnsetGap);

        /// <summary>Edge-flash opacity <paramref name="age"/> seconds after a hit of <paramref name="damage"/>.</summary>
        public static float FlashAlpha(float age, float damage)
        {
            if (age < 0f || age >= FlashSeconds) return 0f;
            float t = Math.Max(0f, Math.Min(1f, damage / ArcHeavyDamage));
            float peak = FlashMin + (FlashMax - FlashMin) * t;
            return peak * (1f - age / FlashSeconds);
        }

        /// <summary>Damage haptic intensity (0..1) for <paramref name="damage"/>.</summary>
        public static float HapticIntensity(float damage) => Math.Max(0f, Math.Min(1f, 0.4f + damage / 40f));
    }
}

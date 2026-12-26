namespace Roomfire.Core
{
    /// <summary>What the host told the shooter about a shot that reached another player; for a drone, <see cref="EnemyDamage.Mark"/> says it.</summary>
    public enum HitConfirmKind : byte
    {
        /// <summary>Damage was applied and the target lives.</summary>
        Hit = 0,
        /// <summary>The target was under spawn protection: no damage. Or it was a Breacher's front armour: half of it.</summary>
        Blocked = 1,
        /// <summary>The shot (or the shooter's turret) eliminated the target.</summary>
        Elimination = 2,
    }

    /// <summary>
    /// Timing and policy of the hit-confirm trio (marker, sound, haptic), engine-free so it is unit
    /// tested. A real person shows no hit reaction, so these three are the whole confirmation. Every
    /// confirm restarts the marker: a pop from <see cref="PopScale"/> to 1 in <see cref="PopSeconds"/>,
    /// gone by <see cref="HitSeconds"/>, so automatic fire (71 ms between shots at 850 RPM) reads as
    /// separate hits. An elimination keeps growing to <see cref="EliminationScale"/> and stays for
    /// <see cref="EliminationSeconds"/>.
    /// </summary>
    public static class HitConfirm
    {
        /// <summary>The pop from <see cref="PopScale"/> down to rest size lasts this long.</summary>
        public const float PopSeconds = 0.06f;
        /// <summary>Marker scale at the moment of the confirm (1 = rest size).</summary>
        public const float PopScale = 1.3f;
        /// <summary>Hit and blocked markers are gone this long after the confirm.</summary>
        public const float HitSeconds = 0.18f;
        /// <summary>An elimination marker is gone this long after the confirm.</summary>
        public const float EliminationSeconds = 0.3f;
        /// <summary>Scale an elimination marker grows to after the pop, by the end of its life.</summary>
        public const float EliminationScale = 1.5f;
        /// <summary>The marker fades out over the last part of its life.</summary>
        public const float FadeSeconds = 0.06f;

        /// <summary>Per-device cue pitch spread (±), so phones in one room do not sound like one.</summary>
        public const float PitchSpread = 0.03f;

        /// <summary>Haptic on an elimination: intensity, sharpness (0..1).</summary>
        public const float EliminationHapticIntensity = 0.9f, EliminationHapticSharpness = 0.45f;
        /// <summary>Haptic on a hit with a non-automatic weapon: intensity, sharpness (0..1).</summary>
        public const float HitHapticIntensity = 0.45f, HitHapticSharpness = 0.9f;

        /// <summary>How long a marker of <paramref name="kind"/> is on screen.</summary>
        public static float Duration(HitConfirmKind kind) => kind == HitConfirmKind.Elimination ? EliminationSeconds : HitSeconds;

        /// <summary>True while a marker shown <paramref name="elapsed"/> seconds ago is still on screen.</summary>
        public static bool Visible(HitConfirmKind kind, float elapsed) => elapsed >= 0f && elapsed < Duration(kind);

        /// <summary>Marker scale <paramref name="elapsed"/> seconds after the confirm (1 = rest size).</summary>
        public static float Scale(HitConfirmKind kind, float elapsed)
        {
            if (elapsed < 0f) elapsed = 0f;
            if (elapsed < PopSeconds) return PopScale + (1f - PopScale) * (elapsed / PopSeconds);
            if (kind != HitConfirmKind.Elimination) return 1f;
            float t = Clamp01((elapsed - PopSeconds) / (EliminationSeconds - PopSeconds));
            float eased = 1f - (1f - t) * (1f - t);
            return 1f + (EliminationScale - 1f) * eased;
        }

        /// <summary>Marker opacity <paramref name="elapsed"/> seconds after the confirm: full, then a short fade.</summary>
        public static float Alpha(HitConfirmKind kind, float elapsed)
        {
            float d = Duration(kind);
            if (elapsed < 0f || elapsed >= d) return 0f;
            return Clamp01((d - elapsed) / FadeSeconds);
        }

        /// <summary>
        /// Whether a new confirm replaces the marker on screen. Every confirm restarts it, except that
        /// a hit or a block does not cut a showing elimination short.
        /// </summary>
        public static bool Replaces(HitConfirmKind current, float currentElapsed, HitConfirmKind incoming)
        {
            if (!Visible(current, currentElapsed)) return true;
            return incoming == HitConfirmKind.Elimination || current != HitConfirmKind.Elimination;
        }

        /// <summary>
        /// Whether a confirm pulses the phone. Eliminations always do. Hits do only with semi-automatic
        /// and pump weapons. Every shot already pulses, whatever the weapon; with the slower weapons the
        /// hit pulse lands a round trip later as a second, distinct beat, but at automatic rates it would
        /// fall between the shot pulses and blur them into one buzz. A block never does.
        /// </summary>
        public static bool WantsHaptic(HitConfirmKind kind, FireMode weaponMode) =>
            kind == HitConfirmKind.Elimination || (kind == HitConfirmKind.Hit && weaponMode != FireMode.Auto);

        /// <summary>
        /// Cue pitch for this phone, fixed per player id within ±<see cref="PitchSpread"/>. The eight
        /// player ids get eight distinct pitches, ordered so the lowest ids (the phones in a small room)
        /// sit furthest apart.
        /// </summary>
        public static float CuePitch(int playerId)
        {
            int rung = PitchRungs[((playerId % PitchRungs.Length) + PitchRungs.Length) % PitchRungs.Length];
            return 1f + (rung - 3.5f) * (PitchSpread / 3.5f);
        }

        // Rung (0 = lowest pitch .. 7 = highest) for each player id; neighbouring ids are far apart.
        private static readonly int[] PitchRungs = { 0, 7, 3, 4, 1, 6, 2, 5 };

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}

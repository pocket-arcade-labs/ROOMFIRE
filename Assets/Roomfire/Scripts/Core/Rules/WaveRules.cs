using System;

namespace Roomfire.Core
{
    public enum EnemyKind : byte
    {
        Skitter = 0,
        Warden = 1,
        Breacher = 2,
    }

    /// <summary>Base numbers for the three PvE enemies (spec §4).</summary>
    public struct EnemyStats
    {
        public EnemyKind Kind;
        public float MaxHealth;
        public float ContactDamage;
        public float MoveSpeed;
        /// <summary>Damage reduction when hit from the front (0..1).</summary>
        public float FrontArmor;
        public int ScoreValue;

        public static EnemyStats For(EnemyKind kind)
        {
            switch (kind)
            {
                case EnemyKind.Skitter: return new EnemyStats { Kind = kind, MaxHealth = 40f, ContactDamage = 10f, MoveSpeed = 1.6f, ScoreValue = 50 };
                case EnemyKind.Warden: return new EnemyStats { Kind = kind, MaxHealth = 120f, ContactDamage = 15f, MoveSpeed = 0.9f, ScoreValue = 100 };
                case EnemyKind.Breacher: return new EnemyStats { Kind = kind, MaxHealth = 400f, ContactDamage = 35f, MoveSpeed = 0.45f, FrontArmor = 0.5f, ScoreValue = 250 };
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }
    }

    /// <summary>"Defend the Room" wave composition (spec §4). Deterministic for a given seed.</summary>
    public static class WaveRules
    {
        public const int WardenFromWave = 2;
        public const int BreacherFromWave = 4;
        public const float BreakSeconds = 8f;
        public const float PortalTelegraphSeconds = 0.75f;

        public static int EnemyCount(int wave) => wave < 1 ? 0 : 4 + 2 * wave;

        /// <summary>
        /// Number of each kind in <paramref name="wave"/>. Breachers: 1 per 4 waves from wave 4.
        /// Wardens: a third of the rest from wave 2. The rest are Skitters.
        /// </summary>
        public static void Composition(int wave, out int skitters, out int wardens, out int breachers)
        {
            int total = EnemyCount(wave);
            breachers = wave >= BreacherFromWave ? 1 + (wave - BreacherFromWave) / 4 : 0;
            int rest = total - breachers;
            wardens = wave >= WardenFromWave ? rest / 3 : 0;
            skitters = rest - wardens;
        }

        /// <summary>
        /// The drone to tell the player about in the break before <paramref name="wave"/>: one that comes for the first
        /// time and has to be fought in its own way. Whoever got past that wave before knows it; <paramref name="best"/>
        /// is the best wave they reached.
        /// </summary>
        public static bool Introduces(int wave, int best, out EnemyKind kind)
        {
            kind = wave == BreacherFromWave ? EnemyKind.Breacher : EnemyKind.Warden;
            return (wave == WardenFromWave || wave == BreacherFromWave) && best <= wave;
        }

        /// <summary>
        /// Seconds between portal spawns in a wave; tighter as waves go up, floor 0.6 s. The first two leave time to
        /// find a drone, aim and shoot before the next one comes, and no wave comes more than a quarter faster than the last.
        /// </summary>
        public static float SpawnInterval(int wave)
        {
            switch (wave)
            {
                case 2: return 3f;
                case 3: return 2.3f;
                case 4: return 1.8f;
                default: return wave <= 1 ? 4f : Math.Max(0.6f, 2.2f - 0.15f * wave);
            }
        }

        /// <summary>What a drone's hit costs, as part of its usual damage: less in the first two waves, which teach the game.</summary>
        public static float DamageScale(int wave) => wave <= 1 ? 0.5f : wave == 2 ? 0.75f : 1f;

        /// <summary>Health multiplier so later waves stay a threat: +6% per wave after 5.</summary>
        public static float HealthScale(int wave) => wave <= 5 ? 1f : 1f + 0.06f * (wave - 5);
    }

    /// <summary>Player health in PvE: regen 20 HP/s after 4 s without damage.</summary>
    public struct PveHealth
    {
        public const float Max = 100f;
        public const float RegenDelay = 4f;
        public const float RegenPerSecond = 20f;

        public float Current;
        public float SinceDamage;

        public static PveHealth Full => new PveHealth { Current = Max, SinceDamage = RegenDelay };
        public bool IsDead => Current <= 0f;

        public void Damage(float amount)
        {
            if (amount <= 0f || IsDead) return;
            Current = Math.Max(0f, Current - amount);
            SinceDamage = 0f;
        }

        public void Tick(float dt)
        {
            if (IsDead) return;
            SinceDamage += dt;
            if (SinceDamage >= RegenDelay && Current < Max) Current = Math.Min(Max, Current + RegenPerSecond * dt);
        }
    }
}

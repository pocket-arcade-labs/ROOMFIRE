using System;

namespace Roomfire.Core
{
    /// <summary>Directional damage on PvE enemies: Breacher front armour and rear weak point (spec §4).</summary>
    public static class EnemyDamage
    {
        /// <summary>Rear weak-point multiplier for armoured enemies.</summary>
        public const float WeakPointMultiplier = 1.5f;
        /// <summary>cos(60°): a hit counts as front/back inside a 120° cone.</summary>
        public const float ConeCos = 0.5f;

        /// <summary>
        /// What a weapon's damage counts for on a drone. The weapons are made for players, who all have 100 HP. Drones have
        /// 40, 120 and 400: few strong shots are wasted on the small ones and too few for the big one, so that only the rifle
        /// and the machine gun lasted into the later waves.
        /// </summary>
        public static float Against(int weapon)
        {
            switch (weapon)
            {
                case WeaponCatalog.WaspSidearm: return 1.45f;
                case WeaponCatalog.HaldenSmg: return 1.15f;
                case WeaponCatalog.BastionShotgun: return 2f;
                case WeaponCatalog.TallowMarksman: return 1.75f;
                default: return 1f;
            }
        }

        /// <summary>
        /// <paramref name="facing"/> is dot(enemy forward, -shot direction): 1 = shot straight into the
        /// face, -1 = straight into the back. Unarmoured enemies take damage unchanged.
        /// </summary>
        public static float Apply(in EnemyStats s, float damage, float facing)
        {
            if (damage <= 0f) return 0f;
            if (s.FrontArmor <= 0f) return damage;
            if (facing >= ConeCos) return damage * (1f - s.FrontArmor);
            if (facing <= -ConeCos) return damage * WeakPointMultiplier;
            return damage;
        }

        /// <summary>The mark at the crosshair for a shot that met a drone: hollow where the front armour took its share, as a match marks a shot that did nothing.</summary>
        public static HitConfirmKind Mark(in EnemyStats s, float facing, bool destroyed) =>
            destroyed ? HitConfirmKind.Elimination : s.FrontArmor > 0f && facing >= ConeCos ? HitConfirmKind.Blocked : HitConfirmKind.Hit;
    }

    public enum PvePhase : byte { Idle, Break, Wave, GameOver }

    /// <summary>
    /// "Defend the Room" run: waves, breaks, spawn pacing, score and player health. Engine-free and
    /// deterministic for a seed; the Unity side only opens portals when Tick asks for a spawn.
    /// </summary>
    public sealed class PveRun
    {
        public const float FirstBreakSeconds = 3f;
        /// <summary>Most enemies alive at once, for frame rate on mid-range phones.</summary>
        public const int MaxAlive = 10;

        private readonly EnemyKind[] _order = new EnemyKind[256];
        private readonly int _seed;
        private int _orderCount, _orderIndex;
        private float _spawnTimer;

        public PvePhase Phase { get; private set; }
        public int Wave { get; private set; }
        public int Kills { get; private set; }
        public int Score { get; private set; }
        public int Alive { get; private set; }
        public float PhaseTime { get; private set; }
        public float BreakLength { get; private set; }
        public float RunTime { get; private set; }
        public PveHealth Health;

        public int RemainingInWave => Alive + (_orderCount - _orderIndex);
        public float BreakRemaining => Phase == PvePhase.Break ? Math.Max(0f, BreakLength - PhaseTime) : 0f;

        public event Action<int> WaveStarted;
        public event Action<int> WaveCleared;
        public event Action GameOver;

        public PveRun(int seed) { _seed = seed; Phase = PvePhase.Idle; Health = PveHealth.Full; }

        /// <summary>Back to Idle (before a new scan); Start begins the next run.</summary>
        public void Reset()
        {
            Phase = PvePhase.Idle;
            PhaseTime = 0f;
            Alive = 0;
            _orderCount = _orderIndex = 0;
        }

        public void Start()
        {
            Wave = 0; Kills = 0; Score = 0; Alive = 0; RunTime = 0f;
            _orderCount = _orderIndex = 0;
            Health = PveHealth.Full;
            EnterBreak(FirstBreakSeconds);
        }

        /// <summary>Advances time. Returns true (at most once per call) when an enemy should spawn.</summary>
        public bool Tick(float dt, out EnemyKind spawn)
        {
            spawn = EnemyKind.Skitter;
            if (Phase == PvePhase.Idle || Phase == PvePhase.GameOver) return false;
            PhaseTime += dt;
            RunTime += dt;
            Health.Tick(dt);

            if (Phase == PvePhase.Break)
            {
                if (PhaseTime >= BreakLength) BeginWave(Wave + 1);
                return false;
            }

            if (_orderIndex >= _orderCount) return false;
            _spawnTimer -= dt;
            if (_spawnTimer > 0f || Alive >= MaxAlive) return false;
            spawn = _order[_orderIndex++];
            Alive++;
            _spawnTimer = WaveRules.SpawnInterval(Wave);
            return true;
        }

        public void EnemyKilled(EnemyKind kind)
        {
            if (Phase != PvePhase.Wave || Alive <= 0) return;
            Alive--;
            Kills++;
            Score += EnemyStats.For(kind).ScoreValue;
            if (Alive == 0 && _orderIndex >= _orderCount)
            {
                WaveCleared?.Invoke(Wave);
                EnterBreak(WaveRules.BreakSeconds);
            }
        }

        /// <summary>For enemies removed without a kill (e.g. fell out of the room): no score.</summary>
        public void EnemyDespawned()
        {
            if (Alive > 0) Alive--;
            if (Phase == PvePhase.Wave && Alive == 0 && _orderIndex >= _orderCount) EnterBreak(WaveRules.BreakSeconds);
        }

        public void DamagePlayer(float amount)
        {
            if (Phase == PvePhase.GameOver || Phase == PvePhase.Idle) return;
            Health.Damage(amount);
            if (Health.IsDead)
            {
                Phase = PvePhase.GameOver;
                PhaseTime = 0f;
                GameOver?.Invoke();
            }
        }

        /// <summary>The wave the player reached: the record is the best of these.</summary>
        public int WaveReached => Wave;

        private void EnterBreak(float seconds)
        {
            Phase = PvePhase.Break;
            PhaseTime = 0f;
            BreakLength = seconds;
        }

        private void BeginWave(int wave)
        {
            Wave = wave;
            Phase = PvePhase.Wave;
            PhaseTime = 0f;
            _orderCount = SpawnOrder(wave, _seed, _order);
            _orderIndex = 0;
            _spawnTimer = WaveRules.PortalTelegraphSeconds;
            WaveStarted?.Invoke(wave);
        }

        /// <summary>The wave's enemies in spawn order: shuffled, deterministic per (wave, seed).</summary>
        public static int SpawnOrder(int wave, int seed, EnemyKind[] buffer)
        {
            WaveRules.Composition(wave, out int s, out int w, out int b);
            int n = Math.Min(buffer.Length, s + w + b);
            int i = 0;
            for (int k = 0; k < s && i < n; k++) buffer[i++] = EnemyKind.Skitter;
            for (int k = 0; k < w && i < n; k++) buffer[i++] = EnemyKind.Warden;
            for (int k = 0; k < b && i < n; k++) buffer[i++] = EnemyKind.Breacher;
            // Fisher-Yates with a small xorshift: no allocation, same order on every device.
            uint x = (uint)(seed * 73856093) ^ (uint)(wave * 19349663) | 1u;
            for (int j = n - 1; j > 0; j--)
            {
                x ^= x << 13; x ^= x >> 17; x ^= x << 5;
                int r = (int)(x % (uint)(j + 1));
                var t = buffer[j]; buffer[j] = buffer[r]; buffer[r] = t;
            }
            // Never open a wave with its heaviest enemy: give the player a beat to find the portal.
            if (n > 1 && buffer[0] == EnemyKind.Breacher)
            {
                var t = buffer[0]; buffer[0] = buffer[n - 1]; buffer[n - 1] = t;
            }
            return n;
        }
    }
}

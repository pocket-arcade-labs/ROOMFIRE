namespace Roomfire.Core
{
    /// <summary>
    /// Host-authoritative state of one player in a match. Owned and mutated by <see cref="Match"/>;
    /// the network layer replicates the fields it needs.
    /// </summary>
    public sealed class PlayerState
    {
        public const int DamageLogCapacity = 16;

        public readonly int Id;
        public readonly int JoinOrder;
        public Team Team;

        public float Health;
        public LifeState Life;
        public double DeathTime = double.NegativeInfinity;
        public double LastDamageTime = double.NegativeInfinity;
        public double ProtectedUntil = double.NegativeInfinity;
        public double RespawnHoldStart = -1;
        public int LastKillerId = -1;

        public int Kills;
        public int Deaths;
        public int Assists;
        public int Captures;
        public int Score;
        public int Streak;
        public int BestStreak;
        public int ShotsFired;
        public int ShotsHit;

        /// <summary>Hits / shots fired, 0..1 (0 with no shots).</summary>
        public float Accuracy => ShotsFired > 0 ? (float)ShotsHit / ShotsFired : 0f;

        // Weapon and ammo, tracked by the host to validate fire.
        public int WeaponId;
        public int AmmoInMag;
        public int AmmoReserve;
        /// <summary>When the host's fire-rate schedule next expects a shot (see <see cref="MatchRules.FireRateTolerance"/>).</summary>
        public double NextShotDue = double.NegativeInfinity;
        public double ReloadDoneTime = double.NegativeInfinity;
        public int GunGameRung;

        // Killstreak rewards earned and not yet used (bit per Killstreak value).
        public int EarnedStreakMask;
        public double OverchargeUntil = double.NegativeInfinity;

        // Recent damage taken, for assists. Fixed-size ring, no allocations after construction.
        private readonly int[] _logAttacker = new int[DamageLogCapacity];
        private readonly double[] _logTime = new double[DamageLogCapacity];
        private readonly float[] _logAmount = new float[DamageLogCapacity];
        private int _logHead;
        private int _logCount;

        public PlayerState(int id, Team team, int joinOrder)
        {
            Id = id;
            Team = team;
            JoinOrder = joinOrder;
        }

        public bool IsAlive => Life == LifeState.Alive;
        public bool IsProtected(double now) => now < ProtectedUntil;
        public bool IsReloading(double now) => now < ReloadDoneTime;
        public bool HasOvercharge(double now) => now < OverchargeUntil;
        public bool HasEarned(Killstreak k) => (EarnedStreakMask & (1 << (int)k)) != 0;

        internal void LogDamage(int attackerId, double time, float amount)
        {
            _logAttacker[_logHead] = attackerId;
            _logTime[_logHead] = time;
            _logAmount[_logHead] = amount;
            _logHead = (_logHead + 1) % DamageLogCapacity;
            if (_logCount < DamageLogCapacity) _logCount++;
        }

        internal void ClearDamageLog()
        {
            _logHead = 0;
            _logCount = 0;
        }

        /// <summary>Total damage <paramref name="attackerId"/> dealt to this player since <paramref name="since"/>.</summary>
        public float DamageFrom(int attackerId, double since)
        {
            float sum = 0f;
            for (int i = 0; i < _logCount; i++)
            {
                if (_logAttacker[i] == attackerId && _logTime[i] >= since) sum += _logAmount[i];
            }
            return sum;
        }

        internal int LogCount => _logCount;
        internal int LogAttackerAt(int i) => _logAttacker[i];
        internal double LogTimeAt(int i) => _logTime[i];

        internal void ResetStats()
        {
            Kills = Deaths = Assists = Captures = Score = Streak = BestStreak = 0;
            ShotsFired = ShotsHit = 0;
            GunGameRung = 0;
            EarnedStreakMask = 0;
            OverchargeUntil = double.NegativeInfinity;
            LastKillerId = -1;
            ClearDamageLog();
        }
    }
}

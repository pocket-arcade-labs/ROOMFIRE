using System;
using System.Collections.Generic;

namespace Roomfire.Core
{
    /// <summary>
    /// One fire event reported by a shooter. <see cref="TargetId"/> is -1 for a miss.
    /// <see cref="Distance"/> must be measured by the host from its own pose history,
    /// not taken from the client.
    /// </summary>
    public struct ShotClaim
    {
        public int ShooterId;
        public int TargetId;
        public int WeaponId;
        public float Distance;
        public int PelletsHit;
        /// <summary>The shooter's device can run on-device body detection.</summary>
        public bool BodyCheckAvailable;
        /// <summary>Body detection found a human body under the crosshair.</summary>
        public bool BodyConfirmed;
    }

    public struct DamageReport
    {
        public int VictimId;
        public float Damage;
        public float HealthAfter;
        public bool Killed;
    }

    public struct KillEvent
    {
        public int KillerId;
        public int VictimId;
        public int WeaponId;
        public float Distance;
        public double Time;
        /// <summary>Number of assists; ids are in <see cref="Match.LastAssists"/> during the callback.</summary>
        public int AssistCount;
    }

    public struct DogTag
    {
        public int Id;
        public int VictimId;
        public Team VictimTeam;
        public Team KillerTeam;
    }

    public struct MatchResult
    {
        public bool Draw;
        public Team WinningTeam;
        public int WinningPlayerId;
        public int MvpId;
    }

    /// <summary>
    /// Host-authoritative match rules engine. Pure C#, no UnityEngine: the same code runs in the
    /// host build and in the .NET unit tests. All times are seconds on the host clock.
    /// Not thread-safe; call from the main thread.
    /// </summary>
    public sealed class Match
    {
        public readonly MatchRules Rules;

        private readonly List<PlayerState> _players = new List<PlayerState>(8);
        private readonly List<int> _assists = new List<int>(8);
        private readonly List<DogTag> _tags = new List<DogTag>(16);
        private readonly int[] _teamScore = new int[3];
        private readonly double[] _teamScoreFraction = new double[3];
        private Team[] _zoneOwner;
        private int _nextJoin;
        private int _nextTagId = 1;
        private double _lastTick = double.NaN;

        public MatchPhase Phase { get; private set; } = MatchPhase.Lobby;
        public double StartTime { get; private set; }
        public MatchResult Result { get; private set; }

        // Search & Destroy round state.
        public int Round { get; private set; }
        public Team AttackingTeam { get; private set; } = Team.Alpha;
        public bool BombPlanted { get; private set; }
        public double BombDetonateTime { get; private set; }
        /// <summary>GO of the round; still ahead while it counts down.</summary>
        public double RoundStartTime { get; private set; }
        public double RoundEndTime { get; private set; }
        public Team LastRoundWinner { get; private set; }
        /// <summary>Between two rounds everybody walks back to their own ring; the next one waits for that, but not for ever.</summary>
        public const double RoundIntermissionSeconds = 5, RoundWaitSeconds = 15;
        /// <summary>After a round: everybody stands in their own ring again (<see cref="ObjectiveTracker"/> knows).</summary>
        public bool EverybodyBack;

        public event Action<KillEvent> Killed;
        public event Action<DamageReport, int> Damaged;
        public event Action<int> Respawned;
        public event Action<int, Killstreak> KillstreakEarned;
        public event Action<int, int> WeaponChanged;
        public event Action<DogTag> TagDropped;
        public event Action<Team> RoundEnded;
        public event Action<MatchResult> Ended;

        public Match(MatchRules rules)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            if (rules.Mode == GameModeKind.Domination) _zoneOwner = new Team[Math.Max(1, rules.DominationZones)];
        }

        public IReadOnlyList<PlayerState> Players => _players;
        /// <summary>Assist ids for the kill currently being reported. Valid only inside the Killed callback.</summary>
        public IReadOnlyList<int> LastAssists => _assists;
        public IReadOnlyList<DogTag> Tags => _tags;
        public int TeamScore(Team t) => _teamScore[(int)t];
        public Team ZoneOwner(int zone) => _zoneOwner == null ? Team.None : _zoneOwner[zone];

        public PlayerState Get(int id)
        {
            for (int i = 0; i < _players.Count; i++)
                if (_players[i].Id == id) return _players[i];
            return null;
        }

        // ------------------------------------------------------------------ lobby

        public PlayerState AddPlayer(int id, Team team, int weaponId = WeaponCatalog.CorvinRifle)
        {
            if (Get(id) != null) throw new ArgumentException("Player already in match: " + id);
            if (!Rules.Teams) team = Team.None;
            else if (team == Team.None) team = SmallerTeam();
            var p = new PlayerState(id, team, _nextJoin++);
            _players.Add(p);
            if (Rules.Mode == GameModeKind.GunGame) weaponId = WeaponCatalog.GunGameLadder[0];
            EquipWeapon(p, weaponId);
            p.Health = Rules.MaxHealth;
            p.Life = LifeState.Alive;
            if (Phase == MatchPhase.Running && !Rules.RespawnEnabled) p.Life = LifeState.Spectating;
            // a late one is protected like anybody who comes in: from the start on, while it still counts down
            else if (Phase == MatchPhase.Running) SpawnPlayer(p, Math.Max(_lastTick, StartTime));
            return p;
        }

        /// <summary>
        /// Takes out a player who left the room. Where that leaves nobody to play against, the match ends with the
        /// score as it stands (an empty side would lose every round of Search &amp; Destroy on the clock);
        /// otherwise it can still decide the round.
        /// </summary>
        public bool RemovePlayer(int id, double now)
        {
            var p = Get(id);
            if (p == null) return false;
            _players.Remove(p);
            if (Phase == MatchPhase.Lobby || Phase == MatchPhase.Ended) return true;
            if (Rules.Teams ? !AnyOn(Team.Alpha) || !AnyOn(Team.Bravo) : _players.Count < 2) EndMatch();
            else if (Rules.Mode == GameModeKind.SearchAndDestroy) CheckSndElimination(now);
            return true;
        }

        private bool AnyOn(Team t)
        {
            for (int i = 0; i < _players.Count; i++) if (_players[i].Team == t) return true;
            return false;
        }

        /// <summary>Change loadout weapon. Allowed in the lobby or while dead.</summary>
        public bool SetLoadout(int playerId, int weaponId)
        {
            var p = Get(playerId);
            if (p == null || !WeaponCatalog.IsValid(weaponId) || Rules.Mode == GameModeKind.GunGame) return false;
            if (Phase == MatchPhase.Running && p.IsAlive) return false;
            EquipWeapon(p, weaponId);
            return true;
        }

        /// <summary>
        /// Starts the match at <paramref name="now"/>. A time still ahead makes it wait: everyone has spawned, but
        /// no shot counts and no clock or objective moves before it (<see cref="IsLive"/>).
        /// </summary>
        public void Start(double now)
        {
            if (Phase != MatchPhase.Lobby) return;
            Phase = MatchPhase.Running;
            StartTime = now;
            _lastTick = now;
            Array.Clear(_teamScore, 0, 3);
            Array.Clear(_teamScoreFraction, 0, 3);
            _tags.Clear();
            for (int i = 0; i < _players.Count; i++)
            {
                _players[i].ResetStats();
                SpawnPlayer(_players[i], now);
            }
            if (Rules.Mode == GameModeKind.SearchAndDestroy) BeginRound(now, 1);
        }

        /// <summary>The match is running and the countdown before it, or before the round, is over.</summary>
        public bool IsLive(double now) => Phase == MatchPhase.Running && now >= StartTime && now >= RoundStartTime;

        // ------------------------------------------------------------------ combat

        /// <summary>Start a reload. Returns false if nothing to reload.</summary>
        public bool Reload(int playerId, double now)
        {
            var p = Get(playerId);
            if (p == null || !p.IsAlive) return false;
            FinishReloadIfDue(p, now);
            var w = WeaponCatalog.Get(p.WeaponId);
            if (p.IsReloading(now) || p.AmmoInMag >= w.MagazineSize || p.AmmoReserve <= 0) return false;
            p.ReloadDoneTime = now + w.ReloadSeconds;
            return true;
        }

        /// <summary>
        /// Validate and apply one shot fired at <paramref name="now"/>. Every trigger pull is a claim
        /// (misses too), so the host can track ammo and fire rate. Firing ends spawn protection.
        /// </summary>
        public ShotVerdict ProcessShot(in ShotClaim claim, double now, out DamageReport report)
            => ProcessShot(in claim, now, now, out report);

        /// <summary>
        /// Validate and apply one shot that arrives at <paramref name="now"/> and that the shooter
        /// says it fired at <paramref name="firedAt"/> (host clock). The fire-rate schedule runs on
        /// the fired time, so a varying network delay does not make evenly spaced shots look fast.
        /// The fired time is clamped to the last <see cref="PoseHistory.MaxRewind"/> seconds, which
        /// bounds how far a client can bank shots by claiming old times.
        /// </summary>
        public ShotVerdict ProcessShot(in ShotClaim claim, double now, double firedAt, out DamageReport report)
        {
            report = default;
            report.VictimId = -1;
            if (!IsLive(now)) return ShotVerdict.MatchNotRunning;

            var shooter = Get(claim.ShooterId);
            if (shooter == null) return ShotVerdict.UnknownPlayer;
            if (!shooter.IsAlive) return ShotVerdict.ShooterDead;

            FinishReloadIfDue(shooter, now);
            var w = WeaponCatalog.Get(shooter.WeaponId);
            if (claim.WeaponId != shooter.WeaponId) return ShotVerdict.WrongWeapon;
            if (shooter.IsReloading(now) || shooter.AmmoInMag <= 0) return ShotVerdict.OutOfAmmo;
            double interval = w.SecondsBetweenShots;
            firedAt = Math.Min(now, Math.Max(now - PoseHistory.MaxRewind, firedAt));
            if (firedAt < shooter.NextShotDue - interval * (1.0 - Rules.FireRateTolerance) - Rules.FireRateSlackSeconds)
                return ShotVerdict.FireRateExceeded;

            shooter.AmmoInMag--;
            shooter.ShotsFired++;
            shooter.NextShotDue = Math.Max(shooter.NextShotDue, firedAt) + interval;
            shooter.ProtectedUntil = double.NegativeInfinity;

            if (claim.TargetId < 0) return ShotVerdict.Accepted;

            if (claim.TargetId == claim.ShooterId) return ShotVerdict.SelfHit;
            var victim = Get(claim.TargetId);
            if (victim == null) return ShotVerdict.UnknownPlayer;
            if (!victim.IsAlive) return ShotVerdict.TargetDead;
            if (Rules.Teams && !Rules.FriendlyFire && victim.Team == shooter.Team) return ShotVerdict.FriendlyFire;
            if (w.MaxRange > 0f && claim.Distance > w.MaxRange) return ShotVerdict.OutOfRange;
            if (claim.BodyCheckAvailable && !claim.BodyConfirmed) return ShotVerdict.NotConfirmed;
            // Last, so TargetProtected means the shot would otherwise have landed (the shooter is told it was blocked).
            if (victim.IsProtected(now)) return ShotVerdict.TargetProtected;

            float mult = shooter.HasOvercharge(now) ? Killstreaks.OverchargeDamageMultiplier : 1f;
            int pellets = w.Pellets <= 1 ? 1 : claim.PelletsHit;
            float dmg = DamageModel.ShotDamage(in w, claim.Distance, pellets, mult);
            shooter.ShotsHit++;
            report = ApplyDamage(shooter, victim, dmg, claim.WeaponId, claim.Distance, now);
            return ShotVerdict.Accepted;
        }

        /// <summary>Damage from a non-weapon source (e.g. a Sentry Drop turret owned by <paramref name="attackerId"/>).</summary>
        public DamageReport ApplyExternalDamage(int attackerId, int victimId, float amount, double now)
        {
            var victim = Get(victimId);
            var attacker = Get(attackerId);
            if (!IsLive(now) || victim == null || !victim.IsAlive || victim.IsProtected(now))
                return new DamageReport { VictimId = -1 };
            if (attacker != null && Rules.Teams && !Rules.FriendlyFire && attacker.Team == victim.Team && attacker != victim)
                return new DamageReport { VictimId = -1 };
            return ApplyDamage(attacker, victim, amount, 0, 0f, now);
        }

        private DamageReport ApplyDamage(PlayerState attacker, PlayerState victim, float amount, int weaponId, float distance, double now)
        {
            var r = new DamageReport { VictimId = victim.Id, Damage = amount };
            if (amount <= 0f)
            {
                r.HealthAfter = victim.Health;
                return r;
            }
            victim.Health -= amount;
            victim.LastDamageTime = now;
            if (attacker != null && attacker != victim) victim.LogDamage(attacker.Id, now, amount);
            if (victim.Health <= 0f)
            {
                victim.Health = 0f;
                r.Killed = true;
            }
            r.HealthAfter = victim.Health;
            Damaged?.Invoke(r, attacker?.Id ?? -1);
            if (r.Killed) HandleKill(attacker, victim, weaponId, distance, now);
            return r;
        }

        private void HandleKill(PlayerState killer, PlayerState victim, int weaponId, float distance, double now)
        {
            victim.Deaths++;
            victim.Streak = 0;
            victim.Life = LifeState.KillCam;
            victim.DeathTime = now;
            victim.RespawnHoldStart = -1;
            victim.LastKillerId = killer?.Id ?? -1;

            _assists.Clear();
            double since = now - Rules.AssistWindowSeconds;
            for (int i = 0; i < victim.LogCount; i++)
            {
                int a = victim.LogAttackerAt(i);
                if (killer != null && a == killer.Id) continue;
                if (victim.LogTimeAt(i) < since || _assists.Contains(a)) continue;
                if (victim.DamageFrom(a, since) < Rules.AssistMinDamage) continue;
                var ap = Get(a);
                if (ap == null || (Rules.Teams && ap.Team == victim.Team)) continue;
                _assists.Add(a);
                ap.Assists++;
                ap.Score += Scoring.Assist;
            }
            victim.ClearDamageLog();

            bool validKill = killer != null && killer != victim && !(Rules.Teams && killer.Team == victim.Team);
            if (validKill)
            {
                killer.Kills++;
                killer.Score += Scoring.Kill;
                killer.Streak++;
                if (killer.Streak > killer.BestStreak) killer.BestStreak = killer.Streak;
                if (Rules.KillstreaksEnabled)
                {
                    var reward = Killstreaks.RewardAt(killer.Streak);
                    if (reward != Killstreak.None)
                    {
                        killer.EarnedStreakMask |= 1 << (int)reward;
                        KillstreakEarned?.Invoke(killer.Id, reward);
                    }
                }
            }

            Killed?.Invoke(new KillEvent
            {
                KillerId = killer?.Id ?? -1,
                VictimId = victim.Id,
                WeaponId = weaponId,
                Distance = distance,
                Time = now,
                AssistCount = _assists.Count,
            });

            if (validKill) ApplyModeKill(killer, victim);
            if (Rules.Mode == GameModeKind.SearchAndDestroy) CheckSndElimination(now);
            CheckScoreLimit(now);
        }

        private void ApplyModeKill(PlayerState killer, PlayerState victim)
        {
            switch (Rules.Mode)
            {
                case GameModeKind.TeamDeathmatch:
                    _teamScore[(int)killer.Team]++;
                    break;
                case GameModeKind.KillConfirmed:
                    var tag = new DogTag { Id = _nextTagId++, VictimId = victim.Id, VictimTeam = victim.Team, KillerTeam = killer.Team };
                    _tags.Add(tag);
                    TagDropped?.Invoke(tag);
                    break;
                case GameModeKind.GunGame:
                    killer.GunGameRung++;
                    if (killer.GunGameRung < WeaponCatalog.GunGameLadder.Length)
                    {
                        EquipWeapon(killer, WeaponCatalog.GunGameLadder[killer.GunGameRung]);
                        WeaponChanged?.Invoke(killer.Id, killer.WeaponId);
                    }
                    break;
            }
        }

        // ------------------------------------------------------------------ killstreaks

        public bool ActivateKillstreak(int playerId, Killstreak k, double now)
        {
            var p = Get(playerId);
            if (p == null || !p.IsAlive || k == Killstreak.None || !p.HasEarned(k)) return false;
            p.EarnedStreakMask &= ~(1 << (int)k);
            if (k == Killstreak.Overcharge) p.OverchargeUntil = now + Killstreaks.OverchargeSeconds;
            return true;
        }

        // ------------------------------------------------------------------ respawn

        /// <summary>
        /// Report whether a dead player is standing inside a base they may respawn at
        /// (own team base; any base in FFA). Holding for RespawnHoldSeconds respawns them.
        /// Returns hold progress 0..1.
        /// </summary>
        public float UpdateBasePresence(int playerId, bool insideBase, double now)
        {
            var p = Get(playerId);
            if (p == null || Phase != MatchPhase.Running) return 0f;
            AdvanceLife(p, now);
            if (p.Life != LifeState.WalkingBack) return 0f;
            if (!insideBase)
            {
                p.RespawnHoldStart = -1;
                return 0f;
            }
            if (p.RespawnHoldStart < 0) p.RespawnHoldStart = now;
            double held = now - p.RespawnHoldStart;
            if (held >= Rules.RespawnHoldSeconds)
            {
                SpawnPlayer(p, now);
                Respawned?.Invoke(p.Id);
                return 1f;
            }
            return (float)(held / Rules.RespawnHoldSeconds);
        }

        private void AdvanceLife(PlayerState p, double now)
        {
            if (p.Life == LifeState.KillCam && now - p.DeathTime >= Rules.KillCamSeconds)
                p.Life = Rules.RespawnEnabled ? LifeState.WalkingBack : LifeState.Spectating;
        }

        private void SpawnPlayer(PlayerState p, double now)
        {
            p.Life = LifeState.Alive;
            p.Health = Rules.MaxHealth;
            p.RespawnHoldStart = -1;
            p.ProtectedUntil = now + Rules.SpawnProtectionSeconds;
            p.ClearDamageLog();
            var w = WeaponCatalog.Get(p.WeaponId);
            p.AmmoInMag = w.MagazineSize;
            p.AmmoReserve = w.ReserveAmmo;
            p.ReloadDoneTime = double.NegativeInfinity;
            p.NextShotDue = double.NegativeInfinity;
        }

        // ------------------------------------------------------------------ objectives

        /// <summary>Domination: <paramref name="team"/> captured zone; every capturer scores a capture.</summary>
        public void CaptureZone(int zone, Team team, IReadOnlyList<int> capturerIds)
        {
            if (Phase != MatchPhase.Running || _zoneOwner == null || zone < 0 || zone >= _zoneOwner.Length) return;
            if (_zoneOwner[zone] == team) return;
            _zoneOwner[zone] = team;
            if (capturerIds == null) return;
            for (int i = 0; i < capturerIds.Count; i++) AwardCapture(capturerIds[i]);
        }

        /// <summary>CTF: player brought the enemy flag home.</summary>
        public void FlagCaptured(int playerId, double now)
        {
            var p = Get(playerId);
            if (Phase != MatchPhase.Running || Rules.Mode != GameModeKind.CaptureTheFlag || p == null || !p.IsAlive) return;
            AwardCapture(playerId);
            _teamScore[(int)p.Team]++;
            CheckScoreLimit(now);
        }

        /// <summary>Kill Confirmed: player picked up a tag. Returns true if the tag existed.</summary>
        public bool CollectTag(int playerId, int tagId, double now)
        {
            var p = Get(playerId);
            if (Phase != MatchPhase.Running || p == null || !p.IsAlive) return false;
            for (int i = 0; i < _tags.Count; i++)
            {
                var t = _tags[i];
                if (t.Id != tagId) continue;
                if (p.Team == t.KillerTeam)
                {
                    p.Score += Scoring.ConfirmTag;
                    _teamScore[(int)p.Team]++;
                }
                else if (p.Team == t.VictimTeam)
                {
                    p.Score += Scoring.DenyTag;
                }
                else return false;
                _tags.RemoveAt(i);
                CheckScoreLimit(now);
                return true;
            }
            return false;
        }

        public bool PlantBomb(int playerId, double now)
        {
            var p = Get(playerId);
            if (Rules.Mode != GameModeKind.SearchAndDestroy || Phase != MatchPhase.Running || BombPlanted) return false;
            if (p == null || !p.IsAlive || p.Team != AttackingTeam) return false;
            BombPlanted = true;
            BombDetonateTime = now + Rules.BombFuseSeconds;
            AwardCapture(playerId);
            return true;
        }

        public bool DefuseBomb(int playerId, double now)
        {
            var p = Get(playerId);
            if (Rules.Mode != GameModeKind.SearchAndDestroy || Phase != MatchPhase.Running || !BombPlanted) return false;
            if (p == null || !p.IsAlive || p.Team == AttackingTeam) return false;
            AwardCapture(playerId);
            BombPlanted = false;
            EndRound(Defenders, now);
            return true;
        }

        private void AwardCapture(int playerId)
        {
            var p = Get(playerId);
            if (p == null) return;
            p.Captures++;
            p.Score += Scoring.Capture;
        }

        // ------------------------------------------------------------------ search & destroy

        private Team Defenders => AttackingTeam == Team.Alpha ? Team.Bravo : Team.Alpha;

        private void BeginRound(double start, int round)
        {
            Round = round;
            AttackingTeam = round % 2 == 1 ? Team.Alpha : Team.Bravo;
            BombPlanted = false;
            RoundStartTime = start;
            Phase = MatchPhase.Running;
            for (int i = 0; i < _players.Count; i++) SpawnPlayer(_players[i], start);
        }

        private void CheckSndElimination(double now)
        {
            if (Phase != MatchPhase.Running) return;
            bool attackersAlive = AnyAlive(AttackingTeam);
            bool defendersAlive = AnyAlive(Defenders);
            if (!defendersAlive) EndRound(AttackingTeam, now);
            else if (!attackersAlive && !BombPlanted) EndRound(Defenders, now);
        }

        private void EndRound(Team winner, double now)
        {
            _teamScore[(int)winner]++;
            LastRoundWinner = winner;
            Phase = MatchPhase.RoundOver;
            RoundEndTime = now;
            EverybodyBack = false;
            RoundEnded?.Invoke(winner);
            CheckScoreLimit(now);
        }

        private bool AnyAlive(Team t)
        {
            for (int i = 0; i < _players.Count; i++)
                if (_players[i].Team == t && _players[i].IsAlive) return true;
            return false;
        }

        // ------------------------------------------------------------------ tick

        /// <summary>Advance timers: kill-cam, regen, domination points, bomb, round and match clocks.</summary>
        public void Tick(double now)
        {
            if (double.IsNaN(_lastTick)) _lastTick = now;
            double dt = Math.Max(0, now - _lastTick);
            _lastTick = now;

            if (Phase == MatchPhase.RoundOver)
            {
                for (int i = 0; i < _players.Count; i++) AdvanceLife(_players[i], now);
                double since = now - RoundEndTime;
                if (since >= RoundWaitSeconds || since >= RoundIntermissionSeconds && EverybodyBack)
                    BeginRound(now + MatchCountdown.Seconds, Round + 1);
                return;
            }
            if (!IsLive(now)) return;

            for (int i = 0; i < _players.Count; i++)
            {
                var p = _players[i];
                AdvanceLife(p, now);
                FinishReloadIfDue(p, now);
                if (p.IsAlive && p.Health < Rules.MaxHealth)
                {
                    double regenTime = Math.Min(dt, now - p.LastDamageTime - Rules.RegenDelaySeconds);
                    if (regenTime > 0)
                        p.Health = Math.Min(Rules.MaxHealth, p.Health + (float)(Rules.RegenPerSecond * regenTime));
                }
            }

            if (_zoneOwner != null)
            {
                for (int z = 0; z < _zoneOwner.Length; z++)
                {
                    var owner = _zoneOwner[z];
                    if (owner == Team.None) continue;
                    _teamScoreFraction[(int)owner] += Rules.DominationPointsPerZonePerSecond * dt;
                    int whole = (int)_teamScoreFraction[(int)owner];
                    _teamScore[(int)owner] += whole;
                    _teamScoreFraction[(int)owner] -= whole;
                }
                CheckScoreLimit(now);
                if (Phase != MatchPhase.Running) return;
            }

            if (Rules.Mode == GameModeKind.SearchAndDestroy)
            {
                if (BombPlanted && now >= BombDetonateTime)
                {
                    BombPlanted = false;
                    EndRound(AttackingTeam, now);
                }
                else if (!BombPlanted && now - RoundStartTime >= Rules.RoundTimeSeconds)
                {
                    EndRound(Defenders, now);
                }
                return;
            }

            if (Rules.TimeLimitSeconds > 0 && now - StartTime >= Rules.TimeLimitSeconds) EndMatch();
        }

        private void FinishReloadIfDue(PlayerState p, double now)
        {
            if (p.ReloadDoneTime == double.NegativeInfinity || now < p.ReloadDoneTime - Rules.ReloadToleranceSeconds) return;
            var w = WeaponCatalog.Get(p.WeaponId);
            int need = w.MagazineSize - p.AmmoInMag;
            int take = Math.Min(need, p.AmmoReserve);
            p.AmmoInMag += take;
            p.AmmoReserve -= take;
            p.ReloadDoneTime = double.NegativeInfinity;
        }

        private void EquipWeapon(PlayerState p, int weaponId)
        {
            var w = WeaponCatalog.Get(weaponId);
            p.WeaponId = weaponId;
            p.AmmoInMag = w.MagazineSize;
            p.AmmoReserve = w.ReserveAmmo;
            p.ReloadDoneTime = double.NegativeInfinity;
            p.NextShotDue = double.NegativeInfinity;
        }

        private Team SmallerTeam()
        {
            int a = 0, b = 0;
            for (int i = 0; i < _players.Count; i++)
            {
                if (_players[i].Team == Team.Alpha) a++;
                else if (_players[i].Team == Team.Bravo) b++;
            }
            return a <= b ? Team.Alpha : Team.Bravo;
        }

        // ------------------------------------------------------------------ end

        private void CheckScoreLimit(double now)
        {
            if (Phase == MatchPhase.Ended || Rules.ScoreLimit <= 0) return;
            if (Rules.Teams)
            {
                if (_teamScore[(int)Team.Alpha] >= Rules.ScoreLimit || _teamScore[(int)Team.Bravo] >= Rules.ScoreLimit)
                    EndMatch();
                return;
            }
            for (int i = 0; i < _players.Count; i++)
            {
                var p = _players[i];
                int progress = Rules.Mode == GameModeKind.GunGame ? p.GunGameRung : p.Kills;
                if (progress >= Rules.ScoreLimit)
                {
                    EndMatch();
                    return;
                }
            }
        }

        /// <summary>End the match now (limit reached, time up, or host ended it).</summary>
        public void EndMatch()
        {
            if (Phase == MatchPhase.Ended) return;
            Phase = MatchPhase.Ended;
            var r = new MatchResult { WinningPlayerId = -1, WinningTeam = Team.None, MvpId = Scoring.SelectMvp(_players) };
            if (Rules.Teams)
            {
                int a = _teamScore[(int)Team.Alpha], b = _teamScore[(int)Team.Bravo];
                if (a == b) r.Draw = true;
                else r.WinningTeam = a > b ? Team.Alpha : Team.Bravo;
            }
            else
            {
                PlayerState best = null;
                bool tie = false;
                for (int i = 0; i < _players.Count; i++)
                {
                    var p = _players[i];
                    if (best == null) { best = p; continue; }
                    int c = FfaProgress(p).CompareTo(FfaProgress(best));
                    if (c > 0) { best = p; tie = false; }
                    else if (c == 0) tie = true;
                }
                if (best == null || tie) r.Draw = true;
                else r.WinningPlayerId = best.Id;
            }
            Result = r;
            Ended?.Invoke(r);
        }

        private int FfaProgress(PlayerState p) => Rules.Mode == GameModeKind.GunGame ? p.GunGameRung : p.Kills;

        public bool DidWin(int playerId)
        {
            if (Phase != MatchPhase.Ended || Result.Draw) return false;
            var p = Get(playerId);
            if (p == null) return false;
            return Rules.Teams ? p.Team == Result.WinningTeam : Result.WinningPlayerId == playerId;
        }
    }
}

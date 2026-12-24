using System;
using System.Collections.Generic;
using Roomfire.Core;
using Roomfire.Weapons;
using UnityEngine;

namespace Roomfire.Multiplayer
{
    /// <summary>Client-side view of one player, from the host's snapshots.</summary>
    public struct NetPlayerView
    {
        public int Id;
        public Team Team;
        public float Health;
        public LifeState Life;
        public bool Protected;
        public int Kills, Deaths, Score, WeaponId;
        /// <summary>Shots the host accepted and the ones that hit, for the recap's accuracy.</summary>
        public int ShotsFired, ShotsHit;
        /// <summary>Walk-back respawn hold progress 0..1.</summary>
        public float Hold;
        /// <summary>Earned, unused killstreaks: bit (1 &lt;&lt; (int)Killstreak).</summary>
        public int StreakMask;
        public bool Overcharged;

        public bool HasStreak(Killstreak k) => (StreakMask & (1 << (int)k)) != 0;
    }

    /// <summary>
    /// Runs a same-room match over <see cref="NetSession"/> (spec §5.2–5.5).
    /// Every device: sends its own camera pose at 30 Hz in shared-origin space, renders remote
    /// players as hit capsules, turns local weapon hits into shot claims.
    /// Host only: owns the <see cref="Match"/> rules engine and the pose histories, resolves every
    /// claim itself (<see cref="ShotResolver"/>), drives walk-back respawn from real positions, and
    /// broadcasts poses (30 Hz), snapshots (10 Hz) and events. Clients never decide damage.
    /// No per-frame allocations: buffers and lists are reused.
    /// </summary>
    public sealed class NetMatch : MonoBehaviour
    {
        private const float PoseHz = 30f;
        private const float SnapshotHz = 10f;
        public const float BaseRadius = 1f;
        /// <summary>From the floor to a phone held up to play (m), where no floor has been found.</summary>
        public const float DeviceHeightGuess = 1.45f;
        /// <summary>From one base to the other (m) where the host has placed none.</summary>
        public const float BasesApart = 4f;

        public event Action<KillEvent> KillReported;
        /// <summary>Local player took damage: attacker id, health after.</summary>
        public event Action<int, float> LocalDamaged;
        /// <summary>The host confirmed a local shot (or turret) reached someone: victim id, what happened.</summary>
        public event Action<int, HitConfirmKind> HitConfirmed;
        /// <summary>How long this phone's shots waited for that word in the last match, where it is not the host.</summary>
        public static readonly HitWait Waits = new HitWait();
        public event Action<MatchPhase> PhaseChanged;
        public event Action<MatchResult> MatchEnded;
        /// <summary>A killstreak went off: player, kind, position in shared space.</summary>
        public event Action<int, Killstreak, Vector3> StreakUsed;

        public NetSession Session { get; private set; }
        public Match HostMatch { get; private set; }
        public GameModeKind Mode { get; private set; }
        public MatchPhase Phase { get; private set; } = MatchPhase.Lobby;
        /// <summary>Seconds since GO, as of the last snapshot; below zero during the countdown.</summary>
        public float Elapsed { get; private set; }
        /// <summary>When the match starts (GO), on the host clock.</summary>
        public double StartsAt { get; private set; }
        /// <summary>GO of the match, or of its latest round in Search and Destroy, on the host clock.</summary>
        public double LiveFrom => Mode == GameModeKind.SearchAndDestroy ? Math.Max(StartsAt, Objectives.RoundStart) : StartsAt;
        /// <summary>This phone does not know where in the room it is: it says nothing about that, and does not shoot.</summary>
        public bool Lost;
        /// <summary>The match is running and its countdown, or its round's, is over.</summary>
        public bool IsLive => Phase == MatchPhase.Running && Session.Now >= LiveFrom;
        public int ScoreAlpha { get; private set; }
        public int ScoreBravo { get; private set; }
        public Vector3 BaseAlpha { get; private set; }   // shared space
        public Vector3 BaseBravo { get; private set; }
        public float FloorY { get; private set; }
        public IReadOnlyDictionary<int, NetPlayerView> Views => _views;
        public IReadOnlyDictionary<int, RemotePlayer> Remotes => _remotes;
        public NetPlayerView Local => _views.TryGetValue(Session.LocalPlayerId, out var v) ? v : default;

        private Camera _camera;
        private WeaponController _weapon;
        private readonly Dictionary<int, RemotePlayer> _remotes = new Dictionary<int, RemotePlayer>();
        private readonly Dictionary<int, PoseHistory> _hostHistories = new Dictionary<int, PoseHistory>();
        private readonly Dictionary<int, NetPlayerView> _views = new Dictionary<int, NetPlayerView>();
        private readonly Dictionary<int, float> _holds = new Dictionary<int, float>();
        private readonly List<int> _scratchIds = new List<int>(NetSession.MaxPlayers);
        private double _nextPose, _nextRelay, _nextSnapshot;

        // Objectives: the host runs the tracker; everyone keeps the latest state for drawing.
        private ObjectiveTracker _tracker;
        private readonly List<ObjectivePlayer> _objPlayers = new List<ObjectivePlayer>(NetSession.MaxPlayers);
        private readonly Dictionary<int, bool> _interact = new Dictionary<int, bool>();
        private double _lastTrackerTick;
        private bool _localInteract;

        // M4: loadouts and killstreaks.
        private readonly Dictionary<int, int> _loadouts = new Dictionary<int, int>();
        private readonly Dictionary<int, V3> _feet = new Dictionary<int, V3>();
        private readonly List<Sentry> _sentries = new List<Sentry>(4);

        /// <summary>Zones, flags, bomb sites and bases, derived from the two bases on every device.</summary>
        public ObjectiveLayout Layout { get; private set; } = new ObjectiveLayout();
        /// <summary>Latest objective state from the host (objective modes only).</summary>
        public ObjectiveState Objectives { get; } = new ObjectiveState();
        public bool IsObjectiveMode => ObjectiveState.IsObjectiveMode(Mode);

        // Shot being assembled from per-pellet hits before the weapon's Fired event.
        private int _pendingTarget = -1, _pendingPellets;
        private readonly int[] _pelletsByPlayer = new int[NetSession.MaxPlayers];

        public static NetMatch Create(Transform parent, NetSession session, Camera camera, WeaponController weapon)
        {
            var go = new GameObject("NetMatch");
            go.transform.SetParent(parent, false);
            var m = go.AddComponent<NetMatch>();
            m.Session = session;
            m._camera = camera;
            m._weapon = weapon;
            session.Received += m.OnMessage;
            session.PlayerJoined += m.OnPlayerJoined;
            session.PlayerLeft += m.OnPlayerLeft;
            weapon.Fired += m.OnLocalFired;
            weapon.ReloadStarted += m.OnLocalReload;
            weapon.ShooterId = session.LocalPlayerId;
            foreach (var id in session.Players) m.OnPlayerJoined(id, session.NameOf(id));
            return m;
        }

        private void OnDestroy()
        {
            if (Session != null)
            {
                Session.Received -= OnMessage;
                Session.PlayerJoined -= OnPlayerJoined;
                Session.PlayerLeft -= OnPlayerLeft;
            }
            if (_weapon == null) return;
            _weapon.Fired -= OnLocalFired;
            _weapon.ReloadStarted -= OnLocalReload;
            _weapon.enabled = true; // it may have been off: down, in the countdown, or lost
            _weapon.Safe = false;
        }

        // ------------------------------------------------------------------ roster

        private void OnPlayerJoined(int id, string name)
        {
            if (id != Session.LocalPlayerId && !_remotes.ContainsKey(id))
                _remotes[id] = RemotePlayer.Create(id, this, transform);
            if (Session.IsHost && !_hostHistories.ContainsKey(id)) _hostHistories[id] = new PoseHistory();
            if (!_views.ContainsKey(id)) _views[id] = new NetPlayerView { Id = id, Health = 100f };
            if (Session.IsHost && Phase != MatchPhase.Lobby) SendSetup(id);
        }

        private void OnPlayerLeft(int id, string name)
        {
            if (_remotes.TryGetValue(id, out var rp)) { Destroy(rp.gameObject); _remotes.Remove(id); }
            // The next one to come in gets this number: nothing of the one who left may stick to it.
            _hostHistories.Remove(id);
            _views.Remove(id);
            _holds.Remove(id);
            _interact.Remove(id);
            _loadouts.Remove(id);
            HostMatch?.RemovePlayer(id, Session.Now);
        }

        /// <summary>
        /// Host: a friend who came into the room while a match runs is in it from their first position on: before
        /// that they have not scanned the sync code, and stand nowhere. They join the smaller team, or their own
        /// old one when they come back after a crash: the host hears of a lost phone only after half a minute.
        /// </summary>
        private void LetIn(int id, double now)
        {
            if (HostMatch.Phase != MatchPhase.Running && HostMatch.Phase != MatchPhase.RoundOver) return;
            int gone = -1;
            string name = Session.NameOf(id);
            for (int i = 0; i < HostMatch.Players.Count && gone < 0 && name != NetSession.NoName; i++)
            {
                int other = HostMatch.Players[i].Id;
                if (other == Session.LocalPlayerId || Session.NameOf(other) != name) continue;
                if (!_hostHistories.TryGetValue(other, out var h) || h.Count == 0 || now - h.Latest.Time > GoneSeconds) gone = other;
            }
            HostMatch.AddPlayer(id, gone >= 0 ? HostMatch.Get(gone).Team : Team.None, LoadoutOf(id));
            if (gone >= 0) Session.Kick(gone, RoomEnd.CameBack);
        }

        /// <summary>No position for this long: they are nowhere, and when the same name knocks again it is them.</summary>
        private const double GoneSeconds = 2;

        private int LoadoutOf(int id) => _loadouts.TryGetValue(id, out var chosen) && WeaponCatalog.IsValid(chosen) ? chosen : WeaponCatalog.CorvinRifle;

        // ------------------------------------------------------------------ host: setup and start

        /// <summary>
        /// Host: the bases in shared space, on the floor the host pointed at; they stay for every match in this room.
        /// Without them the first match puts one where the host stands and one <see cref="BasesApart"/> ahead.
        /// </summary>
        public void SetBases(Vector3 alpha, Vector3 bravo) { BaseAlpha = alpha; BaseBravo = bravo; BasesPlaced = true; }

        public bool BasesPlaced { get; private set; }

        /// <summary>
        /// Host: starts a match in <paramref name="mode"/> with everyone in the room, teams alternating.
        /// <paramref name="floorY"/> is the floor's height in shared space where the phone has found it.
        /// </summary>
        public void HostStart(GameModeKind mode, float? floorY = null)
        {
            if (!Session.IsHost) return;
            Mode = mode;
            var rules = MatchRules.For(mode);
            HostMatch = new Match(rules);
            HostMatch.Killed += OnHostKill;
            HostMatch.Damaged += OnHostDamage;
            HostMatch.Ended += OnHostEnded;

            var me = SharedOrigin.ToShared(_camera.transform.position);
            FloorY = floorY ?? (BasesPlaced ? BaseAlpha.y : me.y - DeviceHeightGuess);
            if (BaseAlpha == BaseBravo)
            {
                var fwd = SharedOrigin.DirToShared(_camera.transform.forward); fwd.y = 0f;
                fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward;
                BaseAlpha = new Vector3(me.x, FloorY, me.z);
                BaseBravo = BaseAlpha + fwd * BasesApart;
            }

            _scratchIds.Clear();
            _scratchIds.AddRange(Session.Players);
            _scratchIds.Sort();
            for (int i = 0; i < _scratchIds.Count; i++)
            {
                var team = rules.Teams ? (i % 2 == 0 ? Team.Alpha : Team.Bravo) : Team.None;
                HostMatch.AddPlayer(_scratchIds[i], team, LoadoutOf(_scratchIds[i])); // Gun Game deals its own
            }
            Session.MatchLocked = !rules.RespawnEnabled;
            Layout = ObjectiveLayout.FromBases(SharedOrigin.ToV3(BaseAlpha), SharedOrigin.ToV3(BaseBravo));
            _tracker = new ObjectiveTracker(HostMatch, Layout);
            HostMatch.RoundEnded += _ => _tracker.ResetRound();
            _lastTrackerTick = 0;
            _interact.Clear();
            _sentries.Clear();
            Objectives.Mode = mode;
            Objectives.Round = 0; // no round yet: the last match's count must not read as a round change
            Objectives.RoundStart = 0.0;
            StartsAt = Session.Now + MatchCountdown.Seconds;
            HostMatch.Start(StartsAt);
            foreach (var id in _scratchIds) SendSetup(id);
            BroadcastSnapshot();
        }

        private void SendSetup(int to)
        {
            var w = Session.Begin(NetMsg.Setup);
            w.U8((byte)Mode);
            w.Vec(SharedOrigin.ToV3(BaseAlpha));
            w.Vec(SharedOrigin.ToV3(BaseBravo));
            w.F32(FloorY);
            w.F64(HostMatch.StartTime);
            Session.SendTo(to, w, true);
        }

        /// <summary>
        /// The result by the score as it stands, from what the host last told this phone: for a match that is cut
        /// short because the host is gone.
        /// </summary>
        public MatchResult Standing()
        {
            var best = default(NetPlayerView);
            var mvp = default(NetPlayerView);
            bool any = false, tie = false;
            foreach (var v in _views.Values)
            {
                if (!any) { any = true; best = mvp = v; continue; }
                if (v.Kills == best.Kills) tie = true;
                else if (v.Kills > best.Kills) { best = v; tie = false; }
                int c = v.Score != mvp.Score ? v.Score.CompareTo(mvp.Score) : v.Kills != mvp.Kills ? v.Kills.CompareTo(mvp.Kills) : mvp.Deaths.CompareTo(v.Deaths);
                if (c > 0) mvp = v;
            }
            var r = new MatchResult { WinningPlayerId = byte.MaxValue, MvpId = any && mvp.Score > 0 ? mvp.Id : byte.MaxValue };
            if (!MatchRules.For(Mode).Teams)
            {
                if (tie || !any) r.Draw = true;
                else r.WinningPlayerId = best.Id;
            }
            else if (ScoreAlpha == ScoreBravo) r.Draw = true;
            else r.WinningTeam = ScoreAlpha > ScoreBravo ? Team.Alpha : Team.Bravo;
            return r;
        }

        // ------------------------------------------------------------------ frame

        private void Update()
        {
            if (Session == null || !Session.IsActive || Session.LocalPlayerId < 0) return;
            double now = Session.Now;

            // Paced on this phone's own clock: the host's is not known until it answers, and then this one's reading of it jumps.
            // A phone that has not scanned the sync code, or has lost the room since, does not know where it is and says nothing.
            double here = Time.realtimeSinceStartupAsDouble;
            if (here >= _nextPose && SharedOrigin.Anchored && !Lost)
            {
                _nextPose = here + 1.0 / PoseHz;
                SendOwnPose(now);
            }

            foreach (var kv in _remotes)
            {
                var rp = kv.Value;
                rp.SetFloor(FloorY);
                if (_views.TryGetValue(kv.Key, out var v)) { rp.Alive = v.Life == LifeState.Alive; rp.Team = v.Team; }
                rp.Render(now);
            }

            var local = Local;
            if (_weapon != null)
            {
                _weapon.enabled = Phase != MatchPhase.Running || local.Life == LifeState.Alive && now >= LiveFrom && !Lost;
                _weapon.Safe = Phase == MatchPhase.RoundOver;
            }

            if (!Session.IsHost || HostMatch == null) return;

            // Host: objectives and respawn holds from real floor positions, rules clock, broadcasts.
            _objPlayers.Clear();
            for (int i = 0; i < HostMatch.Players.Count; i++)
            {
                var p = HostMatch.Players[i];
                if (!_hostHistories.TryGetValue(p.Id, out var h) || h.Count == 0 || now - h.Latest.Time > GoneSeconds) continue;
                var pos = h.Latest.Position;
                _objPlayers.Add(new ObjectivePlayer
                {
                    Id = p.Id,
                    Feet = new V3(pos.X, FloorY, pos.Z),
                    Interact = _interact.TryGetValue(p.Id, out var held) && held,
                });
            }
            double dt = _lastTrackerTick > 0 ? Math.Min(0.25, now - _lastTrackerTick) : 0.0;
            _lastTrackerTick = now;
            _tracker.Tick(now, dt, _objPlayers);
            _feet.Clear();
            for (int i = 0; i < _objPlayers.Count; i++) _feet[_objPlayers[i].Id] = _objPlayers[i].Feet;
            for (int i = _sentries.Count - 1; i >= 0; i--)
            {
                if (_sentries[i].Expired(now)) { _sentries.RemoveAt(i); continue; }
                _sentries[i].Tick(HostMatch, _feet, now);
            }
            foreach (var kv in _tracker.RespawnProgress) _holds[kv.Key] = kv.Value;
            HostMatch.Tick(now);

            if (now >= _nextRelay)
            {
                _nextRelay = now + 1.0 / PoseHz;
                RelayPoses();
            }
            if (now >= _nextSnapshot)
            {
                _nextSnapshot = now + 1.0 / SnapshotHz;
                BroadcastSnapshot();
            }
        }


        // ------------------------------------------------------------------ poses

        private void SendOwnPose(double now)
        {
            var t = _camera.transform;
            var pos = SharedOrigin.ToShared(t.position);
            var rot = SharedOrigin.ToShared(t.rotation);
            if (Session.IsHost)
            {
                RecordHostPose(Session.LocalPlayerId, now, pos, rot);
                return;
            }
            var w = Session.Begin(NetMsg.Pose);
            w.U8(1);
            w.U8((byte)Session.LocalPlayerId);
            w.F64(now);
            w.Pose(SharedOrigin.ToV3(pos), rot.x, rot.y, rot.z, rot.w);
            Session.SendToHost(w, false);
        }

        private void RecordHostPose(int id, double time, Vector3 pos, Quaternion rot)
        {
            if (!_hostHistories.TryGetValue(id, out var h)) return;
            var fwd = rot * Vector3.forward;
            h.Add(new PoseSample { Time = time, Position = SharedOrigin.ToV3(pos), Forward = SharedOrigin.ToV3(fwd) });
        }

        private void RelayPoses()
        {
            var w = Session.Begin(NetMsg.Pose);
            int countAt = w.Length;
            w.U8(0);
            int n = 0;
            foreach (var kv in _hostHistories)
            {
                if (kv.Value.Count == 0) continue;
                var s = kv.Value.Latest;
                var f = SharedOrigin.ToVector3(s.Forward);
                var q = f.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(f) : Quaternion.identity;
                w.U8((byte)kv.Key);
                w.F64(s.Time);
                w.Pose(s.Position, q.x, q.y, q.z, q.w);
                n++;
            }
            w.Buffer[countAt] = (byte)n;
            Session.SendToAll(w, false, except: Session.LocalPlayerId);
            // The host renders remotes straight from its own histories.
            foreach (var kv in _remotes)
                if (_hostHistories.TryGetValue(kv.Key, out var h) && h.Count > 0) kv.Value.History.Add(h.Latest);
        }

        // ------------------------------------------------------------------ shots

        /// <summary>A pellet of the local weapon hit a remote capsule (called before the weapon's Fired event).</summary>
        public void OnLocalHit(int targetId, in HitInfo hit)
        {
            if (targetId < 0 || targetId >= _pelletsByPlayer.Length) return;
            _pelletsByPlayer[targetId]++;
            if (_pendingTarget < 0 || _pelletsByPlayer[targetId] > _pendingPellets)
            {
                _pendingTarget = targetId;
                _pendingPellets = _pelletsByPlayer[targetId];
            }
        }

        private void OnLocalFired(ShotEvent ev)
        {
            int target = _pendingTarget, pellets = _pendingPellets;
            _pendingTarget = -1; _pendingPellets = 0;
            Array.Clear(_pelletsByPlayer, 0, _pelletsByPlayer.Length);
            if (Phase != MatchPhase.Running) return;

            var body = BodyCheck.Current;
            bool available = body.Available;
            bool confirmed = available && target >= 0 && body.BodyAt(new Vector2(0.5f, 0.5f));
            double now = Session.Now;

            var w = Session.Begin(NetMsg.Shot);
            w.U8(target < 0 ? (byte)255 : (byte)target);
            w.U8((byte)ev.WeaponId);
            w.U8((byte)Mathf.Clamp(pellets, 0, 255));
            w.Bool(available);
            w.Bool(confirmed);
            w.F64(now);
            Session.SendToHost(w, true);
        }

        private void OnLocalReload()
        {
            if (Phase != MatchPhase.Running) return;
            var w = Session.Begin(NetMsg.Reload);
            Session.SendToHost(w, true);
        }

        private void HostShot(int shooter, ref ByteReader r)
        {
            int target = r.U8();
            int weaponId = r.U8();
            int pellets = r.U8();
            bool available = r.Bool();
            bool confirmed = r.Bool();
            double shotTime = r.F64();
            double now = Session.Now;
            if (HostMatch == null) return;
            _answering = shotTime;
            // A claimed time from the future or from long ago is clamped; rewind stays ≤ 150 ms.
            shotTime = Math.Min(now, Math.Max(now - PoseHistory.MaxRewind, shotTime));

            var claim = new ShotClaim
            {
                ShooterId = shooter, TargetId = -1, WeaponId = weaponId, PelletsHit = pellets,
                BodyCheckAvailable = available, BodyConfirmed = confirmed,
            };
            if (target != 255 && _hostHistories.TryGetValue(shooter, out var sh) && _hostHistories.TryGetValue(target, out var th)
                && !FoeTags.IsStale(sh.Latest.Time, now) && !FoeTags.IsStale(th.Latest.Time, now))
            {
                var stats = WeaponCatalog.Get(weaponId);
                if (ShotResolver.Resolve(sh, th, shotTime, shotTime - RemotePlayer.InterpolationDelay, now, FloorY,
                        stats.MaxRange, available, out float dist))
                {
                    claim.TargetId = target;
                    claim.Distance = dist;
                }
            }
            if (HostMatch.ProcessShot(in claim, now, shotTime, out _) == ShotVerdict.TargetProtected)
            {
                var b = Session.Begin(NetMsg.Blocked);
                b.U8((byte)claim.TargetId);
                b.F64(_answering);
                Session.SendTo(shooter, b, true);
            }
            _answering = double.NaN;
        }

        /// <summary>Host: the shot it is deciding on, by the shooter's own time for it; NaN for a turret's.</summary>
        private double _answering = double.NaN;

        /// <summary>The host's word on one of this phone's shots is here.</summary>
        private void Answered(int victim, HitConfirmKind kind, double shot)
        {
            if (!Session.IsHost && !double.IsNaN(shot)) Waits.Add(Session.Now - shot);
            HitConfirmed?.Invoke(victim, kind);
        }

        // ------------------------------------------------------------------ host events

        private void OnHostKill(KillEvent k)
        {
            var w = Session.Begin(NetMsg.Kill);
            w.U8((byte)k.KillerId); w.U8((byte)k.VictimId); w.U8((byte)k.WeaponId);
            w.F32(k.Distance); w.U8((byte)k.AssistCount);
            Session.SendToAll(w, true);
            BroadcastSnapshot();
        }

        private void OnHostDamage(DamageReport d, int attacker)
        {
            var w = Session.Begin(NetMsg.Damage);
            w.U8((byte)attacker); w.U8((byte)d.VictimId); w.F32(d.HealthAfter); w.Bool(d.Killed); w.F64(_answering);
            Session.SendTo(d.VictimId, w, true);
            if (attacker >= 0 && attacker != d.VictimId) Session.SendTo(attacker, w, true);
        }

        private void OnHostEnded(MatchResult res)
        {
            BroadcastSnapshot();
            Session.MatchLocked = false;
        }

        private void BroadcastSnapshot()
        {
            if (HostMatch == null) return;
            var w = Session.Begin(NetMsg.Snapshot);
            w.U8((byte)HostMatch.Phase);
            w.U8((byte)Mode);
            w.F32((float)(Session.Now - HostMatch.StartTime));
            w.I16((short)HostMatch.TeamScore(Team.Alpha));
            w.I16((short)HostMatch.TeamScore(Team.Bravo));
            var res = HostMatch.Result;
            w.Bool(res.Draw); w.U8((byte)res.WinningTeam); w.U8(IdByte(res.WinningPlayerId)); w.U8(IdByte(res.MvpId));
            w.U8((byte)HostMatch.Players.Count);
            double now = Session.Now;
            for (int i = 0; i < HostMatch.Players.Count; i++)
            {
                var p = HostMatch.Players[i];
                w.U8((byte)p.Id);
                w.U8((byte)p.Team);
                w.U8(NetCodec.PackHealth(p.Health));
                w.U8((byte)p.Life);
                w.Bool(p.IsProtected(now));
                w.U16((ushort)p.Kills);
                w.U16((ushort)p.Deaths);
                w.I32(p.Score);
                w.U8((byte)p.WeaponId);
                w.U8((byte)(Mathf.Clamp01(_holds.TryGetValue(p.Id, out var hold) ? hold : 0f) * 255f));
                w.U8((byte)((p.EarnedStreakMask & 0x0F) | (p.HasOvercharge(now) ? 0x80 : 0)));
                w.U16((ushort)Math.Min(p.ShotsFired, ushort.MaxValue));
                w.U16((ushort)Math.Min(p.ShotsHit, ushort.MaxValue));
            }
            Session.SendToAll(w, true);

            if (_tracker != null && IsObjectiveMode)
            {
                // The host reads its own copy straight from the tracker; clients get the message.
                Objectives.Capture(HostMatch, _tracker, now);
                var o = Session.Begin(NetMsg.Objective);
                Objectives.Write(ref o);
                Session.SendToAll(o, false, except: Session.LocalPlayerId);
            }
        }

        /// <summary>Weapon for the next match (or the next life, if chosen while dead).</summary>
        public void SetLoadout(int weaponId)
        {
            if (!WeaponCatalog.IsValid(weaponId)) return;
            if (Session.IsHost) { HostLoadout(Session.LocalPlayerId, weaponId); return; }
            var w = Session.Begin(NetMsg.Loadout);
            w.U8((byte)weaponId);
            Session.SendToHost(w, true);
        }

        private void HostLoadout(int player, int weaponId)
        {
            if (!WeaponCatalog.IsValid(weaponId)) return;
            _loadouts[player] = weaponId;
            HostMatch?.SetLoadout(player, weaponId); // applies only in the lobby or while dead
        }

        /// <summary>Activates an earned killstreak (the host checks it was earned).</summary>
        public void UseStreak(Killstreak k)
        {
            if (Session.IsHost) { HostUseStreak(Session.LocalPlayerId, k); return; }
            var w = Session.Begin(NetMsg.UseStreak);
            w.U8((byte)k);
            Session.SendToHost(w, true);
        }

        private void HostUseStreak(int player, Killstreak k)
        {
            if (HostMatch == null) return;
            double now = Session.Now;
            if (!HostMatch.ActivateKillstreak(player, k, now)) return;
            V3 at = _feet.TryGetValue(player, out var f) ? f : new V3(0f, FloorY, 0f);
            if (k == Killstreak.SentryDrop)
            {
                if (_hostHistories.TryGetValue(player, out var h) && h.Count > 0) at = Sentry.PlaceFor(at, h.Latest.Forward);
                _sentries.Add(new Sentry(player, at, now));
            }
            var w = Session.Begin(NetMsg.Streak);
            w.U8((byte)player);
            w.U8((byte)k);
            w.Vec(at);
            Session.SendToAll(w, true);
            BroadcastSnapshot();
        }

        private static byte IdByte(int id) => id < 0 || id > 254 ? (byte)255 : (byte)id;

        /// <summary>The local player holds (or releases) the interact button: S&amp;D plant / defuse.</summary>
        public void SetInteract(bool held)
        {
            if (held == _localInteract) return;
            _localInteract = held;
            if (Session.IsHost) { _interact[Session.LocalPlayerId] = held; return; }
            var w = Session.Begin(NetMsg.Interact);
            w.Bool(held);
            Session.SendToHost(w, true);
        }

        // ------------------------------------------------------------------ receive

        private void OnMessage(int from, NetMsg msg, ref ByteReader r)
        {
            switch (msg)
            {
                case NetMsg.Pose:
                    ReadPoses(from, ref r);
                    break;
                case NetMsg.Shot when Session.IsHost:
                    HostShot(from, ref r);
                    break;
                case NetMsg.Reload when Session.IsHost:
                    HostMatch?.Reload(from, Session.Now);
                    break;
                case NetMsg.Setup:
                    Mode = (GameModeKind)r.U8();
                    BaseAlpha = SharedOrigin.ToVector3(r.Vec());
                    BaseBravo = SharedOrigin.ToVector3(r.Vec());
                    FloorY = r.F32();
                    StartsAt = r.F64();
                    Waits.Clear();
                    Layout = ObjectiveLayout.FromBases(SharedOrigin.ToV3(BaseAlpha), SharedOrigin.ToV3(BaseBravo));
                    Objectives.Mode = Mode;
                    Objectives.Round = 0; // no round yet: the last match's count must not read as a round change
                    Objectives.RoundStart = 0.0; // of another host's clock, if this is a new room
                    break;
                case NetMsg.Interact when Session.IsHost:
                    _interact[from] = r.Bool();
                    break;
                case NetMsg.Objective:
                    Objectives.Read(ref r);
                    break;
                case NetMsg.Loadout when Session.IsHost:
                    HostLoadout(from, r.U8());
                    break;
                case NetMsg.UseStreak when Session.IsHost:
                    HostUseStreak(from, (Killstreak)r.U8());
                    break;
                case NetMsg.Streak:
                {
                    int player = r.U8();
                    var kind = (Killstreak)r.U8();
                    var pos = SharedOrigin.ToVector3(r.Vec());
                    StreakUsed?.Invoke(player, kind, pos);
                    break;
                }
                case NetMsg.Snapshot:
                    ReadSnapshot(ref r);
                    break;
                case NetMsg.Kill:
                {
                    var k = new KillEvent { KillerId = r.U8(), VictimId = r.U8(), WeaponId = r.U8(), Distance = r.F32(), AssistCount = r.U8(), Time = Session.Now };
                    KillReported?.Invoke(k);
                    break;
                }
                case NetMsg.Damage:
                {
                    int attacker = r.U8(), victim = r.U8();
                    float hp = r.F32();
                    bool killed = r.Bool();
                    double shot = r.F64();
                    if (victim == Session.LocalPlayerId) LocalDamaged?.Invoke(attacker, hp);
                    if (attacker == Session.LocalPlayerId && victim != attacker)
                        Answered(victim, killed ? HitConfirmKind.Elimination : HitConfirmKind.Hit, shot);
                    break;
                }
                case NetMsg.Blocked when !Session.IsHost || from == Session.LocalPlayerId:
                    Answered(r.U8(), HitConfirmKind.Blocked, r.F64());
                    break;
            }
        }

        private void ReadPoses(int from, ref ByteReader r)
        {
            int n = r.U8();
            for (int i = 0; i < n; i++)
            {
                int id = r.U8();
                double t = r.F64();
                r.Pose(out var p, out var qx, out var qy, out var qz, out var qw);
                if (id == Session.LocalPlayerId) continue;
                // Clients may only send their own pose; the host relays everyone's.
                if (Session.IsHost && id != from) continue;
                var q = new Quaternion(qx, qy, qz, qw);
                if (Session.IsHost)
                {
                    // Trust the host clock, not the client's stamp, beyond a small allowance.
                    double now = Session.Now;
                    t = Math.Min(now, Math.Max(now - 0.25, t));
                    RecordHostPose(id, t, SharedOrigin.ToVector3(p), q);
                    if (HostMatch != null && HostMatch.Get(id) == null) LetIn(id, now);
                }
                else if (_remotes.TryGetValue(id, out var rp))
                {
                    rp.History.Add(new PoseSample { Time = t, Position = p, Forward = SharedOrigin.ToV3(q * Vector3.forward) });
                }
            }
        }

        private void ReadSnapshot(ref ByteReader r)
        {
            var phase = (MatchPhase)r.U8();
            Mode = (GameModeKind)r.U8();
            Elapsed = r.F32();
            ScoreAlpha = r.I16();
            ScoreBravo = r.I16();
            var res = new MatchResult { Draw = r.Bool(), WinningTeam = (Team)r.U8(), WinningPlayerId = r.U8(), MvpId = r.U8() };
            int n = r.U8();
            for (int i = 0; i < n; i++)
            {
                var v = new NetPlayerView
                {
                    Id = r.U8(), Team = (Team)r.U8(), Health = r.U8(), Life = (LifeState)r.U8(), Protected = r.Bool(),
                    Kills = r.U16(), Deaths = r.U16(), Score = r.I32(), WeaponId = r.U8(), Hold = r.U8() / 255f,
                };
                int streaks = r.U8();
                v.StreakMask = streaks & 0x0F;
                v.Overcharged = (streaks & 0x80) != 0;
                v.ShotsFired = r.U16();
                v.ShotsHit = r.U16();
                _views[v.Id] = v;
            }
            if (phase != Phase)
            {
                Phase = phase;
                PhaseChanged?.Invoke(phase);
                if (phase == MatchPhase.Ended) MatchEnded?.Invoke(res);
            }
        }
    }
}

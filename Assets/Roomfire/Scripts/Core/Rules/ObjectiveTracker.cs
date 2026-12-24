using System;
using System.Collections.Generic;

namespace Roomfire.Core
{
    /// <summary>Where objectives are in shared-origin space (floor positions). Set up by the host.</summary>
    public sealed class ObjectiveLayout
    {
        public const float BaseRadius = 1f;
        public const float ZoneRadius = 1.25f;
        public const float FlagRadius = 0.8f;
        public const float TagRadius = 0.6f;
        public const float SiteRadius = 1.2f;

        public V3 AlphaBase, BravoBase;
        public V3[] Zones = new V3[0];
        private V3[] _nearAlpha = new V3[0], _nearBravo = new V3[0];
        /// <summary>The radius of each zone and site: smaller than the full one where the bases stand under 4 m apart.</summary>
        public float ZoneSize = ZoneRadius, SiteSize = SiteRadius;

        public V3 BaseOf(Team t) => t == Team.Bravo ? BravoBase : AlphaBase;

        /// <summary>The two bomb sites of a round, near the ring of whoever defends them: A on the attackers' left, B on their right.</summary>
        public V3[] SitesFor(Team attacking) => attacking == Team.Bravo ? _nearAlpha : _nearBravo;

        /// <summary>
        /// Objectives derived from the two bases (decision 31): domination zones at 1/6, 1/2 and 5/6
        /// of the base line, flags at the bases, bomb sites a quarter of it before the defenders' base, offset sideways.
        /// In a small room they shrink, so nobody stands in the middle of one and inside the next.
        /// </summary>
        public static ObjectiveLayout FromBases(V3 alpha, V3 bravo)
        {
            var l = new ObjectiveLayout { AlphaBase = alpha, BravoBase = bravo };
            V3 d = bravo - alpha;
            var side = new V3(-d.Z, 0f, d.X);
            float sl = side.Length;
            side = sl > 1e-4f ? side * (1f / sl) : new V3(1f, 0f, 0f);
            l.Zones = new[] { V3.Lerp(alpha, bravo, 1f / 6f), V3.Lerp(alpha, bravo, 0.5f), V3.Lerp(alpha, bravo, 5f / 6f) };
            l.ZoneSize = Math.Min(ZoneRadius, d.Length * 0.3125f);
            float spread = Math.Min(1.5f, d.Length * 0.3f);
            l.SiteSize = Math.Min(SiteRadius, spread);
            V3 b = V3.Lerp(alpha, bravo, 0.75f), a = V3.Lerp(alpha, bravo, 0.25f);
            l._nearBravo = new[] { b + side * spread, b - side * spread };
            l._nearAlpha = new[] { a - side * spread, a + side * spread };
            return l;
        }
    }

    /// <summary>A player's floor position and whether they hold the interact button this tick.</summary>
    public struct ObjectivePlayer
    {
        public int Id;
        public V3 Feet;
        public bool Interact;
    }

    public enum FlagState : byte { AtBase, Carried, Dropped }

    /// <summary>
    /// Host-side objective logic from player positions (engine-free, tested): walk-back respawn,
    /// domination capture, CTF flags, Kill Confirmed tags and S&amp;D plant/defuse holds. Feeds the
    /// results into <see cref="Match"/>, which stays the single authority for score and life.
    /// </summary>
    public sealed class ObjectiveTracker
    {
        public const double CaptureSeconds = 5;
        public const double FlagAutoReturnSeconds = 15;
        public const double PlantSeconds = 4;
        public const double DefuseSeconds = 6;

        private readonly Match _m;
        private readonly Dictionary<int, V3> _lastFeet = new Dictionary<int, V3>(8);
        private readonly List<int> _capturers = new List<int>(8);

        public ObjectiveLayout Layout { get; private set; }

        // Domination
        public readonly float[] ZoneProgress = new float[3];   // 0..1 toward ZoneClaimant
        public readonly Team[] ZoneClaimant = new Team[3];

        // CTF, indexed by Team (1 = Alpha flag, 2 = Bravo flag)
        public readonly FlagState[] Flag = new FlagState[3];
        public readonly int[] FlagCarrier = { -1, -1, -1 };
        public readonly V3[] FlagPos = new V3[3];
        private readonly double[] _flagDroppedAt = new double[3];

        // Kill Confirmed
        public readonly Dictionary<int, V3> TagPos = new Dictionary<int, V3>(16);

        // S&D
        /// <summary>The site where the bomb is being planted, or stands; it stays through the seconds after a round it stood in.</summary>
        public int PlantSite = -1;
        public float PlantProgress, DefuseProgress;
        private int _planter = -1, _defuser = -1;
        private double _holdStart;

        /// <summary>Respawn hold progress per player (0..1), for the HUD.</summary>
        public readonly Dictionary<int, float> RespawnProgress = new Dictionary<int, float>(8);

        public event Action<int, Team> ZoneCaptured;
        public event Action<Team, int> FlagTaken;      // flag team, carrier
        public event Action<Team> FlagReturned;
        public event Action<Team, int> FlagCapturedBy; // flag team, carrier

        public ObjectiveTracker(Match match, ObjectiveLayout layout)
        {
            _m = match;
            SetLayout(layout);
            _m.TagDropped += OnTagDropped;
        }

        public void SetLayout(ObjectiveLayout layout)
        {
            Layout = layout;
            for (int t = 1; t <= 2; t++)
            {
                Flag[t] = FlagState.AtBase;
                FlagCarrier[t] = -1;
                FlagPos[t] = layout.BaseOf((Team)t);
            }
            Array.Clear(ZoneProgress, 0, ZoneProgress.Length);
            Array.Clear(ZoneClaimant, 0, ZoneClaimant.Length);
            TagPos.Clear();
            PlantSite = -1;
            PlantProgress = DefuseProgress = 0f;
            _planter = _defuser = -1;
        }

        public void Tick(double now, double dt, IReadOnlyList<ObjectivePlayer> players)
        {
            for (int i = 0; i < players.Count; i++) _lastFeet[players[i].Id] = players[i].Feet;

            Respawns(now, players);
            if (_m.Phase == MatchPhase.RoundOver) _m.EverybodyBack = AllBack(players);
            if (!_m.IsLive(now))
            {
                if (_m.Phase == MatchPhase.Running) PlantSite = -1; // counting down: the last round's bomb is gone
                return;
            }
            switch (_m.Rules.Mode)
            {
                case GameModeKind.Domination: Domination(dt, players); break;
                case GameModeKind.CaptureTheFlag: Ctf(now, players); break;
                case GameModeKind.KillConfirmed: Tags(now, players); break;
                case GameModeKind.SearchAndDestroy: Bomb(now, players); break;
            }
        }

        private void Respawns(double now, IReadOnlyList<ObjectivePlayer> players)
        {
            for (int i = 0; i < players.Count; i++)
            {
                var p = _m.Get(players[i].Id);
                if (p == null) continue;
                bool inside;
                if (_m.Rules.Teams) inside = Within(players[i].Feet, Layout.BaseOf(p.Team), ObjectiveLayout.BaseRadius);
                else inside = Within(players[i].Feet, Layout.AlphaBase, ObjectiveLayout.BaseRadius) || Within(players[i].Feet, Layout.BravoBase, ObjectiveLayout.BaseRadius);
                RespawnProgress[p.Id] = _m.UpdateBasePresence(p.Id, inside, now);
            }
        }

        /// <summary>Everybody whose phone says where they are stands in their own ring; one that has lost the room holds up nobody.</summary>
        private bool AllBack(IReadOnlyList<ObjectivePlayer> players)
        {
            for (int i = 0; i < players.Count; i++)
            {
                var p = _m.Get(players[i].Id);
                if (p != null && !Within(players[i].Feet, Layout.BaseOf(p.Team), ObjectiveLayout.BaseRadius)) return false;
            }
            return players.Count > 0;
        }

        private void Domination(double dt, IReadOnlyList<ObjectivePlayer> players)
        {
            int zones = Math.Min(Layout.Zones.Length, ZoneProgress.Length);
            for (int z = 0; z < zones; z++)
            {
                int alpha = 0, bravo = 0;
                _capturers.Clear();
                for (int i = 0; i < players.Count; i++)
                {
                    var p = _m.Get(players[i].Id);
                    if (p == null || !p.IsAlive || !Within(players[i].Feet, Layout.Zones[z], Layout.ZoneSize)) continue;
                    if (p.Team == Team.Alpha) alpha++; else if (p.Team == Team.Bravo) bravo++;
                    _capturers.Add(p.Id);
                }
                if (alpha > 0 && bravo > 0) continue; // contested: frozen
                if (alpha == 0 && bravo == 0) // left alone: what was begun runs back
                {
                    ZoneProgress[z] = (float)Math.Max(0.0, ZoneProgress[z] - dt / CaptureSeconds);
                    continue;
                }
                Team team = alpha > 0 ? Team.Alpha : Team.Bravo;
                if (_m.ZoneOwner(z) == team) { ZoneProgress[z] = 0f; continue; }
                if (ZoneClaimant[z] != team) { ZoneClaimant[z] = team; ZoneProgress[z] = 0f; }
                int n = Math.Max(alpha, bravo);
                double rate = (n >= 2 ? 1.5 : 1.0) / CaptureSeconds;
                ZoneProgress[z] = (float)Math.Min(1.0, ZoneProgress[z] + rate * dt);
                if (ZoneProgress[z] >= 1f)
                {
                    _m.CaptureZone(z, team, _capturers);
                    ZoneProgress[z] = 0f;
                    ZoneCaptured?.Invoke(z, team);
                }
            }
        }

        private void Ctf(double now, IReadOnlyList<ObjectivePlayer> players)
        {
            for (int t = 1; t <= 2; t++)
            {
                var flagTeam = (Team)t;
                if (Flag[t] == FlagState.Carried)
                {
                    var carrier = _m.Get(FlagCarrier[t]);
                    if (carrier == null || !carrier.IsAlive)
                    {
                        Flag[t] = FlagState.Dropped;
                        _flagDroppedAt[t] = now;
                        if (FlagCarrier[t] >= 0 && _lastFeet.TryGetValue(FlagCarrier[t], out var at)) FlagPos[t] = at;
                        FlagCarrier[t] = -1;
                    }
                    else
                    {
                        FlagPos[t] = _lastFeet.TryGetValue(carrier.Id, out var f) ? f : FlagPos[t];
                        // Capture: carrier home, and their own flag is at home.
                        int own = (int)carrier.Team;
                        if (Flag[own] == FlagState.AtBase && Within(FlagPos[t], Layout.BaseOf(carrier.Team), ObjectiveLayout.FlagRadius + ObjectiveLayout.BaseRadius * 0.5f))
                        {
                            _m.FlagCaptured(carrier.Id, now);
                            FlagCapturedBy?.Invoke(flagTeam, carrier.Id);
                            ResetFlag(t);
                        }
                    }
                    continue;
                }

                if (Flag[t] == FlagState.Dropped && now - _flagDroppedAt[t] >= FlagAutoReturnSeconds)
                {
                    ResetFlag(t);
                    FlagReturned?.Invoke(flagTeam);
                    continue;
                }

                for (int i = 0; i < players.Count; i++)
                {
                    var p = _m.Get(players[i].Id);
                    if (p == null || !p.IsAlive || !Within(players[i].Feet, FlagPos[t], ObjectiveLayout.FlagRadius)) continue;
                    if (p.Team != flagTeam)
                    {
                        Flag[t] = FlagState.Carried;
                        FlagCarrier[t] = p.Id;
                        FlagTaken?.Invoke(flagTeam, p.Id);
                        break;
                    }
                    if (Flag[t] == FlagState.Dropped)
                    {
                        ResetFlag(t);
                        FlagReturned?.Invoke(flagTeam);
                        break;
                    }
                }
            }
        }

        private void ResetFlag(int t)
        {
            Flag[t] = FlagState.AtBase;
            FlagCarrier[t] = -1;
            FlagPos[t] = Layout.BaseOf((Team)t);
        }

        private void OnTagDropped(DogTag tag)
        {
            if (_lastFeet.TryGetValue(tag.VictimId, out var at)) TagPos[tag.Id] = at;
        }

        private readonly List<int> _tagIds = new List<int>(16);

        private void Tags(double now, IReadOnlyList<ObjectivePlayer> players)
        {
            if (TagPos.Count == 0) return;
            _tagIds.Clear();
            foreach (var kv in TagPos) _tagIds.Add(kv.Key);
            for (int k = 0; k < _tagIds.Count; k++)
            {
                int id = _tagIds[k];
                var pos = TagPos[id];
                for (int i = 0; i < players.Count; i++)
                {
                    if (!Within(players[i].Feet, pos, ObjectiveLayout.TagRadius)) continue;
                    if (_m.CollectTag(players[i].Id, id, now)) { TagPos.Remove(id); break; }
                }
            }
        }

        private void Bomb(double now, IReadOnlyList<ObjectivePlayer> players)
        {
            var sites = Layout.SitesFor(_m.AttackingTeam);
            if (!_m.BombPlanted)
            {
                DefuseProgress = 0f;
                _defuser = -1;
                int site = -1, planter = -1;
                for (int i = 0; i < players.Count && planter < 0; i++)
                {
                    var p = _m.Get(players[i].Id);
                    if (p == null || !p.IsAlive || p.Team != _m.AttackingTeam || !players[i].Interact) continue;
                    for (int s = 0; s < sites.Length; s++)
                        if (Within(players[i].Feet, sites[s], Layout.SiteSize)) { site = s; planter = p.Id; break; }
                }
                PlantSite = site;
                if (planter < 0) { _planter = -1; PlantProgress = 0f; return; }
                if (planter != _planter) { _planter = planter; _holdStart = now; }
                PlantProgress = (float)Math.Min(1.0, (now - _holdStart) / PlantSeconds);
                if (PlantProgress >= 1f && _m.PlantBomb(planter, now))
                {
                    PlantProgress = 0f;
                    _planter = -1;
                }
                return;
            }

            int defuser = -1;
            for (int i = 0; i < players.Count; i++)
            {
                var p = _m.Get(players[i].Id);
                if (p == null || !p.IsAlive || p.Team == _m.AttackingTeam || !players[i].Interact) continue;
                if (PlantSite >= 0 && Within(players[i].Feet, sites[PlantSite], Layout.SiteSize)) { defuser = p.Id; break; }
            }
            if (defuser < 0) { _defuser = -1; DefuseProgress = 0f; return; }
            if (defuser != _defuser) { _defuser = defuser; _holdStart = now; }
            DefuseProgress = (float)Math.Min(1.0, (now - _holdStart) / DefuseSeconds);
            if (DefuseProgress >= 1f && _m.DefuseBomb(defuser, now))
            {
                DefuseProgress = 0f;
                _defuser = -1;
                PlantSite = -1;
            }
        }

        /// <summary>A round of S&amp;D is over: nobody holds anything any more. A bomb that stands stays where it is until the next.</summary>
        public void ResetRound()
        {
            if (!_m.BombPlanted) PlantSite = -1;
            PlantProgress = DefuseProgress = 0f;
            _planter = _defuser = -1;
        }

        private static bool Within(V3 a, V3 b, float r)
        {
            float dx = a.X - b.X, dz = a.Z - b.Z;
            return dx * dx + dz * dz <= r * r;
        }
    }
}

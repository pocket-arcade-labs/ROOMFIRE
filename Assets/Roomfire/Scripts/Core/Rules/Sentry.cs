using System.Collections.Generic;

namespace Roomfire.Core
{
    /// <summary>
    /// Sentry Drop killstreak (host only, engine-free): a turret on the floor where its owner stood.
    /// It fires at the nearest living, unprotected enemy in range a few times a second through
    /// <see cref="Match.ApplyExternalDamage"/>, and expires after <see cref="Killstreaks.SentrySeconds"/>.
    /// The room has no known walls, so range is short and damage low: it guards a spot, it does not hunt.
    /// </summary>
    public sealed class Sentry
    {
        public const float Range = 5f;
        public const double ShotInterval = 0.4;
        public const float Damage = 12f;

        public int OwnerId;
        public V3 Position;
        public double Until;
        public int LastTarget = -1;
        private double _nextShot;

        public Sentry(int ownerId, V3 position, double now)
        {
            OwnerId = ownerId;
            Position = position;
            Until = now + Killstreaks.SentrySeconds;
            _nextShot = now + 1.0; // a second to deploy
        }

        public bool Expired(double now) => now >= Until;

        /// <summary>
        /// Fires if a shot is due. <paramref name="feet"/> maps player id to floor position.
        /// Returns the damage report (VictimId -1 when nothing was hit).
        /// </summary>
        public DamageReport Tick(Match match, IReadOnlyDictionary<int, V3> feet, double now)
        {
            var none = new DamageReport { VictimId = -1 };
            if (now < _nextShot || Expired(now)) return none;
            var owner = match.Get(OwnerId);
            if (owner == null) { Until = now; return none; }

            int best = -1;
            float bestD = Range * Range;
            var players = match.Players;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p.Id == OwnerId || !p.IsAlive || p.IsProtected(now)) continue;
                if (match.Rules.Teams && p.Team == owner.Team) continue;
                if (!feet.TryGetValue(p.Id, out var f)) continue;
                float dx = f.X - Position.X, dz = f.Z - Position.Z, d = dx * dx + dz * dz;
                if (d < bestD) { bestD = d; best = p.Id; }
            }
            LastTarget = best;
            if (best < 0) return none;
            _nextShot = now + ShotInterval;
            return match.ApplyExternalDamage(OwnerId, best, Damage, now);
        }
    }
}

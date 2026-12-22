using System.Collections.Generic;

namespace Roomfire.Core
{
    /// <summary>
    /// Sentry Drop killstreak (host only, engine-free): a turret on the floor just ahead of its owner.
    /// It fires at the nearest living, unprotected enemy in range a few times a second through
    /// <see cref="Match.ApplyExternalDamage"/>, and expires after <see cref="Killstreaks.SentrySeconds"/>.
    /// The room has no known walls, so range is short and damage low: it guards a spot, it does not hunt.
    /// </summary>
    public sealed class Sentry
    {
        public const float Range = 5f;
        public const double ShotInterval = 0.4;
        public const float Damage = 12f;
        /// <summary>From the call to its first shot: it comes down, stands and brings its gun to bear.</summary>
        public const double DeploySeconds = 1.0;
        /// <summary>How far ahead of its owner it comes down (m); at their feet they would stand in it.</summary>
        public const float DropAhead = 0.8f;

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
            _nextShot = now + DeploySeconds;
        }

        /// <summary>Where it comes down for a player standing at <paramref name="feet"/> who looks along <paramref name="forward"/>.</summary>
        public static V3 PlaceFor(V3 feet, V3 forward)
        {
            float l = new V3(forward.X, 0f, forward.Z).Length;
            return l < 0.05f ? feet : new V3(feet.X + forward.X / l * DropAhead, feet.Y, feet.Z + forward.Z / l * DropAhead);
        }

        /// <summary>
        /// Whether somebody at <paramref name="feet"/> is nearer than the best so far, over the floor. One measure
        /// for the host, who decides who is hit, and for the phones, which show whom the turret looks at.
        /// </summary>
        public static bool Nearer(V3 sentry, V3 feet, ref float bestSquared)
        {
            float dx = feet.X - sentry.X, dz = feet.Z - sentry.Z, d = dx * dx + dz * dz;
            if (d >= bestSquared) return false;
            bestSquared = d;
            return true;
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
                if (Nearer(Position, f, ref bestD)) best = p.Id;
            }
            LastTarget = best;
            if (best < 0) return none;
            _nextShot = now + ShotInterval;
            return match.ApplyExternalDamage(OwnerId, best, Damage, now);
        }
    }
}

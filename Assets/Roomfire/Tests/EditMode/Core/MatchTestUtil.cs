using Roomfire.Core;

namespace Roomfire.Tests
{
    internal static class MatchTestUtil
    {
        /// <summary>Time just past spawn protection after a start at t = 0.</summary>
        public const double AfterProtection = 3.5;

        public static Match NewMatch(GameModeKind mode, int players)
        {
            var m = new Match(MatchRules.For(mode));
            for (int i = 1; i <= players; i++)
                m.AddPlayer(i, i % 2 == 1 ? Team.Alpha : Team.Bravo);
            m.Start(0);
            return m;
        }

        public static ShotClaim Shot(Match m, int shooter, int target, float distance = 2f)
        {
            var w = m.Get(shooter).WeaponId;
            return new ShotClaim
            {
                ShooterId = shooter,
                TargetId = target,
                WeaponId = w,
                Distance = distance,
                PelletsHit = WeaponCatalog.Get(w).Pellets,
                BodyCheckAvailable = true,
                BodyConfirmed = true,
            };
        }

        /// <summary>Shoots until the target dies. Returns the time after the last shot.</summary>
        public static double Kill(Match m, int shooter, int target, double t, float distance = 2f)
        {
            int guard = 0;
            while (m.Get(target).IsAlive && guard++ < 200)
            {
                var sp = m.Get(shooter);
                if (sp.AmmoInMag == 0)
                {
                    m.Reload(shooter, t);
                    t += WeaponCatalog.Get(sp.WeaponId).ReloadSeconds + 0.01;
                }
                var c = Shot(m, shooter, target, distance);
                m.ProcessShot(c, t, out _);
                t += WeaponCatalog.Get(sp.WeaponId).SecondsBetweenShots + 0.001;
            }
            return t;
        }

        /// <summary>Walks a dead player back to base and holds until they respawn.</summary>
        public static double Respawn(Match m, int id, double t)
        {
            t += m.Rules.KillCamSeconds + 0.01;
            m.UpdateBasePresence(id, true, t);
            t += m.Rules.RespawnHoldSeconds + 0.01;
            m.UpdateBasePresence(id, true, t);
            return t;
        }
    }
}

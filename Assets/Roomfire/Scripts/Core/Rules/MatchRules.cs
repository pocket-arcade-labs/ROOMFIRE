namespace Roomfire.Core
{
    /// <summary>Tunable rules for one match. Defaults come from spec §5.4–5.5.</summary>
    public sealed class MatchRules
    {
        public GameModeKind Mode;
        public bool Teams;
        public bool RespawnEnabled = true;
        public bool FriendlyFire;
        public bool KillstreaksEnabled = true;

        /// <summary>Score that ends the match (team score, or a player's kills in FFA). 0 = none.</summary>
        public int ScoreLimit;
        /// <summary>Match length in seconds. 0 = none.</summary>
        public double TimeLimitSeconds = 600;

        public float MaxHealth = 100f;
        public double KillCamSeconds = 3;
        public double RespawnHoldSeconds = 3;
        public double SpawnProtectionSeconds = 3;
        public double AssistWindowSeconds = 10;
        public float AssistMinDamage = 20f;
        public double RegenDelaySeconds = 4;
        public float RegenPerSecond = 20f;

        /// <summary>
        /// The host keeps each shooter on the weapon's own schedule, one shot interval after the
        /// previous one was due, so a sustained rate above the weapon's is always refused. The
        /// schedule runs on the time the shooter fired, not on arrival, so network jitter cancels
        /// out while the delay stays under <see cref="PoseHistory.MaxRewind"/>. A shot may still be
        /// early against that schedule by (1 - this) of the interval plus
        /// <see cref="FireRateSlackSeconds"/>: the phone fires on the first frame after a shot is
        /// due, and frames, clock-sync error and delays over the rewind limit add jitter.
        /// </summary>
        public double FireRateTolerance = 0.75;
        /// <summary>Seconds added to the early-arrival allowance of <see cref="FireRateTolerance"/>.</summary>
        public double FireRateSlackSeconds = 0.05;
        /// <summary>
        /// Seconds before its end that the host counts a reload as done. The client sends the reload
        /// when it starts and its first shot when it ends; both cross the network, so without this
        /// the shot is refused whenever it travels faster than the reload message did.
        /// </summary>
        public double ReloadToleranceSeconds = 0.15;

        // Domination
        public int DominationZones = 3;
        public double DominationPointsPerZonePerSecond = 1;

        // Search & Destroy
        public int RoundsToWin = 4; // best of 7
        public double BombFuseSeconds = 40;
        public double RoundTimeSeconds = 120;

        public static MatchRules For(GameModeKind mode)
        {
            var r = new MatchRules { Mode = mode };
            switch (mode)
            {
                case GameModeKind.TeamDeathmatch:
                    r.Teams = true; r.ScoreLimit = 30; break;
                case GameModeKind.FreeForAll:
                    r.Teams = false; r.ScoreLimit = 15; break;
                case GameModeKind.Domination:
                    r.Teams = true; r.ScoreLimit = 200; break;
                case GameModeKind.CaptureTheFlag:
                    r.Teams = true; r.ScoreLimit = 3; break;
                case GameModeKind.KillConfirmed:
                    r.Teams = true; r.ScoreLimit = 30; break;
                case GameModeKind.SearchAndDestroy:
                    r.Teams = true; r.RespawnEnabled = false; r.ScoreLimit = 4; r.TimeLimitSeconds = 0;
                    r.KillstreaksEnabled = false; break;
                case GameModeKind.GunGame:
                    r.Teams = false; r.ScoreLimit = WeaponCatalog.GunGameLadder.Length; r.KillstreaksEnabled = false; break;
            }
            return r;
        }
    }
}

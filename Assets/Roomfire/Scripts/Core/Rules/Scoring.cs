using System;
using System.Collections.Generic;

namespace Roomfire.Core
{
    /// <summary>Score values from spec §6.</summary>
    public static class Scoring
    {
        public const int Kill = 100;
        public const int Assist = 50;
        public const int Capture = 200;
        public const int ConfirmTag = 50;
        public const int DenyTag = 25;

        /// <summary>K/D as displayed: kills when deaths are 0, otherwise kills / deaths.</summary>
        public static float KillDeathRatio(int kills, int deaths)
        {
            if (deaths <= 0) return kills;
            return (float)kills / deaths;
        }

        /// <summary>K/D rounded to two decimals for display, e.g. "1.67".</summary>
        public static string FormatKd(int kills, int deaths)
        {
            return KillDeathRatio(kills, deaths).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// MVP = highest score; ties: most kills, then fewest deaths, then earliest join.
        /// Returns -1 when nobody scored.
        /// </summary>
        public static int SelectMvp(IReadOnlyList<PlayerState> players)
        {
            PlayerState best = null;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (best == null || CompareForMvp(p, best) < 0) best = p;
            }
            return best == null || best.Score <= 0 ? -1 : best.Id;
        }

        /// <summary>Negative when <paramref name="a"/> ranks above <paramref name="b"/>.</summary>
        public static int CompareForMvp(PlayerState a, PlayerState b)
        {
            int c = b.Score.CompareTo(a.Score);
            if (c != 0) return c;
            c = b.Kills.CompareTo(a.Kills);
            if (c != 0) return c;
            c = a.Deaths.CompareTo(b.Deaths);
            if (c != 0) return c;
            return a.JoinOrder.CompareTo(b.JoinOrder);
        }
    }

    /// <summary>XP and levels from spec §6.</summary>
    public static class Progression
    {
        public const int WinBonus = 500;
        public const int CompletionBonus = 100;
        public const int MaxLevel = 50;

        public static int MatchXp(int matchScore, bool won, bool completed)
        {
            int xp = Math.Max(0, matchScore);
            if (completed) xp += CompletionBonus;
            if (won && completed) xp += WinBonus;
            return xp;
        }

        /// <summary>
        /// A run of Defend the Room by the rule of a match: its score and the bonus for playing it out. It can't be
        /// won, and whoever falls without having shot a drone has not played.
        /// </summary>
        public static int RunXp(int score, int kills) => kills > 0 ? MatchXp(score, false, true) : 0;

        /// <summary>XP needed to go from <paramref name="level"/> to level + 1.</summary>
        public static int XpToAdvance(int level)
        {
            if (level < 1) level = 1;
            return 1000 + 250 * (level - 1);
        }

        /// <summary>Level reached with <paramref name="totalXp"/> lifetime XP (level 1 at 0 XP).</summary>
        public static int LevelForXp(long totalXp, out long xpIntoLevel)
        {
            int level = 1;
            long remaining = Math.Max(0L, totalXp);
            while (level < MaxLevel)
            {
                int need = XpToAdvance(level);
                if (remaining < need) break;
                remaining -= need;
                level++;
            }
            xpIntoLevel = remaining;
            return level;
        }

        public static int LevelForXp(long totalXp) => LevelForXp(totalXp, out _);
    }

    public static class Killstreaks
    {
        public const int RoomScanKills = 3;
        public const int OverchargeKills = 5;
        public const int SentryDropKills = 7;

        public const float RoomScanSeconds = 6f;
        public const float OverchargeSeconds = 10f;
        public const float OverchargeDamageMultiplier = 1.25f;
        public const float SentrySeconds = 30f;

        /// <summary>Reward earned when the streak reaches exactly <paramref name="streak"/> kills.</summary>
        public static Killstreak RewardAt(int streak)
        {
            switch (streak)
            {
                case RoomScanKills: return Killstreak.RoomScan;
                case OverchargeKills: return Killstreak.Overcharge;
                case SentryDropKills: return Killstreak.SentryDrop;
                default: return Killstreak.None;
            }
        }
    }
}

using System.Globalization;
using Roomfire.Core;
using UnityEngine;

namespace Roomfire
{
    /// <summary>The player's XP, kept on this phone: what a match or a solo run earned goes in, the level comes out (spec §6).</summary>
    public static class PlayerLevel
    {
        private const string Pref = "rf.xp";

        private static long Total => long.TryParse(PlayerPrefs.GetString(Pref, "0"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0L;

        /// <summary>The level now; <paramref name="share"/> is how much of the way to the next one is done (0 to 1).</summary>
        public static int Now(out float share)
        {
            int level = Progression.LevelForXp(Total, out long into);
            share = level >= Progression.MaxLevel ? 1f : (float)into / Progression.XpToAdvance(level);
            return level;
        }

        /// <summary>Adds what was earned. True when it brought the next level; <paramref name="line"/> is what the results say.</summary>
        public static bool Earn(int xp, out string line, out float share)
        {
            int before = Now(out _);
            PlayerPrefs.SetString(Pref, (Total + xp).ToString(CultureInfo.InvariantCulture));
            PlayerPrefs.Save();
            int after = Now(out share);
            line = "+" + xp + " XP   LEVEL " + after + (after > before ? "   LEVEL UP" : "");
            return after > before;
        }
    }
}

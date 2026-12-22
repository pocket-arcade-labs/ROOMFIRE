namespace Roomfire.Core
{
    /// <summary>
    /// Whom a player who is out for the round watches (spec §5.5): a teammate still in play, one after the
    /// other. The players in play are the bits of a mask, bit n for player n.
    /// </summary>
    public static class Watching
    {
        public const int Nobody = -1;

        /// <summary><paramref name="current"/> while still in play, else the next one who is.</summary>
        public static int Keep(int inPlay, int current) =>
            current >= 0 && current < 32 && (inPlay & (1 << current)) != 0 ? current : Next(inPlay, current);

        /// <summary>The next player in play after <paramref name="current"/>, going round; <see cref="Nobody"/> when none is.</summary>
        public static int Next(int inPlay, int current)
        {
            for (int i = 1; i <= 32; i++)
            {
                int id = (current + i) & 31;
                if ((inPlay & (1 << id)) != 0) return id;
            }
            return Nobody;
        }

        /// <summary>There is another one to go on to.</summary>
        public static bool Several(int inPlay) => (inPlay & (inPlay - 1)) != 0;
    }
}

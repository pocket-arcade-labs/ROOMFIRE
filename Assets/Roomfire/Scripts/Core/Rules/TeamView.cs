namespace Roomfire.Core
{
    /// <summary>How a team looks to one viewer: their own side, the other side, or neither.</summary>
    public enum Allegiance : byte
    {
        /// <summary>No team colour: free-for-all, no team yet, or a viewer without a team.</summary>
        Neutral = 0,
        /// <summary>The viewer's own team.</summary>
        Ally = 1,
        /// <summary>The team the viewer plays against.</summary>
        Enemy = 2,
    }

    /// <summary>
    /// Viewer-relative team colour, engine-free so it is unit tested. Every phone draws its own side
    /// in the ally colour and the other side in the enemy colour, while the spoken team names stay
    /// ALPHA and BRAVO on every plate, so friends looking at each other's screens still agree on
    /// which team is which.
    /// </summary>
    public static class TeamView
    {
        /// <summary>
        /// How <paramref name="team"/> looks to a viewer on <paramref name="viewer"/>. Neutral when
        /// either side has no team.
        /// </summary>
        public static Allegiance Of(Team team, Team viewer)
        {
            if (team == Team.None || viewer == Team.None) return Allegiance.Neutral;
            return team == viewer ? Allegiance.Ally : Allegiance.Enemy;
        }

        /// <summary>
        /// The team whose score plate sits first (left): the viewer's own, so "your side on the left"
        /// holds without colour. Alpha when the viewer has no team.
        /// </summary>
        public static Team FirstPlate(Team viewer) => viewer == Team.Bravo ? Team.Bravo : Team.Alpha;
    }
}

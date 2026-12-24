namespace Roomfire.Core
{
    /// <summary>A place on the floor of the room where a player is wanted, in shared coordinates.</summary>
    public struct Goal
    {
        /// <summary>The same for the same thing in every frame (0 or more).</summary>
        public int Key;
        public V3 Pos;
        /// <summary>It cannot wait: the other side has it in hand.</summary>
        public bool Urgent;
    }

    /// <summary>
    /// Where a player of a match is wanted now, engine-free so it is unit tested: the few places that get a mark
    /// (<see cref="WayMark"/>) while the camera does not show them. A phone shows a small part of the room, and what
    /// a match is about stands on its floor: zones, flags, tags, bomb sites, and the ring to come back in. What asks
    /// nothing of the player has no mark, such as a zone their side holds in peace or the enemy flag on a
    /// teammate's back, and whoever stands in one of the places needs none at all.
    /// </summary>
    public static class Goals
    {
        /// <summary>Marks at once: more would say nothing.</summary>
        public const int Most = 3;
        /// <summary>Over the floor (m): the cloth of a flag, a player's tags, the middle of whoever carries a flag.</summary>
        public const float Height = 0.9f;
        /// <summary>Keys of the two bases, clear of zones, sites, flags and the ids of tags (16 bits).</summary>
        private const int BaseKey = 1 << 16;

        /// <summary>Writes the places into <paramref name="into"/> (<see cref="Most"/> long) and says how many.</summary>
        public static int For(ObjectiveState o, ObjectiveLayout l, int id, Team team, LifeState life, V3 feet, Goal[] into)
        {
            int n = 0;
            if (life == LifeState.WalkingBack)
            {
                // Back in one's own ring, or in either where there are no teams.
                for (int t = 1; t <= 2; t++)
                    if ((team == Team.None || team == (Team)t) && !Add(into, ref n, BaseKey + t, l.BaseOf((Team)t), ObjectiveLayout.BaseRadius, false, feet)) return 0;
                return n;
            }
            if (life != LifeState.Alive) return 0;

            switch (o.Mode)
            {
                case GameModeKind.Domination:
                    for (int z = 0; z < l.Zones.Length && z < o.ZoneOwner.Length; z++)
                    {
                        bool taken = o.ZoneProgress[z] > 0f && o.ZoneClaimant[z] != team && o.ZoneClaimant[z] != Team.None;
                        if (o.ZoneOwner[z] == team && !taken) continue;
                        if (!Add(into, ref n, z, l.Zones[z], l.ZoneSize, taken, feet)) return 0;
                    }
                    return n;

                case GameModeKind.CaptureTheFlag:
                {
                    int own = team == Team.Bravo ? 2 : 1, other = 3 - own;
                    // Without it at home no other flag counts, and a touch brings it back from the floor.
                    bool away = o.Flag[own] != FlagState.AtBase;
                    if (away && !Add(into, ref n, own, o.FlagPos[own], ObjectiveLayout.FlagRadius, true, feet)) return 0;
                    if (o.Flag[other] != FlagState.Carried)
                        return Add(into, ref n, other, o.FlagPos[other], ObjectiveLayout.FlagRadius, false, feet) ? n : 0;
                    if (!away && o.FlagCarrier[other] == id)
                        return Add(into, ref n, BaseKey + own, l.BaseOf(team), ObjectiveLayout.FlagRadius, false, feet) ? n : 0;
                    return n;
                }

                case GameModeKind.KillConfirmed:
                    for (int i = 0; i < o.Tags.Count; i++)
                    {
                        float far = Square(feet, o.Tags[i].Pos);
                        if (far <= ObjectiveLayout.TagRadius * ObjectiveLayout.TagRadius) return 0;
                        // The nearest few, the nearest first.
                        int at = n < Most ? n++ : Most;
                        while (at > 0 && Square(feet, into[at - 1].Pos) > far)
                        {
                            if (at < Most) into[at] = into[at - 1];
                            at--;
                        }
                        if (at < Most) into[at] = new Goal { Key = o.Tags[i].Id, Pos = o.Tags[i].Pos };
                    }
                    return n;

                case GameModeKind.SearchAndDestroy:
                    var sites = l.SitesFor(o.Attacking);
                    for (int s = 0; s < sites.Length; s++)
                    {
                        bool here = s == o.PlantSite;
                        if (o.Planted && !here) continue;
                        bool attacks = team == o.Attacking;
                        bool urgent = here && (o.Planted ? !attacks || o.DefuseProgress > 0f : !attacks && o.PlantProgress > 0f);
                        if (!Add(into, ref n, s, sites[s], l.SiteSize, urgent, feet)) return 0;
                    }
                    return n;
            }
            return 0;
        }

        /// <summary>False when the player stands in it.</summary>
        private static bool Add(Goal[] into, ref int n, int key, V3 pos, float radius, bool urgent, V3 feet)
        {
            if (Square(feet, pos) <= radius * radius) return false;
            if (n < Most) into[n++] = new Goal { Key = key, Pos = pos, Urgent = urgent };
            return true;
        }

        private static float Square(V3 a, V3 b)
        {
            float x = a.X - b.X, z = a.Z - b.Z;
            return x * x + z * z;
        }
    }
}

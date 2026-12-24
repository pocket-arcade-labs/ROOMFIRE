using System.Collections.Generic;

namespace Roomfire.Core
{
    /// <summary>
    /// What happened to the places of a match since the last look, as good or bad news for one side: a zone, a flag, a
    /// tag, the charge, a round. The line under the score says it, but nobody reads that while they run through a room,
    /// so their phone sounds it. Engine-free and unit tested. Every phone tells it from the state it draws, so nothing
    /// is sent for it. No allocation.
    /// </summary>
    public sealed class MatchNews
    {
        public const int Good = 1, Bad = -1, None = 0;
        /// <summary>A tag that goes while the player is this near was picked up by them (m): its own reach and a step.</summary>
        private const float PickedUp = ObjectiveLayout.TagRadius + 0.3f;

        private readonly Team[] _zones = new Team[3];
        private readonly FlagState[] _flags = new FlagState[3];
        private readonly List<TagView> _tags = new List<TagView>(ObjectiveState.MaxTags);
        private int _ours, _theirs;
        private bool _planted, _known;

        /// <summary>Whose the last point was since <see cref="Reset"/>: <see cref="Good"/>, <see cref="Bad"/>, or none yet. In Search and Destroy that is who won the round.</summary>
        public int Point { get; private set; }

        /// <summary>A match or a round begins: what is there at the next look is not news.</summary>
        public void Reset()
        {
            _known = false;
            Point = None;
        }

        /// <summary>
        /// Good or bad news for <paramref name="mine"/> since the last call, or none; <paramref name="feet"/> is where the
        /// player stands (shared space), null while they are out and can pick up nothing.
        /// </summary>
        public int Next(ObjectiveState o, int alpha, int bravo, Team mine, V3? feet)
        {
            int ours = mine == Team.Bravo ? bravo : alpha, theirs = mine == Team.Bravo ? alpha : bravo;
            bool good = false, bad = false;
            if (_known && mine != Team.None)
            {
                // Zones pay a point a second, which is not news; everywhere else a point is what a match is about.
                if (o.Mode != GameModeKind.Domination && (ours > _ours || theirs > _theirs))
                {
                    good = ours > _ours;
                    bad = !good;
                    Point = good ? Good : Bad;
                }
                switch (o.Mode)
                {
                    case GameModeKind.Domination:
                        for (int z = 0; z < _zones.Length; z++)
                        {
                            if (o.ZoneOwner[z] == _zones[z]) continue;
                            if (o.ZoneOwner[z] == mine) good = true;
                            else if (o.ZoneOwner[z] != Team.None || _zones[z] == mine) bad = true;
                        }
                        break;
                    case GameModeKind.CaptureTheFlag:
                        for (int t = 1; t <= 2; t++)
                        {
                            var was = _flags[t];
                            var now = o.Flag[t];
                            if (now == was || was == FlagState.Carried && now == FlagState.AtBase) continue; // brought home: the point says it
                            if ((now == FlagState.Carried) == ((Team)t == mine)) bad = true; // ours taken, or theirs lost again
                            else good = true;
                        }
                        break;
                    case GameModeKind.KillConfirmed:
                        // One of the others' is a point for whoever's side it was. One of their own side's is none: whoever picks it up hears it.
                        for (int i = 0; feet.HasValue && i < _tags.Count && !good; i++)
                            good = _tags[i].VictimTeam == mine && Gone(o, _tags[i].Id) && Near(_tags[i].Pos, feet.Value);
                        break;
                    case GameModeKind.SearchAndDestroy:
                        if (!o.Planted || _planted) break;
                        if (o.Attacking == mine) good = true;
                        else bad = true;
                        break;
                }
            }
            _known = mine != Team.None; // whoever comes in late has no side yet, and the scores are not told apart
            _ours = ours;
            _theirs = theirs;
            _planted = o.Planted;
            for (int z = 0; z < _zones.Length; z++) _zones[z] = o.ZoneOwner[z];
            for (int t = 1; t <= 2; t++) _flags[t] = o.Flag[t];
            _tags.Clear();
            for (int i = 0; i < o.Tags.Count; i++) _tags.Add(o.Tags[i]);
            return bad ? Bad : good ? Good : None;
        }

        private static bool Gone(ObjectiveState o, int id)
        {
            for (int i = 0; i < o.Tags.Count; i++)
                if (o.Tags[i].Id == id) return false;
            return true;
        }

        private static bool Near(V3 a, V3 b)
        {
            float dx = a.X - b.X, dz = a.Z - b.Z;
            return dx * dx + dz * dz <= PickedUp * PickedUp;
        }
    }
}

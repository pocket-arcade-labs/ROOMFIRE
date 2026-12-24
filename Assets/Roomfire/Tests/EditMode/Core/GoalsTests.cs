using System.Linq;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    /// <summary>Which places of a match get a mark while the camera does not show them.</summary>
    public class GoalsTests
    {
        private const int Me = 3, Mate = 4, Foe = 5;
        // Bases six metres apart: zones at 1, 3 and 5 m, sites 1.5 m to the sides of 4.5 m.
        private static readonly ObjectiveLayout Room = ObjectiveLayout.FromBases(new V3(0f, 0f, 0f), new V3(0f, 0f, 6f));
        private static readonly V3 Aside = new V3(-4f, 0f, 3f);
        private readonly Goal[] _into = new Goal[Goals.Most];

        /// <summary>The marks of a player on Alpha as "x,z" with a "!" where it cannot wait.</summary>
        private string For(ObjectiveState o, V3 feet, LifeState life = LifeState.Alive, Team team = Team.Alpha)
        {
            int n = Goals.For(o, Room, Me, team, life, feet, _into);
            Assert.That(_into.Take(n).Select(g => g.Key).Distinct().Count(), Is.EqualTo(n), "one key for each");
            return string.Join(" ", _into.Take(n).Select(g => Text(g)));
        }

        private static string Text(Goal g) =>
            g.Pos.X.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "," + g.Pos.Z.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + (g.Urgent ? "!" : "");

        [Test]
        public void Domination_MarksWhatIsNotOurs_AndWhatIsBeingTaken()
        {
            var o = new ObjectiveState { Mode = GameModeKind.Domination };
            Assert.That(For(o, Aside), Is.EqualTo("0,1 0,3 0,5"));
            o.ZoneOwner[0] = Team.Alpha;
            o.ZoneOwner[2] = Team.Bravo;
            Assert.That(For(o, Aside), Is.EqualTo("0,3 0,5"));
            o.ZoneClaimant[1] = Team.Alpha; // a teammate takes it
            o.ZoneProgress[1] = 0.4f;
            Assert.That(For(o, Aside), Is.EqualTo("0,3 0,5"));
            o.ZoneClaimant[0] = Team.Bravo;
            o.ZoneProgress[0] = 0.2f;
            Assert.That(For(o, Aside), Is.EqualTo("0,1! 0,3 0,5"));
            Assert.That(For(o, new V3(0.4f, 0f, 3.2f)), Is.Empty, "in a zone that is not ours yet");
        }

        [Test]
        public void Flags_MarkTheOneToTake_ThenTheWayHome_AndOursWhenItIsAway()
        {
            var o = new ObjectiveState { Mode = GameModeKind.CaptureTheFlag };
            o.FlagPos[2] = Room.BravoBase;
            Assert.That(For(o, Aside), Is.EqualTo("0,6"));
            o.Flag[2] = FlagState.Carried;
            o.FlagCarrier[2] = Mate;
            Assert.That(For(o, Aside), Is.Empty, "a teammate has it");
            o.FlagCarrier[2] = Me;
            Assert.That(For(o, Aside), Is.EqualTo("0,0"));
            o.Flag[1] = FlagState.Carried;
            o.FlagCarrier[1] = Foe;
            o.FlagPos[1] = new V3(2f, 0f, 4f);
            Assert.That(For(o, new V3(0f, 0f, 0.2f)), Is.EqualTo("2,4!"), "home with theirs, but ours is away");
            o.Flag[2] = FlagState.Dropped;
            o.FlagPos[2] = new V3(1f, 0f, 2f);
            Assert.That(For(o, Aside), Is.EqualTo("2,4! 1,2"));
        }

        [Test]
        public void Tags_MarkTheNearestThree()
        {
            var o = new ObjectiveState { Mode = GameModeKind.KillConfirmed };
            foreach (int z in new[] { 5, 2, 6, 1, 4 }) o.Tags.Add(new TagView { Id = 10 + z, VictimTeam = Team.Bravo, Pos = new V3(0f, 0f, z) });
            Assert.That(For(o, new V3(0f, 0f, 0f)), Is.EqualTo("0,1 0,2 0,4"));
            Assert.That(For(o, new V3(0f, 0f, 7f)), Is.EqualTo("0,6 0,5 0,4"));
            o.Tags.Clear();
            Assert.That(For(o, Aside), Is.Empty);
        }

        [Test]
        public void Bomb_MarksBothSites_ThenTheOneItStandsAt()
        {
            var o = new ObjectiveState { Mode = GameModeKind.SearchAndDestroy, Attacking = Team.Bravo };
            string both = For(o, Aside);
            Assert.That(both.Split(' ').Length, Is.EqualTo(2));
            Assert.That(both, Does.Not.Contain("!"));
            o.PlantSite = 1;
            o.PlantProgress = 0.3f;
            Assert.That(For(o, Aside).Count(c => c == '!'), Is.EqualTo(1), "it is being planted, and we defend");
            Assert.That(For(o, Aside, team: Team.Bravo), Does.Not.Contain("!"));
            o.Planted = true;
            o.PlantProgress = 0f;
            Assert.That(For(o, Aside), Is.EqualTo(both.Split(' ')[1] + "!"));
            Assert.That(For(o, Aside, team: Team.Bravo), Is.EqualTo(both.Split(' ')[1]));
            o.DefuseProgress = 0.5f;
            Assert.That(For(o, Aside, team: Team.Bravo), Is.EqualTo(both.Split(' ')[1] + "!"));
            Assert.That(For(o, Room.SitesFor(Team.Bravo)[1]), Is.Empty);
        }

        [Test]
        public void WhoeverIsDown_IsShownTheWayToTheirRing()
        {
            var o = new ObjectiveState { Mode = GameModeKind.TeamDeathmatch };
            Assert.That(For(o, Aside), Is.Empty);
            Assert.That(For(o, Aside, LifeState.KillCam), Is.Empty);
            Assert.That(For(o, Aside, LifeState.WalkingBack), Is.EqualTo("0,0"));
            Assert.That(For(o, Aside, LifeState.WalkingBack, Team.Bravo), Is.EqualTo("0,6"));
            Assert.That(For(o, Aside, LifeState.WalkingBack, Team.None), Is.EqualTo("0,0 0,6"), "either ring will do");
            Assert.That(For(o, new V3(0f, 0f, 5.4f), LifeState.WalkingBack, Team.None), Is.Empty, "in one of them");
            o.Mode = GameModeKind.Domination;
            Assert.That(For(o, Aside, LifeState.WalkingBack), Is.EqualTo("0,0"), "the zones wait until they are back");
            Assert.That(For(o, Aside, LifeState.Spectating), Is.Empty);
        }
    }
}

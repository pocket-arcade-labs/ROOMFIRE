using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class MatchNewsTests
    {
        private static readonly V3 Far = new V3(9f, 0f, 9f);
        private ObjectiveState _o;
        private MatchNews _alpha, _bravo;

        [SetUp]
        public void ANewMatch()
        {
            _o = new ObjectiveState();
            _alpha = new MatchNews();
            _bravo = new MatchNews();
        }

        /// <summary>Both sides hear of the same thing: good for one, bad for the other, or nothing for either.</summary>
        private void Heard(int alpha, int bravo, int forAlpha, string what)
        {
            Assert.That(_alpha.Next(_o, alpha, bravo, Team.Alpha, Far), Is.EqualTo(forAlpha), what + ", for Alpha");
            Assert.That(_bravo.Next(_o, alpha, bravo, Team.Bravo, Far), Is.EqualTo(-forAlpha), what + ", for Bravo");
        }

        [Test]
        public void WhatIsThereAtTheFirstLookIsNotNews()
        {
            _o.Mode = GameModeKind.Domination;
            _o.ZoneOwner[0] = Team.Bravo;
            Heard(40, 12, MatchNews.None, "coming in late");
            _o.ZoneOwner[0] = Team.Alpha;
            _alpha.Reset();
            _bravo.Reset();
            Heard(0, 0, MatchNews.None, "the next match");
        }

        [Test]
        public void AZoneThatChangesHandsIsNewsAndItsPointsAreNot()
        {
            _o.Mode = GameModeKind.Domination;
            Heard(0, 0, MatchNews.None, "the start");
            _o.ZoneClaimant[1] = Team.Alpha;
            _o.ZoneProgress[1] = 0.5f;
            Heard(0, 0, MatchNews.None, "half taken");
            _o.ZoneOwner[1] = Team.Alpha;
            Heard(0, 0, MatchNews.Good, "Alpha takes B");
            Heard(1, 0, MatchNews.None, "B pays a point");
            _o.ZoneOwner[1] = Team.Bravo;
            Heard(2, 0, MatchNews.Bad, "Bravo takes it from them");
        }

        [Test]
        public void AFlagIsNewsWheneverItGoesOneWayOrTheOther()
        {
            _o.Mode = GameModeKind.CaptureTheFlag;
            Heard(0, 0, MatchNews.None, "the start");
            _o.Flag[2] = FlagState.Carried;
            Heard(0, 0, MatchNews.Good, "Alpha takes Bravo's flag");
            _o.Flag[2] = FlagState.Dropped;
            Heard(0, 0, MatchNews.Bad, "its carrier goes down");
            _o.Flag[2] = FlagState.Carried;
            Heard(0, 0, MatchNews.Good, "it is picked up again");
            // The score comes a little before the flag is back at its pole, or with it: one piece of news.
            Heard(1, 0, MatchNews.Good, "it is brought home");
            _o.Flag[2] = FlagState.AtBase;
            Heard(1, 0, MatchNews.None, "it is back at its pole");
            _o.Flag[1] = FlagState.Carried;
            Heard(1, 0, MatchNews.Bad, "Bravo takes Alpha's flag");
            _o.Flag[1] = FlagState.Dropped;
            Heard(1, 0, MatchNews.Good, "it falls");
            _o.Flag[1] = FlagState.AtBase;
            Heard(1, 0, MatchNews.Good, "it is touched and goes home");
        }

        [Test]
        public void ATagCountsForTheSideAndIsHeardByWhoeverPicksItUp()
        {
            _o.Mode = GameModeKind.KillConfirmed;
            var here = new V3(1f, 0f, 1f);
            Heard(0, 0, MatchNews.None, "the start");
            _o.Tags.Add(new TagView { Id = 1, VictimTeam = Team.Bravo, Pos = here });
            Heard(0, 0, MatchNews.None, "a tag falls");
            _o.Tags.Clear();
            Heard(1, 0, MatchNews.Good, "Alpha confirms it");

            // Their own side's: no point, and only who is there hears it.
            _o.Tags.Add(new TagView { Id = 2, VictimTeam = Team.Alpha, Pos = here });
            Heard(1, 0, MatchNews.None, "another falls");
            _o.Tags.Clear();
            Assert.That(_alpha.Next(_o, 1, 0, Team.Alpha, new V3(1.4f, 0f, 1.3f)), Is.EqualTo(MatchNews.Good), "whoever picks it up");
            Assert.That(_bravo.Next(_o, 1, 0, Team.Bravo, Far), Is.EqualTo(MatchNews.None), "somebody across the room");
        }

        [Test]
        public void ATagThatTheOthersTakeBackIsNoGoodNewsForWhoeverIsNear()
        {
            _o.Mode = GameModeKind.KillConfirmed;
            var here = new V3(1f, 0f, 1f);
            _o.Tags.Add(new TagView { Id = 1, VictimTeam = Team.Bravo, Pos = here });
            _alpha.Next(_o, 0, 0, Team.Alpha, here);
            _bravo.Next(_o, 0, 0, Team.Bravo, null);
            _o.Tags.Clear();
            Assert.That(_alpha.Next(_o, 0, 0, Team.Alpha, here), Is.EqualTo(MatchNews.None), "beside it, but a moment late");
            Assert.That(_bravo.Next(_o, 0, 0, Team.Bravo, null), Is.EqualTo(MatchNews.None), "who lies there picks up nothing");
        }

        [Test]
        public void WhoeverComesInLateHearsNothingOfThePointsBefore()
        {
            _o.Mode = GameModeKind.CaptureTheFlag;
            Assert.That(_bravo.Next(_o, 2, 1, Team.None, Far), Is.EqualTo(MatchNews.None), "no side yet");
            Assert.That(_bravo.Next(_o, 2, 1, Team.Bravo, Far), Is.EqualTo(MatchNews.None), "and now there is one");
            Assert.That(_bravo.Next(_o, 2, 2, Team.Bravo, Far), Is.EqualTo(MatchNews.Good), "the first point after that");
        }

        [Test]
        public void TheChargeAndTheRoundAndWhoWonIt()
        {
            _o.Mode = GameModeKind.SearchAndDestroy;
            _o.Attacking = Team.Bravo;
            Heard(0, 0, MatchNews.None, "the start");
            Assert.That(_alpha.Point, Is.EqualTo(MatchNews.None), "nobody has won a round yet");
            _o.Planted = true;
            Heard(0, 0, MatchNews.Bad, "Bravo plants");
            Heard(1, 0, MatchNews.Good, "Alpha defuses it");
            Assert.That(_alpha.Point, Is.EqualTo(MatchNews.Good));
            Assert.That(_bravo.Point, Is.EqualTo(MatchNews.Bad));
            _o.Planted = false;
            Heard(1, 0, MatchNews.None, "nothing is planted any more");
            Assert.That(_bravo.Point, Is.EqualTo(MatchNews.Bad), "it stays said until the next round");
            _bravo.Reset();
            Assert.That(_bravo.Point, Is.EqualTo(MatchNews.None));
        }
    }
}

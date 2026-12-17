using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class TeamViewTests
    {
        [Test]
        public void OwnTeamIsAllyAndTheOtherIsEnemyOnBothSides()
        {
            Assert.That(TeamView.Of(Team.Alpha, Team.Alpha), Is.EqualTo(Allegiance.Ally));
            Assert.That(TeamView.Of(Team.Bravo, Team.Alpha), Is.EqualTo(Allegiance.Enemy));
            Assert.That(TeamView.Of(Team.Bravo, Team.Bravo), Is.EqualTo(Allegiance.Ally));
            Assert.That(TeamView.Of(Team.Alpha, Team.Bravo), Is.EqualTo(Allegiance.Enemy));
        }

        [Test]
        public void NoTeamOnEitherSideIsNeutral([Values(Team.None, Team.Alpha, Team.Bravo)] Team other)
        {
            Assert.That(TeamView.Of(Team.None, other), Is.EqualTo(Allegiance.Neutral));
            Assert.That(TeamView.Of(other, Team.None), Is.EqualTo(Allegiance.Neutral));
        }

        [Test]
        public void ViewersOwnPlateComesFirst()
        {
            Assert.That(TeamView.FirstPlate(Team.Alpha), Is.EqualTo(Team.Alpha));
            Assert.That(TeamView.FirstPlate(Team.Bravo), Is.EqualTo(Team.Bravo));
            Assert.That(TeamView.FirstPlate(Team.None), Is.EqualTo(Team.Alpha));
            Assert.That(TeamView.Of(TeamView.FirstPlate(Team.Bravo), Team.Bravo), Is.EqualTo(Allegiance.Ally));
        }
    }
}

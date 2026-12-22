using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    /// <summary>What a player who is down gets to see: the killer's walk, then the teammates still in play.</summary>
    public class OutOfPlayTests
    {
        private static readonly V3[] Points = new V3[PathTrail.MaxPoints];

        /// <summary>One metre a second along x, a pose every frame at 60 a second.</summary>
        private static PathTrail Walk(double seconds, double from = 100.0)
        {
            var t = new PathTrail();
            for (int i = 0; i <= (int)(seconds * 60.0 + 0.5); i++) t.Add(from + i / 60.0, new V3(i / 60f, 1.4f, 0f));
            return t;
        }

        [Test]
        public void TheWalkIsTheLastThreeSecondsOldestFirst()
        {
            int n = Walk(10.0).Copy(Points);
            Assert.That(n, Is.InRange(25, PathTrail.MaxPoints));
            Assert.That(Points[n - 1].X, Is.InRange(9.85f, 10f), "it ends where the player is");
            Assert.That(Points[n - 1].X - Points[0].X, Is.InRange(2.7f, 3.01f), "and starts three seconds back");
            for (int i = 1; i < n; i++) Assert.That(Points[i].X, Is.GreaterThan(Points[i - 1].X));
        }

        [Test]
        public void AShortWalkIsAllThereAndNobodySeenIsNoWalk()
        {
            Assert.That(new PathTrail().Copy(Points), Is.Zero);
            int n = Walk(0.55).Copy(Points);
            Assert.That(n, Is.InRange(5, 7));
            Assert.That(Points[0].X, Is.Zero);
        }

        [Test]
        public void ALostPhoneStartsANewWalkAndALatePoseIsLeftOut()
        {
            var t = Walk(2.0);
            t.Add(101.9, new V3(50f, 0f, 0f)); // late: the walk is past it
            int n = t.Copy(Points);
            for (int i = 0; i < n; i++) Assert.That(Points[i].X, Is.LessThan(2.1f));
            t.Add(103.0, new V3(7f, 1.4f, 0f)); // a second later, somewhere else
            Assert.That(t.Copy(Points), Is.EqualTo(1));
            Assert.That(Points[0].X, Is.EqualTo(7f));
        }

        [Test]
        public void TheShakeOfTheHandIsSmoothedOut()
        {
            var t = new PathTrail();
            for (int i = 0; i < 30; i++) t.Add(i * 0.1, new V3(i * 0.1f, i % 2 == 0 ? 1.38f : 1.42f, 0f));
            int n = t.Copy(Points);
            for (int i = 1; i < n - 1; i++) Assert.That(Points[i].Y, Is.EqualTo(1.40f).Within(1e-4f));
        }

        [Test]
        public void WatchingGoesRoundTheTeammatesStillInPlay()
        {
            int inPlay = (1 << 2) | (1 << 5) | (1 << 7);
            int who = Watching.Keep(inPlay, Watching.Nobody);
            Assert.That(who, Is.EqualTo(2));
            Assert.That(who = Watching.Next(inPlay, who), Is.EqualTo(5));
            Assert.That(who = Watching.Next(inPlay, who), Is.EqualTo(7));
            Assert.That(Watching.Next(inPlay, who), Is.EqualTo(2));
            Assert.That(Watching.Several(inPlay), Is.True);
        }

        [Test]
        public void WhoeverGoesDownIsLeftForTheNext()
        {
            int inPlay = (1 << 0) | (1 << 5);
            Assert.That(Watching.Keep(inPlay, 5), Is.EqualTo(5));
            Assert.That(Watching.Keep(1 << 0, 5), Is.EqualTo(0));
            Assert.That(Watching.Next(1 << 0, 0), Is.EqualTo(0), "alone: stays with them");
            Assert.That(Watching.Several(1 << 0), Is.False);
            Assert.That(Watching.Keep(0, 5), Is.EqualTo(Watching.Nobody));
            Assert.That(Watching.Several(0), Is.False);
        }
    }
}

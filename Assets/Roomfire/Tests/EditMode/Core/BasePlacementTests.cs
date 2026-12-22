using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class BasePlacementTests
    {
        private static readonly V3 Eye = new V3(1f, 1.5f, 2f);

        private static BasePlacement.Verdict Aim(V3 look, float seen, V3? first, out V3 at) =>
            BasePlacement.Aim(Eye, look, 0f, seen, first.HasValue, first ?? default, out at);

        [Test]
        public void TheLookMeetsTheFloor()
        {
            Assert.That(Aim(new V3(0f, -1f, 1f), 0f, null, out var at), Is.EqualTo(BasePlacement.Verdict.Fits));
            Assert.That(at.X, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(at.Y, Is.EqualTo(0f));
            Assert.That(at.Z, Is.EqualTo(3.5f).Within(1e-4f));
        }

        [Test]
        public void NoFloorOverTheHorizonOrBehindAWall()
        {
            Assert.That(Aim(new V3(0f, 0.2f, 1f), 0f, null, out _), Is.EqualTo(BasePlacement.Verdict.NoFloor));
            Assert.That(Aim(new V3(0f, 0f, 1f), 0f, null, out _), Is.EqualTo(BasePlacement.Verdict.NoFloor));
            // the floor is 3.35 m along this look; a wall or a table stands at 2.5 m
            var look = new V3(0f, -0.5f, 1f);
            Assert.That(Aim(look, 2.5f, null, out _), Is.EqualTo(BasePlacement.Verdict.NoFloor));
            Assert.That(Aim(look, 3.3f, null, out _), Is.EqualTo(BasePlacement.Verdict.Fits), "the floor itself, seen a little nearer");
        }

        [Test]
        public void NotFartherThanOneSees()
        {
            Assert.That(Aim(new V3(0f, -0.1f, 1f), 0f, null, out _), Is.EqualTo(BasePlacement.Verdict.TooFar));
        }

        [Test]
        public void TheTwoStandApart()
        {
            var look = new V3(0f, -1f, 1f);
            Assert.That(Aim(look, 0f, new V3(1f, 0f, 1.2f), out _), Is.EqualTo(BasePlacement.Verdict.TooClose));
            Assert.That(Aim(look, 0f, new V3(1f, 0f, 0.9f), out _), Is.EqualTo(BasePlacement.Verdict.Fits));
            Assert.That(BasePlacement.MinApart, Is.GreaterThan(ObjectiveLayout.BaseRadius * 2f), "one stands between them");
        }
    }
}

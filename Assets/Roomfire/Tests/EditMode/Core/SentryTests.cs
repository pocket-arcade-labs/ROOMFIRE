using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class SentryTests
    {
        private static Dictionary<int, V3> Feet(params (int id, float x)[] ps)
        {
            var d = new Dictionary<int, V3>();
            foreach (var p in ps) d[p.id] = new V3(p.x, 0f, 0f);
            return d;
        }

        [Test]
        public void ShootsNearestEnemyInRange_NeverATeammate()
        {
            var m = MatchTestUtil.NewMatch(GameModeKind.TeamDeathmatch, 4); // 1,3 Alpha; 2,4 Bravo
            var s = new Sentry(1, new V3(0f, 0f, 0f), MatchTestUtil.AfterProtection);
            var feet = Feet((2, 4f), (3, 0.5f), (4, 2f));
            var r = s.Tick(m, feet, MatchTestUtil.AfterProtection + 1.1);
            Assert.That(r.VictimId, Is.EqualTo(4));
            Assert.That(m.Get(4).Health, Is.EqualTo(100f - Sentry.Damage).Within(0.01f));
            Assert.That(m.Get(3).Health, Is.EqualTo(100f));
        }

        [Test]
        public void IgnoresEnemiesOutOfRange_AndRespectsFireInterval()
        {
            var m = MatchTestUtil.NewMatch(GameModeKind.TeamDeathmatch, 2);
            double t0 = MatchTestUtil.AfterProtection;
            var s = new Sentry(1, new V3(0f, 0f, 0f), t0);
            Assert.That(s.Tick(m, Feet((2, Sentry.Range + 0.5f)), t0 + 1.1).VictimId, Is.EqualTo(-1));
            Assert.That(s.Tick(m, Feet((2, 1f)), t0 + 1.2).VictimId, Is.EqualTo(2));
            Assert.That(s.Tick(m, Feet((2, 1f)), t0 + 1.3).VictimId, Is.EqualTo(-1)); // too soon
            Assert.That(s.Tick(m, Feet((2, 1f)), t0 + 1.7).VictimId, Is.EqualTo(2));
        }

        [Test]
        public void ComesDownAheadOfItsOwner_WhereverThePhonePoints()
        {
            var feet = new V3(1f, 0.2f, -2f);
            var at = Sentry.PlaceFor(feet, new V3(0f, -0.8f, 0.6f)); // looking down at the floor ahead
            Assert.That(at.X, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(at.Y, Is.EqualTo(0.2f).Within(1e-4f));
            Assert.That(at.Z, Is.EqualTo(-2f + Sentry.DropAhead).Within(1e-4f));
            Assert.That((Sentry.PlaceFor(feet, new V3(0f, -1f, 0.01f)) - feet).Length, Is.EqualTo(0f)); // straight down: nowhere is ahead
        }

        [Test]
        public void ExpiresAfterThirtySeconds()
        {
            var m = MatchTestUtil.NewMatch(GameModeKind.TeamDeathmatch, 2);
            var s = new Sentry(1, new V3(0f, 0f, 0f), 4);
            Assert.That(s.Expired(4 + Killstreaks.SentrySeconds - 0.1), Is.False);
            Assert.That(s.Expired(4 + Killstreaks.SentrySeconds), Is.True);
            Assert.That(s.Tick(m, Feet((2, 1f)), 4 + Killstreaks.SentrySeconds + 1).VictimId, Is.EqualTo(-1));
        }
    }
}

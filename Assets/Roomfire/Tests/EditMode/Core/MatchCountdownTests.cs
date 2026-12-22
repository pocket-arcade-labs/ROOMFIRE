using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public sealed class MatchCountdownTests
    {
        [TestCase(6.4, MatchCountdown.None)] // the start time is still on its way to the phones
        [TestCase(7.0, 3)]
        [TestCase(7.99, 3)]
        [TestCase(8.0, 2)]
        [TestCase(9.5, 1)]
        [TestCase(10.0, MatchCountdown.Go)]
        [TestCase(10.7, MatchCountdown.Go)]
        [TestCase(10.9, MatchCountdown.None)]
        public void TheNumbersCountDownToTheStart(double now, int step) =>
            Assert.That(MatchCountdown.Step(now, 10.0), Is.EqualTo(step));

        [Test]
        public void EverySoundIsHandedOverAheadOfItsNumber()
        {
            const double start = 100.0;
            double now = start - MatchCountdown.Seconds;
            int next = MatchCountdown.From;
            var heard = new List<int>();
            for (; now < start + 1.0; now += 1.0 / 60.0)
            {
                if (!MatchCountdown.CueDue(now, start, next)) continue;
                Assert.That(start - next - now, Is.InRange(0.25, MatchCountdown.CueLead), "step " + next);
                heard.Add(next--);
            }
            Assert.That(heard, Is.EqualTo(new[] { 3, 2, 1, 0 }));
        }

        private static Match Starting(GameModeKind mode, double start)
        {
            var m = new Match(MatchRules.For(mode));
            m.AddPlayer(1, Team.Alpha);
            m.AddPlayer(2, Team.Bravo);
            m.Start(start);
            return m;
        }

        [Test]
        public void NothingCountsBeforeGo()
        {
            var m = Starting(GameModeKind.TeamDeathmatch, 3.5);
            Assert.That(m.Phase, Is.EqualTo(MatchPhase.Running));
            Assert.That(m.IsLive(3.4), Is.False);
            int full = m.Get(1).AmmoInMag;
            Assert.That(m.ProcessShot(MatchTestUtil.Shot(m, 1, 2), 3.4, out _), Is.EqualTo(ShotVerdict.MatchNotRunning));
            Assert.That(m.Get(1).AmmoInMag, Is.EqualTo(full), "a shot before GO costs nothing on the host either");
            Assert.That(m.ApplyExternalDamage(1, 2, 50f, 3.4).VictimId, Is.EqualTo(-1));
            Assert.That(m.ProcessShot(MatchTestUtil.Shot(m, 1, -1), 3.5, out _), Is.EqualTo(ShotVerdict.Accepted));
        }

        [Test]
        public void SpawnProtectionAndTheMatchClockRunFromGo()
        {
            var m = Starting(GameModeKind.TeamDeathmatch, 3.5);
            Assert.That(m.Get(2).IsProtected(3.5 + m.Rules.SpawnProtectionSeconds - 0.1), Is.True);
            Assert.That(m.Get(2).IsProtected(3.5 + m.Rules.SpawnProtectionSeconds + 0.1), Is.False);
            for (double t = 0; t < 3.5 + m.Rules.TimeLimitSeconds - 0.5; t += 0.5) m.Tick(t);
            Assert.That(m.Phase, Is.EqualTo(MatchPhase.Running));
            m.Tick(3.5 + m.Rules.TimeLimitSeconds);
            Assert.That(m.Phase, Is.EqualTo(MatchPhase.Ended));
        }

        [Test]
        public void StandingInAZoneTakesNothingBeforeGo()
        {
            var m = Starting(GameModeKind.Domination, 3.5);
            var tracker = new ObjectiveTracker(m, ObjectiveLayout.FromBases(new V3(0, 0, 0), new V3(0, 0, 4)));
            var inZone = new List<ObjectivePlayer> { new ObjectivePlayer { Id = 1, Feet = tracker.Layout.Zones[0] } };
            for (double t = 0; t < 3.45; t += 0.1) { tracker.Tick(t, 0.1, inZone); m.Tick(t); }
            Assert.That(tracker.ZoneProgress[0], Is.EqualTo(0f));
            tracker.Tick(3.6, 0.1, inZone);
            Assert.That(tracker.ZoneProgress[0], Is.GreaterThan(0f));
        }

        [Test]
        public void TheRoundClockStaysFullUntilGo()
        {
            var m = Starting(GameModeKind.SearchAndDestroy, 3.5);
            var tracker = new ObjectiveTracker(m, ObjectiveLayout.FromBases(new V3(0, 0, 0), new V3(0, 0, 4)));
            var state = new ObjectiveState { Mode = GameModeKind.SearchAndDestroy };
            state.Capture(m, tracker, 1.0);
            Assert.That(state.RoundSecondsLeft, Is.EqualTo((float)m.Rules.RoundTimeSeconds));
            state.Capture(m, tracker, 13.5);
            Assert.That(state.RoundSecondsLeft, Is.EqualTo((float)m.Rules.RoundTimeSeconds - 10f).Within(0.001f));
        }
    }
}

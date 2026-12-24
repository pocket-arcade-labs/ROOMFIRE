using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class ObjectiveTests
    {
        // Alpha base at x=0, Bravo base at x=6. Players 1,3 Alpha; 2,4 Bravo.
        private static readonly V3 A = new V3(0f, 0f, 0f), B = new V3(6f, 0f, 0f);

        private static ObjectivePlayer P(int id, float x, float z = 0f, bool interact = false) =>
            new ObjectivePlayer { Id = id, Feet = new V3(x, 0f, z), Interact = interact };

        private static double Run(ObjectiveTracker t, double from, double seconds, params ObjectivePlayer[] ps)
        {
            var list = new List<ObjectivePlayer>(ps);
            const double dt = 0.1;
            double now = from;
            for (int i = 0; i < (int)(seconds / dt + 0.5); i++) { now += dt; t.Tick(now, dt, list); }
            return now;
        }

        [Test]
        public void Layout_FromBases_PutsZonesOnTheLine_AndSitesAtTheDefendersEnd()
        {
            var l = ObjectiveLayout.FromBases(A, B);
            Assert.That(l.Zones[1].X, Is.EqualTo(3f).Within(1e-4f));
            Assert.That(l.Zones[0].X, Is.EqualTo(1f).Within(1e-4f));
            V3[] first = l.SitesFor(Team.Alpha), second = l.SitesFor(Team.Bravo);
            Assert.That(first[0].X, Is.EqualTo(4.5f).Within(1e-4f));
            Assert.That(first[0].Z, Is.EqualTo(-first[1].Z).Within(1e-4f));
            Assert.That(second[0].X, Is.EqualTo(1.5f).Within(1e-4f), "when the other side attacks, they are at the other end");
            Assert.That(second[0].Z, Is.EqualTo(-first[0].Z).Within(1e-4f), "A is on the same hand for whoever comes to plant");
        }

        [Test]
        public void InASmallRoomZonesAndSitesShrinkInsteadOfOverlapping([Values(BasePlacement.MinApart, 3f, 4f, 7f)] float apart)
        {
            var l = ObjectiveLayout.FromBases(A, new V3(apart, 0f, 0f));
            Assert.That(l.Zones[1].X - l.Zones[0].X, Is.GreaterThan(l.ZoneSize), "the middle of one zone is outside the next");
            foreach (var side in new[] { Team.Alpha, Team.Bravo })
                Assert.That((l.SitesFor(side)[0] - l.SitesFor(side)[1]).Length, Is.GreaterThanOrEqualTo(l.SiteSize * 2f - 1e-4f), "the two sites touch at most");
            Assert.That(l.ZoneSize, Is.InRange(0.7f, ObjectiveLayout.ZoneRadius));
            Assert.That(l.SiteSize, Is.InRange(0.7f, ObjectiveLayout.SiteRadius));
            if (apart < 4f) return;
            Assert.That(l.ZoneSize, Is.EqualTo(ObjectiveLayout.ZoneRadius).Within(1e-4f), "full size from 4 m on");
            Assert.That(l.SiteSize, Is.EqualTo(ObjectiveLayout.SiteRadius).Within(1e-4f));
        }

        [Test]
        public void DeadPlayer_RespawnsOnlyAfterHoldingInsideOwnBase()
        {
            var m = MatchTestUtil.NewMatch(GameModeKind.TeamDeathmatch, 2);
            var t = new ObjectiveTracker(m, ObjectiveLayout.FromBases(A, B));
            double now = MatchTestUtil.Kill(m, 1, 2, MatchTestUtil.AfterProtection);
            now = Run(t, now, 5, P(2, 0f));       // in the ENEMY base: nothing
            Assert.That(m.Get(2).IsAlive, Is.False);
            now = Run(t, now, 2, P(2, 6f));       // own base, 2 s
            Assert.That(m.Get(2).IsAlive, Is.False);
            Assert.That(t.RespawnProgress[2], Is.GreaterThan(0.5f));
            Run(t, now, 1.2, P(2, 6.3f));
            Assert.That(m.Get(2).IsAlive, Is.True);
        }

        [Test]
        public void Domination_SoloCaptureTakesFiveSeconds_ContestFreezes()
        {
            var m = MatchTestUtil.NewMatch(GameModeKind.Domination, 2);
            var t = new ObjectiveTracker(m, ObjectiveLayout.FromBases(A, B));
            int captured = -1;
            t.ZoneCaptured += (z, team) => captured = z;
            double now = Run(t, 0, 2, P(1, 3f), P(2, 3.5f)); // both in the middle zone
            Assert.That(t.ZoneProgress[1], Is.EqualTo(0f));
            now = Run(t, now, 4.5, P(1, 3f), P(2, 9f));
            Assert.That(m.ZoneOwner(1), Is.EqualTo(Team.None));
            Run(t, now, 0.7, P(1, 3f), P(2, 9f));
            Assert.That(m.ZoneOwner(1), Is.EqualTo(Team.Alpha));
            Assert.That(captured, Is.EqualTo(1));
            Assert.That(m.Get(1).Captures, Is.EqualTo(1));
        }

        [Test]
        public void Domination_WhatWasBegunRunsBackInAZoneLeftAlone()
        {
            var m = MatchTestUtil.NewMatch(GameModeKind.Domination, 2);
            var t = new ObjectiveTracker(m, ObjectiveLayout.FromBases(A, B));
            double now = Run(t, 0, 5.2, P(1, 3f), P(2, 9f));
            Assert.That(m.ZoneOwner(1), Is.EqualTo(Team.Alpha));
            now = Run(t, now, 1, P(1, 9f), P(2, 3f)); // the other side crosses it
            Assert.That(t.ZoneProgress[1], Is.EqualTo(0.2f).Within(0.01f));
            Assert.That(t.ZoneClaimant[1], Is.EqualTo(Team.Bravo));
            now = Run(t, now, 0.5, P(1, 9f), P(2, 9f));
            Assert.That(t.ZoneProgress[1], Is.EqualTo(0.1f).Within(0.01f));
            now = Run(t, now, 0.6, P(1, 9f), P(2, 9f));
            Assert.That(t.ZoneProgress[1], Is.EqualTo(0f), "nobody is at it: no mark in the danger colour (Goals)");
            Run(t, now, 1, P(1, 9f), P(2, 9f));
            Assert.That(m.ZoneOwner(1), Is.EqualTo(Team.Alpha));
        }

        [Test]
        public void Ctf_CarryEnemyFlagHome_Scores_DroppedFlagCanBeReturned()
        {
            var m = MatchTestUtil.NewMatch(GameModeKind.CaptureTheFlag, 4);
            var t = new ObjectiveTracker(m, ObjectiveLayout.FromBases(A, B));
            double now = Run(t, 0, 0.2, P(1, 6f), P(2, 3f), P(3, 3f), P(4, 3f)); // Alpha 1 grabs Bravo flag
            Assert.That(t.Flag[(int)Team.Bravo], Is.EqualTo(FlagState.Carried));
            Assert.That(t.FlagCarrier[(int)Team.Bravo], Is.EqualTo(1));
            now = Run(t, now, 0.3, P(1, 0.2f), P(2, 3f), P(3, 3f), P(4, 3f));
            Assert.That(m.TeamScore(Team.Alpha), Is.EqualTo(1));
            Assert.That(t.Flag[(int)Team.Bravo], Is.EqualTo(FlagState.AtBase));

            // Grab again, die on the way, a Bravo player returns it.
            now = Run(t, now, 0.2, P(1, 6f), P(2, 3f), P(3, 3f), P(4, 3f));
            now = Run(t, now, 0.2, P(1, 4f), P(2, 1f), P(3, 3f), P(4, 3f));
            now = MatchTestUtil.Kill(m, 2, 1, now);
            now = Run(t, now, 0.2, P(1, 4f), P(2, 1f), P(3, 3f), P(4, 3f));
            Assert.That(t.Flag[(int)Team.Bravo], Is.EqualTo(FlagState.Dropped));
            Run(t, now, 0.2, P(1, 4f), P(2, 1f), P(3, 3f), P(4, 4.1f));
            Assert.That(t.Flag[(int)Team.Bravo], Is.EqualTo(FlagState.AtBase));
        }

        [Test]
        public void KillConfirmed_TagLandsWhereTheVictimFell_AndCountsWhenCollected()
        {
            var m = MatchTestUtil.NewMatch(GameModeKind.KillConfirmed, 2);
            var t = new ObjectiveTracker(m, ObjectiveLayout.FromBases(A, B));
            double now = Run(t, 0, 0.2, P(1, 0f), P(2, 4f));
            now = MatchTestUtil.Kill(m, 1, 2, MatchTestUtil.AfterProtection);
            Assert.That(t.TagPos.Count, Is.EqualTo(1));
            Assert.That(m.TeamScore(Team.Alpha), Is.EqualTo(0));
            Run(t, now, 0.2, P(1, 4f), P(2, 6f));
            Assert.That(m.TeamScore(Team.Alpha), Is.EqualTo(1));
            Assert.That(t.TagPos.Count, Is.EqualTo(0));
        }

        [Test]
        public void Snd_PlantNeedsFourSecondHoldInsideASite()
        {
            var m = MatchTestUtil.NewMatch(GameModeKind.SearchAndDestroy, 2);
            var layout = ObjectiveLayout.FromBases(A, B);
            var t = new ObjectiveTracker(m, layout);
            var site = layout.SitesFor(m.AttackingTeam)[0];
            int attacker = m.AttackingTeam == Team.Alpha ? 1 : 2;
            int defender = attacker == 1 ? 2 : 1;
            var holding = new ObjectivePlayer { Id = attacker, Feet = site, Interact = true };
            double now = Run(t, 0, 3, holding, P(defender, -5f));
            Assert.That(m.BombPlanted, Is.False);
            Assert.That(t.PlantProgress, Is.GreaterThan(0.6f));
            Assert.That(t.PlantSite, Is.EqualTo(0), "the bar, the arc and the charge are drawn at this site");
            var state = new ObjectiveState();
            state.Capture(m, t, now);
            Assert.That(state.PlantSite, Is.EqualTo(0));
            Assert.That(state.PlantProgress, Is.GreaterThan(0.6f));
            now = Run(t, now, 0.2, new ObjectivePlayer { Id = attacker, Feet = site }, P(defender, -5f)); // lets go
            Assert.That(t.PlantSite, Is.EqualTo(-1));
            Assert.That(t.PlantProgress, Is.Zero);
            Run(t, now, 4.2, holding, P(defender, -5f));
            Assert.That(m.BombPlanted, Is.True);
            Assert.That(t.PlantSite, Is.EqualTo(0));
        }

        [Test]
        public void Snd_ABombThatStandsWhenTheRoundIsWon_KeepsItsSiteUntilTheNext()
        {
            var m = MatchTestUtil.NewMatch(GameModeKind.SearchAndDestroy, 2); // 1 attacks
            var layout = ObjectiveLayout.FromBases(A, B);
            var t = new ObjectiveTracker(m, layout);
            m.RoundEnded += _ => t.ResetRound(); // as the host does
            var holding = new ObjectivePlayer { Id = 1, Feet = layout.SitesFor(Team.Alpha)[1], Interact = true };
            double now = Run(t, 0, 4.3, holding, P(2, -5f));
            Assert.That(t.PlantSite, Is.EqualTo(1));
            now = MatchTestUtil.Kill(m, 1, 2, now);
            Assert.That(m.Phase, Is.EqualTo(MatchPhase.RoundOver));
            Run(t, now, 1, P(1, 0f), P(2, -5f));
            Assert.That(t.PlantSite, Is.EqualTo(1), "the screens still say where it stands");
            now += Match.RoundWaitSeconds + 0.1;
            m.Tick(now);
            Run(t, now, 0.2, P(1, 0f), P(2, -5f));
            Assert.That(t.PlantSite, Is.EqualTo(-1));
        }

        [Test]
        public void Snd_TheNextRoundWaitsUntilEverybodyIsBackInTheirRing_ButNotForEver()
        {
            var m = MatchTestUtil.NewMatch(GameModeKind.SearchAndDestroy, 2);
            var t = new ObjectiveTracker(m, ObjectiveLayout.FromBases(A, B));
            double Pass(double from, double seconds, params ObjectivePlayer[] ps)
            {
                for (double end = from + seconds; from < end; ) { from = Run(t, from, 0.1, ps); m.Tick(from); }
                return from;
            }

            double over = MatchTestUtil.Kill(m, 1, 2, MatchTestUtil.AfterProtection);
            double now = Pass(over, 2, P(1, 0f), P(2, 6f));
            Assert.That(m.Phase, Is.EqualTo(MatchPhase.RoundOver), "a moment to see how it ended");
            now = Pass(now, 4, P(1, 3f), P(2, 6f));
            Assert.That(m.Phase, Is.EqualTo(MatchPhase.RoundOver), "one of them still stands where the last round ended");
            now = Pass(now, 0.3, P(1, 0.5f), P(2, 6f));
            Assert.That(m.Phase, Is.EqualTo(MatchPhase.Running));
            Assert.That(m.Round, Is.EqualTo(2));
            Assert.That(m.Get(2).IsAlive, Is.True);
            Assert.That(m.IsLive(now), Is.False, "3, 2, 1");
            Assert.That(m.RoundStartTime, Is.EqualTo(now + MatchCountdown.Seconds).Within(0.3));
            now = Pass(now, MatchCountdown.Seconds - 1, P(1, 0f), new ObjectivePlayer { Id = 2, Feet = t.Layout.SitesFor(Team.Bravo)[0], Interact = true });
            Assert.That(t.PlantProgress, Is.Zero, "planted before GO");
            now = Pass(now, 1.3, P(1, 0f), P(2, 6f));
            Assert.That(m.IsLive(now), Is.True);

            over = MatchTestUtil.Kill(m, 1, 2, now + m.Rules.SpawnProtectionSeconds);
            now = Pass(over, Match.RoundWaitSeconds - 1, P(1, 3f), P(2, 6f));
            Assert.That(m.Phase, Is.EqualTo(MatchPhase.RoundOver));
            Pass(now, 1.5, P(1, 3f), P(2, 6f));
            Assert.That(m.Round, Is.EqualTo(3), "whoever does not go back holds nobody up");
        }
    }
}

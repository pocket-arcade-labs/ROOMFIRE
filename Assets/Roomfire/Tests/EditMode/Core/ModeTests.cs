using NUnit.Framework;
using Roomfire.Core;
using static Roomfire.Tests.MatchTestUtil;

namespace Roomfire.Tests
{
    public class ModeTests
    {
        [Test]
        public void TeamsAutoBalanceWhenNoTeamGiven()
        {
            var m = new Match(MatchRules.For(GameModeKind.TeamDeathmatch));
            for (int i = 1; i <= 8; i++) m.AddPlayer(i, Team.None);
            int alpha = 0;
            foreach (var p in m.Players) if (p.Team == Team.Alpha) alpha++;
            Assert.AreEqual(4, alpha);
        }

        [Test]
        public void TdmEndsAtScoreLimit()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            m.Rules.ScoreLimit = 2;
            MatchResult? end = null;
            m.Ended += r => end = r;
            double t = Kill(m, 1, 2, AfterProtection);
            t = Respawn(m, 2, t) + 3.1;
            Kill(m, 1, 2, t);
            Assert.AreEqual(MatchPhase.Ended, m.Phase);
            Assert.IsTrue(end.HasValue);
            Assert.AreEqual(Team.Alpha, end.Value.WinningTeam);
            Assert.AreEqual(1, end.Value.MvpId);
            Assert.IsTrue(m.DidWin(1));
            Assert.IsFalse(m.DidWin(2));
        }

        [Test]
        public void TimeLimitEndsMatchAsDrawWhenTied()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            m.Tick(599);
            Assert.AreEqual(MatchPhase.Running, m.Phase);
            m.Tick(600);
            Assert.AreEqual(MatchPhase.Ended, m.Phase);
            Assert.IsTrue(m.Result.Draw);
        }

        [Test]
        public void FfaWinnerIsFirstToKillLimit()
        {
            var m = NewMatch(GameModeKind.FreeForAll, 3);
            m.Rules.ScoreLimit = 1;
            Kill(m, 3, 1, AfterProtection);
            Assert.AreEqual(MatchPhase.Ended, m.Phase);
            Assert.AreEqual(3, m.Result.WinningPlayerId);
        }

        [Test]
        public void DominationAccruesOnePointPerZonePerSecond()
        {
            var m = NewMatch(GameModeKind.Domination, 2);
            m.Tick(0);
            m.CaptureZone(0, Team.Alpha, new[] { 1 });
            m.CaptureZone(1, Team.Alpha, new[] { 1 });
            m.CaptureZone(2, Team.Bravo, new[] { 2 });
            Assert.AreEqual(400, m.Get(1).Score, "two captures x 200");
            for (int i = 1; i <= 10; i++) m.Tick(i);
            Assert.AreEqual(20, m.TeamScore(Team.Alpha));
            Assert.AreEqual(10, m.TeamScore(Team.Bravo));
        }

        [Test]
        public void DominationRecaptureOfOwnZoneScoresNothing()
        {
            var m = NewMatch(GameModeKind.Domination, 2);
            m.CaptureZone(0, Team.Alpha, new[] { 1 });
            m.CaptureZone(0, Team.Alpha, new[] { 1 });
            Assert.AreEqual(1, m.Get(1).Captures);
        }

        [Test]
        public void DominationEndsAt200()
        {
            var m = NewMatch(GameModeKind.Domination, 2);
            m.Tick(0);
            for (int z = 0; z < 3; z++) m.CaptureZone(z, Team.Bravo, new[] { 2 });
            for (int s = 1; s <= 67; s++) m.Tick(s);
            Assert.AreEqual(MatchPhase.Ended, m.Phase);
            Assert.AreEqual(Team.Bravo, m.Result.WinningTeam);
        }

        [Test]
        public void CtfCaptureScores200AndWinsAtThree()
        {
            var m = NewMatch(GameModeKind.CaptureTheFlag, 2);
            m.FlagCaptured(1, 10);
            Assert.AreEqual(200, m.Get(1).Score);
            Assert.AreEqual(1, m.TeamScore(Team.Alpha));
            m.FlagCaptured(1, 20);
            m.FlagCaptured(1, 30);
            Assert.AreEqual(MatchPhase.Ended, m.Phase);
            Assert.AreEqual(Team.Alpha, m.Result.WinningTeam);
        }

        [Test]
        public void KillConfirmedCountsOnlyCollectedTags()
        {
            var m = NewMatch(GameModeKind.KillConfirmed, 4); // 1,3 Alpha; 2,4 Bravo
            DogTag dropped = default;
            m.TagDropped += tag => dropped = tag;
            Kill(m, 1, 2, AfterProtection);
            Assert.AreEqual(0, m.TeamScore(Team.Alpha), "kill alone does not score for team");
            Assert.AreEqual(1, m.Tags.Count);
            Assert.IsTrue(m.CollectTag(3, dropped.Id, 10));
            Assert.AreEqual(1, m.TeamScore(Team.Alpha));
            Assert.AreEqual(Scoring.ConfirmTag, m.Get(3).Score);
            Assert.IsFalse(m.CollectTag(3, dropped.Id, 11), "tag gone");
        }

        [Test]
        public void KillConfirmedDenyScores25()
        {
            var m = NewMatch(GameModeKind.KillConfirmed, 4);
            DogTag dropped = default;
            m.TagDropped += tag => dropped = tag;
            Kill(m, 1, 2, AfterProtection);
            Assert.IsTrue(m.CollectTag(4, dropped.Id, 10));
            Assert.AreEqual(Scoring.DenyTag, m.Get(4).Score);
            Assert.AreEqual(0, m.TeamScore(Team.Alpha));
        }

        [Test]
        public void GunGameAdvancesLadderAndWinsOnLastRung()
        {
            var m = NewMatch(GameModeKind.GunGame, 2);
            Assert.AreEqual(WeaponCatalog.GunGameLadder[0], m.Get(1).WeaponId);
            Assert.IsFalse(m.SetLoadout(1, WeaponCatalog.TallowMarksman), "no loadouts in gun game");
            double t = AfterProtection;
            for (int i = 0; i < WeaponCatalog.GunGameLadder.Length; i++)
            {
                Assert.AreEqual(WeaponCatalog.GunGameLadder[i], m.Get(1).WeaponId);
                t = Kill(m, 1, 2, t);
                if (m.Phase == MatchPhase.Ended) break;
                t = Respawn(m, 2, t);
                m.Get(2).ProtectedUntil = 0;
            }
            Assert.AreEqual(MatchPhase.Ended, m.Phase);
            Assert.AreEqual(1, m.Result.WinningPlayerId);
        }

        [Test]
        public void SndEliminationWinsRoundAndNextRoundRespawnsAll()
        {
            var m = NewMatch(GameModeKind.SearchAndDestroy, 2); // 1 Alpha attacks round 1
            Team? roundWinner = null;
            m.RoundEnded += w => roundWinner = w;
            double t = Kill(m, 2, 1, AfterProtection);
            Assert.AreEqual(Team.Bravo, roundWinner);
            Assert.AreEqual(MatchPhase.RoundOver, m.Phase);
            Assert.AreEqual(1, m.TeamScore(Team.Bravo));
            m.EverybodyBack = true;
            m.Tick(t + Match.RoundIntermissionSeconds + 0.1);
            Assert.AreEqual(MatchPhase.Running, m.Phase);
            Assert.AreEqual(2, m.Round);
            Assert.AreEqual(Team.Bravo, m.AttackingTeam, "sides swap");
            Assert.IsTrue(m.Get(1).IsAlive);
        }

        [Test]
        public void SndPlantedBombKeepsRoundAliveAfterAttackersDie()
        {
            var m = NewMatch(GameModeKind.SearchAndDestroy, 2);
            Assert.IsFalse(m.PlantBomb(2, 5), "defenders cannot plant");
            Assert.IsTrue(m.PlantBomb(1, 5));
            Assert.AreEqual(Scoring.Capture, m.Get(1).Score);
            Kill(m, 2, 1, 6);
            Assert.AreEqual(MatchPhase.Running, m.Phase, "bomb still ticking");
            Assert.IsTrue(m.DefuseBomb(2, 20));
            Assert.AreEqual(1, m.TeamScore(Team.Bravo));
        }

        [Test]
        public void SndBombDetonationWinsForAttackers()
        {
            var m = NewMatch(GameModeKind.SearchAndDestroy, 2);
            m.Tick(0);
            m.PlantBomb(1, 5);
            m.Tick(5 + m.Rules.BombFuseSeconds);
            Assert.AreEqual(1, m.TeamScore(Team.Alpha));
        }

        [Test]
        public void SndRoundTimeoutWinsForDefenders()
        {
            var m = NewMatch(GameModeKind.SearchAndDestroy, 2);
            m.Tick(m.Rules.RoundTimeSeconds);
            Assert.AreEqual(1, m.TeamScore(Team.Bravo));
        }

        [Test]
        public void SndMatchEndsAtFourRounds()
        {
            var m = NewMatch(GameModeKind.SearchAndDestroy, 2);
            double t = 0;
            while (m.Phase != MatchPhase.Ended && t < 2000)
            {
                m.Tick(t);
                t += 1;
            }
            Assert.AreEqual(MatchPhase.Ended, m.Phase);
            Assert.AreEqual(4, System.Math.Max(m.TeamScore(Team.Alpha), m.TeamScore(Team.Bravo)));
        }

        [Test]
        public void WhenALeaverEmptiesASideTheMatchEndsWithTheScoreAsItStands([Values(GameModeKind.TeamDeathmatch, GameModeKind.SearchAndDestroy)] GameModeKind mode)
        {
            var m = NewMatch(mode, 3); // 1 and 3 Alpha, 2 Bravo
            MatchResult? end = null;
            m.Ended += r => end = r;
            Kill(m, 1, 2, AfterProtection);
            Assert.IsTrue(m.RemovePlayer(3, 20));
            Assert.AreNotEqual(MatchPhase.Ended, m.Phase, "one against one is still a match");
            Assert.IsTrue(m.RemovePlayer(2, 21));
            Assert.AreEqual(MatchPhase.Ended, m.Phase);
            Assert.AreEqual(Team.Alpha, end.Value.WinningTeam);
            Assert.IsFalse(m.RemovePlayer(2, 22), "gone already");
        }

        [Test]
        public void AFreeForAllNeedsTwo()
        {
            var m = NewMatch(GameModeKind.FreeForAll, 3);
            m.RemovePlayer(1, 5);
            Assert.AreEqual(MatchPhase.Running, m.Phase);
            m.RemovePlayer(2, 6);
            Assert.AreEqual(MatchPhase.Ended, m.Phase);
        }

        [Test]
        public void SndTheLastOneStandingWhoLeavesDecidesTheRound()
        {
            var m = NewMatch(GameModeKind.SearchAndDestroy, 4); // Alpha (1, 3) attacks
            double t = Kill(m, 2, 1, AfterProtection);
            Assert.AreEqual(MatchPhase.Running, m.Phase);
            m.RemovePlayer(3, t);
            Assert.AreEqual(MatchPhase.RoundOver, m.Phase, "nobody is left to attack");
            Assert.AreEqual(1, m.TeamScore(Team.Bravo));

            m = NewMatch(GameModeKind.SearchAndDestroy, 4);
            m.PlantBomb(3, 5);
            Kill(m, 2, 1, 6);
            m.RemovePlayer(3, 9);
            Assert.AreEqual(MatchPhase.Running, m.Phase, "the bomb they planted still has to be defused");
        }

        [Test]
        public void ALateOneJoinsTheSmallerTeamAliveAndProtected()
        {
            var m = new Match(MatchRules.For(GameModeKind.TeamDeathmatch));
            m.AddPlayer(0, Team.Alpha);
            m.AddPlayer(1, Team.Bravo);
            m.AddPlayer(2, Team.Alpha);
            m.Start(10);
            m.Tick(8);
            var early = m.AddPlayer(3, Team.None); // while it counts down
            Assert.AreEqual(Team.Bravo, early.Team);
            Assert.AreEqual(10 + m.Rules.SpawnProtectionSeconds, early.ProtectedUntil, 1e-6);
            m.Tick(60);
            var late = m.AddPlayer(4, Team.None);
            Assert.IsTrue(late.IsAlive);
            Assert.IsTrue(late.IsProtected(61));
            Assert.AreEqual(WeaponCatalog.Get(late.WeaponId).MagazineSize, late.AmmoInMag);
        }

        [Test]
        public void NoKillstreaksInGunGameOrSnd()
        {
            Assert.IsFalse(MatchRules.For(GameModeKind.GunGame).KillstreaksEnabled);
            Assert.IsFalse(MatchRules.For(GameModeKind.SearchAndDestroy).KillstreaksEnabled);
            Assert.IsFalse(MatchRules.For(GameModeKind.SearchAndDestroy).RespawnEnabled);
        }
    }

    public class WaveTests
    {
        [Test]
        public void WaveSizes()
        {
            Assert.AreEqual(6, WaveRules.EnemyCount(1));
            Assert.AreEqual(14, WaveRules.EnemyCount(5));
            Assert.AreEqual(0, WaveRules.EnemyCount(0));
        }

        [Test]
        public void CompositionUnlocksTypesByWave()
        {
            for (int w = 1; w <= 20; w++)
            {
                WaveRules.Composition(w, out int s, out int wa, out int b);
                Assert.AreEqual(WaveRules.EnemyCount(w), s + wa + b, "wave " + w);
                if (w < WaveRules.WardenFromWave) Assert.AreEqual(0, wa);
                if (w < WaveRules.BreacherFromWave) Assert.AreEqual(0, b);
                else Assert.GreaterOrEqual(b, 1);
                Assert.Greater(s, 0);
            }
        }

        [Test]
        public void PveHealthRegen()
        {
            var h = PveHealth.Full;
            h.Damage(50);
            h.Tick(3.9f);
            Assert.AreEqual(50f, h.Current, 1e-3);
            h.Tick(1f);
            Assert.Greater(h.Current, 50f);
            h.Damage(500);
            Assert.IsTrue(h.IsDead);
            h.Tick(10);
            Assert.AreEqual(0f, h.Current);
        }
    }
}

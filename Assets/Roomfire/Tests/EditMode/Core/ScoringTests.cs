using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;
using static Roomfire.Tests.MatchTestUtil;

namespace Roomfire.Tests
{
    public class ScoringTests
    {
        [Test]
        public void KillScores100AndCountsKillAndDeath()
        {
            var m = NewMatch(GameModeKind.TeamDeathmatch, 2);
            KillEvent? kill = null;
            m.Killed += e => kill = e;
            Kill(m, 1, 2, AfterProtection);
            Assert.AreEqual(100, m.Get(1).Score);
            Assert.AreEqual(1, m.Get(1).Kills);
            Assert.AreEqual(1, m.Get(2).Deaths);
            Assert.AreEqual(1, m.TeamScore(Team.Alpha));
            Assert.IsTrue(kill.HasValue);
            Assert.AreEqual(1, kill.Value.KillerId);
            Assert.AreEqual(2, kill.Value.VictimId);
            Assert.AreEqual(WeaponCatalog.CorvinRifle, kill.Value.WeaponId);
        }

        [Test]
        public void AssistScores50WithEnoughRecentDamage()
        {
            var m = NewMatch(GameModeKind.FreeForAll, 3);
            m.ProcessShot(Shot(m, 3, 2), AfterProtection, out _); // 30 dmg from 3
            var assists = new List<int>();
            m.Killed += e => assists.AddRange(m.LastAssists);
            Kill(m, 1, 2, AfterProtection + 0.1);
            CollectionAssert.AreEqual(new[] { 3 }, assists);
            Assert.AreEqual(1, m.Get(3).Assists);
            Assert.AreEqual(50, m.Get(3).Score);
            Assert.AreEqual(0, m.Get(1).Assists, "killer never gets an assist");
        }

        [Test]
        public void NoAssistBelowDamageThreshold()
        {
            var m = NewMatch(GameModeKind.FreeForAll, 3);
            m.ApplyExternalDamage(3, 2, 15f, AfterProtection);
            Kill(m, 1, 2, AfterProtection + 0.1);
            Assert.AreEqual(0, m.Get(3).Assists);
        }

        [Test]
        public void NoAssistOutsideWindow()
        {
            var m = NewMatch(GameModeKind.FreeForAll, 3);
            m.ProcessShot(Shot(m, 3, 2), AfterProtection, out _);
            Kill(m, 1, 2, AfterProtection + 11);
            Assert.AreEqual(0, m.Get(3).Assists);
        }

        [Test]
        public void KdRatio()
        {
            Assert.AreEqual(5f, Scoring.KillDeathRatio(5, 0));
            Assert.AreEqual(2.5f, Scoring.KillDeathRatio(5, 2), 1e-5);
            Assert.AreEqual("1.67", Scoring.FormatKd(5, 3));
            Assert.AreEqual("0.00", Scoring.FormatKd(0, 4));
        }

        [Test]
        public void MvpTieBreaks()
        {
            var a = new PlayerState(1, Team.Alpha, 0) { Score = 500, Kills = 4, Deaths = 2 };
            var b = new PlayerState(2, Team.Bravo, 1) { Score = 500, Kills = 5, Deaths = 3 };
            var c = new PlayerState(3, Team.Bravo, 2) { Score = 500, Kills = 5, Deaths = 1 };
            var d = new PlayerState(4, Team.Alpha, 3) { Score = 500, Kills = 5, Deaths = 1 };
            Assert.AreEqual(3, Scoring.SelectMvp(new[] { a, b, c, d }), "fewest deaths, then earliest join");
            Assert.AreEqual(2, Scoring.SelectMvp(new[] { a, b }), "most kills");
            a.Score = 600;
            Assert.AreEqual(1, Scoring.SelectMvp(new[] { a, b, c, d }), "highest score");
            Assert.AreEqual(-1, Scoring.SelectMvp(new PlayerState[0]));
            a.Score = b.Score = 0;
            Assert.AreEqual(-1, Scoring.SelectMvp(new[] { a, b }), "nobody scored");
        }

        [Test]
        public void KillstreaksAtThreeFiveSevenAndResetOnDeath()
        {
            var m = NewMatch(GameModeKind.FreeForAll, 2);
            var earned = new List<Killstreak>();
            m.KillstreakEarned += (id, k) => { if (id == 1) earned.Add(k); };
            double t = AfterProtection;
            for (int i = 0; i < 7; i++)
            {
                t = Kill(m, 1, 2, t);
                t = Respawn(m, 2, t);
                m.Get(2).ProtectedUntil = 0;
            }
            CollectionAssert.AreEqual(new[] { Killstreak.RoomScan, Killstreak.Overcharge, Killstreak.SentryDrop }, earned);
            Assert.AreEqual(7, m.Get(1).Streak);
            Kill(m, 2, 1, t);
            Assert.AreEqual(0, m.Get(1).Streak);
            Assert.AreEqual(7, m.Get(1).BestStreak);
        }

        [Test]
        public void XpAndLevels()
        {
            Assert.AreEqual(1200 + 100 + 500, Progression.MatchXp(1200, true, true));
            Assert.AreEqual(1200 + 100, Progression.MatchXp(1200, false, true));
            Assert.AreEqual(300, Progression.MatchXp(300, true, false), "no win bonus for leaving");
            Assert.AreEqual(850 + 100, Progression.RunXp(850, 14), "a solo run counts as a match that nobody won");
            Assert.AreEqual(0, Progression.RunXp(0, 0), "standing there until it is over earns nothing");
            Assert.AreEqual(1000, Progression.XpToAdvance(1));
            Assert.AreEqual(1250, Progression.XpToAdvance(2));
            Assert.AreEqual(1, Progression.LevelForXp(999));
            Assert.AreEqual(2, Progression.LevelForXp(1000));
            Assert.AreEqual(3, Progression.LevelForXp(2250, out long into));
            Assert.AreEqual(0, into);
            Assert.AreEqual(Progression.MaxLevel, Progression.LevelForXp(long.MaxValue / 2));
        }
    }
}

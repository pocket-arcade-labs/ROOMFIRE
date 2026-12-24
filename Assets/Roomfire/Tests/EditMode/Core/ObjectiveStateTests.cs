using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class ObjectiveStateTests
    {
        private static readonly V3 A = new V3(0f, 0f, 0f), B = new V3(6f, 0f, 0f);

        private static ObjectiveState RoundTrip(ObjectiveState s)
        {
            var w = new ByteWriter(new byte[1200]);
            s.Write(ref w);
            var r = new ByteReader(w.Buffer, w.Length);
            var o = new ObjectiveState();
            o.Read(ref r);
            Assert.That(r.Remaining, Is.EqualTo(0));
            return o;
        }

        [Test]
        public void Domination_ProgressAndOwnersSurviveTheWire()
        {
            var m = MatchTestUtil.NewMatch(GameModeKind.Domination, 2);
            var t = new ObjectiveTracker(m, ObjectiveLayout.FromBases(A, B));
            var list = new List<ObjectivePlayer> { new ObjectivePlayer { Id = 1, Feet = new V3(3f, 0f, 0f) } };
            double now = 0;
            for (int i = 0; i < 25; i++) { now += 0.1; t.Tick(now, 0.1, list); }
            var s = new ObjectiveState();
            s.Capture(m, t, now);
            var o = RoundTrip(s);
            Assert.That(o.Mode, Is.EqualTo(GameModeKind.Domination));
            Assert.That(o.ZoneClaimant[1], Is.EqualTo(Team.Alpha));
            Assert.That(o.ZoneProgress[1], Is.EqualTo(0.5f).Within(0.01f));
        }

        [Test]
        public void Ctf_CarrierAndFlagPositionSurviveTheWire()
        {
            var s = new ObjectiveState { Mode = GameModeKind.CaptureTheFlag };
            s.Flag[2] = FlagState.Carried; s.FlagCarrier[2] = 3; s.FlagPos[2] = new V3(1.5f, 0f, -2f);
            s.FlagCarrier[1] = -1;
            var o = RoundTrip(s);
            Assert.That(o.Flag[2], Is.EqualTo(FlagState.Carried));
            Assert.That(o.FlagCarrier[2], Is.EqualTo(3));
            Assert.That(o.FlagCarrier[1], Is.EqualTo(-1));
            Assert.That(o.FlagPos[2].Z, Is.EqualTo(-2f).Within(0.01f));
        }

        [Test]
        public void KillConfirmed_TagsSurviveTheWire()
        {
            var s = new ObjectiveState { Mode = GameModeKind.KillConfirmed };
            s.Tags.Add(new TagView { Id = 300, VictimTeam = Team.Bravo, Pos = new V3(2f, 0f, 1f) });
            var o = RoundTrip(s);
            Assert.That(o.Tags.Count, Is.EqualTo(1));
            Assert.That(o.Tags[0].Id, Is.EqualTo(300));
            Assert.That(o.Tags[0].VictimTeam, Is.EqualTo(Team.Bravo));
        }

        [Test]
        public void SearchAndDestroy_BombStateSurvivesTheWire()
        {
            var s = new ObjectiveState
            {
                Mode = GameModeKind.SearchAndDestroy, Round = 3, Attacking = Team.Bravo, Planted = true,
                PlantSite = 1, DefuseProgress = 0.4f, RoundSecondsLeft = 31.5f, RoundStart = 80412.125,
            };
            var o = RoundTrip(s);
            Assert.That(o.Round, Is.EqualTo(3));
            Assert.That(o.Attacking, Is.EqualTo(Team.Bravo));
            Assert.That(o.Planted, Is.True);
            Assert.That(o.PlantSite, Is.EqualTo(1));
            Assert.That(o.DefuseProgress, Is.EqualTo(0.4f).Within(0.01f));
            Assert.That(o.RoundSecondsLeft, Is.EqualTo(31.5f));
            Assert.That(o.RoundStart, Is.EqualTo(80412.125));
        }
    }
}

using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class RecapPlannerTests
    {
        private const double Bpm = 120; // 0.5 s beats
        private const double Eps = 1e-6;

        private static List<TimeRange> Footage(params double[] bounds)
        {
            var list = new List<TimeRange>();
            for (int i = 0; i < bounds.Length; i += 2) list.Add(new TimeRange(bounds[i], bounds[i + 1]));
            return list;
        }

        private static void AssertWellFormed(RecapPlan plan, List<TimeRange> footage)
        {
            double sum = 0, prevEnd = double.NegativeInfinity;
            foreach (var c in plan.Clips)
            {
                double beats = c.Duration / plan.BeatSeconds;
                Assert.That(beats, Is.EqualTo(System.Math.Round(beats)).Within(1e-6), "clip is a whole number of beats");
                Assert.That(beats, Is.GreaterThanOrEqualTo(RecapPlanner.MinBeatsPerClip - Eps));
                Assert.That(c.SourceStart, Is.GreaterThanOrEqualTo(prevEnd - Eps), "chronological, no overlap");
                bool inside = footage.Exists(r => c.SourceStart >= r.Start - Eps && c.SourceEnd <= r.End + Eps);
                Assert.That(inside, "clip lies inside one kept footage range");
                prevEnd = c.SourceEnd;
                sum += c.Duration;
            }
            Assert.That(plan.MomentsSeconds, Is.EqualTo(sum).Within(Eps));
            Assert.That(plan.MomentsSeconds, Is.LessThanOrEqualTo(RecapPlanner.MaxMoments + Eps));
        }

        [Test]
        public void NoFootage_GivesEmptyPlan()
        {
            var plan = RecapPlanner.Plan(new List<Moment> { new Moment(5, MomentKind.Kill) }, new List<TimeRange>(), Bpm);
            Assert.That(plan.Clips, Is.Empty);
            Assert.That(plan.TotalSeconds, Is.EqualTo(4.0).Within(Eps), "cards only: 0.5 + 1.5 + 2");
        }

        [Test]
        public void NoMoments_UsesTheEndOfTheMatch()
        {
            var footage = Footage(0, 600);
            var plan = RecapPlanner.Plan(new List<Moment>(), footage, Bpm);
            AssertWellFormed(plan, footage);
            Assert.That(plan.MomentsSeconds, Is.EqualTo(15).Within(Eps));
            Assert.That(plan.Clips[plan.Clips.Count - 1].SourceEnd, Is.EqualTo(600).Within(Eps));
        }

        [Test]
        public void SingleKill_IsPaddedToMinimumLength_AndKeepsTheKill()
        {
            var footage = Footage(0, 600);
            var plan = RecapPlanner.Plan(new List<Moment> { new Moment(300, MomentKind.Kill) }, footage, Bpm);
            AssertWellFormed(plan, footage);
            Assert.That(plan.MomentsSeconds, Is.GreaterThanOrEqualTo(RecapPlanner.MinMoments - Eps));
            Assert.That(plan.Clips.Exists(c => c.SourceStart <= 300 && c.SourceEnd >= 300));
        }

        [TestCase(0.008, true)]
        [TestCase(0.2, true)]
        [TestCase(1.0, false)]
        public void TheKillThatEndsTheMatch_LiesJustAfterTheLastPicture(double late, bool shown)
        {
            var footage = Footage(0, 600);
            var plan = RecapPlanner.Plan(new List<Moment> { new Moment(100, MomentKind.Kill), new Moment(600 + late, MomentKind.FinalKill) }, footage, Bpm);
            AssertWellFormed(plan, footage);
            Assert.That(plan.Clips.Exists(c => c.SourceEnd > 600 - 0.51), Is.EqualTo(shown));
        }

        [Test]
        public void ManyKills_StayWithinMaximum_AndAlwaysIncludeTheFinalKill()
        {
            var moments = new List<Moment>();
            for (int i = 1; i <= 40; i++) moments.Add(new Moment(i * 14.0, MomentKind.Kill));
            moments.Add(new Moment(590, MomentKind.FinalKill));
            var footage = Footage(0, 600);
            var plan = RecapPlanner.Plan(moments, footage, Bpm);
            AssertWellFormed(plan, footage);
            Assert.That(plan.MomentsSeconds, Is.GreaterThanOrEqualTo(RecapPlanner.MinMoments - Eps));
            Assert.That(plan.Clips.Exists(c => c.SourceStart <= 590 && c.SourceEnd >= 590), "final kill shown");
        }

        [Test]
        public void CloseKills_AreMergedIntoOneCut_AndOutrankSingleKills()
        {
            var moments = new List<Moment>
            {
                new Moment(100, MomentKind.Kill), new Moment(101.5, MomentKind.Kill), new Moment(102.5, MomentKind.Kill),
            };
            for (int i = 0; i < 20; i++) moments.Add(new Moment(200 + i * 10, MomentKind.Kill));
            var footage = Footage(0, 600);
            var plan = RecapPlanner.Plan(moments, footage, Bpm);
            AssertWellFormed(plan, footage);
            var triple = plan.Clips.Find(c => c.SourceStart <= 100 && c.SourceEnd >= 102.5);
            Assert.That(triple.Duration, Is.GreaterThan(0), "triple kill is one continuous cut");
        }

        [Test]
        public void MomentsOutsideKeptFootage_AreIgnored()
        {
            var footage = Footage(10, 20, 100, 140);
            var moments = new List<Moment> { new Moment(50, MomentKind.FinalKill), new Moment(120, MomentKind.Kill) };
            var plan = RecapPlanner.Plan(moments, footage, Bpm);
            AssertWellFormed(plan, footage);
            Assert.That(plan.Clips.TrueForAll(c => c.SourceStart >= 100 - Eps));
            Assert.That(plan.Clips.Exists(c => c.SourceStart <= 120 && c.SourceEnd >= 120));
        }

        [Test]
        public void WhatTheMenuCovered_IsLeftOut()
        {
            var covered = Footage(50, 58, 95, 99);
            var open = RecapPlanner.Without(Footage(0, 60, 61, 120), covered);
            Assert.That(open, Is.EqualTo(Footage(0, 50, 58, 60, 61, 95, 99, 120)));
            // A kill just after RESUME: it starts there, and what went before the menu makes up the length.
            var plan = RecapPlanner.Plan(new List<Moment> { new Moment(100, MomentKind.Kill) }, open, Bpm);
            AssertWellFormed(plan, open);
            Assert.That(plan.Clips.Exists(c => c.SourceStart >= 99 - Eps && c.SourceEnd >= 100), "the kill is shown");
            Assert.That(plan.MomentsSeconds, Is.GreaterThanOrEqualTo(RecapPlanner.MinMoments - plan.BeatSeconds));
        }

        [Test]
        public void WhatIsCoveredToTheEnd_OrFromTheStart_IsLeftOut()
        {
            Assert.That(RecapPlanner.Without(Footage(10, 20), Footage(5, 12, 11, 13, 18, 30)), Is.EqualTo(Footage(13, 18)));
            Assert.That(RecapPlanner.Without(Footage(10, 20), Footage(9, 21)), Is.Empty);
            Assert.That(RecapPlanner.Without(Footage(10, 20), new List<TimeRange>()), Is.EqualTo(Footage(10, 20)));
        }

        [Test]
        public void NoMoments_AndTheMenuOpenAlmostToTheEnd_UsesWhatWasBefore()
        {
            var footage = Footage(0, 300, 320, 320.2);
            var plan = RecapPlanner.Plan(new List<Moment>(), footage, Bpm);
            AssertWellFormed(plan, footage);
            Assert.That(plan.MomentsSeconds, Is.EqualTo(15).Within(Eps));
            Assert.That(plan.Clips[plan.Clips.Count - 1].SourceEnd, Is.EqualTo(300).Within(Eps));
        }

        [Test]
        public void ShortFootage_UsesWhatExists()
        {
            var footage = Footage(0, 6);
            var plan = RecapPlanner.Plan(new List<Moment> { new Moment(3, MomentKind.Kill) }, footage, Bpm);
            AssertWellFormed(plan, footage);
            Assert.That(plan.MomentsSeconds, Is.LessThanOrEqualTo(6 + Eps));
            Assert.That(plan.MomentsSeconds, Is.GreaterThanOrEqualTo(1.0 - Eps));
        }

        [Test]
        public void Accuracy_CountsShotsAndHits()
        {
            var match = MatchTestUtil.NewMatch(GameModeKind.FreeForAll, 2);
            double t = MatchTestUtil.AfterProtection;
            Assert.That(match.ProcessShot(MatchTestUtil.Shot(match, 1, 2), t, out _), Is.EqualTo(ShotVerdict.Accepted));
            Assert.That(match.ProcessShot(MatchTestUtil.Shot(match, 1, -1), t + 1, out _), Is.EqualTo(ShotVerdict.Accepted));
            var p = match.Get(1);
            Assert.That(p.ShotsFired, Is.EqualTo(2));
            Assert.That(p.ShotsHit, Is.EqualTo(1));
            Assert.That(p.Accuracy, Is.EqualTo(0.5f).Within(1e-6));
        }
    }
}

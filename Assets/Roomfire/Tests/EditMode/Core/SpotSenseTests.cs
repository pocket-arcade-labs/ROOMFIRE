using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class SpotSenseTests
    {
        private const double Frame = 1.0 / 60;
        private double _now;
        private SpotSense _spot;

        [SetUp]
        public void AKnownSpot()
        {
            _now = 100;
            _spot = new SpotSense();
            _spot.Renew();
            Assert.That(Run(1, seen: true), "the anchor is seen, so the origin is where it is");
        }

        /// <summary>Lets time pass, and says whether the anchor's place counted at the end.</summary>
        private bool Run(double seconds, bool roomLost = false, bool there = true, bool seen = false)
        {
            bool known = false;
            for (double end = _now + seconds; _now < end;)
            {
                _now += Frame;
                known = _spot.Tick(roomLost, there, seen, _now);
            }
            return known;
        }

        [Test]
        public void AnAnchorBehindThePlayer_SaysNothing()
        {
            Run(60);
            Assert.That(_spot.Lost, Is.False);
            Assert.That(_spot.Gone, Is.False);
        }

        [Test]
        public void InTheRoomAgainWithoutTheSpot_ItIsLost_AndAfterAWhileGone()
        {
            Run(2, roomLost: true);
            Assert.That(_spot.Lost);
            Assert.That(_spot.Gone, Is.False, "nobody can tell before the phone sees the room again");
            Run(SpotSense.GoneSeconds - 0.2);
            Assert.That(_spot.Lost);
            Assert.That(_spot.Gone, Is.False, "it may still come back");
            Run(0.4);
            Assert.That(_spot.Gone);
            _spot.Renew();
            Run(5);
            Assert.That(_spot.Lost, Is.False, "it goes on from where it believes it is");
            Assert.That(_spot.Gone, Is.False);
        }

        [Test]
        public void TheSpotIsFoundAgain()
        {
            Run(2, roomLost: true);
            Run(1);
            Assert.That(Run(0.1, seen: true));
            Assert.That(_spot.Lost, Is.False);
            Run(10);
            Assert.That(_spot.Lost, Is.False);
            Assert.That(_spot.Gone, Is.False);
        }

        [Test]
        public void AnAnchorThePhoneThrewAway_IsGoneAsSoonAsItSeesTheRoom()
        {
            Run(2, roomLost: true, there: false);
            Assert.That(_spot.Gone, Is.False);
            Run(0.1, there: false);
            Assert.That(_spot.Gone);
        }

        [Test]
        public void BackFromACall_WhatTheAnchorSaidBeforeDoesNotCount()
        {
            _now += 40; // no frames meanwhile
            _spot.Return(_now);
            Assert.That(Run(0.3, seen: true), Is.False);
            Assert.That(_spot.Lost, "it may have been carried off");
            Run(0.5);
            Assert.That(_spot.Lost, "the first news: not found yet");
            Assert.That(Run(0.1, seen: true));
            Assert.That(_spot.Lost, Is.False);
        }

        [Test]
        public void BackFromACall_ALongFirstFrameIsStillOld()
        {
            _spot.Return(_now);
            _now += 2;
            Assert.That(_spot.Tick(false, true, true, _now), Is.False);
            Assert.That(Run(0.5, seen: true));
        }

        [Test]
        public void ASpotThatWasNeverSeen_IsNeverMissed()
        {
            _spot.Renew();
            _spot.Return(_now);
            Run(2, roomLost: true);
            Run(20);
            Assert.That(_spot.Lost, Is.False);
            Assert.That(_spot.Gone, Is.False);
        }
    }
}

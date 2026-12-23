using System;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class WayMarkTests
    {
        private static float Sin(double degrees) => (float)Math.Sin(degrees * Math.PI / 180.0);
        private static float Cos(double degrees) => (float)Math.Cos(degrees * Math.PI / 180.0);

        /// <summary>Turn from north to something that lies this many degrees round to the right.</summary>
        private static float TurnTo(double degrees, float last = 0f) => WayMark.Turn(0f, 1f, Sin(degrees), Cos(degrees), last);

        [Test]
        public void Turn_IsTheShorterWayFromTheHeading()
        {
            Assert.That(TurnTo(0), Is.EqualTo(0f).Within(1e-3));
            Assert.That(TurnTo(70), Is.EqualTo(70f).Within(1e-3));
            Assert.That(TurnTo(-110), Is.EqualTo(-110f).Within(1e-3));
            Assert.That(TurnTo(200), Is.EqualTo(-160f).Within(1e-3));
            // Facing south-east, something in the south-west is a quarter turn to the right.
            Assert.That(WayMark.Turn(1f, -1f, -1f, -1f, 0f), Is.EqualTo(90f).Within(1e-3));
            // The heading and the thing on two sides of south: not the long way round.
            Assert.That(WayMark.Turn(Sin(170), Cos(170), Sin(-170), Cos(-170), 0f), Is.EqualTo(20f).Within(1e-3));
        }

        [Test]
        public void SomethingBehind_KeepsItsSide_UntilItIsWellRoundTheOther()
        {
            Assert.That(TurnTo(-175, 178f), Is.EqualTo(185f).Within(1e-3));
            Assert.That(TurnTo(-161, 185f), Is.EqualTo(199f).Within(1e-3));
            Assert.That(TurnTo(-155, 199f), Is.EqualTo(-155f).Within(1e-3));
            Assert.That(TurnTo(175, -178f), Is.EqualTo(-185f).Within(1e-3));
            Assert.That(TurnTo(150, -199f), Is.EqualTo(150f).Within(1e-3));
        }

        [Test]
        public void Mark_StandsOnTheSideToTurnTo()
        {
            float floor = WayMark.Height(1f, -1.35f); // a metre ahead on the floor, the phone at chest height
            Assert.That(floor, Is.EqualTo(-53.47f).Within(0.01));
            Assert.That(Math.Abs(WayMark.Angle(0f, floor, 0f)), Is.EqualTo(180f).Within(1e-3), "ahead on the floor: at the bottom");
            Assert.That(WayMark.Angle(0f, 40f, 0f), Is.EqualTo(0f).Within(1e-3), "overhead: at the top");
            Assert.That(WayMark.Angle(90f, 0f, 0f), Is.EqualTo(90f).Within(1e-3));
            Assert.That(WayMark.Angle(175f, -20f, 0f), Is.InRange(90f, 100f), "behind on the right: at the right, not at the bottom");
            Assert.That(WayMark.Angle(185f, -20f, 0f), Is.InRange(90f, 100f));
            Assert.That(WayMark.Angle(-175f, -20f, 0f), Is.InRange(-100f, -90f));
            // The phone leans 30 degrees to the right: the room, and the mark with it, leans to the left on it.
            Assert.That(WayMark.Angle(0f, 40f, 30f), Is.EqualTo(-30f).Within(1e-3));
        }

        [Test]
        public void Nearness_GrowsUpToThePlayersFeet_AndSaysWhenItStrikes()
        {
            Assert.That(WayMark.Nearness(5f), Is.EqualTo(0f));
            Assert.That(WayMark.Nearness(WayMark.FarMeters), Is.EqualTo(0f).Within(1e-4));
            Assert.That(WayMark.Nearness(0.3f), Is.EqualTo(1f));
            Assert.That(WayMark.Nearness(2f), Is.InRange(0.4f, 0.55f));
            // Red before a Breacher's reach (1.1 m), white while a Warden keeps its distance.
            Assert.That(WayMark.Nearness(1.15f), Is.GreaterThanOrEqualTo(WayMark.Strikes));
            Assert.That(WayMark.Nearness(1.8f), Is.LessThan(WayMark.Strikes));
        }
    }
}

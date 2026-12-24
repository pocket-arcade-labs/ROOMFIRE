using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class RoomScanTests
    {
        private const double Frame = 0.05;

        private static bool For(RoomScan scan, double seconds, bool knows = true, RoomTrouble trouble = RoomTrouble.None, bool floor = false, int walls = 0)
        {
            bool over = false;
            for (double t = 0.0; t < seconds - Frame / 2; t += Frame) over = scan.Tick(knows, trouble, floor, walls, Frame);
            return over;
        }

        private static RoomScan Begun()
        {
            var scan = new RoomScan();
            scan.Begin();
            return scan;
        }

        [Test]
        public void AsksForTheFloorAndThenForWalls()
        {
            var scan = Begun();
            Assert.IsFalse(For(scan, 1.0));
            Assert.AreEqual(ScanStep.Floor, scan.Step);
            Assert.IsFalse(For(scan, Frame, floor: true));
            Assert.AreEqual(ScanStep.Walls, scan.Step);
            Assert.IsFalse(For(scan, 1.0, floor: true, walls: 1));
            Assert.IsTrue(For(scan, Frame, floor: true, walls: RoomScan.WallsWanted));
        }

        [Test]
        public void WallsAloneAreNotEnough()
        {
            var scan = Begun();
            Assert.IsFalse(For(scan, 2.0, walls: 3));
            Assert.AreEqual(ScanStep.Floor, scan.Step);
        }

        [Test]
        public void GoesOnWithWhatThereIsWhenItsTimeIsUp()
        {
            var scan = Begun();
            Assert.IsFalse(For(scan, RoomScan.TimeoutSeconds - 1.0));
            Assert.AreEqual(1.0, scan.TimeLeft, 0.01);
            Assert.IsTrue(For(scan, 1.0 + Frame));
            Assert.AreEqual(0.0, scan.TimeLeft);
            scan.Begin();
            Assert.AreEqual(RoomScan.TimeoutSeconds, scan.TimeLeft);
        }

        [Test]
        public void NoRunStartsOnAPhoneThatDoesNotKnowWhereItIs()
        {
            var scan = Begun();
            Assert.IsFalse(For(scan, RoomScan.TimeoutSeconds * 3, knows: false, trouble: RoomTrouble.Dark));
            Assert.AreEqual(ScanStep.Dark, scan.Step);
            Assert.AreEqual(RoomScan.TimeoutSeconds, scan.TimeLeft, "the time in the dark counts");
            // Also not in a room it had found before a call.
            Assert.IsFalse(For(scan, 1.0, knows: false, trouble: RoomTrouble.Unknown, floor: true, walls: 4));
            Assert.IsTrue(For(scan, Frame, floor: true, walls: 4));
        }

        [Test]
        public void AQuickTurnIsNoTrouble()
        {
            var scan = Begun();
            For(scan, 1.0);
            For(scan, RoomScan.TroubleSeconds - 0.1, trouble: RoomTrouble.Fast);
            Assert.AreEqual(ScanStep.Floor, scan.Step);
            For(scan, Frame);
            For(scan, RoomScan.TroubleSeconds - 0.1, trouble: RoomTrouble.Fast);
            Assert.AreEqual(ScanStep.Floor, scan.Step, "the time of the turn before still counts");
            For(scan, 0.3, trouble: RoomTrouble.Fast);
            Assert.AreEqual(ScanStep.Fast, scan.Step);
        }

        [Test]
        public void WhatIsWrongCanBeRead()
        {
            var scan = Begun();
            For(scan, 1.0, false, RoomTrouble.Plain);
            Assert.AreEqual(ScanStep.Plain, scan.Step);
            For(scan, 0.5, floor: true);
            Assert.AreEqual(ScanStep.Plain, scan.Step, "gone before it could be read");
            For(scan, RoomScan.ReadSeconds, floor: true);
            Assert.AreEqual(ScanStep.Walls, scan.Step);
        }

        [Test]
        public void EveryTroubleThatThePhoneNamesHasItsWords()
        {
            foreach (var (trouble, step) in new[]
            {
                (RoomTrouble.Dark, ScanStep.Dark), (RoomTrouble.Fast, ScanStep.Fast), (RoomTrouble.Plain, ScanStep.Plain),
                (RoomTrouble.NoCamera, ScanStep.NoCamera), (RoomTrouble.Unknown, ScanStep.Floor),
            })
            {
                var scan = Begun();
                For(scan, 1.0, false, trouble);
                Assert.AreEqual(step, scan.Step, trouble.ToString());
            }
        }
    }
}

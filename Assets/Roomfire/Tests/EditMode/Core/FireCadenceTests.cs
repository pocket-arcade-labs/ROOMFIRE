using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class FireCadenceTests
    {
        /// <summary>Holds the trigger for <paramref name="seconds"/> at a fixed frame rate; returns the shots fired.</summary>
        private static int HoldTrigger(double rpm, double fps, double seconds)
        {
            var cadence = new FireCadence();
            double interval = 60.0 / rpm;
            int shots = 0;
            int frames = (int)System.Math.Round(seconds * fps);
            for (int f = 0; f < frames; f++)
            {
                double now = f / fps;
                if (!cadence.Ready(now)) continue;
                cadence.Fire(now, interval);
                shots++;
            }
            return shots;
        }

        [Test]
        public void AutomaticsFireAtTheirRateAt30And60Fps([Values(30.0, 60.0)] double fps)
        {
            for (int id = WeaponCatalog.WaspSidearm; id <= WeaponCatalog.MorrowLmg; id++)
            {
                var w = WeaponCatalog.Get(id);
                if (w.FireMode != FireMode.Auto) continue;
                int shots = HoldTrigger(w.RoundsPerMinute, fps, 60.0);
                Assert.That(shots, Is.InRange((int)w.RoundsPerMinute - 1, (int)w.RoundsPerMinute + 1),
                    WeaponCatalog.DisplayNames[id] + " at " + fps + " fps");
            }
        }

        [Test]
        public void NeverFiresTwiceInOneFrame()
        {
            // 850 RPM is 70.6 ms a shot; at 10 fps each 100 ms frame may fire once, no catch-up burst.
            Assert.AreEqual(100, HoldTrigger(850, 10, 10));
        }

        [Test]
        public void PauseRestartsTheSchedule()
        {
            var c = new FireCadence();
            Assert.IsTrue(c.Ready(0));
            c.Fire(0, 0.1);
            Assert.IsFalse(c.Ready(0.09));
            Assert.IsTrue(c.Ready(1.0));
            c.Fire(1.0, 0.1);
            Assert.IsFalse(c.Ready(1.09), "a late shot schedules from when it fired, not from when it was due");
            Assert.IsTrue(c.Ready(1.1));
        }

        [Test]
        public void CarriesTheLateFractionOfAFrame()
        {
            var c = new FireCadence();
            c.Fire(0, 0.1);
            c.Fire(0.116, 0.1);
            Assert.IsTrue(c.Ready(0.2), "next shot is due 0.1 s after the last was due, not after it fired");
        }

        [Test]
        public void HoldAndResetGateFiring()
        {
            var c = new FireCadence();
            c.Hold(5, 0.25);
            Assert.IsFalse(c.Ready(5.2));
            Assert.IsTrue(c.Ready(5.25));
            c.Reset();
            Assert.IsTrue(c.Ready(0));
        }
    }
}

using System;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    /// <summary>A recording's sound stays beside its picture, whatever the microphone or the phone's output does meanwhile.</summary>
    public sealed class SoundClockTests
    {
        private const int Rate = 48000, Channels = 2;

        /// <summary>
        /// Films ten seconds at 60 frames a second of a microphone that hears only while <paramref name="hears"/> says so, and
        /// returns where in the video what it heard at <paramref name="at"/> lies (s); the video's sound is as long as its picture.
        /// </summary>
        private static double PlaceOf(double at, Func<double, bool> hears, bool startedAnew = false)
        {
            var clock = new SoundClock(Rate, Channels);
            clock.Begin();
            long waiting = 0, given = 0;
            double place = -1;
            bool heard = false;
            const double frame = 1 / 60.0;
            for (int f = 1; f <= 600; f++)
            {
                double now = f * frame;
                if (hears(now)) waiting += (long)(frame * Rate) * Channels;
                else if (startedAnew) heard = false;
                int left = clock.Due(now, waiting, heard ? RecordingFormat.SoundSlack : 0);
                if (waiting > 0) heard = true;
                for (int n, pieces = 0; left > 0; left -= n)
                {
                    Assert.That(++pieces, Is.LessThan(200), "it never ends");
                    int most = Math.Min(left, 1024);
                    n = clock.Silence(most);
                    if (n == 0)
                    {
                        n = (int)Math.Min(waiting, most);
                        Assert.That(n, Is.GreaterThan(0), "there is less than was said");
                        if (place < 0 && now >= at) place = (double)given / Rate / Channels;
                        waiting -= n;
                        clock.Gave(n);
                    }
                    given += n;
                }
            }
            Assert.That((double)given / Rate / Channels, Is.EqualTo(10).Within(RecordingFormat.SoundSlack + 0.02), "as long as the picture");
            return place;
        }

        [Test]
        public void SoundThatComesInTimeKeepsItsPlace() => Assert.That(PlaceOf(5, _ => true), Is.EqualTo(5).Within(0.02));

        [Test]
        public void AMicrophoneThatHearsAMomentLateIsNotTooEarly() =>
            Assert.That(PlaceOf(5, t => t > 0.2), Is.EqualTo(5).Within(0.02), "0.2 s is less than may be on its way");

        [Test]
        public void AMicrophoneThatIsStartedAnewIsNotTooEarlyEither()
        {
            // Earbuds are connected after three seconds, and it takes the phone until the fourth.
            Assert.That(PlaceOf(6, t => t < 3 || t > 4, startedAnew: true), Is.EqualTo(6).Within(0.02));
            Assert.That(PlaceOf(6, t => t < 3 || t > 4), Is.EqualTo(6).Within(RecordingFormat.SoundSlack + 0.02));
        }

        [Test]
        public void AMicrophoneThatNeverHearsLeavesATrackOfSilence() => Assert.That(PlaceOf(0, _ => false), Is.EqualTo(-1));
    }
}

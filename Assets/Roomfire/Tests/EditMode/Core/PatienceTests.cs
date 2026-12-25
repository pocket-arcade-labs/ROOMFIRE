using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    /// <summary>A microphone that another app holds is asked for again and again, but does not hold the game up all the time.</summary>
    public sealed class PatienceTests
    {
        [Test]
        public void ASilentMicrophoneIsStartedAnewLessAndLessOften()
        {
            var patience = new Patience();
            patience.From(100);
            var at = new List<int>();
            for (int s = 0; s <= 120; s++)
                if (patience.IsOver(100 + s)) at.Add(s);
            Assert.That(at, Is.EqualTo(new[] { 3, 9, 21, 45, 75, 105 }));
            Assert.That(patience.Tries, Is.EqualTo(6));
        }

        [Test]
        public void OneThatIsHeardAndFallsSilentIsStartedAnewAfterThreeSeconds()
        {
            var patience = new Patience();
            patience.From(0);
            Assert.That(patience.IsOver(3), Is.True);
            Assert.That(patience.IsOver(8.9), Is.False);
            patience.From(8.9);
            Assert.That(patience.Tries, Is.Zero);
            Assert.That(patience.IsOver(11.8), Is.False);
            Assert.That(patience.IsOver(11.9), Is.True);
        }
    }
}

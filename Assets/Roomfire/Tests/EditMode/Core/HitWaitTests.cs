using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class HitWaitTests
    {
        [Test]
        public void HalfAndAllOfTheShots()
        {
            var w = new HitWait();
            Assert.That(w.ToString(), Is.EqualTo("none"));
            Assert.That(w.Within(0.5f), Is.NaN);
            foreach (var s in new[] { 0.040, 0.020, 0.090, 0.030 }) w.Add(s);
            Assert.That(w.Within(0.5f), Is.EqualTo(30f).Within(0.01f));
            Assert.That(w.Within(0.75f), Is.EqualTo(40f).Within(0.01f));
            Assert.That(w.Within(1f), Is.EqualTo(90f).Within(0.01f));
            Assert.That(w.ToString(), Is.EqualTo("4, half within 30 ms, all within 90 ms"));
        }

        [Test]
        public void OnlyTheLastOnesCount_AndANewMatchBeginsWithNone()
        {
            var w = new HitWait();
            w.Add(0.5);
            for (int i = 0; i < HitWait.Kept; i++) w.Add(0.01);
            Assert.That(w.Count, Is.EqualTo(HitWait.Kept));
            Assert.That(w.Within(1f), Is.EqualTo(10f).Within(0.01f));
            w.Clear();
            Assert.That(w.Count, Is.Zero);
            w.Add(0.07);
            Assert.That(w.ToString(), Is.EqualTo("1, half within 70 ms, all within 70 ms"));
        }
    }
}

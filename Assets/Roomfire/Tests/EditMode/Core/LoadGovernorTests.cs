using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    /// <summary>A slow or hot phone draws less, and only as long as it has to (DECISIONS 164).</summary>
    public class LoadGovernorTests
    {
        /// <summary>A phone that needs so long for a picture: the CPU always the same, the GPU by the picture's size.</summary>
        private sealed class Phone
        {
            public float CpuMs = 8f, GpuMs = 8f;
            public bool TellsGpu = true;
            public PhoneHeat Heat;
            public readonly LoadGovernor Load = new LoadGovernor();

            public float Asked => Load.FewerPictures ? LoadGovernor.CoolFps : 60f;
            public float Gpu => GpuMs * Load.Size * Load.Size;
            public float Fps => System.Math.Min(Asked, 1000f / System.Math.Max(CpuMs, Gpu));

            /// <summary>Plays on; the number of changes meanwhile.</summary>
            public int Play(int seconds)
            {
                int changes = 0;
                for (int i = 0; i < seconds; i++)
                    if (Load.Second(Heat, true, Fps, TellsGpu ? Gpu : 0f, Asked)) changes++;
                return changes;
            }
        }

        [Test]
        public void AFastCoolPhoneIsLeftAlone()
        {
            var p = new Phone();
            Assert.That(p.Play(1200), Is.EqualTo(0));
            Assert.That(p.Load.Size, Is.EqualTo(1f));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ASlowPhoneDrawsASmallerPictureUntilItKeepsUp(bool tellsGpu)
        {
            var little = new Phone { GpuMs = 21f, TellsGpu = tellsGpu };
            little.Play(30);
            Assert.That(little.Load.Step, Is.EqualTo(1));
            Assert.That(little.Fps, Is.EqualTo(60f));

            var much = new Phone { GpuMs = 32f, TellsGpu = tellsGpu };
            much.Play(30);
            Assert.That(much.Load.Step, Is.EqualTo(2));
            Assert.That(much.Fps, Is.EqualTo(60f));

            // Still slow, but faster than before: it stays. The pictures are never halved for speed alone.
            var most = new Phone { GpuMs = 48f, TellsGpu = tellsGpu };
            most.Play(100);
            Assert.That(most.Load.Step, Is.EqualTo(2));
            Assert.That(most.Load.FewerPictures, Is.False);
        }

        [Test]
        public void APhoneThatWaitsForSomethingElseKeepsItsPicture()
        {
            var told = new Phone { CpuMs = 25f };
            Assert.That(told.Play(600), Is.EqualTo(0), "the GPU has time left");

            // Nobody says what the time goes into: tried once, and never again.
            var untold = new Phone { CpuMs = 25f, TellsGpu = false };
            untold.Play(40);
            Assert.That(untold.Load.Step, Is.EqualTo(0));
            Assert.That(untold.Load.Why, Is.EqualTo("no faster"));
            Assert.That(untold.Play(1200), Is.EqualTo(0));
        }

        [Test]
        public void ItTriesTheFullPictureAgainAndWaitsLongerWhenThatWasTooEarly()
        {
            var p = new Phone { GpuMs = 21f };
            p.Play(30);
            Assert.That(p.Load.Step, Is.EqualTo(1));
            Assert.That(p.Play(LoadGovernor.CalmSeconds), Is.GreaterThanOrEqualTo(1), "tried after a calm while");
            p.Play(10);
            Assert.That(p.Load.Step, Is.EqualTo(1), "still too much");
            Assert.That(p.Play(LoadGovernor.CalmSeconds + 20), Is.EqualTo(0), "it waits longer now");
            p.GpuMs = 10f; // what slowed it down is gone
            p.Play(LoadGovernor.CalmSeconds + 20);
            Assert.That(p.Load.Step, Is.EqualTo(0));
            Assert.That(p.Play(1200), Is.EqualTo(0));
        }

        [Test]
        public void HeatActsAtOnceAndLeavesStepByStep()
        {
            var p = new Phone { Heat = PhoneHeat.Warm };
            Assert.That(p.Play(1), Is.EqualTo(1));
            Assert.That(p.Load.Step, Is.EqualTo(1));
            Assert.That(p.Play(1000), Is.EqualTo(0), "as long as it is warm");
            p.Heat = PhoneHeat.Critical;
            p.Play(1);
            Assert.That(p.Load.FewerPictures);
            Assert.That(p.Load.Size, Is.LessThan(0.75f));

            p.Heat = PhoneHeat.Fine;
            p.Play(LoadGovernor.CalmSeconds - 5);
            Assert.That(p.Load.FewerPictures, "not before it had time to cool down");
            p.Play(10);
            Assert.That(p.Load.Step, Is.EqualTo(2));
            p.Play(2 * LoadGovernor.CalmSeconds + 10);
            Assert.That(p.Load.Step, Is.EqualTo(0));
        }

        [Test]
        public void HeatCountsInTheMenusTooButSpeedDoesNot()
        {
            var load = new LoadGovernor();
            for (int i = 0; i < 100; i++) Assert.That(load.Second(PhoneHeat.Fine, false, 20f, 40f, 60f), Is.False);
            Assert.That(load.Second(PhoneHeat.Hot, false, 60f, 5f, 60f));
        }

        [Test]
        public void SomeBadSecondsAreNoReason()
        {
            var load = new LoadGovernor();
            for (int i = 0; i < 600; i++)
            {
                bool bad = i < 12 || i % 20 < 3; // finding the room at first, then a hitch now and then
                Assert.That(load.Second(PhoneHeat.Fine, true, bad ? 25f : 60f, bad ? 30f : 9f, 60f), Is.False, "second " + i);
            }
        }

        [Test]
        public void BothSystemsSayHowHotTheyAreInTheirOwnNumbers()
        {
            Assert.That(LoadGovernor.OnAndroid(float.NaN), Is.EqualTo(PhoneHeat.Fine));
            Assert.That(LoadGovernor.OnAndroid(1f), Is.EqualTo(PhoneHeat.Fine));
            Assert.That(LoadGovernor.OnAndroid(2f), Is.EqualTo(PhoneHeat.Warm));
            Assert.That(LoadGovernor.OnAndroid(3f), Is.EqualTo(PhoneHeat.Hot));
            Assert.That(LoadGovernor.OnAndroid(6f), Is.EqualTo(PhoneHeat.Critical));
            Assert.That(LoadGovernor.OnIphone(float.NaN), Is.EqualTo(PhoneHeat.Fine));
            Assert.That(LoadGovernor.OnIphone(1f), Is.EqualTo(PhoneHeat.Fine));
            Assert.That(LoadGovernor.OnIphone(2f), Is.EqualTo(PhoneHeat.Hot));
            Assert.That(LoadGovernor.OnIphone(3f), Is.EqualTo(PhoneHeat.Critical));
        }
    }
}

using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class AmmoReadoutTests
    {
        [Test]
        public void LowAtAQuarterMagazineOrLess()
        {
            Assert.That(AmmoReadout.IsLow(8, 30), Is.False);
            Assert.That(AmmoReadout.IsLow(7, 30), Is.True);
            Assert.That(AmmoReadout.IsLow(1, 30), Is.True);
            // Small magazines still warn on the last round.
            Assert.That(AmmoReadout.IsLow(2, 3), Is.False);
            Assert.That(AmmoReadout.IsLow(1, 3), Is.True);
        }

        [Test]
        public void PromptAtLowAndAtEmpty()
        {
            Assert.That(AmmoReadout.Prompt(30, 30, false, true), Is.EqualTo(AmmoPrompt.None));
            Assert.That(AmmoReadout.Prompt(8, 30, false, true), Is.EqualTo(AmmoPrompt.None));
            Assert.That(AmmoReadout.Prompt(7, 30, false, true), Is.EqualTo(AmmoPrompt.Low));
            Assert.That(AmmoReadout.Prompt(0, 30, false, true), Is.EqualTo(AmmoPrompt.Reload));
            Assert.That(AmmoReadout.Prompt(0, 30, false, false), Is.EqualTo(AmmoPrompt.NoAmmo));
            Assert.That(AmmoReadout.Prompt(1, 30, false, false), Is.EqualTo(AmmoPrompt.Low));
        }

        [Test]
        public void NoPromptWhileReloading()
        {
            Assert.That(AmmoReadout.Prompt(0, 30, true, true), Is.EqualTo(AmmoPrompt.None));
            Assert.That(AmmoReadout.Prompt(3, 30, true, true), Is.EqualTo(AmmoPrompt.None));
        }

        [Test]
        public void ReloadUselessWhenFullOrNothingLeft()
        {
            Assert.That(AmmoReadout.ReloadUseful(30, 30, true), Is.False);
            Assert.That(AmmoReadout.ReloadUseful(29, 30, true), Is.True);
            Assert.That(AmmoReadout.ReloadUseful(0, 30, false), Is.False);
        }

        [Test]
        public void EveryPromptButNoneHasText()
        {
            Assert.That(AmmoReadout.Text(AmmoPrompt.None), Is.Empty);
            foreach (var p in new[] { AmmoPrompt.Low, AmmoPrompt.Reload, AmmoPrompt.NoAmmo })
                Assert.That(AmmoReadout.Text(p), Is.Not.Empty);
            Assert.That(AmmoReadout.Text(AmmoPrompt.Reload), Is.Not.EqualTo(AmmoReadout.Text(AmmoPrompt.Low)));
        }
    }
}

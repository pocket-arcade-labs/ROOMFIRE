using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    /// <summary>The ARCore 60 fps camera configuration and frame-rate matching (DECISIONS 101).</summary>
    public class ArFrameRulesTests
    {
        [Test]
        public void SwitchesToSixtyAtTheSameImageSize()
        {
            int[] w = { 640, 640, 1280, 1920 }, h = { 480, 480, 720, 1080 }, fps = { 30, 60, 30, 30 };
            Assert.That(ArFrameRules.PickConfig(w, h, fps, 0, 60), Is.EqualTo(1));
        }

        [Test]
        public void KeepsAConfigThatIsAlreadyFastEnough()
        {
            int[] w = { 640, 640 }, h = { 480, 480 }, fps = { 30, 60 };
            Assert.That(ArFrameRules.PickConfig(w, h, fps, 1, 60), Is.EqualTo(-1));
        }

        [Test]
        public void NoSixtyMeansNoChange()
        {
            int[] w = { 640, 1280 }, h = { 480, 720 }, fps = { 30, 30 };
            Assert.That(ArFrameRules.PickConfig(w, h, fps, 0, 60), Is.EqualTo(-1));
            Assert.That(ArFrameRules.PickConfig(new int[0], new int[0], new int[0], -1, 60), Is.EqualTo(-1));
            Assert.That(ArFrameRules.PickConfig(null, null, null, -1, 60), Is.EqualTo(-1));
        }

        [Test]
        public void OtherwiseTheSmallestLargerImageThenTheLargest()
        {
            int[] w = { 1280, 640, 1920, 1600 }, h = { 720, 480, 1080, 1200 }, fps = { 30, 60, 60, 60 };
            Assert.That(ArFrameRules.PickConfig(w, h, fps, 0, 60), Is.EqualTo(3));   // 1600x1200 is the smallest at least 1280x720
            int[] w2 = { 1920, 640 }, h2 = { 1080, 480 }, fps2 = { 30, 60 };
            Assert.That(ArFrameRules.PickConfig(w2, h2, fps2, 0, 60), Is.EqualTo(1)); // only a smaller one
        }

        [Test]
        public void AsksFor60HzOnA90HzPanelSo60FpsIsNotRoundedDownTo45()
        {
            Assert.That(ArFrameRules.PickRefresh(90f, new[] { 60f, 90f }, 60), Is.EqualTo(60f));
            Assert.That(ArFrameRules.PickRefresh(90f, new[] { 60f, 90f, 120f }, 60), Is.EqualTo(60f), "the lowest that works");
            Assert.That(ArFrameRules.PickRefresh(60f, new[] { 60f, 90f }, 60), Is.EqualTo(0f), "already even");
            Assert.That(ArFrameRules.PickRefresh(120f, new[] { 60f, 120f }, 60), Is.EqualTo(0f), "120 shows 60 evenly");
            Assert.That(ArFrameRules.PickRefresh(59.94f, new[] { 59.94f, 90f }, 60), Is.EqualTo(0f), "59.94 counts as 60");
            Assert.That(ArFrameRules.PickRefresh(90f, new[] { 90f }, 60), Is.EqualTo(0f), "nothing better offered");
            Assert.That(ArFrameRules.PickRefresh(90f, new[] { 60f, 90f }, 30), Is.EqualTo(0f), "30 divides 90");
            Assert.That(ArFrameRules.PickRefresh(90f, null, 60), Is.EqualTo(0f));
        }

        [Test]
        public void MatchesTheCameraOnlyWhenItKeepsUp()
        {
            Assert.That(ArFrameRules.MatchCameraRate(60, 60), Is.True);
            Assert.That(ArFrameRules.MatchCameraRate(30, 60), Is.False);
            Assert.That(ArFrameRules.MatchCameraRate(0, 60), Is.False);
        }
    }
}

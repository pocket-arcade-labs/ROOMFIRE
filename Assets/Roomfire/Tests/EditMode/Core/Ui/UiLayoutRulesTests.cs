using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class UiLayoutRulesTests
    {
        [Test]
        public void GridOnA2340PhoneMatchesTheSpec()
        {
            // 2340x1080 phone: 2120x978 panel, 120-unit side insets.
            var g = new UiGrid(2120, 978, 120, 120, 0);
            Assert.That(g.Left, Is.EqualTo(152f).Within(1e-3));
            Assert.That(g.Column, Is.EqualTo(122f).Within(1e-3));
            Assert.That(g.Right, Is.EqualTo(1968f).Within(1e-3));
            Assert.That(g.ColumnStart(10), Is.EqualTo(152 + 9 * 154).Within(1e-3));
            Assert.That(g.SpanWidth(3), Is.EqualTo(154 * 3 - 32).Within(1e-3));
            Assert.That(g.ActionBarTop, Is.EqualTo(978 - 64 - 128).Within(1e-3));
        }

        [Test]
        public void ASquareScreenKeepsTheDesignsWidthAndALongOneItsHeight()
        {
            // A phone, as before: 2109 x 973.5 units.
            Assert.That(UiScale.Match(2340, 1080), Is.EqualTo(0.5f));
            Assert.That(2340 / UiScale.Of(2340, 1080), Is.EqualTo(2109f).Within(1f));
            // An unfolded phone and a tablet: 1920 wide, with height to spare.
            foreach (var (w, h) in new[] { (2176, 1812), (2048, 1536), (2560, 1600) })
            {
                Assert.That(w / UiScale.Of(w, h), Is.EqualTo(1920f).Within(0.01f));
                Assert.That(h / UiScale.Of(w, h), Is.GreaterThan(1080f));
            }
            // Longer phones, 20:9 to 22:9: as high as the one they were designed on, and wider.
            foreach (var (w, h) in new[] { (2400, 1080), (2520, 1080), (2640, 1080) })
            {
                Assert.That(h / UiScale.Of(w, h), Is.EqualTo(973.5f).Within(0.1f));
                Assert.That(w / UiScale.Of(w, h), Is.GreaterThan(2109f));
            }
            // Where two rules meet they say the same, so nothing jumps.
            Assert.That(UiScale.Of(1920, 1080), Is.EqualTo(1f).Within(1e-4));
            Assert.That(UiScale.Of(1919, 1080), Is.EqualTo(UiScale.Of(1921, 1080)).Within(2e-3));
            Assert.That(UiScale.Of(2339, 1080), Is.EqualTo(UiScale.Of(2341, 1080)).Within(2e-3));
        }

        [Test]
        public void GridClampsColumnsAndCentresTheSlack()
        {
            var wide = new UiGrid(2600, 1080, 0, 0);
            Assert.That(wide.Column, Is.EqualTo(UiGrid.MaxColumn));
            Assert.That(wide.Left + wide.ContentWidth / 2, Is.EqualTo(1300f).Within(1e-3));
            var narrow = new UiGrid(1712, 1080, 0, 0);
            Assert.That(narrow.Column, Is.EqualTo(UiGrid.MinColumn).Within(1e-3));
            Assert.That(narrow.Compressed, Is.False);
        }

        [Test]
        public void ANarrowPanelShrinksTheColumnsInsteadOfOverflowing()
        {
            var g = new UiGrid(1500, 1080, 0, 0);
            Assert.That(g.Compressed, Is.True);
            Assert.That(g.Column, Is.LessThan(UiGrid.MinColumn));
            Assert.That(g.Left, Is.EqualTo(UiGrid.EdgeMargin).Within(1e-3));
            Assert.That(g.Right, Is.EqualTo(1500 - UiGrid.EdgeMargin).Within(1e-3), "the grid still ends at the right margin");
            Assert.That(new UiGrid(100, 100, 0, 0).Column, Is.EqualTo(0f));
        }

        [Test]
        public void GridReadsEachSideAndTheBottomInset()
        {
            var g = new UiGrid(2147, 966, 0, 140, 48);
            Assert.That(g.Left, Is.GreaterThanOrEqualTo(32f));
            Assert.That(g.Right, Is.LessThanOrEqualTo(2147f - 172f + 1e-3f));
            Assert.That(g.ActionBarTop, Is.EqualTo(966 - (48 + 32) - 128).Within(1e-3));
        }

        [Test]
        public void ScrimsFollowTheLightAndContrastSetting()
        {
            Assert.That(UiLegibility.ScrimAlpha(UiScrim.Room, 1f), Is.EqualTo(UiLegibility.RoomScrim).Within(1e-6));
            Assert.That(UiLegibility.ScrimAlpha(UiScrim.Room, 0.2f), Is.EqualTo(UiLegibility.RoomScrim).Within(1e-6));
            Assert.That(UiLegibility.ScrimAlpha(UiScrim.Room, 2f), Is.EqualTo(UiLegibility.RoomScrimBright).Within(1e-6));
            float mid = UiLegibility.ScrimAlpha(UiScrim.Room, 1.3f);
            Assert.That(mid, Is.GreaterThan(UiLegibility.RoomScrim).And.LessThan(UiLegibility.RoomScrimBright));
            Assert.That(UiLegibility.ScrimAlpha(UiScrim.Room, 0.5f, increaseContrast: true), Is.EqualTo(UiLegibility.RoomScrimBright));
            Assert.That(UiLegibility.ScrimAlpha(UiScrim.Focus, 2f), Is.EqualTo(UiLegibility.FocusScrim));
            Assert.That(UiLegibility.ScrimAlpha(UiScrim.Solid, 0f), Is.EqualTo(UiLegibility.SolidScrim));
            Assert.That(UiLegibility.ScrimAlpha(UiScrim.None, 1f), Is.EqualTo(0f));
        }

        /// <summary>
        /// The design's alphas, blended as a drawing tool blends, against the constants, blended in linear light as the
        /// phones do: over a white wall and a mid one the plate comes out the same to within a few levels of 255.
        /// </summary>
        [TestCase(0.42f, UiLegibility.RoomScrim, 15f)]
        [TestCase(0.65f, UiLegibility.RoomScrimBright, 15f)]
        [TestCase(0.72f, UiLegibility.FocusScrim, 15f)]
        [TestCase(0.93f, UiLegibility.SolidScrim, 15f)]
        [TestCase(0.86f, UiLegibility.Plate, 18f)]
        [TestCase(0.92f, UiLegibility.PlateBright, 18f)]
        public void ScrimsLookOnAPhoneAsTheyWereDesigned(float design, float phone, float plate)
        {
            float plateGrey = plate / 255f;
            Assert.That(phone, Is.EqualTo(UiLegibility.OnPhone(design, plateGrey, 1f)).Within(0.02f), "over white");
            Assert.That(phone, Is.EqualTo(UiLegibility.OnPhone(design, plateGrey, 185f / 255f)).Within(0.013f), "over a lit wall");
            Assert.That(phone, Is.GreaterThan(design), "linear light needs a denser plate");
        }

        [Test]
        public void BrightPlatesHaveHysteresis()
        {
            bool b = false;
            b = UiLegibility.BrightPlates(b, 1.25f);
            Assert.That(b, Is.False);
            b = UiLegibility.BrightPlates(b, 1.3f);
            Assert.That(b, Is.True);
            b = UiLegibility.BrightPlates(b, 1.2f);
            Assert.That(b, Is.True, "stays bright between the two thresholds");
            b = UiLegibility.BrightPlates(b, 1.1f);
            Assert.That(b, Is.False);
            Assert.That(UiLegibility.BrightPlates(false, 0.1f, increaseContrast: true), Is.True);
            Assert.That(UiLegibility.BrightPlates(true, float.NaN), Is.True, "no estimate keeps the state");
            Assert.That(UiLegibility.PlateAlpha(true), Is.EqualTo(UiLegibility.PlateBright));
            Assert.That(UiLegibility.PlateAlpha(false), Is.EqualTo(UiLegibility.Plate));
        }

        [Test]
        public void StaggerIsCappedAndOffWithReducedMotion()
        {
            Assert.That(UiMotionSpec.StaggerDelay(0), Is.EqualTo(0));
            Assert.That(UiMotionSpec.StaggerDelay(3), Is.EqualTo(105));
            Assert.That(UiMotionSpec.StaggerDelay(7), Is.EqualTo(245));
            Assert.That(UiMotionSpec.StaggerDelay(20), Is.EqualTo(245));
            Assert.That(UiMotionSpec.StaggerDelay(5, reducedMotion: true), Is.EqualTo(0));
            Assert.That(UiMotionSpec.Duration(UiMotionSpec.PushIn, true), Is.EqualTo(120));
            Assert.That(UiMotionSpec.FallbackAfter(240), Is.EqualTo(290));
        }

        [Test]
        public void WaitLadderSteps()
        {
            Assert.That(UiWaitLadder.Stage(50), Is.EqualTo(UiWaitStage.Pressed));
            Assert.That(UiWaitLadder.Stage(300), Is.EqualTo(UiWaitStage.Held));
            Assert.That(UiWaitLadder.Stage(401), Is.EqualTo(UiWaitStage.Meter));
            Assert.That(UiWaitLadder.Stage(3001), Is.EqualTo(UiWaitStage.Explain));
            Assert.That(UiWaitLadder.Stage(10001), Is.EqualTo(UiWaitStage.Failed));
            Assert.That(UiWaitLadder.MeterSegment(0), Is.EqualTo(0));
            Assert.That(UiWaitLadder.MeterSegment(330), Is.EqualTo(2));
            Assert.That(UiWaitLadder.MeterSegment(480), Is.EqualTo(0));
        }
    }
}

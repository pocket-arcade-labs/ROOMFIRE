using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class SvgPathTests
    {
        [Test]
        public void LinesAndAxisCommands()
        {
            var p = SvgPath.Parse("M15 5 L8 12 L15 19");
            Assert.That(p.Subpaths.Count, Is.EqualTo(1));
            Assert.That(p.Subpaths[0].Segments.Count, Is.EqualTo(2));
            Assert.That(p.Subpaths[0].Closed, Is.False);
            p = SvgPath.Parse("M12 5 V19 M5 12 H19");
            Assert.That(p.Subpaths.Count, Is.EqualTo(2));
            Assert.That(p.Subpaths[0].End.Y, Is.EqualTo(19f));
            Assert.That(p.Subpaths[1].End.X, Is.EqualTo(19f));
            Assert.That(p.Subpaths[1].End.Y, Is.EqualTo(12f));
        }

        [Test]
        public void ClosedShapesAndFilledGlyphs()
        {
            var p = SvgPath.Parse("F:M3 5 L12 13 L21 5 V10.5 L12 19 L3 10.5 Z");
            Assert.That(p.Filled, Is.True);
            Assert.That(p.Subpaths[0].Closed, Is.True);
            Assert.That(SvgPath.Parse("M12 3.5 L20.5 12 L12 20.5 L3.5 12 Z").Filled, Is.False);
        }

        [Test]
        public void DotsHaveATangentAlongTheirTinySegment()
        {
            var p = SvgPath.Parse("M12 7.5 V7.51");
            var t = p.Subpaths[0].StartTangent;
            Assert.That(t.X, Is.EqualTo(0f).Within(1e-5));
            Assert.That(t.Y, Is.EqualTo(1f).Within(1e-5));
            var e = p.Subpaths[0].EndTangent;
            Assert.That(e.Y, Is.EqualTo(1f).Within(1e-5));
        }

        [Test]
        public void ACircleFromTwoArcsReturnsToItsStartOnTheRadius()
        {
            // info glyph ring: centre (12,12), radius 9.
            var p = SvgPath.Parse("M12 3 A9 9 0 1 1 11.99 3 Z");
            var sp = p.Subpaths[0];
            Assert.That(sp.Segments.Count, Is.GreaterThanOrEqualTo(4));
            foreach (var s in sp.Segments)
            {
                Assert.That(s.IsCubic, Is.True);
                float r = (s.To - new SvgPoint(12, 12)).Length;
                Assert.That(r, Is.EqualTo(9f).Within(0.02f));
            }
            Assert.That(sp.End.X, Is.EqualTo(11.99f).Within(1e-4));
        }

        [Test]
        public void EllipticalArcsKeepTheirRadii()
        {
            // base glyph ring: ellipse 9 x 4 around (12,16).
            var p = SvgPath.Parse("M3 16 A9 4 0 1 0 21 16 A9 4 0 1 0 3 16 Z");
            foreach (var s in p.Subpaths[0].Segments)
            {
                float dx = (s.To.X - 12f) / 9f, dy = (s.To.Y - 16f) / 4f;
                Assert.That(dx * dx + dy * dy, Is.EqualTo(1f).Within(0.01f));
            }
        }

        [Test]
        public void RelativeAndShorthandCommandsParse()
        {
            var p = SvgPath.Parse("m2 2 l3 0 h2 v2 c1 1 2 1 3 0 s2 -1 3 0 q1 1 2 0 z");
            var sp = p.Subpaths[0];
            Assert.That(sp.Start.X, Is.EqualTo(2f));
            Assert.That(sp.Segments.Count, Is.EqualTo(6));
            Assert.That(sp.Segments[1].To.X, Is.EqualTo(7f));
            Assert.That(sp.Segments[2].To.Y, Is.EqualTo(4f));
            Assert.That(sp.Closed, Is.True);
        }

        [Test]
        public void ImplicitLineToAfterMove()
        {
            var p = SvgPath.Parse("M1 1 2 2 3 1");
            Assert.That(p.Subpaths[0].Segments.Count, Is.EqualTo(2));
        }

        [Test]
        public void BadDataThrows()
        {
            Assert.Throws<System.FormatException>(() => SvgPath.Parse("12 3"));
            Assert.Throws<System.FormatException>(() => SvgPath.Parse("M1 1 X 3"));
        }
    }
}

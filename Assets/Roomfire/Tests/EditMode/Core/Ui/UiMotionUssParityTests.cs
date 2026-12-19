using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    /// <summary>
    /// Motion.uss carries the spec 4 timings as USS transitions, and UiMotionSpec carries them for code
    /// (fallback timers, stagger). Each USS rule that implements a spec timing ends with
    /// "/* spec: Name */"; this test reads the sheet and checks every duration on such a line equals
    /// UiMotionSpec.Name, so the two can't drift apart.
    /// </summary>
    public class UiMotionUssParityTests
    {
        private const string Sheet = "Assets/Roomfire/Resources/UI/v2/Motion.uss";
        private static readonly Regex Note = new Regex(@"/\*\s*spec:\s*(\w+)\s*\*/");
        private static readonly Regex Duration = new Regex(@"transition-duration:\s*(\d+)ms");

        private static string FindSheet()
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), TestContext.CurrentContext.TestDirectory })
            {
                for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                {
                    string path = Path.Combine(dir.FullName, Sheet);
                    if (File.Exists(path)) return path;
                }
            }
            return null;
        }

        [Test]
        public void EverySpecNoteInMotionUssMatchesUiMotionSpec()
        {
            string path = FindSheet();
            Assert.IsNotNull(path, Sheet + " not found above the test directory");
            int checkedNotes = 0;
            int lineNo = 0;
            foreach (string line in File.ReadAllLines(path))
            {
                lineNo++;
                var note = Note.Match(line);
                if (!note.Success) continue;
                string name = note.Groups[1].Value;
                var field = typeof(UiMotionSpec).GetField(name, BindingFlags.Public | BindingFlags.Static);
                Assert.IsNotNull(field, $"Motion.uss line {lineNo}: UiMotionSpec has no {name}");
                int want = (int)field.GetValue(null);
                var durations = Duration.Matches(line);
                Assert.IsNotEmpty(durations, $"Motion.uss line {lineNo}: a spec note without a transition-duration");
                foreach (System.Text.RegularExpressions.Match d in durations)
                    Assert.AreEqual(want, int.Parse(d.Groups[1].Value), $"Motion.uss line {lineNo}: {name}");
                checkedNotes++;
            }
            Assert.That(checkedNotes, Is.GreaterThanOrEqualTo(10), "the spec notes went missing from Motion.uss");
        }

        private const string Components = "Assets/Roomfire/Resources/UI/v2/Components.uss";

        private static string Find(string relative)
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), TestContext.CurrentContext.TestDirectory })
                for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                {
                    string path = Path.Combine(dir.FullName, relative);
                    if (File.Exists(path)) return path;
                }
            return null;
        }

        private static string RuleLine(string sheet, string selector)
        {
            foreach (string line in File.ReadAllLines(Find(sheet)))
                if (line.StartsWith(selector + " {")) return line;
            Assert.Fail($"{sheet}: no rule line starting with {selector}");
            return null;
        }

        private static int[] Ms(string line, string property)
        {
            var m = new Regex(property + @":\s*([^;]+);").Match(line);
            Assert.IsTrue(m.Success, $"no {property} on: {line}");
            var list = new System.Collections.Generic.List<int>();
            foreach (string part in m.Groups[1].Value.Split(','))
                list.Add(int.Parse(part.Trim().Replace("ms", "")));
            return list.ToArray();
        }

        /// <summary>
        /// Push and pop fade through on a shared axis: both screens start travelling on the same frame for
        /// the whole move, the leaving screen is transparent after its fade, and the arriving one's opacity
        /// waits exactly that long, so the two are never both visible; both end together.
        /// </summary>
        [Test]
        public void PushAndPopFadeThroughAsUiMotionSpecSays()
        {
            const string M = Sheet;
            CollectionAssert.AreEqual(new[] { UiMotionSpec.PushIn, UiMotionSpec.PushInFade }, Ms(RuleLine(M, ".rf-m--push-in"), "transition-duration"));
            CollectionAssert.AreEqual(new[] { 0, UiMotionSpec.PushInDelay }, Ms(RuleLine(M, ".rf-m--push-in"), "transition-delay"));
            CollectionAssert.AreEqual(new[] { UiMotionSpec.PushIn, UiMotionSpec.PushOutFade }, Ms(RuleLine(M, ".rf-m--push-out"), "transition-duration"));
            CollectionAssert.AreEqual(new[] { UiMotionSpec.Pop, UiMotionSpec.PopInFade }, Ms(RuleLine(M, ".rf-m--pop-in"), "transition-duration"));
            CollectionAssert.AreEqual(new[] { 0, UiMotionSpec.PopInDelay }, Ms(RuleLine(M, ".rf-m--pop-in"), "transition-delay"));
            CollectionAssert.AreEqual(new[] { UiMotionSpec.Pop, UiMotionSpec.PopOutFade }, Ms(RuleLine(M, ".rf-m--pop-out"), "transition-duration"));
            Assert.AreEqual(UiMotionSpec.PushOutFade, UiMotionSpec.PushInDelay, "the arriving push fades in once the leaving one is gone");
            Assert.AreEqual(UiMotionSpec.PopOutFade, UiMotionSpec.PopInDelay, "the same for pop");
            Assert.AreEqual(UiMotionSpec.PushIn, UiMotionSpec.PushInDelay + UiMotionSpec.PushInFade, "the push ends together");
            Assert.AreEqual(UiMotionSpec.Pop, UiMotionSpec.PopInDelay + UiMotionSpec.PopInFade, "the pop ends together");
            Assert.GreaterOrEqual(UiMotionSpec.Pop, 180, "a pop has at least five frames at the 30 fps floor (DECISIONS 107)");
            // Text in place: the new words wait for the old ones to go.
            CollectionAssert.AreEqual(new[] { UiMotionSpec.TextOut }, Ms(RuleLine(M, ".rf-m--text-in"), "transition-delay"));
        }

        /// <summary>
        /// Enters decelerate and exits fade with ease-in (spec 4). Push and pop are one shared axis: the
        /// leaving screen's translate decelerates like the arriving one's (an ease-in travel would be
        /// gone before it moved), so on those two only the opacity eases in.
        /// </summary>
        [Test]
        public void ExitsEaseInAndEntersEaseOut()
        {
            string[] exits = { ".rf-m--sheet-out", ".rf-m--dialog-out", ".rf-m--leave", ".rf-m--text-out" };
            string[] enters = { ".rf-m--push-in", ".rf-m--pop-in", ".rf-m--sheet", ".rf-m--dialog", ".rf-m--join", ".rf-m--text-in" };
            var easing = new Regex(@"transition-timing-function:\s*([^;]+);");
            foreach (string sel in exits)
                foreach (string k in easing.Match(RuleLine(Sheet, sel)).Groups[1].Value.Split(','))
                    StringAssert.StartsWith("ease-in", k.Trim(), sel);
            foreach (string sel in new[] { ".rf-m--push-out", ".rf-m--pop-out" })
            {
                var k = easing.Match(RuleLine(Sheet, sel)).Groups[1].Value.Split(',');
                StringAssert.StartsWith("ease-out", k[0].Trim(), sel + " translate");
                StringAssert.StartsWith("ease-in", k[1].Trim(), sel + " opacity");
            }
            foreach (string sel in enters)
                foreach (string k in easing.Match(RuleLine(Sheet, sel)).Groups[1].Value.Split(','))
                    StringAssert.StartsWith("ease-out", k.Trim(), sel);
            string leave = RuleLine(Components, ".rf-toast--leave");
            StringAssert.Contains("ease-in", easing.Match(leave).Groups[1].Value, ".rf-toast--leave");
        }

        /// <summary>The "spec:" notes in Components.uss (press, release, toggle, segmented, bracket snap,
        /// toast, veil) are checked like Motion.uss's.</summary>
        [Test]
        public void EverySpecNoteInComponentsUssMatchesUiMotionSpec()
        {
            string path = Find(Components);
            Assert.IsNotNull(path, Components + " not found above the test directory");
            int checkedNotes = 0, lineNo = 0;
            foreach (string line in File.ReadAllLines(path))
            {
                lineNo++;
                var note = Note.Match(line);
                if (!note.Success) continue;
                var field = typeof(UiMotionSpec).GetField(note.Groups[1].Value, BindingFlags.Public | BindingFlags.Static);
                Assert.IsNotNull(field, $"Components.uss line {lineNo}: UiMotionSpec has no {note.Groups[1].Value}");
                var d = Duration.Match(line);
                Assert.IsTrue(d.Success, $"Components.uss line {lineNo}: a spec note without a transition-duration");
                Assert.AreEqual((int)field.GetValue(null), int.Parse(d.Groups[1].Value), $"Components.uss line {lineNo}");
                checkedNotes++;
            }
            Assert.That(checkedNotes, Is.GreaterThanOrEqualTo(8), "the spec notes went missing from Components.uss");
        }
    }
}

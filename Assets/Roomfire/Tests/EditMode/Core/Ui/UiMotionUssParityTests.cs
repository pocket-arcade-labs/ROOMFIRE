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
    }
}

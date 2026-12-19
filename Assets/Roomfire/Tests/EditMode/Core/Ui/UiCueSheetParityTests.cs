using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    /// <summary>
    /// docs/design/ui-cue-sheet.json is the cue sheet people read; UiCues and UiMotionSpec are what the game
    /// runs. This test reads the sheet with regular expressions (no JSON library, so it runs the same in
    /// Unity and on plain .NET) and checks every front-end row against UiCues (haptic tier, scope,
    /// coalesce window, every-n, sound or none) and every motion "spec" name against UiMotionSpec.
    /// </summary>
    public class UiCueSheetParityTests
    {
        private const string SheetPath = "docs/design/ui-cue-sheet.json";
        private static readonly Regex RowId = new Regex("\"id\":\\s*\"([^\"]+)\"");
        private static readonly Regex Owner = new Regex("\"owner\":\\s*\"([^\"]+)\"");
        private static readonly Regex Scope = new Regex("\"scope\":\\s*\"(\\w+)\"");
        private static readonly Regex Tier = new Regex("\"tier\":\\s*\"(\\w+)\"");
        private static readonly Regex Every = new Regex("\"every\":\\s*(\\d+)");
        private static readonly Regex Coalesce = new Regex("\"coalesce_ms\":\\s*(\\d+)");
        private static readonly Regex Sound = new Regex("\"sound\":\\s*(null|\\{)");
        private static readonly Regex Timed = new Regex("\"ms\":\\s*(\\d+),\\s*\"easing\":\\s*\"([^\"]+)\",\\s*\"spec\":\\s*\"(\\w+)\"");

        private static string Find()
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), TestContext.CurrentContext.TestDirectory })
                for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                {
                    string p = Path.Combine(dir.FullName, SheetPath);
                    if (File.Exists(p)) return p;
                }
            return null;
        }

        private static Dictionary<string, string> Rows()
        {
            string path = Find();
            Assert.IsNotNull(path, SheetPath + " not found above the test directory");
            string text = File.ReadAllText(path);
            var rows = new Dictionary<string, string>();
            var ids = RowId.Matches(text);
            for (int i = 0; i < ids.Count; i++)
            {
                int end = i + 1 < ids.Count ? ids[i + 1].Index : text.Length;
                rows.Add(ids[i].Groups[1].Value, text.Substring(ids[i].Index, end - ids[i].Index));
            }
            return rows;
        }

        private static string One(Regex r, string chunk, string id, string what)
        {
            var m = r.Match(chunk);
            Assert.That(m.Success, Is.True, $"cue sheet row {id} has no {what}");
            return m.Groups[1].Value;
        }

        [Test]
        public void EveryUiCueHasAMatchingRow()
        {
            var rows = Rows();
            int n = 0;
            foreach (var cue in UiCues.All)
            {
                Assert.That(rows.TryGetValue(cue.Id, out string row), Is.True, $"{cue.Id} is missing from {SheetPath}");
                Assert.That(One(Owner, row, cue.Id, "owner"), Is.EqualTo("front-end"), cue.Id);
                Assert.That(One(Tier, row, cue.Id, "haptic tier"), Is.EqualTo(cue.Haptic.ToString()), cue.Id + " haptic");
                Assert.That(One(Scope, row, cue.Id, "scope"), Is.EqualTo(cue.Scope.ToString()), cue.Id + " scope");
                Assert.That(int.Parse(One(Coalesce, row, cue.Id, "coalesce_ms")), Is.EqualTo(cue.CoalesceMs), cue.Id + " coalesce");
                Assert.That(int.Parse(One(Every, row, cue.Id, "haptic every")), Is.EqualTo(cue.HapticEvery), cue.Id + " every");
                Assert.That(One(Sound, row, cue.Id, "sound") != "null", Is.EqualTo(cue.HasSound), cue.Id + " sound");
                n++;
            }
            Assert.That(n, Is.GreaterThan(25));
        }

        [Test]
        public void EveryFrontEndRowIsAUiCue()
        {
            foreach (var kv in Rows())
            {
                if (One(Owner, kv.Value, kv.Key, "owner") != "front-end") continue;
                Assert.That(UiCues.TryGet(kv.Key, out _), Is.True, $"{SheetPath} row {kv.Key} has no UiCues entry");
            }
        }

        [Test]
        public void EveryNamedTimingMatchesUiMotionSpec()
        {
            int n = 0;
            foreach (var kv in Rows())
            {
                foreach (System.Text.RegularExpressions.Match m in Timed.Matches(kv.Value))
                {
                    string name = m.Groups[3].Value;
                    var f = typeof(UiMotionSpec).GetField(name, BindingFlags.Public | BindingFlags.Static);
                    Assert.IsNotNull(f, $"cue sheet row {kv.Key}: UiMotionSpec has no {name}");
                    Assert.That(int.Parse(m.Groups[1].Value), Is.EqualTo((int)f.GetValue(null)), $"cue sheet row {kv.Key}: {name}");
                    string ease = m.Groups[2].Value;
                    Assert.That(ease, Does.StartWith("ease").Or.EqualTo("linear"), $"cue sheet row {kv.Key}: {ease} is not a USS easing keyword");
                    n++;
                }
            }
            Assert.That(n, Is.GreaterThan(15));
        }

        private static readonly string[] Sheets =
            { "Assets/Roomfire/Resources/UI/v2/Motion.uss", "Assets/Roomfire/Resources/UI/v2/Components.uss" };
        private static readonly Regex SpecNote = new Regex(@"/\*\s*spec:\s*(\w+)\s*\*/");
        private static readonly Regex Easing = new Regex(@"transition-timing-function:\s*([^;]+);");

        /// <summary>
        /// The easing per spec timing agrees between the sheet and the USS: every USS rule that declares a
        /// transition with a spec note names its easing (no silent "ease" default), and every easing the
        /// cue sheet gives a spec name is one the USS uses for it.
        /// </summary>
        [Test]
        public void EveryEasingMatchesTheUss()
        {
            var uss = new Dictionary<string, HashSet<string>>();
            foreach (var rel in Sheets)
            {
                string path = null;
                foreach (var start in new[] { Directory.GetCurrentDirectory(), TestContext.CurrentContext.TestDirectory })
                    for (var dir = new DirectoryInfo(start); dir != null && path == null; dir = dir.Parent)
                        if (File.Exists(Path.Combine(dir.FullName, rel))) path = Path.Combine(dir.FullName, rel);
                Assert.IsNotNull(path, rel + " not found");
                int lineNo = 0;
                foreach (string line in File.ReadAllLines(path))
                {
                    lineNo++;
                    var note = SpecNote.Match(line);
                    if (!note.Success) continue;
                    var ease = Easing.Match(line);
                    if (line.Contains("transition-property"))
                        Assert.That(ease.Success, Is.True, $"{rel} line {lineNo}: a spec transition without its easing (the default ease is never meant)");
                    if (!ease.Success) continue;
                    if (!uss.TryGetValue(note.Groups[1].Value, out var set)) uss[note.Groups[1].Value] = set = new HashSet<string>();
                    foreach (var e in ease.Groups[1].Value.Split(',')) set.Add(e.Trim());
                }
            }
            int n = 0;
            foreach (var kv in Rows())
                foreach (System.Text.RegularExpressions.Match m in Timed.Matches(kv.Value))
                {
                    if (!uss.TryGetValue(m.Groups[3].Value, out var set)) continue;
                    Assert.That(set, Does.Contain(m.Groups[2].Value), $"cue sheet row {kv.Key}: {m.Groups[3].Value} eases {m.Groups[2].Value}, the USS uses {string.Join(", ", set)}");
                    n++;
                }
            Assert.That(n, Is.GreaterThan(10), "few sheet timings have a USS rule: did the notes go missing?");
        }
    }
}

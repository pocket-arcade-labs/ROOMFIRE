using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class UiStringsTests
    {
        private const string English = "Assets/Roomfire/Resources/UI/v2/Strings/en.txt";
        private const string Controls = "Assets/Roomfire/Scripts/UI/V2";

        private static string FindRepoPath(string relative)
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), TestContext.CurrentContext.TestDirectory })
                for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                {
                    string path = Path.Combine(dir.FullName, relative);
                    if (File.Exists(path) || Directory.Exists(path)) return path;
                }
            return null;
        }

        [Test]
        public void ParsesKeysValuesCommentsAndEscapes()
        {
            var problems = new List<string>();
            var t = UiStringTable.Parse("en", "# comment\n\nseat.open = Open\r\nhelp.two = One\\nTwo\nbad line\nseat.open = Again\nBad.Key = x\n", null, problems);
            Assert.AreEqual(2, t.Count);
            Assert.AreEqual("Open", t.Get("seat.open"));
            Assert.AreEqual("One\nTwo", t.Get("help.two"));
            Assert.AreEqual(3, problems.Count, string.Join("; ", problems));
            StringAssert.Contains("defined twice", problems[1]);
        }

        [Test]
        public void MissingKeysShowInBracketsAndFallBackKeyByKey()
        {
            var en = UiStringTable.Parse("en", "seat.open = Open\nseat.status.synced = Synced");
            var he = UiStringTable.Parse("he", "seat.open = \u05e4\u05ea\u05d5\u05d7", en);
            Assert.AreEqual("\u05e4\u05ea\u05d5\u05d7", he.Get("seat.open"));
            Assert.AreEqual("Synced", he.Get("seat.status.synced"), "falls back to English");
            Assert.AreEqual("[nope.key]", he.Get("nope.key"));
            Assert.IsTrue(he.RightToLeft);
            Assert.IsFalse(en.RightToLeft);
            CollectionAssert.AreEqual(new[] { "seat.status.synced" }, he.MissingFrom(en));
        }

        [Test]
        public void FormatsWithInvariantDigits()
        {
            var t = UiStringTable.Parse("en", "toast.joined.many = {0} and {1} others joined\nbroken = {0} and {");
            Assert.AreEqual("Dana and 2 others joined", t.Format("toast.joined.many", "Dana", 2));
            Assert.AreEqual("{0} and {", t.Format("broken", "x"), "a bad pattern shows as written");
        }

        [Test]
        public void RightToLeftLanguages()
        {
            Assert.IsTrue(UiLanguage.IsRightToLeft("he"));
            Assert.IsTrue(UiLanguage.IsRightToLeft("he-IL"));
            Assert.IsTrue(UiLanguage.IsRightToLeft("iw"));
            Assert.IsTrue(UiLanguage.IsRightToLeft("ar_EG"));
            Assert.IsFalse(UiLanguage.IsRightToLeft("en"));
            Assert.IsFalse(UiLanguage.IsRightToLeft(null));
        }

        [Test]
        public void EnglishTableParsesAndHasEveryKeyTheV2ControlsUse()
        {
            string en = FindRepoPath(English);
            string controls = FindRepoPath(Controls);
            Assert.IsNotNull(en, English + " not found");
            Assert.IsNotNull(controls, Controls + " not found");
            var problems = new List<string>();
            var table = UiStringTable.Parse("en", File.ReadAllText(en), null, problems);
            Assert.IsEmpty(problems, string.Join("; ", problems));

            var key = new Regex("\"([a-z][a-z0-9_]*(?:\\.[a-z0-9_]+)+)\"");
            int used = 0;
            foreach (var file in Directory.GetFiles(controls, "*.cs", SearchOption.AllDirectories))
                foreach (System.Text.RegularExpressions.Match m in key.Matches(File.ReadAllText(file)))
                {
                    used++;
                    Assert.IsTrue(table.Has(m.Groups[1].Value), $"{Path.GetFileName(file)} uses {m.Groups[1].Value}, which en.txt lacks");
                }
            // built from a prefix in RfMenuModes
            foreach (var mode in new[] { "tdm", "ffa", "dom", "ctf", "kc", "snd", "gun" })
                foreach (var part in new[] { ".name", ".goal", ".about" })
                    Assert.IsTrue(table.Has("modes." + mode + part), "en.txt lacks modes." + mode + part);
            Assert.That(used, Is.GreaterThanOrEqualTo(10), "the controls stopped using keyed strings");
        }
    }
}

using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Roomfire.Tests
{
    /// <summary>
    /// Spec 2.3's spacing scale (4 8 12 16 24 32 48 64) holds in Components.uss: every margin or padding
    /// with a value off it carries a comment on the same line saying why ("optical: ..."), as the sheet
    /// header promises. Sizes and hit-box offsets are not spacing and are not checked.
    /// </summary>
    public class UiUssSpacingTests
    {
        private const string Sheet = "Assets/Roomfire/Resources/UI/v2/Components.uss";
        private static readonly Regex Spacing = new Regex(@"(?<![\w-])(margin|padding)(-[a-z]+)?\s*:\s*([^;]+);");
        private static readonly Regex Px = new Regex(@"-?\d+(?:\.\d+)?px");
        private static readonly int[] Scale = { 0, 4, 8, 12, 16, 24, 32, 48, 64 };

        private static string FindSheet()
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), TestContext.CurrentContext.TestDirectory })
                for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                {
                    string path = Path.Combine(dir.FullName, Sheet);
                    if (File.Exists(path)) return path;
                }
            return null;
        }

        [Test]
        public void EveryOffScaleSpacingSaysWhy()
        {
            string path = FindSheet();
            Assert.IsNotNull(path, Sheet + " not found above the test directory");
            int lineNo = 0, spacings = 0;
            foreach (string raw in File.ReadAllLines(path))
            {
                lineNo++;
                int comment = raw.IndexOf("/*", System.StringComparison.Ordinal);
                string code = comment >= 0 ? raw.Substring(0, comment) : raw;
                foreach (Match m in Spacing.Matches(code))
                {
                    spacings++;
                    foreach (Match v in Px.Matches(m.Groups[3].Value))
                    {
                        float f = System.Math.Abs(float.Parse(v.Value.Substring(0, v.Value.Length - 2), CultureInfo.InvariantCulture));
                        bool onScale = System.Array.IndexOf(Scale, (int)f) >= 0 && f == (int)f;
                        Assert.That(onScale || comment >= 0, Is.True,
                            $"Components.uss line {lineNo}: {m.Value} is off the spacing scale without a comment saying why");
                    }
                }
            }
            Assert.That(spacings, Is.GreaterThan(50), "no margins or paddings found: did the sheet move?");
        }
    }
}

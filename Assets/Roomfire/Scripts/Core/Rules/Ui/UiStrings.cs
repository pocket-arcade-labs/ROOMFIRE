using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Roomfire.Core
{
    /// <summary>Which UI languages run right to left (the .rtl root class; Hebrew is planned for v1.1).</summary>
    public static class UiLanguage
    {
        public const string English = "en";
        public const string Hebrew = "he";

        public static bool IsRightToLeft(string language)
        {
            if (string.IsNullOrEmpty(language)) return false;
            string l = language.ToLowerInvariant();
            int dash = l.IndexOfAny(new[] { '-', '_' });
            if (dash > 0) l = l.Substring(0, dash);
            return l == "he" || l == "iw" || l == "ar" || l == "fa" || l == "ur";
        }
    }

    /// <summary>
    /// Keyed UI strings for one language (spec 5 and 7: English in v1, every string keyed so Hebrew can
    /// follow in v1.1). The file format is one "key = value" per line, '#' comments, "\n" for a line
    /// break, and {0}, {1} for arguments. Values are stored in sentence case; the UI capitalises Latin
    /// at display (UiText.Caps). A table can fall back to another (Hebrew to English) key by key; a key
    /// missing from both reads as "[key]", so it shows up in review instead of rendering blank.
    /// </summary>
    public sealed class UiStringTable
    {
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.Ordinal);

        public string Language { get; }
        public UiStringTable Fallback { get; }
        public bool RightToLeft => UiLanguage.IsRightToLeft(Language);
        public int Count => _values.Count;
        public IEnumerable<string> Keys => _values.Keys;

        private UiStringTable(string language, UiStringTable fallback)
        {
            Language = language ?? "";
            Fallback = fallback;
        }

        /// <summary>Parses a table. Bad lines and repeated keys are reported in <paramref name="problems"/> and skipped.</summary>
        public static UiStringTable Parse(string language, string text, UiStringTable fallback = null, List<string> problems = null)
        {
            var t = new UiStringTable(language, fallback);
            if (string.IsNullOrEmpty(text)) return t;
            var lines = text.Replace("\r\n", "\n").Split('\n');
            for (int k = 0; k < lines.Length; k++)
            {
                string line = lines[k].Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                int eq = line.IndexOf('=');
                string key = eq > 0 ? line.Substring(0, eq).Trim() : "";
                if (!IsKey(key))
                {
                    problems?.Add($"line {k + 1}: expected \"key = value\"");
                    continue;
                }
                if (t._values.ContainsKey(key))
                {
                    problems?.Add($"line {k + 1}: {key} is defined twice");
                    continue;
                }
                t._values[key] = Unescape(line.Substring(eq + 1).Trim());
            }
            return t;
        }

        /// <summary>Keys are lower case dotted words: "seat.status.synced".</summary>
        public static bool IsKey(string key)
        {
            if (string.IsNullOrEmpty(key) || key[0] == '.' || key[key.Length - 1] == '.') return false;
            foreach (char c in key)
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '.')) return false;
            return true;
        }

        public bool Has(string key) => _values.ContainsKey(key) || (Fallback != null && Fallback.Has(key));

        public bool TryGet(string key, out string value)
        {
            if (key != null && _values.TryGetValue(key, out value)) return true;
            if (Fallback != null) return Fallback.TryGet(key, out value);
            value = null;
            return false;
        }

        /// <summary>The value, from the fallback if this table lacks it, or "[key]".</summary>
        public string Get(string key) => TryGet(key, out var v) ? v : "[" + key + "]";

        /// <summary>The value with its {n} arguments filled in, invariant culture (digits stay Latin).</summary>
        public string Format(string key, params object[] args)
        {
            string pattern = Get(key);
            try { return string.Format(CultureInfo.InvariantCulture, pattern, args); }
            catch (FormatException) { return pattern; }
        }

        /// <summary>
        /// A count in words with the language's plural rule (CLDR categories): looks up
        /// "key.one", "key.two" or "key.other" for <paramref name="n"/> and formats it with n as {0}.
        /// Falls back to "key.other", then to "key" itself.
        /// </summary>
        public string Plural(string key, int n, params object[] more)
        {
            string k = key + "." + UiPlural.Category(Language, n);
            if (!Has(k)) k = key + ".other";
            if (!Has(k)) k = key;
            var args = new object[1 + (more?.Length ?? 0)];
            args[0] = n;
            if (more != null) Array.Copy(more, 0, args, 1, more.Length);
            return Format(k, args);
        }

        /// <summary>Keys the reference table has and this one (without its fallback) does not: a translation's to-do list.</summary>
        public List<string> MissingFrom(UiStringTable reference)
        {
            var missing = new List<string>();
            foreach (var key in reference._values.Keys)
                if (!_values.ContainsKey(key)) missing.Add(key);
            missing.Sort(StringComparer.Ordinal);
            return missing;
        }

        private static string Unescape(string v)
        {
            if (v.IndexOf('\\') < 0) return v;
            var sb = new StringBuilder(v.Length);
            for (int k = 0; k < v.Length; k++)
            {
                if (v[k] == '\\' && k + 1 < v.Length)
                {
                    char n = v[++k];
                    sb.Append(n == 'n' ? '\n' : n);
                }
                else sb.Append(v[k]);
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// CLDR cardinal plural categories for the UI languages (integers only; the UI never counts fractions):
    /// English one/other; Hebrew one (1), two (2), other (CLDR 42 folded "many" into other).
    /// </summary>
    public static class UiPlural
    {
        public static string Category(string language, int n)
        {
            if (language == UiLanguage.Hebrew)
            {
                if (n == 1) return "one";
                if (n == 2) return "two";
                return "other";
            }
            return n == 1 ? "one" : "other";
        }
    }
}

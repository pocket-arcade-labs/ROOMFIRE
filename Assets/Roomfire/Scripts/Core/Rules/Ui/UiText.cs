using System;
using System.Text;

namespace Roomfire.Core
{
    /// <summary>TEXT SIZE in Settings > Accessibility (spec 2.1): DEFAULT 1.0, LARGE 1.2, LARGEST 1.4.</summary>
    public enum UiTextSize
    {
        Default,
        Large,
        Largest,
    }

    /// <summary>Text rules of the UI v2 type system that are not styling: scale steps, OS mapping, caps.</summary>
    public static class UiText
    {
        /// <summary>Information text is never below this many panel units (11.1 pt on an iPhone SE).</summary>
        public const float TextFloor = 32f;
        /// <summary>Hit areas are at least this many panel units (44 pt on an SE, 50 dp on FHD+).</summary>
        public const float HitFloor = 128f;

        public static float Scale(UiTextSize size)
        {
            switch (size)
            {
                case UiTextSize.Large: return 1.2f;
                case UiTextSize.Largest: return 1.4f;
                default: return 1f;
            }
        }

        /// <summary>From Android's Configuration.fontScale (1.0 default; 1.15, 1.3, 1.5, 1.8, 2.0 on recent releases).</summary>
        public static UiTextSize FromAndroidFontScale(float fontScale)
        {
            if (float.IsNaN(fontScale) || fontScale < 1.1f) return UiTextSize.Default;
            return fontScale < 1.4f ? UiTextSize.Large : UiTextSize.Largest;
        }

        /// <summary>
        /// From iOS UIApplication.preferredContentSizeCategory (the UIContentSizeCategory string, e.g.
        /// "UICTContentSizeCategoryL"). Large (the iOS default) and smaller are DEFAULT; XL and XXL are
        /// LARGE; XXXL and every accessibility size are LARGEST.
        /// </summary>
        public static UiTextSize FromIosContentSize(string category)
        {
            if (string.IsNullOrEmpty(category)) return UiTextSize.Default;
            if (category.IndexOf("Accessibility", StringComparison.OrdinalIgnoreCase) >= 0) return UiTextSize.Largest;
            string tail = category;
            int i = category.LastIndexOf("Category", StringComparison.Ordinal);
            if (i >= 0) tail = category.Substring(i + "Category".Length);
            switch (tail)
            {
                case "XXXL": return UiTextSize.Largest;
                case "XXL":
                case "XL": return UiTextSize.Large;
                default: return UiTextSize.Default;
            }
        }

        /// <summary>
        /// Upper-cases Latin letters only (spec 2.1: strings are stored in sentence case and capitalised at
        /// runtime, because USS has no text-transform). A letter outside ASCII takes its one-character
        /// invariant capital when that capital is a name character the fonts draw (UiNameCharset), so
        /// every letter a name may hold comes out in caps: Vietnamese "Nguyễn" is NGUYỄN, Romanian
        /// "Ionuț" IONUȚ, "ÿ" Ÿ. Hebrew has no case and is left alone, and so is any letter whose capital
        /// the fonts can't draw or that has no one-character capital ("ß"). Culture-invariant, so a Turkish
        /// phone still turns "i" into "I". A unit right after a number keeps its case ("6 s", "120 ms",
        /// "1.4x", "-18 dB"), because "6 S" and "120 MS" read as different units.
        /// </summary>
        public static string Caps(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            StringBuilder sb = null;
            int keepUntil = -1;
            for (int k = 0; k < s.Length; k++)
            {
                char c = s[k];
                if (k > keepUntil && IsAsciiLetter(c) && (k == 0 || !IsAsciiLetter(s[k - 1])))
                {
                    int end = k;
                    while (end < s.Length && IsAsciiLetter(s[end])) end++;
                    if (IsUnitAt(s, k, end)) keepUntil = end - 1;
                }
                char u = c;
                if (k > keepUntil)
                {
                    if (c >= 'a' && c <= 'z') u = (char)(c - 32);
                    else if (c >= '\u00DF')
                    {
                        char up = char.ToUpperInvariant(c);
                        if (up != c && UiNameCharset.Allowed(up)) u = up;
                    }
                }
                if (u != c)
                {
                    if (sb == null) sb = new StringBuilder(s, 0, k, s.Length);
                    sb.Append(u);
                }
                else sb?.Append(c);
            }
            return sb == null ? s : sb.ToString();
        }

        private static readonly string[] Units = { "s", "ms", "min", "h", "m", "cm", "mm", "km", "x", "dB", "Hz", "kHz", "fps", "px", "pt", "dp" };

        private static bool IsAsciiLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

        // A unit is a known token right after a digit (one space allowed) and not followed by a letter.
        private static bool IsUnitAt(string s, int start, int end)
        {
            int p = start - 1;
            if (p >= 0 && s[p] == ' ') p--;
            if (p < 0 || s[p] < '0' || s[p] > '9') return false;
            int len = end - start;
            foreach (var u in Units)
                if (u.Length == len && string.CompareOrdinal(s, start, u, 0, len) == 0) return true;
            return false;
        }

        /// <summary>The most characters a player name has (spec 3D, YOUR NAME).</summary>
        public const int NameMaxLength = 12;

        /// <summary>
        /// A player name as the UI shows it: trimmed, Latin capitals (names are caps everywhere, inside
        /// sentence-case copy too: "Join NOA's Wi-Fi"), and isolated when it is Hebrew so it never reorders
        /// the text around it.
        /// </summary>
        public static string Name(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            string n = Caps(name.Trim());
            return HasRtl(n) ? IsolateName(n) : n;
        }

        /// <summary>
        /// A received name shown alone in its own label (a seat, an AR plate): cleaned
        /// (<see cref="CleanName"/>) and capitalised, without isolates. Isolates are for a name inside a
        /// sentence (<see cref="Name"/>); alone they would hide the name's direction from the paragraph.
        /// </summary>
        public static string NameAlone(string received)
        {
            string n = CleanName(received);
            return string.IsNullOrEmpty(n) ? n : Caps(n);
        }

        /// <summary>
        /// Why a typed name can't be used, or null when it can:
        /// <list type="bullet">
        /// <item>Empty: nothing, or no letter.</item>
        /// <item>TooLong: over 12.</item>
        /// <item>Controls: control, bidi or zero-width characters, which could reorder or hide text on every
        /// phone in the room.</item>
        /// <item>Script: a letter the name fonts can't draw (Cyrillic, Arabic, CJK...).</item>
        /// <item>Symbol: anything else the fonts can't draw or the policy keeps out (emoji, ♥, ★).</item>
        /// </list>
        /// The allowed set is generated from the fonts (<see cref="UiNameCharset"/>), so an accepted name
        /// never draws a missing-glyph box. The word filter is separate (spec 3D). Keys for the reasons:
        /// <see cref="NameProblemKey"/>.
        /// </summary>
        public static string NameProblem(string name)
        {
            string n = name?.Trim();
            if (string.IsNullOrEmpty(n)) return "Empty";
            int letters = 0;
            for (int i = 0; i < n.Length; i++)
            {
                char c = n[i];
                if (IsControlLike(c)) return "Controls";
                if (char.IsHighSurrogate(c) || char.IsLowSurrogate(c)) return "Symbol";
                if (!UiNameCharset.Allowed(c)) return char.IsLetter(c) ? "Script" : "Symbol";
                if (char.IsLetter(c)) letters++;
            }
            if (n.Length > NameMaxLength) return "TooLong";
            if (letters == 0) return "Empty";
            return null;
        }

        /// <summary>The string key of a <see cref="NameProblem"/> reason ("name.problem.script"), or null.</summary>
        public static string NameProblemKey(string problem)
        {
            switch (problem)
            {
                case "Empty": return "name.problem.empty";
                case "TooLong": return "name.problem.too_long";
                case "Controls": return "name.problem.controls";
                case "Script": return "name.problem.script";
                case "Symbol": return "name.problem.symbol";
                default: return null;
            }
        }

        /// <summary>
        /// A name as typed, with what can't be used dropped and the 12 cap applied: the field keeps the
        /// rest and says why (the first reason found), so typing a Cyrillic letter or an emoji never
        /// produces a name the room can't draw. <paramref name="problem"/> is null when nothing was dropped.
        /// </summary>
        public static string FilterName(string typed, out string problem)
        {
            problem = null;
            if (string.IsNullOrEmpty(typed)) return typed ?? "";
            // Composed first: an e and a combining acute from some keyboards or a paste is é, which the fonts
            // draw, not an e and a dropped mark.
            if (!typed.IsNormalized(NormalizationForm.FormC)) typed = typed.Normalize(NormalizationForm.FormC);
            StringBuilder sb = null;
            for (int i = 0; i < typed.Length; i++)
            {
                char c = typed[i];
                string why = null;
                if (IsControlLike(c)) why = "Controls";
                else if (char.IsHighSurrogate(c) || char.IsLowSurrogate(c)) why = "Symbol";
                else if (!UiNameCharset.Allowed(c)) why = char.IsLetter(c) ? "Script" : "Symbol";
                else if ((sb?.Length ?? i) >= NameMaxLength) why = "TooLong";
                if (why == null) { sb?.Append(c); continue; }
                if (problem == null) problem = why;
                if (sb == null) sb = new StringBuilder(typed, 0, i, typed.Length);
            }
            return sb == null ? typed : sb.ToString();
        }

        /// <summary>
        /// A name that arrived from another phone, made safe to draw: what the fonts can't draw and any
        /// control characters dropped, spaces trimmed, at most 12. An empty result stays empty (the caller
        /// shows the seat's default).
        /// </summary>
        public static string CleanName(string received)
        {
            if (string.IsNullOrEmpty(received)) return received;
            return FilterName(received.Trim(), out _).Trim();
        }

        private static bool IsControlLike(char c) =>
            char.IsControl(c) || (c >= '\u200B' && c <= '\u200F') || (c >= '\u202A' && c <= '\u202E')
            || (c >= '\u2060' && c <= '\u2069') || c == '\uFEFF';

        /// <summary>
        /// Wraps a player-typed name in first-strong isolates (FSI ... PDI) so a Hebrew name never reorders
        /// the data beside it ("מאיה 8/12"). Use when a name has to share a text element with other text.
        /// </summary>
        public static string IsolateName(string name) => string.IsNullOrEmpty(name) ? name : "\u2068" + name + "\u2069";

        /// <summary>A name inside a title keeps at most this many letters (the title wraps; a name never breaks).</summary>
        public const int TitleNameBudget = 10;

        /// <summary>
        /// A name cut to <paramref name="max"/> letters with an ellipsis, for a name inside a title or a
        /// sentence that wraps ("BARTHOLOMEW…'S PHONE LEFT"): a name is never hyphenated or split across
        /// lines, so a long one is shortened instead. Cleaned, capitalised and isolated like
        /// <see cref="Name"/>; the ellipsis sits inside the isolate, at the name's own end.
        /// </summary>
        public static string ClipName(string name, int max = TitleNameBudget)
        {
            if (string.IsNullOrEmpty(name)) return name;
            string n = Caps(CleanName(name));
            // A word joiner keeps the ellipsis on the name's line (a line may break before "…"); every
            // name face draws it as nothing.
            if (max > 0 && n.Length > max) n = n.Substring(0, max).TrimEnd() + "\u2060\u2026";
            n = n.Replace(' ', '\u00A0'); // a two-word name never breaks between its words either
            return HasRtl(n) ? IsolateName(n) : n;
        }

        /// <summary>Most letters (and digits; punctuation is not counted) the last two words of a paragraph may hold
        /// together and still be kept on one line by <see cref="Keep"/>.</summary>
        public const int KeepLastWords = 11;

        /// <summary>
        /// Most characters a name in capitals may hold (spaces and punctuation in) and still be kept as one
        /// unit by <see cref="Keep"/>: an error card's body line holds about 14 at LARGEST text, and a
        /// longer unit would be one word wider than the line, which the text generator cuts inside a word
        /// ("RECORD YOUR VI" / "EW,"). A longer name breaks as words do.
        /// </summary>
        public const int KeepNameChars = 12;

        /// <summary>
        /// Typesets copy so a line never breaks where it reads badly (spec 2.1), with no-break spaces
        /// (U+00A0) in place of five kinds of space:
        /// <list type="bullet">
        /// <item>after a middle dot: the "·" goes with the word after it, so a line never ends on the dot
        /// ("TEAM DEATHMATCH" / "· 4:12 LEFT", never "TEAM DEATHMATCH ·" / "4:12 LEFT");</item>
        /// <item>between a number and the word after it: a value keeps its unit or noun ("4:12 LEFT",
        /// "30 downs", "4.2 m");</item>
        /// <item>after a word that leans on the next one: a one-letter word, an article and a negation
        /// ("a", "I", "an", "the", "no", "not"), so no line ends on "a" ("Take a" / "break soon.") and a
        /// negation stays with what it denies ("RENDERS," / "NOT FINAL ART");</item>
        /// <item>inside a name in capitals in sentence-case copy, up to <see cref="KeepNameChars"/>
        /// characters: a control's or a screen's name is one unit ("Open FACE BLUR in ...", never "FACE" /
        /// "BLUR");</item>
        /// <item>between the last two words of a paragraph of three or more words, when they hold at most
        /// <see cref="KeepLastWords"/> letters together (letters and digits: punctuation is not counted): no
        /// orphan ("CAPTURE / THE FLAG", "at the end of the / match.").</item>
        /// </list>
        /// Rich-text tags ("&lt;b&gt;30&lt;/b&gt; downs") and isolate marks are skipped when the words are
        /// read, and every paragraph ("\n") is set on its own. Idempotent: typeset copy comes back unchanged
        /// (the gallery's copy lint, tools/ui/make_gallery.py --check, holds its copy to that).
        /// </summary>
        public static string Keep(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf(' ') < 0) return s;
            var c = s.ToCharArray();
            // Visible characters: outside <...> tags, and not an isolate or a joiner.
            var visible = new bool[c.Length];
            bool inTag = false, lower = false;
            for (int k = 0; k < c.Length; k++)
            {
                if (c[k] == '<' && s.IndexOf('>', k) > k) inTag = true;
                visible[k] = !inTag && !IsMark(c[k]);
                if (visible[k] && char.IsLower(c[k])) lower = true;
                if (c[k] == '>') inTag = false;
            }
            int Prev(int k) { for (k--; k >= 0; k--) if (visible[k]) return k; return -1; }
            int Next(int k) { for (k++; k < c.Length; k++) if (visible[k]) return k; return -1; }
            // Paragraph by paragraph ("\n"): the words lean only inside one of three or more words, and the
            // last two are joined only while another space can still break the paragraph.
            int start = 0;
            while (start <= c.Length)
            {
                int end = start;
                while (end < c.Length && c[end] != '\n') end++;
                bool three = Words(c, visible, start, end) >= 3;
                for (int k = start; k < end; k++)
                {
                    if (c[k] != ' ' || !visible[k]) continue;
                    int p = Prev(k), n = Next(k);
                    if (p < start || n < 0 || n >= end || IsSpace(c[n])) continue;
                    if (c[p] == '\u00B7') c[k] = '\u00A0';
                    else if (char.IsDigit(c[p]) && char.IsLetter(c[n])) c[k] = '\u00A0';
                    else if (c[n] == '\u00B7' || !three) continue;
                    else if (Leans(Word(c, visible, k, -1))) c[k] = '\u00A0';
                    else if (lower && IsCapsWord(Word(c, visible, k, -1)) && IsCapsWord(Word(c, visible, k, +1))
                             && CapsRun(c, visible, start, end, k) <= KeepNameChars) c[k] = '\u00A0';
                }
                KeepLast(c, visible, start, end);
                start = end + 1;
            }
            return new string(c);
        }

        /// <summary>Words in c[start, end): runs of visible characters between spaces (a "·" is not a word).</summary>
        private static int Words(char[] c, bool[] visible, int start, int end)
        {
            int words = 0;
            bool inWord = false;
            for (int k = start; k < end; k++)
            {
                if (!visible[k]) continue;
                bool sp = IsSpace(c[k]);
                if (!sp && !inWord && c[k] != '\u00B7') words++;
                inWord = !sp;
            }
            return words;
        }

        /// <summary>Words that lean on the next one (<see cref="Keep"/>): a line never ends on them.</summary>
        private static readonly string[] Leaners = { "a", "i", "an", "the", "no", "not" };

        private static bool Leans(string w)
        {
            foreach (var l in Leaners) if (string.Equals(w, l, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>A word in capitals: two or more letters, all upper case (trailing punctuation aside).</summary>
        private static bool IsCapsWord(string w)
        {
            int letters = 0;
            foreach (char ch in w)
            {
                if (char.IsLower(ch)) return false;
                if (char.IsLetter(ch)) letters++;
                else if (letters == 0 || (ch != ',' && ch != '.' && ch != ';' && ch != ':' && ch != '!' && ch != '?')) return false;
            }
            return letters >= 2;
        }

        /// <summary>Length of the name in capitals around the space at <paramref name="k"/>: its words in
        /// c[start, end) and the single spaces between them, in visible characters.</summary>
        private static int CapsRun(char[] c, bool[] visible, int start, int end, int k)
        {
            int chars = 0, words = 0;
            for (int dir = -1; dir <= 1; dir += 2)
            {
                int j = k;
                while (true)
                {
                    string w = Word(c, visible, j, dir);
                    if (!IsCapsWord(w)) break;
                    chars += w.Length;
                    words++;
                    int q = j + dir;
                    while (q >= start && q < end && !(visible[q] && IsSpace(c[q]))) q += dir;
                    if (q < start || q >= end) break;
                    j = q;
                }
            }
            return chars + words - 1;
        }

        /// <summary>The visible word before (dir -1) or after (dir +1) the space at <paramref name="k"/>.</summary>
        private static string Word(char[] c, bool[] visible, int k, int dir)
        {
            var sb = new StringBuilder();
            for (int j = k + dir; j >= 0 && j < c.Length; j += dir)
            {
                if (!visible[j]) continue;
                if (IsSpace(c[j]) || c[j] == '\n') break;
                if (dir < 0) sb.Insert(0, c[j]); else sb.Append(c[j]);
            }
            return sb.ToString();
        }

        private static bool IsMark(char ch) =>
            ch == '\u2066' || ch == '\u2067' || ch == '\u2068' || ch == '\u2069' || ch == '\u200E' || ch == '\u200F' || ch == '\u2060';

        private static bool IsSpace(char ch) => ch == ' ' || ch == '\u00A0';

        // Joins the last two words of c[start, end) when the paragraph has three or more and they are short.
        // Words are runs of visible characters between spaces (plain or no-break).
        private static void KeepLast(char[] c, bool[] visible, int start, int end)
        {
            int words = 0, letters = 0, lastLetters = 0, gap = -1, gapSpaces = 0;
            bool inWord = false;
            for (int k = end - 1; k >= start; k--)
            {
                if (!visible[k]) continue;
                if (IsSpace(c[k]))
                {
                    if (inWord) { words++; inWord = false; if (words == 1) lastLetters = letters; }
                    if (words == 1) { gap = k; gapSpaces++; }
                    continue;
                }
                if (!inWord && words == 2) { words = 3; break; } // a third word from the end: enough to know
                inWord = true;
                // Letters (and digits) only: "synced phone." is 11, the period aside (it had counted 12, and
                // "phone." stood alone on the errors banner's last line).
                if (words < 2 && char.IsLetterOrDigit(c[k])) letters++;
            }
            if (inWord) words++;
            if (words < 3 || gap < 0 || gapSpaces != 1 || c[gap] != ' ') return;
            if (letters > KeepLastWords || lastLetters == 0) return;
            // Never the paragraph's last place to break: a run with no break left splits inside a word.
            bool other = false;
            for (int k = start; k < end && !other; k++) other = k != gap && visible[k] && c[k] == ' ';
            if (!other) return;
            c[gap] = '\u00A0';
        }

        /// <summary>
        /// A licence as the app shows it: paragraphs reflowed (the source's hard 70-column wrap joined back
        /// into lines, however deep the source indents its paragraphs), rules of dashes or equals signs
        /// dropped, one blank line between paragraphs. A line that starts a list item ("1.", "-", "a)",
        /// "(a)") or sits left of its paragraph's first line (a centred heading) starts a paragraph of its
        /// own. A web address never breaks inside: a word joiner follows each of its slashes and hyphens. A
        /// date (26 February 2007) never breaks: no-break spaces join its day, month and year.
        /// </summary>
        public static string[] ReflowLicence(string text)
        {
            var paras = new System.Collections.Generic.List<string>();
            if (string.IsNullOrEmpty(text)) return paras.ToArray();
            var cur = new StringBuilder();
            int firstIndent = 0;
            void Flush()
            {
                string p = cur.ToString().Trim();
                cur.Clear();
                if (p.Length == 0) return;
                bool rule = true;
                foreach (char c in p) if (c != '-' && c != '=' && c != '_' && c != '*' && c != ' ') { rule = false; break; }
                if (!rule) paras.Add(GlueDates(GlueAddresses(p)));
            }
            foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string line = raw.TrimEnd();
                string t = line.Trim();
                if (t.Length == 0) { Flush(); continue; }
                bool isRule = true;
                foreach (char c in t) if (c != '-' && c != '=' && c != '_' && c != '*') { isRule = false; break; }
                if (isRule && t.Length >= 3) { Flush(); continue; }
                int indent = line.Length - line.TrimStart().Length;
                bool item = t.StartsWith("- ") || t.StartsWith("* ") || StartsNumbered(t) || StartsLettered(t)
                            || (cur.Length > 0 && indent < firstIndent);
                if (item) Flush();
                if (cur.Length == 0) firstIndent = indent;
                else cur.Append(' ');
                cur.Append(t);
            }
            Flush();
            return paras.ToArray();
        }

        private static bool StartsNumbered(string t)
        {
            int k = 0;
            while (k < t.Length && (char.IsDigit(t[k]) || (k == 0 && char.IsLetter(t[k]) && t.Length > 1 && (t[1] == ')' || t[1] == '.')))) k++;
            return k > 0 && k < t.Length && (t[k] == '.' || t[k] == ')') && k + 1 < t.Length && t[k + 1] == ' ';
        }

        // "(a) You must ...", "(iv) ..."
        private static bool StartsLettered(string t)
        {
            int close = t.IndexOf(") ", StringComparison.Ordinal);
            if (!t.StartsWith("(") || close < 2 || close > 5) return false;
            for (int k = 1; k < close; k++) if (!char.IsLetterOrDigit(t[k])) return false;
            return true;
        }

        private static readonly string[] Months =
        {
            "January", "February", "March", "April", "May", "June", "July", "August", "September", "October",
            "November", "December",
        };

        // No-break spaces inside a date, day month year: the licence page had split "26 February / 2007" at
        // LARGEST.
        internal static string GlueDates(string p)
        {
            var words = p.Split(' ');
            if (words.Length < 3) return p;
            bool glued = false;
            var gaps = new bool[words.Length];
            for (int w = 0; w + 2 < words.Length; w++)
            {
                if (!IsDay(words[w]) || Array.IndexOf(Months, words[w + 1]) < 0 || !IsYear(words[w + 2])) continue;
                gaps[w] = gaps[w + 1] = glued = true;
            }
            if (!glued) return p;
            var sb = new StringBuilder(p.Length);
            for (int w = 0; w < words.Length; w++)
            {
                sb.Append(words[w]);
                if (w + 1 < words.Length) sb.Append(gaps[w] ? '\u00A0' : ' ');
            }
            return sb.ToString();
        }

        private static bool IsDay(string w)
        {
            if (w.Length < 1 || w.Length > 2) return false;
            foreach (char c in w) if (c < '0' || c > '9') return false;
            return true;
        }

        // a year of four digits, its sentence's stop or comma after it
        private static bool IsYear(string w)
        {
            int n = 0;
            while (n < w.Length && w[n] >= '0' && w[n] <= '9') n++;
            return n == 4 && (n == w.Length || (n + 1 == w.Length && ",.;:)".IndexOf(w[n]) >= 0));
        }

        // A word joiner (U+2060, an empty glyph in every face) after each slash and hyphen of a web address.
        private static string GlueAddresses(string p)
        {
            if (p.IndexOf("://", StringComparison.Ordinal) < 0) return p;
            var words = p.Split(' ');
            for (int w = 0; w < words.Length; w++)
            {
                if (words[w].IndexOf("://", StringComparison.Ordinal) < 0) continue;
                var sb = new StringBuilder();
                string word = words[w];
                for (int k = 0; k < word.Length; k++)
                {
                    sb.Append(word[k]);
                    if ((word[k] == '/' || word[k] == '-') && k + 1 < word.Length) sb.Append('\u2060');
                }
                words[w] = sb.ToString();
            }
            return string.Join(" ", words);
        }

        /// <summary>
        /// The direction of the first strong character (Unicode bidi P2/P3): +1 left to right (a Latin
        /// letter, or LRM), -1 right to left (Hebrew, Arabic, RLM or ALM), 0 none (digits and punctuation
        /// only). Text inside an isolate (LRI, RLI or FSI up to its PDI) is skipped, as P2 says: a name that
        /// UiText isolated inside a sentence ("⁨מאיה⁩ JOINED") leaves the sentence its own direction. Every
        /// v2 label takes its paragraph direction from this (RfDom.Direct), as the browser's
        /// unicode-bidi: plaintext does: UI Toolkit would otherwise lay out a label as an LTR paragraph, or
        /// an RTL one under an RTL root, whatever its text.
        /// </summary>
        public static int FirstStrong(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int isolates = 0;
            foreach (char c in s)
            {
                if (c == '\u2066' || c == '\u2067' || c == '\u2068') { isolates++; continue; }
                if (c == '\u2069') { if (isolates > 0) isolates--; continue; }
                if (isolates > 0) continue;
                if (c == '\u200E') return 1;
                if (c == '\u200F' || c == '\u061C') return -1;
                if (IsRtlLetter(c)) return -1;
                if (char.IsLetter(c)) return 1;
            }
            return 0;
        }

        private static bool IsRtlLetter(char c) =>
            (c >= '\u0590' && c <= '\u08FF') || (c >= '\uFB1D' && c <= '\uFDFF') || (c >= '\uFE70' && c <= '\uFEFE');

        /// <summary>True when the text has a right-to-left letter (Hebrew block or its presentation forms).</summary>
        public static bool HasRtl(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s)
                if ((c >= '\u0590' && c <= '\u05FF') || (c >= '\uFB1D' && c <= '\uFB4F')) return true;
            return false;
        }
    }

    /// <summary>
    /// The value stepper with AUTO (spec 2.5, mode limits): minus and plus step the value inside its
    /// limits, the end buttons disable at the limits, a long press repeats, and AUTO on means the value
    /// comes from the player count. Editing a value turns AUTO off.
    /// </summary>
    public sealed class UiValueStepper
    {
        /// <summary>A held button repeats after this delay, then every interval.</summary>
        public const int RepeatDelayMs = 450;
        public const int RepeatIntervalMs = 110;

        public int Min { get; }
        public int Max { get; }
        public int Step { get; }
        public int Value { get; private set; }
        public bool Auto { get; private set; }
        public int AutoValue { get; private set; }

        public event Action<UiValueStepper> Changed;

        public UiValueStepper(int min, int max, int step, int value, bool auto = false, int autoValue = 0)
        {
            if (max < min) throw new ArgumentException("max < min");
            if (step <= 0) throw new ArgumentException("step must be positive");
            Min = min;
            Max = max;
            Step = step;
            AutoValue = Clamp(autoValue == 0 ? value : autoValue);
            Auto = auto;
            Value = auto ? AutoValue : Clamp(value);
        }

        public bool CanDecrement => Value > Min;
        public bool CanIncrement => Value < Max;

        public bool Increment() => Set(Value + Step, true);
        public bool Decrement() => Set(Value - Step, true);

        /// <summary>The player-count value changed; it shows only while AUTO is on.</summary>
        public void SetAutoValue(int v)
        {
            AutoValue = Clamp(v);
            if (Auto && Value != AutoValue)
            {
                Value = AutoValue;
                Changed?.Invoke(this);
            }
        }

        public void SetAuto(bool on)
        {
            if (Auto == on) return;
            Auto = on;
            if (on) Value = AutoValue;
            Changed?.Invoke(this);
        }

        /// <summary>Sets the value; an edit by the player (<paramref name="byPlayer"/>) turns AUTO off.</summary>
        public bool Set(int v, bool byPlayer)
        {
            int c = Clamp(v);
            bool moved = c != Value;
            bool autoOff = byPlayer && Auto && moved;
            if (!moved && !autoOff) return false;
            Value = c;
            if (autoOff) Auto = false;
            Changed?.Invoke(this);
            return true;
        }

        /// <summary>How many steps a press held for <paramref name="heldMs"/> has made, the first on touch-down.</summary>
        public static int RepeatSteps(double heldMs)
        {
            if (heldMs < RepeatDelayMs) return 1;
            return 2 + (int)((heldMs - RepeatDelayMs) / RepeatIntervalMs);
        }

        private int Clamp(int v) => v < Min ? Min : v > Max ? Max : v;
    }
}

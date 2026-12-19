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
        /// runtime, because USS has no text-transform). Hebrew has no case and is left alone, and so is any
        /// script whose capitals would change the name a player typed. Culture-invariant, so a Turkish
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
                    else if (c >= '\u00E0' && c <= '\u00FE' && c != '\u00F7') u = (char)(c - 32);
                    else if (c >= '\u0100' && c <= '\u017F') u = char.ToUpperInvariant(c);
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

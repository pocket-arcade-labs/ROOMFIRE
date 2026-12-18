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
        /// phone still turns "i" into "I".
        /// </summary>
        public static string Caps(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            StringBuilder sb = null;
            for (int k = 0; k < s.Length; k++)
            {
                char c = s[k];
                char u = c;
                if (c >= 'a' && c <= 'z') u = (char)(c - 32);
                else if (c >= '\u00E0' && c <= '\u00FE' && c != '\u00F7') u = (char)(c - 32);
                else if (c >= '\u0100' && c <= '\u017F') u = char.ToUpperInvariant(c);
                if (u != c)
                {
                    if (sb == null) sb = new StringBuilder(s, 0, k, s.Length);
                    sb.Append(u);
                }
                else sb?.Append(c);
            }
            return sb == null ? s : sb.ToString();
        }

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

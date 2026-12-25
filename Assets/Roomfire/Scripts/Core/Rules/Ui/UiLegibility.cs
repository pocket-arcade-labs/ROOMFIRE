using System;

namespace Roomfire.Core
{
    /// <summary>
    /// Scrim and plate alpha (UI v2 spec 1 and 2.2). No information text sits on the camera: it sits on
    /// plates, s1 at .86, raised to .92 when the room is bright (a .86 plate over white gives ink-3 4.1:1
    /// and ally 3.9:1; .92 gives 4.5 and 4.7). The room scrim is .42 and rises to .65 with the light
    /// estimate. Light level is LightMath's (1 = a normally lit room). Increase Contrast forces both.
    /// Those are the design's alphas, blended as a drawing tool does. The phones blend in linear light, where
    /// the same alpha leaves a dark plate much paler, so the constants are the alphas that look like them there
    /// (<see cref="OnPhone"/>, DECISIONS 153).
    /// </summary>
    public static class UiLegibility
    {
        public const float RoomScrim = 0.66f;        // looks as .42
        public const float RoomScrimBright = 0.87f;  // .65
        public const float FocusScrim = 0.92f;       // .72
        public const float SolidScrim = 0.99f;       // .93
        public const float Plate = 0.973f;           // .86
        public const float PlateBright = 0.988f;     // .92

        /// <summary>The alpha that, blended in linear light, leaves a dark plate as dark as the design's alpha does in sRGB.</summary>
        /// <param name="alpha">The design's alpha.</param>
        /// <param name="plate">The plate's grey, 0 to 1 in sRGB.</param>
        /// <param name="room">The grey behind it.</param>
        public static float OnPhone(float alpha, float plate, float room)
        {
            float seen = Linear(room + (plate - room) * alpha);
            return (Linear(room) - seen) / (Linear(room) - Linear(plate));
        }

        private static float Linear(float c) => c <= 0.04045f ? c / 12.92f : (float)Math.Pow((c + 0.055f) / 1.055f, 2.4f);

        /// <summary>The room scrim starts rising at this light level and is at its maximum at the next.</summary>
        public const float ScrimRiseFrom = 1.0f;
        public const float ScrimRiseTo = 1.6f;
        /// <summary>Bright plates switch on at or above this level and off only below the second (hysteresis).</summary>
        public const float BrightOn = 1.3f;
        public const float BrightOff = 1.15f;

        /// <summary>Alpha of the veil for a scrim kind at a light level.</summary>
        public static float ScrimAlpha(UiScrim scrim, float lightLevel, bool increaseContrast = false)
        {
            switch (scrim)
            {
                case UiScrim.Room:
                    if (increaseContrast) return RoomScrimBright;
                    float t = Smooth01((lightLevel - ScrimRiseFrom) / (ScrimRiseTo - ScrimRiseFrom));
                    return RoomScrim + (RoomScrimBright - RoomScrim) * t;
                case UiScrim.Focus: return FocusScrim;
                case UiScrim.Solid: return SolidScrim;
                default: return 0f;
            }
        }

        /// <summary>Whether plates are in their bright state, given the state they are in now.</summary>
        public static bool BrightPlates(bool brightNow, float lightLevel, bool increaseContrast = false)
        {
            if (increaseContrast) return true;
            if (float.IsNaN(lightLevel)) return brightNow;
            return brightNow ? lightLevel >= BrightOff : lightLevel >= BrightOn;
        }

        public static float PlateAlpha(bool bright) => bright ? PlateBright : Plate;

        private static float Smooth01(float x)
        {
            if (float.IsNaN(x) || x <= 0f) return 0f;
            if (x >= 1f) return 1f;
            return x * x * (3f - 2f * x);
        }
    }

    /// <summary>
    /// How large the screens are drawn. They are designed 1920 wide and 1080 high; a phone's longer screen is measured half by
    /// its width and half by its height. One that is squarer than 16:9, of a tablet or an unfolded phone, goes by its width
    /// alone: the screens keep all the width they were designed for, and the height that is left over stays free. One that is
    /// longer than <see cref="Longest"/>, of a phone that folds in two, keeps that one's height and is only wider: measured
    /// like the others its screens would be lower, and the texts of the lobby would stand on its buttons.
    /// </summary>
    public static class UiScale
    {
        public const float Width = 1920f, Height = 1080f;
        /// <summary>The longest screen the design was drawn for, that of an iPhone: 973.5 high in its units.</summary>
        public const float Longest = 19.5f / 9f;

        /// <summary>How much the height counts beside the width (PanelSettings.match).</summary>
        public static float Match(float width, float height)
        {
            const float longest = Longest * Height / Width;
            float longer = Math.Max(1f, width) * Height / (Math.Max(1f, height) * Width); // than 16:9, which is 1
            if (longer < 1f) return 0f;
            return longer <= longest ? 0.5f : (longer - (longest + 1f) / 2f) / (longer - 1f);
        }

        /// <summary>Pixels to a unit of the design.</summary>
        public static float Of(float width, float height)
        {
            float match = Match(width, height);
            return Math.Max(1f, width) / Width * (1f - match) + Math.Max(1f, height) / Height * match;
        }
    }

    /// <summary>
    /// The fluid 12-column grid (UI v2 spec 2.3), in panel units. Side margin = safe inset on that side
    /// + 32; gutter 32; column = (W - 2M - 352) / 12 capped at 140 (108 is the design floor); content is centred when the
    /// clamp leaves room. Below the 108 floor (a split-screen or a 4:3 tablet window) the columns shrink
    /// rather than overflow the margins: the grid always fits, and <see cref="Compressed"/> says so. On a 2340x1080 iPhone the panel is
    /// 2109x973.5 (PanelSettings' match 0.5 blends the two ratios linearly: scale 1.109); with a 120 inset the grid is
    /// x 152..1957 with 121-unit columns. The spec's 2120x978 (and its 122-unit columns, 154k - 32 spans) assumed a log blend.
    /// </summary>
    public readonly struct UiGrid
    {
        public const int Columns = 12;
        public const float Gutter = 32f;
        public const float EdgeMargin = 32f;
        public const float MinColumn = 108f;
        public const float MaxColumn = 140f;

        /// <summary>Top band y 40..136; content from 168; action bar 128 tall.</summary>
        public const float TopBandTop = 40f;
        public const float TopBandHeight = 96f;
        public const float ContentTop = 168f;
        public const float ActionBarHeight = 128f;
        /// <summary>The action bar's bottom sits max(safe bottom + 32, 64) above the panel's bottom.</summary>
        public const float ActionBarMinGap = 64f;

        public readonly float Width;
        public readonly float Height;
        public readonly float Left;
        public readonly float Column;
        public readonly float BottomInset;

        public UiGrid(float panelWidth, float panelHeight, float safeLeft, float safeRight, float safeBottom = 0f)
        {
            Width = panelWidth;
            Height = panelHeight;
            BottomInset = Math.Max(0f, safeBottom);
            float ml = Math.Max(0f, safeLeft) + EdgeMargin;
            float mr = Math.Max(0f, safeRight) + EdgeMargin;
            float free = panelWidth - ml - mr - Gutter * (Columns - 1);
            float col = free / Columns;
            // Never wider than the space between the margins: below the floor the columns shrink.
            Column = Math.Max(0f, Math.Min(MaxColumn, col));
            float used = Column * Columns + Gutter * (Columns - 1);
            // Centre the grid in the space between the margins when the clamp leaves slack.
            Left = ml + Math.Max(0f, (panelWidth - ml - mr - used) * 0.5f);
        }

        /// <summary>True when the panel is too narrow for 108-unit columns and they shrank to fit.</summary>
        public bool Compressed => Column < MinColumn;

        public float Pitch => Column + Gutter;
        public float ContentWidth => Column * Columns + Gutter * (Columns - 1);
        public float Right => Left + ContentWidth;

        /// <summary>x of column <paramref name="n"/> (1-based).</summary>
        public float ColumnStart(int n) => Left + (n - 1) * Pitch;

        /// <summary>Width of <paramref name="k"/> columns and the gutters between them.</summary>
        public float SpanWidth(int k) => k * Pitch - Gutter;

        /// <summary>y of the action bar's top edge.</summary>
        public float ActionBarTop => Height - Math.Max(BottomInset + EdgeMargin, ActionBarMinGap) - ActionBarHeight;
    }
}

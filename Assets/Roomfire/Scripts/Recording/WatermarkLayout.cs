using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Recording
{
    public enum WatermarkCorner { TopLeft, TopRight, BottomLeft, BottomRight }

    /// <summary>Stand-in for the purchase system. Pro is never granted in the MVP (decision 11).</summary>
    public static class Entitlements
    {
        public static bool IsPro => false;
    }

    /// <summary>
    /// Where the watermark goes on a frame of either shape (16:9 recordings, 9:16 exports). Everyone
    /// gets the default (top-left, 8% of the frame's shorter side, 70% opacity). Pro users may pick
    /// another corner and a size within limits; nobody can turn it off or push it out of the safe
    /// zone, which RecordingFormat.SafeZone sets per shape.
    /// </summary>
    public struct WatermarkLayout
    {
        public const float DefaultWidth = 0.08f;
        public const float MinWidth = 0.06f;
        public const float MaxWidth = 0.16f;
        public const float Opacity = 0.70f;

        public WatermarkCorner Corner;
        /// <summary>Logo width as a fraction of the frame's shorter side.</summary>
        public float Width;
        /// <summary>The frame shows the HUD too: whatever the corner, the logo goes where nothing of it stands.</summary>
        public bool WithHud;

        public static WatermarkLayout Default => new WatermarkLayout { Corner = WatermarkCorner.TopLeft, Width = DefaultWidth };

        /// <summary>Applies the entitlement and limits. Non-Pro users always get the default.</summary>
        public static WatermarkLayout Resolve(WatermarkLayout requested, bool isPro)
        {
            if (!isPro) { requested.Corner = WatermarkCorner.TopLeft; requested.Width = DefaultWidth; }
            requested.Width = Mathf.Clamp(requested.Width <= 0f ? DefaultWidth : requested.Width, MinWidth, MaxWidth);
            return requested;
        }

        /// <summary>Logo width in pixels on a frame of this size.</summary>
        public int PixelWidth(int frameWidth, int frameHeight) => Mathf.RoundToInt(Width * Mathf.Min(frameWidth, frameHeight));

        /// <summary>Rect (x, y, w, h) with a top-left origin, in fractions of the frame; logoAspect is height / width.</summary>
        public Vector4 Rect(float logoAspect, int frameWidth, int frameHeight)
        {
            bool left = Corner == WatermarkCorner.TopLeft || Corner == WatermarkCorner.BottomLeft;
            bool top = Corner == WatermarkCorner.TopLeft || Corner == WatermarkCorner.TopRight;
            var r = RecordingFormat.WatermarkRect(left, top, Width, logoAspect, frameWidth, frameHeight, WithHud);
            return new Vector4(r.X, r.Y, r.W, r.H);
        }
    }
}

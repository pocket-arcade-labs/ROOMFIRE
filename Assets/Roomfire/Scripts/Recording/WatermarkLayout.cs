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
    /// Where the watermark goes on a 9:16 frame. Everyone gets the default (top-left, 8% of width,
    /// 70% opacity). Pro users may pick another corner and a size within limits; nobody can turn it
    /// off or push it out of the safe zone. All values are fractions of the output frame.
    /// </summary>
    public struct WatermarkLayout
    {
        public const float DefaultWidth = 0.08f;
        public const float MinWidth = 0.06f;
        public const float MaxWidth = 0.16f;
        public const float Opacity = 0.70f;

        // Safe zone shared by TikTok and Instagram Reels on a 1080x1920 frame: keep clear of the
        // top status/tabs band, the right-hand action rail and the caption band at the bottom.
        public const float SafeLeft = 64f / 1080f;
        public const float SafeRight = 1f - 160f / 1080f;
        public const float SafeTop = 180f / 1920f;
        public const float SafeBottom = 1f - 440f / 1920f;

        public WatermarkCorner Corner;
        public float Width;

        public static WatermarkLayout Default => new WatermarkLayout { Corner = WatermarkCorner.TopLeft, Width = DefaultWidth };

        /// <summary>Applies the entitlement and limits. Non-Pro users always get the default.</summary>
        public static WatermarkLayout Resolve(WatermarkLayout requested, bool isPro)
        {
            if (!isPro) return Default;
            requested.Width = Mathf.Clamp(requested.Width <= 0f ? DefaultWidth : requested.Width, MinWidth, MaxWidth);
            return requested;
        }

        /// <summary>Rect (x, y, w, h) with a top-left origin, in fractions of a frame of the given aspect (h/w).</summary>
        public Vector4 Rect(float logoAspect, float frameAspect)
        {
            float w = Width;
            float h = w * logoAspect / frameAspect;
            bool left = Corner == WatermarkCorner.TopLeft || Corner == WatermarkCorner.BottomLeft;
            bool top = Corner == WatermarkCorner.TopLeft || Corner == WatermarkCorner.TopRight;
            float x = left ? SafeLeft : SafeRight - w;
            float y = top ? SafeTop : SafeBottom - h;
            return new Vector4(x, y, w, h);
        }
    }
}

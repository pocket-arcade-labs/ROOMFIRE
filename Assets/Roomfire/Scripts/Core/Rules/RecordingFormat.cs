namespace Roomfire.Core
{
    /// <summary>Shape of an exported video.</summary>
    public enum ClipAspect
    {
        /// <summary>16:9, the game's own landscape view (the default, DECISIONS 85).</summary>
        Landscape,
        /// <summary>9:16, a centre crop of the landscape recording for TikTok, Reels and Stories.</summary>
        Vertical,
    }

    /// <summary>A rectangle in fractions of a frame, top-left origin.</summary>
    public struct FrameRect
    {
        public float X, Y, W, H;
        public FrameRect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
    }

    /// <summary>
    /// Frame sizes, bitrates and burned-in overlay geometry of recordings, engine-free so they are
    /// unit tested. The game is landscape, so clips and recaps record at 16:9; a 9:16 export is a
    /// centre crop of that recording, re-encoded with the watermark burned again inside the
    /// vertical platforms' safe zone (spec §11.1, §11.3).
    /// </summary>
    public static class RecordingFormat
    {
        /// <summary>Frame size for an aspect: full HD on capable phones, 720p when memory is small.</summary>
        public static void OutputSize(ClipAspect aspect, bool big, out int width, out int height)
        {
            int longSide = big ? 1920 : 1280, shortSide = big ? 1080 : 720;
            width = aspect == ClipAspect.Landscape ? longSide : shortSide;
            height = aspect == ClipAspect.Landscape ? shortSide : longSide;
        }

        /// <summary>
        /// Frame size of a video of the whole screen, buttons and all: in the screen's own shape, as large as full HD (or
        /// 720p) has room for, which every phone can encode. Its width is a multiple of 16 and its height one of 8, as
        /// 1920 x 1080 has them, because encoders work in blocks.
        /// </summary>
        public static void ScreenSize(int screenWidth, int screenHeight, bool big, out int width, out int height)
        {
            OutputSize(ClipAspect.Landscape, big, out width, out height);
            if (screenWidth <= 0 || screenHeight <= 0) return;
            if ((long)screenWidth * height > (long)screenHeight * width) height = Blocks((float)width * screenHeight / screenWidth, 8, height);
            else width = Blocks((float)height * screenWidth / screenHeight, 16, width);
        }

        private static int Blocks(float side, int block, int most)
        {
            int whole = (int)(side / block + 0.5f) * block;
            return whole < most ? whole : most;
        }

        /// <summary>H.264 bitrate by pixel count, so a frame's shape does not change its quality: 6 Mbit/s at 720p, 10 at full HD.</summary>
        public static int VideoBitrate(int width, int height)
        {
            const float hd = 1280f * 720f, fullHd = 1920f * 1080f;
            float part = ((float)width * height - hd) / (fullHd - hd);
            return part <= 0f ? 6_000_000 : part >= 1f ? 10_000_000 : 6_000_000 + (int)(4_000_000f * part);
        }

        /// <summary>Less than this may be missing from a recording's sound: blocks of it that are still on their way (s).</summary>
        public const double SoundSlack = 0.25;

        /// <summary>
        /// How much silence a recording's sound needs after so many seconds, in samples of all channels, when it has
        /// <paramref name="have"/> of them. Its place in the video is told by counting samples, so where some never came
        /// (a hold-up, sound that was off for a moment) all that follows would be too early.
        /// </summary>
        public static long MissingSound(double seconds, int rate, int channels, long have, double slack = SoundSlack)
        {
            long missing = (long)(seconds * rate) * channels - have;
            return missing > slack * rate * channels ? missing - missing % channels : 0;
        }

        /// <summary>
        /// Watermark safe zone as left, top, right and bottom edges in fractions of the frame. A tall
        /// frame keeps clear of what TikTok and Reels draw over a 1080 x 1920 video (status and tabs
        /// at the top, the action rail on the right, the caption band at the bottom); a wide frame
        /// (WhatsApp, the gallery, the system sheet) only needs a margin from the edges.
        /// </summary>
        public static void SafeZone(int width, int height, out float left, out float top, out float right, out float bottom)
        {
            if (width < height)
            {
                left = 64f / 1080f;
                right = 1f - 160f / 1080f;
                top = 180f / 1920f;
                bottom = 1f - 440f / 1920f;
            }
            else
            {
                left = 0.04f;
                right = 0.96f;
                top = 0.06f;
                bottom = 0.94f;
            }
        }

        /// <summary>
        /// Below the HUD's first line (REC and the mode, at the top left) and above its killstreak buttons nothing else of
        /// it stands, in heights of the screen: there the mark goes on a video of the whole screen.
        /// </summary>
        public const float HudFreeTop = 0.12f, HudFreeBottom = 0.38f;

        /// <summary>
        /// Where the watermark goes. <paramref name="widthOfShortSide"/> is the logo's width as a
        /// fraction of the frame's shorter side (so it is the same size in pixels on a 1920 x 1080
        /// and a 1080 x 1920 frame); <paramref name="logoAspect"/> is the logo's height / width. With
        /// <paramref name="hud"/> the frame shows the HUD too, which leaves one place free.
        /// </summary>
        public static FrameRect WatermarkRect(bool left, bool top, float widthOfShortSide, float logoAspect, int width, int height, bool hud = false)
        {
            float shortSide = width < height ? width : height;
            float wPx = widthOfShortSide * shortSide;
            float w = wPx / width, h = wPx * logoAspect / height;
            SafeZone(width, height, out float sl, out float st, out float sr, out float sb);
            return hud ? new FrameRect(sl, HudFreeTop, w, h) : new FrameRect(left ? sl : sr - w, top ? st : sb - h, w, h);
        }

        /// <summary>
        /// The centre crop that turns a source of <paramref name="srcW"/> x <paramref name="srcH"/>
        /// into the output's aspect: the kept share of the source's width and height (one of them 1).
        /// A 9:16 cut of a 16:9 frame keeps 31.6% of its width.
        /// </summary>
        public static void CentreCrop(int srcW, int srcH, int dstW, int dstH, out float keepW, out float keepH)
        {
            float src = (float)srcW / srcH, dst = (float)dstW / dstH;
            keepW = src > dst ? dst / src : 1f;
            keepH = src > dst ? 1f : src / dst;
        }
    }
}

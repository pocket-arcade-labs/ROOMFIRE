using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Recording
{
    /// <summary>
    /// Supplies screen regions to blur in recordings. Not used by default: the owner chose an optional
    /// blur before sharing instead of automatic blur (spec §8, DECISIONS 37). When used, regions come
    /// from on-device *detection* or known player positions, never recognition. Rects are top-left-origin
    /// fractions of the screen.
    /// </summary>
    public interface IFaceRegionProvider
    {
        int GetRegions(Vector4[] screenRects);
    }

    public static class FaceBlur
    {
        public static IFaceRegionProvider Provider;

        private static readonly Vector4[] Screen = new Vector4[FrameCompositor.MaxBlurRects];
        private static readonly Vector4[] Output = new Vector4[FrameCompositor.MaxBlurRects];

        /// <summary>Maps screen rects through the centre crop into output rects and hands them to the compositor.</summary>
        public static void Apply(FrameCompositor compositor, float sourceAspect)
        {
            int n = Provider != null ? Mathf.Min(Provider.GetRegions(Screen), Screen.Length) : 0;
            float dstAspect = (float)compositor.Width / compositor.Height;
            for (int i = 0; i < n; i++)
            {
                var r = Screen[i];
                if (sourceAspect > dstAspect)
                {
                    float keep = dstAspect / sourceAspect, off = (1f - keep) * 0.5f;
                    r.x = (r.x - off) / keep; r.z /= keep;
                }
                else
                {
                    float keep = sourceAspect / dstAspect, off = (1f - keep) * 0.5f;
                    r.y = (r.y - off) / keep; r.w /= keep;
                }
                // Pad generously: a face partly outside the box is still a face.
                const float pad = 0.25f;
                r.x -= r.z * pad; r.y -= r.w * pad; r.z *= 1f + 2f * pad; r.w *= 1f + 2f * pad;
                Output[i] = r;
            }
            compositor.SetBlurRects(Output, n);
        }
    }

    /// <summary>The crosshair for Clean-HUD recordings, drawn as a full-frame overlay (spec §11.2).</summary>
    public static class CrosshairOverlay
    {
        public static Texture2D Create(int width, int height)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false) { name = "CleanCrosshair", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[width * height];
            int cx = width / 2, cy = height / 2;
            // Sized from the shorter side, so the crosshair in a 16:9 file matches the HUD's.
            RecordingFormat.Crosshair(width, height, out int gap, out int len, out int thick);
            var white = new Color32(255, 255, 255, 230);
            var shade = new Color32(0, 0, 0, 90);
            void Rect(int x0, int y0, int x1, int y1, Color32 c)
            {
                for (int y = Mathf.Max(0, y0); y < Mathf.Min(height, y1); y++)
                    for (int x = Mathf.Max(0, x0); x < Mathf.Min(width, x1); x++) px[y * width + x] = c;
            }
            int h = thick / 2;
            // Shadow first (1 px larger), then the white strokes, matching the HUD crosshair.
            for (int pass = 0; pass < 2; pass++)
            {
                int o = pass == 0 ? 1 : 0;
                var c = pass == 0 ? shade : white;
                Rect(cx - gap - len - o, cy - h - o, cx - gap + o, cy - h + thick + o, c);
                Rect(cx + gap - o, cy - h - o, cx + gap + len + o, cy - h + thick + o, c);
                Rect(cx - h - o, cy - gap - len - o, cx - h + thick + o, cy - gap + o, c);
                Rect(cx - h - o, cy + gap - o, cx - h + thick + o, cy + gap + len + o, c);
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}

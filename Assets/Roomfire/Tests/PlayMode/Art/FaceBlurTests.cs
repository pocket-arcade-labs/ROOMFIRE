using NUnit.Framework;
using Roomfire.Core;
using Roomfire.Recording;
using Roomfire.Tests.UiV2;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// A frame of a shared video with its faces blurred, as the exporter draws it: no feature of a face is left
    /// under its cover, and nothing outside the covers changes. Prints the picture (face_blur.png).
    /// </summary>
    public sealed class FaceBlurTests
    {
        private const int W = 1280, H = 720;

        [Test]
        public void FacesAreCovered_AndTheRestOfTheFrameIsNot()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Inconclusive("no graphics device");
            var faces = new[] { Face(330, 300, 170), Face(760, 250, 76), Face(1010, 270, 40) };
            var tracks = new FaceTracks((float)W / H);
            tracks.Add(0.0, faces, faces.Length);
            var covers = new FrameRect[FrameCompositor.MaxBlurRects];
            int n = tracks.At(0.0, covers);
            Assert.AreEqual(faces.Length, n);

            var source = Draw(faces);
            var c = new FrameCompositor(W, H, RecordingSettings.Watermark) { BurnWatermark = false };
            Color32[] bare, blurred;
            try
            {
                bare = Compose(c, source, null);
                c.SetBlurs(covers, n);
                blurred = Compose(c, source, "face_blur.png");
            }
            finally
            {
                c.Dispose();
                Object.Destroy(source);
            }

            foreach (var f in faces)
            {
                Assert.Greater(Features(bare, f), 100f, "the test's own face has eyes");
                Assert.Less(Features(blurred, f), 10f, "features show through the cover of the face at " + f.X.ToString("0.00"));
            }
            int changed = 0;
            for (int y = 0; y < H; y += 3)
                for (int x = 0; x < W; x += 3)
                {
                    bool inside = false;
                    for (int i = 0; i < n; i++)
                        inside |= x >= covers[i].X * W - 2 && x <= (covers[i].X + covers[i].W) * W + 2 && y >= covers[i].Y * H - 2 && y <= (covers[i].Y + covers[i].H) * H + 2;
                    if (!inside && Mathf.Abs(At(bare, x, y).g - At(blurred, x, y).g) > 2) changed++;
                }
            Assert.AreEqual(0, changed, "pixels outside the covers changed");
        }

        private static FrameRect Face(float x, float y, float high) =>
            new FrameRect((x - high * 0.4f) / W, (y - high * 0.5f) / H, high * 0.8f / W, high / H);

        /// <summary>
        /// How far any spot in the middle of a face stands out from what is an eye's width to both sides of it, or
        /// above and below: large for eyes and a mouth, near zero for the even shading from hair to skin.
        /// </summary>
        private static float Features(Color32[] px, FrameRect f)
        {
            float G(float u, float v) => At(px, (int)((f.X + f.W * u) * W), (int)((f.Y + f.H * v) * H)).g;
            float most = 0f;
            for (float v = 0.25f; v <= 0.85f; v += 0.02f)
                for (float u = 0.2f; u <= 0.8f; u += 0.02f)
                {
                    float here = G(u, v);
                    most = Mathf.Max(most, Mathf.Abs(here - (G(u - 0.19f, v) + G(u + 0.19f, v)) * 0.5f),
                        Mathf.Abs(here - (G(u, v - 0.12f) + G(u, v + 0.12f)) * 0.5f));
                }
            return most;
        }

        /// <summary>By column and row from the top.</summary>
        private static Color32 At(Color32[] px, int x, int y) => px[(H - 1 - y) * W + x];

        /// <summary>A room with plain drawn faces in it: hair, eyes, mouth, shoulders.</summary>
        private static Texture2D Draw(FrameRect[] faces)
        {
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    Color c = Color.Lerp(new Color(0.74f, 0.71f, 0.66f), new Color(0.62f, 0.60f, 0.57f), (float)y / H);
                    if ((x / 40 + y / 40) % 2 == 0) c *= 0.93f;
                    foreach (var f in faces)
                    {
                        float u = (x / (float)W - f.X) / f.W, v = (y / (float)H - f.Y) / f.H;
                        if (In(u, v, 0.5f, 2.15f, 1.2f, 1.0f)) c = new Color(0.20f, 0.29f, 0.36f);
                        if (In(u, v, 0.5f, 0.32f, 0.62f, 0.52f)) c = new Color(0.17f, 0.12f, 0.09f);
                        if (In(u, v, 0.5f, 0.56f, 0.46f, 0.50f)) c = new Color(0.80f, 0.60f, 0.49f);
                        if (In(u, v, 0.31f, 0.50f, 0.09f, 0.05f) || In(u, v, 0.69f, 0.50f, 0.09f, 0.05f)) c = new Color(0.08f, 0.07f, 0.07f);
                        if (In(u, v, 0.5f, 0.82f, 0.17f, 0.035f)) c = new Color(0.45f, 0.20f, 0.19f);
                    }
                    px[(H - 1 - y) * W + x] = c;
                }
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        private static bool In(float u, float v, float cu, float cv, float ru, float rv) =>
            (u - cu) * (u - cu) / (ru * ru) + (v - cv) * (v - cv) / (rv * rv) < 1f;

        private static Color32[] Compose(FrameCompositor c, Texture source, string file)
        {
            c.Compose(source, false);
            var was = RenderTexture.active;
            RenderTexture.active = c.Composite;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = was;
            if (file != null) UiV2SnapshotTests.Print(file, tex.EncodeToPNG());
            var px = tex.GetPixels32();
            Object.Destroy(tex);
            return px;
        }
    }
}

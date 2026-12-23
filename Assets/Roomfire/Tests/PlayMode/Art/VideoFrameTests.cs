using NUnit.Framework;
using Roomfire.Recording;
using Roomfire.Tests.UiV2;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// A frame as the phone's video encoder gets it, turned back into colours as a player does it: they are those of
    /// the screen, the right way up, with the crosshair where the shot goes. So they are once more when the game reads
    /// the frame back out of a video. Prints the picture (video_frame.png).
    /// The first videos from a real build held linear light and were far too dark (DECISIONS 170).
    /// </summary>
    public sealed class VideoFrameTests
    {
        private const int W = 1280, H = 720, Columns = 8, Rows = 4;
        /// <summary>The source is wider, as a phone's screen is: what is left and right of 16:9 is cut off.</summary>
        private const int SourceW = 1560;

        private byte[] _frame;
        private long _pts;

        [Test]
        public void AVideoHasTheColoursOfTheScreen()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Inconclusive("no graphics device");
            if (!SystemInfo.supportsAsyncGPUReadback) Assert.Inconclusive("nothing can be read back here");
            var source = Draw();
            var c = new FrameCompositor(W, H, RecordingSettings.Watermark) { BurnWatermark = false };
            c.FrameReady += (nv12, pts) => { _frame = nv12.ToArray(); _pts = pts; };
            Color32[] plain, crossed;
            byte[] video;
            try
            {
                plain = Encoded(c, source, 7);
                video = _frame;
                c.SetCrosshair(20f, 1f / 1080f, 1f);
                crossed = Encoded(c, source, 40);
            }
            finally
            {
                c.Dispose();
                Object.Destroy(source);
            }
            Print("video_frame.png", crossed);
            var read = ReadBack(video);

            for (int row = 0; row < Rows; row++)
                for (int col = 0; col < Columns; col++)
                {
                    int x = (col * 2 + 1) * W / Columns / 2, y = (row * 2 + 1) * H / Rows / 2;
                    Same(Patch(col, row), plain[y * W + x], "column " + col + ", row " + row);
                    Same(Patch(col, row), read[(H - 1 - y) * W + x], "read back, column " + col + ", row " + row);
                }

            // The ticks begin 20 of 1080 parts of the height from the middle, 14 long, 2.5 wide; the hit mark lies between them.
            int cx = W / 2, cy = H / 2, tick = Mathf.RoundToInt(27f * H / 1080f), mark = Mathf.RoundToInt(14f * 0.7071f * H / 1080f);
            Same(plain[(cy - 60) * W + cx], crossed[(cy - 60) * W + cx], "away from the crosshair");
            foreach (var at in new[] { (cx - tick, cy), (cx + tick, cy), (cx, cy - tick), (cx, cy + tick), (cx - mark, cy - mark), (cx + mark, cy + mark) })
                Assert.Greater(Bright(crossed, at.Item1, at.Item2), 170, "no crosshair at " + at);
        }

        private Color32[] Encoded(FrameCompositor c, Texture source, long pts)
        {
            _frame = null;
            c.Submit(source, false, pts);
            c.Flush();
            Assert.IsNotNull(_frame, "no frame came back");
            Assert.AreEqual(pts, _pts);
            Assert.AreEqual(W * H * 3 / 2, _frame.Length);
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int chroma = W * (H + y / 2) + (x & ~1);
                    float l = 1.1644f * (_frame[y * W + x] - 16), cb = _frame[chroma] - 128, cr = _frame[chroma + 1] - 128;
                    px[y * W + x] = new Color32(Byte(l + 1.7927f * cr), Byte(l - 0.2132f * cb - 0.5329f * cr), Byte(l + 2.1124f * cb), 255);
                }
            return px;
        }

        private static Color32[] ReadBack(byte[] nv12)
        {
            VideoReader.Stand = path => new PretendVideo(W, H, nv12);
            var reader = new VideoReader("");
            try
            {
                VideoReaderTests.Run(reader.Opening());
                VideoReaderTests.Run(reader.Next());
                Assert.AreEqual(VideoReader.Ready, reader.State);
                return VideoReaderTests.Read(reader.Picture);
            }
            finally
            {
                reader.Dispose();
                VideoReader.Stand = null;
            }
        }

        private static byte Byte(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v), 0, 255);

        private static void Same(Color32 want, Color32 got, string where)
        {
            int off = Mathf.Max(Mathf.Abs(want.r - got.r), Mathf.Abs(want.g - got.g), Mathf.Abs(want.b - got.b));
            Assert.LessOrEqual(off, 6, where + " is " + got + " in the video and " + want + " on the screen");
        }

        /// <summary>The brightest of the pixels round a place.</summary>
        private static int Bright(Color32[] px, int x, int y)
        {
            int most = 0;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++) most = Mathf.Max(most, px[(y + dy) * W + x + dx].g);
            return most;
        }

        /// <summary>Greys from black to white, then colours: strong ones, those of a room, and dark ones.</summary>
        private static Color32 Patch(int col, int row)
        {
            if (row == 0) return new Color32((byte)(col * 255 / 7), (byte)(col * 255 / 7), (byte)(col * 255 / 7), 255);
            var c = Color.HSVToRGB(col / 8f, row == 1 ? 1f : 0.4f, row == 1 ? 1f : row == 2 ? 0.7f : 0.15f);
            return c;
        }

        /// <summary>The patches fill what 16:9 leaves of the picture; beside them it is pink.</summary>
        private static Texture2D Draw()
        {
            var px = new Color32[SourceW * H];
            int side = (SourceW - W) / 2;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < SourceW; x++)
                    px[(H - 1 - y) * SourceW + x] = x < side || x >= side + W ? new Color32(255, 0, 255, 255) : Patch((x - side) * Columns / W, y * Rows / H);
            var tex = new Texture2D(SourceW, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        private static void Print(string file, Color32[] topDown)
        {
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++) System.Array.Copy(topDown, y * W, px, (H - 1 - y) * W, W);
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            tex.SetPixels32(px);
            UiV2SnapshotTests.Print(file, tex.EncodeToPNG());
            Object.Destroy(tex);
        }
    }
}

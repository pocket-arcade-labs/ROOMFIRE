using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.Recording;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// What is made out of the game's own videos: the footage of a recap and a clip's 9:16 version show every picture at
    /// its own time, also those of a phone that filmed few and unevenly, and a file that cannot be read ends neither.
    /// The decoder is a pretend one (<see cref="PretendVideo"/>); the phone's own are tried on the virtual phone.
    /// </summary>
    public sealed class VideoReaderTests
    {
        private const int W = 320, H = 180;

        [TearDown]
        public void NoPretending()
        {
            VideoReader.Stand = null;
            ClipEncoder.Stand = null;
            ClipEncoder.StandSound = null;
            ClipEncoder.StandTakes = null;
        }

        [Test]
        public void ARecapShowsWhatWasOnTheScreenAtEachTime()
        {
            NeedsGraphics();
            // Two files of one match, filmed with holes, and between them one that a phone could not finish.
            var first = new[] { 0.0, 0.034, 0.9, 1.0, 3.2, 3.25, 6.0, 8.4, 9.97 };
            var last = new[] { 0.0, 0.5, 0.533, 4.0, 4.1, 7.7 };
            var match = new MatchRecording();
            match.Segments.Add(new RecordedSegment { Path = "first", Start = 2.0, End = 11.97 });
            match.Segments.Add(new RecordedSegment { Path = "broken", Start = 12.0, End = 22.0 });
            match.Segments.Add(new RecordedSegment { Path = "last", Start = 22.0, End = 29.7 });
            VideoReader.Stand = path => path == "first" ? new PretendVideo(W, H, first) : path == "last" ? new PretendVideo(W, H, last) { Dark = first.Length } : null;

            var c = new FrameCompositor(W, H, RecordingSettings.Watermark);
            var footage = new RecapFootage(match, c, W, H);
            try
            {
                // Three highlights, picture by picture as a recap goes: the second runs from the first file into the broken
                // one, the third to the very end of the last.
                int want = -1;
                foreach (var (from, to) in new[] { (2.8, 5.6), (9.8, 13.0), (25.5, 29.75) })
                    for (int f = 0; f < (to - from) * RecapRenderer.Fps; f++)
                    {
                        double time = from + f / (double)RecapRenderer.Fps;
                        Run(footage.Find(time));
                        if (time <= 11.97 + 0.05) want = At(first, time - 2.0);
                        else if (time >= 22.0) want = first.Length + At(last, time - 22.0); // where nothing can be read, the last one stays
                        Assert.AreEqual(want, PretendVideo.Number(Read(footage.Shown)[H / 2 * W + W / 2]), "at " + time.ToString("0.000"));
                    }
                Assert.AreEqual(1, footage.Unread);
                Assert.AreEqual(3, footage.Jumps); // to the start of each highlight, and nowhere else
            }
            finally
            {
                footage.Dispose();
                c.Dispose();
            }
            Assert.AreEqual(0, PretendVideo.Open, "a file was left open");
        }

        /// <summary>A match kept with its buttons is wider than its recap, which must not cut through them.</summary>
        [Test]
        public void FootageWithTheHudIsWholeInAWideRecap()
        {
            NeedsGraphics();
            const int across = 416, down = 192; // 19.5:9
            VideoReader.Stand = path => new PretendVideo(across, down, new[] { 0.0, 1.0 }) { Dark = 5 };
            foreach (var (hud, w, h) in new[] { (true, W, H), (false, W, H), (true, H, W) })
            {
                var match = new MatchRecording { WithHud = hud };
                match.Segments.Add(new RecordedSegment { Path = "match", Start = 0, End = 1.0 });
                var c = new FrameCompositor(w, h, RecordingSettings.Watermark);
                var footage = new RecapFootage(match, c, w, h);
                try
                {
                    Run(footage.Find(0.5));
                    var px = Read(footage.Shown);
                    // The rows that it fills: all of them where it is cut, and as many as its shape gives where it is whole.
                    int rows = hud && w > h ? Mathf.RoundToInt(w * (float)down / across) : h, bar = (h - rows) / 2;
                    for (int y = 0; y < h; y++)
                    {
                        if (Mathf.Abs(y - bar) < 2 || Mathf.Abs(y - (h - bar)) < 2) continue; // where the one goes over into the other
                        foreach (int x in new[] { 1, w / 2, w - 2 })
                            if (y >= bar && y < h - bar) Assert.AreEqual(5, PretendVideo.Number(px[y * w + x]), $"{x}, {y} of {w} x {h}");
                            else Assert.Less(px[y * w + x].g, 4, $"{x}, {y} of {w} x {h}");
                    }
                }
                finally
                {
                    footage.Dispose();
                    c.Dispose();
                }
            }
            Assert.AreEqual(0, PretendVideo.Open, "a file was left open");
        }

        private static int At(double[] times, double time)
        {
            int i = 0;
            while (i + 1 < times.Length && times[i + 1] <= time + 0.5 / RecapRenderer.Fps) i++;
            return i;
        }

        [UnityTest]
        public IEnumerator AClipsUprightVersionHasEveryPictureAndItsSoundAtTheirTimes([Values(false, true)] bool inTurns)
        {
            NeedsGraphics();
            var times = new[] { 0.0, 0.033, 0.066, 1.5, 4.75, 4.8, 5.0, 8.25 };
            var video = new PretendVideo(W, H, times);
            VideoReader.Stand = path => video;
            string folder = Path.Combine(Application.temporaryCachePath, "version-test"), clip = Path.Combine(folder, "ROOMFIRE_1.mp4");
            Directory.CreateDirectory(folder);
            // A slow phone gave its first picture 1.4 s after the button was pressed. The sound runs from the button, and
            // the video from that picture: what was heard before it (0.25 here) belongs to no version.
            const double first = 1.4;
            int before = (int)(first * 48000) * 2, after = 48000;
            var heard = new float[before + after];
            for (int i = 0; i < heard.Length; i++) heard[i] = i < before ? 0.25f : 0.5f;
            using (var sound = new PcmSidecar.Writer(clip, 48000, 2)) sound.Write(heard, heard.Length);
            var loud = new List<float>();
            ClipEncoder.StandSound = (track, samples, n) => { for (int i = 0; i < n; i++) loud.Add(samples[i]); };

            var got = new List<(int, double)>();
            ClipRecorder.OutputSize(ClipAspect.Vertical, out int w, out int h);
            ClipEncoder.Stand = (nv12, pts) =>
            {
                Assert.AreEqual(w * h * 3 / 2, nv12.Length);
                byte grey = nv12[h / 2 * w + w / 2];
                got.Add((PretendVideo.Number(grey), pts / 1e6));
            };
            // An iPhone's encoder takes no picture before it has the sound of the second after the last one, or knows that there is
            // no more: this clip's ends long before its pictures do.
            if (inTurns) ClipEncoder.StandTakes = soundOver => soundOver || loud.Count / 2 / 48000.0 >= (got.Count > 0 ? got[got.Count - 1].Item2 : 0) + 1;
            string done = null, failed = null;
            var root = new GameObject("VersionTest");
            var export = ClipExport.Create(root.transform);
            try
            {
                var upright = new ClipVersion(ClipAspect.Vertical, false);
                export.For(clip, first).Make(upright, null, p => done = p, why => failed = why);
                yield return Until(() => done != null || failed != null);
                Assert.IsNull(failed);
                Assert.AreEqual(ClipExport.OutputPathFor(clip, ClipAspect.Landscape, upright), done);
                Assert.AreEqual(times.Length, got.Count);
                for (int i = 0; i < times.Length; i++)
                {
                    Assert.AreEqual(i, got[i].Item1, "the picture sent as number " + i);
                    Assert.AreEqual(times[i], got[i].Item2, 2e-6);
                }
                Assert.AreEqual(after, loud.Count, "all of the sound from the first picture on");
                Assert.AreEqual(0.5f, loud[0], 1e-3f, "it begins with what was heard before the first picture");

                // One that ends in the middle is no version at all.
                done = null;
                VideoReader.Stand = path => new PretendVideo(W, H, times) { FailsAt = 5 };
                export.For(clip).Make(upright, null, p => done = p, why => failed = why);
                yield return Until(() => done != null || failed != null);
                Assert.IsNull(done);
                Assert.IsNotNull(failed);
                Assert.AreEqual(0, PretendVideo.Open, "a file was left open");
            }
            finally
            {
                Object.Destroy(root);
                Directory.Delete(folder, true);
            }
        }

        private static void NeedsGraphics()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Inconclusive("no graphics device");
            if (!SystemInfo.supportsAsyncGPUReadback) Assert.Inconclusive("nothing can be read back here");
        }

        private static IEnumerator Until(Func<bool> met)
        {
            for (float end = Time.realtimeSinceStartup + 60f; !met();)
            {
                Assert.Less(Time.realtimeSinceStartup, end, "nothing came of it in a minute");
                yield return null;
            }
        }

        /// <summary>Runs a coroutine, and those that it waits for, to its end at once.</summary>
        internal static void Run(IEnumerator routine)
        {
            while (routine.MoveNext())
                if (routine.Current is IEnumerator inner) Run(inner);
        }

        /// <summary>The pixels of a picture in the screen's bytes, bottom row first.</summary>
        internal static Color32[] Read(RenderTexture picture)
        {
            var was = RenderTexture.active;
            RenderTexture.active = picture;
            var tex = new Texture2D(picture.width, picture.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, picture.width, picture.height), 0, 0);
            tex.Apply();
            RenderTexture.active = was;
            var px = tex.GetPixels32();
            Object.Destroy(tex);
            return px;
        }
    }

    /// <summary>
    /// A pretend video. Either every picture is a flat grey of its own (<see cref="Number(byte)"/>), or all are the bytes
    /// it is given. An answer takes two looks at the state, as a phone's decoder takes its time.
    /// </summary>
    internal sealed class PretendVideo : IVideoSource
    {
        private const int Darkest = 30, Step = 12;
        /// <summary>How many of them are open.</summary>
        public static int Open { get; private set; }

        private readonly double[] _times;
        private readonly byte[] _bytes;
        private readonly bool _greys;
        private readonly GCHandle _pin;
        private int _at = -1, _state = VideoReader.Ready, _looks = 2;
        private bool _closed;

        /// <summary>The number of its first picture, and the one that cannot be decoded.</summary>
        public int Dark;
        public int FailsAt = -1;

        public PretendVideo(int width, int height, double[] times)
        {
            Width = width;
            Height = height;
            _times = times;
            _greys = true;
            _bytes = new byte[width * height * 3 / 2];
            _pin = GCHandle.Alloc(_bytes, GCHandleType.Pinned);
            Open++;
        }

        public PretendVideo(int width, int height, byte[] nv12) : this(width, height, new[] { 0.0 })
        {
            _greys = false;
            Buffer.BlockCopy(nv12, 0, _bytes, 0, _bytes.Length);
        }

        /// <summary>Which picture this is: by its brightness in a video, and on the screen.</summary>
        public static int Number(byte luma) => Mathf.RoundToInt((luma - Darkest) / (float)Step);
        public static int Number(Color32 screen) => Number((byte)Mathf.RoundToInt(16f + screen.g * 219f / 255f));

        public int State => _looks-- > 0 ? VideoReader.Working : _state;
        public long Length => (long)(_times[_times.Length - 1] * 1e6) + 33_333;
        public long Time => (long)Math.Round(_times[_at] * 1e6);
        public int Width { get; }
        public int Height { get; }
        public IntPtr Picture => _state == VideoReader.Ready && _at >= 0 ? _pin.AddrOfPinnedObject() : IntPtr.Zero;

        public void Next() => Show(_at + 1);

        public void Seek(long micros)
        {
            int i = 0;
            while (i + 1 < _times.Length && _times[i + 1] * 1e6 <= micros) i++;
            Show(i);
        }

        private void Show(int i)
        {
            Assert.IsFalse(_closed, "asked after it was closed");
            _looks = 2;
            _state = i == FailsAt ? VideoReader.Failed : i < _times.Length ? VideoReader.Ready : VideoReader.End;
            if (_state != VideoReader.Ready) return;
            _at = i;
            if (!_greys) return;
            int luma = Width * Height;
            for (int b = 0; b < _bytes.Length; b++) _bytes[b] = b < luma ? (byte)(Darkest + Step * (Dark + i)) : (byte)128;
        }

        public void Dispose()
        {
            Assert.IsFalse(_closed, "closed twice");
            _closed = true;
            _pin.Free();
            Open--;
        }
    }
}

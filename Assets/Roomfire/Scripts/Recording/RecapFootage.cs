using System;
using System.Collections;
using UnityEngine;

namespace Roomfire.Recording
{
    /// <summary>
    /// What was on the screen at a time of the match, for its recap. The files are gone through from picture to
    /// picture, and each stays until the next is due, as it did in the match: a phone that had a hard time filmed
    /// fewer than 30 a second, and unevenly. Only where a highlight begins is it jumped to. The times that are
    /// asked for only go up, as those of a recap do. Footage with the HUD is shown whole in a 16:9 recap, between
    /// black bars, or its buttons and numbers would be cut through; for 9:16 the middle has to do.
    /// </summary>
    public sealed class RecapFootage : IDisposable
    {
        /// <summary>A time so much after the picture at hand (s) is jumped to, a nearer one walked to.</summary>
        private const double FarAhead = 1.0;

        private readonly MatchRecording _match;
        private readonly FrameCompositor _compositor;
        private readonly bool _whole;
        private VideoReader _reader;
        private string _path;
        /// <summary>When the picture that was read last is due in its file (s), and whether it still has to be kept. For a file with
        /// nothing more to give that is never, so it is not asked again.</summary>
        private double _next;
        private bool _fresh;

        /// <summary>The picture of the time that was asked for last, in the shape of the recap.</summary>
        public RenderTexture Shown { get; }
        /// <summary>How many there were so far, how often it was jumped, and how many files could not be read.</summary>
        public int Pictures { get; private set; }
        public int Jumps { get; private set; }
        public int Unread { get; private set; }

        public RecapFootage(MatchRecording match, FrameCompositor compositor, int width, int height)
        {
            _match = match;
            _compositor = compositor;
            _whole = match.WithHud && width > height;
            Shown = ClipExport.Frame("RecapPicture", width, height);
        }

        /// <summary>Has <see cref="Shown"/> hold the picture of a time of the match (s); the last one stays where nothing was filmed.</summary>
        public IEnumerator Find(double time)
        {
            RecordedSegment seg = null;
            foreach (var s in _match.Segments)
                if (!s.Deleted && time >= s.Start - 1e-3 && time <= s.End + 0.05) { seg = s; break; }
            if (seg == null) yield break;

            if (_path != seg.Path)
            {
                _reader?.Dispose();
                _reader = new VideoReader(seg.Path);
                _path = seg.Path;
                yield return _reader.Opening();
                Arrived();
                if (_fresh) _next = double.NegativeInfinity; // it is open, and has given no picture yet
                _fresh = false;
            }

            double due = time - seg.Start + 0.5 / RecapRenderer.Fps;
            if (due > _next + FarAhead)
            {
                Jumps++;
                yield return _reader.Seek(due);
                Arrived();
                if (_fresh) Keep(); // also when it is a little late: the one before it is another highlight's
            }
            while (_next <= due)
            {
                if (_fresh) Keep();
                yield return _reader.Next();
                Arrived();
            }
        }

        private void Arrived()
        {
            _fresh = _reader.State == VideoReader.Ready;
            _next = _fresh ? _reader.Time : double.PositiveInfinity;
            if (_reader.State == VideoReader.Failed) Unread++;
        }

        private void Keep()
        {
            _fresh = false;
            _compositor.Crop(_reader.Picture, false, Shown, _whole);
            Pictures++;
        }

        public void Dispose()
        {
            _reader?.Dispose();
            _reader = null;
            Shown.Release();
            UnityEngine.Object.Destroy(Shown);
        }
    }
}

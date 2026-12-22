using System;
using System.Collections.Generic;

namespace Roomfire.Core
{
    /// <summary>
    /// What to cover at any moment of a clip, from the pictures a face detector looked at (a few a second).
    /// A face is followed from one look to the next, so its cover moves with it in between, is there a little
    /// before the face was first found and stays a little after it was lost: a detector misses a face that turns
    /// away for a moment, and one bare frame would show it. Boxes are fractions of the frame, top-left origin.
    /// </summary>
    public sealed class FaceTracks
    {
        /// <summary>How long a face is covered before it is first found and after it is last found (s).</summary>
        public const double Before = 0.3, After = 0.5;
        /// <summary>A cover is an ellipse in its box: whole up to this part of its radius, then soft (ClipComposite.shader).</summary>
        public const float Solid = 0.8f;

        // What a cover adds to the face's box, in parts of its width and height: hair and ears count as the face.
        private const float Side = 0.35f, Above = 0.45f, Below = 0.3f;
        /// <summary>How soon a lost face's own movement is taken to have stopped (s).</summary>
        private const double Coast = 0.15;

        private sealed class Track
        {
            public readonly List<double> Times = new List<double>();
            public readonly List<FrameRect> Boxes = new List<FrameRect>();
            public bool Taken;
        }

        private readonly List<Track> _tracks = new List<Track>();
        private readonly float _aspect;

        /// <param name="aspect">The frame's width / height, so that distances are the same both ways.</param>
        public FaceTracks(float aspect) { _aspect = aspect; }

        /// <summary>How many faces were found; one that was lost for longer than <see cref="After"/> counts again.</summary>
        public int Count => _tracks.Count;

        /// <summary>What the detector found in the frame at a time; times only grow.</summary>
        public void Add(double time, FrameRect[] faces, int count)
        {
            foreach (var t in _tracks) t.Taken = time - t.Times[t.Times.Count - 1] > After;
            var free = new List<FrameRect>(count);
            for (int i = 0; i < count; i++) free.Add(faces[i]);
            while (free.Count > 0)
            {
                Track best = null;
                int face = 0;
                double least = 1.0;
                foreach (var t in _tracks)
                {
                    if (t.Taken) continue;
                    for (int i = 0; i < free.Count; i++)
                    {
                        double d = Apart(t, time, free[i]);
                        if (d >= least) continue;
                        least = d; best = t; face = i;
                    }
                }
                if (best == null) break;
                Put(best, time, free[face]);
                free.RemoveAt(face);
            }
            foreach (var f in free)
            {
                var t = new Track();
                Put(t, time, f);
                _tracks.Add(t);
            }
        }

        private static void Put(Track t, double time, FrameRect box)
        {
            t.Times.Add(time);
            t.Boxes.Add(box);
            t.Taken = true;
        }

        /// <summary>How far a found face is from where a track would be: 1 is too far to be the same one.</summary>
        private double Apart(Track t, double time, FrameRect face)
        {
            int last = t.Times.Count - 1;
            var was = t.Boxes[last];
            float ratio = face.H / Math.Max(1e-5f, was.H);
            if (ratio < 0.5f || ratio > 2f) return 1.0;
            double dt = time - t.Times[last];
            var at = Drift(t, true, dt);
            double dx = (at.X + at.W * 0.5 - face.X - face.W * 0.5) * _aspect, dy = at.Y + at.H * 0.5 - face.Y - face.H * 0.5;
            // A quick turn of the phone moves the picture two of its heights a second.
            return Math.Sqrt(dx * dx + dy * dy) / (1.2 * was.H + 2.2 * dt);
        }

        /// <summary>A track's first or last box moved on by its own speed there, which dies away.</summary>
        private static FrameRect Drift(Track t, bool end, double dt)
        {
            int n = t.Times.Count;
            var box = t.Boxes[end ? n - 1 : 0];
            if (n < 2) return box;
            int a = end ? n - 2 : 0;
            double step = t.Times[a + 1] - t.Times[a];
            if (step <= 0) return box;
            float go = (float)(Coast * (1.0 - Math.Exp(-dt / Coast)) / step) * (end ? 1f : -1f);
            FrameRect p = t.Boxes[a], q = t.Boxes[a + 1];
            box.X += (q.X + q.W * 0.5f - p.X - p.W * 0.5f) * go;
            box.Y += (q.Y + q.H * 0.5f - p.Y - p.H * 0.5f) * go;
            return box;
        }

        /// <summary>Writes the boxes of what to cover at a time, the largest if there are more than fit; returns how many.</summary>
        public int At(double time, FrameRect[] covers)
        {
            int n = 0;
            foreach (var t in _tracks)
            {
                int last = t.Times.Count - 1;
                double early = t.Times[0] - time, late = time - t.Times[last];
                if (early > Before || late > After) continue;
                FrameRect box;
                double unsure; // seconds from the nearest look that found it
                if (early >= 0) { box = Drift(t, false, early); unsure = early; }
                else if (late >= 0) { box = Drift(t, true, late); unsure = late; }
                else
                {
                    int i = t.Times.BinarySearch(time);
                    if (i < 0) i = ~i - 1;
                    double since = time - t.Times[i], step = t.Times[i + 1] - t.Times[i];
                    box = Mix(t.Boxes[i], t.Boxes[i + 1], (float)(since / step));
                    unsure = Math.Min(since, step - since);
                }
                var cover = Cover(box, 1f + 0.6f * (float)Math.Min(0.5, unsure));
                if (n < covers.Length) { covers[n++] = cover; continue; }
                int least = 0;
                for (int i = 1; i < n; i++) if (Area(covers[i]) < Area(covers[least])) least = i;
                if (n > 0 && Area(cover) > Area(covers[least])) covers[least] = cover;
            }
            return n;
        }

        private static FrameRect Mix(FrameRect a, FrameRect b, float k) =>
            new FrameRect(a.X + (b.X - a.X) * k, a.Y + (b.Y - a.Y) * k, a.W + (b.W - a.W) * k, a.H + (b.H - a.H) * k);

        private static FrameRect Cover(FrameRect f, float grow)
        {
            float w = f.W * (1f + 2f * Side) * grow, h = f.H * (1f + Above + Below) * grow;
            float x = f.X + f.W * 0.5f, y = f.Y + f.H * (0.5f + (Below - Above) * 0.5f);
            return new FrameRect(x - w * 0.5f, y - h * 0.5f, w, h);
        }

        private static float Area(FrameRect r) => r.W * r.H;
    }
}

using System;
using System.Collections.Generic;

namespace Roomfire.Core
{
    public enum MomentKind { Kill, KillstreakEarned, Objective, FinalKill }

    /// <summary>Something worth showing, at a time on the recording clock (seconds).</summary>
    public struct Moment
    {
        public double Time;
        public MomentKind Kind;

        public Moment(double time, MomentKind kind)
        {
            Time = time;
            Kind = kind;
        }

        public static float WeightOf(MomentKind k)
        {
            switch (k)
            {
                case MomentKind.FinalKill: return 3f;
                case MomentKind.Objective: return 2f;
                case MomentKind.KillstreakEarned: return 1.5f;
                default: return 1f;
            }
        }
    }

    /// <summary>A recorded span on the recording clock that the recap may use.</summary>
    public struct TimeRange
    {
        public double Start;
        public double End;

        public TimeRange(double start, double end)
        {
            Start = start;
            End = end;
        }

        public double Length => End - Start;
        public bool Contains(double t) => t >= Start && t <= End;
    }

    public struct RecapClip
    {
        public double SourceStart;
        public double Duration;
        public float Weight;
        public double SourceEnd => SourceStart + Duration;
    }

    public sealed class RecapPlan
    {
        public readonly List<RecapClip> Clips = new List<RecapClip>();
        public double BeatSeconds;
        public double MomentsSeconds;
        public double IntroSeconds => RecapPlanner.IntroSeconds;
        public double StatsSeconds => RecapPlanner.StatsSeconds;
        public double OutroSeconds => RecapPlanner.OutroSeconds;
        public double TotalSeconds => IntroSeconds + MomentsSeconds + StatsSeconds + OutroSeconds;
    }

    /// <summary>
    /// Chooses the best moments of a match for the recap (spec §11.1): 15–30 s of highlights,
    /// highest-weighted first, shown in match order, each cut a whole number of beats long so
    /// cuts land on the music's beats (the music's first beat is placed at the end of the intro card).
    /// Only footage that was actually kept (<paramref name="footage"/>) is used.
    /// </summary>
    public static class RecapPlanner
    {
        public const double IntroSeconds = 0.5;
        public const double StatsSeconds = 1.5;
        public const double OutroSeconds = 2.0;
        public const double MinMoments = 15.0;
        public const double MaxMoments = 30.0;
        public const double PreRoll = 2.5;
        public const double PostRoll = 1.0;
        public const int MinBeatsPerClip = 2;
        /// <summary>How long (seconds) after the last picture of a range a moment still belongs to it.</summary>
        public const double LateMoment = 0.25;
        private const double Eps = 1e-6;

        public static RecapPlan Plan(IReadOnlyList<Moment> moments, IReadOnlyList<TimeRange> footage, double bpm)
        {
            if (bpm <= 0) throw new ArgumentOutOfRangeException(nameof(bpm));
            var plan = new RecapPlan { BeatSeconds = 60.0 / bpm };
            if (footage == null || footage.Count == 0) return plan;
            double beat = plan.BeatSeconds;
            double minClip = beat * MinBeatsPerClip;

            // 1. One window per moment, clipped to the footage range that holds the moment.
            var windows = new List<RecapClip>();
            if (moments != null)
            {
                for (int i = 0; i < moments.Count; i++)
                {
                    var m = moments[i];
                    int r = RangeContaining(footage, m.Time);
                    if (r < 0)
                    {
                        // The kill that ends a match ends its recording in the same frame, so it lies just after the last picture.
                        r = RangeContaining(footage, m.Time - LateMoment);
                        if (r < 0) continue;
                        m.Time = footage[r].End;
                    }
                    double s = Math.Max(m.Time - PreRoll, footage[r].Start);
                    double e = Math.Min(m.Time + PostRoll, footage[r].End);
                    if (e - s < Eps) continue;
                    windows.Add(new RecapClip { SourceStart = s, Duration = e - s, Weight = Moment.WeightOf(m.Kind) });
                }
            }

            // No moments: the end of the match is the highlight, the last of it that is long enough for a cut.
            if (windows.Count == 0)
            {
                int l = footage.Count - 1;
                while (l > 0 && footage[l].Length < minClip) l--;
                var last = footage[l].Length < minClip ? footage[footage.Count - 1] : footage[l];
                double len = Math.Min(MinMoments, last.Length);
                windows.Add(new RecapClip { SourceStart = last.End - len, Duration = len, Weight = 0f });
            }

            // 2. Merge overlapping windows; weights add up (a double kill beats two single kills).
            windows.Sort((a, b) => a.SourceStart.CompareTo(b.SourceStart));
            var merged = new List<RecapClip>();
            foreach (var w in windows)
            {
                if (merged.Count > 0 && w.SourceStart <= merged[merged.Count - 1].SourceEnd + Eps
                    && SameRange(footage, merged[merged.Count - 1].SourceStart, w.SourceEnd))
                {
                    var prev = merged[merged.Count - 1];
                    double end = Math.Max(prev.SourceEnd, w.SourceEnd);
                    prev.Duration = end - prev.SourceStart;
                    prev.Weight += w.Weight;
                    merged[merged.Count - 1] = prev;
                }
                else merged.Add(w);
            }

            // 3. Best first until the budget is full; a window that does not fit is trimmed from its start.
            var ranked = new List<RecapClip>(merged);
            ranked.Sort((a, b) => b.Weight != a.Weight ? b.Weight.CompareTo(a.Weight) : b.SourceStart.CompareTo(a.SourceStart));
            var chosen = new List<RecapClip>();
            double total = 0;
            foreach (var w in ranked)
            {
                double room = MaxMoments - total;
                if (room < minClip - Eps) break;
                var c = w;
                if (c.Duration > room)
                {
                    c.SourceStart = c.SourceEnd - room;
                    c.Duration = room;
                }
                chosen.Add(c);
                total += c.Duration;
            }

            // 4. Too short: grow pre-roll (earlier starts) round-robin within the footage.
            for (int pass = 0; total < MinMoments - Eps && pass < 64; pass++)
            {
                bool grew = false;
                for (int i = 0; i < chosen.Count && total < MinMoments - Eps; i++)
                {
                    var c = chosen[i];
                    double floor = Math.Max(footage[RangeContaining(footage, c.SourceEnd - Eps)].Start, PrevChosenEnd(chosen, c));
                    double grow = Math.Min(Math.Min(beat, MinMoments - total), c.SourceStart - floor);
                    if (grow <= Eps) continue;
                    c.SourceStart -= grow;
                    c.Duration += grow;
                    chosen[i] = c;
                    total += grow;
                    grew = true;
                }
                if (!grew) break;
            }

            // Still too short, because the footage begins just before (the menu was open, a call came): what went before that, too.
            for (int r = footage.Count - 1; r >= 0 && MinMoments - total >= minClip; r--)
            {
                var f = footage[r];
                if (f.Length < minClip || chosen.Exists(c => c.SourceEnd > f.Start + Eps && c.SourceStart < f.End - Eps)) continue;
                double len = Math.Min(MinMoments - total, f.Length);
                chosen.Add(new RecapClip { SourceStart = f.End - len, Duration = len, Weight = 0f });
                total += len;
            }

            // 5. Beat-snap every clip (adjusting its start), then keep the total within the maximum.
            chosen.Sort((a, b) => a.SourceStart.CompareTo(b.SourceStart));
            total = 0;
            for (int i = 0; i < chosen.Count; i++)
            {
                var c = chosen[i];
                double floor = Math.Max(footage[RangeContaining(footage, c.SourceEnd - Eps)].Start,
                                        i > 0 ? chosen[i - 1].SourceEnd : double.NegativeInfinity);
                int beats = (int)Math.Round(c.Duration / beat);
                beats = Math.Max(beats, MinBeatsPerClip);
                while (beats > MinBeatsPerClip && c.SourceEnd - beats * beat < floor - Eps) beats--;
                double d = beats * beat;
                if (c.SourceEnd - d < floor - Eps)
                {
                    // Not even the minimum fits before the previous clip: push this clip later if footage allows.
                    double rangeEnd = footage[RangeContaining(footage, c.SourceEnd - Eps)].End;
                    double end = Math.Min(rangeEnd, floor + d);
                    if (end - floor < d - Eps) { chosen.RemoveAt(i--); continue; }
                    c.SourceStart = end - d;
                }
                else c.SourceStart = c.SourceEnd - d;
                c.Duration = d;
                chosen[i] = c;
                total += d;
            }
            while (total > MaxMoments + Eps && chosen.Count > 0)
            {
                int longest = 0;
                for (int i = 1; i < chosen.Count; i++)
                    if (chosen[i].Duration > chosen[longest].Duration) longest = i;
                var c = chosen[longest];
                if (c.Duration - beat < minClip - Eps) { total -= c.Duration; chosen.RemoveAt(longest); continue; }
                c.SourceStart += beat;
                c.Duration -= beat;
                chosen[longest] = c;
                total -= beat;
            }

            plan.Clips.AddRange(chosen);
            plan.MomentsSeconds = total;
            return plan;
        }

        /// <summary>
        /// <paramref name="footage"/> without the spans in <paramref name="covered"/>, in which something else than
        /// the game was on the screen. Both are in the order of time.
        /// </summary>
        public static List<TimeRange> Without(IReadOnlyList<TimeRange> footage, IReadOnlyList<TimeRange> covered)
        {
            var open = new List<TimeRange>();
            foreach (var f in footage)
            {
                double from = f.Start;
                foreach (var c in covered)
                {
                    if (c.End <= from || c.Start >= f.End) continue;
                    if (c.Start > from) open.Add(new TimeRange(from, c.Start));
                    from = c.End;
                }
                if (from < f.End) open.Add(new TimeRange(from, f.End));
            }
            return open;
        }

        private static int RangeContaining(IReadOnlyList<TimeRange> footage, double t)
        {
            for (int i = 0; i < footage.Count; i++)
                if (footage[i].Contains(t)) return i;
            return -1;
        }

        private static bool SameRange(IReadOnlyList<TimeRange> footage, double a, double b)
        {
            int r = RangeContaining(footage, a);
            return r >= 0 && footage[r].Contains(b);
        }

        private static double PrevChosenEnd(List<RecapClip> chosen, RecapClip c)
        {
            double best = double.NegativeInfinity;
            foreach (var o in chosen)
                if (o.SourceEnd <= c.SourceStart + Eps && o.SourceEnd > best) best = o.SourceEnd;
            return best;
        }
    }
}

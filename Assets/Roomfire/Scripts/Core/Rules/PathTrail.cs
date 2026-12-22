using System;

namespace Roomfire.Core
{
    /// <summary>
    /// Where a player walked in the last seconds, in shared space: a point every <see cref="Step"/>, for the
    /// kill-cam (spec §5.5). Every phone feeds it the poses it draws that player from.
    /// </summary>
    public sealed class PathTrail
    {
        public const double Seconds = 3.0, Step = 0.1;
        /// <summary>After this long without a pose the walk starts anew: nobody knows what was in between.</summary>
        public const double Gap = 0.6;
        public const int MaxPoints = 32;

        private readonly V3[] _at = new V3[MaxPoints];
        private readonly double[] _time = new double[MaxPoints];
        private int _head, _count;

        public void Clear() { _head = 0; _count = 0; }

        public void Add(double time, V3 at)
        {
            if (_count > 0)
            {
                double since = time - _time[Slot(_count - 1)];
                if (Math.Abs(since) > Gap) Clear();
                else if (since < Step - 1e-6) return;
            }
            _at[_head] = at;
            _time[_head] = time;
            _head = (_head + 1) % MaxPoints;
            if (_count < MaxPoints) _count++;
        }

        /// <summary>
        /// The walk up to the latest point, oldest first, with the shake of the hand smoothed out of it.
        /// <paramref name="into"/> holds <see cref="MaxPoints"/>; returns how many it got.
        /// </summary>
        public int Copy(V3[] into)
        {
            int first = 0;
            while (first < _count && _time[Slot(_count - 1)] - _time[Slot(first)] > Seconds + 1e-6) first++;
            int n = _count - first;
            for (int i = 0; i < n; i++)
            {
                V3 p = _at[Slot(first + i)];
                if (i > 0 && i < n - 1) p = p * 0.5f + (_at[Slot(first + i - 1)] + _at[Slot(first + i + 1)]) * 0.25f;
                into[i] = p;
            }
            return n;
        }

        /// <summary>Where the <paramref name="i"/>th oldest point lies in the ring.</summary>
        private int Slot(int i) => (_head - _count + i + MaxPoints * 2) % MaxPoints;
    }
}

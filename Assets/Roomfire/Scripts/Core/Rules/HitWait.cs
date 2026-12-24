using System;
using System.Globalization;

namespace Roomfire.Core
{
    /// <summary>
    /// How long a shot waits for the host's word that it reached someone, on the phone that fired it: from the frame of
    /// the shot to the frame of the hit marker (spec: under 80 ms). The host's own phone has nothing to wait for.
    /// </summary>
    public sealed class HitWait
    {
        /// <summary>The last so many are kept.</summary>
        public const int Kept = 256;

        private readonly float[] _waits = new float[Kept], _sorted = new float[Kept];
        private int _next;

        public int Count { get; private set; }

        public void Clear() => Count = _next = 0;

        public void Add(double seconds)
        {
            _waits[_next] = (float)Math.Max(0.0, seconds);
            _next = (_next + 1) % Kept;
            if (Count < Kept) Count++;
        }

        /// <summary>This share of the shots (0 to 1) had the host's word within so many milliseconds.</summary>
        public float Within(float share)
        {
            if (Count == 0) return float.NaN;
            Array.Copy(_waits, _sorted, Count);
            Array.Sort(_sorted, 0, Count);
            return _sorted[Math.Max(0, (int)Math.Ceiling(share * Count) - 1)] * 1000f;
        }

        public override string ToString() => Count == 0
            ? "none"
            : string.Format(CultureInfo.InvariantCulture, "{0}, half within {1:0} ms, all within {2:0} ms", Count, Within(0.5f), Within(1f));
    }
}

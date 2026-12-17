namespace Roomfire.Core
{
    /// <summary>
    /// When a held trigger may fire next, independent of frame rate. Each shot is scheduled one
    /// interval after the previous shot's due time, not after the frame that fired it, so the
    /// fraction of a frame a shot fires late is carried into the next one: 850 RPM fires 850 a
    /// minute at 30 or 60 fps. At most one shot per <see cref="Ready"/> check (one a frame), so
    /// the host never receives two claims at the same instant; a shot more than one interval late
    /// (trigger released, magazine swapped, a long hitch) restarts the schedule instead of bursting
    /// to catch up.
    /// </summary>
    public struct FireCadence
    {
        private double _due;
        private bool _scheduled;

        /// <summary>True when a shot may fire at <paramref name="now"/>.</summary>
        public bool Ready(double now) => !_scheduled || now >= _due;

        /// <summary>
        /// Takes a shot at <paramref name="now"/> (call only when <see cref="Ready"/>) and schedules the
        /// next one <paramref name="interval"/> seconds after this one was due.
        /// </summary>
        public void Fire(double now, double interval)
        {
            bool carry = _scheduled && now - _due < interval;
            _due = (carry ? _due : now) + interval;
            _scheduled = true;
        }

        /// <summary>Blocks firing until <paramref name="seconds"/> after <paramref name="now"/> (dry fire).</summary>
        public void Hold(double now, double seconds)
        {
            _due = now + seconds;
            _scheduled = true;
        }

        /// <summary>Ready to fire at once (fresh spawn, new weapon).</summary>
        public void Reset() => _scheduled = false;
    }
}

namespace Roomfire.Core
{
    /// <summary>
    /// Whether a phone still knows the spot in the real room that the shared origin is on. ARKit and ARCore remember
    /// it as an anchor. One that is merely out of the camera's view says nothing. Only when the phone has lost itself
    /// since, or was away, does an anchor that is not seen mean that it may stand elsewhere than it believes.
    /// </summary>
    public sealed class SpotSense
    {
        /// <summary>After a pause the phone goes on saying of the anchor what it said before, for up to about this long (seconds) and so many frames.</summary>
        public const double StaleSeconds = 0.5;
        public const int StaleFrames = 15;
        /// <summary>In the room again for this long (seconds) without the spot, a phone will not find it any more.</summary>
        public const double GoneSeconds = 3.0;

        private readonly RoomSense _sense = new RoomSense();
        private bool _held, _broken, _away;
        private double _freshAt, _inRoom = double.NaN;
        private int _staleFrames;

        public bool Lost => _sense.Lost;
        public bool ForLong => _sense.ForLong;
        /// <summary>It was known once and is not now.</summary>
        public bool Missing => _held && _broken;
        /// <summary>It will not come back by itself.</summary>
        public bool Gone { get; private set; }

        /// <summary>There is another spot to remember from now on.</summary>
        public void Renew()
        {
            _held = _broken = _away = Gone = false;
            _inRoom = double.NaN;
            _sense.Tick(true, false, 0.0);
        }

        /// <summary>The phone was away, for a call or another app, and may have been carried off meanwhile.</summary>
        public void Return(double now)
        {
            if (!_held) return;
            _broken = _away = true;
            _freshAt = now + StaleSeconds;
            _staleFrames = StaleFrames;
        }

        /// <param name="roomLost">The phone does not know where in the room it is.</param>
        /// <param name="there">It still has the anchor.</param>
        /// <param name="seen">It says that it knows where the anchor is.</param>
        /// <param name="now">Seconds on this phone's clock.</param>
        /// <returns>Whether the spot is where the anchor is.</returns>
        public bool Tick(bool roomLost, bool there, bool seen, double now)
        {
            _broken |= roomLost;
            if (_staleFrames > 0) _staleFrames--;
            bool known = there && seen && now >= _freshAt && _staleFrames == 0;
            if (known)
            {
                _held = true;
                _broken = _away = false;
            }
            _sense.Tick(!Missing, _away, now);
            if (!Missing || roomLost) _inRoom = double.NaN;
            else if (double.IsNaN(_inRoom)) _inRoom = now;
            Gone = Missing && !roomLost && (!there || now - _inRoom >= GoneSeconds);
            return known;
        }
    }
}

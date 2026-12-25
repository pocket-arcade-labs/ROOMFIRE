using System;

namespace Roomfire.Core
{
    /// <summary>
    /// When something that gives nothing is started anew: after three seconds, then after twice as long each time, up to half
    /// a minute, since every start can hold the game up for a moment. For the microphone.
    /// </summary>
    public sealed class Patience
    {
        private const double First = 3, Most = 30; // seconds of nothing

        private double _since, _wait = First;

        /// <summary>How often it was started anew since it last gave something.</summary>
        public int Tries { get; private set; }

        /// <summary>It begins, or gives something.</summary>
        public void From(double now)
        {
            _since = now;
            _wait = First;
            Tries = 0;
        }

        /// <summary>Whether it is to be started anew now.</summary>
        public bool IsOver(double now)
        {
            if (now - _since < _wait) return false;
            _since = now;
            _wait = Math.Min(2 * _wait, Most);
            Tries++;
            return true;
        }
    }
}

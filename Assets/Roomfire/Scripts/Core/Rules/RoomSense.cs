namespace Roomfire.Core
{
    /// <summary>
    /// Whether a phone knows where in the room it is. A quick turn blurs the picture for a moment and the phone goes on
    /// by its motion sensors, so that counts only when it lasts. After a call or a locked screen it has not even a guess
    /// until it has recognised the room, so that counts at once.
    /// </summary>
    public sealed class RoomSense
    {
        /// <summary>How long (seconds) the phone's own guess is good enough to play on.</summary>
        public const double GraceSeconds = 1.0;
        /// <summary>Lost for this long (seconds), looking around has not helped.</summary>
        public const double LongSeconds = 8.0;

        public bool Lost { get; private set; }
        /// <summary>Lost for so long that the player has to do something else about it.</summary>
        public bool ForLong { get; private set; }
        /// <summary>It has known once: before that there was nothing to lose.</summary>
        public bool Found { get; private set; }
        private double _since = double.NaN;

        /// <param name="knows">The phone finds itself in the room.</param>
        /// <param name="atOnce">It does not, and has no guess to go on with either.</param>
        /// <param name="now">Seconds on this phone's clock.</param>
        public void Tick(bool knows, bool atOnce, double now)
        {
            if (knows)
            {
                Found = true;
                Lost = ForLong = false;
                _since = double.NaN;
                return;
            }
            if (double.IsNaN(_since)) _since = now;
            Lost |= atOnce || now - _since >= GraceSeconds;
            ForLong = Lost && now - _since >= LongSeconds;
        }

        /// <summary>The phone looks for a room from the beginning: what it knew of the last one is gone.</summary>
        public void Forget()
        {
            Found = Lost = ForLong = false;
            _since = double.NaN;
        }
    }
}

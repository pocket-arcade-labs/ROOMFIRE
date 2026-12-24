using System;

namespace Roomfire.Core
{
    /// <summary>What keeps a phone from knowing where in the room it is, as far as it says.</summary>
    public enum RoomTrouble : byte { None, Unknown, Dark, Fast, Plain, NoCamera }

    /// <summary>What the scan of a room asks the player for.</summary>
    public enum ScanStep : byte { Floor, Walls, Dark, Fast, Plain, NoCamera }

    /// <summary>
    /// The scan before a run (spec §4): what it asks for now, and when it is over. It asks for one thing at a time: the
    /// floor, then walls, and before either for whatever keeps the phone from knowing where it is. The time it may take
    /// counts only while the phone knows that, because in a run that starts without it every drone sticks to the screen.
    /// </summary>
    public sealed class RoomScan
    {
        public const double TimeoutSeconds = 20.0;
        public const int WallsWanted = 2;
        /// <summary>A quick turn names a trouble for a moment. It counts once it has lasted this long (seconds).</summary>
        public const double TroubleSeconds = 0.7;
        /// <summary>A trouble that is told of stays up this long (seconds), to be read.</summary>
        public const double ReadSeconds = 2.0;

        private RoomTrouble _trouble;
        private double _lasts, _shown, _counted;

        public ScanStep Step { get; private set; }
        public double TimeLeft => Math.Max(0.0, TimeoutSeconds - _counted);

        public void Begin()
        {
            Step = ScanStep.Floor;
            _trouble = RoomTrouble.None;
            _lasts = _shown = _counted = 0.0;
        }

        /// <param name="knows">The phone knows where in the room it is.</param>
        /// <param name="trouble">What keeps it from that at this moment.</param>
        /// <param name="seconds">Since the last call.</param>
        /// <returns>True when the scan is over.</returns>
        public bool Tick(bool knows, RoomTrouble trouble, bool floor, int walls, double seconds)
        {
            _lasts = trouble == _trouble ? _lasts + seconds : 0.0;
            _trouble = trouble;
            _shown += seconds;
            var step = trouble > RoomTrouble.Unknown && _lasts >= TroubleSeconds ? Of(trouble)
                : floor ? ScanStep.Walls : ScanStep.Floor;
            if (step != Step && (Step <= ScanStep.Walls || _shown >= ReadSeconds))
            {
                Step = step;
                _shown = 0.0;
            }
            if (!knows) return false;
            _counted += seconds;
            return (floor && walls >= WallsWanted) || _counted >= TimeoutSeconds;
        }

        private static ScanStep Of(RoomTrouble trouble)
        {
            switch (trouble)
            {
                case RoomTrouble.Dark: return ScanStep.Dark;
                case RoomTrouble.Fast: return ScanStep.Fast;
                case RoomTrouble.Plain: return ScanStep.Plain;
                default: return ScanStep.NoCamera;
            }
        }
    }
}

namespace Roomfire.Core
{
    /// <summary>
    /// How full a phone may be and still film. A whole match comes close to a gigabyte, and a phone that has no room at all
    /// loses more than the video: its file cannot be closed any more, and neither can the player's own progress be saved.
    /// </summary>
    public static class RecordingRoom
    {
        /// <summary>Free bytes that filming leaves alone: for the recap, its other versions, the copy in the gallery, and the phone itself.</summary>
        public const long Stays = 300_000_000;
        /// <summary>Free bytes a match needs to be filmed at all: with less it would soon be over.</summary>
        public const long Begins = 500_000_000;

        /// <summary>Whether a match can be filmed from here on.</summary>
        /// <param name="free">Free bytes; negative where the phone does not say, which is no reason not to film.</param>
        /// <param name="whole">
        /// What the match filmed as one video has taken so far (<see cref="Bytes"/>), 0 when only its highlights are kept. That
        /// much is needed once more before it can leave the game: joined after a call, and copied into the gallery.
        /// </param>
        public static bool CanBegin(long free, long whole = 0) => free < 0 || free >= Begins + whole;

        /// <summary>Whether filming has to end now, and no clip can begin.</summary>
        public static bool IsShort(long free, long whole = 0) => free >= 0 && free < Stays + whole;

        /// <summary>What so many seconds take at so many bits a second, picture and sound.</summary>
        public static long Bytes(double seconds, long bitrate) => seconds > 0 ? (long)(seconds * bitrate / 8.0) : 0;
    }
}

using System;

namespace Roomfire.Core
{
    /// <summary>
    /// Keeps a recording's sound beside its picture. The place of a sound in the video is told by counting samples, so where
    /// none came (a hold-up, a microphone that begins to hear a moment late, earbuds being connected) silence takes their
    /// place. Counts the samples of all channels.
    /// </summary>
    public sealed class SoundClock
    {
        private readonly int _rate, _channels;
        private long _given;   // since the beginning, silence too
        private long _silence; // still to be given, before the sound that waits

        public SoundClock(int rate, int channels)
        {
            _rate = rate;
            _channels = channels;
        }

        /// <summary>The recording begins.</summary>
        public void Begin() => _given = _silence = 0;

        /// <summary>
        /// Samples to give now, so many seconds after the beginning, when <paramref name="waiting"/> of them have come. More go
        /// on coming, so whoever gives them takes this many and no more. <paramref name="slack"/>: seconds of sound that may
        /// still be on their way; none while a microphone has not been heard yet.
        /// </summary>
        public int Due(double seconds, long waiting, double slack = RecordingFormat.SoundSlack)
        {
            _silence += RecordingFormat.MissingSound(seconds, _rate, _channels, _given + _silence + waiting, slack);
            return (int)Math.Min(_silence + waiting, int.MaxValue);
        }

        /// <summary>How many of the next <paramref name="most"/> samples are silence, in whole frames. They count as given.</summary>
        public int Silence(int most)
        {
            int n = (int)Math.Min(_silence, most);
            n -= n % _channels;
            _silence -= n;
            _given += n;
            return n;
        }

        /// <summary>So many samples of the sound itself were given.</summary>
        public void Gave(int samples) => _given += samples;
    }
}

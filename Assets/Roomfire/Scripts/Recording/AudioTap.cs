using System.Threading;
using UnityEngine;

namespace Roomfire.Recording
{
    /// <summary>
    /// Copies the mixed game audio off the audio thread. Lives next to the AudioListener;
    /// OnAudioFilterRead writes into a single-producer/single-consumer ring and the main thread
    /// drains it into the encoder. No allocations after construction.
    /// </summary>
    [RequireComponent(typeof(AudioListener))]
    public sealed class AudioTap : MonoBehaviour
    {
        private const int RingSeconds = 2;

        private float[] _ring;
        private int _capacity;
        private long _written; // samples (interleaved) written by the audio thread
        private long _read;    // samples consumed by the main thread
        private volatile bool _armed;

        public int SampleRate { get; private set; }
        public int Channels { get; private set; }
        public long DroppedSamples { get; private set; }

        private void Awake()
        {
            SampleRate = AudioSettings.outputSampleRate;
            Channels = AudioSettings.speakerMode == AudioSpeakerMode.Mono ? 1 : 2;
            _capacity = SampleRate * Channels * RingSeconds;
            _ring = new float[_capacity];
        }

        public void Arm()
        {
            Interlocked.Exchange(ref _read, Interlocked.Read(ref _written));
            DroppedSamples = 0;
            _armed = true;
        }

        public void Disarm() => _armed = false;

        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (!_armed || _ring == null) return;
            long w = Interlocked.Read(ref _written);
            int n = data.Length;
            if (channels == Channels)
            {
                for (int i = 0; i < n; i++) _ring[(int)((w + i) % _capacity)] = data[i];
                Interlocked.Exchange(ref _written, w + n);
            }
            else
            {
                // Down/up-mix to the encoder layout (first channel pair).
                int frames = n / channels;
                long o = w;
                for (int f = 0; f < frames; f++)
                {
                    float l = data[f * channels];
                    float r = channels > 1 ? data[f * channels + 1] : l;
                    if (Channels == 1) _ring[(int)(o++ % _capacity)] = 0.5f * (l + r);
                    else { _ring[(int)(o++ % _capacity)] = l; _ring[(int)(o++ % _capacity)] = r; }
                }
                Interlocked.Exchange(ref _written, o);
            }
        }

        /// <summary>
        /// Samples to drain now. The audio thread goes on adding to them, so whoever empties the tap takes this many and
        /// no more: where sound is mixed faster than it is played (a machine without a sound card), it is never empty.
        /// </summary>
        public int Waiting => (int)System.Math.Min(Interlocked.Read(ref _written) - _read, _capacity);

        /// <summary>Copies up to dst.Length available samples (whole frames), and at most <paramref name="most"/>, into dst. Returns the count copied.</summary>
        public int Drain(float[] dst, int most)
        {
            long w = Interlocked.Read(ref _written);
            long r = _read;
            long available = w - r;
            if (available > _capacity)
            {
                DroppedSamples += available - _capacity;
                r = w - _capacity;
                available = _capacity;
            }
            int count = (int)System.Math.Min(available, System.Math.Min(dst.Length, most));
            count -= count % Channels;
            for (int i = 0; i < count; i++) dst[i] = _ring[(int)((r + i) % _capacity)];
            _read = r + count;
            return count;
        }
    }
}

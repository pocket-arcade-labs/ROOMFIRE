using UnityEngine;

namespace Roomfire.Audio
{
    /// <summary>
    /// Keeps the sum of all sounds under full scale: a burst over a drone's blast is turned down for a moment
    /// instead of being cut off flat, which a phone's speaker gives back as rattle. It sits on the
    /// AudioListener ahead of the recorder's tap, so clips are recorded as they are heard.
    /// </summary>
    [RequireComponent(typeof(AudioListener))]
    public sealed class SoundLimiter : MonoBehaviour
    {
        private const float Top = 0.92f;
        private const float ReleaseSeconds = 0.09f;

        private float _gain = 1f, _back;

        private void Awake() => _back = Mathf.Exp(-1f / (ReleaseSeconds * AudioSettings.outputSampleRate));

        private void OnAudioFilterRead(float[] data, int channels)
        {
            float gain = _gain;
            for (int i = 0; i + channels <= data.Length; i += channels)
            {
                float peak = 0f;
                for (int c = 0; c < channels; c++)
                {
                    float v = data[i + c];
                    if (v < 0f) v = -v;
                    if (v > peak) peak = v;
                }
                gain = 1f - (1f - gain) * _back;
                if (peak * gain > Top) gain = Top / peak;
                if (gain > 0.9999f) continue;
                for (int c = 0; c < channels; c++) data[i + c] *= gain;
            }
            _gain = gain;
        }
    }
}

using UnityEngine;

namespace Roomfire.Recording
{
    /// <summary>
    /// A recap music bed with its beat grid. Cuts land on beats: the planner sizes each highlight
    /// to whole beats and the music starts so that a beat falls at the end of the intro card.
    /// The clip must be imported with Load Type "Decompress On Load" so its samples can be read.
    /// </summary>
    [CreateAssetMenu(menuName = "ROOMFIRE/Music Track", fileName = "MusicTrack")]
    public sealed class MusicTrack : ScriptableObject
    {
        public AudioClip Clip;
        [Tooltip("Tempo in beats per minute.")]
        public float Bpm = 120f;
        [Tooltip("Time of the first downbeat in the clip, seconds.")]
        public float FirstBeat;
        [Range(0f, 1f)] public float Volume = 0.8f;

        /// <summary>The licensed tracks ship in Resources/Music; until then a flagged placeholder is used.</summary>
        public static MusicTrack Default()
        {
            var tracks = Resources.LoadAll<MusicTrack>("Music");
            if (tracks != null && tracks.Length > 0) return tracks[Random.Range(0, tracks.Length)];
            return PlaceholderMusic.Create();
        }
    }

    /// <summary>
    /// PLACEHOLDER_ART: a synthesised 120 BPM percussion bed so beat-synced cuts can be tested before
    /// licensed music exists. The release art check fails while this is referenced (decision 8).
    /// </summary>
    public static class PlaceholderMusic
    {
        private static MusicTrack _track;

        public static MusicTrack Create()
        {
            if (_track != null) return _track;
            const int rate = 48000;
            const float bpm = 120f;
            int beats = 80; // 40 s, longer than any recap
            int samplesPerBeat = Mathf.RoundToInt(rate * 60f / bpm);
            var data = new float[beats * samplesPerBeat * 2];
            var rng = new System.Random(7);
            for (int b = 0; b < beats; b++)
            {
                int start = b * samplesPerBeat;
                bool bar = b % 4 == 0;
                // Kick on every beat (stronger on the bar), closed hat on the off-beat.
                for (int i = 0; i < samplesPerBeat / 2; i++)
                {
                    float t = i / (float)rate;
                    float env = Mathf.Exp(-t * 18f);
                    float freq = Mathf.Lerp(110f, 48f, Mathf.Clamp01(t * 12f));
                    float s = Mathf.Sin(2f * Mathf.PI * freq * t) * env * (bar ? 0.9f : 0.65f);
                    data[2 * (start + i)] += s;
                    data[2 * (start + i) + 1] += s;
                }
                int hat = start + samplesPerBeat / 2;
                for (int i = 0; i < rate / 40; i++)
                {
                    float t = i / (float)rate;
                    float s = ((float)rng.NextDouble() * 2f - 1f) * Mathf.Exp(-t * 90f) * 0.18f;
                    data[2 * (hat + i)] += s;
                    data[2 * (hat + i) + 1] += s;
                }
            }
            var clip = AudioClip.Create("PLACEHOLDER_ART_RecapMusic", data.Length / 2, 2, rate, false);
            clip.SetData(data, 0);
            _track = ScriptableObject.CreateInstance<MusicTrack>();
            _track.name = "PLACEHOLDER_ART_RecapMusic";
            _track.Clip = clip;
            _track.Bpm = bpm;
            _track.FirstBeat = 0f;
            _track.Volume = 0.7f;
            return _track;
        }
    }
}

using UnityEngine;

namespace Roomfire.Recording
{
    /// <summary>
    /// The recap's music with its beat grid. Cuts land on beats: the planner sizes each highlight to whole
    /// beats and the music starts so that a beat falls at the end of the intro card. The track is our own
    /// (tools/audio/music.py) and longer than any recap; its samples are read only while a recap is made.
    /// </summary>
    public sealed class MusicTrack
    {
        public AudioClip Clip;
        /// <summary>Beats per minute, and when the first downbeat comes (s).</summary>
        public float Bpm, FirstBeat;
        public float Volume;

        /// <summary>The track every recap gets (Resources/Music; BPM in tools/audio/music.py).</summary>
        public static MusicTrack Default() => new MusicTrack { Clip = Resources.Load<AudioClip>("Music/Recap"), Bpm = 110f, FirstBeat = 0f, Volume = 0.8f };
    }
}

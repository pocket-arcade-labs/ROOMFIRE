using System.Collections.Generic;
using UnityEngine;

namespace Roomfire.Audio
{
    /// <summary>
    /// Sounds at a place in the room (a hole in the wall, a piece of wreckage landing) and at the player's own
    /// ears. A fixed set of voices, the oldest reused when none is free; the same sound twice within an
    /// instant (a shotgun's pellets, a plate's pieces) plays once.
    /// </summary>
    public sealed class RoomSounds : MonoBehaviour
    {
        private const int Voices = 14;
        /// <summary>How near the sound is at full level and how far it is gone (m): a room, not a field.</summary>
        public const float Near = 0.8f, Far = 14f;
        private const float Instant = 0.035f;

        private readonly AudioSource[] _voices = new AudioSource[Voices];
        private readonly Dictionary<string, float> _last = new Dictionary<string, float>();
        private AudioSource _here;
        private int _next;

        public static RoomSounds Create(Transform parent)
        {
            var go = new GameObject("RoomSounds");
            go.transform.SetParent(parent, false);
            var s = go.AddComponent<RoomSounds>();
            for (int i = 0; i < Voices; i++)
            {
                var voice = new GameObject("Voice");
                voice.transform.SetParent(go.transform, false);
                s._voices[i] = voice.AddComponent<AudioSource>();
                Place(s._voices[i]);
            }
            s._here = go.AddComponent<AudioSource>();
            s._here.playOnAwake = false;
            s._here.spatialBlend = 0f;
            s._here.priority = 16;
            return s;
        }

        /// <summary>Makes a source sound from where it is in the room.</summary>
        public static void Place(AudioSource source)
        {
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = Near;
            source.maxDistance = Far;
            source.dopplerLevel = 0f;
        }

        public void At(string name, Vector3 point, float volume = 1f, float pitch = 1f)
        {
            if (Again(name)) return;
            for (int i = 0; i < Voices && _voices[_next].isPlaying; i++) _next = (_next + 1) % Voices;
            var voice = _voices[_next];
            _next = (_next + 1) % Voices;
            voice.Stop();
            voice.transform.position = point;
            voice.pitch = pitch * Random.Range(0.95f, 1.05f);
            voice.volume = volume;
            voice.clip = GameSounds.Get(name);
            voice.Play();
        }

        /// <summary>Something that happens to the player: no place, never cut off.</summary>
        public void Here(string name, float volume = 1f)
        {
            var clip = Again(name) ? null : GameSounds.Get(name);
            if (clip != null) _here.PlayOneShot(clip, volume);
        }

        private bool Again(string name)
        {
            float now = Time.unscaledTime;
            if (_last.TryGetValue(name, out float then) && now - then < Instant) return true;
            _last[name] = now;
            return false;
        }
    }
}

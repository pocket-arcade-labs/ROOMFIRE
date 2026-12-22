using System.Collections.Generic;
using UnityEngine;

namespace Roomfire.Audio
{
    /// <summary>
    /// The game's sounds by name: Resources/Audio, written by tools/audio/make.py, which also sets how loud
    /// each one is, so a clip plays at volume 1. A sound with several takes is name_1, name_2 and so on.
    /// </summary>
    public static class GameSounds
    {
        private const string Folder = "Audio/";

        private static readonly Dictionary<string, AudioClip[]> Loaded = new Dictionary<string, AudioClip[]>();
        private static readonly Dictionary<string, int> Last = new Dictionary<string, int>();
        private static readonly System.Random Rng = new System.Random();
        /// <summary>Every clip, held so that none is let go and read again.</summary>
        private static AudioClip[] _all = new AudioClip[0];

        /// <summary>Starts reading every clip in the background, so the first shot does not wait for its sound.</summary>
        public static int Warm()
        {
            if (_all.Length == 0) _all = Resources.LoadAll<AudioClip>("Audio");
            return _all.Length;
        }

        /// <summary>All takes of a sound; empty if there is none of that name.</summary>
        public static AudioClip[] Takes(string name)
        {
            if (Loaded.TryGetValue(name, out var takes) && (takes.Length == 0 || takes[0] != null)) return takes;
            var found = new List<AudioClip>();
            var clip = Resources.Load<AudioClip>(Folder + name);
            if (clip != null) found.Add(clip);
            else
                for (int i = 1; (clip = Resources.Load<AudioClip>(Folder + name + "_" + i)) != null; i++) found.Add(clip);
            if (found.Count == 0) Debug.LogError("There is no sound " + name + " (tools/audio/make.py)");
            return Loaded[name] = found.ToArray();
        }

        /// <summary>One take of a sound, never the same one twice running if it has several; null if there is none.</summary>
        public static AudioClip Get(string name)
        {
            var takes = Takes(name);
            if (takes.Length < 2) return takes.Length == 0 ? null : takes[0];
            int i = Rng.Next(takes.Length);
            if (Last.TryGetValue(name, out int last) && i == last) i = (i + 1) % takes.Length;
            Last[name] = i;
            return takes[i];
        }
    }
}

using System.Collections.Generic;
using Roomfire.Core;
using Roomfire.UI.V2;
using Roomfire.Weapons;
using UnityEngine;

namespace Roomfire.Audio
{
    /// <summary>
    /// The sounds of the cue sheet (Roomfire.Core.UiCues): a cue's clip has its id's name with _ for a dot.
    /// A cue with a host time starts at that moment on the audio clock, so every phone in the room plays it together.
    /// </summary>
    public sealed class UiSounds : MonoBehaviour, IUiSound
    {
        /// <summary>The steps of result.banner.</summary>
        public const int Won = 1, Lost = -1, Drawn = 0;

        private readonly AudioSource[] _voices = new AudioSource[4];
        private readonly Dictionary<string, string> _names = new Dictionary<string, string>();
        private int _next;

        public static UiSounds Create(Transform parent)
        {
            var go = new GameObject("UiSounds");
            go.transform.SetParent(parent, false);
            var s = go.AddComponent<UiSounds>();
            for (int i = 0; i < s._voices.Length; i++)
            {
                var v = s._voices[i] = go.AddComponent<AudioSource>();
                v.playOnAwake = false;
                v.spatialBlend = 0f;
                v.priority = 8;
            }
            return s;
        }

        /// <summary>The clip of a cue: the countdown ends on its own sound, and the result has three.</summary>
        public static string ClipName(string id, int step)
        {
            string name = id.Replace('.', '_');
            if (id == UiCues.Countdown) return step <= 0 ? name + "_go" : name;
            if (id == UiCues.ResultBanner) return name + (step > 0 ? "_win" : step < 0 ? "_lose" : "_draw");
            return name;
        }

        public void Play(in UiCue cue, in UiCueContext context)
        {
            string name;
            if (cue.Id == UiCues.Countdown || cue.Id == UiCues.ResultBanner) name = ClipName(cue.Id, context.Step);
            else if (!_names.TryGetValue(cue.Id, out name)) _names[cue.Id] = name = ClipName(cue.Id, 0);
            var clip = GameSounds.Get(name);
            if (clip == null) return;
            var v = _voices[_next];
            _next = (_next + 1) % _voices.Length;
            v.Stop();
            v.clip = clip;
            v.pitch = context.Pitch;
            double wait = context.HasHostTime ? context.HostTime - UiFeedback.HostNow() : 0.0;
            if (wait > 0.01) v.PlayScheduled(AudioSettings.dspTime + wait);
            else v.Play();
        }
    }

    /// <summary>The cue sheet's haptics on the motor the weapons use; the VIBRATION setting is read there.</summary>
    public sealed class UiVibrations : IUiHaptics
    {
        public void Play(UiHaptic haptic, in UiCue cue, in UiCueContext context)
        {
            switch (haptic)
            {
                case UiHaptic.Selection: Haptics.Pulse(0.22f, 0.95f); break;
                case UiHaptic.ToggleOn: Haptics.Pulse(0.34f, 0.9f); break;
                case UiHaptic.ToggleOff: Haptics.Pulse(0.22f, 0.8f); break;
                case UiHaptic.Light: Haptics.Pulse(0.42f, 0.75f); break;
                case UiHaptic.Success: Haptics.Pulse(0.7f, 0.6f); break;
                case UiHaptic.Warning: Haptics.Pulse(0.6f, 0.25f); break;
            }
        }
    }
}

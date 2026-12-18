using Roomfire.Core;
using UnityEngine;

namespace Roomfire.UI.V2
{
    /// <summary>Where UI sounds go. The synthesised set and RoomAudio.PlayAt come later (spec 8, step 7).</summary>
    public interface IUiSound
    {
        void Play(in UiCue cue);
    }

    /// <summary>Where UI haptics go: Haptics.Ui tiers (iOS UIFeedbackGenerator, Android performHapticFeedback).</summary>
    public interface IUiHaptics
    {
        void Play(UiHaptic haptic);
    }

    /// <summary>
    /// UiFeedback.Play(id) is the only entry point for UI sound and haptics (spec 4). Cues come from
    /// the cue sheet (Roomfire.Core.UiCues); UiCueGate coalesces host events within 600 ms, rate-limits
    /// haptics to one per 50 ms and yields 30 ms to weapon pulses.
    /// </summary>
    public static class UiFeedback
    {
        public static IUiSound Sound { get; set; } = new UiSoundPlaceholder();
        public static IUiHaptics Haptics { get; set; } = new UiHapticsPlaceholder();
        public static UiCueGate Gate { get; } = new UiCueGate();
        public static System.Func<double> ClockMs { get; set; } = () => Time.realtimeSinceStartupAsDouble * 1000.0;

        /// <summary>Plays a cue. False when the id is unknown or the cue is inside its coalesce window.</summary>
        public static bool Play(string id)
        {
            if (!UiCues.TryGet(id, out var cue))
            {
                Debug.LogWarning("UiFeedback: unknown cue " + id);
                return false;
            }
            if (!Gate.Evaluate(cue, ClockMs(), out var haptic)) return false;
            if (cue.HasSound) Sound?.Play(cue);
            if (haptic != UiHaptic.None) Haptics?.Play(haptic);
            return true;
        }

        /// <summary>A weapon haptic fired: UI haptics wait 30 ms behind it.</summary>
        public static void NoteWeaponPulse() => Gate.NoteWeaponPulse(ClockMs());
    }

    /// <summary>Placeholder until the UI sound set exists: counts cues so tests and the gallery can see them.</summary>
    public sealed class UiSoundPlaceholder : IUiSound
    {
        public int Played { get; private set; }
        public string Last { get; private set; }

        public void Play(in UiCue cue)
        {
            Played++;
            Last = cue.Id;
        }
    }

    /// <summary>Placeholder until Haptics.Ui is wired: counts haptics, fires nothing.</summary>
    public sealed class UiHapticsPlaceholder : IUiHaptics
    {
        public int Played { get; private set; }
        public UiHaptic Last { get; private set; }

        public void Play(UiHaptic haptic)
        {
            Played++;
            Last = haptic;
        }
    }
}

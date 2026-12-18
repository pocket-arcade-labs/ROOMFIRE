using Roomfire.Core;
using UnityEngine;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// Where UI sounds go. The synthesised set and RoomAudio.PlayAt come later (spec 8, step 7): a room
    /// cue carries its host start time in the context and is scheduled on the DSP clock
    /// (AudioSource.PlayScheduled), so every phone in the room plays it together.
    /// </summary>
    public interface IUiSound
    {
        void Play(in UiCue cue, in UiCueContext context);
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

        /// <summary>This phone's pitch offset for personal cues (DECISIONS 53, about 0.97 to 1.03).</summary>
        public static float PersonalPitch { get; set; } = 1f;

        /// <summary>Plays a personal or host cue now. False when the id is unknown or inside its coalesce window.</summary>
        public static bool Play(string id) => PlayAt(id, double.NaN);

        /// <summary>
        /// Plays a cue at a host time (Session.Now seconds; NaN for now) with a step for repeating cues
        /// (the countdown's 3-2-1-GO). Room cues should always come with a host time sent at least 250 ms
        /// ahead; personal cues get this phone's pitch, room cues never do.
        /// </summary>
        public static bool PlayAt(string id, double hostTime, int step = 0)
        {
            if (!UiCues.TryGet(id, out var cue))
            {
                Debug.LogWarning("UiFeedback: unknown cue " + id);
                return false;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (cue.Scope == UiCueScope.Room && double.IsNaN(hostTime))
                Debug.LogWarning("UiFeedback: room cue " + id + " without a host time plays out of step with the room.");
#endif
            if (!Gate.Evaluate(cue, ClockMs(), out var haptic)) return false;
            var ctx = new UiCueContext(hostTime, step, cue.Scope == UiCueScope.Personal ? PersonalPitch : 1f);
            if (cue.HasSound) Sound?.Play(cue, ctx);
            if (haptic != UiHaptic.None) Haptics?.Play(haptic);
            return true;
        }

        /// <summary>Sends a deferred moment haptic once the rate limit allows (the shell calls this every frame).</summary>
        public static void Pump()
        {
            if (!Gate.HasDeferred) return;
            var h = Gate.TakeDeferred(ClockMs());
            if (h != UiHaptic.None) Haptics?.Play(h);
        }

        /// <summary>A weapon haptic fired: UI haptics wait 30 ms behind it.</summary>
        public static void NoteWeaponPulse() => Gate.NoteWeaponPulse(ClockMs());
    }

    /// <summary>Placeholder until the UI sound set exists: counts cues so tests and the gallery can see them.</summary>
    public sealed class UiSoundPlaceholder : IUiSound
    {
        public int Played { get; private set; }
        public string Last { get; private set; }

        public double LastHostTime { get; private set; } = double.NaN;

        public void Play(in UiCue cue, in UiCueContext context)
        {
            Played++;
            Last = cue.Id;
            LastHostTime = context.HostTime;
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

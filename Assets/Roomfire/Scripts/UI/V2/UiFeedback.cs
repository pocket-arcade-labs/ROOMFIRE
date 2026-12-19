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

    /// <summary>
    /// Where UI haptics go: Haptics.Ui tiers (iOS UIFeedbackGenerator, Android performHapticFeedback).
    /// The tier says how strong; the cue says which pattern (ui.reject is iOS .error and Android REJECT,
    /// toast.warn is .warning; qr.found is CONFIRM, ui.press.primary VIRTUAL_KEY; tier-C pulse lengths),
    /// as its cue-sheet row gives them. A haptic with a host time reaches here when that time comes.
    /// </summary>
    public interface IUiHaptics
    {
        void Play(UiHaptic haptic, in UiCue cue, in UiCueContext context);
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
        /// <summary>The session clock (Session.Now seconds), NaN without a session: haptics with a host time wait for it.</summary>
        public static System.Func<double> HostNow { get; set; } = () => double.NaN;

        private static readonly UiSelectRun SelectRun = new UiSelectRun();
        private struct Pending { public double HostTime; public UiHaptic Haptic; public UiCue Cue; public UiCueContext Context; }
        private static readonly System.Collections.Generic.List<Pending> Scheduled = new System.Collections.Generic.List<Pending>(4);

        /// <summary>Plays a personal or host cue now. False when the id is unknown or inside its coalesce window.</summary>
        public static bool Play(string id) => PlayAt(id, double.NaN);

        /// <summary>
        /// Plays a cue at a host time (Session.Now seconds; NaN for now) with a step for repeating cues
        /// (the countdown's 3-2-1-GO). Room cues should always come with a host time sent at least 250 ms
        /// ahead; personal cues get this phone's pitch, room cues never do.
        /// </summary>
        public static bool PlayAt(string id, double hostTime, int step = 0) => PlayAt(id, hostTime, step, 1f, null);

        /// <summary>
        /// ui.select with its run pitch (UiSelectRun): <paramref name="direction"/> +1 up the set or plus,
        /// -1 down or minus, 0 for a pick with no order.
        /// </summary>
        public static bool PlaySelect(int direction)
        {
            int step = SelectRun.Next(ClockMs(), direction);
            return PlayAt(UiCues.Select, double.NaN, step, UiSelectRun.PitchOf(step), null);
        }

        /// <summary>
        /// A cue from one control (<paramref name="source"/>): its coalesce window is that control's own, so
        /// a blocked tap on a second control within 1.5 s still answers (ui.reject).
        /// </summary>
        public static bool PlayFrom(string id, object source) =>
            PlayAt(id, double.NaN, 0, 1f, source == null ? null : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(source).ToString());

        private static bool PlayAt(string id, double hostTime, int step, float pitch, string source)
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
            if (!Gate.Evaluate(cue, ClockMs(), source, out var haptic)) return false;
            // The per-phone offset tells phones apart on noise-like cues; tonal cues stay in key.
            var ctx = new UiCueContext(hostTime, step, (cue.Scope == UiCueScope.Personal && !UiCues.IsTonal(id) ? PersonalPitch : 1f) * pitch);
            if (cue.HasSound) Sound?.Play(cue, ctx);
            if (haptic == UiHaptic.None) return true;
            // A haptic that belongs to a room moment lands with its sound: it waits for the host time
            // (the sound is scheduled on the DSP clock by the sound layer).
            double now = HostNow();
            if (ctx.HasHostTime && !double.IsNaN(now) && hostTime - now > 0.004)
                Scheduled.Add(new Pending { HostTime = hostTime, Haptic = haptic, Cue = cue, Context = ctx });
            else Haptics?.Play(haptic, cue, ctx);
            return true;
        }

        /// <summary>
        /// Sends haptics whose host time has come and a deferred moment haptic once the rate limit allows
        /// (the shell calls this every frame).
        /// </summary>
        public static void Pump()
        {
            if (Scheduled.Count > 0)
            {
                double now = HostNow();
                for (int k = Scheduled.Count - 1; k >= 0; k--)
                {
                    var p = Scheduled[k];
                    if (!double.IsNaN(now) && now < p.HostTime) continue;
                    Scheduled.RemoveAt(k);
                    Haptics?.Play(p.Haptic, p.Cue, p.Context);
                }
            }
            if (!Gate.HasDeferred) return;
            var h = Gate.TakeDeferred(ClockMs(), out string id);
            if (h != UiHaptic.None && UiCues.TryGet(id, out var cue)) Haptics?.Play(h, cue, UiCueContext.Now);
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
        public string LastCue { get; private set; }

        public void Play(UiHaptic haptic, in UiCue cue, in UiCueContext context)
        {
            Played++;
            Last = haptic;
            LastCue = cue.Id;
        }
    }
}

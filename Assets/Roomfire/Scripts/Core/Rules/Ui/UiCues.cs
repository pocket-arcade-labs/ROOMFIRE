using System;
using System.Collections.Generic;

namespace Roomfire.Core
{
    /// <summary>The system haptic a UI cue asks for (spec 4). Platforms map these to their own tiers.</summary>
    public enum UiHaptic
    {
        None,
        /// <summary>Tabs, segmented controls, gallery picks, stepper steps, every 4th sync sample.</summary>
        Selection,
        /// <summary>The primary action's press.</summary>
        Light,
        /// <summary>SYNCED, level-up, MVP (for the MVP only).</summary>
        Success,
        /// <summary>Errors and blocked actions, once (never on each retry).</summary>
        Warning,
    }

    /// <summary>Who hears a cue: this phone, only the host (lobby events), or every phone at one host time.</summary>
    public enum UiCueScope
    {
        Personal,
        Host,
        Room,
    }

    /// <summary>The player's VIBRATION setting (Settings > Controls): OFF, UI, or ALL (UI plus shots and hits).</summary>
    public enum UiVibration
    {
        Off,
        Ui,
        All,
    }

    /// <summary>One row of the UI cue sheet: what fires together on the frame of a state change.</summary>
    public readonly struct UiCue
    {
        public readonly string Id;
        public readonly UiHaptic Haptic;
        public readonly UiCueScope Scope;
        /// <summary>Same-id cues within this window play once (host event cues coalesce within 600 ms).</summary>
        public readonly int CoalesceMs;
        /// <summary>Only every n-th repeat plays a haptic (sync samples: every 4th).</summary>
        public readonly int HapticEvery;
        /// <summary>Whether the cue has a sound (the sound set is synthesised in plan step 7).</summary>
        public readonly bool HasSound;

        public UiCue(string id, UiHaptic haptic, UiCueScope scope = UiCueScope.Personal, int coalesceMs = 0, int hapticEvery = 1, bool hasSound = true)
        {
            Id = id;
            Haptic = haptic;
            Scope = scope;
            CoalesceMs = coalesceMs;
            HapticEvery = Math.Max(1, hapticEvery);
            HasSound = hasSound;
        }

        public bool IsValid => Id != null;
    }

    /// <summary>
    /// The front-end rows of the UI cue sheet (spec 4; source sheet in docs/design/ui-cue-sheet.json).
    /// UiFeedback.Play(id) is the only entry point; it looks the id up here. In-match cues (death,
    /// walk-back, respawn) belong to the HUD workflow and are added there.
    /// </summary>
    public static class UiCues
    {
        public const string Press = "ui.press";
        public const string PressPrimary = "ui.press.primary";
        public const string Select = "ui.select";
        public const string Back = "ui.back";
        public const string Sheet = "ui.sheet";
        public const string Reject = "ui.reject";
        public const string Error = "ui.error";
        public const string Confirm = "ui.confirm";
        public const string ToastIn = "toast.in";
        public const string LaunchReveal = "launch.reveal";
        public const string CameraReveal = "camera.reveal";
        public const string QrFound = "qr.found";
        public const string SyncSample = "origin.progress";
        public const string Synced = "origin.locked";
        public const string LobbyJoin = "lobby.join";
        public const string LobbyLeave = "lobby.leave";
        public const string Countdown = "match.countdown";
        public const string ResultBanner = "result.banner";
        public const string ResultBoard = "result.board";
        public const string XpCount = "xp.count";
        public const string LevelUp = "level.up";
        public const string Mvp = "mvp";
        public const string RecStart = "rec.start";
        public const string RecapReady = "recap.ready";
        public const string BracketSnap = "bracket.snap";

        /// <summary>Host event cues (join, leave, synced) coalesce within this window.</summary>
        public const int HostCoalesceMs = 600;

        private static readonly Dictionary<string, UiCue> Table = Build();

        public static IEnumerable<UiCue> All => Table.Values;

        public static bool TryGet(string id, out UiCue cue)
        {
            if (id != null && Table.TryGetValue(id, out cue)) return true;
            cue = default;
            return false;
        }

        private static Dictionary<string, UiCue> Build()
        {
            var rows = new[]
            {
                new UiCue(Press, UiHaptic.None),
                new UiCue(PressPrimary, UiHaptic.Light),
                new UiCue(Select, UiHaptic.Selection),
                new UiCue(Back, UiHaptic.None),
                new UiCue(Sheet, UiHaptic.None),
                new UiCue(Reject, UiHaptic.Warning),
                new UiCue(Error, UiHaptic.Warning),
                new UiCue(Confirm, UiHaptic.None),
                new UiCue(ToastIn, UiHaptic.None),
                new UiCue(LaunchReveal, UiHaptic.None),
                new UiCue(CameraReveal, UiHaptic.None, hasSound: false),
                new UiCue(QrFound, UiHaptic.Selection),
                new UiCue(SyncSample, UiHaptic.Selection, hapticEvery: 4, hasSound: false),
                new UiCue(Synced, UiHaptic.Success, UiCueScope.Personal),
                new UiCue(LobbyJoin, UiHaptic.None, UiCueScope.Host, HostCoalesceMs),
                new UiCue(LobbyLeave, UiHaptic.None, UiCueScope.Host, HostCoalesceMs),
                new UiCue(Countdown, UiHaptic.None, UiCueScope.Room),
                new UiCue(ResultBanner, UiHaptic.None, UiCueScope.Room),
                new UiCue(ResultBoard, UiHaptic.None, hasSound: false),
                new UiCue(XpCount, UiHaptic.None),
                new UiCue(LevelUp, UiHaptic.Success),
                new UiCue(Mvp, UiHaptic.Success, UiCueScope.Room),
                new UiCue(RecStart, UiHaptic.None),
                new UiCue(RecapReady, UiHaptic.None),
                new UiCue(BracketSnap, UiHaptic.None, hasSound: false),
            };
            var d = new Dictionary<string, UiCue>(StringComparer.Ordinal);
            foreach (var r in rows) d.Add(r.Id, r);
            return d;
        }
    }

    /// <summary>
    /// Decides whether a cue's sound and haptic fire now (spec 4): haptics are rate-limited to one per
    /// 50 ms, yield for 30 ms after a weapon pulse, follow VIBRATION (UI haptics need UI or ALL) and
    /// fire every n-th repeat where the cue says so; same-id cues inside their coalesce window are
    /// dropped whole. Times are milliseconds on any monotonic clock.
    /// </summary>
    public sealed class UiCueGate
    {
        public const int HapticMinIntervalMs = 50;
        public const int WeaponYieldMs = 30;

        private readonly Dictionary<string, double> _lastPlayed = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _repeats = new Dictionary<string, int>(StringComparer.Ordinal);
        private double _lastHaptic = double.NegativeInfinity;
        private double _lastWeaponPulse = double.NegativeInfinity;

        public UiVibration Vibration { get; set; } = UiVibration.Ui;

        /// <summary>A weapon haptic just fired; UI haptics wait 30 ms behind it.</summary>
        public void NoteWeaponPulse(double nowMs) => _lastWeaponPulse = nowMs;

        /// <summary>
        /// Whether the cue plays at all (false inside its coalesce window), and if so which haptic fires
        /// with it (None when the gate holds it back).
        /// </summary>
        public bool Evaluate(in UiCue cue, double nowMs, out UiHaptic haptic)
        {
            haptic = UiHaptic.None;
            if (!cue.IsValid) return false;
            if (cue.CoalesceMs > 0 && _lastPlayed.TryGetValue(cue.Id, out double last) && nowMs - last < cue.CoalesceMs)
                return false;
            _lastPlayed[cue.Id] = nowMs;

            if (cue.Haptic == UiHaptic.None || Vibration == UiVibration.Off) return true;
            int n = _repeats.TryGetValue(cue.Id, out int r) ? r + 1 : 1;
            _repeats[cue.Id] = n;
            if ((n - 1) % cue.HapticEvery != 0) return true;
            if (nowMs - _lastHaptic < HapticMinIntervalMs) return true;
            if (nowMs - _lastWeaponPulse < WeaponYieldMs) return true;
            _lastHaptic = nowMs;
            haptic = cue.Haptic;
            return true;
        }

        /// <summary>Starts a repeating cue's count again (a new sync attempt counts samples from one).</summary>
        public void ResetRepeats(string id) => _repeats.Remove(id);
    }
}

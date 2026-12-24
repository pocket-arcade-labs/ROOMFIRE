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
        /// <summary>The primary action's press; the QR lock.</summary>
        Light,
        /// <summary>SYNCED, level-up, MVP (for the MVP only).</summary>
        Success,
        /// <summary>Errors and blocked actions, once (never on each retry).</summary>
        Warning,
        /// <summary>A switch turned on (Android TOGGLE_ON on API 34+; Selection elsewhere).</summary>
        ToggleOn,
        /// <summary>A switch turned off (Android TOGGLE_OFF on API 34+; Selection elsewhere).</summary>
        ToggleOff,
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

    /// <summary>
    /// What a cue call knows beyond its id (spec 4 audio): the host time a room cue must start at
    /// (RoomAudio.PlayAt schedules it on the DSP clock), a step for repeating cues (the countdown's
    /// 3-2-1, the sync sample index) and this phone's pitch offset for personal cues (DECISIONS 53).
    /// </summary>
    public readonly struct UiCueContext
    {
        /// <summary>Session.Now seconds the cue starts at, or NaN for "now" (personal and host cues).</summary>
        public readonly double HostTime;
        public readonly int Step;
        /// <summary>Pitch multiplier for personal cues (about 0.97 to 1.03); 1 for room cues, which sum to one chord.</summary>
        public readonly float Pitch;

        public UiCueContext(double hostTime, int step = 0, float pitch = 1f)
        {
            HostTime = hostTime;
            Step = step;
            Pitch = pitch <= 0f ? 1f : pitch;
        }

        public bool HasHostTime => !double.IsNaN(HostTime);
        public static UiCueContext Now => new UiCueContext(double.NaN);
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
        public const string SheetClose = "ui.sheet.close";
        public const string ToggleOn = "ui.toggle.on";
        public const string ToggleOff = "ui.toggle.off";
        public const string Reject = "ui.reject";
        public const string Error = "ui.error";
        public const string Confirm = "ui.confirm";
        public const string ToastIn = "toast.in";
        public const string ToastWarn = "toast.warn";
        public const string LaunchReveal = "launch.reveal";
        public const string CameraReveal = "camera.reveal";
        public const string QrFound = "qr.found";
        public const string SyncSample = "origin.progress";
        public const string Synced = "origin.locked";
        public const string LobbyJoin = "lobby.join";
        public const string LobbyLeave = "lobby.leave";
        public const string LobbySynced = "lobby.synced";
        public const string Countdown = "match.countdown";
        /// <summary>A flag, a zone, a tag, the charge or a round went this player's way, or the other side's (<see cref="MatchNews"/>).</summary>
        public const string NewsGood = "news.good", NewsBad = "news.bad";
        public const string ResultBanner = "result.banner";
        public const string ResultBoard = "result.board";
        public const string XpCount = "xp.count";
        public const string LevelUp = "level.up";
        public const string Mvp = "mvp";
        public const string MvpSelf = "mvp.self";
        public const string RecStart = "rec.start";
        public const string RecapReady = "recap.ready";
        public const string BracketSnap = "bracket.snap";

        /// <summary>Host event cues (join, leave, synced) coalesce within this window.</summary>
        public const int HostCoalesceMs = 600;
        /// <summary>A blocked action warns once: repeated taps on it inside this window are silent.</summary>
        public const int RejectCoalesceMs = 1500;
        /// <summary>One event reaches a phone in two messages, as a point and as a tag that is gone: one sound.</summary>
        public const int NewsCoalesceMs = 500;

        private static readonly Dictionary<string, UiCue> Table = Build();

        /// <summary>
        /// How long after its motion starts a cue lands (spec 4: sound and haptic on the frame of contact).
        /// A cue tied to a hero move is scheduled from the move's real start (RfMotion's started callback),
        /// plus this offset: the bracket snap's corners first reach rest about 60 ms into their 160 ms
        /// ease-out-back (UiMotionSpec.BracketSnapContact), so the lock-on tick and haptic land there.
        /// Every other cue plays when its motion starts (0).
        /// </summary>
        public static int ContactMs(string id)
        {
            switch (id)
            {
                case BracketSnap:
                case QrFound:
                case Synced:
                case LevelUp:
                    return UiMotionSpec.BracketSnapContact;
                default:
                    return 0;
            }
        }

        public static IEnumerable<UiCue> All => Table.Values;

        /// <summary>
        /// Cues with a pitched sound in the UI key (the select run, confirm, the SYNCED motif, level-up, the news
        /// of a match, of which one room hears both at once).
        /// They never take the per-phone pitch offset (DECISIONS 53): a quarter-tone detune would put one
        /// phone's SYNCED motif out of key with the host's lobby.synced, a second apart.
        /// </summary>
        public static bool IsTonal(string id) => id == Select || id == Confirm || id == Synced || id == LevelUp || id == LobbySynced || id == NewsGood || id == NewsBad;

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
                new UiCue(SheetClose, UiHaptic.None),
                new UiCue(ToggleOn, UiHaptic.ToggleOn),
                new UiCue(ToggleOff, UiHaptic.ToggleOff),
                new UiCue(Reject, UiHaptic.Warning, coalesceMs: RejectCoalesceMs),
                new UiCue(Error, UiHaptic.Warning),
                new UiCue(Confirm, UiHaptic.None),
                // Info toasts are silent (a toast is ambient); warnings sound and buzz once.
                new UiCue(ToastIn, UiHaptic.None, hasSound: false),
                new UiCue(ToastWarn, UiHaptic.Warning),
                new UiCue(LaunchReveal, UiHaptic.None),
                new UiCue(CameraReveal, UiHaptic.None, hasSound: false),
                new UiCue(QrFound, UiHaptic.Light),
                new UiCue(SyncSample, UiHaptic.Selection, hapticEvery: 4, hasSound: false),
                new UiCue(Synced, UiHaptic.Success, UiCueScope.Personal),
                new UiCue(LobbyJoin, UiHaptic.None, UiCueScope.Host, HostCoalesceMs),
                new UiCue(LobbyLeave, UiHaptic.None, UiCueScope.Host, HostCoalesceMs),
                new UiCue(LobbySynced, UiHaptic.None, UiCueScope.Host, HostCoalesceMs),
                new UiCue(Countdown, UiHaptic.None, UiCueScope.Room),
                // No haptic: in a match a buzz is a shot or a hit.
                new UiCue(NewsGood, UiHaptic.None, coalesceMs: NewsCoalesceMs),
                new UiCue(NewsBad, UiHaptic.None, coalesceMs: NewsCoalesceMs),
                new UiCue(ResultBanner, UiHaptic.None, UiCueScope.Room),
                new UiCue(ResultBoard, UiHaptic.None, hasSound: false),
                new UiCue(XpCount, UiHaptic.None),
                new UiCue(LevelUp, UiHaptic.Success),
                // The MVP sting plays in the room on every phone; only the MVP's own phone buzzes (mvp.self).
                new UiCue(Mvp, UiHaptic.None, UiCueScope.Room),
                new UiCue(MvpSelf, UiHaptic.Success, hasSound: false),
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
    /// dropped whole. A Success or Warning haptic held back by the rate limit or the weapon yield is
    /// deferred, not lost: <see cref="TakeDeferred"/> hands it out once the window has passed (at most
    /// <see cref="DeferMaxMs"/> late; a Selection tick that late is just dropped). Times are
    /// milliseconds on any monotonic clock.
    /// </summary>
    public sealed class UiCueGate
    {
        public const int HapticMinIntervalMs = 50;
        public const int WeaponYieldMs = 30;
        /// <summary>A deferred haptic older than this is dropped: late feedback reads as a fault.</summary>
        public const int DeferMaxMs = 120;

        private readonly Dictionary<string, double> _lastPlayed = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _repeats = new Dictionary<string, int>(StringComparer.Ordinal);
        private double _lastHaptic = double.NegativeInfinity;
        private double _lastWeaponPulse = double.NegativeInfinity;
        private UiHaptic _deferred = UiHaptic.None;
        private string _deferredCue;
        private double _deferredAt;

        public UiVibration Vibration { get; set; } = UiVibration.Ui;

        /// <summary>A weapon haptic just fired; UI haptics wait 30 ms behind it.</summary>
        public void NoteWeaponPulse(double nowMs) => _lastWeaponPulse = nowMs;

        /// <summary>
        /// Whether the cue plays at all (false inside its coalesce window), and if so which haptic fires
        /// with it (None when the gate holds it back).
        /// </summary>
        public bool Evaluate(in UiCue cue, double nowMs, out UiHaptic haptic) => Evaluate(cue, nowMs, null, out haptic);

        /// <summary>
        /// As <see cref="Evaluate(in UiCue, double, out UiHaptic)"/>, with the coalesce window kept per
        /// <paramref name="source"/> (a control): ui.reject stays quiet for repeats on one control but still
        /// answers a blocked tap on a different control within its 1.5 s.
        /// </summary>
        public bool Evaluate(in UiCue cue, double nowMs, string source, out UiHaptic haptic)
        {
            haptic = UiHaptic.None;
            if (!cue.IsValid) return false;
            string key = source == null ? cue.Id : cue.Id + "#" + source;
            if (cue.CoalesceMs > 0 && _lastPlayed.TryGetValue(key, out double last) && nowMs - last < cue.CoalesceMs)
                return false;
            _lastPlayed[key] = nowMs;

            if (cue.Haptic == UiHaptic.None || Vibration == UiVibration.Off) return true;
            int n = _repeats.TryGetValue(cue.Id, out int r) ? r + 1 : 1;
            _repeats[cue.Id] = n;
            if ((n - 1) % cue.HapticEvery != 0) return true;
            if (nowMs - _lastHaptic < HapticMinIntervalMs || nowMs - _lastWeaponPulse < WeaponYieldMs)
            {
                if (IsMoment(cue.Haptic) && Rank(cue.Haptic) >= Rank(_deferred))
                {
                    _deferred = cue.Haptic;
                    _deferredCue = cue.Id;
                    _deferredAt = nowMs;
                }
                return true;
            }
            _lastHaptic = nowMs;
            haptic = cue.Haptic;
            return true;
        }

        /// <summary>True while a deferred haptic waits (the caller polls <see cref="TakeDeferred"/> each frame).</summary>
        public bool HasDeferred => _deferred != UiHaptic.None;

        /// <summary>The deferred haptic once the rate limit and weapon yield allow it, else None.</summary>
        public UiHaptic TakeDeferred(double nowMs) => TakeDeferred(nowMs, out _);

        /// <summary>As <see cref="TakeDeferred(double)"/>, with the id of the cue it belongs to (the haptics layer maps cue to pattern).</summary>
        public UiHaptic TakeDeferred(double nowMs, out string cueId)
        {
            cueId = _deferredCue;
            if (_deferred == UiHaptic.None) return UiHaptic.None;
            if (nowMs - _deferredAt > DeferMaxMs || Vibration == UiVibration.Off)
            {
                _deferred = UiHaptic.None;
                return UiHaptic.None;
            }
            if (nowMs - _lastHaptic < HapticMinIntervalMs || nowMs - _lastWeaponPulse < WeaponYieldMs) return UiHaptic.None;
            var h = _deferred;
            _deferred = UiHaptic.None;
            _lastHaptic = nowMs;
            return h;
        }

        // Success and Warning carry meaning (SYNCED, a blocked action); ticks and presses do not.
        private static bool IsMoment(UiHaptic h) => h == UiHaptic.Success || h == UiHaptic.Warning;
        private static int Rank(UiHaptic h) => h == UiHaptic.Success ? 2 : h == UiHaptic.Warning ? 1 : 0;

        /// <summary>Starts a repeating cue's count again (a new sync attempt counts samples from one).</summary>
        public void ResetRepeats(string id) => _repeats.Remove(id);
    }

    /// <summary>
    /// ui.select's pitch (cue sheet): a run of selects climbs or falls one degree of the major pentatonic
    /// per step in the direction of the change (+1 up a set or on a stepper's plus, -1 down or minus), at
    /// most five steps either way, which is the octave; 600 ms without a select starts a new run at the
    /// root. In the key of every other tonal cue (spec 4: "all tonal cues in one key"), bounded, so a held
    /// stepper never climbs out of the octave, and directional, so minus never sounds like plus.
    /// </summary>
    public sealed class UiSelectRun
    {
        /// <summary>Semitones from the root for steps 0 to 5 up (major pentatonic, to the octave); down mirrors it.</summary>
        public static readonly int[] Up = { 0, 2, 4, 7, 9, 12 };
        public static readonly int[] Down = { 0, -3, -5, -8, -10, -12 };
        public const int MaxSteps = 5;
        public const double ResetMs = 600;
        private int _step;
        private double _last = double.NegativeInfinity;

        /// <summary>The step of this select in its run (-5 to 5).</summary>
        public int Next(double nowMs, int direction)
        {
            if (nowMs - _last > ResetMs) _step = 0;
            else _step = Math.Max(-MaxSteps, Math.Min(MaxSteps, _step + Math.Sign(direction)));
            _last = nowMs;
            return _step;
        }

        /// <summary>The semitones of a step: a scale degree, never between them.</summary>
        public static int SemitonesOf(int step)
        {
            int k = Math.Min(MaxSteps, Math.Abs(step));
            return step >= 0 ? Up[k] : Down[k];
        }

        public static float PitchOf(int step) => (float)Math.Pow(2.0, SemitonesOf(step) / 12.0);
    }
}

using System.Text;

namespace Roomfire.Core
{
    /// <summary>AR session state as AR Foundation reports it (same names and order as ARSessionState).</summary>
    public enum ArStatus : byte
    {
        None = 0,
        Unsupported = 1,
        CheckingAvailability = 2,
        NeedsInstall = 3,
        Installing = 4,
        Ready = 5,
        SessionInitializing = 6,
        SessionTracking = 7,
    }

    /// <summary>Camera permission as far as the app knows it.</summary>
    public enum CameraAccess : byte
    {
        /// <summary>Not asked yet, or still waiting for the player's answer.</summary>
        Unknown = 0,
        Granted = 1,
        Denied = 2,
    }

    /// <summary>
    /// What the boot overlay knows and says (DECISIONS 80, 81): the boot stage reached, which stages
    /// failed, the first error, the AR session state, camera permission and camera frames, and a
    /// plain message when AR cannot show the room. Engine-free so it is unit tested; BootDiagnostics
    /// feeds it from the engine and draws <see cref="Text"/>, <see cref="Banner"/> and
    /// <see cref="Notice"/>, each rebuilt only when what it shows changed, never per frame.
    ///
    /// "The UI is up" means laid out and then <see cref="UiReadyFrames"/> frames rendered: layout
    /// happens before the cameras draw, so a render failure (which in URP also blanks the UI) is
    /// still caught as a boot error. Exceptions in the first <see cref="SettleFrames"/> frames
    /// after layout count as boot errors too. A verbose report (development builds, playtest builds
    /// with ROOMFIRE_BOOT_DIAGNOSTICS) shows the full panel for any boot error; a release report
    /// counts only exceptions and failed stages and shows a one-line banner once the UI is up.
    /// </summary>
    public sealed class BootReport
    {
        /// <summary>Seconds a started AR session may go without a camera frame before the overlay says so.</summary>
        public const float ArStartTimeout = 8f;
        /// <summary>Longest stored error message; stack traces are cut to keep the overlay readable.</summary>
        public const int MaxErrorLength = 600;
        /// <summary>Frames rendered after layout before the UI counts as on screen.</summary>
        public const int UiReadyFrames = 10;
        /// <summary>Frames rendered after layout during which any exception is a boot error (about 3 s at 60 fps).</summary>
        public const int SettleFrames = 180;
        private const int MaxStages = 32;

        private readonly string[] _stages = new string[MaxStages];
        private readonly bool[] _failed = new bool[MaxStages];
        private int _stageCount;
        private readonly StringBuilder _sb = new StringBuilder(1024);
        private string _text = "";
        private int _textVersion = -1;
        private string _banner;
        private int _bannerVersion = -1;
        private string _dismissedNotice;
        private bool _dismissed;
        private string _notice;
        private int _arVersion;
        private int _noticeVersion = -1;
        private bool _laidOut;
        private int _framesSinceLayout;

        /// <summary>Bumped by every change; the panel text is rebuilt only when it moved.</summary>
        public int Version { get; private set; }
        /// <summary>The stage running now, or the last one that started.</summary>
        public string Stage { get; private set; } = "starting";
        /// <summary>Stages that threw; the boot went on without them.</summary>
        public int FailedStages { get; private set; }
        /// <summary>First error or exception logged, with the first lines of its stack trace.</summary>
        public string FirstError { get; private set; }
        /// <summary>Errors and exceptions logged so far (including the first).</summary>
        public int ErrorCount { get; private set; }
        /// <summary>An error that counts against the boot arrived (see the class remarks for which).</summary>
        public bool BootError { get; private set; }
        /// <summary>Development or playtest build: every error before the UI is up counts, and the full panel shows.</summary>
        public bool Verbose { get; private set; }
        /// <summary>The game's UI has a laid-out size (it may not have been drawn yet).</summary>
        public bool UiLaidOut => _laidOut;
        /// <summary>The game's UI was laid out and then drawn for <see cref="UiReadyFrames"/> frames.</summary>
        public bool UiReady => _laidOut && _framesSinceLayout >= UiReadyFrames;
        /// <summary>The settle window after layout is over; the host stops counting frames.</summary>
        public bool Settled => _laidOut && _framesSinceLayout >= SettleFrames;
        /// <summary>Kept on screen by the player (long press) or a development flag.</summary>
        public bool Pinned { get; private set; }
        public ArStatus Ar { get; private set; }
        public CameraAccess Camera { get; private set; }
        /// <summary>The AR session was asked to start (camera mode entered).</summary>
        public bool SessionRequested { get; private set; }
        /// <summary>The AR camera delivered at least one frame since the session started.</summary>
        public bool FramesArrived { get; private set; }
        /// <summary>Seconds since the AR session was asked to start without a camera frame (host-fed).</summary>
        public float SecondsWithoutFrames { get; private set; }
        /// <summary>Free text the host adds (build and device), shown in the header.</summary>
        public string Header { get; private set; } = "";

        private bool Broken => BootError || FailedStages > 0;

        /// <summary>Whether the full diagnostics panel is on screen.</summary>
        public bool PanelVisible => Pinned || (!_dismissed && (!UiReady || (Verbose && Broken)));

        /// <summary>Release builds: a one-line banner over the running game instead of the full panel.</summary>
        public bool BannerVisible => !Pinned && !_dismissed && !Verbose && UiReady && Broken;

        /// <summary>
        /// A message for the player when AR cannot show the room, or null. Shown as a card over the
        /// game even after boot, until tapped away (it returns if the message changes). Recomputed
        /// only when the AR side changed, not when an error is logged.
        /// </summary>
        public string Notice
        {
            get
            {
                if (_noticeVersion != _arVersion)
                {
                    _noticeVersion = _arVersion;
                    string n = ArNotice(Ar, Camera, SessionRequested, FramesArrived ? 0f : SecondsWithoutFrames);
                    _notice = n == _dismissedNotice ? null : n;
                }
                return _notice;
            }
        }

        public void SetHeader(string header) { if (header != Header) { Header = header ?? ""; Version++; } }

        public void SetVerbose(bool verbose) { if (verbose != Verbose) { Verbose = verbose; Version++; } }

        public void BeginStage(string name)
        {
            Stage = name;
            if (_stageCount < MaxStages)
            {
                _stages[_stageCount] = name;
                _failed[_stageCount] = false;
                _stageCount++;
            }
            Version++;
        }

        /// <summary>
        /// The stage threw. Counted as a failed stage, not as a logged error: the host also logs the
        /// exception, and that log line arrives through <see cref="RecordError"/>.
        /// </summary>
        public void FailStage(string name, string message, string stackTrace = null)
        {
            for (int i = _stageCount - 1; i >= 0; i--)
                if (_stages[i] == name && !_failed[i]) { _failed[i] = true; break; }
            FailedStages++;
            BootError = true;
            if (FirstError == null) FirstError = Trim(name + ": " + message, stackTrace);
            Version++;
        }

        /// <summary>
        /// An error or exception from the log. Exceptions count against the boot until the settle
        /// window after layout is over; other errors only in a verbose report, until the UI is up.
        /// </summary>
        public void RecordError(string message, string stackTrace, bool exception = false)
        {
            ErrorCount++;
            if (exception ? !Settled : Verbose && !UiReady) BootError = true;
            if (FirstError == null) FirstError = Trim(message, stackTrace);
            Version++;
        }

        /// <summary>The game's UI got a real size (layout runs before the cameras draw).</summary>
        public void SetUiLaidOut()
        {
            if (_laidOut) return;
            _laidOut = true;
            Version++;
        }

        /// <summary>A frame was rendered. Counts only after layout and until the settle window is over.</summary>
        public void FrameRendered()
        {
            if (!_laidOut || _framesSinceLayout >= SettleFrames) return;
            _framesSinceLayout++;
            if (_framesSinceLayout == UiReadyFrames)
            {
                Stage = "ready";
                Version++;
            }
        }

        public void SetAr(ArStatus status) { if (status != Ar) { Ar = status; ArChanged(); } }

        public void SetCamera(CameraAccess access) { if (access != Camera) { Camera = access; ArChanged(); } }

        public void RequestSession() { if (!SessionRequested) { SessionRequested = true; ArChanged(); } }

        /// <summary>The AR camera delivered a frame (the host reports only the first).</summary>
        public void SetFrameArrived() { if (!FramesArrived) { FramesArrived = true; ArChanged(); } }

        /// <summary>Host clock: seconds the started session has gone without a camera frame. Only crossing the timeout counts as a change.</summary>
        public void SetSecondsWithoutFrames(float seconds)
        {
            bool was = SecondsWithoutFrames >= ArStartTimeout;
            SecondsWithoutFrames = seconds;
            if (was != (seconds >= ArStartTimeout)) ArChanged();
        }

        private void ArChanged()
        {
            _arVersion++;
            Version++;
        }

        /// <summary>Long press: hides a visible panel or banner, or brings the panel back (and keeps it) when hidden.</summary>
        public void TogglePinned()
        {
            if (PanelVisible || BannerVisible) { Pinned = false; _dismissed = true; }
            else { Pinned = true; _dismissed = false; }
            Version++;
        }

        /// <summary>Keeps the panel on from the start (scripting define ROOMFIRE_BOOT_OVERLAY).</summary>
        public void Pin() { if (!Pinned) { Pinned = true; _dismissed = false; Version++; } }

        /// <summary>The player tapped the AR notice away; a different notice shows again.</summary>
        public void DismissNotice()
        {
            string n = Notice;
            if (n == null) return;
            _dismissedNotice = n;
            ArChanged();
        }

        /// <summary>The message for the player when AR cannot show the room, or null when nothing is wrong.</summary>
        /// <param name="secondsWithoutFrames">Seconds since the session started with no camera frame yet (0 once one arrived).</param>
        public static string ArNotice(ArStatus ar, CameraAccess camera, bool sessionRequested, float secondsWithoutFrames)
        {
            if (ar == ArStatus.Unsupported)
                return "This phone cannot run AR (ARKit or ARCore is not supported), so ROOMFIRE cannot show your room.";
            if (ar == ArStatus.NeedsInstall)
                return "ROOMFIRE needs Google Play Services for AR. Install or update it from the Play Store, then open ROOMFIRE again.";
            if (ar == ArStatus.Installing)
                return "Installing Google Play Services for AR...";
            if (!sessionRequested) return null;
            if (camera == CameraAccess.Denied)
                return "Camera access is off, so the room cannot be shown. Turn on Camera for ROOMFIRE in the phone's Settings.";
            if (secondsWithoutFrames >= ArStartTimeout)
                return "The AR camera has sent no image yet (state: " + Name(ar) + "). Close ROOMFIRE and open it again; if it stays black, see docs/playtest/device-logs.md.";
            return null;
        }

        /// <summary>The release-build banner text, or null when there is nothing to say; rebuilt only on change.</summary>
        public string Banner
        {
            get
            {
                if (!Broken) return null;
                if (_bannerVersion == Version) return _banner;
                _bannerVersion = Version;
                string what = FirstError ?? "a start-up step failed";
                int nl = what.IndexOf('\n');
                if (nl >= 0) what = what.Substring(0, nl);
                if (what.Length > 120) what = what.Substring(0, 120) + "...";
                _banner = "ROOMFIRE hit a problem while starting: " + what + ". Hold three fingers for two seconds for details.";
                return _banner;
            }
        }

        /// <summary>The diagnostics panel text; rebuilt only when <see cref="Version"/> changed.</summary>
        public string Text
        {
            get
            {
                if (_textVersion == Version) return _text;
                _textVersion = Version;
                _sb.Length = 0;
                _sb.Append("ROOMFIRE boot");
                if (Header.Length > 0) _sb.Append("  ").Append(Header);
                _sb.Append('\n');
                _sb.Append("Stage: ").Append(Stage).Append('\n');
                _sb.Append("AR: ").Append(Name(Ar)).Append(!SessionRequested ? " (session not started)" : FramesArrived ? " (session started, camera frames arriving)" : " (session started, no camera frame yet)").Append('\n');
                _sb.Append("Camera permission: ").Append(Camera == CameraAccess.Granted ? "granted" : Camera == CameraAccess.Denied ? "denied" : "not asked yet").Append('\n');
                _sb.Append("UI: ").Append(UiReady ? "up" : _laidOut ? "laid out, not drawn yet" : "not up yet").Append('\n');
                if (Verbose) _sb.Append("Build: development or playtest (all errors shown)\n");
                if (FailedStages > 0)
                {
                    _sb.Append("Failed stages:");
                    for (int i = 0; i < _stageCount; i++) if (_failed[i]) _sb.Append(' ').Append(_stages[i]);
                    _sb.Append('\n');
                }
                if (FirstError != null)
                {
                    _sb.Append("Errors logged: ").Append(ErrorCount).Append(". First:\n").Append(FirstError).Append('\n');
                }
                _sb.Append("Hold three fingers for two seconds to hide or show this.");
                _text = _sb.ToString();
                return _text;
            }
        }

        public static string Name(ArStatus s)
        {
            switch (s)
            {
                case ArStatus.Unsupported: return "unsupported";
                case ArStatus.CheckingAvailability: return "checking availability";
                case ArStatus.NeedsInstall: return "needs install";
                case ArStatus.Installing: return "installing";
                case ArStatus.Ready: return "ready";
                case ArStatus.SessionInitializing: return "initializing";
                case ArStatus.SessionTracking: return "tracking";
                default: return "none";
            }
        }

        private static string Trim(string message, string stackTrace)
        {
            string s = message ?? "";
            if (!string.IsNullOrEmpty(stackTrace))
            {
                // The first three frames say where it happened; the rest is engine plumbing.
                int end = -1;
                for (int line = 0; line < 3; line++)
                {
                    int next = stackTrace.IndexOf('\n', end + 1);
                    if (next < 0) { end = stackTrace.Length; break; }
                    end = next;
                }
                s += "\n" + stackTrace.Substring(0, end).TrimEnd();
            }
            return s.Length > MaxErrorLength ? s.Substring(0, MaxErrorLength) + "..." : s;
        }
    }
}

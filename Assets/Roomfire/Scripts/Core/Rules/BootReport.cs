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
    /// What the boot overlay knows and says (DECISIONS 80): the boot stage reached, which stages
    /// failed, the first error, the AR session state and camera permission, and a plain message
    /// when AR cannot show the room. Engine-free so it is unit tested; BootDiagnostics feeds it from
    /// the engine and draws <see cref="Text"/> and <see cref="Notice"/>. Every change bumps
    /// <see cref="Version"/>, so the text is rebuilt only when something changed, never per frame.
    /// </summary>
    public sealed class BootReport
    {
        /// <summary>Seconds a requested AR session may go without camera frames before the overlay says so.</summary>
        public const float ArStartTimeout = 8f;
        /// <summary>Longest stored error message; stack traces are cut to keep the overlay readable.</summary>
        public const int MaxErrorLength = 600;
        private const int MaxStages = 32;

        private readonly string[] _stages = new string[MaxStages];
        private readonly bool[] _failed = new bool[MaxStages];
        private int _stageCount;
        private readonly StringBuilder _sb = new StringBuilder(1024);
        private string _text = "";
        private int _textVersion = -1;
        private string _dismissedNotice;
        private bool _dismissed;
        private string _notice;
        private int _noticeVersion = -1;

        public int Version { get; private set; }
        /// <summary>The stage running now, or the last one that started.</summary>
        public string Stage { get; private set; } = "starting";
        /// <summary>Stages that threw; the boot went on without them.</summary>
        public int FailedStages { get; private set; }
        /// <summary>First error or exception logged, with the first lines of its stack trace.</summary>
        public string FirstError { get; private set; }
        /// <summary>Errors and exceptions logged so far (including the first).</summary>
        public int ErrorCount { get; private set; }
        /// <summary>An error arrived before the UI was up: the boot is broken even if the UI shows.</summary>
        public bool BootError { get; private set; }
        /// <summary>The game's own UI has been laid out on screen.</summary>
        public bool UiReady { get; private set; }
        /// <summary>Kept on screen by the player (long press) or a development flag.</summary>
        public bool Pinned { get; private set; }
        public ArStatus Ar { get; private set; }
        public CameraAccess Camera { get; private set; }
        /// <summary>The AR session was asked to start (camera mode entered).</summary>
        public bool SessionRequested { get; private set; }
        /// <summary>Seconds since the AR session was asked to start without it tracking (host-fed).</summary>
        public float SecondsWithoutFrames { get; private set; }
        /// <summary>Free text the host adds (build and device), shown in the header.</summary>
        public string Header { get; private set; } = "";

        /// <summary>Whether the full diagnostics panel is on screen.</summary>
        public bool PanelVisible => Pinned || (!_dismissed && (!UiReady || BootError || FailedStages > 0));

        /// <summary>
        /// A message for the player when AR cannot show the room, or null. Shown as a card over the
        /// game even after boot, until tapped away (it returns if the message changes).
        /// </summary>
        public string Notice
        {
            get
            {
                if (_noticeVersion != Version)
                {
                    _noticeVersion = Version;
                    string n = ArNotice(Ar, Camera, SessionRequested, SecondsWithoutFrames);
                    _notice = n == _dismissedNotice ? null : n;
                }
                return _notice;
            }
        }

        public void SetHeader(string header) { if (header != Header) { Header = header ?? ""; Version++; } }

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
            if (!UiReady) BootError = true;
            if (FirstError == null) FirstError = Trim(name + ": " + message, stackTrace);
            Version++;
        }

        /// <summary>An error or exception from the log.</summary>
        public void RecordError(string message, string stackTrace)
        {
            ErrorCount++;
            if (!UiReady) BootError = true;
            if (FirstError == null) FirstError = Trim(message, stackTrace);
            Version++;
        }

        public void SetUiReady()
        {
            if (UiReady) return;
            UiReady = true;
            Stage = "ready";
            Version++;
        }

        public void SetAr(ArStatus status) { if (status != Ar) { Ar = status; Version++; } }

        public void SetCamera(CameraAccess access) { if (access != Camera) { Camera = access; Version++; } }

        public void RequestSession() { if (!SessionRequested) { SessionRequested = true; Version++; } }

        /// <summary>Host clock: seconds the requested session has gone without tracking. Only crossing the timeout counts as a change.</summary>
        public void SetSecondsWithoutFrames(float seconds)
        {
            bool was = SecondsWithoutFrames >= ArStartTimeout;
            SecondsWithoutFrames = seconds;
            if (was != (seconds >= ArStartTimeout)) Version++;
        }

        /// <summary>Long press: hides a visible panel, or brings it back (and keeps it) when hidden.</summary>
        public void TogglePinned()
        {
            if (PanelVisible) { Pinned = false; _dismissed = true; }
            else { Pinned = true; _dismissed = false; }
            Version++;
        }

        /// <summary>Development builds can keep the panel on from the start.</summary>
        public void Pin() { if (!Pinned) { Pinned = true; _dismissed = false; Version++; } }

        /// <summary>The player tapped the AR notice away; a different notice shows again.</summary>
        public void DismissNotice()
        {
            string n = Notice;
            if (n == null) return;
            _dismissedNotice = n;
            Version++;
        }

        /// <summary>The message for the player when AR cannot show the room, or null when nothing is wrong.</summary>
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
            if (ar != ArStatus.SessionTracking && ar != ArStatus.SessionInitializing && secondsWithoutFrames >= ArStartTimeout)
                return "The AR camera has not started (state: " + Name(ar) + "). Close ROOMFIRE and open it again; if it stays black, see docs/playtest/device-logs.md.";
            return null;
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
                _sb.Append("AR: ").Append(Name(Ar)).Append(SessionRequested ? " (session started)" : " (session not started)").Append('\n');
                _sb.Append("Camera permission: ").Append(Camera == CameraAccess.Granted ? "granted" : Camera == CameraAccess.Denied ? "denied" : "not asked yet").Append('\n');
                _sb.Append("UI: ").Append(UiReady ? "up" : "not up yet").Append('\n');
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

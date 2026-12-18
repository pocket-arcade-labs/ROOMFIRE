using System;
using Roomfire.CameraRig;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.XR.ARFoundation;

namespace Roomfire
{
    /// <summary>
    /// Makes a failed start visible on the phone instead of a silent black screen. Installed before
    /// the first scene loads, it records the boot stage GameRoot reached, stages that threw, the
    /// first error or exception in the log, the AR session state and camera permission, and draws
    /// them with IMGUI (built-in font, no UI Toolkit, PanelSettings, Resources or AR involved) until
    /// the game's own UI has been laid out. It hides itself once the boot is clean; a boot error
    /// keeps it up. Three fingers held for two seconds hide or bring it back; the scripting define
    /// ROOMFIRE_BOOT_OVERLAY keeps it on from the start. When AR cannot show the room (unsupported,
    /// needs install, camera denied, no frames after starting) a message card says so over the game
    /// until tapped away. Once booted nothing here allocates per frame; the text is rebuilt only
    /// when something changes.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public sealed class BootDiagnostics : MonoBehaviour
    {
        private const float LongPressSeconds = 2f;
        private const int LongPressFingers = 3;
        /// <summary>A normal boot lays the UI out within a frame or two; from the first frame the panel waits this long before showing "not up yet".</summary>
        private const float GraceSeconds = 1.5f;
        private const float PermissionPollSeconds = 1f;

        private static BootDiagnostics _instance;
        private static readonly BootReport Pending = new BootReport();

        private BootOverlay _overlay;
        private float _pressHeld;
        private bool _pressLatched;
        private float _nextPermissionPoll;
        private float _sessionRequestedAt = -1f;
        private float _firstFrameAt = -1f;

        /// <summary>The report the overlay draws (also usable before the component exists).</summary>
        public static BootReport Report => Pending;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void HookLog()
        {
            // As early as possible, so exceptions thrown before the first scene are caught too.
            Application.logMessageReceived -= OnLog;
            Application.logMessageReceived += OnLog;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            if (_instance != null) return;
            var go = new GameObject("BootDiagnostics");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<BootDiagnostics>();
        }

        private void Awake()
        {
            _overlay = gameObject.AddComponent<BootOverlay>();
            _overlay.Init(Pending);
            _overlay.enabled = false;
            Pending.SetHeader(Application.version + "  " + Application.platform + "  " + SystemInfo.deviceModel + "  " + SystemInfo.operatingSystem);
            Pending.BeginStage("loading the Boot scene");
#if ROOMFIRE_BOOT_OVERLAY
            Pending.Pin();
#endif
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (_instance == this) _instance = null;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (GameRoot.Instance == null && scene.name != GameRoot.BootSceneName)
                Pending.RecordError("Scene '" + scene.name + "' loaded, but the game only starts from a scene named '" +
                                    GameRoot.BootSceneName + "'. Check the scene list of the build.", null);
        }

        private static void OnLog(string message, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                Pending.RecordError(message, stackTrace);
        }

        // ------------------------------------------------------------------ API for GameRoot / ArRig

        /// <summary>Marks the start of a boot stage.</summary>
        public static void Stage(string name) => Pending.BeginStage(name);

        /// <summary>A stage threw: records it and logs the exception (the boot carries on without it).</summary>
        public static void Fail(string stage, Exception e)
        {
            Pending.FailStage(stage, e.GetType().Name + ": " + e.Message, e.StackTrace);
            Debug.LogError("[ROOMFIRE] Boot stage '" + stage + "' failed; the game starts without it. " + e);
        }

        /// <summary>The game's own UI is laid out on screen.</summary>
        public static void UiReady() => Pending.SetUiReady();

        /// <summary>The AR session was started (camera mode entered with camera access).</summary>
        public static void SessionRequested()
        {
            Pending.RequestSession();
            if (_instance != null) _instance._sessionRequestedAt = Time.realtimeSinceStartup;
        }

        /// <summary>The player answered the camera prompt.</summary>
        public static void CameraAnswered(bool granted) => Pending.SetCamera(granted ? CameraAccess.Granted : CameraAccess.Denied);

        // ------------------------------------------------------------------ per frame

        private void Update()
        {
            Pending.SetAr((ArStatus)(int)ARSession.state);
            float now = Time.realtimeSinceStartup;
            if (_firstFrameAt < 0f) _firstFrameAt = now;

            if (Pending.SessionRequested && _sessionRequestedAt >= 0f)
            {
                bool frames = ARSession.state == ARSessionState.SessionTracking || ARSession.state == ARSessionState.SessionInitializing;
                if (frames) _sessionRequestedAt = now; // the clock restarts whenever frames arrive
                Pending.SetSecondsWithoutFrames(now - _sessionRequestedAt);
            }

            // Permission can change behind the app's back (Settings); poll it only while it matters.
            if (now >= _nextPermissionPoll && Pending.Camera != CameraAccess.Granted && (Pending.SessionRequested || !Pending.UiReady))
            {
                _nextPermissionPoll = now + PermissionPollSeconds;
                if (CameraPermission.Granted) Pending.SetCamera(CameraAccess.Granted);
            }

            PollTouches();

            bool panel = Pending.PanelVisible &&
                         (Pending.UiReady || Pending.BootError || Pending.Pinned || now - _firstFrameAt > GraceSeconds);
            bool show = panel || Pending.Notice != null;
            _overlay.ShowPanel = panel;
            if (_overlay.enabled != show) _overlay.enabled = show;
        }

        private void PollTouches()
        {
            var ts = Touchscreen.current;
            if (ts == null)
            {
                // Desktop and editor: F9 toggles the panel, a click dismisses the notice.
                var kb = Keyboard.current;
                if (kb != null && kb.f9Key.wasPressedThisFrame) Pending.TogglePinned();
                var mouse = Mouse.current;
                if (mouse != null && mouse.leftButton.wasPressedThisFrame && Pending.Notice != null) Pending.DismissNotice();
                return;
            }

            var touches = ts.touches;
            int down = 0;
            for (int i = 0; i < touches.Count; i++)
                if (touches[i].press.isPressed) down++;

            if (down >= LongPressFingers)
            {
                _pressHeld += Time.unscaledDeltaTime;
                if (!_pressLatched && _pressHeld >= LongPressSeconds)
                {
                    _pressLatched = true;
                    Pending.TogglePinned();
                }
            }
            else
            {
                if (down == 0) _pressLatched = false;
                _pressHeld = 0f;
            }

            if (down == 1 && !_pressLatched && ts.primaryTouch.press.wasPressedThisFrame && Pending.Notice != null)
                Pending.DismissNotice();
        }
    }

    /// <summary>Draws the boot report with IMGUI; enabled only while something is on screen.</summary>
    public sealed class BootOverlay : MonoBehaviour
    {
        private BootReport _report;
        private GUIStyle _text, _notice;
        private Texture2D _shade;
        private readonly GUIContent _content = new GUIContent();
        private int _fontFor = -1;

        public bool ShowPanel { get; set; }

        public void Init(BootReport report) => _report = report;

        private void OnDestroy()
        {
            if (_shade != null) Destroy(_shade);
        }

        private void EnsureStyles()
        {
            int size = Mathf.Max(14, Mathf.RoundToInt(Mathf.Min(Screen.width, Screen.height) / 34f));
            if (_text != null && _fontFor == size) return;
            _fontFor = size;
            if (_shade == null)
            {
                _shade = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _shade.SetPixel(0, 0, new Color(0.03f, 0.03f, 0.035f, 0.92f));
                _shade.Apply(false, true);
            }
            _text = new GUIStyle(GUI.skin.label)
            {
                fontSize = size,
                wordWrap = true,
                alignment = TextAnchor.UpperLeft,
                richText = false,
            };
            _text.normal.textColor = new Color(0.95f, 0.95f, 0.92f, 1f);
            _notice = new GUIStyle(_text) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(size * 1.15f) };
            _notice.padding = new RectOffset(size, size, size, size);
        }

        private void OnGUI()
        {
            if (_report == null) return;
            EnsureStyles();
            GUI.depth = -1000;

            // Screen.safeArea is bottom-left based; IMGUI is top-left based.
            var safe = Screen.safeArea;
            var area = new Rect(safe.x, Screen.height - safe.yMax, safe.width, safe.height);
            float pad = _fontFor;

            if (ShowPanel)
            {
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), _shade);
                GUI.Label(new Rect(area.x + pad, area.y + pad, area.width - 2 * pad, area.height - 2 * pad), _report.Text, _text);
            }

            string notice = _report.Notice;
            if (notice != null)
            {
                float w = area.width - 2 * pad;
                _content.text = notice;
                float h = _notice.CalcHeight(_content, w);
                var r = new Rect(area.x + pad, area.y + (area.height - h) * 0.5f, w, h);
                GUI.DrawTexture(r, _shade);
                GUI.Label(r, _content, _notice);
            }
        }
    }
}

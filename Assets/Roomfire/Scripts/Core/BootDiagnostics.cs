using System;
using System.Collections.Generic;
using Roomfire.CameraRig;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Management;

namespace Roomfire
{
    /// <summary>
    /// Makes a failed start visible on the phone instead of a silent black screen (DECISIONS 80, 81).
    /// Installed before the first scene loads, it records the boot stage GameRoot reached, stages
    /// that threw, the first error or exception in the log, the AR session state, camera permission
    /// and camera frames, and draws them with IMGUI (built-in font, no UI Toolkit, PanelSettings,
    /// Resources or AR involved) until the game's own UI has been laid out and then rendered for a
    /// few frames (layout alone runs before the cameras draw, so it would hide a render failure).
    /// Development builds and playtest builds (scripting define ROOMFIRE_BOOT_DIAGNOSTICS, set by
    /// CiBuild for non-release runs) show the full panel for any boot error; release builds show a
    /// one-line banner, and only for exceptions or failed stages. Three fingers held for two seconds
    /// hide or bring the panel back (not while the in-game HUD shows, where three fingers are play);
    /// ROOMFIRE_BOOT_OVERLAY keeps it on from the start. When a running AR session cannot show the room
    /// (camera denied, no camera frame in 8 s) a message card says so over the game until tapped away; a
    /// session that does not start is told on the home screen (GameRoot.NoRoom). Once booted nothing here
    /// allocates per frame.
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
        private float _withoutFrames;
        private float _firstFrameAt = -1f;
        private static bool _gameHudShowing;
        private static bool _countingFrames;
        private static int _lastCountedFrame = -1;
        private static ARCameraManager _cameraManager;
        // Cached once so subscribing and unsubscribing never allocates a delegate.
        private static readonly Action<ScriptableRenderContext, List<Camera>> OnRenderedHandler = OnRendered;
        private static readonly Action<ARCameraFrameEventArgs> OnCameraFrameHandler = OnCameraFrame;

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
            bool verbose = Debug.isDebugBuild;
#if ROOMFIRE_BOOT_DIAGNOSTICS || ROOMFIRE_BOOT_OVERLAY
            verbose = true;
#endif
            Pending.SetVerbose(verbose);
#if ROOMFIRE_BOOT_OVERLAY
            Pending.Pin();
#endif
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            StopCountingFrames();
            if (_cameraManager != null) _cameraManager.frameReceived -= OnCameraFrameHandler;
            _cameraManager = null;
            if (_instance == this) _instance = null;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ReportXr();
            if (GameRoot.Instance == null && scene.name != GameRoot.BootSceneName)
                Pending.RecordError("Scene '" + scene.name + "' loaded, but the game only starts from a scene named '" +
                                    GameRoot.BootSceneName + "'. Check the scene list of the build.", null);
        }

        private static void OnLog(string message, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                Pending.RecordError(message, stackTrace, type == LogType.Exception);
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

        /// <summary>
        /// A per-frame update threw: it is switched off (so it cannot log the same exception every
        /// frame, DECISIONS 83), the exception is logged once with where it came from, and the
        /// overlay lists it. <paramref name="where"/> is a literal such as "PveHud.Update".
        /// </summary>
        public static void FrameFault(Behaviour owner, string where, Exception e)
        {
            if (owner != null) owner.enabled = false;
            Pending.RecordFrameFault(where);
            Debug.LogError("[ROOMFIRE] " + where + " threw and was switched off so it does not repeat every frame. " + e);
        }

        /// <summary>
        /// The XR loader as XR Management left it: which loader is active and whether the session
        /// and camera subsystems exist (the AR camera image needs both). Read at scene load and
        /// when the AR session starts, not per frame.
        /// </summary>
        public static void ReportXr()
        {
            string xr;
            try
            {
                xr = XrSummary();
            }
            catch (Exception e)
            {
                xr = "could not be read (" + e.GetType().Name + ")";
            }
            Pending.SetXr(xr);
        }

        private static string XrSummary()
        {
            var settings = XRGeneralSettings.Instance;
            if (settings == null) return "no XR settings in this build (no loader can start)";
            var manager = settings.Manager;
            if (manager == null) return "XR settings without a loader manager";
            var loader = manager.activeLoader;
            if (loader == null)
                return "no active loader (" + manager.activeLoaders.Count + " assigned, init " +
                       (settings.InitManagerOnStart ? "on start" : "manual") +
                       (manager.isInitializationComplete ? ", initialisation complete" : ", not initialised") + ")";
            return loader.name +
                   ", session subsystem " + (loader.GetLoadedSubsystem<XRSessionSubsystem>() != null ? "yes" : "NO") +
                   ", camera subsystem " + (loader.GetLoadedSubsystem<XRCameraSubsystem>() != null ? "yes" : "NO");
        }

        /// <summary>
        /// The game's own UI got a laid-out size. It counts as on screen only after a few frames
        /// have rendered on top of that (counted at the end of each URP render).
        /// </summary>
        public static void UiLaidOut()
        {
            if (Pending.UiLaidOut) return;
            Pending.SetUiLaidOut();
            if (!_countingFrames)
            {
                _countingFrames = true;
                RenderPipelineManager.endContextRendering += OnRenderedHandler;
            }
        }

        private static void OnRendered(ScriptableRenderContext context, List<Camera> cameras)
        {
            // Several renders can run in one frame (render textures); count frames, not renders.
            int frame = Time.frameCount;
            if (frame == _lastCountedFrame) return;
            _lastCountedFrame = frame;
            if (Pending.Graphics == null)
            {
                Pending.SetGraphics(EdgeSmoothing.Summary());
                AudioSettings.GetDSPBufferSize(out int length, out int blocks);
                Pending.SetSound(AudioSettings.outputSampleRate, blocks, length);
            }
            Pending.FrameRendered();
            if (Pending.Settled)
            {
                StopCountingFrames();
                Pending.SetStorage(Recording.PhoneStorage.Free);
                // Once, at the end of the settle window: the whole report in the device log (Xcode
                // console, adb logcat) for anyone reading logs instead of the screen.
                Debug.Log("[ROOMFIRE] Boot report after start-up:\n" + Pending.Text);
            }
        }

        private static void StopCountingFrames()
        {
            if (!_countingFrames) return;
            _countingFrames = false;
            RenderPipelineManager.endContextRendering -= OnRenderedHandler;
        }

        /// <summary>The in-game HUD shows (or not): three fingers are then play, not the panel gesture.</summary>
        public static void GameHudShowing(bool showing) => _gameHudShowing = showing;

        /// <summary>The in-game HUD shows: multi-finger dev gestures are play there.</summary>
        public static bool GameHudIsShowing => _gameHudShowing;

        /// <summary>
        /// The AR session was started (camera mode entered with camera access). The first camera
        /// frame ends the "no camera image" clock; frames, not session state, since a session can
        /// track while the background stays black.
        /// </summary>
        public static void SessionRequested(ARCameraManager cameraManager)
        {
            Pending.RequestSession();
            ReportXr();
            if (_instance != null) _instance._withoutFrames = 0f;
            if (cameraManager != null && _cameraManager == null && !Pending.FramesArrived)
            {
                _cameraManager = cameraManager;
                _cameraManager.frameReceived += OnCameraFrameHandler;
            }
        }

        /// <summary>The session did not start and is off again.</summary>
        public static void SessionDropped() => Pending.DropSession();

        private static void OnCameraFrame(ARCameraFrameEventArgs args)
        {
            Pending.SetFrameArrived();
            // One frame is all the overlay needs: stop listening so nothing runs per frame after.
            if (_cameraManager != null) _cameraManager.frameReceived -= OnCameraFrameHandler;
            _cameraManager = null;
        }

        /// <summary>The player answered the camera prompt.</summary>
        public static void CameraAnswered(bool granted) => Pending.SetCamera(granted ? CameraAccess.Granted : CameraAccess.Denied);

        // ------------------------------------------------------------------ per frame

        private void Update()
        {
            Pending.SetAr((ArStatus)(int)ARSession.state);
            float now = Time.realtimeSinceStartup;
            if (_firstFrameAt < 0f) _firstFrameAt = now;

            // Only what the game itself has waited: Google's window and the Play Store may lie over it for minutes.
            if (Pending.SessionRequested && !Pending.FramesArrived)
            {
                _withoutFrames += Mathf.Min(Time.unscaledDeltaTime, 0.5f);
                Pending.SetSecondsWithoutFrames(_withoutFrames);
            }

            // Without a render pipeline nothing reports rendered frames; count Update frames instead.
            if (Pending.UiLaidOut && !Pending.Settled && GraphicsSettings.currentRenderPipeline == null)
                OnRendered(default, null);

            // Permission can change behind the app's back (Settings); poll it only while it matters.
            if (now >= _nextPermissionPoll && Pending.Camera != CameraAccess.Granted && (Pending.SessionRequested || !Pending.UiReady))
            {
                _nextPermissionPoll = now + PermissionPollSeconds;
                if (CameraPermission.Granted) Pending.SetCamera(CameraAccess.Granted);
            }

            PollTouches();

            // A normal boot draws its UI well inside the grace time; only a verbose boot error shows at once.
            bool panel = Pending.PanelVisible &&
                         (Pending.UiReady || Pending.Pinned || (Pending.Verbose && Pending.BootError) || now - _firstFrameAt > GraceSeconds);
            bool banner = !panel && Pending.BannerVisible;
            bool show = panel || banner || Pending.Notice != null;
            _overlay.ShowPanel = panel;
            _overlay.ShowBanner = banner;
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

            // In the game HUD three fingers are fire, aim and a move: the gesture only works
            // there while the panel or banner is up (and covers the game anyway).
            bool gestureAllowed = !_gameHudShowing || _overlay.ShowPanel || _overlay.ShowBanner;
            // Exactly three: four fingers held are the telemetry overlay's gesture (ArTelemetry).
            if (down == LongPressFingers && gestureAllowed)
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
        private string _bannerMeasured;
        private float _bannerWidth, _bannerHeight;
        private int _fontFor = -1;
        private string _panelText = "";
        private float _nextTextAt;
        /// <summary>The panel text is refreshed at most this often, so an error flood cannot rebuild it every frame.</summary>
        private const float TextRefreshSeconds = 0.25f;

        public bool ShowPanel { get; set; }
        public bool ShowBanner { get; set; }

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
                // OnGUI runs several times a frame; the text is fetched at most four times a second.
                float now = Time.realtimeSinceStartup;
                if (Event.current.type == EventType.Repaint && now >= _nextTextAt)
                {
                    _nextTextAt = now + TextRefreshSeconds;
                    _panelText = _report.Text;
                }
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), _shade);
                GUI.Label(new Rect(area.x + pad, area.y + pad, area.width - 2 * pad, area.height - 2 * pad), _panelText, _text);
            }
            else
            {
                _nextTextAt = 0f; // fresh text the moment the panel comes back
            }

            if (ShowBanner)
            {
                string banner = _report.Banner;
                if (banner != null)
                {
                    float w = area.width - 2 * pad;
                    _content.text = banner;
                    // The banner string changes only with a new failure: lay it out once per string and width.
                    if (!ReferenceEquals(banner, _bannerMeasured) || w != _bannerWidth)
                    {
                        _bannerMeasured = banner;
                        _bannerWidth = w;
                        _bannerHeight = _text.CalcHeight(_content, w - pad);
                    }
                    float h = _bannerHeight;
                    var r = new Rect(area.x + pad, area.y + pad * 0.5f, w, h + pad * 0.5f);
                    GUI.DrawTexture(r, _shade);
                    GUI.Label(new Rect(r.x + pad * 0.5f, r.y + pad * 0.25f, w - pad, h), _content, _text);
                }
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

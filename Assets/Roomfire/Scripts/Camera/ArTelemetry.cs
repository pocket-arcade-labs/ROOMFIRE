using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.ARFoundation;

namespace Roomfire.CameraRig
{
    /// <summary>
    /// The device telemetry log and its overlay (DECISIONS 99). Every frame it adds the frame time and
    /// FrameTimingManager's CPU and GPU times to a one-second accumulator; once a second it takes a
    /// sample (the light estimate as reported and as applied, the camera and target frame rates) into a
    /// ring of the last 15 minutes. Each second also has the camera frames the session actually
    /// delivered, the frames over 1.5 target frame times (hitches), the display's refresh rate, the
    /// battery and the thermal status (DECISIONS 105). Four fingers held for 1.5 s (F10 on a desktop)
    /// show the overlay, in every build, except that the gesture does not open it while the game HUD
    /// shows (four fingers there are play): the latest second, and EXPORT, which writes the log as JSON
    /// to the app's data folder and opens the share sheet, so the estimate on an iPhone can be read
    /// without a Mac; FLASH switches reduce flashing for the device check. While the overlay shows, each
    /// second is also logged as one line. Recording allocates nothing per frame; the overlay builds its
    /// text once a second while it shows, and the export allocates once.
    /// </summary>
    [DefaultExecutionOrder(-150)]
    public sealed class ArTelemetry : MonoBehaviour
    {
        public const int Seconds = 900;
        private const float HoldSeconds = 1.5f;
        private const int HoldFingers = 4;

        private readonly PerfTelemetry _log = new PerfTelemetry(Seconds);
        private readonly FrameTiming[] _timings = new FrameTiming[1];
        private FrameAccumulator _frames;
        private float _startedAt = -1f, _nextSampleAt;
        private ArLightEstimator _estimator;
        private ArFrameRate _frameRate;
        private ARCameraManager _camera;
        private float _held;
        private bool _latched;
        private bool _visible;
        private string _status = "";
        private float _statusUntil;
        private int _cameraFrames;
        private long _lastCameraStamp = long.MinValue;
        private float _lastSampleAt;
        private bool _skipFrame;
        private Action<ARCameraFrameEventArgs> _onCameraFrame;

        private TelemetryOverlay _overlay;
        private readonly StringBuilder _text = new StringBuilder(1024);

        /// <summary>The overlay shows.</summary>
        public bool Visible => _visible;

        /// <summary>The kept samples, oldest first.</summary>
        public PerfTelemetry Log => _log;
        /// <summary>Another second is over; what was measured in it.</summary>
        public event Action<TelemetrySample> SecondPassed;

        public void Init(ArLightEstimator estimator, ArFrameRate frameRate, ARCameraManager cameraManager)
        {
            _estimator = estimator;
            _frameRate = frameRate;
            if (_camera != null && _onCameraFrame != null) _camera.frameReceived -= _onCameraFrame;
            _camera = cameraManager;
            _onCameraFrame = OnCameraFrame;
            if (_camera != null && isActiveAndEnabled) _camera.frameReceived += _onCameraFrame;
        }

        private void OnEnable()
        {
            if (_camera != null && _onCameraFrame != null) _camera.frameReceived += _onCameraFrame;
        }

        private void OnDisable()
        {
            if (_camera != null && _onCameraFrame != null) _camera.frameReceived -= _onCameraFrame;
        }

        /// <summary>
        /// Counts a camera frame only when its timestamp moves: ARCameraManager raises frameReceived in
        /// every Update in which the session reports a latest frame, which can be the same camera image
        /// again when the game runs faster than the camera, so a 30 Hz camera at 60 fps could read as
        /// 60. Without a timestamp every event counts.
        /// </summary>
        private void OnCameraFrame(ARCameraFrameEventArgs args)
        {
            if (args.timestampNs.HasValue)
            {
                long stamp = args.timestampNs.Value;
                if (stamp == _lastCameraStamp) return;
                _lastCameraStamp = stamp;
            }
            _cameraFrames++;
        }

        /// <summary>
        /// The first frame after a resume spans the whole pause: it is not a frame time. The camera count
        /// and its second start again at the resume, so the first sample is not frames-before-the-pause
        /// over a span that includes it.
        /// </summary>
        private void OnApplicationPause(bool paused)
        {
            if (paused) return;
            _skipFrame = true;
            _cameraFrames = 0;
            _lastSampleAt = Time.realtimeSinceStartup;
        }

        private void Awake()
        {
            _overlay = gameObject.AddComponent<TelemetryOverlay>();
            _overlay.Init(this);
            _overlay.enabled = false;
        }

        private void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (_startedAt < 0f)
            {
                _startedAt = now;
                _nextSampleAt = now + 1f;
                _lastSampleAt = now;
            }

            FrameTimingManager.CaptureFrameTimings();
            double cpu = 0, cpuMain = 0, cpuRender = 0, gpu = 0;
            if (FrameTimingManager.GetLatestTimings(1, _timings) > 0)
            {
                cpu = _timings[0].cpuFrameTime;
                cpuMain = _timings[0].cpuMainThreadFrameTime;
                cpuRender = _timings[0].cpuRenderThreadFrameTime;
                gpu = _timings[0].gpuFrameTime;
            }
            if (_skipFrame) _skipFrame = false;
            else _frames.AddFrame(Time.unscaledDeltaTime, cpu, cpuMain, cpuRender, gpu, Application.targetFrameRate);

            if (now >= _nextSampleAt)
            {
                _nextSampleAt += 1f;
                if (_nextSampleAt < now) _nextSampleAt = now + 1f; // after a pause, no burst of samples
                TakeSample(now);
            }

            PollInput();
            if (_overlay.enabled != _visible) _overlay.enabled = _visible;
        }

        private void TakeSample(float now)
        {
            var s = TelemetrySample.Empty;
            s.Time = now - _startedAt;
            _frames.Flush(ref s);
            if (_estimator != null) _estimator.FillSample(ref s);
            s.CameraFps = _frameRate != null && _frameRate.CameraFps > 0 ? _frameRate.CameraFps : float.NaN;
            float span = now - _lastSampleAt;
            s.CameraFpsMeasured = _camera != null && _camera.enabled && span > 0.25f ? _cameraFrames / span : float.NaN;
            _cameraFrames = 0;
            _lastSampleAt = now;
            s.TargetFps = Application.targetFrameRate;
            s.RefreshHz = (float)Screen.currentResolution.refreshRateRatio.value;
            s.Battery = SystemInfo.batteryLevel >= 0f ? SystemInfo.batteryLevel : float.NaN;
            s.Thermal = DeviceThermal.Status();
            _log.Add(s);
            SecondPassed?.Invoke(s);

            if (_visible)
            {
                _text.Length = 0;
                PerfTelemetry.AppendLine(_text, s);
                Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", _text.ToString());
                _overlay.SetText(OverlayText(s));
            }
        }

        // ------------------------------------------------------------------ input

        private void PollInput()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f10Key.wasPressedThisFrame) Toggle();

            var ts = Touchscreen.current;
            if (ts != null)
            {
                var touches = ts.touches;
                int down = 0;
                for (int i = 0; i < touches.Count; i++)
                    if (touches[i].press.isPressed) down++;
                // In the game HUD four fingers can be play: there the gesture only closes the overlay.
                if (down == HoldFingers && (_visible || !BootDiagnostics.GameHudIsShowing))
                {
                    _held += Time.unscaledDeltaTime;
                    if (!_latched && _held >= HoldSeconds)
                    {
                        _latched = true;
                        Toggle();
                    }
                }
                else
                {
                    if (down == 0) _latched = false;
                    _held = 0f;
                }

                if (_visible && !_latched && down == 1 && ts.primaryTouch.press.wasPressedThisFrame)
                    Tap(ts.primaryTouch.position.ReadValue());
            }

            var mouse = Mouse.current;
            if (_visible && mouse != null && mouse.leftButton.wasPressedThisFrame)
                Tap(mouse.position.ReadValue());
        }

        /// <summary>A tap at <paramref name="screen"/> (Input System: pixels from the bottom left) on one of the overlay's buttons.</summary>
        private void Tap(Vector2 screen)
        {
            var p = new Vector2(screen.x, Screen.height - screen.y);
            switch (_overlay.ButtonAt(p))
            {
                case 0: Export(); break;
                case 1: _log.Clear(); SetStatus("Cleared"); break;
                case 2: Toggle(); break;
                case 3:
                    AccessibilitySettings.ReduceFlashing = !AccessibilitySettings.ReduceFlashing;
                    _overlay.SetFlashLabel(AccessibilitySettings.ReduceFlashing);
                    SetStatus("Reduce flashing " + (AccessibilitySettings.ReduceFlashing ? "on: a steady flash, no light or glow" : "off"));
                    break;
            }
        }

        private void Toggle()
        {
            _visible = !_visible;
            if (_visible)
            {
                _overlay.SetFlashLabel(AccessibilitySettings.ReduceFlashing);
                _overlay.SetText(OverlayText(_log.Latest));
            }
            Debug.Log("[ROOMFIRE] Telemetry overlay " + (_visible ? "on" : "off"));
        }

        private void SetStatus(string status)
        {
            _status = status;
            _statusUntil = Time.realtimeSinceStartup + 6f;
            _overlay.SetText(OverlayText(_log.Latest));
        }

        // ------------------------------------------------------------------ export

        /// <summary>Writes the log as JSON and opens the share sheet. Returns the path, or null when writing failed.</summary>
        public string Export()
        {
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string path = Path.Combine(Application.persistentDataPath, "roomfire-telemetry-" + stamp + ".json");
            try
            {
                var sb = new StringBuilder(64 * 1024 + _log.Count * 220);
                _log.WriteJson(sb, Header(stamp));
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ROOMFIRE] Telemetry export failed: " + e.Message);
                SetStatus("Export failed: " + e.Message);
                return null;
            }
            Debug.Log("[ROOMFIRE] Telemetry exported: " + path + " (" + _log.Count + " s)");
            SetStatus("Exported " + _log.Count + " s");
            Roomfire.Recording.ShareService.ShareDocument(path, "application/json");
            return path;
        }

        private List<KeyValuePair<string, string>> Header(string stamp)
        {
            var h = new List<KeyValuePair<string, string>>();
            void Add(string k, string v) => h.Add(new KeyValuePair<string, string>(k, v ?? ""));
            Add("exportedUtc", stamp);
            Add("app", Application.version);
            Add("unity", Application.unityVersion);
            Add("platform", Application.platform.ToString());
            Add("device", SystemInfo.deviceModel);
            Add("os", SystemInfo.operatingSystem);
            Add("gpu", SystemInfo.graphicsDeviceName);
            Add("graphicsApi", SystemInfo.graphicsDeviceType.ToString());
            Add("memoryMb", SystemInfo.systemMemorySize.ToString(CultureInfo.InvariantCulture));
            Add("screen", Screen.width + "x" + Screen.height + " @" + Screen.dpi.ToString("0", CultureInfo.InvariantCulture) + " dpi");
            var display = Display.main;
            Add("display", display != null ? display.systemWidth + "x" + display.systemHeight : "none");
            Add("panelDpi", ScreenDensity.Dpi.ToString("0.#", CultureInfo.InvariantCulture) + " (" + ScreenDensity.Source + ")");
            // The muzzle flash's size cap on this screen (MuzzleFlash.PhysicalScale; 0.6 when the dpi is unknown).
            Add("flashCap", Roomfire.Weapons.WeaponEffects.ScreenScale().ToString("0.###", CultureInfo.InvariantCulture) +
                            " (short side " + Roomfire.Weapons.WeaponEffects.ScreenShortSidePx().ToString("0", CultureInfo.InvariantCulture) + " px)");
            Add("shadingTier", RuntimeMaterials.RequestedTier + " -> " + (RuntimeMaterials.HighTier ? "High" : "Low") +
                               " (Auto by " + RuntimeMaterials.HighTierBasis + ")");
            Add("customWeaponShader", RuntimeMaterials.CustomWeaponShader ? "on" : "off");
            // Weapon view-model art loaded now (DECISIONS 119: the default, the equipped weapon and one
            // preload) and the memory of every texture loaded, the figure the load-on-equip change moves.
            Add("viewArt", Roomfire.Weapons.ViewModelArt.ResidentIds() + " (all textures " +
                           (Texture.currentTextureMemory / 1048576.0).ToString("0", CultureInfo.InvariantCulture) + " MiB)");
            Add("frameTimingStats", FrameTimingManager.IsFeatureEnabled() ? "on" : "off");
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                Add("renderScale", urp.renderScale.ToString("0.00", CultureInfo.InvariantCulture));
                Add("renderScaleChanges", PictureLoad.Changes);
                Add("rehearsal", Roomfire.Effects.Rehearsal.Report);
                Add("msaa", urp.msaaSampleCount.ToString(CultureInfo.InvariantCulture));
            }
            Add("refreshHz", Screen.currentResolution.refreshRateRatio.value.ToString("0.##", CultureInfo.InvariantCulture));
            Add("displayModes", DisplayRefresh.Modes);
            Add("displayModeRequest", DisplayRefresh.Requested);
            Add("hitchMs", (1000f * FrameAccumulator.HitchFactor / (Application.targetFrameRate > 0 ? Application.targetFrameRate : 60))
                .ToString("0.0", CultureInfo.InvariantCulture));
            Add("lateMs", (1000f * FrameAccumulator.LateFactor / (Application.targetFrameRate > 0 ? Application.targetFrameRate : 60))
                .ToString("0.0", CultureInfo.InvariantCulture));
            Add("thermalScale", DeviceThermal.Scale);
            Add("hitsConfirmed", Roomfire.Multiplayer.NetMatch.Waits.ToString());
            Add("reduceFlashing", AccessibilitySettings.ReduceFlashing ? "on" : "off");
            if (_frameRate != null)
            {
                Add("cameraConfig", _frameRate.Configuration);
                Add("cameraConfigBefore", _frameRate.ConfigurationBefore);
                Add("matchFrameRate", _frameRate.Matching ? "on" : "off");
            }
            if (_camera != null && _camera.descriptor != null)
            {
                var d = _camera.descriptor;
                Add("reportsLumens", d.supportsAverageIntensityInLumens ? "yes" : "no");
                Add("reportsBrightness", d.supportsAverageBrightness ? "yes" : "no");
                Add("reportsHdr", d.supportsWorldTrackingHDRLightEstimation ? "yes" : "no");
                Add("lightEstimation", _camera.currentLightEstimation.ToString());
            }
            Add("arState", ARSession.state.ToString());
            Add("units", "ms for times; lumens, brightness 0-1, cct in K as reported; source 0 none 1 lumens 2 brightness 3 main-light; kind 0 none 1 level 2 full; " +
                         "cameraFps the configuration's rate, cameraFpsMeasured the new camera images delivered; hitches frames over hitchMs; lateFrames frames over lateMs; " +
                         "frameMsSd the frame times' standard deviation; battery 0-1; thermal as thermalScale");
            return h;
        }

        // ------------------------------------------------------------------ overlay text

        private string OverlayText(in TelemetrySample s)
        {
            var t = _text;
            t.Length = 0;
            t.Append("TELEMETRY  ").Append(_log.Count).Append(" s kept   four fingers 1.5 s to hide\n");
            t.Append("fps ").Append(PerfTelemetry.F(s.Fps, "0.0")).Append("   hitches ").Append(PerfTelemetry.F(s.Hitches, "0"))
             .Append("   late ").Append(PerfTelemetry.F(s.LateFrames, "0")).Append("   sd ").Append(PerfTelemetry.F(s.FrameMsSd, "0.0"))
             .Append("   worst ").Append(PerfTelemetry.F(s.FrameMsMax, "0.0"))
             .Append(" ms   cpu ").Append(PerfTelemetry.F(s.CpuMs, "0.0")).Append(" (main ").Append(PerfTelemetry.F(s.CpuMainMs, "0.0"))
             .Append(", render ").Append(PerfTelemetry.F(s.CpuRenderMs, "0.0")).Append(")   gpu ").Append(PerfTelemetry.F(s.GpuMs, "0.0")).Append(" ms\n");
            if (Roomfire.Multiplayer.NetMatch.Waits.Count > 0) t.Append("hits confirmed ").Append(Roomfire.Multiplayer.NetMatch.Waits.ToString()).Append('\n');
            t.Append("camera ").Append(_frameRate != null ? _frameRate.Configuration : "-").Append("  ").Append(PerfTelemetry.F(s.CameraFps, "0"))
             .Append(" fps, delivering ").Append(PerfTelemetry.F(s.CameraFpsMeasured, "0")).Append("   target ").Append(PerfTelemetry.F(s.TargetFps, "0"))
             .Append("   match ").Append(_frameRate != null && _frameRate.Matching ? "on" : "off").Append("   display ")
             .Append(PerfTelemetry.F(s.RefreshHz, "0")).Append(" Hz\n");
            t.Append("battery ").Append(PerfTelemetry.F(s.Battery * 100f, "0")).Append(" %   thermal ").Append(PerfTelemetry.F(s.Thermal, "0"))
             .Append(" (").Append(DeviceThermal.Scale).Append(")   reduce flashing ").Append(AccessibilitySettings.ReduceFlashing ? "on" : "off").Append('\n');
            t.Append("tier ").Append(RuntimeMaterials.HighTier ? "High" : "Low").Append(" (").Append(RuntimeMaterials.HighTierBasis)
             .Append(")   ").Append(SystemInfo.graphicsDeviceName).Append('\n');
            t.Append("level ").Append(PerfTelemetry.SourceName(s.Source)).Append("  raw ").Append(PerfTelemetry.F(s.LevelRaw, "0.00"))
             .Append("  target ").Append(PerfTelemetry.F(s.LevelTarget, "0.00")).Append("  now ").Append(PerfTelemetry.F(s.Level, "0.00"))
             .Append("   light ").Append(PerfTelemetry.F(s.LightIntensity, "0.00")).Append("   dark ").Append(PerfTelemetry.F(s.Darkness, "0.00"))
             .Append("   refl ").Append(PerfTelemetry.F(s.Reflection, "0.00")).Append("   probes ").Append(PerfTelemetry.F(s.ProbeShare, "0.00")).Append('\n');
            t.Append("lumens ").Append(PerfTelemetry.F(s.Lumens, "0")).Append("   bright ").Append(PerfTelemetry.F(s.Brightness, "0.000"))
             .Append("   main ").Append(PerfTelemetry.F(s.MainLightBrightness, "0.000")).Append(" / ").Append(PerfTelemetry.F(s.MainLightLumens, "0"))
             .Append(" lm   cct ").Append(PerfTelemetry.F(s.ColorTemperature, "0")).Append(" K\n");
            t.Append("corr ").Append(PerfTelemetry.F(s.CorrectionR, "0.00")).Append(' ').Append(PerfTelemetry.F(s.CorrectionG, "0.00")).Append(' ')
             .Append(PerfTelemetry.F(s.CorrectionB, "0.00")).Append("   main colour ").Append(PerfTelemetry.F(s.MainColorR, "0.00")).Append(' ')
             .Append(PerfTelemetry.F(s.MainColorG, "0.00")).Append(' ').Append(PerfTelemetry.F(s.MainColorB, "0.00")).Append('\n');
            t.Append("dir ").Append(PerfTelemetry.F(s.DirectionX, "0.00")).Append(' ').Append(PerfTelemetry.F(s.DirectionY, "0.00")).Append(' ')
             .Append(PerfTelemetry.F(s.DirectionZ, "0.00")).Append("   sh0 ").Append(PerfTelemetry.F(s.ShR, "0.000")).Append(' ')
             .Append(PerfTelemetry.F(s.ShG, "0.000")).Append(' ').Append(PerfTelemetry.F(s.ShB, "0.000")).Append('\n');
            t.Append("noise ").Append(PerfTelemetry.F(s.Noise, "0.00")).Append("   exposure ").Append(PerfTelemetry.F(s.ExposureMs, "0.0"))
             .Append(" ms / ").Append(PerfTelemetry.F(s.ExposureOffset, "0.00"));
            if (_status.Length > 0 && Time.realtimeSinceStartup < _statusUntil) t.Append("\n").Append(_status);
            return t.ToString();
        }
    }

    /// <summary>Draws the telemetry overlay with IMGUI (built-in font) in the left half of the safe area; enabled only while it shows.</summary>
    public sealed class TelemetryOverlay : MonoBehaviour
    {
        private readonly string[] _buttons = { "EXPORT", "CLEAR", "CLOSE", "FLASH FULL" };

        private ArTelemetry _owner;
        private readonly GUIContent _content = new GUIContent("");
        private float _measuredWidth = -1f, _textHeight;
        private GUIStyle _style, _button;
        private Texture2D _shade, _buttonShade;
        private int _fontFor = -1;
        private readonly Rect[] _buttonRects = new Rect[4];

        public void Init(ArTelemetry owner) => _owner = owner;

        /// <summary>The fourth button shows the reduce-flashing state it switches.</summary>
        public void SetFlashLabel(bool reduced) => _buttons[3] = reduced ? "FLASH REDUCED" : "FLASH FULL";

        public void SetText(string text)
        {
            _content.text = text ?? "";
            _measuredWidth = -1f; // measure again on the next repaint
        }

        private void OnDestroy()
        {
            if (_shade != null) Destroy(_shade);
            if (_buttonShade != null) Destroy(_buttonShade);
        }

        private static Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, c);
            t.Apply(false, true);
            return t;
        }

        private void EnsureStyles()
        {
            int size = Mathf.Max(12, Mathf.RoundToInt(Mathf.Min(Screen.width, Screen.height) / 48f));
            if (_style != null && _fontFor == size) return;
            _fontFor = size;
            _measuredWidth = -1f;
            if (_shade == null) _shade = Solid(new Color(0.03f, 0.03f, 0.035f, 0.78f));
            if (_buttonShade == null) _buttonShade = Solid(new Color(0.95f, 0.95f, 0.92f, 0.16f));
            _style = new GUIStyle(GUI.skin.label) { fontSize = size, wordWrap = true, alignment = TextAnchor.UpperLeft, richText = false };
            _style.normal.textColor = new Color(0.95f, 0.95f, 0.92f, 1f);
            _button = new GUIStyle(_style) { alignment = TextAnchor.MiddleCenter, wordWrap = false, fontStyle = FontStyle.Bold };
        }

        /// <summary>The panel, in IMGUI coordinates (top left), inside the safe area's left 55 %.</summary>
        private Rect Panel()
        {
            var safe = Screen.safeArea;
            float pad = _fontFor > 0 ? _fontFor : 16;
            return new Rect(safe.x + pad, Screen.height - safe.yMax + pad, safe.width * 0.55f, safe.height - 2 * pad);
        }

        /// <summary>Index of the button at <paramref name="p"/> (IMGUI coordinates), or -1.</summary>
        public int ButtonAt(Vector2 p)
        {
            for (int i = 0; i < _buttonRects.Length; i++)
                if (_buttonRects[i].width > 0 && _buttonRects[i].Contains(p)) return i;
            return -1;
        }

        private void OnGUI()
        {
            if (_owner == null) return;
            EnsureStyles();
            GUI.depth = -900;
            var panel = Panel();
            float pad = _fontFor * 0.75f;
            float buttonH = Mathf.Max(_fontFor * 2.6f, Screen.dpi > 0 ? Screen.dpi * 0.3f : 0f);
            float textW = panel.width - 2 * pad;
            if (textW != _measuredWidth)
            {
                _measuredWidth = textW;
                _textHeight = _style.CalcHeight(_content, textW);
            }
            float h = Mathf.Min(panel.height, _textHeight + buttonH + 3 * pad);
            var box = new Rect(panel.x, panel.y, panel.width, h);
            GUI.DrawTexture(box, _shade);
            GUI.Label(new Rect(box.x + pad, box.y + pad, textW, _textHeight), _content, _style);

            float bw = (box.width - pad * (_buttons.Length + 1)) / _buttons.Length;
            float by = box.yMax - pad - buttonH;
            for (int i = 0; i < _buttons.Length; i++)
            {
                var r = new Rect(box.x + pad + i * (bw + pad), by, bw, buttonH);
                _buttonRects[i] = r;
                GUI.DrawTexture(r, _buttonShade);
                GUI.Label(r, _buttons[i], _button);
            }
        }

        private void OnDisable()
        {
            for (int i = 0; i < _buttonRects.Length; i++) _buttonRects[i] = default;
        }
    }

    /// <summary>
    /// The device's thermal status for the telemetry, as the platform reports it: Android's
    /// PowerManager.getCurrentThermalStatus (0 none to 6 shutdown, API 29 and later) and iOS's
    /// NSProcessInfo.thermalState (0 nominal to 3 critical, RoomfireDevice.mm); NaN elsewhere or when
    /// not available. Read once a second.
    /// </summary>
    public static class DeviceThermal
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        private static AndroidJavaObject _power;
        private static bool _failed;

        public const string Scale = "android PowerManager 0 none, 1 light, 2 moderate, 3 severe, 4 critical, 5 emergency, 6 shutdown";

        public static PhoneHeat Heat(float status) => LoadGovernor.OnAndroid(status);

        public static float Status()
        {
            if (_failed) return float.NaN;
            try
            {
                if (_power == null)
                {
                    using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                    using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                        _power = activity.Call<AndroidJavaObject>("getSystemService", "power");
                }
                return _power != null ? _power.Call<int>("getCurrentThermalStatus") : float.NaN;
            }
            catch (Exception e)
            {
                _failed = true; // before API 29 the method does not exist
                Debug.Log("[ROOMFIRE] Thermal status not available: " + e.Message);
                return float.NaN;
            }
        }
#elif UNITY_IOS && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern int RoomfireDevice_ThermalState();

        public const string Scale = "ios NSProcessInfo 0 nominal, 1 fair, 2 serious, 3 critical";

        public static PhoneHeat Heat(float status) => LoadGovernor.OnIphone(status);

        public static float Status()
        {
            int v = RoomfireDevice_ThermalState();
            return v >= 0 ? v : float.NaN;
        }
#else
        public const string Scale = "none";

        public static PhoneHeat Heat(float status) => PhoneHeat.Fine;

        public static float Status() => float.NaN;
#endif
    }
}

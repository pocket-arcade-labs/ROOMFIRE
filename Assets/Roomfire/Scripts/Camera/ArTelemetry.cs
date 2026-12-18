using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;

namespace Roomfire.CameraRig
{
    /// <summary>
    /// The device telemetry log and its overlay (DECISIONS 99). Every frame it adds the frame time and
    /// FrameTimingManager's CPU and GPU times to a one-second accumulator; once a second it takes a
    /// sample (the light estimate as reported and as applied, the camera and target frame rates) into a
    /// ring of the last 15 minutes. Four fingers held for 1.5 s (F10 on a desktop) show the overlay, in
    /// every build: the latest second, and EXPORT, which writes the log as JSON to the app's data folder
    /// and opens the share sheet, so the estimate on an iPhone can be read without a Mac. While the
    /// overlay shows, each second is also logged as one line. Recording allocates nothing per frame;
    /// the overlay builds its text once a second while it shows, and the export allocates once.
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

        private TelemetryOverlay _overlay;
        private readonly StringBuilder _text = new StringBuilder(1024);

        /// <summary>The overlay shows.</summary>
        public bool Visible => _visible;

        /// <summary>The kept samples, oldest first.</summary>
        public PerfTelemetry Log => _log;

        public void Init(ArLightEstimator estimator, ArFrameRate frameRate, ARCameraManager cameraManager)
        {
            _estimator = estimator;
            _frameRate = frameRate;
            _camera = cameraManager;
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
            _frames.AddFrame(Time.unscaledDeltaTime, cpu, cpuMain, cpuRender, gpu);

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
            s.TargetFps = Application.targetFrameRate;
            _log.Add(s);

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
                if (down == HoldFingers)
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
            }
        }

        private void Toggle()
        {
            _visible = !_visible;
            if (_visible) _overlay.SetText(OverlayText(_log.Latest));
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
            Add("shadingTier", RuntimeMaterials.RequestedTier + " -> " + (RuntimeMaterials.HighTier ? "High" : "Low") +
                               " (Auto by " + RuntimeMaterials.HighTierBasis + ")");
            Add("customWeaponShader", RuntimeMaterials.CustomWeaponShader ? "on" : "off");
            Add("frameTimingStats", FrameTimingManager.IsFeatureEnabled() ? "on" : "off");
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
            Add("units", "ms for times; lumens, brightness 0-1, cct in K as reported; source 0 none 1 lumens 2 brightness 3 main-light; kind 0 none 1 level 2 full");
            return h;
        }

        // ------------------------------------------------------------------ overlay text

        private string OverlayText(in TelemetrySample s)
        {
            var t = _text;
            t.Length = 0;
            t.Append("TELEMETRY  ").Append(_log.Count).Append(" s kept   four fingers 1.5 s to hide\n");
            t.Append("fps ").Append(PerfTelemetry.F(s.Fps, "0.0")).Append("   worst ").Append(PerfTelemetry.F(s.FrameMsMax, "0.0"))
             .Append(" ms   cpu ").Append(PerfTelemetry.F(s.CpuMs, "0.0")).Append(" (main ").Append(PerfTelemetry.F(s.CpuMainMs, "0.0"))
             .Append(", render ").Append(PerfTelemetry.F(s.CpuRenderMs, "0.0")).Append(")   gpu ").Append(PerfTelemetry.F(s.GpuMs, "0.0")).Append(" ms\n");
            t.Append("camera ").Append(_frameRate != null ? _frameRate.Configuration : "-").Append("  ").Append(PerfTelemetry.F(s.CameraFps, "0"))
             .Append(" fps   target ").Append(PerfTelemetry.F(s.TargetFps, "0")).Append("   match ")
             .Append(_frameRate != null && _frameRate.Matching ? "on" : "off").Append('\n');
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
        private static readonly string[] Buttons = { "EXPORT", "CLEAR", "CLOSE" };

        private ArTelemetry _owner;
        private readonly GUIContent _content = new GUIContent("");
        private float _measuredWidth = -1f, _textHeight;
        private GUIStyle _style, _button;
        private Texture2D _shade, _buttonShade;
        private int _fontFor = -1;
        private readonly Rect[] _buttonRects = new Rect[3];

        public void Init(ArTelemetry owner) => _owner = owner;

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

            float bw = (box.width - pad * (Buttons.Length + 1)) / Buttons.Length;
            float by = box.yMax - pad - buttonH;
            for (int i = 0; i < Buttons.Length; i++)
            {
                var r = new Rect(box.x + pad + i * (bw + pad), by, bw, buttonH);
                _buttonRects[i] = r;
                GUI.DrawTexture(r, _buttonShade);
                GUI.Label(r, Buttons[i], _button);
            }
        }

        private void OnDisable()
        {
            for (int i = 0; i < _buttonRects.Length; i++) _buttonRects[i] = default;
        }
    }
}

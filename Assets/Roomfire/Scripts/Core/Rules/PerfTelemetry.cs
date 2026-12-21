using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Roomfire.Core
{
    /// <summary>
    /// One second of device telemetry (DECISIONS 99): frame rate and frame times, the light estimate
    /// exactly as the platform reported it, and what the game made of it. NaN where nothing was
    /// reported; it is written as null.
    /// </summary>
    public struct TelemetrySample
    {
        /// <summary>Seconds since the log started.</summary>
        public float Time;
        public float Fps, FrameMsMax;
        /// <summary>FrameTimingManager means over the second (ms): whole CPU frame, main thread, render thread, GPU.</summary>
        public float CpuMs, CpuMainMs, CpuRenderMs, GpuMs;

        // Reported (ARLightEstimationData of the last camera frame in the second).
        public float Lumens, Brightness, MainLightBrightness, MainLightLumens, ColorTemperature;
        public float CorrectionR, CorrectionG, CorrectionB;
        public float MainColorR, MainColorG, MainColorB;
        public float DirectionX, DirectionY, DirectionZ;
        /// <summary>Band 0 of the reported ambient harmonics, per channel.</summary>
        public float ShR, ShG, ShB;
        /// <summary>ARKit's camera noise intensity (with its grain texture).</summary>
        public float Noise;

        // Applied.
        public LevelSource Source;
        /// <summary>0 none, 1 brightness and colour, 2 full (direction and harmonics).</summary>
        public byte Kind;
        public float LevelTarget, Level, LightIntensity, LightR, LightG, LightB, Darkness, Reflection, ProbeShare;

        /// <summary>The camera's frame rate (AR session) and Application.targetFrameRate.</summary>
        public float CameraFps, TargetFps;

        /// <summary>The camera's exposure time (ms) and exposure offset as reported with the frame (ARKit), to see how the estimate and the exposure move together.</summary>
        public float ExposureMs, ExposureOffset;
        /// <summary>The level before the one-stop clamp (LightMath.PickLevel).</summary>
        public float LevelRaw;

        /// <summary>
        /// Camera frames the session delivered in the second (frameReceived events), against
        /// <see cref="CameraFps"/>, the configuration's nominal rate: with matching on, a camera that
        /// delivers under the target (low light, heat) caps the game there, which reads as GPU-bound
        /// from the frame rate alone.
        /// </summary>
        public float CameraFpsMeasured;
        /// <summary>Frames in the second longer than <see cref="FrameAccumulator.HitchFactor"/> times the target frame time: repeated hitches the mean frame rate hides.</summary>
        public float Hitches;
        /// <summary>The display's refresh rate (Hz): a 90 or 120 Hz panel judders a 60 fps game unless it switches to 60.</summary>
        public float RefreshHz;
        /// <summary>Battery charge 0-1 (SystemInfo.batteryLevel).</summary>
        public float Battery;
        /// <summary>The platform's thermal status as reported (Android PowerManager 0-6, iOS NSProcessInfo 0-3; see the export header).</summary>
        public float Thermal;
        /// <summary>
        /// Frames in the second longer than <see cref="FrameAccumulator.LateFactor"/> times the target frame
        /// time: frames that probably missed their display slot (a frame time alone cannot show what the
        /// display did with the frame). A 60 fps game on a 90 Hz panel that alternates one and two slots
        /// (11.1 and 22.2 ms) still averages 60 fps, and its long frames are 1.33 target frames, under a
        /// hitch's 1.5; these count them (format 3, DECISIONS 108).
        /// </summary>
        public float LateFrames;
        /// <summary>Standard deviation of the second's frame times (ms): uneven pacing at a steady mean.</summary>
        public float FrameMsSd;

        /// <summary>Every field NaN (nothing reported) and the enums at None.</summary>
        public static TelemetrySample Empty
        {
            get
            {
                var s = new TelemetrySample();
                for (int i = 0; i < PerfTelemetry.Columns.Length; i++) PerfTelemetry.Set(ref s, i, float.NaN);
                s.Source = LevelSource.None;
                s.Kind = 0;
                return s;
            }
        }
    }

    /// <summary>
    /// Frame rate and frame times over one second: <see cref="AddFrame"/> every frame, <see cref="Flush"/>
    /// once a second. No allocation.
    /// </summary>
    public struct FrameAccumulator
    {
        /// <summary>A frame longer than this many target frame times is a hitch.</summary>
        public const float HitchFactor = 1.5f;
        /// <summary>A frame longer than this many target frame times missed its display slot (late).</summary>
        public const float LateFactor = 1.2f;

        private int _frames, _cpuN, _gpuN, _hitches, _late, _targeted;
        private double _seconds, _sumSqMs, _cpu, _cpuMain, _cpuRender, _gpu, _maxMs;

        public int Frames => _frames;
        public double Seconds => _seconds;

        /// <summary>
        /// One frame, as <see cref="AddFrame(float, double, double, double, double)"/>, counted as a hitch
        /// when it is longer than <see cref="HitchFactor"/> frames at <paramref name="targetFps"/> (60 when
        /// not positive) and as late when longer than <see cref="LateFactor"/> frames.
        /// </summary>
        public void AddFrame(float dt, double cpuMs, double cpuMainMs, double cpuRenderMs, double gpuMs, float targetFps)
        {
            AddFrame(dt, cpuMs, cpuMainMs, cpuRenderMs, gpuMs);
            float frame = 1f / (targetFps > 0f ? targetFps : 60f);
            _targeted++;
            if (dt > HitchFactor * frame) _hitches++;
            if (dt > LateFactor * frame) _late++;
        }

        /// <summary>One frame: its length in seconds and FrameTimingManager's times in ms (NaN or 0 when not reported).</summary>
        public void AddFrame(float dt, double cpuMs, double cpuMainMs, double cpuRenderMs, double gpuMs)
        {
            _frames++;
            _seconds += dt;
            _sumSqMs += dt * 1000.0 * (dt * 1000.0);
            if (dt * 1000.0 > _maxMs) _maxMs = dt * 1000.0;
            if (cpuMs > 0)
            {
                _cpuN++;
                _cpu += cpuMs;
                _cpuMain += cpuMainMs > 0 ? cpuMainMs : 0;
                _cpuRender += cpuRenderMs > 0 ? cpuRenderMs : 0;
            }
            if (gpuMs > 0)
            {
                _gpuN++;
                _gpu += gpuMs;
            }
        }

        /// <summary>Writes the second's means into <paramref name="s"/> and starts the next second.</summary>
        public void Flush(ref TelemetrySample s)
        {
            s.Fps = _seconds > 0 ? (float)(_frames / _seconds) : float.NaN;
            s.FrameMsMax = _frames > 0 ? (float)_maxMs : float.NaN;
            s.CpuMs = _cpuN > 0 ? (float)(_cpu / _cpuN) : float.NaN;
            s.CpuMainMs = _cpuN > 0 ? (float)(_cpuMain / _cpuN) : float.NaN;
            s.CpuRenderMs = _cpuN > 0 ? (float)(_cpuRender / _cpuN) : float.NaN;
            s.GpuMs = _gpuN > 0 ? (float)(_gpu / _gpuN) : float.NaN;
            s.Hitches = _frames > 0 ? _hitches : float.NaN;
            s.LateFrames = _targeted > 0 ? _late : float.NaN;
            if (_frames > 1)
            {
                double mean = _seconds * 1000.0 / _frames;
                double variance = _sumSqMs / _frames - mean * mean;
                s.FrameMsSd = (float)Math.Sqrt(variance > 0 ? variance : 0);
            }
            else s.FrameMsSd = float.NaN;
            this = default;
        }
    }

    /// <summary>
    /// The telemetry log: a ring of the last <see cref="Capacity"/> seconds, written as JSON on export
    /// (columns plus rows, so a 15-minute session is about 250 KB). Adding allocates nothing; only the
    /// export and the once-a-second summary text do.
    /// </summary>
    public sealed class PerfTelemetry
    {
        /// <summary>The export's format: 2 added five columns (measured camera rate, hitches, refresh, battery, thermal); 3 the late frames and the frame-time deviation.</summary>
        public const string Format = "roomfire-telemetry/3";

        /// <summary>Column names of each row, in <see cref="Get"/> order.</summary>
        public static readonly string[] Columns =
        {
            "t", "fps", "frameMsMax", "cpuMs", "cpuMainMs", "cpuRenderMs", "gpuMs",
            "lumens", "brightness", "mainBrightness", "mainLumens", "cct",
            "corrR", "corrG", "corrB", "mainR", "mainG", "mainB", "dirX", "dirY", "dirZ", "shR", "shG", "shB", "noise",
            "source", "kind", "levelTarget", "level", "light", "lightR", "lightG", "lightB", "darkness", "reflection", "probeShare",
            "cameraFps", "targetFps", "exposureMs", "exposureOffset", "levelRaw",
            "cameraFpsMeasured", "hitches", "refreshHz", "battery", "thermal",
            "lateFrames", "frameMsSd",
        };

        private readonly TelemetrySample[] _ring;
        private int _start, _count;

        public PerfTelemetry(int capacity)
        {
            _ring = new TelemetrySample[Math.Max(1, capacity)];
        }

        public int Capacity => _ring.Length;
        public int Count => _count;

        /// <summary>The <paramref name="i"/>th sample kept, oldest first.</summary>
        public TelemetrySample this[int i] => _ring[(_start + i) % _ring.Length];

        /// <summary>The newest sample, or <see cref="TelemetrySample.Empty"/>.</summary>
        public TelemetrySample Latest => _count > 0 ? this[_count - 1] : TelemetrySample.Empty;

        public void Add(in TelemetrySample s)
        {
            if (_count < _ring.Length)
            {
                _ring[(_start + _count) % _ring.Length] = s;
                _count++;
            }
            else
            {
                _ring[_start] = s;
                _start = (_start + 1) % _ring.Length;
            }
        }

        public void Clear() { _start = 0; _count = 0; }

        /// <summary>Column <paramref name="column"/> of a sample (the enums as numbers).</summary>
        public static float Get(in TelemetrySample s, int column)
        {
            switch (column)
            {
                case 0: return s.Time;
                case 1: return s.Fps;
                case 2: return s.FrameMsMax;
                case 3: return s.CpuMs;
                case 4: return s.CpuMainMs;
                case 5: return s.CpuRenderMs;
                case 6: return s.GpuMs;
                case 7: return s.Lumens;
                case 8: return s.Brightness;
                case 9: return s.MainLightBrightness;
                case 10: return s.MainLightLumens;
                case 11: return s.ColorTemperature;
                case 12: return s.CorrectionR;
                case 13: return s.CorrectionG;
                case 14: return s.CorrectionB;
                case 15: return s.MainColorR;
                case 16: return s.MainColorG;
                case 17: return s.MainColorB;
                case 18: return s.DirectionX;
                case 19: return s.DirectionY;
                case 20: return s.DirectionZ;
                case 21: return s.ShR;
                case 22: return s.ShG;
                case 23: return s.ShB;
                case 24: return s.Noise;
                case 25: return (float)s.Source;
                case 26: return s.Kind;
                case 27: return s.LevelTarget;
                case 28: return s.Level;
                case 29: return s.LightIntensity;
                case 30: return s.LightR;
                case 31: return s.LightG;
                case 32: return s.LightB;
                case 33: return s.Darkness;
                case 34: return s.Reflection;
                case 35: return s.ProbeShare;
                case 36: return s.CameraFps;
                case 37: return s.TargetFps;
                case 38: return s.ExposureMs;
                case 39: return s.ExposureOffset;
                case 40: return s.LevelRaw;
                case 41: return s.CameraFpsMeasured;
                case 42: return s.Hitches;
                case 43: return s.RefreshHz;
                case 44: return s.Battery;
                case 45: return s.Thermal;
                case 46: return s.LateFrames;
                case 47: return s.FrameMsSd;
                default: throw new ArgumentOutOfRangeException(nameof(column));
            }
        }

        /// <summary>Sets column <paramref name="column"/> (the inverse of <see cref="Get"/>).</summary>
        public static void Set(ref TelemetrySample s, int column, float v)
        {
            switch (column)
            {
                case 0: s.Time = v; break;
                case 1: s.Fps = v; break;
                case 2: s.FrameMsMax = v; break;
                case 3: s.CpuMs = v; break;
                case 4: s.CpuMainMs = v; break;
                case 5: s.CpuRenderMs = v; break;
                case 6: s.GpuMs = v; break;
                case 7: s.Lumens = v; break;
                case 8: s.Brightness = v; break;
                case 9: s.MainLightBrightness = v; break;
                case 10: s.MainLightLumens = v; break;
                case 11: s.ColorTemperature = v; break;
                case 12: s.CorrectionR = v; break;
                case 13: s.CorrectionG = v; break;
                case 14: s.CorrectionB = v; break;
                case 15: s.MainColorR = v; break;
                case 16: s.MainColorG = v; break;
                case 17: s.MainColorB = v; break;
                case 18: s.DirectionX = v; break;
                case 19: s.DirectionY = v; break;
                case 20: s.DirectionZ = v; break;
                case 21: s.ShR = v; break;
                case 22: s.ShG = v; break;
                case 23: s.ShB = v; break;
                case 24: s.Noise = v; break;
                case 25: s.Source = float.IsNaN(v) ? LevelSource.None : (LevelSource)(byte)v; break;
                case 26: s.Kind = float.IsNaN(v) ? (byte)0 : (byte)v; break;
                case 27: s.LevelTarget = v; break;
                case 28: s.Level = v; break;
                case 29: s.LightIntensity = v; break;
                case 30: s.LightR = v; break;
                case 31: s.LightG = v; break;
                case 32: s.LightB = v; break;
                case 33: s.Darkness = v; break;
                case 34: s.Reflection = v; break;
                case 35: s.ProbeShare = v; break;
                case 36: s.CameraFps = v; break;
                case 37: s.TargetFps = v; break;
                case 38: s.ExposureMs = v; break;
                case 39: s.ExposureOffset = v; break;
                case 40: s.LevelRaw = v; break;
                case 41: s.CameraFpsMeasured = v; break;
                case 42: s.Hitches = v; break;
                case 43: s.RefreshHz = v; break;
                case 44: s.Battery = v; break;
                case 45: s.Thermal = v; break;
                case 46: s.LateFrames = v; break;
                case 47: s.FrameMsSd = v; break;
                default: throw new ArgumentOutOfRangeException(nameof(column));
            }
        }

        /// <summary>
        /// The whole log as one JSON object: format, the header pairs (device, GPU, tier, camera...)
        /// as strings, the column names and one array per second, oldest first.
        /// </summary>
        public void WriteJson(StringBuilder sb, IList<KeyValuePair<string, string>> header)
        {
            sb.Append("{\"format\":");
            AppendString(sb, Format);
            if (header != null)
                for (int i = 0; i < header.Count; i++)
                {
                    sb.Append(',');
                    AppendString(sb, header[i].Key);
                    sb.Append(':');
                    AppendString(sb, header[i].Value);
                }
            sb.Append(",\"columns\":[");
            for (int c = 0; c < Columns.Length; c++)
            {
                if (c > 0) sb.Append(',');
                AppendString(sb, Columns[c]);
            }
            sb.Append("],\"samples\":[");
            for (int i = 0; i < _count; i++)
            {
                if (i > 0) sb.Append(",\n");
                sb.Append('[');
                var s = this[i];
                for (int c = 0; c < Columns.Length; c++)
                {
                    if (c > 0) sb.Append(',');
                    if (c == 0) AppendTime(sb, s.Time);
                    else AppendNumber(sb, Get(s, c));
                }
                sb.Append(']');
            }
            sb.Append("]}\n");
        }

        /// <summary>Four significant figures at most; NaN and infinities as null.</summary>
        public static void AppendNumber(StringBuilder sb, float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) { sb.Append("null"); return; }
            sb.Append(v.ToString("G4", CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// The time column: tenths of a second, fixed point. Four significant figures printed 10000 s
        /// (2.8 h into a soak) as 1E+04 and lost the second.
        /// </summary>
        public static void AppendTime(StringBuilder sb, float t)
        {
            if (float.IsNaN(t) || float.IsInfinity(t)) { sb.Append("null"); return; }
            sb.Append(t.ToString("0.0", CultureInfo.InvariantCulture));
        }

        public static void AppendString(StringBuilder sb, string s)
        {
            sb.Append('"');
            if (s != null)
                foreach (char ch in s)
                {
                    switch (ch)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (ch < ' ') sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                            else sb.Append(ch);
                            break;
                    }
                }
            sb.Append('"');
        }

        /// <summary>One line for the device log: frame rate and times, the raw level inputs and what was applied.</summary>
        public static void AppendLine(StringBuilder sb, in TelemetrySample s)
        {
            sb.Append("[ROOMFIRE] telemetry t=").Append(F(s.Time, "0")).Append(" fps=").Append(F(s.Fps, "0.0"))
              .Append(" max=").Append(F(s.FrameMsMax, "0.0")).Append("ms cpu=").Append(F(s.CpuMs, "0.0"))
              .Append(" gpu=").Append(F(s.GpuMs, "0.0")).Append(" hitches=").Append(F(s.Hitches, "0"))
              .Append(" late=").Append(F(s.LateFrames, "0")).Append(" sd=").Append(F(s.FrameMsSd, "0.0"))
              .Append(" cam=").Append(F(s.CameraFps, "0")).Append("/").Append(F(s.CameraFpsMeasured, "0"))
              .Append(" hz=").Append(F(s.RefreshHz, "0")).Append(" bat=").Append(F(s.Battery, "0.00"))
              .Append(" therm=").Append(F(s.Thermal, "0"))
              .Append(" lm=").Append(F(s.Lumens, "0")).Append(" br=").Append(F(s.Brightness, "0.000"))
              .Append(" mainBr=").Append(F(s.MainLightBrightness, "0.000")).Append(" cct=").Append(F(s.ColorTemperature, "0"))
              .Append(" exp=").Append(F(s.ExposureMs, "0.0")).Append("ms/").Append(F(s.ExposureOffset, "0.00"))
              .Append(" src=").Append(SourceName(s.Source)).Append(" raw=").Append(F(s.LevelRaw, "0.00")).Append(" level=").Append(F(s.Level, "0.00"))
              .Append("/").Append(F(s.LevelTarget, "0.00")).Append(" light=").Append(F(s.LightIntensity, "0.00"))
              .Append(" dark=").Append(F(s.Darkness, "0.00")).Append(" refl=").Append(F(s.Reflection, "0.00"));
        }

        public static string SourceName(LevelSource s)
        {
            switch (s)
            {
                case LevelSource.Lumens: return "lumens";
                case LevelSource.Brightness: return "brightness";
                case LevelSource.MainLight: return "main-light";
                default: return "none";
            }
        }

        /// <summary>A number for the log and the overlay; "-" when not reported.</summary>
        public static string F(float v, string format) =>
            float.IsNaN(v) || float.IsInfinity(v) ? "-" : v.ToString(format, CultureInfo.InvariantCulture);
    }
}

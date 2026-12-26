using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.ARFoundation;
using Roomfire.Core;

namespace Roomfire.CameraRig
{
    /// <summary>
    /// Matches virtual lighting to the camera feed, branching on which estimates the platform
    /// actually reports (each one is checked with HasValue; DECISIONS 64, 99):
    /// <list type="bullet">
    /// <item>The light level comes from whatever the platform reports (<see cref="LightMath.PickLevel(in LightReading, out float, out float)"/>):
    /// the iPhone's ambient intensity in lumens / 1000, ARCore's pixel intensity / 0.5, or, in ARCore's
    /// Environmental HDR mode, which reports no pixel intensity, the main light's brightness / 0.5. It is
    /// held within one stop of a normal room (0.5 to 2).</item>
    /// <item>Reported main light direction, intensity and colour, and ambient spherical harmonics
    /// (ARCore Environmental HDR), are used as reported, the intensity and the ambient held in the
    /// same one-stop range.</item>
    /// <item>Whatever is not reported is guessed once a level is known: the ambient becomes an interior
    /// gradient (ceiling brighter than floor) and the main light a soft one over the player's shoulder,
    /// both scaled by the level, tinted by the reported colour and as strong as real rooms are
    /// (<see cref="LightMath.RoomLightPerLevel"/>, DECISIONS 152).</item>
    /// <item>Nothing: the neutral defaults from <see cref="ArRig"/>, the same light at level 1, stay.</item>
    /// </list>
    /// Every value is smoothed (a 0.35 s time constant) so a flickering estimate never pulses the
    /// weapon's shading. The level also sets the reflection intensity of the generated interior
    /// cubemap, the unclamped level the weapon shader's grain (<see cref="RuntimeMaterials.DarknessId"/>),
    /// and the tint colours that cubemap (<see cref="RuntimeMaterials.ReflectionTintId"/>, DECISIONS 67)
    /// until AR environment probes of the real room, which carry its colour already, take over. The raw
    /// fields of the last frame and the applied values are kept for the telemetry log
    /// (<see cref="FillSample"/>). Nothing here allocates per frame.
    /// <para>Colour spaces (DECISIONS 65): every tint is kept and smoothed in linear space, which is
    /// what the reported colours are and what the ambient harmonics need, at unit luminance
    /// (<see cref="LightMath.RoomTint"/>): the level alone sets the brightness. Light.color is an sRGB
    /// value that URP converts to linear itself (lightsUseLinearIntensity), so the light gets the
    /// tint's .gamma; writing the linear tint there would square it (a 2700 K lamp turns orange-red).
    /// It is scaled to a largest channel of 1 there and the intensity makes up for it.
    /// Reported direction and harmonics are in session space and are turned into world space by the
    /// XR origin's trackables rotation. RenderSettings and globals are written only when they change.</para>
    /// </summary>
    public sealed class ArLightEstimator : MonoBehaviour
    {
        /// <summary>averageBrightness of a normally lit room (ARCore pixel intensity about 0.5). Light level 1.</summary>
        public const float NominalBrightness = Roomfire.Core.LightMath.NominalBrightness;
        public const float MinLevel = Roomfire.Core.LightMath.MinLevel;
        public const float MaxLevel = Roomfire.Core.LightMath.MaxLevel;

        /// <summary>Which way the guessed light shines: down and forward, over the shoulder of a player looking the way the session began.</summary>
        public static readonly Quaternion RoomLightRotation =
            Quaternion.Euler(Roomfire.Core.LightMath.RoomLightPitch, Roomfire.Core.LightMath.RoomLightYaw, 0f);

        /// <summary>Ambient irradiance at light level 1, neutral tint: facing the ceiling and facing the floor. Horizon is their mean.</summary>
        public const float AmbientUp = Roomfire.Core.LightMath.AmbientUp;
        public const float AmbientDown = Roomfire.Core.LightMath.AmbientDown;

        /// <summary>Reflection intensity of the custom interior cubemap = clamp(level, these).</summary>
        public const float MinReflection = Roomfire.Core.LightMath.MinReflection;
        public const float MaxReflection = Roomfire.Core.LightMath.MaxReflection;

        private const float WriteEpsilon = 1e-4f;

        private ARCameraManager _cameraManager;
        private Light _light;
        private Transform _sessionSpace;

        private Quaternion _targetRotation;
        /// <summary>Main light intensity at a tint of unit luminance, and its smoothed value.</summary>
        private float _targetIntensity = 1f;
        private float _intensity = 1f;
        /// <summary>Linear tint of the room light at unit luminance, and its smoothed value.</summary>
        private Color _targetColor = Color.white;
        private Color _colorLinear = Color.white;
        private SphericalHarmonicsL2 _writtenSh;
        private float _writtenReflection = float.NaN;
        private float _writtenDarkness = float.NaN;
        private Vector4 _writtenReflectionTint = new Vector4(float.NaN, 0f, 0f, 0f);
        private AREnvironmentProbeManager _probes;
        /// <summary>0 while only the generated interior is reflected, 1 once AR probes of the room exist (smoothed).</summary>
        private float _probeShare;
        private readonly float[] _shScratch = new float[9];
        private readonly float[] _rotScratch = new float[9];
        private SphericalHarmonicsL2 _targetSh;
        private SphericalHarmonicsL2 _sh;
        private bool _hasSh;
        private float _targetLevel = 1f;
        private float _level = 1f;
        private float _targetDarkness;
        private float _darkness;
        private float _targetLevelRaw = 1f;

        /// <summary>Null until the first frame: whether the provider reports lumens itself (ARKit) rather than AR Foundation deriving them.</summary>
        private bool? _lumensNative;

        // The last frame's estimate as reported, NaN where it was not (for the telemetry log).
        private LightReading _reading = LightReading.None;
        private float _rawMainLumens = float.NaN, _rawCct = float.NaN, _rawNoise = float.NaN;
        private float _rawExposureMs = float.NaN, _rawExposureOffset = float.NaN;
        private Color _rawCorrection = new Color(float.NaN, float.NaN, float.NaN, float.NaN);
        private Color _rawMainColor = new Color(float.NaN, float.NaN, float.NaN, float.NaN);
        private Vector3 _rawDirection = new Vector3(float.NaN, float.NaN, float.NaN);
        private Vector3 _rawShDc = new Vector3(float.NaN, float.NaN, float.NaN);

        /// <summary>Smoothed light level: 1 in a normally lit room, 0.5 to 2.</summary>
        public float LightLevel => _level;

        /// <summary>Where the last frame's level came from.</summary>
        public LevelSource Source { get; private set; }

        /// <summary>Which branch the last frame took, for the telemetry log and device notes.</summary>
        public EstimateKind LastEstimate { get; private set; }

        /// <summary>None: nothing reported. Level: a level (and maybe a colour), the rest guessed. Full: direction and harmonics reported too.</summary>
        public enum EstimateKind : byte { None, Level, Full }

        public void Init(ARCameraManager cameraManager, Light mainLight)
        {
            _cameraManager = cameraManager;
            _light = mainLight;
            _targetRotation = mainLight.transform.rotation;
            _targetIntensity = _intensity = mainLight.intensity;
            _targetColor = _colorLinear = mainLight.color.linear;
            _sh = RenderSettings.ambientProbe;
            if (isActiveAndEnabled && _cameraManager != null) _cameraManager.frameReceived += OnFrame;
        }

        /// <summary>
        /// The transform whose rotation turns session space into world space (XROrigin.TrackablesParent).
        /// Null or unrotated: estimates are used as reported.
        /// </summary>
        public void SetSessionSpace(Transform trackablesParent) => _sessionSpace = trackablesParent;

        /// <summary>
        /// The AR environment probe manager, if any. While no probe with a texture contains the camera the
        /// interior reflection is tinted by the estimate; once one does, the tint eases to white,
        /// because a probe of the real room already carries the room's colour.
        /// </summary>
        public void SetEnvironmentProbes(AREnvironmentProbeManager probes) => _probes = probes;

        /// <summary>
        /// True when a probe with a texture contains the camera, so URP blends it over the interior for
        /// the view model (which sits at the camera). A probe elsewhere in the room, or in another room,
        /// does not count: the weapon still reflects the interior and keeps the estimate's tint.
        /// Probe size is in session space, as is the probe's local frame; an infinite (global) probe
        /// contains every point.
        /// </summary>
        private bool HasRoomProbe()
        {
            if (_probes == null || !_probes.enabled || _cameraManager == null) return false;
            Vector3 eye = _cameraManager.transform.position;
            foreach (var probe in _probes.trackables)
            {
                if (!probe.textureDescriptor.valid) continue;
                Vector3 local = probe.transform.InverseTransformPoint(eye);
                Vector3 extents = probe.extents;
                if (Mathf.Abs(local.x) <= extents.x && Mathf.Abs(local.y) <= extents.y && Mathf.Abs(local.z) <= extents.z)
                    return true;
            }
            return false;
        }

        private void OnEnable()
        {
            if (_cameraManager != null) _cameraManager.frameReceived += OnFrame;
        }

        private void OnDisable()
        {
            if (_cameraManager != null) _cameraManager.frameReceived -= OnFrame;
        }

        /// <summary>
        /// A camera without AR's estimate (PageCamera): how bright its picture is on the whole, and the linear colour of what is
        /// bright in it (SeenLight). The rest is guessed as where AR reports no more than that.
        /// </summary>
        public void Measured(float brightness, Color seen)
        {
            _reading = LightReading.None;
            _reading.Brightness = brightness;
            Source = LightMath.PickLevel(_reading, out _targetLevel, out _targetLevelRaw);
            LastEstimate = EstimateKind.Level;
            _targetColor = RoomTint(seen);
            _targetRotation = RoomLightRotation;
            _targetIntensity = LightMath.RoomLightPerLevel * _targetLevel;
            _targetSh = InteriorAmbient(_targetColor, _targetLevel);
            _hasSh = true;
            _targetDarkness = LightMath.DarknessFromLevel(_targetLevelRaw);
        }

        /// <summary>The camera has stopped, and its light with it: back to the neutral room that stands before the first estimate.</summary>
        public void Rest()
        {
            _light.transform.rotation = _targetRotation = RoomLightRotation;
            _intensity = _targetIntensity = LightMath.RoomLightPerLevel;
            _colorLinear = _targetColor = Color.white;
            _level = _targetLevel = _targetLevelRaw = 1f;
            _darkness = _targetDarkness = _probeShare = 0f;
            _sh = _targetSh = InteriorAmbient(Color.white, 1f);
            _hasSh = true;
            Update(); // writes it all
            enabled = false;
        }

        /// <summary>Light level from AR Foundation's averageBrightness: 1 at <see cref="NominalBrightness"/>.</summary>
        public static float LevelFromBrightness(float brightness) => Roomfire.Core.LightMath.LevelFromBrightness(brightness);

        private static float Nan(float? v) => v.HasValue ? v.Value : float.NaN;

        /// <summary>
        /// Ambient probe for a room lit from above: irradiance tint x level x (AmbientUp facing up,
        /// AmbientDown facing down, linear in the normal's y between). Unity stores ambient SH
        /// premultiplied, so the shader evaluates coefficient 0 + coefficient 1 x n.y exactly.
        /// </summary>
        public static SphericalHarmonicsL2 InteriorAmbient(Color tint, float level)
        {
            var sh = new SphericalHarmonicsL2();
            Roomfire.Core.LightMath.InteriorGradient(level, out float a, out float b);
            for (int c = 0; c < 3; c++)
            {
                sh[c, 0] = a * tint[c];
                sh[c, 1] = b * tint[c];
            }
            return sh;
        }

        /// <summary>The room light's tint from a reported colour (<see cref="LightMath.RoomTint"/>): colour only, never brighter or darker.</summary>
        public static Color RoomTint(Color c)
        {
            float r = c.r, g = c.g, b = c.b;
            Roomfire.Core.LightMath.RoomTint(ref r, ref g, ref b);
            return new Color(r, g, b, 1f);
        }

        /// <summary>Session-space harmonics turned into world space by <paramref name="rotation"/>, without allocating.</summary>
        private SphericalHarmonicsL2 ToWorld(SphericalHarmonicsL2 sh, Quaternion rotation)
        {
            var m = Matrix4x4.Rotate(rotation);
            for (int row = 0; row < 3; row++)
                for (int col = 0; col < 3; col++)
                    _rotScratch[3 * row + col] = m[row, col];
            for (int c = 0; c < 3; c++)
            {
                for (int i = 0; i < 9; i++) _shScratch[i] = sh[c, i];
                Roomfire.Core.LightMath.RotateSh(_shScratch, 0, _rotScratch);
                for (int i = 0; i < 9; i++) sh[c, i] = _shScratch[i];
            }
            return sh;
        }

        private float MaxShDelta(SphericalHarmonicsL2 a, SphericalHarmonicsL2 b)
        {
            float d = 0f;
            for (int c = 0; c < 3; c++)
                for (int i = 0; i < 9; i++)
                    d = Mathf.Max(d, Mathf.Abs(a[c, i] - b[c, i]));
            return d;
        }

        private void OnFrame(ARCameraFrameEventArgs args)
        {
            var le = args.lightEstimation;
            if (!_lumensNative.HasValue && _cameraManager.descriptor != null)
                _lumensNative = _cameraManager.descriptor.supportsAverageIntensityInLumens;

            // The level, from whatever this platform reports (DECISIONS 99).
            _reading.Lumens = Nan(le.averageIntensityInLumens);
            _reading.Brightness = Nan(le.averageBrightness);
            _reading.MainLightBrightness = Nan(le.averageMainLightBrightness);
            _reading.LumensNative = _lumensNative == true;
            LevelSource source = LightMath.PickLevel(_reading, out float level, out float rawLevel);
            bool hasLevel = source != LevelSource.None;
            Source = source;
            if (hasLevel)
            {
                _targetLevel = level;
                _targetLevelRaw = rawLevel;
            }

            _rawMainLumens = Nan(le.mainLightIntensityLumens);
            _rawCct = Nan(le.averageColorTemperature);
            _rawCorrection = le.colorCorrection.HasValue ? le.colorCorrection.Value : new Color(float.NaN, float.NaN, float.NaN, float.NaN);
            _rawMainColor = le.mainLightColor.HasValue ? le.mainLightColor.Value : new Color(float.NaN, float.NaN, float.NaN, float.NaN);
            _rawDirection = le.mainLightDirection.HasValue ? le.mainLightDirection.Value : new Vector3(float.NaN, float.NaN, float.NaN);
            _rawExposureMs = args.exposureDuration.HasValue ? (float)(args.exposureDuration.Value * 1000.0) : float.NaN;
            _rawExposureOffset = Nan(args.exposureOffset);
            _rawNoise = args.cameraGrainTexture != null ? args.noiseIntensity : float.NaN;

            // Tint of the room light, when the platform reports one.
            bool hasTint = true;
            Color tint = Color.white;
            if (le.mainLightColor.HasValue) tint = RoomTint(le.mainLightColor.Value);
            else if (le.colorCorrection.HasValue) tint = RoomTint(le.colorCorrection.Value.linear);
            else if (le.averageColorTemperature.HasValue)
                tint = RoomTint(Mathf.CorrelatedColorTemperatureToRGB(le.averageColorTemperature.Value));
            else hasTint = false;
            if (hasTint) _targetColor = tint;

            bool full = le.mainLightDirection.HasValue && le.ambientSphericalHarmonics.HasValue;
            LastEstimate = full ? EstimateKind.Full : hasLevel ? EstimateKind.Level : EstimateKind.None;

            // Reported direction and harmonics are in session space.
            bool rotated = _sessionSpace != null && Quaternion.Angle(_sessionSpace.rotation, Quaternion.identity) > 0.01f;
            Quaternion sessionToWorld = rotated ? _sessionSpace.rotation : Quaternion.identity;

            // Direction: reported, else the guessed light over the shoulder once there is a level.
            if (le.mainLightDirection.HasValue)
                _targetRotation = Quaternion.LookRotation(sessionToWorld * le.mainLightDirection.Value);
            else if (hasLevel)
                _targetRotation = RoomLightRotation;

            // Intensity: the reported main light's own level, else the guessed light's share of the level.
            if (le.averageMainLightBrightness.HasValue)
                _targetIntensity = LightMath.ReportedLightIntensity(le.averageMainLightBrightness.Value);
            else if (hasLevel)
                _targetIntensity = LightMath.RoomLightPerLevel * _targetLevel;

            // Ambient: reported harmonics held within a stop of the gradient's, else the interior gradient.
            bool reportedSh = false;
            if (le.ambientSphericalHarmonics.HasValue)
            {
                var sh = le.ambientSphericalHarmonics.Value;
                _rawShDc = new Vector3(sh[0, 0], sh[1, 0], sh[2, 0]);
                float scale = LightMath.AmbientStopScale(0.2126f * sh[0, 0] + 0.7152f * sh[1, 0] + 0.0722f * sh[2, 0]);
                if (scale > 0f)
                {
                    if (rotated) sh = ToWorld(sh, sessionToWorld);
                    _targetSh = scale == 1f ? sh : sh * scale;
                    _hasSh = reportedSh = true;
                }
            }
            else _rawShDc = new Vector3(float.NaN, float.NaN, float.NaN);
            if (!reportedSh && hasLevel)
            {
                _targetSh = InteriorAmbient(_targetColor, _targetLevel);
                _hasSh = true;
            }

            // Grain: darker room, more grain, from the level before the clamp. ARKit also reports its own sensor noise level.
            float darkness = hasLevel ? LightMath.DarknessFromLevel(_targetLevelRaw) : _targetDarkness;
            if (args.cameraGrainTexture != null) darkness = Mathf.Max(darkness, Mathf.Clamp01(args.noiseIntensity));
            _targetDarkness = darkness;
        }

        /// <summary>The last frame's estimate as reported and what is applied now, into a telemetry sample.</summary>
        public void FillSample(ref TelemetrySample s)
        {
            s.Lumens = _reading.Lumens;
            s.Brightness = _reading.Brightness;
            s.MainLightBrightness = _reading.MainLightBrightness;
            s.MainLightLumens = _rawMainLumens;
            s.ColorTemperature = _rawCct;
            s.CorrectionR = _rawCorrection.r; s.CorrectionG = _rawCorrection.g; s.CorrectionB = _rawCorrection.b;
            s.MainColorR = _rawMainColor.r; s.MainColorG = _rawMainColor.g; s.MainColorB = _rawMainColor.b;
            s.DirectionX = _rawDirection.x; s.DirectionY = _rawDirection.y; s.DirectionZ = _rawDirection.z;
            s.ShR = _rawShDc.x; s.ShG = _rawShDc.y; s.ShB = _rawShDc.z;
            s.Noise = _rawNoise;
            s.ExposureMs = _rawExposureMs;
            s.ExposureOffset = _rawExposureOffset;
            s.Source = Source;
            s.Kind = (byte)LastEstimate;
            s.LevelRaw = _targetLevelRaw;
            s.LevelTarget = _targetLevel;
            s.Level = _level;
            s.Darkness = _darkness;
            s.Reflection = float.IsNaN(_writtenReflection) ? RenderSettings.reflectionIntensity : _writtenReflection;
            s.ProbeShare = _probeShare;
            if (_light != null)
            {
                s.LightIntensity = _intensity;
                s.LightR = _colorLinear.r; s.LightG = _colorLinear.g; s.LightB = _colorLinear.b;
            }
        }

        private void Update()
        {
            if (_light == null) return;
            float t = LightMath.SmoothingFactor(Time.deltaTime);
            _light.transform.rotation = Quaternion.Slerp(_light.transform.rotation, _targetRotation, t);
            _intensity = Mathf.Lerp(_intensity, _targetIntensity, t);
            _colorLinear = Color.Lerp(_colorLinear, _targetColor, t);
            float peak = Mathf.Max(_colorLinear.maxColorComponent, 1e-3f);
            _light.intensity = _intensity * peak;
            _light.color = new Color(_colorLinear.r / peak, _colorLinear.g / peak, _colorLinear.b / peak, 1f).gamma;

            _level = Mathf.Lerp(_level, _targetLevel, t);
            _darkness = Mathf.Lerp(_darkness, _targetDarkness, t);

            float reflection = Roomfire.Core.LightMath.ReflectionIntensity(_level);
            if (!(Mathf.Abs(reflection - _writtenReflection) <= 1e-3f))
            {
                RenderSettings.reflectionIntensity = reflection;
                _writtenReflection = reflection;
            }

            // Interior reflection colour: the light's own tint, white once probes of the room exist.
            _probeShare = Mathf.Lerp(_probeShare, HasRoomProbe() ? 1f : 0f, t);
            var reflectionTint = new Vector4(Mathf.Lerp(_colorLinear.r, 1f, _probeShare), Mathf.Lerp(_colorLinear.g, 1f, _probeShare),
                                             Mathf.Lerp(_colorLinear.b, 1f, _probeShare), 1f);
            if (!((reflectionTint - _writtenReflectionTint).sqrMagnitude <= WriteEpsilon * WriteEpsilon))
            {
                Shader.SetGlobalVector(RuntimeMaterials.ReflectionTintId, reflectionTint);
                _writtenReflectionTint = reflectionTint;
            }
            if (!(Mathf.Abs(_darkness - _writtenDarkness) <= WriteEpsilon))
            {
                Shader.SetGlobalFloat(RuntimeMaterials.DarknessId, _darkness);
                _writtenDarkness = _darkness;
            }

            if (_hasSh)
            {
                _sh = _sh * (1f - t) + _targetSh * t;
                if (RenderSettings.ambientMode != AmbientMode.Skybox || MaxShDelta(_sh, _writtenSh) > WriteEpsilon)
                {
                    RenderSettings.ambientMode = AmbientMode.Skybox;
                    RenderSettings.ambientProbe = _sh;
                    _writtenSh = _sh;
                }
            }
        }
    }
}

using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.ARFoundation;

namespace Roomfire.CameraRig
{
    /// <summary>
    /// Matches virtual lighting to the camera feed, branching on which estimates the platform
    /// actually reports (each one is checked with HasValue):
    /// <list type="bullet">
    /// <item>Full estimate (ARCore Environmental HDR): main light direction, intensity and colour,
    /// and ambient spherical harmonics are used as reported.</item>
    /// <item>Brightness and colour only (the iPhone rear camera: ambient intensity and colour
    /// temperature; ARCore ambient-intensity mode: pixel intensity and colour correction): the
    /// ambient becomes an interior gradient (ceiling brighter than floor) scaled by the brightness
    /// and tinted by the colour, and the main light turns into a weakened light pointing down from
    /// above, in the same tint.</item>
    /// <item>Nothing: the neutral defaults from <see cref="ArRig"/> stay.</item>
    /// </list>
    /// Every value is smoothed so a flickering estimate never pulses the weapon's shading. The
    /// brightness also sets the reflection intensity of the generated interior cubemap and the
    /// weapon shader's grain (<see cref="RuntimeMaterials.DarknessId"/>), and the tint colours that
    /// cubemap (<see cref="RuntimeMaterials.ReflectionTintId"/>, DECISIONS 67) until AR environment
    /// probes of the real room, which carry its colour already, take over. Nothing here allocates per frame.
    /// <para>Colour spaces (DECISIONS 65): every tint is kept and smoothed in linear space, which is
    /// what the reported colours are and what the ambient harmonics need. Light.color is an sRGB
    /// value that URP converts to linear itself (lightsUseLinearIntensity), so the light gets the
    /// tint's .gamma; writing the linear tint there would square it (a 2700 K lamp turns orange-red).
    /// Reported direction and harmonics are in session space and are turned into world space by the
    /// XR origin's trackables rotation. RenderSettings and globals are written only when they change.</para>
    /// </summary>
    public sealed class ArLightEstimator : MonoBehaviour
    {
        private const float Smoothing = 6f;

        /// <summary>averageBrightness of a normally lit room (ARKit 1000 lm; ARCore pixel intensity about 0.5). Light level 1.</summary>
        public const float NominalBrightness = Roomfire.Core.LightMath.NominalBrightness;
        public const float MinLevel = Roomfire.Core.LightMath.MinLevel;
        public const float MaxLevel = Roomfire.Core.LightMath.MaxLevel;

        /// <summary>Main light intensity per unit light level when only brightness is known (weakened: it is a guess).</summary>
        public const float FallbackLightPerLevel = 0.6f;
        public const float FallbackLightMax = 1.2f;
        /// <summary>The guessed light: from above, tipped 20 degrees off vertical.</summary>
        public static readonly Quaternion FallbackLightRotation = Quaternion.Euler(70f, -30f, 0f);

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
        private float _targetIntensity = 1f;
        /// <summary>Linear tint of the room light, and its smoothed value. Light.color gets its .gamma.</summary>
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

        /// <summary>Average scene brightness 0..1 as AR Foundation reports it (0.5 is a normal room).</summary>
        public float Brightness { get; private set; } = NominalBrightness;

        /// <summary>Smoothed light level: 1 in a normally lit room, lower when darker.</summary>
        public float LightLevel => _level;

        /// <summary>Which branch the last frame took, for the debug overlay and device notes.</summary>
        public EstimateKind LastEstimate { get; private set; }

        public enum EstimateKind { None, BrightnessOnly, Full }

        public void Init(ARCameraManager cameraManager, Light mainLight)
        {
            _cameraManager = cameraManager;
            _light = mainLight;
            _targetRotation = mainLight.transform.rotation;
            _targetIntensity = mainLight.intensity;
            _targetColor = _colorLinear = mainLight.color.linear;
            _sh = RenderSettings.ambientProbe;
            if (isActiveAndEnabled) _cameraManager.frameReceived += OnFrame;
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

        /// <summary>Light level from AR Foundation's averageBrightness: 1 at <see cref="NominalBrightness"/>.</summary>
        public static float LevelFromBrightness(float brightness) => Roomfire.Core.LightMath.LevelFromBrightness(brightness);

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

        /// <summary>Scales a colour so its largest channel is 1: a pure tint that never brightens or darkens.</summary>
        public static Color NormalizedTint(Color c)
        {
            float r = c.r, g = c.g, b = c.b;
            Roomfire.Core.LightMath.NormalizeTint(ref r, ref g, ref b);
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

            bool hasBrightness = le.averageBrightness.HasValue;
            if (hasBrightness)
            {
                Brightness = le.averageBrightness.Value;
                _targetLevel = LevelFromBrightness(Brightness);
            }

            // Tint of the room light, when the platform reports one.
            bool hasTint = true;
            Color tint = Color.white;
            if (le.mainLightColor.HasValue) tint = NormalizedTint(le.mainLightColor.Value);
            else if (le.colorCorrection.HasValue) tint = NormalizedTint(le.colorCorrection.Value.linear);
            else if (le.averageColorTemperature.HasValue)
                tint = NormalizedTint(Mathf.CorrelatedColorTemperatureToRGB(le.averageColorTemperature.Value));
            else hasTint = false;
            if (hasTint) _targetColor = tint;

            bool full = le.mainLightDirection.HasValue && le.ambientSphericalHarmonics.HasValue;
            LastEstimate = full ? EstimateKind.Full : hasBrightness ? EstimateKind.BrightnessOnly : EstimateKind.None;

            // Reported direction and harmonics are in session space.
            bool rotated = _sessionSpace != null && Quaternion.Angle(_sessionSpace.rotation, Quaternion.identity) > 0.01f;
            Quaternion sessionToWorld = rotated ? _sessionSpace.rotation : Quaternion.identity;

            // Direction: reported, else a guessed light from above once we know anything about the room.
            if (le.mainLightDirection.HasValue)
                _targetRotation = Quaternion.LookRotation(sessionToWorld * le.mainLightDirection.Value);
            else if (hasBrightness)
                _targetRotation = FallbackLightRotation;

            // Intensity: reported main light, else weakened from the average brightness.
            if (le.mainLightIntensityLumens.HasValue)
                _targetIntensity = Mathf.Clamp(le.mainLightIntensityLumens.Value / 1000f, 0.15f, 2.5f);
            else if (hasBrightness)
                _targetIntensity = Mathf.Min(FallbackLightPerLevel * _targetLevel, FallbackLightMax);

            // Ambient: reported harmonics, else the interior gradient from brightness and tint.
            if (le.ambientSphericalHarmonics.HasValue)
            {
                _targetSh = rotated ? ToWorld(le.ambientSphericalHarmonics.Value, sessionToWorld) : le.ambientSphericalHarmonics.Value;
                _hasSh = true;
            }
            else if (hasBrightness)
            {
                _targetSh = InteriorAmbient(_targetColor, _targetLevel);
                _hasSh = true;
            }

            // Grain: darker room, more grain. On iOS ARKit also reports its own sensor noise level.
            float darkness = hasBrightness ? Mathf.Clamp01(1f - _targetLevel) : _targetDarkness;
            if (args.cameraGrainTexture != null) darkness = Mathf.Max(darkness, Mathf.Clamp01(args.noiseIntensity));
            _targetDarkness = darkness;
        }

        private void Update()
        {
            if (_light == null) return;
            float t = 1f - Mathf.Exp(-Smoothing * Time.deltaTime);
            _light.transform.rotation = Quaternion.Slerp(_light.transform.rotation, _targetRotation, t);
            _light.intensity = Mathf.Lerp(_light.intensity, _targetIntensity, t);
            _colorLinear = Color.Lerp(_colorLinear, _targetColor, t);
            _light.color = _colorLinear.gamma;

            _level = Mathf.Lerp(_level, _targetLevel, t);
            _darkness = Mathf.Lerp(_darkness, _targetDarkness, t);

            float reflection = Roomfire.Core.LightMath.ReflectionIntensity(_level);
            if (!(Mathf.Abs(reflection - _writtenReflection) <= 1e-3f))
            {
                RenderSettings.reflectionIntensity = reflection;
                _writtenReflection = reflection;
            }

            // Interior reflection colour: the tint at unit luminance, desaturated (LightMath.ReflectionTint), white once probes of the room exist.
            _probeShare = Mathf.Lerp(_probeShare, HasRoomProbe() ? 1f : 0f, t);
            float tr = _colorLinear.r, tg = _colorLinear.g, tb = _colorLinear.b;
            Roomfire.Core.LightMath.ReflectionTint(ref tr, ref tg, ref tb);
            var reflectionTint = new Vector4(Mathf.Lerp(tr, 1f, _probeShare), Mathf.Lerp(tg, 1f, _probeShare),
                                             Mathf.Lerp(tb, 1f, _probeShare), 1f);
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

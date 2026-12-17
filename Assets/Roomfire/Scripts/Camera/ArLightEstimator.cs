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
    /// weapon shader's grain (<see cref="RuntimeMaterials.DarknessId"/>). Nothing here allocates per frame.
    /// </summary>
    public sealed class ArLightEstimator : MonoBehaviour
    {
        private const float Smoothing = 6f;

        /// <summary>averageBrightness of a normally lit room (ARKit 1000 lm; ARCore pixel intensity about 0.5). Light level 1.</summary>
        public const float NominalBrightness = 0.5f;
        public const float MinLevel = 0.05f;
        public const float MaxLevel = 2f;

        /// <summary>Main light intensity per unit light level when only brightness is known (weakened: it is a guess).</summary>
        public const float FallbackLightPerLevel = 0.6f;
        public const float FallbackLightMax = 1.2f;
        /// <summary>The guessed light: from above, tipped 20 degrees off vertical.</summary>
        public static readonly Quaternion FallbackLightRotation = Quaternion.Euler(70f, -30f, 0f);

        /// <summary>Ambient irradiance at light level 1, neutral tint: facing the ceiling and facing the floor. Horizon is their mean.</summary>
        public const float AmbientUp = 0.50f;
        public const float AmbientDown = 0.20f;

        /// <summary>Reflection intensity of the custom interior cubemap = clamp(level, these).</summary>
        public const float MinReflection = 0.2f;
        public const float MaxReflection = 1.3f;

        private ARCameraManager _cameraManager;
        private Light _light;

        private Quaternion _targetRotation;
        private float _targetIntensity = 1f;
        private Color _targetColor = Color.white;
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
            _targetColor = mainLight.color;
            _sh = RenderSettings.ambientProbe;
            if (isActiveAndEnabled) _cameraManager.frameReceived += OnFrame;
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
        public static float LevelFromBrightness(float brightness) =>
            Mathf.Clamp(brightness / NominalBrightness, MinLevel, MaxLevel);

        /// <summary>
        /// Ambient probe for a room lit from above: irradiance tint x level x (AmbientUp facing up,
        /// AmbientDown facing down, linear in the normal's y between). Unity stores ambient SH
        /// premultiplied, so the shader evaluates coefficient 0 + coefficient 1 x n.y exactly.
        /// </summary>
        public static SphericalHarmonicsL2 InteriorAmbient(Color tint, float level)
        {
            var sh = new SphericalHarmonicsL2();
            float a = 0.5f * (AmbientUp + AmbientDown) * level;
            float b = 0.5f * (AmbientUp - AmbientDown) * level;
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
            float m = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            return m > 1e-4f ? new Color(c.r / m, c.g / m, c.b / m, 1f) : Color.white;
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

            // Direction: reported, else a guessed light from above once we know anything about the room.
            if (le.mainLightDirection.HasValue)
                _targetRotation = Quaternion.LookRotation(le.mainLightDirection.Value);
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
                _targetSh = le.ambientSphericalHarmonics.Value;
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
            _light.color = Color.Lerp(_light.color, _targetColor, t);

            _level = Mathf.Lerp(_level, _targetLevel, t);
            _darkness = Mathf.Lerp(_darkness, _targetDarkness, t);
            RenderSettings.reflectionIntensity = Mathf.Clamp(_level, MinReflection, MaxReflection);
            Shader.SetGlobalFloat(RuntimeMaterials.DarknessId, _darkness);

            if (_hasSh)
            {
                _sh = _sh * (1f - t) + _targetSh * t;
                RenderSettings.ambientMode = AmbientMode.Skybox;
                RenderSettings.ambientProbe = _sh;
            }
        }
    }
}

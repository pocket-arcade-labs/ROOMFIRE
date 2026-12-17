using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.ARFoundation;

namespace Roomfire.CameraRig
{
    /// <summary>
    /// Matches virtual lighting to the camera feed: main light direction, intensity and colour,
    /// and ambient spherical harmonics from AR light estimation. Values are smoothed so a
    /// flickering estimate never pulses the weapon's shading.
    /// </summary>
    public sealed class ArLightEstimator : MonoBehaviour
    {
        private const float Smoothing = 6f;

        private ARCameraManager _cameraManager;
        private Light _light;

        private Quaternion _targetRotation;
        private float _targetIntensity = 1f;
        private Color _targetColor = Color.white;
        private SphericalHarmonicsL2 _targetSh;
        private bool _hasSh;
        private float _brightness = 1f;

        /// <summary>Average scene brightness 0..1 (when the platform reports it). Used by HUD contrast and recording.</summary>
        public float Brightness => _brightness;

        public void Init(ARCameraManager cameraManager, Light mainLight)
        {
            _cameraManager = cameraManager;
            _light = mainLight;
            _targetRotation = mainLight.transform.rotation;
            _targetIntensity = mainLight.intensity;
            _targetColor = mainLight.color;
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

        private void OnFrame(ARCameraFrameEventArgs args)
        {
            var le = args.lightEstimation;
            if (le.mainLightDirection.HasValue)
                _targetRotation = Quaternion.LookRotation(le.mainLightDirection.Value);

            if (le.mainLightIntensityLumens.HasValue)
                _targetIntensity = Mathf.Clamp(le.mainLightIntensityLumens.Value / 1000f, 0.15f, 2.5f);
            else if (le.averageBrightness.HasValue)
                _targetIntensity = Mathf.Clamp(le.averageBrightness.Value * 2f, 0.15f, 2.5f);

            if (le.averageBrightness.HasValue) _brightness = le.averageBrightness.Value;

            if (le.mainLightColor.HasValue) _targetColor = le.mainLightColor.Value;
            else if (le.colorCorrection.HasValue)
            {
                var c = le.colorCorrection.Value;
                _targetColor = new Color(c.r, c.g, c.b, 1f);
            }
            else if (le.averageColorTemperature.HasValue)
                _targetColor = Mathf.CorrelatedColorTemperatureToRGB(le.averageColorTemperature.Value);

            if (le.ambientSphericalHarmonics.HasValue)
            {
                _targetSh = le.ambientSphericalHarmonics.Value;
                _hasSh = true;
            }
        }

        private void Update()
        {
            if (_light == null) return;
            float t = 1f - Mathf.Exp(-Smoothing * Time.deltaTime);
            _light.transform.rotation = Quaternion.Slerp(_light.transform.rotation, _targetRotation, t);
            _light.intensity = Mathf.Lerp(_light.intensity, _targetIntensity, t);
            _light.color = Color.Lerp(_light.color, _targetColor, t);
            if (_hasSh)
            {
                RenderSettings.ambientMode = AmbientMode.Skybox;
                RenderSettings.ambientProbe = _targetSh;
            }
        }
    }
}

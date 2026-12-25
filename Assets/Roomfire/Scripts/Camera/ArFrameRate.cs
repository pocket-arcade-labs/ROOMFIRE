using System;
using Roomfire.Core;
using Unity.Collections;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Roomfire.CameraRig
{
    /// <summary>
    /// The game's frame rate against the camera's (DECISIONS 101). ArRig turns the session's frame-rate
    /// matching off before the session starts, because with AR Foundation's default the session sets
    /// Application.targetFrameRate to the camera's rate every frame and blocks on the next camera frame:
    /// 30 on an ARCore phone with its default 30 fps configuration. Once the camera has sent a few frames
    /// this picks a configuration of at least the target rate where the camera offers one
    /// (<see cref="ArFrameRules.PickConfig"/>: same CPU image size first, which QR join and the body check
    /// read), then turns matching back on only if the camera keeps up with the target, so frames are
    /// paced on the camera without capping the game. It then stops listening; nothing runs per frame.
    /// </summary>
    public sealed class ArFrameRate : MonoBehaviour
    {
        /// <summary>Camera frames to wait before reading the configurations (the first ones can come before the provider settles).</summary>
        private const int SettleFrames = 3;

        private ARSession _session;
        private ARCameraManager _camera;
        private int _targetFps = 60;
        private int _cap;
        private int _frames;
        private int _phase; // 0 waiting, 1 switched and waiting for it to apply, 2 done
        private Action<ARCameraFrameEventArgs> _onFrame;

        /// <summary>The camera's frame rate once known (0 before).</summary>
        public int CameraFps { get; private set; }

        /// <summary>The camera configuration in use, as text for the telemetry export ("1920x1080@60"), and the one it had before a switch.</summary>
        public string Configuration { get; private set; } = "unknown";
        public string ConfigurationBefore { get; private set; } = "";

        /// <summary>Whether the session paces the game on the camera (ARSession.matchFrameRateRequested).</summary>
        public bool Matching => _session != null && _session.matchFrameRateRequested;

        /// <summary>
        /// Wires the session and camera. Call while the session is still inactive: matching goes off now,
        /// before the session starts its subsystem (ARSession applies the request on start).
        /// </summary>
        public void Init(ARSession session, ARCameraManager cameraManager, int targetFps)
        {
            _session = session;
            _camera = cameraManager;
            _targetFps = targetFps > 0 ? targetFps : 60;
            _session.matchFrameRateRequested = false;
            _onFrame = OnFrame;
            if (isActiveAndEnabled) _camera.frameReceived += _onFrame;
        }

        /// <summary>At most this many pictures a second, whatever the camera gives; 0 for no limit (<see cref="PictureLoad"/>).</summary>
        public void Cap(int fps)
        {
            if (_cap == fps) return;
            _cap = fps;
            if (_phase == 2) Decide();
            else Pace(0);
        }

        /// <summary>
        /// The session has stopped, and the game goes on at its own pace. The next one is asked anew: ARCore begins it with
        /// its default configuration.
        /// </summary>
        public void CameraStopped()
        {
            if (_phase == 2 && isActiveAndEnabled) _camera.frameReceived += _onFrame;
            _phase = _frames = 0;
            Configuration = "off";
            Pace(0);
        }

        private void OnEnable()
        {
            if (_camera != null && _phase < 2) _camera.frameReceived += _onFrame;
        }

        private void OnDisable()
        {
            if (_camera != null) _camera.frameReceived -= _onFrame;
        }

        private static string Describe(XRCameraConfiguration c) =>
            c.width + "x" + c.height + "@" + (c.framerate.HasValue ? c.framerate.Value.ToString() : "?");

        private void OnFrame(ARCameraFrameEventArgs args)
        {
            if (_phase >= 2) return;
            _frames++;
            if (_frames < SettleFrames) return;

            if (_phase == 0)
            {
                _phase = TrySwitch() ? 1 : 2;
                _frames = 0;
                if (_phase == 1) return; // let the new configuration apply before reading its rate
            }
            else if (_frames < SettleFrames)
            {
                return;
            }

            _phase = 2;
            _camera.frameReceived -= _onFrame;
            Decide();
        }

        /// <summary>Switches to a faster camera configuration if the camera has one; true if it did.</summary>
        private bool TrySwitch()
        {
            var descriptor = _camera.descriptor;
            if (descriptor == null || !descriptor.supportsCameraConfigurations) return false;
            XRCameraConfiguration? current = null;
            try { current = _camera.currentConfiguration; }
            catch (Exception e) { Debug.LogWarning("[ROOMFIRE] Camera configuration unreadable: " + e.Message); }
            if (!current.HasValue) return false;
            Configuration = Describe(current.Value);

            using (var configs = _camera.GetConfigurations(Allocator.Temp))
            {
                int n = configs.Length;
                if (n == 0) return false;
                var w = new int[n];
                var h = new int[n];
                var fps = new int[n];
                int currentIndex = -1;
                for (int i = 0; i < n; i++)
                {
                    var c = configs[i];
                    w[i] = c.width;
                    h[i] = c.height;
                    fps[i] = c.framerate ?? 0;
                    if (currentIndex < 0 && c == current.Value) currentIndex = i;
                }
                if (currentIndex < 0) return false;
                int pick = ArFrameRules.PickConfig(w, h, fps, currentIndex, _targetFps);
                if (pick < 0) return false;
                try
                {
                    _camera.currentConfiguration = configs[pick];
                    ConfigurationBefore = Configuration;
                    Configuration = Describe(configs[pick]);
                    Debug.Log("[ROOMFIRE] Camera configuration " + ConfigurationBefore + " -> " + Configuration);
                    return true;
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ROOMFIRE] Camera configuration " + Describe(configs[pick]) + " refused: " + e.Message);
                    return false;
                }
            }
        }

        private void Decide()
        {
            int fps = 0;
            try
            {
                var current = _camera.currentConfiguration;
                if (current.HasValue)
                {
                    Configuration = Describe(current.Value);
                    fps = current.Value.framerate ?? 0;
                }
            }
            catch (Exception) { /* not readable: fall back to the session's rate */ }
            if (fps <= 0 && _session.frameRate.HasValue) fps = _session.frameRate.Value;
            Pace(fps);
        }

        /// <param name="fps">The camera's pictures a second, or 0 where there is none.</param>
        private void Pace(int fps)
        {
            CameraFps = fps;
            int target = _cap > 0 && _cap < _targetFps ? _cap : _targetFps;
            // Matched, the game runs as fast as the camera: too fast where fewer pictures were asked for.
            bool match = ArFrameRules.MatchCameraRate(fps, target) && (target == _targetFps || fps == target);
            _session.matchFrameRateRequested = match;
            if (!match)
            {
                Application.targetFrameRate = target;
                QualitySettings.vSyncCount = 0;
            }
            Debug.Log("[ROOMFIRE] Camera " + Configuration + ", camera " + fps + " fps, target " + target +
                      " fps, matching " + (match ? "on" : "off"));
            // Matching, the game runs at the camera's rate; otherwise at the target. Either must divide the
            // display's refresh rate or Unity rounds it down (60 on a 90 Hz panel ran at 45).
            DisplayRefresh.Request(match ? fps : target);
        }
    }
}

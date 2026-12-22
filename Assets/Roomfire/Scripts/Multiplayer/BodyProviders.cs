using Roomfire.CameraRig;
using Roomfire.Core;
using Unity.Collections;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// Looks up a viewport point in a camera-space body mask, for the camera image scaled to fill
    /// the screen (centre crop), in either landscape side (BodyMaskMap does the mapping).
    /// </summary>
    public static class BodyMask
    {
        /// <summary>The current screen orientation in the engine-free form.</summary>
        public static DisplayTurn Display
        {
            get
            {
                switch (Screen.orientation)
                {
                    case ScreenOrientation.Portrait: return DisplayTurn.Portrait;
                    case ScreenOrientation.PortraitUpsideDown: return DisplayTurn.PortraitUpsideDown;
                    case ScreenOrientation.LandscapeRight: return DisplayTurn.LandscapeRight;
                    default: return DisplayTurn.LandscapeLeft;
                }
            }
        }

        /// <summary>
        /// Is any mask value within ~2% of the screen around <paramref name="vp"/> at or above
        /// <paramref name="threshold"/>? <paramref name="turnCw"/>: the clockwise turn that makes
        /// the mask upright on the screen (BodyMaskMap.StencilTurn for ARKit; 0 for ML Kit's upright mask).
        /// </summary>
        public static bool Hit(byte[] mask, int w, int h, int turnCw, Vector2 vp, byte threshold)
        {
            if (mask == null || w <= 0 || h <= 0) return false;
            float screenAspect = (float)Mathf.Max(1, Screen.width) / Mathf.Max(1, Screen.height);
            const float r = 0.02f;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (!BodyMaskMap.Pixel(w, h, turnCw, screenAspect, vp.x + dx * r, vp.y + dy * r, out int px, out int py)) continue;
                if (mask[py * w + px] >= threshold) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// iOS: ARKit people segmentation (A12 and newer). The stencil is read on the CPU only when a
    /// shot needs it, at most once per frame.
    /// </summary>
    public sealed class HumanStencilBodyCheck : IBodyCheck
    {
        private readonly AROcclusionManager _occlusion;
        private byte[] _mask = new byte[0];
        private int _w, _h, _frame = -1;

        public HumanStencilBodyCheck(AROcclusionManager occlusion) { _occlusion = occlusion; }

        /// <summary>The phone supports people segmentation (the manager runs only in the modes that ask, BodyCheckSetup).</summary>
        public bool Available => _occlusion != null && _occlusion.enabled &&
            (_occlusion.currentHumanStencilMode != HumanSegmentationStencilMode.Disabled ||
             (_occlusion.descriptor != null && _occlusion.descriptor.humanSegmentationStencilImageSupported == Supported.Supported));

        public bool BodyAt(Vector2 vp)
        {
            if (!Available) return false;
            if (_frame != Time.frameCount)
            {
                _frame = Time.frameCount;
                _w = _h = 0;
                if (!_occlusion.TryAcquireHumanStencilCpuImage(out XRCpuImage image)) return false;
                using (image)
                {
                    var plane = image.GetPlane(0);
                    _w = image.width; _h = image.height;
                    if (_mask.Length != _w * _h) _mask = new byte[_w * _h];
                    Copy(plane.data, plane.rowStride, plane.pixelStride, _w, _h, _mask);
                }
            }
            return BodyMask.Hit(_mask, _w, _h, BodyMaskMap.StencilTurn(BodyMask.Display), vp, 128);
        }

        private static void Copy(NativeArray<byte> src, int rowStride, int pixelStride, int w, int h, byte[] dst)
        {
            for (int y = 0; y < h; y++)
            {
                int row = y * rowStride;
                for (int x = 0; x < w; x++) dst[y * w + x] = src[row + x * pixelStride];
            }
        }
    }

    /// <summary>
    /// Android: ML Kit selfie segmentation on a quarter-size luminance frame, five times a second,
    /// in the RoomfireBody Android library. Shots use the latest mask (at most 200 ms old).
    /// </summary>
    public sealed class SegmenterBodyCheck : IBodyCheck
    {
        private const float Interval = 0.2f;
        private const float MaxMaskAge = 0.5f;
        private const string JavaClass = "com.pocketarcade.roomfire.BodySegmenter";
        /// <summary>Back camera mounting, degrees clockwise from the natural portrait (Camera2 SENSOR_ORIENTATION), read once; 90 until read.</summary>
        private readonly int _backSensorOrientation = 90;

        private readonly ARCameraManager _camera;
        private readonly AndroidJavaClass _java;
        private byte[] _luma = new byte[0];
        private sbyte[] _send = new sbyte[0];
        private byte[] _mask = new byte[0];
        private int _w, _h;
        private long _stamp = -1;
        private float _next, _maskAt = -10f;
        private int _frame = -1;
        private bool _available;

        public SegmenterBodyCheck(ARCameraManager camera)
        {
            _camera = camera;
            try
            {
                _java = new AndroidJavaClass(JavaClass);
                _available = _java.CallStatic<bool>("available");
                if (_available)
                {
                    using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                    using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                        _backSensorOrientation = _java.CallStatic<int>("backSensorOrientation", activity);
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[ROOMFIRE] Body segmentation unavailable: " + e.Message);
                _available = false;
            }
        }

        public bool Available => _available;

        /// <summary>Feeds a frame to the segmenter when one is due. Call once per frame during a match.</summary>
        public void Tick()
        {
            if (!_available || _camera == null || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Interval;
            if (!_camera.TryAcquireLatestCpuImage(out XRCpuImage image)) return;
            int w, h;
            using (image)
            {
                if (image.planeCount < 1) return;
                var plane = image.GetPlane(0);
                w = (image.width / 2) & ~1; h = (image.height / 2) & ~1;
                if (_luma.Length != w * h) { _luma = new byte[w * h]; _send = new sbyte[w * h]; }
                QrScanner.Downsample(plane.data, plane.rowStride, plane.pixelStride, w, h, _luma);
            }
            System.Buffer.BlockCopy(_luma, 0, _send, 0, _luma.Length);
            // The back camera's sensor is mounted 90 degrees from the phone's natural portrait on
            // nearly every phone (270 on a few, read from Camera2 above); less the display's turn that is 0 in LandscapeLeft and 180 in
            // LandscapeRight, so ML Kit sees the people upright and returns an upright mask.
            _java.CallStatic<bool>("submit", _send, w, h, BodyMaskMap.SensorRotation(_backSensorOrientation, BodyMask.Display));
        }

        public bool BodyAt(Vector2 vp)
        {
            if (!_available) return false;
            if (_frame != Time.frameCount) Fetch(); // once a frame however many marks and pellets ask
            if (_w <= 0 || Time.unscaledTime - _maskAt > MaxMaskAge) return false;
            return BodyMask.Hit(_mask, _w, _h, 0, vp, 128);
        }

        private void Fetch()
        {
            _frame = Time.frameCount;
            long stamp = _java.CallStatic<long>("stamp");
            if (stamp != _stamp)
            {
                _stamp = stamp;
                int dims = _java.CallStatic<int>("dims");
                var data = _java.CallStatic<sbyte[]>("latest");
                _w = dims >> 16; _h = dims & 0xFFFF;
                if (data == null || data.Length < _w * _h) { _w = _h = 0; return; }
                if (_mask.Length != data.Length) _mask = new byte[data.Length];
                System.Buffer.BlockCopy(data, 0, _mask, 0, data.Length);
                _maskAt = Time.unscaledTime;
            }
        }
    }

    /// <summary>Picks the body check for this phone. Call once the AR rig exists.</summary>
    public static class BodyCheckSetup
    {
        private static AROcclusionManager _occlusion;
        private static bool _on;

        /// <summary>People are recognised now: the phone can, and the mode that is open asked for it.</summary>
        public static bool Running => _on && BodyCheck.Current.Available;

        /// <summary>
        /// Segmentation costs GPU and battery, so it runs only in a mode that needs it: multiplayer (hits),
        /// Cam Mode (no marks on people) and, where the AR session does it, Defend the Room.
        /// </summary>
        public static void SetActive(bool on)
        {
            _on = on;
            if (_occlusion != null) _occlusion.enabled = on;
        }

        public static void Install(ArRig rig)
        {
            if (!rig.IsAr || rig.CameraManager == null) return;
#if UNITY_IOS
            var occlusion = rig.CameraManager.gameObject.AddComponent<AROcclusionManager>();
            occlusion.requestedHumanStencilMode = HumanSegmentationStencilMode.Fastest;
            occlusion.requestedHumanDepthMode = HumanSegmentationDepthMode.Disabled;
            occlusion.requestedEnvironmentDepthMode = EnvironmentDepthMode.Disabled;
            // Used for hit confirmation only; drawing people over the weapon is not wanted here.
            occlusion.requestedOcclusionPreferenceMode = OcclusionPreferenceMode.NoOcclusion;
            occlusion.enabled = false;
            _occlusion = occlusion;
            BodyCheck.Current = new HumanStencilBodyCheck(occlusion);
#elif UNITY_ANDROID
            BodyCheck.Current = new SegmenterBodyCheck(rig.CameraManager);
#endif
        }

        /// <summary>Per-frame hook for providers that sample the camera on their own schedule.</summary>
        public static void Tick()
        {
            if (_on && BodyCheck.Current is SegmenterBodyCheck s) s.Tick();
        }
    }
}

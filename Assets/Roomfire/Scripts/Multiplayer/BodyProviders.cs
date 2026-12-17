using Roomfire.CameraRig;
using Unity.Collections;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// Maps a screen viewport point into a camera-space mask, for a portrait app showing the
    /// camera image scaled to fill the screen (centre crop). Masks are body shapes only.
    /// </summary>
    public static class BodyMask
    {
        /// <summary>
        /// Is any mask value within ~2% of the screen around <paramref name="vp"/> at or above <paramref name="threshold"/>?
        /// <paramref name="landscape"/>: the mask is in the sensor's landscape orientation (ARKit);
        /// otherwise it is upright portrait (ML Kit with rotation applied).
        /// </summary>
        public static bool Hit(byte[] mask, int w, int h, bool landscape, Vector2 vp, byte threshold)
        {
            if (mask == null || w <= 0 || h <= 0) return false;
            float screenAspect = (float)Mathf.Max(1, Screen.width) / Mathf.Max(1, Screen.height); // < 1 in portrait
            // The upright image's width / height.
            float imageAspect = landscape ? (float)h / w : (float)w / h;
            float fracX = 1f, fracY = 1f;
            if (screenAspect < imageAspect) fracX = screenAspect / imageAspect; // image wider: sides cropped
            else fracY = imageAspect / screenAspect;                          // image taller: top/bottom cropped

            const float r = 0.02f;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                // Upright image coordinates, origin top-left, 0..1.
                float ux = 0.5f + (vp.x + dx * r - 0.5f) * fracX;
                float uy = 0.5f + (0.5f - (vp.y + dy * r)) * fracY;
                if (ux < 0f || ux > 1f || uy < 0f || uy > 1f) continue;
                int px, py;
                if (landscape)
                {
                    // Portrait is the sensor image turned 90 degrees clockwise: upright x runs
                    // against sensor y, upright y runs along sensor x.
                    px = Mathf.Clamp((int)(uy * w), 0, w - 1);
                    py = Mathf.Clamp((int)((1f - ux) * h), 0, h - 1);
                }
                else
                {
                    px = Mathf.Clamp((int)(ux * w), 0, w - 1);
                    py = Mathf.Clamp((int)(uy * h), 0, h - 1);
                }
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

        /// <summary>The phone supports people segmentation (the manager runs only during multiplayer).</summary>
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
            return BodyMask.Hit(_mask, _w, _h, true, vp, 128);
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

        private readonly ARCameraManager _camera;
        private readonly AndroidJavaClass _java;
        private byte[] _luma = new byte[0];
        private sbyte[] _send = new sbyte[0];
        private byte[] _mask = new byte[0];
        private int _w, _h;
        private long _stamp = -1;
        private float _next, _maskAt = -10f;
        private bool _available;

        public SegmenterBodyCheck(ARCameraManager camera)
        {
            _camera = camera;
            try
            {
                _java = new AndroidJavaClass(JavaClass);
                _available = _java.CallStatic<bool>("available");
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
            // Back camera on portrait phones: the sensor is mounted 90 degrees from upright.
            _java.CallStatic<bool>("submit", _send, w, h, 90);
        }

        public bool BodyAt(Vector2 vp)
        {
            if (!_available) return false;
            long stamp = _java.CallStatic<long>("stamp");
            if (stamp != _stamp)
            {
                _stamp = stamp;
                int dims = _java.CallStatic<int>("dims");
                var data = _java.CallStatic<sbyte[]>("latest");
                _w = dims >> 16; _h = dims & 0xFFFF;
                if (data == null || data.Length < _w * _h) { _w = _h = 0; return false; }
                if (_mask.Length != data.Length) _mask = new byte[data.Length];
                System.Buffer.BlockCopy(data, 0, _mask, 0, data.Length);
                _maskAt = Time.unscaledTime;
            }
            if (Time.unscaledTime - _maskAt > MaxMaskAge) return false;
            return BodyMask.Hit(_mask, _w, _h, false, vp, 128);
        }
    }

    /// <summary>Picks the body check for this phone. Call once the AR rig exists.</summary>
    public static class BodyCheckSetup
    {
        private static AROcclusionManager _occlusion;

        /// <summary>Segmentation costs GPU and battery, so it runs only while multiplayer is open.</summary>
        public static void SetActive(bool on)
        {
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
            if (BodyCheck.Current is SegmenterBodyCheck s) s.Tick();
        }
    }
}

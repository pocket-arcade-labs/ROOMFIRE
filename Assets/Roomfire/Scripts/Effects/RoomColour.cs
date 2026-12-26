using Roomfire.CameraRig;
using Roomfire.Core;
using Unity.Collections;
using UnityEngine;
using UnityEngine.XR.ARSubsystems;

namespace Roomfire.Effects
{
    /// <summary>
    /// What the camera sees, small: the colour at the middle of the picture (the wall about to be hit) and
    /// how bright something white is in this light. Bullet marks, dust and chips take their colours from it,
    /// so they belong to the wall they come off. Read at most <see cref="Every"/> while shots land, from a
    /// 64 x 48 conversion of the camera image (<see cref="SeenLight"/>), or what the browser version's page has seen
    /// last; all values are linear light, as the frame buffer holds them.
    /// </summary>
    public sealed class RoomColour
    {
        private const float Every = 0.15f;
        private const int Width = 64, Height = 48;

        private readonly ArRig _rig;
        private readonly SeenLight _seen = new SeenLight();
        private readonly byte[] _px = new byte[Width * Height * 4];
        private float _next;

        /// <summary>The surface at the middle of the picture.</summary>
        public Vector3 Centre { get; private set; } = new Vector3(0.38f, 0.37f, 0.35f);
        /// <summary>A white wall in this light.</summary>
        public float White { get; private set; } = 0.62f;

        public RoomColour(ArRig rig) { _rig = rig; }

        /// <summary>For rooms without a camera picture (the editor's and the tests').</summary>
        public void Set(Color linear, float white)
        {
            Centre = new Vector3(linear.r, linear.g, linear.b);
            White = white;
        }

        public void Refresh()
        {
            if (_rig != null && _rig.OnPage) Take(_rig.Page.Seen);
            if (_rig == null || !_rig.IsAr || !_rig.SessionStarted || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Every;
            var camera = _rig.CameraManager;
            if (camera == null || !camera.TryAcquireLatestCpuImage(out XRCpuImage image)) return;
            using (image)
            {
                if (image.width < Width || image.height < Height || !image.FormatSupported(TextureFormat.RGBA32)) return;
                var size = new XRCpuImage.ConversionParams(image, TextureFormat.RGBA32) { outputDimensions = new Vector2Int(Width, Height) };
                using (var px = new NativeArray<byte>(image.GetConvertedDataSize(size), Allocator.Temp, NativeArrayOptions.UninitializedMemory))
                {
                    image.Convert(size, px);
                    NativeArray<byte>.Copy(px, _px, _px.Length);
                    _seen.Read(_px, Width, Height);
                    Take(_seen);
                }
            }
        }

        private void Take(SeenLight seen) => Set(new Color(seen.CentreR, seen.CentreG, seen.CentreB), seen.White);

        public static float Luminance(Vector3 c) => c.x * 0.2126f + c.y * 0.7152f + c.z * 0.0722f;
    }
}

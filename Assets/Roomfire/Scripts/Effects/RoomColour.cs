using Roomfire.CameraRig;
using Unity.Collections;
using UnityEngine;
using UnityEngine.XR.ARSubsystems;

namespace Roomfire.Effects
{
    /// <summary>
    /// What the camera sees, small: the colour at the middle of the picture (the wall about to be hit) and
    /// how bright something white is in this light. Bullet marks, dust and chips take their colours from it,
    /// so they belong to the wall they come off. Read at most <see cref="Every"/> while shots land, from a
    /// 64 x 48 conversion of the camera image; all values are linear light, as the frame buffer holds them.
    /// </summary>
    public sealed class RoomColour
    {
        private const float Every = 0.15f;
        private const int Width = 64, Height = 48;

        private readonly ArRig _rig;
        private readonly float[] _grey = new float[Width * Height];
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
                    Read(px);
                }
            }
        }

        private void Read(NativeArray<byte> px)
        {
            Vector3 middle = Vector3.zero;
            int n = 0;
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int i = (y * Width + x) * 4;
                var c = new Vector3(Linear(px[i]), Linear(px[i + 1]), Linear(px[i + 2]));
                _grey[y * Width + x] = Luminance(c);
                if (Mathf.Abs(x - Width / 2) > 2 || Mathf.Abs(y - Height / 2) > 2) continue;
                middle += c;
                n++;
            }
            Centre = middle / n;
            // The brightest things that are not lamps or windows.
            System.Array.Sort(_grey);
            White = Mathf.Clamp(_grey[(int)(_grey.Length * 0.93f)] * 1.05f, 0.06f, 0.85f);
        }

        public static float Luminance(Vector3 c) => c.x * 0.2126f + c.y * 0.7152f + c.z * 0.0722f;

        private static float Linear(byte b)
        {
            float c = b / 255f;
            return c <= 0.04045f ? c / 12.92f : Mathf.Pow((c + 0.055f) / 1.055f, 2.4f);
        }
    }
}

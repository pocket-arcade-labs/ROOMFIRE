using System;
using Unity.Collections;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// The camera's latest picture as brightness values, the top row first, for reading codes. A large one (an iPhone
    /// gives 1920x1440) comes at half its size; an Android phone's 640x480 comes whole, it has no detail to spare.
    /// Nothing is stored or sent.
    /// </summary>
    internal static class CameraLuma
    {
        private const int Enough = 1000; // pixels across

        public static bool TryGet(ARCameraManager camera, ref byte[] luma, out int w, out int h)
        {
            w = h = 0;
            if (camera == null || !camera.TryAcquireLatestCpuImage(out XRCpuImage image)) return false;
            using (image)
            {
                if (image.planeCount < 1) return false;
                var plane = image.GetPlane(0); // Y (luminance) on both ARKit and ARCore
                bool half = image.width > Enough;
                w = half ? image.width / 2 : image.width;
                h = half ? image.height / 2 : image.height;
                if (luma.Length != w * h) luma = new byte[w * h];
                if (half) Halve(plane.data, plane.rowStride, plane.pixelStride, w, h, luma);
                else Copy(plane.data, plane.rowStride, plane.pixelStride, w, h, luma);
            }
            return true;
        }

        /// <summary>Four pixels to one; <paramref name="w"/> and <paramref name="h"/> are the small picture's.</summary>
        public static void Halve(NativeArray<byte> src, int rowStride, int pixelStride, int w, int h, byte[] dst)
        {
            for (int y = 0; y < h; y++)
            {
                int r0 = 2 * y * rowStride, r1 = r0 + rowStride;
                for (int x = 0; x < w; x++)
                {
                    int c = 2 * x * pixelStride;
                    dst[y * w + x] = (byte)((src[r0 + c] + src[r0 + c + pixelStride] + src[r1 + c] + src[r1 + c + pixelStride]) >> 2);
                }
            }
        }

        public static void Copy(NativeArray<byte> src, int rowStride, int pixelStride, int w, int h, byte[] dst)
        {
            for (int y = 0; y < h; y++)
            {
                int row = y * rowStride;
                if (pixelStride == 1) { NativeArray<byte>.Copy(src, row, dst, y * w, w); continue; }
                for (int x = 0; x < w; x++) dst[y * w + x] = src[row + x * pixelStride];
            }
        }
    }
}

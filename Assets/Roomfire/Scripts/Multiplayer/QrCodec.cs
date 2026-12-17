using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// QR codes for joining (spec §5.1): the host renders its join link, clients read it from the
    /// AR camera's luminance plane. Decoding runs on a worker thread at a few frames per second on
    /// a half-resolution copy, so the camera view never hitches. Nothing is stored or sent.
    /// </summary>
    public static class QrCodec
    {
        /// <summary>Black-on-white QR texture, <paramref name="moduleSize"/> px per module, 2-module quiet zone.</summary>
        public static Texture2D Encode(string text, int moduleSize = 12)
        {
            var hints = new Dictionary<EncodeHintType, object> { { EncodeHintType.MARGIN, 2 }, { EncodeHintType.ERROR_CORRECTION, ZXing.QrCode.Internal.ErrorCorrectionLevel.M } };
            BitMatrix m = new QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, 0, 0, hints);
            int w = m.Width * moduleSize, h = m.Height * moduleSize;
            var px = new Color32[w * h];
            var black = new Color32(14, 15, 16, 255);
            var white = new Color32(255, 255, 255, 255);
            for (int y = 0; y < h; y++)
            {
                int my = m.Height - 1 - y / moduleSize; // texture row 0 is the bottom
                for (int x = 0; x < w; x++) px[y * w + x] = m[x / moduleSize, my] ? black : white;
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "JoinQr", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }
    }

    /// <summary>Scans camera frames for a ROOMFIRE join link. Call <see cref="Tick"/> every frame while scanning.</summary>
    public sealed class QrScanner
    {
        private const float Interval = 0.2f;
        private readonly ARCameraManager _camera;
        private readonly QRCodeReader _reader = new QRCodeReader();
        private readonly Dictionary<DecodeHintType, object> _hints = new Dictionary<DecodeHintType, object> { { DecodeHintType.TRY_HARDER, true } };
        private byte[] _luma = Array.Empty<byte>();
        private Task<string> _task;
        private float _next;

        public QrScanner(ARCameraManager camera) { _camera = camera; }

        /// <summary>Returns a decoded text when one is found this frame, else null.</summary>
        public string Tick()
        {
            if (_task != null)
            {
                if (!_task.IsCompleted) return null;
                string found = _task.Status == TaskStatus.RanToCompletion ? _task.Result : null;
                _task = null;
                if (found != null) return found;
            }
            if (_camera == null || Time.unscaledTime < _next) return null;
            _next = Time.unscaledTime + Interval;
            if (!_camera.TryAcquireLatestCpuImage(out XRCpuImage image)) return null;
            int w, h;
            using (image)
            {
                if (image.planeCount < 1) return null;
                var plane = image.GetPlane(0); // Y (luminance) on both ARKit and ARCore
                w = image.width / 2; h = image.height / 2;
                if (_luma.Length != w * h) _luma = new byte[w * h];
                Downsample(plane.data, plane.rowStride, plane.pixelStride, w, h, _luma);
            }
            var luma = _luma;
            _task = Task.Run(() => Decode(luma, w, h));
            return null;
        }

        internal static void Downsample(NativeArray<byte> src, int rowStride, int pixelStride, int w, int h, byte[] dst)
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

        private string Decode(byte[] luma, int w, int h)
        {
            try
            {
                var source = new PlanarYUVLuminanceSource(luma, w, h, 0, 0, w, h, false);
                var result = _reader.decode(new BinaryBitmap(new HybridBinarizer(source)), _hints);
                return result?.Text;
            }
            catch (ReaderException) { return null; }
        }
    }
}

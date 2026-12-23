using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// QR codes for joining (spec §5.1): the host shows its room, clients read it from the AR camera's
    /// luminance plane (<see cref="CameraLuma"/>). Decoding runs on a worker thread at a few frames per
    /// second, so the camera view never hitches. Nothing is stored or sent.
    /// </summary>
    public static class QrCodec
    {
        /// <summary>Black-on-white QR texture, 12 px per module, with a white edge of <paramref name="quiet"/> modules (none on a white page).</summary>
        public static Texture2D Encode(string text, int quiet = 2)
        {
            const int moduleSize = 12;
            var hints = new Dictionary<EncodeHintType, object> { { EncodeHintType.MARGIN, quiet }, { EncodeHintType.ERROR_CORRECTION, ZXing.QrCode.Internal.ErrorCorrectionLevel.M } };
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

    /// <summary>Scans camera frames for a QR code. Call <see cref="Tick"/> every frame while scanning.</summary>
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
            if (!CameraLuma.TryGet(_camera, ref _luma, out int w, out int h)) return null;
            var luma = _luma;
            _task = Task.Run(() => Decode(luma, w, h));
            return null;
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

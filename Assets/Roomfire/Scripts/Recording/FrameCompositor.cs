using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Roomfire.Recording
{
    /// <summary>
    /// GPU half of the recorder: grabs the finished frame, crops it to 9:16, burns in the watermark
    /// (the only path to an exported frame, so it cannot be skipped), converts to NV12 and reads it back
    /// asynchronously into a small pool of persistent buffers. Nothing here allocates per frame.
    /// </summary>
    public sealed class FrameCompositor : IDisposable
    {
        public const int MaxInFlight = 3;

        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int WatermarkId = Shader.PropertyToID("_Watermark");
        private static readonly int CropId = Shader.PropertyToID("_CropScaleOffset");
        private static readonly int WatermarkRectId = Shader.PropertyToID("_WatermarkRect");
        private static readonly int WatermarkAlphaId = Shader.PropertyToID("_WatermarkAlpha");
        private static readonly int FlipId = Shader.PropertyToID("_SourceFlipY");
        private static readonly int OutSizeId = Shader.PropertyToID("_OutSize");

        private readonly Material _material;
        private readonly RenderTexture _rgba;
        private readonly RenderTexture _nv12;
        private RenderTexture _screen;
        private Texture2D _watermark;
        private readonly NativeArray<byte>[] _buffers = new NativeArray<byte>[MaxInFlight];
        private readonly long[] _pts = new long[MaxInFlight];
        private readonly Action<AsyncGPUReadbackRequest> _onReadback;
        private int _head;     // next buffer to request into
        private int _inFlight; // requests not yet completed
        private WatermarkLayout _layout;

        public int Width { get; }
        public int Height { get; }
        public int DroppedFrames { get; private set; }

        /// <summary>Called on the main thread with a ready NV12 frame; the buffer is valid only during the call.</summary>
        public event Action<NativeArray<byte>, long> FrameReady;

        public FrameCompositor(int width, int height, WatermarkLayout layout)
        {
            Width = width & ~1;
            Height = height & ~1;
            var shader = Resources.Load<Shader>("Shaders/ClipComposite");
            if (shader == null) throw new InvalidOperationException("Shaders/ClipComposite is missing from Resources.");
            _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            _rgba = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = "ClipRgba", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
            };
            _rgba.Create();
            _nv12 = new RenderTexture(Width, Height * 3 / 2, 0, RenderTextureFormat.R8, RenderTextureReadWrite.Linear)
            {
                name = "ClipNv12", filterMode = FilterMode.Point,
            };
            _nv12.Create();
            int bytes = Width * Height * 3 / 2;
            for (int i = 0; i < MaxInFlight; i++)
                _buffers[i] = new NativeArray<byte>(bytes, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _onReadback = OnReadback;
            SetWatermark(layout);
        }

        public void SetWatermark(WatermarkLayout layout)
        {
            _layout = WatermarkLayout.Resolve(layout, Entitlements.IsPro);
            float frameAspect = (float)Height / Width;
            int px = Mathf.RoundToInt(_layout.Width * Width);
            if (_watermark == null || _watermark.width != px)
            {
                if (_watermark != null) UnityEngine.Object.Destroy(_watermark);
                _watermark = LogoRasterizer.Render(px);
            }
            // The rasterised texture includes padding for the keyline, so lay out with its real aspect.
            var rect = _layout.Rect((float)_watermark.height / _watermark.width, frameAspect);
            _material.SetTexture(WatermarkId, _watermark);
            _material.SetVector(WatermarkRectId, rect);
            _material.SetFloat(WatermarkAlphaId, WatermarkLayout.Opacity);
        }

        /// <summary>Must be called after the frame has been rendered (end of frame).</summary>
        public void Capture(long ptsMicros)
        {
            if (_inFlight >= MaxInFlight)
            {
                DroppedFrames++;
                return;
            }
            int sw = UnityEngine.Screen.width, sh = UnityEngine.Screen.height;
            if (_screen == null || _screen.width != sw || _screen.height != sh)
            {
                if (_screen != null) _screen.Release();
                _screen = new RenderTexture(sw, sh, 0, RenderTextureFormat.ARGB32) { name = "ClipScreen" };
                _screen.Create();
            }
            ScreenCapture.CaptureScreenshotIntoRenderTexture(_screen);

            // Centre-crop the screen to the output aspect.
            float srcAspect = (float)sw / sh, dstAspect = (float)Width / Height;
            Vector4 crop = srcAspect > dstAspect
                ? new Vector4(dstAspect / srcAspect, 1f, (1f - dstAspect / srcAspect) * 0.5f, 0f)
                : new Vector4(1f, srcAspect / dstAspect, 0f, (1f - srcAspect / dstAspect) * 0.5f);
            _material.SetVector(CropId, crop);
            _material.SetFloat(FlipId, SystemInfo.graphicsUVStartsAtTop ? 1f : 0f);
            _material.SetVector(OutSizeId, new Vector4(Width, Height, 1f / Width, 1f / Height));
            Graphics.Blit(_screen, _rgba, _material, 0);
            Graphics.Blit(_rgba, _nv12, _material, 1);

            int slot = _head;
            _head = (_head + 1) % MaxInFlight;
            _inFlight++;
            _pts[slot] = ptsMicros;
            var buffer = _buffers[slot];
            AsyncGPUReadback.RequestIntoNativeArray(ref buffer, _nv12, 0, _onReadback);
        }

        private void OnReadback(AsyncGPUReadbackRequest req)
        {
            // Requests complete in submission order, so the oldest slot is the one finishing.
            int slot = ((_head - _inFlight) % MaxInFlight + MaxInFlight) % MaxInFlight;
            _inFlight--;
            if (req.hasError)
            {
                DroppedFrames++;
                return;
            }
            FrameReady?.Invoke(_buffers[slot], _pts[slot]);
        }

        /// <summary>Blocks until queued readbacks are delivered (used when a recording stops).</summary>
        public void Flush() => AsyncGPUReadback.WaitAllRequests();

        public void Dispose()
        {
            AsyncGPUReadback.WaitAllRequests();
            for (int i = 0; i < MaxInFlight; i++)
                if (_buffers[i].IsCreated) _buffers[i].Dispose();
            if (_screen != null) _screen.Release();
            _rgba.Release();
            _nv12.Release();
            UnityEngine.Object.Destroy(_material);
            if (_watermark != null) UnityEngine.Object.Destroy(_watermark);
        }
    }
}

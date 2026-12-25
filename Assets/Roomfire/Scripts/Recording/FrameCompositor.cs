using System;
using Roomfire.Core;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Roomfire.Recording
{
    /// <summary>
    /// GPU half of the recorder: grabs the finished frame, centre-crops it to the output's shape
    /// (16:9 for recordings without the HUD, the screen's own with it; 9:16 for the
    /// vertical export of a 16:9 file), burns in the watermark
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
        private static readonly int BlurRectsId = Shader.PropertyToID("_BlurRects");
        private static readonly int BlurCountId = Shader.PropertyToID("_BlurCount");
        private static readonly int SoftId = Shader.PropertyToID("_Soft");
        private static readonly int SoftSizeId = Shader.PropertyToID("_SoftSize");
        private static readonly int CrosshairId = Shader.PropertyToID("_Crosshair");
        public const int MaxBlurRects = 8;
        private readonly Vector4[] _blur = new Vector4[MaxBlurRects];
        private int _blurs;
        private RenderTexture _soft;
        private float _crosshairGap = -1f, _crosshairUnit, _crosshairHit;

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
            _material.SetVector(OutSizeId, new Vector4(Width, Height, 1f / Width, 1f / Height));
            SetWatermark(layout);
            SetBlurs(null, 0);
        }

        public void SetWatermark(WatermarkLayout layout)
        {
            _layout = WatermarkLayout.Resolve(layout, Entitlements.IsPro);
            int px = _layout.PixelWidth(Width, Height);
            if (_watermark == null || _watermark.width != px)
            {
                if (_watermark != null) UnityEngine.Object.Destroy(_watermark);
                _watermark = LogoRasterizer.Render(px);
            }
            // The rasterised texture includes padding for the keyline, so lay out with its real aspect.
            var rect = _layout.Rect((float)_watermark.height / _watermark.width, Width, Height);
            _material.SetTexture(WatermarkId, _watermark);
            _material.SetVector(WatermarkRectId, rect);
            _material.SetFloat(WatermarkAlphaId, _burn ? WatermarkLayout.Opacity : 0f);
        }

        /// <summary>
        /// False only for frames whose source already carries the same watermark and keeps it (the 16:9 recap of
        /// creator-mode footage), so the logo is not stacked twice. Every exported file still ends up watermarked.
        /// </summary>
        public bool BurnWatermark
        {
            get => _burn;
            set
            {
                if (_burn == value) return;
                _burn = value;
                _material.SetFloat(WatermarkAlphaId, value ? WatermarkLayout.Opacity : 0f);
            }
        }
        private bool _burn = true;

        public bool CanSubmit => _inFlight < MaxInFlight;

        /// <summary>What to blur in the frames that follow (<see cref="FaceTracks.At"/>), in fractions of the output.</summary>
        public void SetBlurs(FrameRect[] covers, int count)
        {
            _blurs = Mathf.Clamp(count, 0, MaxBlurRects);
            for (int i = 0; i < MaxBlurRects; i++)
                _blur[i] = i < _blurs ? new Vector4(covers[i].X, covers[i].Y, covers[i].W, covers[i].H) : Vector4.zero;
            _material.SetVectorArray(BlurRectsId, _blur);
            _material.SetInt(BlurCountId, _blurs);
        }

        /// <summary>Draws the HUD's crosshair on the frames that follow, for footage without the HUD.</summary>
        /// <param name="gap">From its middle to its ticks, in the HUD's units; less than 0 for none.</param>
        /// <param name="unit">How much of the screen's height such a unit is.</param>
        /// <param name="hit">How bright its hit mark is, 0 to 1.</param>
        public void SetCrosshair(float gap, float unit, float hit)
        {
            _crosshairGap = gap;
            _crosshairUnit = unit;
            _crosshairHit = hit;
        }

        /// <summary>Captures the finished screen (Full HUD: buttons and all). Call at end of frame.</summary>
        public void CaptureScreen(long ptsMicros)
        {
            if (!CanSubmit)
            {
                DroppedFrames++;
                return;
            }
            int sw = UnityEngine.Screen.width, sh = UnityEngine.Screen.height;
            if (_screen == null || _screen.width != sw || _screen.height != sh)
            {
                Drop(_screen);
                _screen = new RenderTexture(sw, sh, 0, RenderTextureFormat.ARGB32) { name = "ClipScreen" };
                _screen.Create();
            }
            ScreenCapture.CaptureScreenshotIntoRenderTexture(_screen);
            Submit(_screen, SystemInfo.graphicsUVStartsAtTop, ptsMicros);
        }

        /// <summary>Composites any source texture (<see cref="CleanView"/>, decoded video, a card) and reads it back.</summary>
        public void Submit(Texture source, bool flipY, long ptsMicros)
        {
            if (!CanSubmit)
            {
                DroppedFrames++;
                return;
            }
            Compose(source, flipY);
            Graphics.Blit(_rgba, _nv12, _material, 1);

            int slot = _head;
            _head = (_head + 1) % MaxInFlight;
            _inFlight++;
            _pts[slot] = ptsMicros;
            var buffer = _buffers[slot];
            AsyncGPUReadback.RequestIntoNativeArray(ref buffer, _nv12, 0, _onReadback);
        }

        /// <summary>Draws the finished frame into <see cref="Composite"/>: cropped, faces blurred, crosshair and watermark on it.</summary>
        public void Compose(Texture source, bool flipY)
        {
            if (_blurs > 0)
            {
                if (_soft == null)
                {
                    _soft = new RenderTexture(Width / 4, Height / 4, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                    {
                        name = "ClipSoft", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, useMipMap = true, autoGenerateMips = true,
                    };
                    _soft.Create();
                }
                Crop(source, flipY, _soft);
                _material.SetTexture(SoftId, _soft);
                _material.SetVector(SoftSizeId, new Vector4(_soft.width, _soft.height, 1f / _soft.width, 1f / _soft.height));
            }
            SetCrop(source, flipY);
            Graphics.Blit(source, _rgba, _material, 0);
        }

        /// <summary>
        /// Copies the part of a source that goes into the output; into a texture of any size. All of it with
        /// <paramref name="whole"/>, between black bars where its shape is another one.
        /// </summary>
        public void Crop(Texture source, bool flipY, RenderTexture into, bool whole = false)
        {
            SetCrop(source, flipY, whole);
            Graphics.Blit(source, into, _material, 2);
        }

        /// <summary>The middle of the source in the output's shape, or the whole source in the middle of it.</summary>
        private void SetCrop(Texture source, bool flipY, bool whole = false)
        {
            float srcAspect = (float)source.width / source.height, dstAspect = (float)Width / Height;
            float x = 1f, y = 1f;
            if (srcAspect > dstAspect != whole) x = dstAspect / srcAspect;
            else y = srcAspect / dstAspect;
            _material.SetVector(CropId, new Vector4(x, y, (1f - x) * 0.5f, (1f - y) * 0.5f));
            _material.SetFloat(FlipId, flipY ? 1f : 0f);
            _material.SetVector(CrosshairId, new Vector4(_crosshairGap, srcAspect, _crosshairUnit, _crosshairHit));
        }

        /// <summary>The composited RGBA frame of the last submit (used for previews).</summary>
        public RenderTexture Composite => _rgba;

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
            Drop(_screen);
            Drop(_soft);
            Drop(_rgba);
            Drop(_nv12);
            UnityEngine.Object.Destroy(_material);
            if (_watermark != null) UnityEngine.Object.Destroy(_watermark);
        }

        /// <summary>Its memory at once, and then the texture itself: one that is only released stays there for good.</summary>
        private static void Drop(RenderTexture texture)
        {
            if (texture == null) return;
            texture.Release();
            UnityEngine.Object.Destroy(texture);
        }
    }
}

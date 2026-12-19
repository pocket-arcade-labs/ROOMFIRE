using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// What sits under the veil. Live: transparent, the AR camera shows through. Frozen (solid
    /// screens): one frame, scaled down in two GPU steps (1/4, then 1/8), read back without stalling
    /// the frame (AsyncGPUReadback where supported), blurred once and desaturated to .6, then
    /// crossfaded in over 200 ms with the veil, so the room is still felt but nothing in it competes.
    /// Going live again fades the frozen frame out over the same 200 ms. The work happens once per
    /// freeze, never per frame. 1/8, not the spec's quarter: at 1/8 one box blur gives the spec's look
    /// and the read-back is a quarter of the size.
    /// </summary>
    [UxmlElement]
    public partial class RfBackdrop : VisualElement
    {
        public const float Saturation = 0.6f;
        public const int Downsample = 8;
        private Texture2D _frozen;
        private VisualElement _incoming;
        private int _request;

        public RfBackdrop()
        {
            AddToClassList("rf-backdrop");
            pickingMode = PickingMode.Ignore;
        }

        public bool IsFrozen => _frozen != null;

        private Texture2D _pendingOld;

        // A crossfade cut short (going live, or a newer freeze): its layer goes, and the frame it was going to
        // replace is destroyed here, because the detached layer's own finisher never runs.
        private void DropIncoming()
        {
            _incoming?.RemoveFromHierarchy();
            _incoming = null;
            if (_pendingOld != null && _pendingOld != _frozen) Object.Destroy(_pendingOld);
            _pendingOld = null;
        }

        public void Live()
        {
            _request++;
            DropIncoming();
            var frozen = _frozen;
            _frozen = null;
            style.backgroundImage = StyleKeyword.Null;
            if (frozen == null) return;
            if (panel == null) { Object.Destroy(frozen); return; }
            // The frozen frame fades out with the veil (200 ms linear), then goes.
            var leaving = RfDom.El(this, "rf-backdrop__layer");
            leaving.pickingMode = PickingMode.Ignore;
            leaving.style.backgroundImage = frozen;
            leaving.schedule.Execute(() => leaving.schedule.Execute(() => leaving.style.opacity = 0f));
            leaving.schedule.Execute(() =>
            {
                leaving.RemoveFromHierarchy();
                Object.Destroy(frozen);
            }).ExecuteLater(UiMotionSpec.FallbackAfter(UiMotionSpec.Veil));
        }

        /// <summary>
        /// Freezes <paramref name="source"/>: 1/8 size, a box blur, .6 saturation, a 200 ms crossfade. The
        /// source must be the composited frame (a RenderTexture of the final image, camera and AR content
        /// together), never an ARKit Y or CbCr plane: a blit of one plane gives a grey or green frame.
        /// </summary>
        public void Freeze(Texture source)
        {
            if (source == null) { Live(); return; }
            int id = ++_request;
            int w = Mathf.Max(1, source.width / Downsample), h = Mathf.Max(1, source.height / Downsample);
            var quarter = RenderTexture.GetTemporary(Mathf.Max(1, source.width / 4), Mathf.Max(1, source.height / 4), 0, RenderTextureFormat.ARGB32);
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(source, quarter);
            Graphics.Blit(quarter, rt);
            RenderTexture.ReleaseTemporary(quarter);
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                UnityEngine.Rendering.AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, req =>
                {
                    RenderTexture.ReleaseTemporary(rt);
                    if (req.hasError || id != _request) return;
                    Finish(req.GetData<Color32>().ToArray(), w, h);
                });
                return;
            }
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var read = new Texture2D(w, h, TextureFormat.RGBA32, false);
            read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var px = read.GetPixels32();
            Object.Destroy(read);
            Finish(px, w, h);
        }

        private void Finish(Color32[] px, int w, int h)
        {
            BlurAndDesaturate(px, w, h, 2, Saturation);
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(px);
            tex.Apply(false, true);
            var old = _frozen;
            _frozen = tex;
            if (panel == null)
            {
                style.backgroundImage = new StyleBackground(tex);
                if (old != null) Object.Destroy(old);
                return;
            }
            // Crossfade: the new frame fades in over the old one with the veil (200 ms linear), then replaces it.
            DropIncoming();
            // The frame this one replaces is the ground under the crossfade (a cut-short crossfade never
            // set it, and the frame it was replacing is gone).
            if (old != null) style.backgroundImage = new StyleBackground(old);
            _pendingOld = old;
            var layer = RfDom.El(this, "rf-backdrop__layer rf-m--off");
            layer.pickingMode = PickingMode.Ignore;
            layer.style.backgroundImage = new StyleBackground(tex);
            _incoming = layer;
            int id = _request;
            layer.schedule.Execute(() => layer.schedule.Execute(() => layer.RemoveFromClassList("rf-m--off")));
            layer.schedule.Execute(() =>
            {
                if (id != _request || _frozen != tex) return;
                style.backgroundImage = new StyleBackground(tex);
                layer.RemoveFromHierarchy();
                if (_incoming == layer) _incoming = null;
                if (_pendingOld == old) _pendingOld = null;
                if (old != null) Object.Destroy(old);
            }).ExecuteLater(UiMotionSpec.FallbackAfter(UiMotionSpec.Veil));
        }

        /// <summary>Two passes of a separable box blur of the given radius, then a saturation mix toward luma.</summary>
        public static void BlurAndDesaturate(Color32[] px, int w, int h, int radius, float saturation)
        {
            var tmp = new Color32[px.Length];
            for (int pass = 0; pass < 2; pass++)
            {
                Box(px, tmp, w, h, radius, true);
                Box(tmp, px, w, h, radius, false);
            }
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i];
                float l = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
                px[i] = new Color32((byte)(l + (c.r - l) * saturation), (byte)(l + (c.g - l) * saturation), (byte)(l + (c.b - l) * saturation), 255);
            }
        }

        private static void Box(Color32[] src, Color32[] dst, int w, int h, int r, bool horizontal)
        {
            int n = horizontal ? w : h, lines = horizontal ? h : w;
            for (int line = 0; line < lines; line++)
            {
                for (int i = 0; i < n; i++)
                {
                    int sr = 0, sg = 0, sb = 0, count = 0;
                    for (int k = -r; k <= r; k++)
                    {
                        int j = Mathf.Clamp(i + k, 0, n - 1);
                        var c = horizontal ? src[line * w + j] : src[j * w + line];
                        sr += c.r; sg += c.g; sb += c.b; count++;
                    }
                    int at = horizontal ? line * w + i : i * w + line;
                    dst[at] = new Color32((byte)(sr / count), (byte)(sg / count), (byte)(sb / count), 255);
                }
            }
        }
    }
}

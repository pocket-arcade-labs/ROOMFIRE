using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// What sits under the veil. Live: transparent, the AR camera shows through. Frozen (solid
    /// screens): one frame, blurred once at low resolution and desaturated to .6, so the room is still
    /// felt but nothing in it competes. The work happens once per freeze, never per frame.
    /// </summary>
    [UxmlElement]
    public partial class RfBackdrop : VisualElement
    {
        public const float Saturation = 0.6f;
        public const int Downsample = 8;
        private Texture2D _frozen;

        public RfBackdrop()
        {
            AddToClassList("rf-backdrop");
            pickingMode = PickingMode.Ignore;
        }

        public bool IsFrozen => _frozen != null;

        public void Live()
        {
            style.backgroundImage = StyleKeyword.Null;
            if (_frozen != null) Object.Destroy(_frozen);
            _frozen = null;
        }

        /// <summary>Freezes <paramref name="source"/> (a camera frame): 1/8 size, a box blur, then .6 saturation.</summary>
        public void Freeze(Texture source)
        {
            if (source == null) { Live(); return; }
            int w = Mathf.Max(1, source.width / Downsample), h = Mathf.Max(1, source.height / Downsample);
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(source, rt);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var px = tex.GetPixels32();
            BlurAndDesaturate(px, w, h, 2, Saturation);
            tex.SetPixels32(px);
            tex.Apply(false, true);
            if (_frozen != null) Object.Destroy(_frozen);
            _frozen = tex;
            style.backgroundImage = new StyleBackground(tex);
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

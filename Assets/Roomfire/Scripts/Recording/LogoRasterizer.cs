using UnityEngine;

namespace Roomfire.Recording
{
    /// <summary>
    /// Produces the ROOMFIRE logo lockup at the exact pixel width it is shown at (menu, outro card,
    /// export watermark). The master is a 1632 px PNG with alpha (Resources/Branding/RoomfireLogo.bytes,
    /// made from the owner's reference with Higgsfield, see docs/DECISIONS.md); shipping it as .bytes
    /// keeps it readable without importer settings. Downscaling is an area average in premultiplied
    /// alpha, so thin reticle lines do not shimmer at the 86 px watermark, and a soft dark keyline
    /// keeps the silver legible on bright walls. Runs once per size change, never per frame.
    /// </summary>
    public static class LogoRasterizer
    {
        private const float KeylineStrength = 0.35f;
        private const float SmallKeylineStrength = 0.6f; // watermark-size renders need more separation from bright walls

        private static Color32[] _src; // straight alpha, row 0 = bottom (Unity order)
        private static int _w, _h;

        /// <summary>Height / width of the master lockup.</summary>
        public static float Aspect
        {
            get { Load(); return (float)_h / _w; }
        }

        private static void Load()
        {
            if (_src != null) return;
            var bytes = Resources.Load<TextAsset>("Branding/RoomfireLogo");
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (bytes == null || !tex.LoadImage(bytes.bytes, false))
            {
                Debug.LogError("[ROOMFIRE] Branding/RoomfireLogo missing or unreadable: logo falls back to a blank block.");
                _w = 4; _h = 3; _src = new Color32[_w * _h];
            }
            else
            {
                _w = tex.width; _h = tex.height; _src = tex.GetPixels32();
            }
            Object.Destroy(tex);
        }

        /// <summary>Creates an RGBA texture (straight alpha) of the logo plus keyline, <paramref name="width"/> px wide.</summary>
        public static Texture2D Render(int width)
        {
            Load();
            width = Mathf.Max(16, width);
            int pad = Mathf.Max(2, width / 48);
            int inner = width - 2 * pad;
            int innerH = Mathf.Max(1, Mathf.RoundToInt(inner * (float)_h / _w));
            int height = innerH + 2 * pad;

            // Premultiplied area-average resample of the master into the padded target.
            var pr = new float[width * height];
            var pg = new float[width * height];
            var pb = new float[width * height];
            var pa = new float[width * height];
            float sx = (float)_w / inner, sy = (float)_h / innerH;
            for (int y = 0; y < innerH; y++)
            {
                int y0 = Mathf.Min(_h - 1, Mathf.FloorToInt(y * sy));
                int y1 = Mathf.Max(y0 + 1, Mathf.Min(_h, Mathf.CeilToInt((y + 1) * sy)));
                for (int x = 0; x < inner; x++)
                {
                    int x0 = Mathf.Min(_w - 1, Mathf.FloorToInt(x * sx));
                    int x1 = Mathf.Max(x0 + 1, Mathf.Min(_w, Mathf.CeilToInt((x + 1) * sx)));
                    float r = 0, g = 0, b = 0, a = 0;
                    for (int yy = y0; yy < y1; yy++)
                    {
                        int row = yy * _w;
                        for (int xx = x0; xx < x1; xx++)
                        {
                            var c = _src[row + xx];
                            float ca = c.a * (1f / 255f);
                            r += c.r * ca; g += c.g * ca; b += c.b * ca; a += ca;
                        }
                    }
                    float n = 1f / ((y1 - y0) * (x1 - x0));
                    int i = (y + pad) * width + x + pad; // source and target are both bottom-up
                    pr[i] = r * n; pg[i] = g * n; pb[i] = b * n; pa[i] = a * n;
                }
            }

            var dil = Dilate(pa, width, height, Mathf.Max(1, width / 90));
            float keyline = width < 200 ? SmallKeylineStrength : KeylineStrength;
            var px32 = new Color32[width * height];
            for (int i = 0; i < px32.Length; i++)
            {
                // Logo over a black keyline: colour stays the premultiplied logo, alpha gains the keyline.
                float a = pa[i] + keyline * dil[i] * (1f - pa[i]);
                float inv = a > 0f ? 1f / a : 0f;
                px32[i] = new Color32(ToByte(pr[i] * inv), ToByte(pg[i] * inv), ToByte(pb[i] * inv), ToByte(a * 255f));
            }
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false, false)
            {
                name = "RoomfireLogo",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            tex.SetPixels32(px32);
            tex.Apply(false, true);
            return tex;
        }

        private static byte ToByte(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v), 0, 255);

        /// <summary>Separable max-dilation (square kernel of radius r).</summary>
        private static float[] Dilate(float[] src, int width, int height, int r)
        {
            var tmp = new float[src.Length];
            var dst = new float[src.Length];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    float m = 0;
                    for (int k = -r; k <= r; k++) { int xx = x + k; if (xx >= 0 && xx < width) m = Mathf.Max(m, src[y * width + xx]); }
                    tmp[y * width + x] = m;
                }
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    float m = 0;
                    for (int k = -r; k <= r; k++) { int yy = y + k; if (yy >= 0 && yy < height) m = Mathf.Max(m, tmp[yy * width + x]); }
                    dst[y * width + x] = m;
                }
            return dst;
        }
    }
}

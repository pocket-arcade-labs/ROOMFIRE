using System;

namespace Roomfire.Core
{
    /// <summary>
    /// What a small copy of the camera's picture says about the room: the colour of the wall in its middle and how bright
    /// something white is, for the marks of shots; and how much light there is and in which colour, for a phone's camera
    /// that comes without AR's own estimate (the browser version, DECISIONS 218). All colours are linear light.
    /// </summary>
    public sealed class SeenLight
    {
        /// <summary>The surface at the middle of the picture. Before the first picture: a light wall in a lit room.</summary>
        public float CentreR { get; private set; } = 0.38f;
        public float CentreG { get; private set; } = 0.37f;
        public float CentreB { get; private set; } = 0.35f;
        /// <summary>A white wall in this light.</summary>
        public float White { get; private set; } = 0.62f;
        /// <summary>The picture's mean brightness as the camera wrote it (0 to 1), which is what ARCore calls its pixel intensity.</summary>
        public float Brightness { get; private set; } = LightMath.NominalBrightness;
        /// <summary>The colour of what is bright but no lamp: pale walls and ceilings, which show the light's own.</summary>
        public float LightR { get; private set; } = 1f;
        public float LightG { get; private set; } = 1f;
        public float LightB { get; private set; } = 1f;

        private static readonly float[] Linear = Table();
        private float[] _grey = Array.Empty<float>(), _sorted = Array.Empty<float>();

        /// <summary>Reads a picture of <paramref name="width"/> by <paramref name="height"/> points of four bytes (red, green, blue, unused).</summary>
        public void Read(byte[] rgba, int width, int height)
        {
            int n = width * height;
            if (n <= 0 || rgba == null || rgba.Length < n * 4) return;
            if (_grey.Length != n)
            {
                _grey = new float[n];
                _sorted = new float[n];
            }
            int reach = Math.Max(1, width / 32), near = 0;
            float r = 0f, g = 0f, b = 0f;
            double bright = 0.0;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int p = y * width + x, i = p * 4;
                float lr = Linear[rgba[i]], lg = Linear[rgba[i + 1]], lb = Linear[rgba[i + 2]];
                _grey[p] = _sorted[p] = 0.2126f * lr + 0.7152f * lg + 0.0722f * lb;
                bright += 0.299 * rgba[i] + 0.587 * rgba[i + 1] + 0.114 * rgba[i + 2];
                if (Math.Abs(x - width / 2) > reach || Math.Abs(y - height / 2) > reach) continue;
                r += lr; g += lg; b += lb;
                near++;
            }
            CentreR = r / near; CentreG = g / near; CentreB = b / near;
            Brightness = (float)(bright / n / 255.0);

            Array.Sort(_sorted);
            // The brightest things that are not lamps or windows.
            White = Math.Min(Math.Max(_sorted[(int)(n * 0.93f)] * 1.05f, 0.06f), 0.85f);
            float from = _sorted[(int)(n * 0.75f)], to = _sorted[(int)(n * 0.95f)];
            r = g = b = 0f;
            for (int p = 0; p < n; p++)
            {
                if (_grey[p] < from || _grey[p] > to) continue;
                r += Linear[rgba[p * 4]]; g += Linear[rgba[p * 4 + 1]]; b += Linear[rgba[p * 4 + 2]];
            }
            LightMath.NormalizeTint(ref r, ref g, ref b);
            LightR = r; LightG = g; LightB = b;
        }

        private static float[] Table()
        {
            var t = new float[256];
            for (int i = 0; i < 256; i++)
            {
                double c = i / 255.0;
                t[i] = (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4));
            }
            return t;
        }
    }
}

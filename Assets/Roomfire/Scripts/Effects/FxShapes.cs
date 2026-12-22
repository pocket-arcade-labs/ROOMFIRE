using UnityEngine;

namespace Roomfire.Effects
{
    /// <summary>Small shapes and textures the effects share, made once in code: broken chips, a soft spark.</summary>
    internal static class FxShapes
    {
        private static Mesh[] _chips, _shards;
        private static Texture2D _spark;
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");

        /// <summary>Lumps with cut corners, one face still painted.</summary>
        public static Mesh[] Chips() => _chips ??= Make("Chip", 4, new Vector3(1f, 0.55f, 0.8f), 0.24f);

        /// <summary>Thin broken plates: dark paint outside, pale along the break.</summary>
        public static Mesh[] Shards() => _shards ??= Make("Shard", 4, new Vector3(1f, 0.2f, 0.72f), 0.34f);

        private static Mesh[] Make(string name, int count, Vector3 size, float jitter)
        {
            var random = new System.Random(77);
            var made = new Mesh[count];
            for (int k = 0; k < count; k++) made[k] = Broken(name + k, size, jitter, random);
            return made;
        }

        /// <summary>
        /// A five-sided slab with every corner moved and the top smaller than the bottom, so no two edges are
        /// parallel. Flat faces: each has its own corners. UV.x is the shade of the face: 1 the broken
        /// material, less for the side that was the surface.
        /// </summary>
        private static Mesh Broken(string name, Vector3 size, float jitter, System.Random random)
        {
            const int sides = 5;
            float R(float by) => (float)(random.NextDouble() * 2.0 - 1.0) * by;
            var top = new Vector3[sides];
            var bottom = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float a = (i + R(0.32f)) / sides * Mathf.PI * 2f, r = 0.5f * (1f + R(jitter));
                bottom[i] = new Vector3(Mathf.Cos(a) * r * size.x, -0.5f * size.y * (1f + R(jitter)), Mathf.Sin(a) * r * size.z);
                float q = r * (0.74f + R(0.2f));
                top[i] = new Vector3(Mathf.Cos(a) * q * size.x, 0.5f * size.y * (1f + R(jitter)), Mathf.Sin(a) * q * size.z);
            }
            var v = new System.Collections.Generic.List<Vector3>();
            var uv = new System.Collections.Generic.List<Vector2>();
            void Tri(Vector3 a, Vector3 b, Vector3 c, float shade)
            {
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), a + b + c) < 0f) (b, c) = (c, b); // faces outwards
                v.Add(a); v.Add(b); v.Add(c);
                for (int i = 0; i < 3; i++) uv.Add(new Vector2(shade, 0f));
            }
            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                float shade = 1f + R(0.10f);
                Tri(bottom[i], bottom[j], top[j], shade);
                Tri(bottom[i], top[j], top[i], shade);
                if (i > 0 && i < sides - 1)
                {
                    Tri(bottom[0], bottom[i], bottom[j], 0.42f);
                    Tri(top[0], top[i], top[j], 0.9f);
                }
            }
            var tris = new int[v.Count];
            for (int i = 0; i < tris.Length; i++) tris[i] = i;
            var m = new Mesh { name = name };
            m.SetVertices(v);
            m.SetUVs(0, uv);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>A copy of a project material with the soft spark on it: a hot middle and a wide fall-off, light in RGB and cover in A.</summary>
        public static Material Sparkling(Material asset)
        {
            if (asset == null) return null;
            if (_spark == null) _spark = MakeSpark(64);
            var made = new Material(asset);
            made.SetTexture(BaseMapId, _spark);
            return made;
        }

        private static Texture2D MakeSpark(int n)
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true, true) { name = "Spark", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f, r2 = dx * dx + dy * dy;
                float edge = Mathf.Clamp01((1f - Mathf.Sqrt(r2)) * 3f);
                float a = Mathf.Clamp01(Mathf.Exp(-r2 * 26f) + 0.38f * Mathf.Exp(-r2 * 5f)) * edge;
                px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }
    }
}

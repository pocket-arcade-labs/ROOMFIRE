using UnityEngine;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// A flag's cloth (DECISIONS 142): held along the pole, the rest of it in a light wind that never settles.
    /// Two waves run out along it and grow towards the free end, which hangs lower; the whole cloth swings, so
    /// it is never edge on for long. Both sides are in the mesh, and what is written on it reads from either.
    /// It hangs from the pole towards -x, as the clips of the model do (tools/art/blender/drones/gear.py).
    /// Nothing is allocated after it is made.
    /// </summary>
    public sealed class FlagCloth : MonoBehaviour
    {
        /// <summary>Along the wind, and between the pole's two clips (m).</summary>
        public const float Length = 0.60f, Height = 0.394f;
        /// <summary>The lower clip over the pole's foot, and how far off the pole's middle the cloth begins (m).</summary>
        public const float Bottom = 1.212f, Off = 0.030f;
        private const int Along = 14, Up = 7, Side = (Along + 1) * (Up + 1);

        private readonly Vector3[] _v = new Vector3[Side * 2], _n = new Vector3[Side * 2];
        private readonly Vector4[] _t = new Vector4[Side * 2];
        private Mesh _mesh;
        private float _phase;

        public static FlagCloth Create(Transform pole, Material material, float phase)
        {
            var go = new GameObject("Cloth") { layer = pole.gameObject.layer };
            go.transform.SetParent(pole, false);
            go.transform.localPosition = new Vector3(0f, Bottom, 0f);
            var c = go.AddComponent<FlagCloth>();
            c._phase = phase;
            c.Build();
            go.AddComponent<MeshFilter>().sharedMesh = c._mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return c;
        }

        private void Build()
        {
            var uv = new Vector2[Side * 2];
            var tris = new int[Along * Up * 12];
            int k = 0;
            for (int i = 0; i <= Along; i++)
                for (int j = 0; j <= Up; j++)
                {
                    int a = i * (Up + 1) + j;
                    uv[a] = new Vector2(i / (float)Along, j / (float)Up);
                    uv[a + Side] = new Vector2(1f - uv[a].x, uv[a].y);
                    if (i == Along || j == Up) continue;
                    int up = a + 1, out_ = a + Up + 1, both = out_ + 1;
                    tris[k++] = a; tris[k++] = up; tris[k++] = out_;
                    tris[k++] = up; tris[k++] = both; tris[k++] = out_;
                    tris[k++] = a + Side; tris[k++] = out_ + Side; tris[k++] = up + Side;
                    tris[k++] = up + Side; tris[k++] = out_ + Side; tris[k++] = both + Side;
                }
            _mesh = new Mesh { name = "FlagCloth" };
            _mesh.MarkDynamic();
            Wave(_phase);
            _mesh.uv = uv;
            _mesh.triangles = tris;
            _mesh.bounds = new Bounds(new Vector3(0f, Height * 0.4f, 0f), new Vector3(1.4f, 0.8f, 1.4f)); // wherever it swings
        }

        private void LateUpdate() => Wave(Time.time + _phase);

        private void Wave(float t)
        {
            float swing = 0.42f * Mathf.Sin(t * 0.63f) + 0.16f * Mathf.Sin(t * 1.7f + 1f), c = Mathf.Cos(swing), s = Mathf.Sin(swing);
            float hang = 0.13f + 0.04f * Mathf.Sin(t * 0.9f + 2f);
            for (int i = 0; i <= Along; i++)
            {
                float u = i / (float)Along, grows = Mathf.Pow(u, 0.85f);
                for (int j = 0; j <= Up; j++)
                {
                    float h = j / (float)Up;
                    float out_ = Off + Length * u * (0.965f - 0.03f * grows);
                    float side = Length * grows * (0.080f * Mathf.Sin(6.6f * u - 5.8f * t + 0.9f * h) + 0.028f * Mathf.Sin(12.5f * u - 8.7f * t + 2.4f * h + 0.7f));
                    float y = Height * h - Length * hang * u * u * (0.75f + 0.25f * h);
                    _v[i * (Up + 1) + j] = new Vector3(-(out_ * c + side * s), y, side * c - out_ * s);
                }
            }
            for (int i = 0; i <= Along; i++)
                for (int j = 0; j <= Up; j++)
                {
                    int a = i * (Up + 1) + j;
                    Vector3 along = _v[Mathf.Min(i + 1, Along) * (Up + 1) + j] - _v[Mathf.Max(i - 1, 0) * (Up + 1) + j];
                    Vector3 up = _v[i * (Up + 1) + Mathf.Min(j + 1, Up)] - _v[i * (Up + 1) + Mathf.Max(j - 1, 0)];
                    _n[a] = Vector3.Cross(up, along).normalized;
                    _n[a + Side] = -_n[a];
                    _v[a + Side] = _v[a];
                    along = along.normalized; // the way the picture runs, on the back the other way
                    _t[a] = new Vector4(along.x, along.y, along.z, -1f);
                    _t[a + Side] = new Vector4(-along.x, -along.y, -along.z, -1f);
                }
            _mesh.SetVertices(_v);
            _mesh.SetNormals(_n);
            _mesh.SetTangents(_t);
        }

        private void OnDestroy()
        {
            if (_mesh != null) Destroy(_mesh);
        }
    }
}

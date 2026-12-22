using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// Bullet impact marks (spec §4): pooled quads laid on the hit surface (AR planes, enemy hulls),
    /// parented to what was hit so they stay put as planes refine or drones move. Cap 64, oldest
    /// reused first; each fades out over its last second of an 8 s life. No blood anywhere, and no
    /// marks on people: hits on remote player capsules leave nothing.
    /// </summary>
    public sealed class ImpactDecals : MonoBehaviour
    {
        public const int Capacity = 64;
        public const float Life = 8f;
        public const float FadeSeconds = 1f;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private readonly Transform[] _quads = new Transform[Capacity];
        private readonly MeshRenderer[] _renderers = new MeshRenderer[Capacity];
        private readonly float[] _born = new float[Capacity];
        private readonly bool[] _live = new bool[Capacity];
        private MaterialPropertyBlock _mpb;
        private Material _roomMat, _metalMat;
        private Mesh _quad;
        private int _next;

        public static ImpactDecals Instance { get; private set; }

        public static ImpactDecals Create(Transform parent)
        {
            var go = new GameObject("ImpactDecals");
            go.transform.SetParent(parent, false);
            var d = go.AddComponent<ImpactDecals>();
            d.Build();
            Instance = d;
            return d;
        }

        public void Bind(WeaponController weapon)
        {
            weapon.Impact -= OnImpact;
            weapon.Impact += OnImpact;
        }

        public void Unbind(WeaponController weapon) => weapon.Impact -= OnImpact;

        private void Build()
        {
            _mpb = new MaterialPropertyBlock();
            _roomMat = RuntimeMaterials.Transparent("PLACEHOLDER_ART_DecalHole", DecalTextures.Hole(), Color.white, false, -50);
            _metalMat = RuntimeMaterials.Transparent("PLACEHOLDER_ART_DecalScuff", DecalTextures.Scuff(), Color.white, false, -50);
            _quad = QuadMesh();
            for (int i = 0; i < Capacity; i++) BuildEntry(i);
        }

        /// <summary>
        /// (Re)makes pool entry <paramref name="i"/>. Also used when a decal was destroyed with the
        /// object it was stuck to (an AR plane removed, a drone destroyed without a release).
        /// </summary>
        private void BuildEntry(int i)
        {
            var go = new GameObject("Decal");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = _quad;
            var r = go.AddComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            go.SetActive(false);
            _quads[i] = go.transform;
            _renderers[i] = r;
            _live[i] = false;
        }

        private void OnImpact(RaycastHit hit)
        {
            var col = hit.collider;
            // No marks on people; a drone puts its own where the shot meets its armour (Enemy.OnHit),
            // which its collider only surrounds.
            if (col != null && (col.gameObject.layer == Layers.PlayerHitbox || col.gameObject.layer == Layers.Enemy)) return;
            Mark(hit.point, hit.normal, col != null ? col.transform : null, false);
        }

        /// <summary>A mark at <paramref name="point"/>, stuck to <paramref name="on"/> (the plane or the drone's part it hit).</summary>
        public void Mark(Vector3 point, Vector3 normal, Transform on, bool metal)
        {
            int i = _next;
            _next = (_next + 1) % Capacity;

            if (_quads[i] == null) BuildEntry(i);
            var t = _quads[i];
            // Keep decals off scaled parents (would skew them); AR planes and drone parts are unscaled.
            Transform parent = transform;
            if (on != null)
            {
                var ls = on.lossyScale;
                if (Mathf.Abs(ls.x - 1f) < 0.01f && Mathf.Abs(ls.y - 1f) < 0.01f && Mathf.Abs(ls.z - 1f) < 0.01f) parent = on;
            }
            t.SetParent(parent, true);
            float size = metal ? Random.Range(0.02f, 0.03f) : Random.Range(0.025f, 0.04f);
            t.SetPositionAndRotation(point + normal * 0.0015f,
                Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f)));
            t.localScale = Vector3.one;
            var ps = t.lossyScale;
            t.localScale = new Vector3(size / Mathf.Max(ps.x, 1e-4f), size / Mathf.Max(ps.y, 1e-4f), 1f);

            _renderers[i].sharedMaterial = metal ? _metalMat : _roomMat;
            _born[i] = Time.time;
            _live[i] = true;
            SetAlpha(i, 1f);
            t.gameObject.SetActive(true);
        }

        /// <summary>Takes back decals stuck to a pooled object before it is reused.</summary>
        public void ReleaseUnder(Transform root)
        {
            for (int i = 0; i < Capacity; i++)
                if (_live[i] && _quads[i] != null && _quads[i].IsChildOf(root)) Release(i);
        }

        /// <summary>Marks on <paramref name="from"/> go over to <paramref name="to"/>, the same part in the same place (a drone's part becoming wreckage).</summary>
        public void Move(Transform from, Transform to)
        {
            for (int i = 0; i < Capacity; i++)
                if (_live[i] && _quads[i] != null && _quads[i].parent == from) _quads[i].SetParent(to, false);
        }

        public void Clear()
        {
            for (int i = 0; i < Capacity; i++) if (_live[i] && _quads[i] != null) Release(i);
        }

        private void Release(int i)
        {
            _live[i] = false;
            _quads[i].gameObject.SetActive(false);
            _quads[i].SetParent(transform, false);
        }

        private void Update()
        {
            float now = Time.time;
            for (int i = 0; i < Capacity; i++)
            {
                if (!_live[i]) continue;
                if (_quads[i] == null) { BuildEntry(i); continue; } // destroyed with what it was stuck to
                float age = now - _born[i];
                if (age >= Life) { Release(i); continue; }
                float fadeStart = Life - FadeSeconds;
                if (age > fadeStart) SetAlpha(i, 1f - (age - fadeStart) / FadeSeconds);
            }
        }

        private void SetAlpha(int i, float a)
        {
            _mpb.SetColor(BaseColorId, new Color(1f, 1f, 1f, a));
            _renderers[i].SetPropertyBlock(_mpb);
        }

        private static Mesh QuadMesh()
        {
            var m = new Mesh { name = "DecalQuad" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f) };
            m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            // Faces -Z so LookRotation(-normal) shows it to the viewer.
            m.triangles = new[] { 0, 1, 2, 2, 1, 3 };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }
    }

    /// <summary>Procedural impact textures (placeholder until the painted decal atlas exists).</summary>
    internal static class DecalTextures
    {
        private static Texture2D _hole, _scuff;

        public static Texture2D Hole() => _hole != null ? _hole : _hole = Make("Hole", false);
        public static Texture2D Scuff() => _scuff != null ? _scuff : _scuff = Make("Scuff", true);

        private static Texture2D Make(string name, bool metal)
        {
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "PLACEHOLDER_ART_Decal" + name, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            uint seed = metal ? 0xC0FFEEu : 0xBADA55u;
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float ang = Mathf.Atan2(dy, dx);
                seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
                float jitter = (seed & 1023) / 1023f;
                float ragged = 0.08f * Mathf.Sin(ang * 7f) + 0.05f * Mathf.Sin(ang * 13f + 1.3f);
                Color c;
                if (metal)
                {
                    // Bright scuffed metal with a dark pit: reads on dark hulls without looking like a wound.
                    float pit = Mathf.Clamp01((0.22f + ragged - r) * 12f);
                    float scuff = Mathf.Clamp01((0.75f + ragged * 2f - r) * 3f) * (0.55f + 0.45f * jitter);
                    c = Color.Lerp(new Color(0.78f, 0.76f, 0.72f, scuff * 0.8f), new Color(0.05f, 0.05f, 0.05f, 1f), pit);
                }
                else
                {
                    // Dark hole, chipped ring, faint dust halo.
                    float hole = Mathf.Clamp01((0.2f + ragged - r) * 14f);
                    float chip = Mathf.Clamp01((0.48f + ragged * 1.5f - r) * 6f) * (0.6f + 0.4f * jitter);
                    float dust = Mathf.Clamp01((1f - r) * 1.2f) * 0.25f;
                    var chipC = new Color(0.62f, 0.6f, 0.56f, Mathf.Max(chip * 0.75f, dust));
                    c = Color.Lerp(chipC, new Color(0.04f, 0.04f, 0.04f, 0.95f), hole);
                }
                px[y * n + x] = c;
            }
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }
    }
}

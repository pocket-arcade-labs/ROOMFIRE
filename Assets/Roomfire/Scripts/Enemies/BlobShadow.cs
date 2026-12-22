using UnityEngine;
using UnityEngine.Rendering;

namespace Roomfire.Enemies
{
    /// <summary>
    /// A soft dark ellipse on the floor under a ground enemy, so it stands on the real floor instead of
    /// floating over the camera feed (DECISIONS 102). The real floor has no geometry to take a cast
    /// shadow (the AR planes are not drawn after the scan), so this is a contact shadow: one quad, one
    /// shared material and texture, alpha by a property block. It sits 4 mm above the floor height,
    /// turns with the enemy's yaw, fades as the body leaves the floor and while it comes through the
    /// portal, and shrinks with the death scale. No allocation after creation.
    /// </summary>
    public sealed class BlobShadow
    {
        /// <summary>
        /// Opacity of the core with the body on the floor. Checked in a render of the placeholder drones over
        /// the reference room photo against a ray-traced shadow catcher: 0.5 with a (1 - r^2)^2 falloff
        /// darkened the floor round a Skitter by 1 L* on average (the catcher 12), mostly hidden under the
        /// body; 0.7 with a core of 0.35 gave 3.3 (Breacher 4.6, catcher 11.4) and still read as pasted on
        /// (review round 1). 0.85 with a core of 0.65 gives 8.4 (Breacher 9.0): grounded, short of a
        /// cast shadow (DECISIONS 105).
        /// </summary>
        public const float BaseAlpha = 0.85f;
        /// <summary>Footprint as a multiple of the collider radius, across and along the body (a little past the legs).</summary>
        public const float WidthPerRadius = 3.0f, DepthPerRadius = 2.6f;
        /// <summary>Share of the radius that stays at full opacity before the falloff starts.</summary>
        public const float CoreShare = 0.65f;
        /// <summary>Height above its walking height at which the shadow is gone.</summary>
        public const float FadeHeight = 0.5f;
        public const float FloorOffset = 0.004f;

        private static Mesh _quad;
        private static Material _material;
        private static Texture2D _texture;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private readonly Transform _t;
        private readonly MeshRenderer _renderer;
        private readonly MaterialPropertyBlock _props = new MaterialPropertyBlock();
        private float _alpha = -1f;

        public BlobShadow(Transform parent, int layer, float radius)
        {
            Ensure();
            var go = new GameObject("BlobShadow");
            go.layer = layer;
            _t = go.transform;
            _t.SetParent(parent, false);
            _t.localScale = Vector3.one;
            go.AddComponent<MeshFilter>().sharedMesh = _quad;
            _renderer = go.AddComponent<MeshRenderer>();
            _renderer.sharedMaterial = _material;
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            _renderer.lightProbeUsage = LightProbeUsage.Off;
            _renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            Size = new Vector2(WidthPerRadius * radius, DepthPerRadius * radius);
            Set(0f);
        }

        /// <summary>Width (across the body) and depth (along it) in metres at scale 1.</summary>
        public Vector2 Size { get; }

        /// <summary>
        /// Places the shadow under <paramref name="body"/> on the floor at <paramref name="floorY"/>.
        /// <paramref name="lift"/> is how far the body is above its walking height, <paramref name="scale"/>
        /// the model's scale and <paramref name="fade"/> any extra fade (0..1).
        /// </summary>
        public void Place(Transform body, float floorY, float lift, float scale, float fade)
        {
            Vector3 p = body.position;
            _t.SetPositionAndRotation(new Vector3(p.x, floorY + FloorOffset, p.z), Quaternion.Euler(0f, body.eulerAngles.y, 0f));
            _t.localScale = new Vector3(Size.x * scale, 1f, Size.y * scale);
            Set(Alpha(lift, fade));
        }

        /// <summary>Opacity for a body <paramref name="lift"/> metres above its walking height, times <paramref name="fade"/>.</summary>
        public static float Alpha(float lift, float fade)
        {
            float a = BaseAlpha * Mathf.Clamp01(1f - Mathf.Abs(lift) / FadeHeight) * Mathf.Clamp01(fade);
            return a;
        }

        private void Set(float alpha)
        {
            if (Mathf.Abs(alpha - _alpha) <= 0.004f) return;
            _alpha = alpha;
            _renderer.enabled = alpha > 0.004f;
            _props.SetColor(BaseColorId, new Color(0f, 0f, 0f, alpha));
            _renderer.SetPropertyBlock(_props);
        }

        /// <summary>Black at <see cref="BaseAlpha"/> with the falloff in alpha, times the vertex colour: for shadows drawn as one mesh (DebrisField).</summary>
        public static Material SharedMaterial { get { Ensure(); return _material; } }

        private static void Ensure()
        {
            if (_material != null) return;
            _texture = MakeTexture(64);
            // Drawn before the other transparent effects (sparks, glows, decals) so they sit on top of it.
            _material = RuntimeMaterials.Transparent("BlobShadow", _texture, new Color(0f, 0f, 0f, BaseAlpha), false, -20);
            _quad = new Mesh { name = "BlobShadowQuad" };
            _quad.SetVertices(new[]
            {
                new Vector3(-0.5f, 0f, -0.5f), new Vector3(0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f),
            });
            _quad.SetUVs(0, new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) });
            _quad.SetNormals(new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
            _quad.SetTriangles(new[] { 0, 2, 1, 2, 3, 1 }, 0);
            _quad.RecalculateBounds();
            _quad.UploadMeshData(true);
        }

        /// <summary>
        /// Radial falloff 1 - smoothstep(CoreShare, 1, r): a flat dark core under the body that fades to
        /// nothing at the rim, with no visible edge. White with the falloff in alpha; the material colour is black.
        /// </summary>
        public static float Falloff(float r)
        {
            if (r <= CoreShare) return 1f;
            if (r >= 1f) return 0f;
            float t = (r - CoreShare) / (1f - CoreShare);
            return 1f - t * t * (3f - 2f * t);
        }

        private static Texture2D MakeTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
            {
                name = "BlobShadow",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2f - 1f, v = (y + 0.5f) / size * 2f - 1f;
                    float a = Falloff(Mathf.Sqrt(u * u + v * v));
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}

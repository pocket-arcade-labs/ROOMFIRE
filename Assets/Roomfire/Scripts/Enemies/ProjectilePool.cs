using Roomfire.Effects;
using UnityEngine;
using UnityEngine.Rendering;

namespace Roomfire.Enemies
{
    /// <summary>
    /// Warden shots: slow, bright, readable, dodgeable (spec §4). A fixed pool updated in one loop; a
    /// shot hits when it passes within <see cref="HitRadius"/> of the player's head, or expires on
    /// the floor or after <see cref="Lifetime"/>. All of them are one mesh, one draw: a white-hot streak
    /// along the flight in a wide orange glow, both turned to the eye. The glow covers as well as adds
    /// (Roomfire/FxParticle), so a shot stands out from a white wall too.
    /// </summary>
    public sealed class ProjectilePool : MonoBehaviour
    {
        public const int Capacity = 24;
        public const float HitRadius = 0.26f;
        public const float Lifetime = 4f;

        private const float Length = 0.36f, Width = 0.085f, GlowSize = 0.30f;
        /// <summary>Two quads a shot: the glow behind, the streak in front.</summary>
        private const int Corners = Capacity * 8;
        private static readonly Color32 Hot = new Color32(255, 244, 222, 255), Orange = new Color32(255, 104, 22, 200);

        private struct Shot
        {
            public bool Live;
            public Vector3 Position, Velocity;
            /// <summary>Where the shot was fired from: damage points back at the enemy, not the shot.</summary>
            public Vector3 Origin;
            public float Age, Damage;
        }

        private readonly Shot[] _shots = new Shot[Capacity];
        private readonly Vector3[] _at = new Vector3[Corners];
        private PveContext _ctx;
        private Mesh _mesh;
        private MeshRenderer _renderer;
        private Material _bolt;

        public static ProjectilePool Create(Transform parent, PveContext ctx)
        {
            var go = new GameObject("EnemyProjectiles");
            go.transform.SetParent(parent, false);
            var pool = go.AddComponent<ProjectilePool>();
            pool._ctx = ctx;
            pool.Build();
            return pool;
        }

        private void Build()
        {
            var art = ImpactArt.Load();
            _bolt = FxShapes.Sparkling(art != null ? art.Bolt : null);
            var colours = new Color32[Corners];
            var uv = new Vector4[Corners];
            var tris = new int[Capacity * 12];
            for (int q = 0; q < Capacity * 2; q++)
            {
                int v = q * 4, t = q * 6;
                for (int k = 0; k < 4; k++)
                {
                    float x = k >> 1, y = k == 1 || k == 2 ? 1f : 0f;
                    uv[v + k] = new Vector4(x, y, x, y);
                    colours[v + k] = (q & 1) == 0 ? Orange : Hot;
                }
                tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
                tris[t + 3] = v; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
            }
            _mesh = new Mesh { name = "EnemyShots" };
            _mesh.MarkDynamic();
            _mesh.vertices = _at;
            _mesh.colors32 = colours;
            _mesh.SetUVs(0, uv);
            _mesh.SetUVs(1, new Vector2[Corners]); // one picture, nothing to mix it with
            _mesh.triangles = tris;
            _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 200f);
            gameObject.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _renderer = gameObject.AddComponent<MeshRenderer>();
            _renderer.sharedMaterial = _bolt;
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            _renderer.lightProbeUsage = LightProbeUsage.Off;
            _renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _renderer.enabled = false;
        }

        public void Fire(Vector3 from, Vector3 velocity, float damage)
        {
            for (int i = 0; i < Capacity; i++)
            {
                if (_shots[i].Live) continue;
                _shots[i] = new Shot { Live = true, Position = from, Origin = from, Velocity = velocity, Damage = damage };
                _ctx.Fx.Sparks(from, velocity, 4, false);
                return;
            }
        }

        public void Clear()
        {
            for (int i = 0; i < Capacity; i++) _shots[i].Live = false;
            _renderer.enabled = false;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return; // paused: they hang in the air, and the player may walk through them
            Vector3 head = _ctx.PlayerHead;
            for (int i = 0; i < Capacity; i++)
            {
                if (!_shots[i].Live) continue;
                ref var s = ref _shots[i];
                Vector3 a = s.Position;
                Vector3 b = a + s.Velocity * dt;
                s.Position = b;
                s.Age += dt;
                // Segment test so a fast frame cannot tunnel through the head.
                if (SegmentDistanceSq(a, b, head) <= HitRadius * HitRadius)
                {
                    _ctx.DamagePlayer(s.Damage, s.Origin);
                    s.Live = false;
                    continue;
                }
                if (b.y < _ctx.FloorY)
                {
                    b.y = _ctx.FloorY + 0.01f;
                    _ctx.Fx.Sparks(b, Vector3.up, 9, true);
                    s.Live = false;
                }
                else if (s.Age >= Lifetime) s.Live = false;
            }
        }

        private void LateUpdate()
        {
            Vector3 eye = _ctx.PlayerHead;
            bool any = false;
            for (int i = 0; i < Capacity; i++)
            {
                int v = i * 8;
                ref var s = ref _shots[i];
                if (!s.Live)
                {
                    for (int k = 0; k < 8; k++) _at[v + k] = Vector3.zero;
                    continue;
                }
                any = true;
                Vector3 view = (eye - s.Position).normalized, along = s.Velocity.normalized;
                Vector3 across = Vector3.Cross(along, view);
                // Flying straight at the eye it is a disc: the streak shortens to its width and any direction will do.
                float side = across.magnitude;
                across = side > 1e-3f ? across / side : Vector3.Cross(Vector3.up, view).normalized;
                Vector3 up = Vector3.Cross(view, across);
                float grow = Mathf.Clamp01(s.Age / 0.06f);
                Quad(v, s.Position, across * (GlowSize * 0.5f * grow), up * (GlowSize * 0.5f * grow));
                Quad(v + 4, s.Position + view * 0.01f, across * (Width * 0.5f), up * (Mathf.Lerp(Width, Length * grow, side) * 0.5f));
            }
            _renderer.enabled = any && _bolt != null;
            if (any) _mesh.vertices = _at;
        }

        private void Quad(int v, Vector3 at, Vector3 x, Vector3 y)
        {
            _at[v] = at - x - y;
            _at[v + 1] = at - x + y;
            _at[v + 2] = at + x + y;
            _at[v + 3] = at + x - y;
        }

        private void OnDestroy()
        {
            if (_mesh != null) Destroy(_mesh);
            if (_bolt != null) Destroy(_bolt);
        }

        private static float SegmentDistanceSq(Vector3 a, Vector3 b, Vector3 p)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return (a + ab * t - p).sqrMagnitude;
        }
    }
}

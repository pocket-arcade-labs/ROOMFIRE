using UnityEngine;

namespace Roomfire.Enemies
{
    /// <summary>
    /// Warden shots: slow, bright, readable, dodgeable (spec §4). A fixed pool updated in one loop; a
    /// shot hits when it passes within <see cref="HitRadius"/> of the player's head, or expires on
    /// the floor or after <see cref="Lifetime"/>.
    /// </summary>
    public sealed class ProjectilePool : MonoBehaviour
    {
        public const int Capacity = 24;
        public const float HitRadius = 0.26f;
        public const float Lifetime = 4f;

        private struct Shot
        {
            public bool Live;
            public Vector3 Position, Velocity;
            /// <summary>Where the shot was fired from: damage points back at the enemy, not the shot.</summary>
            public Vector3 Origin;
            public float Age, Damage;
        }

        private readonly Shot[] _shots = new Shot[Capacity];
        private readonly Transform[] _views = new Transform[Capacity];
        private PveContext _ctx;

        public static ProjectilePool Create(Transform parent, PveContext ctx)
        {
            var go = new GameObject("EnemyProjectiles");
            go.transform.SetParent(parent, false);
            var pool = go.AddComponent<ProjectilePool>();
            pool._ctx = ctx;
            var core = RuntimeMaterials.Emissive("PLACEHOLDER_ART_EnemyShot", new Color(0.2f, 0.08f, 0.03f), new Color(4f, 1.5f, 0.45f));
            for (int i = 0; i < Capacity; i++)
            {
                var s = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Destroy(s.GetComponent<Collider>());
                s.name = "Shot";
                s.transform.SetParent(go.transform, false);
                s.transform.localScale = Vector3.one * 0.07f;
                var r = s.GetComponent<MeshRenderer>();
                r.sharedMaterial = core;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                s.SetActive(false);
                pool._views[i] = s.transform;
            }
            return pool;
        }

        public void Fire(Vector3 from, Vector3 velocity, float damage)
        {
            for (int i = 0; i < Capacity; i++)
            {
                if (_shots[i].Live) continue;
                _shots[i] = new Shot { Live = true, Position = from, Origin = from, Velocity = velocity, Damage = damage };
                _views[i].position = from;
                _views[i].gameObject.SetActive(true);
                return;
            }
        }

        public void Clear()
        {
            for (int i = 0; i < Capacity; i++) Kill(i);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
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
                    Kill(i);
                    continue;
                }
                if (s.Age >= Lifetime || b.y < _ctx.FloorY) { Kill(i); continue; }
                _views[i].position = b;
            }
        }

        private void Kill(int i)
        {
            _shots[i].Live = false;
            if (_views[i] != null) _views[i].gameObject.SetActive(false);
        }

        private static float SegmentDistanceSq(Vector3 a, Vector3 b, Vector3 p)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return (a + ab * t - p).sqrMagnitude;
        }
    }
}

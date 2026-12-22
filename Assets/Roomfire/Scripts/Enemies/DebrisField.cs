using UnityEngine;
using UnityEngine.Rendering;

namespace Roomfire.Enemies
{
    /// <summary>
    /// The wreckage of destroyed drones: each piece is the drone's own part, thrown, tumbling and coming to
    /// rest on the real floor and against scanned walls and tables, and it stays there until its turn to be
    /// reused (<see cref="Capacity"/> pieces, oldest first). Physics runs only on the pieces (Layers.Debris
    /// touches Layers.Room and the field's own floor), and a piece at rest sleeps. The contact shadows of all
    /// pieces are one mesh, one draw.
    /// </summary>
    public sealed class DebrisField : MonoBehaviour
    {
        public const int Capacity = 64;
        /// <summary>Pieces next in line for reuse are cleared ahead of need: enough for the largest drone.</summary>
        private const int Reserve = 15;
        /// <summary>A piece about to be reused shrinks away first, over this long.</summary>
        private const float VanishSeconds = 0.25f;
        /// <summary>Height of a piece's underside above the floor at which its shadow is gone (m).</summary>
        private const float ShadowHeight = 0.4f;

        private sealed class Piece : MonoBehaviour
        {
            public DebrisField Field;
            public Rigidbody Body;
            public BoxCollider Box;
            public MeshFilter Filter;
            public MeshRenderer Renderer;
            public float Size, SmokeUntil, NextSmoke, NextKnock;
            public bool Steel;

            private void OnCollisionEnter(Collision c)
            {
                float speed = c.relativeVelocity.magnitude;
                if (speed < 0.9f || Time.time < NextKnock || c.contactCount == 0) return;
                NextKnock = Time.time + 0.18f;
                var at = c.GetContact(0);
                Field.Knocked?.Invoke(at.point, at.normal, Size, speed, Steel);
            }
        }

        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        private readonly Piece[] _pieces = new Piece[Capacity];
        private int _next;
        private Transform _floor;
        private float _floorY;
        private MaterialPropertyBlock _dark;

        private Mesh _shadows;
        private MeshRenderer _shadowRenderer;
        private readonly Vector3[] _shadowVertices = new Vector3[Capacity * 4];
        private readonly Color32[] _shadowColors = new Color32[Capacity * 4];
        private bool _shadowsShown;

        /// <summary>A piece hit the room: where, the surface normal, its size (m) and speed (m/s), and whether it is a drone's.</summary>
        public event System.Action<Vector3, Vector3, float, float, bool> Knocked;
        /// <summary>A piece still burning gives off smoke: where, and how it moves.</summary>
        public event System.Action<Vector3, Vector3> Smoked;

        public static DebrisField Create(Transform parent)
        {
            var go = new GameObject("DebrisField");
            go.transform.SetParent(parent, false);
            var f = go.AddComponent<DebrisField>();
            f.Build();
            return f;
        }

        private void Build()
        {
            for (int l = 0; l < 32; l++)
            {
                Physics.IgnoreLayerCollision(Layers.Debris, l, l != Layers.Room && l != Layers.DebrisFloor);
                Physics.IgnoreLayerCollision(Layers.DebrisFloor, l, l != Layers.Debris);
            }
            var surface = new PhysicsMaterial("Debris")
            {
                bounciness = 0.28f, dynamicFriction = 0.55f, staticFriction = 0.7f, bounceCombine = PhysicsMaterialCombine.Maximum,
            };
            // Sensors and power cells go out with the machine.
            _dark = new MaterialPropertyBlock();
            _dark.SetColor(EmissionId, Color.black);

            var floor = new GameObject("DebrisFloor") { layer = Layers.DebrisFloor };
            _floor = floor.transform;
            _floor.SetParent(transform, false);
            var slab = floor.AddComponent<BoxCollider>();
            slab.size = new Vector3(60f, 1f, 60f);
            slab.center = new Vector3(0f, -0.5f, 0f);
            slab.sharedMaterial = surface;

            for (int i = 0; i < Capacity; i++)
            {
                var go = new GameObject("Piece") { layer = Layers.Debris };
                go.transform.SetParent(transform, false);
                var p = go.AddComponent<Piece>();
                p.Field = this;
                p.Filter = go.AddComponent<MeshFilter>();
                p.Renderer = go.AddComponent<MeshRenderer>();
                p.Renderer.shadowCastingMode = ShadowCastingMode.Off;
                p.Box = go.AddComponent<BoxCollider>();
                p.Box.sharedMaterial = surface;
                p.Body = go.AddComponent<Rigidbody>();
                p.Body.interpolation = RigidbodyInterpolation.Interpolate;
                p.Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic; // thin plates at 5 m/s
                p.Body.angularDamping = 0.35f;
                p.Body.maxAngularVelocity = 30f;
                go.SetActive(false);
                _pieces[i] = p;
            }
            BuildShadows();
        }

        /// <summary>Throws a copy of a drone's part (or of a player's armour, which is not steel) from where it is; returns the piece.</summary>
        public Transform Throw(Mesh mesh, Material material, Transform from, Bounds bounds, Vector3 velocity, Vector3 spin, float floorY, float smokeSeconds, bool steel = true)
        {
            _floorY = floorY;
            _floor.position = new Vector3(from.position.x, floorY, from.position.z);
            var p = _pieces[_next];
            _next = (_next + 1) % Capacity;
            Retire(p);
            var t = p.transform;
            t.SetPositionAndRotation(from.position, from.rotation);
            t.localScale = Vector3.one;
            p.Filter.sharedMesh = mesh;
            p.Renderer.sharedMaterial = material;
            p.Renderer.SetPropertyBlock(material.IsKeywordEnabled("_EMISSION") ? _dark : null);
            // A little inside the mesh's own box: corners are cut on every part, and a full box would stand off the floor.
            p.Box.center = bounds.center;
            p.Box.size = Vector3.Max(bounds.size * 0.88f, new Vector3(0.008f, 0.008f, 0.008f));
            p.Size = bounds.size.magnitude;
            p.Steel = steel;
            p.SmokeUntil = Time.time + smokeSeconds;
            p.NextSmoke = Time.time;
            p.NextKnock = 0f;
            p.gameObject.SetActive(true);
            p.Body.mass = Mathf.Clamp(bounds.size.x * bounds.size.y * bounds.size.z * 900f, 0.05f, 30f);
            p.Body.linearVelocity = velocity;
            p.Body.angularVelocity = spin;
            p.Body.WakeUp();
            return t;
        }

        public void Clear()
        {
            foreach (var p in _pieces) if (p != null) Retire(p);
            LateUpdate();
        }

        private static void Retire(Piece p)
        {
            if (!p.gameObject.activeSelf) return;
            var marks = Roomfire.Weapons.ImpactDecals.Instance;
            if (marks != null) marks.ReleaseUnder(p.transform);
            p.gameObject.SetActive(false);
        }

        private void Update()
        {
            float now = Time.time;
            // The next few in line shrink away while nobody needs them yet, so a reused piece never pops.
            for (int k = 0; k < Capacity; k++)
            {
                var p = _pieces[(_next + k) % Capacity];
                if (!p.gameObject.activeSelf) continue;
                if (k < Reserve)
                {
                    float s = p.transform.localScale.x - Time.deltaTime / VanishSeconds;
                    if (s <= 0f) Retire(p);
                    else p.transform.localScale = Vector3.one * s;
                }
                else if (now < p.SmokeUntil && now >= p.NextSmoke)
                {
                    p.NextSmoke = now + 0.05f;
                    Smoked?.Invoke(p.transform.TransformPoint(p.Box.center), p.Body.linearVelocity);
                }
            }
        }

        // ------------------------------------------------------------------ contact shadows

        private void BuildShadows()
        {
            var go = new GameObject("DebrisShadows");
            go.transform.SetParent(transform, false);
            _shadows = new Mesh { name = "DebrisShadows" };
            _shadows.MarkDynamic();
            var uv = new Vector2[Capacity * 4];
            var tris = new int[Capacity * 6];
            for (int i = 0; i < Capacity; i++)
            {
                uv[i * 4] = new Vector2(0f, 0f);
                uv[i * 4 + 1] = new Vector2(0f, 1f);
                uv[i * 4 + 2] = new Vector2(1f, 1f);
                uv[i * 4 + 3] = new Vector2(1f, 0f);
                int v = i * 4, t = i * 6;
                tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
                tris[t + 3] = v; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
            }
            _shadows.vertices = _shadowVertices;
            _shadows.colors32 = _shadowColors;
            _shadows.uv = uv;
            _shadows.triangles = tris;
            _shadows.bounds = new Bounds(Vector3.zero, Vector3.one * 200f);
            go.AddComponent<MeshFilter>().sharedMesh = _shadows;
            _shadowRenderer = go.AddComponent<MeshRenderer>();
            _shadowRenderer.sharedMaterial = BlobShadow.SharedMaterial;
            _shadowRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _shadowRenderer.receiveShadows = false;
            _shadowRenderer.lightProbeUsage = LightProbeUsage.Off;
            _shadowRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _shadowRenderer.enabled = false;
        }

        private void LateUpdate()
        {
            bool any = false;
            for (int i = 0; i < Capacity; i++)
            {
                var p = _pieces[i];
                float alpha = 0f;
                if (p.gameObject.activeSelf) alpha = Shadow(p, i * 4);
                any |= alpha > 0f;
                var c = new Color32(255, 255, 255, (byte)(alpha * 255f));
                _shadowColors[i * 4] = _shadowColors[i * 4 + 1] = _shadowColors[i * 4 + 2] = _shadowColors[i * 4 + 3] = c;
                if (alpha <= 0f) _shadowVertices[i * 4] = _shadowVertices[i * 4 + 1] = _shadowVertices[i * 4 + 2] = _shadowVertices[i * 4 + 3] = Vector3.zero;
            }
            if (!any && !_shadowsShown) return;
            _shadowsShown = any;
            _shadowRenderer.enabled = any;
            _shadows.vertices = _shadowVertices;
            _shadows.colors32 = _shadowColors;
        }

        /// <summary>
        /// Lays the piece's shadow quad on the floor under it: as long and wide as its box seen from above,
        /// turned with its longest side, wider and fainter with height.
        /// </summary>
        private float Shadow(Piece p, int v)
        {
            var t = p.transform;
            Vector3 centre = t.TransformPoint(p.Box.center);
            Vector3 half = p.Box.size * (0.5f * t.localScale.x);
            Vector3 x = t.right * half.x, y = t.up * half.y, z = t.forward * half.z;
            float under = centre.y - Mathf.Abs(x.y) - Mathf.Abs(y.y) - Mathf.Abs(z.y) - _floorY;
            float near = 1f - Mathf.Clamp01(under / ShadowHeight);
            if (near <= 0f) return 0f;
            x.y = y.y = z.y = 0f;
            Vector3 along = x.sqrMagnitude > y.sqrMagnitude ? x : y;
            if (z.sqrMagnitude > along.sqrMagnitude) along = z;
            along = along.sqrMagnitude > 1e-8f ? along.normalized : Vector3.right;
            var across = new Vector3(along.z, 0f, -along.x);
            float grow = 1.25f + 0.5f * (1f - near);
            float a = (Mathf.Abs(Vector3.Dot(x, along)) + Mathf.Abs(Vector3.Dot(y, along)) + Mathf.Abs(Vector3.Dot(z, along))) * grow + 0.008f;
            float b = (Mathf.Abs(Vector3.Dot(x, across)) + Mathf.Abs(Vector3.Dot(y, across)) + Mathf.Abs(Vector3.Dot(z, across))) * grow + 0.008f;
            centre.y = _floorY + BlobShadow.FloorOffset;
            along *= a;
            across *= b;
            _shadowVertices[v] = transform.InverseTransformPoint(centre - along - across);
            _shadowVertices[v + 1] = transform.InverseTransformPoint(centre - along + across);
            _shadowVertices[v + 2] = transform.InverseTransformPoint(centre + along + across);
            _shadowVertices[v + 3] = transform.InverseTransformPoint(centre + along - across);
            return near * near * 0.8f;
        }

        private void OnDestroy()
        {
            if (_shadows != null) Destroy(_shadows);
        }
    }
}

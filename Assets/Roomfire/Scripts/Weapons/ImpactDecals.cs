using Roomfire.Effects;
using Roomfire.Multiplayer;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.ARFoundation;

namespace Roomfire.Weapons
{
    /// <summary>What a shot broke: the rows of the mark atlas (tools/art/fx/decals.py).</summary>
    public enum MarkKind { Plaster, Hard, Steel, Scorch }

    /// <summary>
    /// The marks shots leave (spec §4, DECISIONS 132): up to <see cref="Capacity"/> in one mesh, one draw,
    /// oldest reused first. A mark holds on to what it was made on: it rides on a drone's part, and on a
    /// scanned wall it keeps its place while the plane under it is refined. The picture is
    /// Shaders/ImpactDecal.shader: a carved hole seen in depth, laid over the camera's own wall.
    /// Never on a person: hits on people leave nothing here, and a mark on the wall behind someone who
    /// walks in front of it fades out while they are there.
    /// </summary>
    public sealed class ImpactDecals : MonoBehaviour
    {
        public const int Capacity = 160;
        public const float Life = 45f;
        public const float FadeSeconds = 2f;

        /// <summary>Width of a mark and its deepest point per <see cref="MarkKind"/>, metres: SIZE_MM and DEPTH_MM of decals.py.</summary>
        private static readonly float[] Sizes = { 0.090f, 0.076f, 0.036f, 0.600f };
        private static readonly float[] Depths = { 0.015f, 0.011f, 0.007f, 0.001f };
        private const int Columns = 4;
        private const float Cell = 0.25f;
        /// <summary>Off the surface, so it is not fought over by a surface that is drawn (drones, the editor's room).</summary>
        private const float Lift = 0.0015f;

        private struct Mark
        {
            public bool Live, Plane, Mirrored;
            /// <summary>What it is on; position and turn are in its space (world space without one, and on a plane).</summary>
            public Transform On;
            public Vector3 At;
            public Quaternion Turn;
            public float Size, Born, Seen, Hide;
            public int Kind, Column;
            public Vector3 Under, Around;
        }

        private readonly Mark[] _marks = new Mark[Capacity];
        private readonly Vector3[] _positions = new Vector3[Capacity * 4];
        private readonly Vector3[] _normals = new Vector3[Capacity * 4];
        private readonly Vector4[] _tangents = new Vector4[Capacity * 4];
        private readonly Vector4[] _places = new Vector4[Capacity * 4];
        private readonly Vector4[] _under = new Vector4[Capacity * 4];
        private readonly Vector4[] _around = new Vector4[Capacity * 4];
        private Mesh _mesh;
        private MeshRenderer _renderer;
        private Camera _eye;
        private int _next, _live;

        public static ImpactDecals Instance { get; private set; }
        /// <summary>Marks there are now.</summary>
        public int Count => _live;

        public static ImpactDecals Create(Transform parent)
        {
            var go = new GameObject("ImpactDecals");
            go.transform.SetParent(parent, false);
            var d = go.AddComponent<ImpactDecals>();
            d.Build();
            Instance = d;
            return d;
        }

        private void Build()
        {
            var art = ImpactArt.Load();
            _mesh = new Mesh { name = "ImpactMarks" };
            _mesh.MarkDynamic();
            var tris = new int[Capacity * 6];
            for (int i = 0; i < Capacity; i++)
            {
                int v = i * 4, t = i * 6;
                tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
                tris[t + 3] = v; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
            }
            Upload(); // laid out from the start as it is drawn later (Rehearsal)
            _mesh.triangles = tris;
            _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 200f);
            gameObject.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _renderer = gameObject.AddComponent<MeshRenderer>();
            _renderer.sharedMaterial = art != null ? art.Marks : null;
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            _renderer.lightProbeUsage = LightProbeUsage.Off;
            _renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _renderer.enabled = false;
        }

        /// <summary>
        /// A mark at <paramref name="point"/>, held by <paramref name="on"/> (a scanned plane, a drone's
        /// part, or nothing). <paramref name="around"/> is the light of the surface there and
        /// <paramref name="under"/> that of what the shot laid bare, both linear.
        /// </summary>
        public void Add(MarkKind kind, Vector3 point, Vector3 normal, Transform on, Vector3 around, Vector3 under, float scale = 1f)
        {
            int i = _next;
            _next = (_next + 1) % Capacity;
            ref var m = ref _marks[i];
            if (!m.Live) _live++;
            m = new Mark
            {
                Live = true, On = on, Kind = (int)kind, Column = Random.Range(0, Columns), Mirrored = Random.value < 0.5f,
                Size = Sizes[(int)kind] * scale * Random.Range(0.88f, 1.14f), Born = Time.time, Seen = 1f, Hide = 1f, Around = around, Under = under,
            };
            m.Plane = on != null && on.TryGetComponent<ARPlane>(out _);
            // Dust runs down a wall, so plaster stays nearly upright there; everything else may lie any way round.
            bool wall = Mathf.Abs(normal.y) < 0.8f;
            Quaternion turn = Quaternion.LookRotation(normal, wall ? Vector3.up : Vector3.forward)
                              * Quaternion.Euler(0f, 0f, kind == MarkKind.Plaster && wall ? Random.Range(-14f, 14f) : Random.Range(0f, 360f));
            if (on == null || m.Plane) { m.At = point; m.Turn = turn; }
            else
            {
                m.At = on.InverseTransformPoint(point);
                m.Turn = Quaternion.Inverse(on.rotation) * turn;
            }
        }

        /// <summary>Takes back marks on something that is about to be put away.</summary>
        public void ReleaseUnder(Transform root)
        {
            for (int i = 0; i < Capacity; i++)
                if (_marks[i].Live && _marks[i].On != null && _marks[i].On.IsChildOf(root)) Release(i);
        }

        /// <summary>The wall they were on is gone.</summary>
        public void ReleaseIn(Roomfire.Enemies.WallBreach hole)
        {
            for (int i = 0; i < Capacity; i++)
                if (_marks[i].Live && (_marks[i].On == null || _marks[i].Plane) && hole.Covers(_marks[i].At)) Release(i);
        }

        /// <summary>Marks on <paramref name="from"/> go over to <paramref name="to"/>, the same part in the same place (a drone's part becoming wreckage).</summary>
        public void Move(Transform from, Transform to)
        {
            for (int i = 0; i < Capacity; i++)
                if (_marks[i].Live && _marks[i].On == from) _marks[i].On = to;
        }

        public void Clear()
        {
            for (int i = 0; i < Capacity; i++) if (_marks[i].Live) Release(i);
            LateUpdate();
        }

        private void Release(int i)
        {
            _marks[i].Live = false;
            _marks[i].On = null;
            _live--;
        }

        private void LateUpdate()
        {
            if (_live == 0)
            {
                if (_renderer.enabled) _renderer.enabled = false;
                return;
            }
            float now = Time.time, dt = Time.deltaTime;
            var people = BodyCheck.Current;
            bool look = BodyCheckSetup.Running && (_eye != null || (_eye = Camera.main) != null);
            for (int i = 0; i < Capacity; i++)
            {
                ref var m = ref _marks[i];
                int v = i * 4;
                float age = now - m.Born;
                if (m.Live && age >= Life) Release(i);
                if (!m.Live)
                {
                    _positions[v] = _positions[v + 1] = _positions[v + 2] = _positions[v + 3] = Vector3.zero;
                    continue;
                }
                Place(ref m, out Vector3 at, out Quaternion turn, out float size);
                // A quarter of them each frame: is somebody standing in front of it?
                if (look && (i & 3) == (Time.frameCount & 3)) m.Seen = Covered(people, at) ? 0f : 1f;
                m.Hide = Mathf.MoveTowards(m.Hide, look ? m.Seen : 1f, dt * 8f);
                Write(v, in m, at, turn, size, m.Hide * Mathf.Clamp01((Life - age) / FadeSeconds));
            }
            Upload();
            _renderer.enabled = _renderer.sharedMaterial != null;
        }

        private void Upload()
        {
            _mesh.SetVertices(_positions);
            _mesh.SetNormals(_normals);
            _mesh.SetTangents(_tangents);
            _mesh.SetUVs(0, _places);
            _mesh.SetUVs(1, _under);
            _mesh.SetUVs(2, _around);
        }

        private bool Covered(IBodyCheck people, Vector3 at)
        {
            Vector3 p = _eye.WorldToViewportPoint(at);
            return p.z > 0f && p.x > 0f && p.x < 1f && p.y > 0f && p.y < 1f && people.BodyAt(p);
        }

        /// <summary>Where a mark is now. What it was on may be gone (a plane merged into another): then it stays where it was.</summary>
        private static void Place(ref Mark m, out Vector3 at, out Quaternion turn, out float size)
        {
            size = m.Size;
            if (!ReferenceEquals(m.On, null) && m.On == null) { m.On = null; m.Plane = false; }
            if (m.On == null)
            {
                at = m.At;
                turn = m.Turn;
            }
            else if (m.Plane)
            {
                // A plane's own origin wanders as it grows; only its distance along the normal means anything here.
                Vector3 up = m.On.up;
                float off = Vector3.Dot(m.On.position - m.At, up);
                if (Mathf.Abs(off) < 0.15f) m.At += up * off;
                at = m.At;
                turn = m.Turn;
            }
            else
            {
                at = m.On.TransformPoint(m.At);
                turn = m.On.rotation * m.Turn;
                size *= m.On.lossyScale.x < 0.99f ? m.On.lossyScale.x : 1f; // wreckage shrinks away
            }
        }

        private void Write(int v, in Mark m, Vector3 at, Quaternion turn, float size, float there)
        {
            // The mark faces along its own z; seen from the front its right is -x.
            Vector3 n = turn * Vector3.forward, up = turn * Vector3.up, right = -(turn * Vector3.right);
            at += n * Lift;
            Vector3 x = right * (size * 0.5f), y = up * (size * 0.5f);
            _positions[v] = at - x - y;
            _positions[v + 1] = at - x + y;
            _positions[v + 2] = at + x + y;
            _positions[v + 3] = at + x - y;
            float left = m.Mirrored ? 1f : 0f, corner = m.Column * Cell, row = 1f - (m.Kind + 1) * Cell;
            _places[v] = new Vector4(left, 0f, corner, row);
            _places[v + 1] = new Vector4(left, 1f, corner, row);
            _places[v + 2] = new Vector4(1f - left, 1f, corner, row);
            _places[v + 3] = new Vector4(1f - left, 0f, corner, row);
            Vector3 along = m.Mirrored ? -right : right;
            // cross(n, along) has to come out as up: Unity's cross is left-handed, n x right = -up seen from the front.
            float w = Vector3.Dot(Vector3.Cross(n, along), up) < 0f ? -1f : 1f;
            var tangent = new Vector4(along.x, along.y, along.z, w);
            var under = new Vector4(m.Under.x, m.Under.y, m.Under.z, Depths[m.Kind] / Sizes[m.Kind]);
            var around = new Vector4(m.Around.x, m.Around.y, m.Around.z, there);
            for (int k = 0; k < 4; k++)
            {
                _normals[v + k] = n;
                _tangents[v + k] = tangent;
                _under[v + k] = under;
                _around[v + k] = around;
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_mesh != null) Destroy(_mesh);
        }
    }
}

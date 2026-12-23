using System;
using System.Collections.Generic;
using Roomfire.Audio;
using Roomfire.Effects;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.Rendering;
using Random = UnityEngine.Random;

namespace Roomfire.Enemies
{
    /// <summary>The holes of tools/art/fx/breach.py: one per kind of drone (in the order of EnemyKind), and a crater for a room whose walls were not found.</summary>
    public enum BreachSize : byte { Skitter, Warden, Breacher, Floor }

    /// <summary>
    /// A drone breaks through the player's own wall (spec §4, DECISIONS 140). For as long as the warning lasts
    /// cracks run through the wall and grains and dust come out of them; then it gives way. Pieces of brick and
    /// plaster fly into the room and stay on the floor, and behind them is a real hole, as dark as the room
    /// makes it, with the drone on its way out. The hole stays a while, and another drone may use it; then the
    /// wall is whole again.
    /// The wall is only the camera's picture, so the hole is cut out of it with two sheets
    /// (Shaders/BreachMask.shader): the opening, and the wall round it, which hides a drone that is still behind.
    /// </summary>
    public sealed class WallBreach : MonoBehaviour
    {
        private enum State : byte { Idle, Cracking, Open, Going }

        /// <summary>A hole stays this long after its last drone (s).</summary>
        public const float StaySeconds = 6f;
        private const float GoSeconds = 0.9f;
        /// <summary>The sheet that hides what is behind the wall: this far behind its surface, so marks and shadows on the wall win (m).</summary>
        private const float WallBehind = 0.03f;
        /// <summary>Half that sheet's width: from the side the cavity reaches past the opening by as much (m).</summary>
        private const float WallReach = 2.4f;
        /// <summary>A scanned wall wanders by this much while it is refined: a shot this near the opening's plane is in it (m).</summary>
        private const float Near = 0.15f;
        /// <summary>A drone is out of the hole by then, and the sheet that hid it may go: it would hide one behind a corner too (s).</summary>
        private const float PassSeconds = 2.2f;
        /// <summary>The crack runs in jerks.</summary>
        private const int Jerks = 5;

        private sealed class Cut
        {
            public Mesh Inside, Opening, Cracks;
            /// <summary>The opening round the hole's middle, in the wall's plane (m).</summary>
            public Rect Frame;
        }

        private static readonly int HoleId = Shader.PropertyToID("_Hole"), ThereId = Shader.PropertyToID("_There"), GrownId = Shader.PropertyToID("_Grown");
        private static readonly string[] Names = { "S", "M", "L", "F" };
        private static readonly List<WallBreach> Holes = new List<WallBreach>(8);
        private static Cut[] _cuts;
        private static Mesh[] _pieces;
        private static Mesh _sheet;
        private static ImpactArt _art;

        private ImpactFx _fx;
        private MeshFilter _inside, _opening, _cracks;
        private MeshRenderer _insideRenderer, _openingRenderer, _cracksRenderer;
        private GameObject _wall;
        private Transform _from;
        private MaterialPropertyBlock _block;
        private AudioSource _audio;
        private Cut _cut;
        private State _state;
        private float _t, _warning, _nextCrumble, _floorY;
        private Action<WallBreach> _onOpen;

        public BreachSize Size { get; private set; }
        public int Payload { get; private set; }
        public bool IsIdle => _state == State.Idle;
        /// <summary>There is a hole and nothing on its way through it: another drone may use it.</summary>
        public bool IsFree => _state == State.Open && _onOpen == null && _t > 1.6f;
        /// <summary>The wall gives way, or a drone is on its way through the hole.</summary>
        public bool IsOpening => _onOpen != null;
        /// <summary>Half the opening's width and height (m).</summary>
        public Vector2 Half => _cut.Frame.size * 0.5f;

        public static WallBreach Create(Transform parent, ImpactFx fx)
        {
            LoadArt();
            var go = new GameObject("WallBreach");
            go.transform.SetParent(parent, false);
            var b = go.AddComponent<WallBreach>();
            b.Build(fx);
            go.SetActive(false);
            return b;
        }

        /// <summary>From a hole's middle down to its lowest edge, and to its highest and widest (m).</summary>
        public static Rect Frame(BreachSize size)
        {
            LoadArt();
            return _cuts[(int)size].Frame;
        }

        /// <summary>
        /// The wall starts to give way at <paramref name="centre"/>; <paramref name="intoRoom"/> looks into the
        /// room (up, for the floor). After <paramref name="warning"/> seconds it is open and
        /// <paramref name="onOpen"/> is called.
        /// </summary>
        public void Open(BreachSize size, Vector3 centre, Quaternion intoRoom, float floorY, float warning, int payload, Action<WallBreach> onOpen)
        {
            Size = size;
            _cut = _cuts[(int)size];
            _floorY = floorY;
            transform.SetPositionAndRotation(centre, intoRoom);
            _inside.sharedMesh = _cut.Inside;
            _opening.sharedMesh = _cut.Opening;
            _cracks.sharedMesh = _cut.Cracks;
            _state = State.Cracking;
            Wait(warning, payload, onOpen);
            Show(false, 0f, 1f);
            _wall.SetActive(false);
            gameObject.SetActive(true);
            _audio.PlayOneShot(GameSounds.Get("breakout"));
        }

        /// <summary>Another drone comes through a hole that is there (<see cref="IsFree"/>): the edge crumbles first.</summary>
        public void Again(float warning, int payload, Action<WallBreach> onOpen) => Wait(warning, payload, onOpen);

        private void Wait(float warning, int payload, Action<WallBreach> onOpen)
        {
            _warning = Mathf.Max(0.01f, warning);
            Payload = payload;
            _onOpen = onOpen;
            _t = _nextCrumble = 0f;
        }

        public void ForceClose()
        {
            Holes.Remove(this);
            _state = State.Idle;
            _onOpen = null;
            Payload = -1;
            gameObject.SetActive(false);
        }

        private void OnDestroy() => Holes.Remove(this);

        // ------------------------------------------------------------------ the hole is really there

        /// <summary>A point of a wall where there is no wall any more.</summary>
        public static bool At(Vector3 point)
        {
            foreach (var h in Holes) if (h.Covers(point)) return true;
            return false;
        }

        /// <summary>The wall is gone here because of this hole.</summary>
        public bool Covers(Vector3 point)
        {
            Vector3 p = transform.InverseTransformPoint(point);
            if (Mathf.Abs(p.z) > Near) return false;
            // The generator's outline: a rounded box; one that stands on the floor has straight sides below the middle.
            float x = Mathf.Abs(p.x - _cut.Frame.center.x) / (Half.x * 0.93f), y = Mathf.Abs(p.y - _cut.Frame.center.y) / (Half.y * 0.95f);
            if (p.y < 0f && (Size == BreachSize.Skitter || Size == BreachSize.Breacher)) return x < 1f && y < 1.06f;
            return Mathf.Pow(x, 2.7f) + Mathf.Pow(y, 2.7f) < 1f;
        }

        /// <summary>A hole of this frame at <paramref name="centre"/> would run into one that is there or on its way.</summary>
        public bool Touches(Vector3 centre, Rect frame)
        {
            if (IsIdle) return false;
            Vector3 p = transform.InverseTransformPoint(centre);
            return Mathf.Abs(p.z) < 0.5f && Mathf.Abs(p.x) < Half.x + frame.width * 0.5f + 0.1f && Mathf.Abs(p.y) < Half.y + frame.height * 0.5f + 0.1f;
        }

        // ------------------------------------------------------------------ what happens

        private void Update()
        {
            _t += Time.deltaTime;
            switch (_state)
            {
                case State.Cracking:
                {
                    float k = Mathf.Clamp01(_t / _warning), jerk = k * Jerks;
                    float grown = (Mathf.Floor(jerk) + Mathf.Min(1f, (jerk - Mathf.Floor(jerk)) * 3f)) / Jerks;
                    Show(false, grown * 1.05f, 1f);
                    // Out of the cracks: nearer the edge the further they have run.
                    Crumble(Mathf.Lerp(0.12f, 0.05f, k), Mathf.Lerp(0.15f, 0.95f, grown));
                    if (k >= 1f) Burst();
                    break;
                }
                case State.Open:
                    if (_onOpen != null)
                    {
                        Crumble(0.1f, 1f);
                        if (_t >= _warning) Let();
                    }
                    else if (_t >= StaySeconds) { _state = State.Going; _t = 0f; }
                    else if (_t > PassSeconds) _wall.SetActive(false);
                    break;
                case State.Going:
                    if (_t >= GoSeconds) ForceClose();
                    else Show(true, 1.05f, 1f - _t / GoSeconds);
                    break;
            }
        }

        private void Burst()
        {
            _state = State.Open;
            Holes.Add(this);
            Show(true, 1.05f, 1f);
            if (ImpactDecals.Instance != null) ImpactDecals.Instance.ReleaseIn(this);
            _fx.BreakThrough(transform, Half);
            Throw();
            Let();
        }

        private void Let()
        {
            var open = _onOpen;
            _onOpen = null;
            _t = 0f;
            _wall.SetActive(true);
            open?.Invoke(this);
        }

        /// <summary>Grains and dust from somewhere on the ring at <paramref name="reach"/> of the opening, every <paramref name="every"/> seconds or so.</summary>
        private void Crumble(float every, float reach)
        {
            if (_t < _nextCrumble) return;
            _nextCrumble = _t + every * Random.Range(0.6f, 1.4f);
            float a = Random.Range(0f, Mathf.PI * 2f);
            Vector2 at = _cut.Frame.center + new Vector2(Mathf.Cos(a) * Half.x, Mathf.Sin(a) * Half.y) * (reach * Random.Range(0.75f, 1f));
            _fx.Crumble(transform.TransformPoint(at.x, at.y, 0.01f), transform.forward);
        }

        /// <summary>The wall that was here, in pieces: out into the room and down.</summary>
        private void Throw()
        {
            if (_fx.Debris == null) return;
            int count = Size == BreachSize.Breacher ? 11 : Size == BreachSize.Warden ? 7 : 6;
            bool floor = Size == BreachSize.Floor;
            for (int i = 0; i < count; i++)
            {
                // The big hole throws the big ones too.
                int first = i < count / 3 && (Size == BreachSize.Breacher || i == 0) ? 0 : i < count * 2 / 3 ? 3 : 6;
                var mesh = _pieces[first + Random.Range(0, 3)];
                Vector2 at = Vector2.Scale(Random.insideUnitCircle * 0.75f, Half);
                _from.SetPositionAndRotation(transform.TransformPoint(at.x, at.y, floor ? 0.12f : 0.1f),
                                             transform.rotation * Quaternion.Euler(Random.Range(-25f, 25f), Random.Range(-25f, 25f), Random.Range(0f, 360f)));
                Vector3 aside = transform.TransformDirection(at.x / Half.x, at.y / Half.y, 0f);
                Vector3 way = floor ? Vector3.up * Random.Range(2f, 3.2f) + aside.normalized * Random.Range(0.9f, 1.8f)
                                    : transform.forward * Random.Range(1.1f, 2.7f) + aside * Random.Range(0.3f, 0.9f) + Vector3.up * Random.Range(0.1f, 1.1f);
                _fx.Debris.Throw(mesh, _art.BreachPiece, _from, mesh.bounds, way, Random.insideUnitSphere * 9f, _floorY, 0f, steel: false);
            }
        }

        private void Show(bool open, float grown, float there)
        {
            _inside.gameObject.SetActive(open);
            _opening.gameObject.SetActive(open);
            _block.SetVector(HoleId, new Vector4(Half.x * 0.93f, Half.y * 0.95f, 1f, 0f));
            _block.SetFloat(ThereId, there);
            _block.SetFloat(GrownId, grown);
            _insideRenderer.SetPropertyBlock(_block);
            _openingRenderer.SetPropertyBlock(_block);
            _cracksRenderer.SetPropertyBlock(_block);
        }

        // ------------------------------------------------------------------ setup

        private void Build(ImpactFx fx)
        {
            _fx = fx;
            _block = new MaterialPropertyBlock();
            _opening = Part("Opening", _art != null ? _art.BreachOpening : null, out _openingRenderer);
            _wall = Part("Wall", _art != null ? _art.BreachWall : null, out _).gameObject;
            _wall.GetComponent<MeshFilter>().sharedMesh = _sheet;
            _wall.transform.localPosition = new Vector3(0f, 0f, -WallBehind);
            _inside = Part("Inside", _art != null ? _art.Breach : null, out _insideRenderer);
            _cracks = Part("Cracks", _art != null ? _art.BreachCracks : null, out _cracksRenderer);
            // Shapes from the start, and one piece that never shows: the rehearsal draws only what it finds (DECISIONS 165).
            _inside.sharedMesh = _cuts[0].Inside;
            _opening.sharedMesh = _cuts[0].Opening;
            _cracks.sharedMesh = _cuts[0].Cracks;
            var piece = Part("Piece", _art != null ? _art.BreachPiece : null, out _);
            piece.sharedMesh = _pieces[0];
            piece.gameObject.SetActive(false);
            _from = new GameObject("From").transform;
            _from.SetParent(transform, false);
            _audio = gameObject.AddComponent<AudioSource>();
            RoomSounds.Place(_audio);
        }

        private MeshFilter Part(string name, Material material, out MeshRenderer renderer)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var filter = go.AddComponent<MeshFilter>();
            renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return filter;
        }

        private static void LoadArt()
        {
            if (_cuts != null && _sheet != null) return;
            _art = ImpactArt.Load();
            var meshes = new Dictionary<string, Mesh>();
            if (_art != null && _art.BreachModel != null)
                foreach (var f in _art.BreachModel.GetComponentsInChildren<MeshFilter>(true)) meshes[f.name] = f.sharedMesh;
            _cuts = new Cut[Names.Length];
            for (int i = 0; i < Names.Length; i++)
            {
                var b = Mesh(meshes, "Cover_" + Names[i]).bounds;
                _cuts[i] = new Cut
                {
                    Inside = Mesh(meshes, "Breach_" + Names[i]), Opening = Mesh(meshes, "Cover_" + Names[i]), Cracks = Mesh(meshes, "Cracks_" + Names[i]),
                    Frame = new Rect(b.min.x, b.min.y, b.size.x, b.size.y),
                };
            }
            _pieces = new Mesh[9];
            for (int i = 0; i < _pieces.Length; i++) _pieces[i] = Mesh(meshes, "Chunk" + i);
            _sheet = new Mesh
            {
                name = "BreachWall",
                vertices = new[] { new Vector3(-WallReach, -WallReach), new Vector3(-WallReach, WallReach), new Vector3(WallReach, WallReach), new Vector3(WallReach, -WallReach) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
            };
        }

        private static Mesh Mesh(Dictionary<string, Mesh> from, string name)
        {
            if (from.TryGetValue(name, out var m)) return m;
            Debug.LogError("[ROOMFIRE] The breach has no " + name + " (tools/art/fx/breach.py)");
            return new Mesh { name = name, bounds = new Bounds(Vector3.zero, Vector3.one * 0.5f) };
        }
    }
}

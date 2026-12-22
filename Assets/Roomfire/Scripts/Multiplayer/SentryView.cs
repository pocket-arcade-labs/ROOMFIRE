using System.Collections.Generic;
using Roomfire.Core;
using Roomfire.Effects;
using Roomfire.Enemies;
using UnityEngine;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// The turret of a Sentry Drop as every phone shows it (spec §6, DECISIONS 142). It comes down ahead of
    /// whoever called it, brings its gun to bear, turns to the nearest enemy in range and fires; when its half
    /// minute is over it powers down and falls apart. The host alone decides who is hurt (<see cref="Sentry"/>).
    /// Whom it looks at is worked out here, by the same measure, so nothing has to be sent.
    /// It stands in the room's shared space: a player who scans the origin again sees it where the others do.
    /// </summary>
    public sealed class SentryView : MonoBehaviour, IHittable
    {
        private const float DropSeconds = 0.42f, DropFrom = 1.5f, WakeAt = 0.62f, PowerDownSeconds = 0.9f;
        /// <summary>How far the gun can lift and sink before it meets its own mount (degrees); parked, it points up.</summary>
        private const float PitchUp = 32f, PitchDown = 10f;
        private const float TurnSpeed = 340f, OnTarget = 9f;
        private const float Recoil = 0.014f, TracerSeconds = 0.05f;
        private const int RingPoints = 48;
        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        private readonly List<MeshFilter> _parts = new List<MeshFilter>();
        private readonly Vector3[] _ringScratch = new Vector3[RingPoints];
        private ImpactFx _fx;
        private Transform _head, _gun, _muzzle;
        private Vector3 _gunRest;
        private MeshRenderer _light;
        private MaterialPropertyBlock _glow;
        private BlobShadow _shadow;
        private LineRenderer _ring, _tracer;
        private float _age, _heading, _yaw, _pitch, _yawSpeed, _pitchSpeed, _recoil, _recoilSpeed, _nextShot, _tracerUntil, _lit = -1f;
        private bool _landed, _off, _found, _ally;
        private Vector3 _target;
        private Color _colour;

        public int Owner { get; private set; }
        public Team Team { get; private set; }
        /// <summary>Its place on the floor in shared space.</summary>
        public V3 Place { get; private set; }
        public bool IsIdle => !gameObject.activeSelf;
        /// <summary>It is on this phone's player.</summary>
        public bool AtMe { get; private set; }
        public int Shots { get; private set; }
        /// <summary>Where the gun points (tests).</summary>
        internal Vector3 Aim => _gun.forward;
        internal Vector3 MuzzleAt => _muzzle.position;

        public SurfaceKind Surface => SurfaceKind.Metal;

        /// <summary>One turret, put away until <see cref="Deploy"/>; null without its art.</summary>
        public static SentryView Create(Transform parent, ImpactFx fx)
        {
            var art = GearArt.Load();
            if (art == null || art.Sentry == null || fx == null) return null;
            var go = new GameObject("Sentry") { layer = Layers.Enemy };
            go.transform.SetParent(parent, false);
            var s = go.AddComponent<SentryView>();
            s._fx = fx;
            s.Build(art.Sentry);
            go.SetActive(false);
            return s;
        }

        private void Build(GameObject model)
        {
            var body = Instantiate(model, transform).transform;
            body.name = "Model";
            RuntimeMaterials.SetLayerRecursive(body.gameObject, Layers.Enemy);
            Transform Named(string name)
            {
                var t = body.Find(name);
                if (t == null) throw new System.InvalidOperationException("the turret has no part " + name);
                return t;
            }
            // The imported parts keep the turn the import gave them, under pivots that have none.
            Transform Pivot(string name, Transform part, Transform under)
            {
                var p = new GameObject(name).transform;
                p.SetParent(under, false);
                p.SetPositionAndRotation(part.position, transform.rotation);
                part.SetParent(p, true);
                return p;
            }
            Named("Base");
            Transform head = Named("Head"), gun = Named("Gun"), light = Named("Light");
            _muzzle = Named("Muzzle");
            _head = Pivot("Yaw", head, body);
            _gun = Pivot("Pitch", gun, _head);
            _muzzle.SetParent(_gun, true);
            light.SetParent(_gun, true);
            _light = light.GetComponent<MeshRenderer>();
            _gunRest = _gun.localPosition;
            foreach (var part in body.GetComponentsInChildren<MeshFilter>())
            {
                var r = part.GetComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (r != _light) _parts.Add(part);
            }
            // Cover to hide behind: what stops a shot is the hub, the gun and the legs near them.
            var solid = gameObject.AddComponent<CapsuleCollider>();
            solid.center = new Vector3(0f, 0.28f, 0f);
            solid.radius = 0.15f;
            solid.height = 0.56f;
            _glow = new MaterialPropertyBlock();
            _shadow = new BlobShadow(transform, Layers.Enemy, 0.19f);
            _ring = MpFlow.CreateLine("SentryRange", transform, Color.white, 0.02f, RingPoints, true);
            _tracer = MpFlow.CreateLine("SentryTracer", transform, new Color(1f, 0.82f, 0.52f, 0.9f), 0.007f, 2, false);
            _tracer.endWidth = 0.003f;
        }

        /// <summary>It comes down at <paramref name="at"/> (shared space, on the floor), facing <paramref name="yaw"/> degrees.</summary>
        public void Deploy(int owner, Team team, V3 at, float yaw, bool ally, Color colour)
        {
            Owner = owner;
            Team = team;
            Place = at;
            Shots = 0;
            AtMe = false;
            _heading = yaw;
            _colour = colour;
            _ally = ally;
            _age = _yaw = _yawSpeed = _pitchSpeed = _recoil = _recoilSpeed = _nextShot = _tracerUntil = 0f;
            _pitch = PitchUp;
            _landed = _off = _found = false;
            _tracer.enabled = _ring.enabled = false;
            Shine(0f);
            Stand(DropFrom);
            Pose();
            gameObject.SetActive(true);
        }

        /// <summary>Whom it sees now, in this phone's space.</summary>
        public void Look(bool found, Vector3 at, bool me)
        {
            _found = found;
            _target = at;
            AtMe = found && me && _age >= Sentry.DeploySeconds && !_off;
        }

        /// <summary>Gone at once: the match is over.</summary>
        public void Remove()
        {
            AtMe = false;
            var marks = Roomfire.Weapons.ImpactDecals.Instance;
            if (marks != null) marks.ReleaseUnder(transform);
            gameObject.SetActive(false);
        }

        private void Update()
        {
            _age += Time.deltaTime;
            if (_age >= Killstreaks.SentrySeconds + PowerDownSeconds) { FallApart(); return; }

            float k = Mathf.Min(1f, _age / DropSeconds);
            Stand(DropFrom * (1f - k * k));
            if (!_landed && k >= 1f)
            {
                _landed = true;
                _fx.Thud(transform.position, 0.3f);
                _fx.Sounds.At("sentrydrop", transform.position);
                _pitchSpeed = -160f; // the gun nods as the legs take the weight
            }
            if (!_off && _age >= Killstreaks.SentrySeconds)
            {
                _off = true;
                AtMe = false;
                _fx.Sounds.At("powerdown", transform.position, 0.9f, 1.15f);
            }

            float yaw = 0f, pitch = PitchUp;
            bool awake = _age >= WakeAt && !_off;
            if (_off) { yaw = _yaw; pitch = -PitchDown; }
            else if (awake && _found)
            {
                Vector3 to = transform.InverseTransformPoint(_target) - (_head.localPosition + _gunRest);
                yaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                pitch = Mathf.Clamp(Mathf.Atan2(to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg, -PitchDown, PitchUp);
            }
            else if (awake) { yaw = 42f * Mathf.Sin((_age - WakeAt) * 0.9f); pitch = 3f; } // nobody: it looks about
            _yaw = Mathf.SmoothDampAngle(_yaw, yaw, ref _yawSpeed, 0.10f, TurnSpeed);
            _pitch = Mathf.SmoothDamp(_pitch, pitch, ref _pitchSpeed, _off ? 0.22f : 0.10f, TurnSpeed);
            _recoil = Mathf.SmoothDamp(_recoil, 0f, ref _recoilSpeed, 0.05f);
            Pose();

            float full = awake ? Mathf.Clamp01((_age - WakeAt) / 0.12f) : 0f;
            Shine(full);
            if (awake && _found && _age >= Sentry.DeploySeconds && _age >= _nextShot && Mathf.Abs(Mathf.DeltaAngle(_yaw, yaw)) < OnTarget) Fire();
            if (_tracer.enabled && _age >= _tracerUntil) _tracer.enabled = false;
            DrawRange(_landed ? Mathf.Clamp01((_age - DropSeconds) / 0.35f) : 0f);
        }

        private void Stand(float lift)
        {
            Vector3 floor = SharedOrigin.ToWorld(SharedOrigin.ToVector3(Place));
            transform.SetPositionAndRotation(floor + Vector3.up * lift, SharedOrigin.ToWorld(Quaternion.Euler(0f, _heading, 0f)));
            _shadow.Place(transform, floor.y, lift, 1f, 0.45f); // three thin legs: most of the light gets under it
        }

        private void Pose()
        {
            _head.localRotation = Quaternion.Euler(0f, _yaw, 0f);
            var up = Quaternion.Euler(-_pitch, 0f, 0f);
            _gun.localRotation = up;
            _gun.localPosition = _gunRest + up * Vector3.back * _recoil;
        }

        private void Fire()
        {
            _nextShot = _age + (float)Sentry.ShotInterval;
            Shots++;
            Vector3 from = _muzzle.position, to = _target + Random.insideUnitSphere * 0.06f, way = (to - from).normalized;
            _recoil = Recoil;
            _recoilSpeed = 0f;
            _fx.Muzzle(from, way);
            _fx.Sounds.At("shot_Smg", from, 0.8f, 1.12f);
            _tracer.SetPosition(0, from + way * 0.06f);
            _tracer.SetPosition(1, to);
            _tracer.enabled = true;
            _tracerUntil = _age + TracerSeconds;
        }

        private void Shine(float level)
        {
            if (Mathf.Abs(level - _lit) < 0.01f) return;
            _lit = level;
            _glow.SetColor(EmissionId, _colour * (1.5f * level));
            _light.SetPropertyBlock(_glow);
        }

        /// <summary>How far it reaches, on the floor: a smooth ring for your side's, a toothed one for the other's.</summary>
        private void DrawRange(float grown)
        {
            _ring.enabled = grown > 0.02f && !_off;
            if (!_ring.enabled) return;
            _ring.startColor = _ring.endColor = _colour;
            for (int i = 0; i < RingPoints; i++)
            {
                float a = i * (Mathf.PI * 2f / RingPoints), r = Sentry.Range * grown * (_ally || (i & 1) == 0 ? 1f : 0.96f);
                _ringScratch[i] = SharedOrigin.ToWorld(new Vector3(Place.X + Mathf.Cos(a) * r, Place.Y + 0.01f, Place.Z + Mathf.Sin(a) * r));
            }
            _ring.SetPositions(_ringScratch);
        }

        /// <summary>It is no use to anyone after its time: the charge in its hub breaks it up.</summary>
        private void FallApart()
        {
            float floor = SharedOrigin.ToWorld(SharedOrigin.ToVector3(Place)).y;
            _fx.Burst(_gun.position, 0.8f);
            foreach (var part in _parts)
            {
                var r = part.GetComponent<MeshRenderer>();
                Vector3 away = r.bounds.center - (transform.position + Vector3.up * 0.25f);
                _fx.Debris.Throw(part.sharedMesh, r.sharedMaterial, part.transform, part.sharedMesh.bounds,
                                 away.normalized * 0.7f + Vector3.up * Random.Range(0.8f, 1.5f), Random.insideUnitSphere * 5f, floor, 1.8f);
            }
            Remove();
        }

        /// <summary>A shot at it rings on its armour; it cannot be destroyed.</summary>
        public void OnHit(in HitInfo hit)
        {
            Vector3 from = hit.Point - hit.Direction * 0.3f, middle = transform.position + Vector3.up * 0.4f;
            if (!Trace(from, hit.Direction, out Vector3 point, out Vector3 normal, out Transform part) &&
                !Trace(from, (middle - from).normalized, out point, out normal, out part))
            {
                point = hit.Point;
                normal = hit.Normal;
            }
            _fx.Metal(point, normal, hit.Direction, part, false);
            _yawSpeed += Vector3.Dot(Vector3.Cross(point - transform.position, hit.Direction), Vector3.up) * 260f;
        }

        private bool Trace(Vector3 from, Vector3 way, out Vector3 point, out Vector3 normal, out Transform part)
        {
            float best = 1.5f;
            normal = default;
            part = null;
            foreach (var p in _parts)
            {
                var trace = MeshTrace.For(p.sharedMesh);
                var t = p.transform;
                if (trace == null || !trace.Raycast(t.InverseTransformPoint(from), t.InverseTransformDirection(way), best, out float d, out Vector3 n)) continue;
                best = d;
                part = t;
                normal = t.TransformDirection(n);
            }
            point = from + way * best;
            return part != null;
        }
    }
}

using System;
using System.Collections.Generic;
using Roomfire.Core;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Roomfire.Enemies
{
    /// <summary>What a drone's body is doing this frame, for its rig.</summary>
    public struct EnemyMotion
    {
        public float FloorY;
        /// <summary>What it is looking at: the player's head.</summary>
        public Vector3 LookAt;
        /// <summary>0..1 through the wind-up of an attack, or -1.</summary>
        public float Windup;
    }

    /// <summary>
    /// Moves a drone's parts from code (DECISIONS 130). The models are flat lists of parts, each with its
    /// origin at its joint (tools/art/blender/drones/designs.py), posed here every frame from how the body
    /// moved: feet that stay planted and step ahead, rotors that lean into the turn, a ram that draws back
    /// and drives home on the hit. A hit pushes the body, a part that has taken enough comes off, and at
    /// zero health the whole machine goes to the <see cref="DebrisField"/> in pieces. Nothing here decides
    /// damage; the marks and pieces follow what <see cref="Enemy"/> was told.
    /// </summary>
    public sealed class EnemyRig
    {
        /// <summary>Part and point names every model must have, as designs.py writes them (EnemyRigTests checks the imports).</summary>
        public static string[] PartsOf(EnemyKind kind)
        {
            switch (kind)
            {
                case EnemyKind.Skitter:
                    return new[] { "Body", "Telegraph", "LegFR_Upper", "LegFR_Lower", "LegFL_Upper", "LegFL_Lower", "LegBR_Upper", "LegBR_Lower", "LegBL_Upper", "LegBL_Lower" };
                case EnemyKind.Warden:
                    return new[] { "Body", "Telegraph", "FanR", "RotorR", "FanL", "RotorL" };
                default:
                    return new[]
                    {
                        "Pelvis", "Body", "WeakPoint", "Armour", "Telegraph", "Head", "ArmR", "RamHead", "ArmL",
                        "LegR_Upper", "LegR_Lower", "LegR_Foot", "LegL_Upper", "LegL_Lower", "LegL_Foot",
                    };
            }
        }

        public static string[] PointsOf(EnemyKind kind)
        {
            switch (kind)
            {
                case EnemyKind.Skitter: return new[] { "FootFR", "FootFL", "FootBR", "FootBL" };
                case EnemyKind.Warden: return new[] { "Muzzle" };
                default: return new[] { "SoleR", "SoleL" };
            }
        }

        private sealed class Part
        {
            public string Name;
            public Transform T;
            public MeshRenderer Renderer;
            public Mesh Mesh;
            public Bounds Bounds;
            public Vector3 Rest;
            /// <summary>Damage it stands before it comes off; 0: only with the whole drone.</summary>
            public float Holds;
            public float Taken;
            public bool Off;
            /// <summary>A collider of its own, for a part that moves out of the drone's: shots would pass through what the player sees.</summary>
            public BoxCollider Box;
        }

        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor"), BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly string[] Corners = { "FR", "FL", "BR", "BL" };

        private readonly EnemyKind _kind;
        private readonly Transform _root;
        private readonly float _bodyHeight;
        private readonly List<Part> _parts = new List<Part>();
        private readonly Part _body, _sensor;
        private readonly Part[] _upper, _lower, _foot;            // legs, in the gait's order
        private readonly Part[] _fan, _rotor;                     // Warden: right, left
        private readonly Part _pelvis, _core, _armour, _headPart, _armR, _ram, _armL;
        private readonly Limb[] _legs;
        private readonly Gait _gait;
        private readonly Vector3[] _ankle;          // Breacher: ankle over the sole, at rest
        private readonly Vector3 _muzzle;
        private readonly MaterialPropertyBlock _glow = new MaterialPropertyBlock(), _shade = new MaterialPropertyBlock();

        private Vector3 _lastPosition, _velocity;
        private Quaternion _lastRotation = Quaternion.identity;
        private float _turn, _time, _spin, _strike = 10f, _hurt, _lastGlow = -1f, _lastCore = -1f, _light = 1f;
        private Spring _push, _tilt;                // body offset (m) and lean (degrees about x, y, z)
        private int _lost;
        private Quaternion _head = Quaternion.identity;

        /// <summary>A foot of a heavy drone came down: where.</summary>
        public event Action<Vector3> Stepped;

        public EnemyRig(EnemyKind kind, Transform root, Transform model, float bodyHeight)
        {
            _kind = kind;
            _root = root;
            _bodyHeight = bodyHeight;
            foreach (var name in PartsOf(kind))
            {
                var t = model.Find(name);
                if (t == null) throw new InvalidOperationException(kind + " model has no part " + name);
                var p = new Part { Name = name, T = t, Rest = t.localPosition, Renderer = t.GetComponent<MeshRenderer>(), Mesh = t.GetComponent<MeshFilter>().sharedMesh };
                p.Bounds = p.Mesh.bounds;
                _parts.Add(p);
            }
            _body = Named("Body");
            _sensor = Named("Telegraph");
            Vector3 Point(string name)
            {
                var t = model.Find(name);
                if (t == null) throw new InvalidOperationException(kind + " model has no point " + name);
                return t.localPosition;
            }

            switch (kind)
            {
                case EnemyKind.Skitter:
                {
                    _legs = new Limb[4];
                    _upper = new Part[4];
                    _lower = new Part[4];
                    var feet = new Vector3[4];
                    for (int i = 0; i < 4; i++)
                    {
                        feet[i] = Point("Foot" + Corners[i]);
                        _upper[i] = Named("Leg" + Corners[i] + "_Upper");
                        _lower[i] = Named("Leg" + Corners[i] + "_Lower");
                        _legs[i] = new Limb(_upper[i].Rest, _lower[i].Rest, feet[i]);
                        _upper[i].Holds = 16f;
                        _lower[i].Holds = 12f;
                    }
                    _gait = new Gait(feet, new[] { 0f, 0.5f, 0.5f, 0f }, 0.30f, 0.5f, 0.035f, 0.16f, 3.2f); // a trot: opposite corners together
                    break;
                }
                case EnemyKind.Warden:
                    _muzzle = Point("Muzzle");
                    _fan = new[] { Named("FanR"), Named("FanL") };
                    _rotor = new[] { Named("RotorR"), Named("RotorL") };
                    break;
                default:
                {
                    _legs = new Limb[2];
                    _upper = new Part[2];
                    _lower = new Part[2];
                    _foot = new Part[2];
                    _ankle = new Vector3[2];
                    var soles = new Vector3[2];
                    for (int i = 0; i < 2; i++)
                    {
                        string side = i == 0 ? "LegR_" : "LegL_";
                        soles[i] = Point(i == 0 ? "SoleR" : "SoleL");
                        _upper[i] = Named(side + "Upper");
                        _lower[i] = Named(side + "Lower");
                        _foot[i] = Named(side + "Foot");
                        _legs[i] = new Limb(_upper[i].Rest, _lower[i].Rest, _foot[i].Rest);
                        _ankle[i] = _foot[i].Rest - soles[i];
                    }
                    _pelvis = Named("Pelvis");
                    _core = Named("WeakPoint");
                    _armour = Named("Armour");
                    _headPart = Named("Head");
                    _armR = Named("ArmR");
                    _ram = Named("RamHead");
                    _armL = Named("ArmL");
                    _headPart.Holds = 130f;
                    _armL.Holds = 170f;
                    foreach (var p in new[] { _headPart, _armour, _armL, _armR, _ram, _foot[0], _foot[1] }) p.Box = Solid(p);
                    _gait = new Gait(soles, new[] { 0f, 0.5f }, 0.62f, 0.40f, 0.085f, 0.17f, 0.75f);
                    break;
                }
            }
        }

        private Part Named(string name)
        {
            foreach (var p in _parts) if (p.Name == name) return p;
            return null;
        }

        private static BoxCollider Solid(Part p)
        {
            var box = p.T.gameObject.AddComponent<BoxCollider>();
            box.center = p.Bounds.center;
            box.size = p.Bounds.size;
            return box;
        }

        /// <summary>The gun's mouth in the world; the drone fires from what the player sees.</summary>
        public Vector3 Muzzle => _body.T.TransformPoint(_muzzle - _body.Rest);

        /// <summary>The share of the room's light that reaches it: little while it is still inside the wall. What glows, glows.</summary>
        public void Shade(float light)
        {
            light = Mathf.Clamp01(light);
            if (light == _light) return;
            _light = light;
            Color dim = new Color(light, light, light).gamma;
            foreach (var p in _parts)
            {
                if (p == _sensor || p == _core) continue;
                if (light < 1f) _shade.SetColor(BaseColorId, p.Renderer.sharedMaterial.GetColor(BaseColorId) * dim);
                p.Renderer.SetPropertyBlock(light < 1f ? _shade : null);
            }
        }

        /// <summary>Whole again, for a drone about to come through the wall.</summary>
        public void Restore(float floorY)
        {
            foreach (var p in _parts)
            {
                p.Off = false;
                p.Taken = 0f;
                p.Renderer.enabled = true;
                if (p.Box != null) p.Box.enabled = true;
                p.T.localPosition = p.Rest;
                p.T.localRotation = Quaternion.identity;
            }
            _lost = 0;
            _strike = 10f;
            _hurt = 0f;
            _push = _tilt = default;
            _velocity = Vector3.zero;
            _turn = 0f;
            _time = Random.value * 10f;
            _head = Quaternion.identity;
            _lastPosition = _root.position;
            _lastRotation = _root.rotation;
            _gait?.Reset(_root.position, _root.rotation, floorY);
            _lastGlow = _lastCore = -1f;
        }

        // ------------------------------------------------------------------ each frame

        public void Tick(float dt, in EnemyMotion m)
        {
            if (dt <= 0f) return;
            _time += dt;
            _strike += dt;
            _hurt = Mathf.Max(0f, _hurt - dt * 5f);
            Vector3 position = _root.position;
            Quaternion rotation = _root.rotation;
            Vector3 moved = position - _lastPosition;
            float yaw = Mathf.DeltaAngle(_lastRotation.eulerAngles.y, rotation.eulerAngles.y) * Mathf.Deg2Rad;
            _lastPosition = position;
            _lastRotation = rotation;
            Vector3 velocity = moved / dt;
            Vector3 before = _velocity;
            _velocity = Vector3.Lerp(_velocity, velocity, 1f - Mathf.Exp(-dt * 14f));
            _turn = Mathf.Lerp(_turn, yaw / dt, 1f - Mathf.Exp(-dt * 14f));
            _push.Tick(dt, _kind == EnemyKind.Breacher ? 13f : 22f, 0.55f);
            _tilt.Tick(dt, _kind == EnemyKind.Breacher ? 11f : 18f, 0.45f);

            Vector3 local = Quaternion.Inverse(rotation) * _velocity;
            Vector3 surge = Quaternion.Inverse(rotation) * ((_velocity - before) / dt);
            switch (_kind)
            {
                case EnemyKind.Skitter: Skitter(dt, position, rotation, velocity, local, surge, yaw / dt, in m); break;
                case EnemyKind.Warden: Warden(dt, local, in m); break;
                default: Breacher(dt, position, rotation, velocity, local, yaw / dt, in m); break;
            }
            Lights(in m);
        }

        private void Skitter(float dt, Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 local, Vector3 surge, float turn, in EnemyMotion m)
        {
            _gait.Step(dt, position, rotation, velocity, turn, m.FloorY);
            float go = _gait.Moving, cycle = _gait.Phase * Mathf.PI * 2f;
            // Runs nose down; rocks from one pair of legs to the other; squats when it pulls away or brakes.
            Vector3 lean = _tilt.Value + new Vector3(
                Mathf.Clamp(local.z * 3.2f - surge.z * 0.35f, -11f, 11f),
                Mathf.Sin(cycle) * 1.6f * go,
                Mathf.Clamp(-_turn * 1.6f, -8f, 8f) + Mathf.Cos(cycle) * 2.2f * go);
            Vector3 at = _push.Value + new Vector3(0f, Mathf.Cos(cycle * 2f) * 0.005f * go + Mathf.Sin(_time * 2.1f) * 0.0025f * (1f - go), 0f);
            Quaternion turned = Quaternion.Euler(lean);
            Place(_body, at, turned);
            Place(_sensor, at, turned);
            for (int i = 0; i < 4; i++)
                if (_gait.Landed(i)) Stepped?.Invoke(_gait[i]);

            // Off the floor (jumping out of the wall, bumped back) the legs hang where they belong under the body.
            float air = Mathf.Clamp01((position.y - m.FloorY - _bodyHeight) / 0.06f);
            Quaternion back = Quaternion.Inverse(rotation);
            for (int i = 0; i < 4; i++)
            {
                ref readonly Limb leg = ref _legs[i];
                Vector3 hip = at + turned * leg.Hip;
                Vector3 target = Vector3.Lerp(back * (_gait[i] - position), at + turned * (leg.Foot * 0.92f), air);
                Vector3 outward = new Vector3(leg.Foot.x, 0f, leg.Foot.z).normalized;
                leg.Reach(hip, target, Vector3.up + outward * 0.25f, out Vector3 knee, out _, out Quaternion upper, out Quaternion lower);
                Set(_upper[i], hip, upper);
                Set(_lower[i], knee, lower);
            }
        }

        private void Warden(float dt, Vector3 local, in EnemyMotion m)
        {
            // Leans the way it flies, as a machine held up by its fans must.
            Vector3 lean = _tilt.Value + new Vector3(Mathf.Clamp(local.z * 11f, -15f, 15f), 0f, Mathf.Clamp(-local.x * 15f, -17f, 17f));
            lean += new Vector3(Mathf.Sin(_time * 2.7f) * 0.8f, 0f, Mathf.Sin(_time * 1.9f + 1f) * 1.1f);
            if (m.Windup >= 0f) lean += Random.insideUnitSphere * (0.7f * m.Windup); // the charge shakes it
            Vector3 at = _push.Value;
            Quaternion turned = Quaternion.Euler(lean);
            Place(_body, at, turned);
            Place(_sensor, at, turned);
            _spin = Mathf.Repeat(_spin + dt * (1720f + 260f * local.magnitude), 360f);
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? 1f : -1f;                      // right, left
                Part fan = _fan[i], rotor = _rotor[i];
                float swivel = Mathf.Clamp(local.z * 14f, -20f, 20f) + Mathf.Clamp(_turn * side * -7f, -14f, 14f);
                Quaternion q = turned * Quaternion.Euler(swivel, 0f, 0f);
                Vector3 hub = at + turned * fan.Rest;
                Set(fan, hub, q);
                Set(rotor, hub + q * (rotor.Rest - fan.Rest), q * Quaternion.Euler(0f, _spin * side, 0f));
            }
        }

        private void Breacher(float dt, Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 local, float turn, in EnemyMotion m)
        {
            _gait.Step(dt, position, rotation, velocity, turn, m.FloorY);
            float go = _gait.Moving, cycle = _gait.Phase * Mathf.PI * 2f;
            for (int i = 0; i < 2; i++)
            {
                if (!_gait.Landed(i)) continue;
                _push.Velocity += new Vector3(0f, -0.16f, 0f);       // the weight comes down on that foot
                Stepped?.Invoke(_gait[i]);
            }

            // Weight over the standing foot (the right one swings in the first 0.4 of the cycle), hips dropping between steps.
            float weight = -Mathf.Sin(cycle + 0.3f) * go;
            float dip = (-0.022f - 0.012f * Mathf.Cos(cycle * 2f)) * go;
            Strike(in m, out float drawn, out float driven);
            Vector3 hips = _push.Value * 0.6f + new Vector3(weight * 0.034f, dip - 0.03f * drawn - 0.02f * driven, -0.05f * drawn + 0.11f * driven);
            Quaternion hipTurn = Quaternion.Euler(0f, weight * 4f - 7f * drawn + 8f * driven, weight * -2.2f);
            Place(_pelvis, hips, hipTurn);

            Vector3 waist = hips + hipTurn * _body.Rest;
            Quaternion trunk = hipTurn * Quaternion.Euler(_tilt.Value + new Vector3(2.5f * go - 6f * drawn + 9f * driven, weight * -7f - 13f * drawn + 20f * driven, weight * 2.6f));
            Carry(_body, waist, trunk);
            Carry(_core, waist, trunk);
            Carry(_armour, waist, trunk);
            Carry(_sensor, waist, trunk);

            // The head stays on the player while the body rolls under it.
            Vector3 neck = waist + trunk * (_headPart.Rest - _body.Rest);
            Vector3 look = Quaternion.Inverse(rotation) * (m.LookAt - position) - neck;
            float headYaw = Mathf.Clamp(Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg, -65f, 65f);
            float headPitch = Mathf.Clamp(-Mathf.Atan2(look.y, new Vector2(look.x, look.z).magnitude) * Mathf.Rad2Deg, -28f, 22f);
            _head = Quaternion.RotateTowards(_head, Quaternion.Euler(headPitch, headYaw, 0f), 150f * dt);
            Set(_headPart, neck, Quaternion.Slerp(trunk, Quaternion.identity, 0.7f) * _head);

            // Right arm: the ram. Drawn back and up, then driven down the line of the body; its head runs out at the end.
            Vector3 shoulder = waist + trunk * (_armR.Rest - _body.Rest);
            Quaternion swing = trunk * Quaternion.Euler(weight * 7f + 34f * drawn - 24f * driven, 5f * drawn - 9f * driven, 0f);
            Set(_armR, shoulder, swing);
            float reach = -0.055f * drawn + 0.21f * driven;
            if (drawn > 0.9f && driven <= 0f) reach += Random.Range(-0.002f, 0.002f);          // pressure
            Set(_ram, shoulder + swing * (_ram.Rest - _armR.Rest + new Vector3(0f, 0f, reach)), swing);
            // Left arm: the shield, brought across while the ram is back.
            Set(_armL, waist + trunk * (_armL.Rest - _body.Rest), trunk * Quaternion.Euler(weight * -5f - 6f * drawn, 9f * drawn - 6f * driven, 0f));

            Quaternion back = Quaternion.Inverse(rotation);
            float air = Mathf.Clamp01((position.y - m.FloorY - _bodyHeight) / 0.1f);
            for (int i = 0; i < 2; i++)
            {
                ref readonly Limb leg = ref _legs[i];
                Vector3 hip = hips + hipTurn * leg.Hip;
                float s = _gait.Swing(i);
                // Toes leave last and land last: the foot rolls through its swing.
                float roll = s >= 0f ? Mathf.Lerp(16f, -12f, s) * Mathf.Sin(Mathf.Clamp01(s) * Mathf.PI) : 0f;
                Quaternion footTurn = Quaternion.Euler(roll, 0f, 0f);
                Vector3 ankle = Vector3.Lerp(back * (_gait[i] - position), hips + leg.Foot - _ankle[i], air) + footTurn * _ankle[i];
                leg.Reach(hip, ankle, Vector3.back, out Vector3 knee, out Vector3 foot, out Quaternion upper, out Quaternion lower);
                Set(_upper[i], hip, upper);
                Set(_lower[i], knee, lower);
                Set(_foot[i], foot, footTurn);
            }
        }

        /// <summary>
        /// The ram's blow: drawn back over the first 60 % of the wind-up and held, let go so that it lands
        /// as the wind-up ends (when the damage is dealt), then a slow return.
        /// </summary>
        private void Strike(in EnemyMotion m, out float drawn, out float driven)
        {
            drawn = driven = 0f;
            if (m.Windup >= 0f)
            {
                float w = m.Windup;
                float back = Mathf.SmoothStep(0f, 1f, w / 0.6f);
                float go = Mathf.Clamp01((w - 0.82f) / 0.18f);
                driven = go * go;
                drawn = back * (1f - driven);
                _strike = w >= 0.999f ? 0f : 10f;
            }
            else if (_strike < 0.7f)
            {
                driven = 1f - Mathf.SmoothStep(0f, 1f, (_strike - 0.12f) / 0.58f);
            }
        }

        /// <summary>Called on the frame a blow or shot goes off.</summary>
        public void Attack()
        {
            _strike = 0f;
            if (_kind == EnemyKind.Warden)
            {
                _push.Velocity += new Vector3(0f, 0.15f, -1.5f);
                _tilt.Velocity += new Vector3(-190f, 0f, Random.Range(-30f, 30f));
            }
            else if (_kind == EnemyKind.Skitter)
            {
                _push.Velocity += new Vector3(0f, 0.5f, 1.6f);
                _tilt.Velocity += new Vector3(-260f, 0f, 0f);
            }
        }

        /// <summary>The sensor brightens through a wind-up (what the player reads as "now"), the power cell breathes and stutters when hit.</summary>
        private void Lights(in EnemyMotion m)
        {
            float glow = m.Windup >= 0f ? 1f + 2.6f * m.Windup * m.Windup : 1f;
            if (_hurt > 0f && Mathf.Repeat(_time * 23f, 1f) < _hurt * 0.6f) glow *= 0.15f;
            Glow(_sensor, glow, ref _lastGlow);
            if (_kind != EnemyKind.Breacher) return;
            float core = 0.9f + 0.16f * Mathf.Sin(_time * 3.1f);
            if (_hurt > 0f && Mathf.Repeat(_time * 19f, 1f) < _hurt * 0.5f) core *= 0.3f;
            Glow(_core, core, ref _lastCore);
        }

        private void Glow(Part part, float k, ref float last)
        {
            if (Mathf.Abs(k - last) < 0.02f) return;
            last = k;
            var r = part.Renderer;
            _glow.SetColor(EmissionId, r.sharedMaterial.GetColor(EmissionId) * k);
            r.SetPropertyBlock(_glow);
        }

        private static void Place(Part p, Vector3 at, Quaternion turn) => Set(p, at + turn * p.Rest, turn);

        /// <summary>A part fixed to the trunk, which turns about the waist.</summary>
        private void Carry(Part p, Vector3 waist, Quaternion trunk) => Set(p, waist + trunk * (p.Rest - _body.Rest), trunk);

        private static void Set(Part p, Vector3 position, Quaternion rotation)
        {
            p.T.localPosition = position;
            p.T.localRotation = rotation;
        }

        // ------------------------------------------------------------------ hits

        /// <summary>
        /// Where a shot meets the drone you see: the nearest face of any part along the ray, up to
        /// <paramref name="max"/> metres. False when it only crossed the loose collider.
        /// </summary>
        public bool Trace(Ray ray, float max, out Vector3 point, out Vector3 normal, out Transform part)
        {
            point = normal = default;
            part = null;
            float best = max;
            foreach (var p in _parts)
            {
                if (p.Off) continue;
                var trace = MeshTrace.For(p.Mesh);
                if (trace == null) continue;
                if (!trace.Raycast(p.T.InverseTransformPoint(ray.origin), p.T.InverseTransformDirection(ray.direction), best, out float d, out Vector3 n)) continue;
                best = d;
                part = p.T;
                normal = p.T.TransformDirection(n);
            }
            if (part == null) return false;
            point = ray.GetPoint(best);
            return true;
        }

        /// <summary>
        /// The body takes the push of a hit; the part it landed on may give way. True when it came off (it is
        /// already in <paramref name="debris"/>), with the joint it tore from.
        /// </summary>
        public bool Hit(Vector3 point, Vector3 direction, float damage, Transform part, DebrisField debris, float floorY, out Vector3 joint)
        {
            joint = point;
            Quaternion back = Quaternion.Inverse(_root.rotation);
            Vector3 dir = back * direction, arm = back * (point - _root.position);
            float heavy = _kind == EnemyKind.Breacher ? 0.16f : _kind == EnemyKind.Warden ? 0.6f : 1f;
            float k = Mathf.Clamp(damage, 4f, 60f) / 30f * heavy;
            _push.Velocity += new Vector3(dir.x, Mathf.Min(dir.y, 0.2f), dir.z) * (1.5f * k);
            Vector3 twist = Vector3.Cross(arm, dir) / Mathf.Max(0.12f, arm.magnitude);
            _tilt.Velocity += twist * (260f * k);
            _hurt = 1f;

            if (part == null || debris == null) return false;
            Part hit = null;
            foreach (var p in _parts) if (p.T == part) { hit = p; break; }
            if (hit == null || hit.Off || hit.Holds <= 0f) return false;
            hit.Taken += damage;
            if (hit.Taken < hit.Holds || (_kind == EnemyKind.Skitter && _lost >= 2)) return false;
            _lost++;
            joint = hit.T.position;
            Drop(hit, direction, 2.4f, debris, floorY, 0.8f);
            // A leg shot through above the knee takes the shank with it.
            int leg = _kind == EnemyKind.Skitter ? Array.IndexOf(_upper, hit) : -1;
            if (leg >= 0 && !_lower[leg].Off) Drop(_lower[leg], direction, 2.0f, debris, floorY, 0f);
            return true;
        }

        /// <summary>
        /// Bursts into its parts. <paramref name="energy"/> is the speed (m/s) a small part leaves at; the part
        /// nearest the last hit takes most of the shot, so a close shotgun blast throws what it struck.
        /// </summary>
        public void Shatter(Vector3 point, Vector3 direction, float energy, DebrisField debris, float floorY)
        {
            Vector3 centre = _root.position + Vector3.up * (_kind == EnemyKind.Breacher ? 0.2f : 0f);
            float size = _kind == EnemyKind.Breacher ? 0.7f : 0.22f;
            foreach (var p in _parts)
            {
                if (p.Off) continue;
                Vector3 at = p.T.TransformPoint(p.Bounds.center);
                Vector3 away = at - centre;
                away = away.sqrMagnitude > 1e-5f ? away.normalized : Random.onUnitSphere;
                float near = Mathf.Clamp01(1f - Vector3.Distance(at, point) / size);
                float light = Mathf.Clamp(0.16f / Mathf.Max(0.05f, p.Bounds.size.magnitude), 0.22f, 1.25f);
                Vector3 v = _velocity * 0.6f
                    + (away * Random.Range(0.55f, 1.1f) + Vector3.up * Random.Range(0.35f, 0.9f)) * (energy * light)
                    + direction * (energy * light * (0.35f + 1.9f * near));
                Vector3 spin = (Random.insideUnitSphere + Vector3.Cross(Vector3.up, v).normalized * 0.8f) * (Random.Range(5f, 14f) * Mathf.Clamp(light, 0.4f, 1.2f));
                Hide(p, debris.Throw(p.Mesh, p.Renderer.sharedMaterial, p.T, p.Bounds, v, spin, floorY, near > 0.45f ? Random.Range(1.2f, 2.4f) : 0f));
            }
        }

        private void Drop(Part p, Vector3 direction, float speed, DebrisField debris, float floorY, float smoke)
        {
            Vector3 v = direction * speed + Random.insideUnitSphere * (speed * 0.3f) + Vector3.up * (speed * 0.55f);
            Hide(p, debris.Throw(p.Mesh, p.Renderer.sharedMaterial, p.T, p.Bounds, v, Random.insideUnitSphere * 12f, floorY, smoke));
        }

        /// <summary>The part is a piece now: its bullet marks go with it.</summary>
        private static void Hide(Part p, Transform piece)
        {
            p.Off = true;
            p.Renderer.enabled = false;
            if (p.Box != null) p.Box.enabled = false;
            var marks = Roomfire.Weapons.ImpactDecals.Instance;
            if (marks != null) marks.Move(p.T, piece);
        }
    }
}

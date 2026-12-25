using System.Collections.Generic;
using Roomfire.Audio;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.Enemies;
using Roomfire.Multiplayer;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Roomfire.Effects
{
    /// <summary>Who may be in the picture: decides what a shot may do to what it meets.</summary>
    public enum FxSetting
    {
        /// <summary>Defend the Room: the player is alone with the drones.</summary>
        Alone,
        /// <summary>Cam Mode: there are no players to hit, so a person in the picture takes the shot.</summary>
        Filming,
        /// <summary>A match: only the match says who is hit.</summary>
        Match,
    }

    /// <summary>
    /// What a shot does where it lands (DECISIONS 132). The room: a hole, chips that fall to the floor and
    /// dust, all in the colours the camera sees there. A drone: a hole in its armour, sparks and smoke, a
    /// burst when it breaks. A player: pieces of the armour they wear in the game, never blood or a wound,
    /// and never a mark on a person; one who goes down loses a whole plate, whose pieces stay on the floor.
    /// One owner, five particle systems fed by hand, no allocation while playing.
    /// </summary>
    public sealed class ImpactFx : MonoBehaviour
    {
        /// <summary>A probed surface wins over a scanned plane only if it is this much nearer (m): the plane is the better fit.</summary>
        private const float ProbeAhead = 0.08f;
        /// <summary>Scanned walls smaller than this (m²) are doors, cupboards and screens: no plaster under their paint.</summary>
        private const float PlasterArea = 0.8f;
        /// <summary>How far away a person who is only seen, not tracked, is taken to be at most (m).</summary>
        private const float PersonReach = 2.6f;
        private const PlaneClassifications Things = PlaneClassifications.DoorFrame | PlaneClassifications.WindowFrame |
            PlaneClassifications.WallArt | PlaneClassifications.SeatOfAnyType | PlaneClassifications.Table;

        /// <summary>The armour a player wears in the game: dark paint, linear, as part of a white wall's light.</summary>
        private static readonly Vector3 Graphite = new Vector3(0.105f, 0.110f, 0.118f);
        /// <summary>What a wall is made of, the same way: broken plaster, brick and mortar (tools/art/fx/breach.py).</summary>
        private static readonly Vector3 Gypsum = new Vector3(0.95f, 0.935f, 0.905f), Brick = new Vector3(0.36f, 0.135f, 0.075f), Mortar = new Vector3(0.42f, 0.385f, 0.33f);
        private static readonly int RoomPlasterId = Shader.PropertyToID("_RoomPlaster"), RoomWhiteId = Shader.PropertyToID("_RoomWhite"), FloorId = Shader.PropertyToID("_RfFloorY");

        private struct Pellet
        {
            public Vector3 Direction, Point, Normal;
            public float Distance;
            public Transform On;
            public bool Hit, Player;
        }

        private readonly List<Pellet> _pellets = new List<Pellet>(16);
        private ImpactArt _art;
        private ArRig _rig;
        private RoomScanner _scanner;
        private SurfaceProbe _probe;
        private Camera _eye;
        private Transform _floor, _from;
        private ParticleSystem _dust, _chips, _shards, _sparks, _glow;
        private ParticleSystem.EmitParams _p;
        private Material _spark;
        private DebrisField _debris;
        private MeshFilter[] _plates = new MeshFilter[0];
        private int _metalFrame = -1, _metalHits;

        public RoomColour Colour { get; private set; }
        public FxSetting Setting = FxSetting.Alone;

        /// <summary>What all of it sounds like, where it happens.</summary>
        public RoomSounds Sounds { get; private set; }

        /// <summary>The pieces of whatever broke, on the room's floor.</summary>
        public DebrisField Debris => _debris;

        /// <summary>World height chips and sparks land on.</summary>
        public float FloorY
        {
            get => _floor.position.y;
            set
            {
                if (Mathf.Abs(_floor.position.y - value) <= 1e-3f) return;
                _floor.position = new Vector3(0f, value, 0f);
                Shader.SetGlobalFloat(FloorId, value);
            }
        }

        /// <summary>The floor's height is a real plane's, not a guess from the eye's height.</summary>
        public bool FloorFound => _scanner != null && _scanner.HasFloor;

        /// <summary>How far away the first real thing at the middle of the screen is (m), or 0 when nothing is known.</summary>
        public float Ahead()
        {
            if (_rig == null) return 0f;
            var eye = _rig.WorldCamera.transform;
            float near = Physics.Raycast(eye.position, eye.forward, out var plane, SurfaceProbe.Farthest, 1 << Layers.Room) ? plane.distance : 0f;
            if (!_probe.Cast(new Vector2(0.5f, 0.5f), out var point, out _)) return near;
            float real = Vector3.Distance(eye.position, point);
            return near > 0f ? Mathf.Min(near, real) : real;
        }

        /// <summary><paramref name="rig"/> and <paramref name="scanner"/> may be missing (tests): then nothing is known of the real room.</summary>
        public static ImpactFx Create(Transform parent, ArRig rig = null, RoomScanner scanner = null)
        {
            var go = new GameObject("ImpactFx");
            go.transform.SetParent(parent, false);
            var fx = go.AddComponent<ImpactFx>();
            fx._rig = rig;
            fx._scanner = scanner;
            fx._probe = new SurfaceProbe(rig);
            fx.Colour = new RoomColour(rig);
            fx.Build();
            return fx;
        }

        // ------------------------------------------------------------------ the local weapon's shots

        public void Bind(WeaponController weapon)
        {
            Unbind(weapon);
            weapon.Impact += OnImpact;
            weapon.Missed += OnMissed;
            weapon.Fired += OnFired;
        }

        public void Unbind(WeaponController weapon)
        {
            weapon.Impact -= OnImpact;
            weapon.Missed -= OnMissed;
            weapon.Fired -= OnFired;
        }

        internal void OnImpact(RaycastHit hit, Vector3 direction)
        {
            int layer = hit.collider.gameObject.layer;
            if (layer == Layers.Enemy) return; // it finds the place on its own armour (Enemy.OnHit)
            _pellets.Add(new Pellet
            {
                Hit = true, Player = layer == Layers.PlayerHitbox, Direction = direction,
                Point = hit.point, Normal = hit.normal, Distance = hit.distance, On = hit.collider.transform,
            });
        }

        internal void OnMissed(Vector3 direction) => _pellets.Add(new Pellet { Direction = direction });

        internal void OnFired(ShotEvent shot)
        {
            if (_pellets.Count == 0) return;
            var stats = WeaponCatalog.IsValid(shot.WeaponId) ? WeaponCatalog.Get(shot.WeaponId) : default;
            float share = stats.Pellets > 1 ? 0.34f : 1f, scale = Calibre(stats.Class);
            if (_eye == null) _eye = _rig != null ? _rig.WorldCamera : Camera.main;
            See();

            // One ray for the shot, through the crosshair: the thing standing in front of the scanned wall. Only
            // while people are recognised, since to this ray a person is a surface like any other.
            bool people = BodyCheckSetup.Running;
            Vector3 thing = Vector3.zero, facing = Vector3.up;
            bool found = people && _probe.Cast(new Vector2(0.5f, 0.5f), out thing, out facing);
            for (int i = 0; i < _pellets.Count; i++)
            {
                var p = _pellets[i];
                if (p.Player) { Armour(p.Point, -p.Direction, share); continue; }
                bool probed = found && Meet(ref p, shot.Origin, thing, facing);
                if (!p.Hit) continue;
                if (people && BodyCheck.Current.BodyAt(_eye.WorldToViewportPoint(p.Point)))
                {
                    // Never a mark on a person. In a match the capsule has the say, and it was missed.
                    if (Setting != FxSetting.Filming) continue;
                    float reach = Mathf.Min(Vector3.Distance(p.Point, shot.Origin), PersonReach);
                    Armour(shot.Origin + p.Direction * reach, -p.Direction, share);
                    continue;
                }
                Strike(in p, probed, people || Setting == FxSetting.Alone || (_rig != null && _rig.InVirtualRoom), share, scale, i); // nobody walks into a photograph
            }
            _pellets.Clear();
        }

        /// <summary>Puts a pellet on the probed surface if that is in front of what the pellet met so far.</summary>
        private static bool Meet(ref Pellet p, Vector3 eye, Vector3 thing, Vector3 facing)
        {
            float along = Vector3.Dot(p.Direction, facing);
            if (along > -0.05f) return false;
            float d = Vector3.Dot(thing - eye, facing) / along;
            if (d < 0.1f || d > SurfaceProbe.Farthest || (p.Hit && d > p.Distance - ProbeAhead)) return false;
            p.Hit = true;
            p.Point = eye + p.Direction * d;
            p.Normal = facing;
            p.Distance = d;
            p.On = null;
            return true;
        }

        private static float Calibre(WeaponClass c)
        {
            switch (c)
            {
                case WeaponClass.Sidearm: return 0.85f;
                case WeaponClass.Smg: return 0.82f;
                case WeaponClass.Shotgun: return 0.66f; // one pellet
                case WeaponClass.Marksman: return 1.18f;
                case WeaponClass.Lmg: return 1.1f;
                default: return 1f;
            }
        }

        // ------------------------------------------------------------------ the room

        /// <summary>Takes the room's light from the camera's picture; what is lit by it in a shader (the breach) is told too.</summary>
        public void See()
        {
            Colour.Refresh();
            Shader.SetGlobalVector(RoomPlasterId, Gypsum * Mathf.Min(Colour.White, 0.92f));
            Shader.SetGlobalFloat(RoomWhiteId, Colour.White);
        }

        /// <summary>One pellet in the real room: the hole, its chips and dust. The later pellets of a blast raise less.</summary>
        private void Strike(in Pellet p, bool probed, bool mark, float share, float scale, int order)
        {
            if (WallBreach.At(p.Point)) { Inside(in p, share); return; }
            Vector3 wall = Colour.Centre;
            float white = Colour.White;
            bool plaster = !probed && IsPlaster(p.On, p.Normal);
            Vector3 under = plaster ? Plaster(wall, white) : Under(wall);
            if (mark && ImpactDecals.Instance != null)
                ImpactDecals.Instance.Add(plaster ? MarkKind.Plaster : MarkKind.Hard, p.Point, p.Normal, p.On, wall, under, scale);

            Sounds.At(plaster ? "plaster" : "hard", p.Point, share < 1f ? 1f : Mathf.Min(scale, 1f), 1.1f - 0.12f * scale);

            Vector3 back = Vector3.Reflect(p.Direction, p.Normal);
            // Dust in the air is lit from every side: a quarter more than the plaster it was.
            Vector3 dust = plaster ? under * 1.25f : Vector3.Lerp(under, new Vector3(0.62f, 0.60f, 0.56f) * white, 0.45f);
            int puffs = share < 1f ? (order < 4 ? 1 : 0) : 3;
            for (int i = 0; i < puffs; i++)
            {
                // The first stands off the wall, the others roll out to the sides and up.
                Vector3 side = Vector3.ProjectOnPlane(Random.onUnitSphere, p.Normal);
                Vector3 way = i == 0 ? p.Normal * 0.9f + back * 0.25f : p.Normal * 0.45f + side * 0.75f + Vector3.up * 0.15f;
                float size = (i == 0 ? Random.Range(0.36f, 0.46f) : Random.Range(0.24f, 0.34f)) * Mathf.Lerp(0.8f, scale, 0.7f);
                Puff(p.Point + p.Normal * (size * 0.16f), way * Random.Range(0.8f, 1.15f), size,
                     Random.Range(0.9f, 1.3f), dust, 0.55f * (i == 0 ? 1f : 0.7f));
            }
            int chips = Mathf.RoundToInt(8 * (share < 1f ? 0.45f : 1f));
            for (int i = 0; i < chips; i++)
            {
                Vector3 way = (p.Normal + back * 0.3f + Random.insideUnitSphere * 0.85f).normalized * Random.Range(0.7f, 2.7f);
                float size = Mathf.Lerp(0.004f, 0.015f, Random.value * Random.value) * scale;
                Chip(_chips, p.Point + p.Normal * 0.01f + Random.insideUnitSphere * 0.012f, way, size,
                     Random.Range(1.3f, 2.4f), under * Random.Range(0.75f, 1.1f));
            }
        }

        /// <summary>Into a hole that is there already: brick dust from the dark, and no mark in the air where the wall was.</summary>
        private void Inside(in Pellet p, float share)
        {
            Vector3 at = p.Point + p.Direction * 0.18f;
            Sounds.At("hard", at, share < 1f ? 0.6f : 0.9f, 0.85f);
            if (share >= 1f || Random.value < 0.4f)
                Puff(at, p.Normal * 0.6f + Vector3.up * 0.1f, Random.Range(0.26f, 0.36f), Random.Range(0.8f, 1.2f), Vector3.Lerp(Brick, Mortar, 0.6f) * Colour.White, 0.45f);
            for (int i = 0; i < Mathf.CeilToInt(4 * share); i++)
                Chip(_chips, at, (p.Normal + Random.insideUnitSphere * 0.7f) * Random.Range(0.9f, 2.4f), Random.Range(0.006f, 0.016f), Random.Range(1.2f, 2f),
                     (Random.value < 0.6f ? Brick : Mortar) * (Colour.White * Random.Range(0.8f, 1.2f)));
        }

        // ------------------------------------------------------------------ the wall gives way (WallBreach)

        /// <summary>A crack opens in the wall, or its broken edge gives: grains run out and a breath of dust.</summary>
        public void Crumble(Vector3 at, Vector3 normal)
        {
            float white = Colour.White;
            for (int i = 0; i < 3; i++)
                Chip(_chips, at + Random.insideUnitSphere * 0.02f, normal * Random.Range(0.15f, 0.7f) + Random.insideUnitSphere * 0.3f, Random.Range(0.004f, 0.012f),
                     Random.Range(1f, 1.8f), Gypsum * (white * Random.Range(0.65f, 0.95f)));
            Puff(at + normal * 0.05f, normal * 0.25f + Random.insideUnitSphere * 0.1f, Random.Range(0.18f, 0.32f), Random.Range(0.7f, 1.1f), Gypsum * white, 0.38f);
        }

        /// <summary>
        /// A drone breaks through: a cloud of plaster dust that rolls into the room off the whole opening, and
        /// the small stuff that flies with the big pieces. <paramref name="hole"/> looks into the room.
        /// </summary>
        public void BreakThrough(Transform hole, Vector2 half)
        {
            See();
            float white = Colour.White, size = Mathf.Sqrt(half.x * half.y), scale = Mathf.Clamp(size / 0.3f, 0.85f, 2f);
            Vector3 out_ = hole.forward;
            int puffs = Mathf.RoundToInt(3 + 3 * scale);
            for (int i = 0; i < puffs; i++)
            {
                Vector2 r = Random.insideUnitCircle;
                Vector3 at = hole.TransformPoint(r.x * half.x * 0.8f, r.y * half.y * 0.8f, 0.05f), aside = hole.TransformDirection(r.x, r.y, 0f);
                Puff(at, out_ * Random.Range(0.5f, 1.5f) + aside * 0.7f + Vector3.up * 0.1f, Random.Range(0.42f, 0.62f) * scale, Random.Range(1.2f, 2f),
                     Vector3.Lerp(Gypsum, Mortar * 1.4f, Random.value * 0.5f) * white, 0.62f);
            }
            int chips = Mathf.RoundToInt(22 * scale);
            for (int i = 0; i < chips; i++)
            {
                Vector2 r = Random.insideUnitCircle;
                float kind = Random.value;
                Chip(_chips, hole.TransformPoint(r.x * half.x, r.y * half.y, 0.03f), (out_ + hole.TransformDirection(r.x, r.y, 0f) * 0.6f + Random.insideUnitSphere * 0.4f) * Random.Range(0.8f, 3.6f),
                     Mathf.Lerp(0.007f, 0.034f, Random.value * Random.value), Random.Range(1.6f, 3f), (kind < 0.45f ? Gypsum : kind < 0.8f ? Brick : Mortar) * (white * Random.Range(0.75f, 1.1f)));
            }
        }

        private static bool IsPlaster(Transform on, Vector3 normal)
        {
            if (normal.y > 0.7f || on == null) return false; // floors and tables; things that are no scanned wall
            if (!on.TryGetComponent(out ARPlane plane)) return true; // the editor's room
            return (plane.classifications & Things) == 0 && plane.size.x * plane.size.y >= PlasterArea;
        }

        /// <summary>
        /// Broken plaster in this light: nearly white, tinted by the light as the wall shows it. As bright as
        /// the brightest white in the picture, but always lighter than the paint, nor so much lighter than a
        /// dark wall that it glows (tools/art/fx/decals.py draws its pictures with the same sums).
        /// </summary>
        public static Vector3 Plaster(Vector3 wall, float white)
        {
            float grey = Mathf.Max(RoomColour.Luminance(wall), 0.005f);
            Vector3 tint = Vector3.Lerp(new Vector3(1f, 0.985f, 0.955f), wall / grey, 0.35f);
            return tint * Mathf.Min(Mathf.Clamp(white * 0.95f, grey * 1.4f, grey * 2.2f), 0.92f);
        }

        /// <summary>What shows under the surface of a thing: its own colour, paler (fresh wood, torn cloth, chipped tile).</summary>
        public static Vector3 Under(Vector3 wall)
        {
            float pale = RoomColour.Luminance(wall) * 0.62f + 0.035f;
            return wall * 1.05f + new Vector3(pale, pale * 0.95f, pale * 0.88f);
        }

        // ------------------------------------------------------------------ drones

        /// <summary>A shot meets a drone's armour: the hole, sparks off the steel and a wisp of smoke.</summary>
        public void Metal(Vector3 point, Vector3 normal, Vector3 direction, Transform part, bool weakPoint)
        {
            float white = Colour.White;
            if (part != null && ImpactDecals.Instance != null)
                ImpactDecals.Instance.Add(MarkKind.Steel, point, normal, part, new Vector3(0.09f, 0.10f, 0.085f) * white, new Vector3(0.40f, 0.39f, 0.37f) * white);
            _metalHits = Time.frameCount == _metalFrame ? _metalHits + 1 : 0;
            _metalFrame = Time.frameCount;
            Vector3 back = Vector3.Reflect(direction, normal);
            Sparks(point, normal + back * 0.6f, (weakPoint ? 12 : 7) / (1 + _metalHits), weakPoint);
            if (_metalHits > 0) return;
            Sounds.At(weakPoint ? "weak" : "metal", point);
            Glow(point + normal * 0.01f, weakPoint ? 0.16f : 0.11f, 0.05f);
            Puff(point + normal * 0.02f, normal * 0.35f + Vector3.up * 0.2f, 0.16f, Random.Range(0.6f, 0.9f), new Vector3(0.16f, 0.155f, 0.15f) * white, 0.5f);
        }

        /// <summary>A drone, or a part of it, blows apart; <paramref name="scale"/> by its size.</summary>
        public void Burst(Vector3 centre, float scale)
        {
            float white = Colour.White;
            Sounds.At("burst", centre, Mathf.Clamp01(0.35f + 0.5f * scale), Mathf.Lerp(1.45f, 0.86f, Mathf.InverseLerp(0.35f, 1.6f, scale)));
            Glow(centre, 0.55f * scale, 0.07f);
            for (int i = 0; i < 4; i++) Sparks(centre, Random.onUnitSphere + Vector3.up * 0.4f, Mathf.RoundToInt(5f * scale) + 2, true);
            int shards = Mathf.RoundToInt(14 * scale);
            for (int i = 0; i < shards; i++)
                Chip(_shards, centre + Random.insideUnitSphere * (0.12f * scale), (Random.onUnitSphere + Vector3.up * 0.5f) * Random.Range(1.2f, 3.4f),
                     Random.Range(0.012f, 0.032f) * Mathf.Sqrt(scale), Random.Range(1.6f, 2.8f), new Vector3(0.13f, 0.14f, 0.12f) * (white * Random.Range(0.7f, 1.3f)));
            int puffs = Mathf.Clamp(Mathf.RoundToInt(4 * scale), 1, 6);
            for (int i = 0; i < puffs; i++)
                Puff(centre + Random.insideUnitSphere * (0.12f * scale), Random.onUnitSphere * 0.5f + Vector3.up * 0.45f,
                     Random.Range(0.45f, 0.7f) * Mathf.Sqrt(scale), Random.Range(1.1f, 1.7f), new Vector3(0.12f, 0.115f, 0.11f) * white, 0.68f);
        }

        /// <summary>A turret fires: a short light at its muzzle, burning powder and a wisp of smoke.</summary>
        public void Muzzle(Vector3 at, Vector3 way)
        {
            Glow(at + way * 0.02f, 0.19f, 0.05f);
            Sparks(at, way, 2, false);
            Puff(at + way * 0.05f, way * 0.8f + Vector3.up * 0.15f, Random.Range(0.08f, 0.13f), Random.Range(0.35f, 0.55f), new Vector3(0.42f, 0.41f, 0.40f) * Colour.White, 0.22f);
        }

        /// <summary>Something heavy comes down on the floor: dust runs out from under it.</summary>
        public void Thud(Vector3 at, float radius)
        {
            Vector3 dust = Vector3.Lerp(Colour.Centre, new Vector3(0.5f, 0.48f, 0.45f) * Colour.White, 0.6f);
            for (int i = 0; i < 7; i++)
            {
                float a = (i + Random.value * 0.7f) * (Mathf.PI * 2f / 7f);
                var out_ = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Puff(at + out_ * (radius * 0.6f) + Vector3.up * 0.04f, out_ * Random.Range(0.45f, 0.8f) + Vector3.up * 0.12f, Random.Range(0.2f, 0.32f), Random.Range(0.6f, 1f), dust, 0.34f);
            }
        }

        /// <summary>The charge goes off: the biggest thing that happens in a room.</summary>
        public void Blast(Vector3 floor)
        {
            Burst(floor + Vector3.up * 0.15f, 2.2f);
            Sounds.At("chargeblast", floor);
            for (int i = 0; i < 6; i++)
            {
                float a = (i + Random.value) * (Mathf.PI / 3f);
                var out_ = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Puff(floor + out_ * 0.2f + Vector3.up * 0.1f, out_ * Random.Range(0.9f, 1.6f) + Vector3.up * Random.Range(0.2f, 0.8f), Random.Range(0.7f, 1f), Random.Range(1.4f, 2.2f),
                     new Vector3(0.14f, 0.13f, 0.12f) * Colour.White, 0.66f);
            }
            Scorch(floor, 2.4f);
        }

        /// <summary>Soot on the floor under something that blew up.</summary>
        public void Scorch(Vector3 at, float scale)
        {
            if (ImpactDecals.Instance == null) return;
            Vector3 floor = Colour.Centre;
            ImpactDecals.Instance.Add(MarkKind.Scorch, at, Vector3.up, null, floor, floor * 0.12f, scale);
        }

        /// <summary>One puff behind a burning piece.</summary>
        private void Smoke(Vector3 point, Vector3 velocity) =>
            Puff(point, velocity * 0.15f + Vector3.up * 0.3f + Random.insideUnitSphere * 0.08f, Random.Range(0.12f, 0.2f), Random.Range(0.7f, 1.2f),
                 new Vector3(0.09f, 0.088f, 0.085f) * Colour.White, 0.42f);

        /// <summary>A piece comes down: its clatter, and the dust a heavy one raises from the floor.</summary>
        private void Knock(Vector3 point, Vector3 normal, float size, float speed, bool steel)
        {
            Sounds.At(!steel ? "ceramic" : size > 0.24f ? "scrapheavy" : "scraplight", point, Mathf.Clamp(speed / 3.5f, 0.2f, 1f));
            if (speed < 1.6f || size < 0.1f) return;
            Puff(point + normal * 0.02f, normal * 0.25f + Vector3.ProjectOnPlane(Random.onUnitSphere, normal) * 0.3f,
                 Mathf.Clamp(size, 0.14f, 0.34f), Random.Range(0.7f, 1f), Vector3.Lerp(Colour.Centre, new Vector3(0.5f, 0.48f, 0.45f) * Colour.White, 0.6f), 0.28f);
        }

        // ------------------------------------------------------------------ players

        /// <summary>A player is hit: chips of their armour, sparks and grit, thrown back <paramref name="towards"/> the shooter.</summary>
        public void Armour(Vector3 at, Vector3 towards, float share)
        {
            float white = Colour.White;
            Sounds.At("armour", at);
            int shards = Mathf.RoundToInt(Random.Range(9f, 12f) * share);
            for (int i = 0; i < shards; i++)
                Chip(_shards, at + Random.insideUnitSphere * 0.05f, (towards * 0.7f + Random.onUnitSphere * 0.9f + Vector3.up * 0.35f) * Random.Range(0.9f, 2.6f),
                     Random.Range(0.014f, 0.034f), Random.Range(1.6f, 2.6f), Graphite * (white * Random.Range(0.75f, 1.7f)));
            Sparks(at, towards + Vector3.up * 0.2f, Mathf.CeilToInt(7 * share), false);
            Glow(at, 0.14f, 0.05f);
            if (share < 1f && Random.value > 0.4f) return;
            Puff(at + towards * 0.04f, towards * 0.5f + Vector3.up * 0.15f, Random.Range(0.26f, 0.34f), Random.Range(0.7f, 1f), new Vector3(0.36f, 0.36f, 0.365f) * white, 0.48f);
        }

        /// <summary>
        /// A player goes down: a plate of their armour breaks off in front of <paramref name="chest"/> in
        /// pieces that fall and stay on the floor. <paramref name="direction"/> is the way of the shot.
        /// </summary>
        public void Down(Vector3 chest, Vector3 facing, Vector3 direction, float floorY)
        {
            facing = Vector3.ProjectOnPlane(facing, Vector3.up).sqrMagnitude > 1e-4f ? Vector3.ProjectOnPlane(facing, Vector3.up).normalized : -direction;
            Armour(chest + facing * 0.16f, -direction, 1f);
            Armour(chest + facing * 0.12f, facing + Vector3.up * 0.4f, 1f);
            Sounds.At("armourbreak", chest);
            Glow(chest + facing * 0.16f, 0.5f, 0.07f);
            for (int i = 0; i < 2; i++)
                Puff(chest + facing * 0.15f + Random.insideUnitSphere * 0.08f, facing * 0.5f + Random.onUnitSphere * 0.35f, Random.Range(0.45f, 0.6f), Random.Range(1f, 1.4f),
                     new Vector3(0.36f, 0.36f, 0.365f) * Colour.White, 0.53f);
            if (_debris == null || _plates.Length == 0) return;
            _from.SetPositionAndRotation(chest + facing * 0.14f, Quaternion.LookRotation(facing, Vector3.up));
            var plate = _from.GetChild(0);
            foreach (var piece in _plates)
            {
                // The model holds the pieces where they sit in the whole plate.
                plate.localPosition = piece.transform.localPosition;
                plate.localRotation = piece.transform.localRotation;
                var bounds = piece.sharedMesh.bounds;
                Vector3 out_ = plate.TransformPoint(bounds.center) - chest;
                Vector3 velocity = out_.normalized * Random.Range(0.6f, 1.1f) - direction * Random.Range(0f, 0.3f) + Vector3.up * Random.Range(0.5f, 1.3f); // down at their feet
                _debris.Throw(piece.sharedMesh, piece.GetComponent<MeshRenderer>().sharedMaterial, plate, bounds, velocity, Random.insideUnitSphere * 11f, floorY, 0f, steel: false);
            }
        }

        // ------------------------------------------------------------------ building blocks

        /// <summary>Dust or smoke; <paramref name="colour"/> is the light it scatters (linear), <paramref name="size"/> the picture's width (the cloud fills about half).</summary>
        private void Puff(Vector3 at, Vector3 velocity, float size, float seconds, Vector3 colour, float cover)
        {
            if (_dust == null) return;
            _p = default;
            _p.position = at;
            _p.velocity = velocity;
            _p.startSize = size;
            _p.startLifetime = seconds;
            _p.rotation = Random.Range(-35f, 35f);
            _p.angularVelocity = Random.Range(-14f, 14f);
            _p.startColor = Shown(colour, cover);
            _dust.Emit(_p, 1);
        }

        private void Chip(ParticleSystem system, Vector3 at, Vector3 velocity, float size, float seconds, Vector3 colour)
        {
            if (system == null) return;
            _p = default;
            _p.position = at;
            _p.velocity = velocity;
            _p.startSize = size;
            _p.startLifetime = seconds;
            _p.rotation3D = new Vector3(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f));
            _p.startColor = Shown(colour, 1f);
            system.Emit(_p, 1);
        }

        /// <summary>Glowing splinters; also where a drone's shot ends.</summary>
        public void Sparks(Vector3 at, Vector3 way, int count, bool hot)
        {
            if (_sparks == null) return;
            way = way.normalized;
            for (int i = 0; i < count; i++)
            {
                _p = default;
                _p.position = at + way * 0.008f;
                _p.velocity = (way + Random.insideUnitSphere * 0.95f).normalized * Random.Range(1.4f, hot ? 5.5f : 4.2f);
                _p.startSize = Random.Range(0.005f, 0.010f);
                _p.startLifetime = Random.Range(0.12f, hot ? 0.5f : 0.36f);
                _p.startColor = Color.Lerp(new Color(1f, 0.62f, 0.26f), new Color(1f, 0.90f, 0.68f), Random.value);
                _sparks.Emit(_p, 1);
            }
        }

        private void Glow(Vector3 at, float size, float seconds)
        {
            if (_glow == null) return;
            _p = default;
            _p.position = at;
            _p.startSize = size;
            _p.startLifetime = seconds;
            _p.rotation = 0f;
            _p.startColor = new Color(1f, 0.74f, 0.42f, 0.85f);
            _glow.Emit(_p, 1);
        }

        /// <summary>Linear light as the renderer wants a particle's colour: it turns it back (applyActiveColorSpace).</summary>
        private static Color Shown(Vector3 linear, float alpha) => new Color(
            Mathf.LinearToGammaSpace(Mathf.Clamp01(linear.x)), Mathf.LinearToGammaSpace(Mathf.Clamp01(linear.y)), Mathf.LinearToGammaSpace(Mathf.Clamp01(linear.z)), alpha);

        private void Update()
        {
            if (_scanner != null && _scanner.HasFloor) FloorY = _scanner.FloorY;
            else if (_rig != null) FloorY = _rig.WorldCamera.transform.position.y - RoomScanner.AssumedEyeHeight;
        }

        /// <summary>Everything lying about goes (leaving a mode).</summary>
        public void Clear()
        {
            _pellets.Clear();
            if (_debris != null) _debris.Clear();
            if (ImpactDecals.Instance != null) ImpactDecals.Instance.Clear();
            Clear(_dust);
            Clear(_chips);
            Clear(_shards);
            Clear(_sparks);
            Clear(_glow);
        }

        private static void Clear(ParticleSystem s)
        {
            if (s != null) s.Clear();
        }

        private void OnDestroy()
        {
            if (_spark != null) Destroy(_spark);
        }

        /// <summary>Live particles of armour and of the room (tests).</summary>
        internal int Shards => _shards != null ? _shards.particleCount : 0;
        internal int Chips => _chips != null ? _chips.particleCount : 0;

        // ------------------------------------------------------------------ setup

        private void Build()
        {
            _floor = new GameObject("Floor").transform;
            _floor.SetParent(transform, false);
            Shader.SetGlobalFloat(FloorId, _floor.position.y);
            _from = new GameObject("From").transform;
            _from.SetParent(transform, false);
            new GameObject("Piece").transform.SetParent(_from, false);
            Sounds = RoomSounds.Create(transform);
            _debris = DebrisField.Create(transform);
            _debris.Smoked += Smoke;
            _debris.Knocked += Knock;
            See();
            _art = ImpactArt.Load();
            if (_art == null) return;
            if (_art.Plates != null) _plates = _art.Plates.GetComponentsInChildren<MeshFilter>(true);
            _spark = FxShapes.Sparkling(_art.Spark);

            _dust = Make("Dust", _art.Puff, 96);
            var main = _dust.main;
            main.gravityModifier = 0.012f;
            var sheet = _dust.textureSheetAnimation;
            sheet.enabled = true;
            sheet.mode = ParticleSystemAnimationMode.Grid;
            sheet.numTilesX = sheet.numTilesY = 8;
            sheet.animation = ParticleSystemAnimationType.WholeSheet;
            sheet.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
            // A burst opens fast, then drifts.
            sheet.frameOverTime = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0f, 0f, 1.7f), new Keyframe(1f, 0.999f, 0.75f, 0f)));
            Slow(_dust, 0.08f, 0.11f);
            Fade(_dust, 0.62f);
            Grow(_dust, new AnimationCurve(new Keyframe(0f, 0.85f, 0f, 0.9f), new Keyframe(1f, 1.12f, 0.1f, 0f)));
            var r = Flat(_dust);
            r.sortMode = ParticleSystemSortMode.Distance;
            r.maxParticleSize = 1.5f;
            r.flip = new Vector3(0.5f, 0f, 0f);

            _chips = Solid("Chips", _art.Chip, FxShapes.Chips(), 256);
            _shards = Solid("Shards", _art.Shard, FxShapes.Shards(), 192);

            _sparks = Make("Sparks", _spark, 256);
            main = _sparks.main;
            main.gravityModifier = 0.8f;
            Slow(_sparks, 0.8f, 0.05f);
            Land(_sparks, 0.4f, 0.3f);
            Fade(_sparks, 0.35f);
            r = Flat(_sparks);
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.022f;
            r.lengthScale = 1.6f;

            _glow = Make("Glow", _spark, 24);
            Fade(_glow, 0f);
            Flat(_glow);
        }

        /// <summary>A system that only plays what it is handed.</summary>
        private ParticleSystem Make(string name, Material material, int most)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.maxParticles = most;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate; // chips keep falling while the player looks away
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = material;
            r.applyActiveColorSpace = true;
            r.enableGPUInstancing = false;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            ps.Play();
            return ps;
        }

        private ParticleSystem Solid(string name, Material material, Mesh[] meshes, int most)
        {
            var ps = Make(name, material, most);
            var main = ps.main;
            main.startRotation3D = true;
            main.gravityModifier = 1f;
            Land(ps, 0.5f, 0.26f);
            // They tumble as fast as they fly, so nothing spins on the floor; at the end they shrink away.
            var spin = ps.rotationBySpeed;
            spin.enabled = true;
            spin.separateAxes = true;
            spin.range = new Vector2(0.08f, 2.5f);
            var tumble = new ParticleSystem.MinMaxCurve(15f, AnimationCurve.Linear(0f, 0f, 1f, -1f), AnimationCurve.Linear(0f, 0f, 1f, 1f));
            spin.x = tumble;
            spin.y = tumble;
            spin.z = tumble;
            Grow(ps, new AnimationCurve(new Keyframe(0f, 1f, 0f, 0f), new Keyframe(0.9f, 1f, 0f, 0f), new Keyframe(1f, 0f, 0f, 0f)));
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.alignment = ParticleSystemRenderSpace.World;
            r.SetMeshes(meshes);
            r.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
            {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal, ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV,
            });
            return ps;
        }

        /// <summary>Billboards with what FxParticle.shader reads.</summary>
        private static ParticleSystemRenderer Flat(ParticleSystem ps)
        {
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
            {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV,
                ParticleSystemVertexStream.UV2, ParticleSystemVertexStream.AnimBlend, ParticleSystemVertexStream.SizeX,
            });
            return r;
        }

        /// <summary>Air: above <paramref name="speed"/> m/s it loses this part of the rest every thirtieth of a second.</summary>
        private static void Slow(ParticleSystem ps, float speed, float loss)
        {
            var air = ps.limitVelocityOverLifetime;
            air.enabled = true;
            air.limit = speed;
            air.dampen = loss;
        }

        private void Land(ParticleSystem ps, float loss, float bounce)
        {
            var c = ps.collision;
            c.enabled = true;
            c.type = ParticleSystemCollisionType.Planes;
            c.AddPlane(_floor);
            c.dampen = loss;
            c.bounce = bounce;
            c.lifetimeLoss = 0f;
            c.radiusScale = 0.3f;
        }

        private static void Fade(ParticleSystem ps, float from)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, from), new GradientAlphaKey(0f, 1f) });
            var colour = ps.colorOverLifetime;
            colour.enabled = true;
            colour.color = g;
        }

        private static void Grow(ParticleSystem ps, AnimationCurve curve)
        {
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, curve);
        }
    }
}

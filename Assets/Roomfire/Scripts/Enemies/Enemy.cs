using Roomfire.Audio;
using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Enemies
{
    /// <summary>
    /// One pooled PvE drone. Behaviour per kind (spec §4):
    /// Skitter rushes the player's feet and bumps for contact damage; Warden orbits at head height and
    /// fires slow, visible projectiles after a wind-up; Breacher turns slowly and walks in for a
    /// telegraphed melee, armoured in front, weak at the back (EnemyDamage, unit-tested).
    /// No navmesh: AR rooms are open floor plus walls, so steering is direct with separation.
    /// </summary>
    public sealed class Enemy : MonoBehaviour, IHittable
    {
        private enum State : byte { Inactive, Emerging, Active, Dying }

        private const float EmergeSeconds = 0.75f;
        /// <summary>The Breacher walks out of its hole instead of springing out: any faster and its legs would race.</summary>
        private const float BreacherEmergeSeconds = 1.6f;
        /// <summary>It starts this far behind the wall, over its own radius: all of it in the dark (m).</summary>
        private const float Behind = 0.28f;
        /// <summary>The share of the room's light that reaches it back there.</summary>
        private const float DarkBehind = 0.14f;
        /// <summary>The contact shadow goes this fast once the body is in pieces (they have their own).</summary>
        private const float ShadowOutSeconds = 0.12f;
        /// <summary>A shotgun closer than this tears parts off (m), and how much harder it does.</summary>
        private const float TearRange = 2.5f, TearFactor = 1.7f;

        private PveContext _ctx;
        private EnemyStats _stats;
        private float _damage;
        private EnemyRig _rig;
        /// <summary>One for what it does, one for its motors, which run as long as it does.</summary>
        private AudioSource _audio, _motor;
        private string _stepSound;
        private Vector3 _soundAt;
        private Collider _collider;

        private State _state;
        private float _stateTime, _cooldown, _windup, _orbitAngle, _orbitDir = 1f, _orbitFlipIn;
        /// <summary>Damage taken in the last instant (all pellets of one shot): how hard it breaks apart.</summary>
        private float _punch, _punchAt;
        private Vector3 _emergeFrom, _emergeTo, _knock;
        private Vector3 _portalCenter, _portalForward;
        private bool _winding, _fromFloor;
        /// <summary>Contact shadow on the floor (ground kinds only; the Warden hovers at head height).</summary>
        private BlobShadow _shadow;

        public EnemyDefinition Definition { get; private set; }
        public EnemyKind Kind => Definition.Kind;
        public float Health { get; private set; }
        public float MaxHealth { get; private set; }
        public bool IsAlive => _state == State.Emerging || _state == State.Active;
        public float Radius => Definition.Radius;
        public SurfaceKind Surface => SurfaceKind.Metal;

        public static Enemy Create(EnemyDefinition def, PveContext ctx, Transform parent)
        {
            var go = new GameObject(def.DisplayName);
            go.transform.SetParent(parent, false);
            go.layer = Layers.Enemy;
            var e = go.AddComponent<Enemy>();
            e.Build(def, ctx);
            go.SetActive(false);
            return e;
        }

        private void Build(EnemyDefinition def, PveContext ctx)
        {
            Definition = def;
            _ctx = ctx;
            _stats = def.Stats;
            if (def.Prefab == null) throw new System.InvalidOperationException(def.Kind + " has no model: run ROOMFIRE, Setup Project (ProjectSetup.EnemyArt)");
            var model = Instantiate(def.Prefab, transform, false).transform;
            RuntimeMaterials.SetLayerRecursive(gameObject, Layers.Enemy);
            _rig = new EnemyRig(def.Kind, transform, model, def.BodyHeight);
            if (def.Kind != EnemyKind.Warden) _shadow = new BlobShadow(transform, Layers.Enemy, def.Radius);

            switch (def.Kind)
            {
                case EnemyKind.Warden:
                    var s = gameObject.AddComponent<SphereCollider>();
                    s.radius = def.Radius;
                    _collider = s;
                    break;
                case EnemyKind.Breacher:
                    var c = gameObject.AddComponent<CapsuleCollider>();
                    c.radius = def.Radius;
                    c.height = 1.6f;
                    c.center = new Vector3(0f, 0.05f, 0f);
                    _collider = c;
                    break;
                default:
                    var b = gameObject.AddComponent<BoxCollider>();
                    b.size = new Vector3(0.34f, 0.14f, 0.34f);
                    _collider = b;
                    break;
            }

            RoomSounds.Place(_audio = gameObject.AddComponent<AudioSource>());
            RoomSounds.Place(_motor = gameObject.AddComponent<AudioSource>());
            _motor.clip = GameSounds.Get("loop_" + def.Kind);
            _motor.loop = true;
            _stepSound = "step_" + def.Kind;
            if (def.Kind != EnemyKind.Warden) _rig.Stepped += foot => _ctx.Fx.Sounds.At(_stepSound, foot);
        }

        /// <summary>
        /// Starts to come through a hole in the wall. <paramref name="portalRot"/> looks into the room; out of
        /// a hole in the floor it looks up, and the drone climbs over the edge nearest the player.
        /// </summary>
        public void Spawn(Vector3 portalCenter, Quaternion portalRot, float healthScale, float damageScale = 1f)
        {
            MaxHealth = _stats.MaxHealth * healthScale;
            _damage = _stats.ContactDamage * damageScale;
            Health = MaxHealth;
            Vector3 fwd = portalRot * Vector3.forward;
            _portalCenter = portalCenter;
            _portalForward = fwd;
            _fromFloor = fwd.y > 0.7f;
            float standing = _ctx.FloorY + Definition.BodyHeight;
            if (_fromFloor)
            {
                Vector3 side = Flat(_ctx.PlayerFeet - portalCenter);
                fwd = side.sqrMagnitude > 1e-4f ? side.normalized : Vector3.forward;
                _emergeFrom = portalCenter + Vector3.down * ((Kind == EnemyKind.Breacher ? Definition.BodyHeight : Definition.Radius) + Behind);
                _emergeTo = portalCenter + fwd * (Definition.Radius + 0.5f);
                _emergeTo.y = standing;
            }
            else
            {
                _emergeFrom = portalCenter - fwd * (Definition.Radius + Behind);
                _emergeTo = portalCenter + fwd * (Definition.Radius + 0.35f);
                if (Kind != EnemyKind.Warden) _emergeFrom.y = _emergeTo.y = standing;
            }
            transform.SetPositionAndRotation(_emergeFrom, Quaternion.LookRotation(Flat(fwd), Vector3.up));
            _rig.Restore(Ground);
            _rig.Shade(DarkBehind);
            _state = State.Emerging;
            _stateTime = 0f;
            _cooldown = 0.8f;
            _winding = false;
            _knock = Vector3.zero;
            _orbitAngle = Mathf.Atan2(_emergeTo.x - _ctx.PlayerFeet.x, _emergeTo.z - _ctx.PlayerFeet.z);
            _orbitDir = Random.value < 0.5f ? -1f : 1f;
            _orbitFlipIn = Random.Range(2f, 4f);
            _collider.enabled = true;
            gameObject.SetActive(true);
            Play("wake_" + Kind);
            _soundAt = transform.position;
            _motor.volume = 0f;
            _motor.Play();
        }

        public void OnHit(in HitInfo hit)
        {
            if (!IsAlive) return;
            float facing = Vector3.Dot(transform.forward, -hit.Direction);
            float dmg = EnemyDamage.Apply(in _stats, hit.Damage * EnemyDamage.Against(hit.WeaponId), facing);
            Health -= dmg;
            bool weak = facing <= -EnemyDamage.ConeCos && _stats.FrontArmor > 0f;

            // The collider is looser than the machine, by design; the mark goes where the shot meets what the
            // player sees. A shot that only crossed the collider marks the nearest face towards its middle.
            Vector3 from = hit.Point - hit.Direction * 0.3f;
            if (!_rig.Trace(new Ray(from, hit.Direction), 1.8f, out Vector3 point, out Vector3 normal, out Transform part) &&
                !_rig.Trace(new Ray(from, (_collider.bounds.center - from).normalized), 1.8f, out point, out normal, out part))
            {
                point = hit.Point;
                normal = hit.Normal;
            }
            _ctx.Fx.Metal(point, normal, hit.Direction, part, weak);

            _punch = (Time.time - _punchAt < 0.05f ? _punch : 0f) + hit.Damage;
            _punchAt = Time.time;
            float tear = hit.WeaponId == WeaponCatalog.BastionShotgun && hit.Distance < TearRange ? TearFactor : 1f;
            if (_rig.Hit(point, hit.Direction, hit.Damage * tear, part, _ctx.Debris, _ctx.FloorY, out Vector3 joint)) _ctx.Fx.Burst(joint, 0.35f);
            _ctx.Hit(EnemyDamage.Mark(in _stats, facing, Health <= 0f));
            if (Health <= 0f) Die(point, hit.Direction);
        }

        /// <summary>Falls where it stands, without scoring (the run is over).</summary>
        public void Collapse()
        {
            if (!IsAlive) return;
            Break(transform.position, Vector3.down, 0.9f);
            _ctx.Fx.Sounds.At("powerdown", transform.position); // the run's end takes the drone away in this same frame, and its own voice with it
        }

        /// <summary>Removes without scoring (run reset).</summary>
        public void Despawn()
        {
            var decals = Roomfire.Weapons.ImpactDecals.Instance;
            if (decals != null) decals.ReleaseUnder(transform);
            _state = State.Inactive;
            gameObject.SetActive(false);
        }

        private void Die(Vector3 point, Vector3 direction)
        {
            _ctx.Fx.Burst(transform.position, Kind == EnemyKind.Breacher ? 1.6f : Kind == EnemyKind.Warden ? 1f : 0.6f);
            if (Kind != EnemyKind.Warden) // it falls from head height, already in pieces
                _ctx.Fx.Scorch(new Vector3(transform.position.x, _ctx.FloorY, transform.position.z), Kind == EnemyKind.Breacher ? 1.25f : 0.8f);
            Break(point, direction, 2.4f + 2.4f * Mathf.Clamp01(_punch / 70f));
            _ctx.Killed(this);
        }

        /// <summary>Out of action: the machine goes to pieces at <paramref name="energy"/> m/s.</summary>
        private void Break(Vector3 point, Vector3 direction, float energy)
        {
            Health = 0f;
            _state = State.Dying;
            _stateTime = 0f;
            _winding = false;
            _collider.enabled = false;
            _rig.Shatter(point, direction, energy, _ctx.Debris, _ctx.FloorY);
            _motor.Stop();
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return; // the pause menu is up: the player may walk into it, and is not bitten
            _stateTime += dt;
            switch (_state)
            {
                case State.Emerging:
                    float k = Mathf.Clamp01(_stateTime / (Kind == EnemyKind.Breacher ? BreacherEmergeSeconds : EmergeSeconds));
                    // The light ones spring out and slow down; the Breacher comes at its own pace.
                    float e = Kind == EnemyKind.Breacher ? k : 1f - (1f - k) * (1f - k);
                    Vector3 at = Vector3.LerpUnclamped(_emergeFrom, _emergeTo, e);
                    if (_fromFloor)
                    {
                        // Up first, then over the edge.
                        at = Vector3.Lerp(_emergeFrom, _emergeTo, Mathf.SmoothStep(0f, 1f, (k - 0.35f) / 0.65f));
                        at.y = Mathf.Lerp(_emergeFrom.y, _emergeTo.y, Mathf.SmoothStep(0f, 1f, k / 0.7f));
                    }
                    transform.position = at;
                    float through = Vector3.Dot(at - _portalCenter, _portalForward);
                    _rig.Shade(Mathf.Lerp(DarkBehind, 1f, Mathf.InverseLerp(-(Definition.Radius + Behind), _fromFloor ? 0f : Definition.Radius, through)));
                    if (k >= 1f) { _state = State.Active; _stateTime = 0f; _rig.Shade(1f); }
                    break;
                case State.Active:
                    _cooldown -= dt;
                    if (Kind == EnemyKind.Skitter) TickSkitter(dt);
                    else if (Kind == EnemyKind.Warden) TickWarden(dt);
                    else TickBreacher(dt);
                    break;
                case State.Dying:
                    if (_stateTime > ShadowOutSeconds && !_audio.isPlaying) Despawn();
                    return;
                default:
                    return;
            }
            Hum(dt);
            _rig.Tick(dt, new EnemyMotion
            {
                FloorY = Ground, LookAt = _ctx.PlayerHead,
                Windup = _winding ? Mathf.Clamp01(_windup / Mathf.Max(0.01f, Definition.AttackWindup)) : -1f,
            });
        }

        /// <summary>What its feet stand on: the floor, or for one that is still climbing out of it, as far below its body.</summary>
        private float Ground => _fromFloor && (_state == State.Emerging || _state == State.Inactive) ? Mathf.Min(_ctx.FloorY, transform.position.y - Definition.BodyHeight) : _ctx.FloorY;

        /// <summary>
        /// The contact shadow follows the body after it moved this frame: gone while the body is still
        /// behind the wall or over its hole, fading in as it comes through, faded with the lift above its
        /// walking height, and gone once the body is in pieces.
        /// </summary>
        private void LateUpdate()
        {
            if (_shadow == null || _state == State.Inactive) return;
            float fade = 1f;
            if (_state == State.Emerging)
                fade = _fromFloor ? Mathf.InverseLerp(0.3f, 0.5f + Definition.Radius, Flat(transform.position - _portalCenter).magnitude)
                                  : Vector3.Dot(transform.position - _portalCenter, _portalForward) / (Definition.Radius + 0.35f);
            else if (_state == State.Dying) fade = 1f - _stateTime / ShadowOutSeconds;
            float lift = transform.position.y - (_ctx.FloorY + Definition.BodyHeight);
            _shadow.Place(transform, _ctx.FloorY, lift, 1f, fade);
        }

        /// <summary>
        /// A Skitter jumps this far back after a bite (m), where the room lets it, and comes again: at one's feet it is
        /// under the picture of a phone, from there it is in it and can be shot at.
        /// </summary>
        private const float JumpBack = 1.9f;
        private const float KnockStop = 6f;

        private void TickSkitter(float dt)
        {
            Vector3 feet = _ctx.PlayerFeet;
            Vector3 pos = transform.position;
            Vector3 to = Flat(feet - pos);
            float dist = to.magnitude;
            Vector3 dir = dist > 1e-3f ? to / dist : transform.forward;

            Vector3 vel = _knock.sqrMagnitude > 0.01f ? _knock : dir * _stats.MoveSpeed;
            _knock = Vector3.MoveTowards(_knock, Vector3.zero, KnockStop * dt);
            pos += (vel + _ctx.Separation(this)) * dt;
            pos.y = _ctx.FloorY + Definition.BodyHeight;
            transform.position = pos;
            Face(dir, dt);

            if (dist <= Definition.AttackRange && _cooldown <= 0f)
            {
                float back = Vector3.Dot(_ctx.InRoom(feet, pos - dir * JumpBack, Definition.Radius) - pos, -dir);
                _knock = -dir * Mathf.Sqrt(2f * KnockStop * Mathf.Max(back, 0.2f));
                _rig.Attack();
                _cooldown = Definition.AttackCooldown;
                Play("bite");
                _ctx.DamagePlayer(_damage, transform.position); // last: the run may end here, and take this drone away
            }
        }

        /// <summary>A Warden keeps this far (metres) from the player where the room lets it: its shots can be sidestepped from there.</summary>
        private const float WardenNearest = 1.2f;

        private Vector3 OrbitGoal(Vector3 feet, float angle) =>
            _ctx.InRoom(feet, feet + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * Definition.OrbitRadius, Definition.Radius + 0.2f);

        private void TickWarden(float dt)
        {
            Vector3 feet = _ctx.PlayerFeet;
            _orbitFlipIn -= dt;
            if (_orbitFlipIn <= 0f) { _orbitDir = -_orbitDir; _orbitFlipIn = Random.Range(2f, 4.5f); }
            Vector3 goal = OrbitGoal(feet, _orbitAngle);
            if (!_winding)
            {
                // A wall beside the player pulls the circle in. It turns round there rather than fly past their face, and it
                // keeps its pace where the circle is small, so that it is soon out of there.
                float room = (goal - feet).magnitude;
                float next = _orbitAngle + _orbitDir * (_stats.MoveSpeed / Mathf.Clamp(room, 0.5f, Definition.OrbitRadius)) * dt;
                Vector3 then = OrbitGoal(feet, next);
                float left = (then - feet).magnitude;
                if (left < WardenNearest && left < room) _orbitDir = -_orbitDir;
                else { _orbitAngle = next; goal = then; }
            }
            goal.y = _ctx.FloorY + Definition.BodyHeight + Mathf.Sin(_stateTime * 1.7f) * 0.06f;
            Vector3 pos = Vector3.MoveTowards(transform.position, goal, _stats.MoveSpeed * 1.4f * dt);
            pos += _ctx.Separation(this) * dt;
            transform.position = pos;

            Vector3 toHead = _ctx.PlayerHead - pos;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(toHead, Vector3.up), Definition.TurnSpeedDeg * dt);

            if (_winding)
            {
                _windup += dt;
                if (_windup >= Definition.AttackWindup)
                {
                    _winding = false;
                    Vector3 muzzle = _rig.Muzzle;
                    _ctx.Projectiles.Fire(muzzle, (_ctx.PlayerHead - muzzle).normalized * Definition.ProjectileSpeed, _damage);
                    _rig.Attack();
                    _cooldown = Definition.AttackCooldown * Random.Range(0.85f, 1.2f);
                    Play("wardenshot");
                }
            }
            else if (_cooldown <= 0f && Vector3.Angle(transform.forward, toHead) < 12f)
            {
                _winding = true;
                _windup = 0f;
            }
        }

        private void TickBreacher(float dt)
        {
            Vector3 feet = _ctx.PlayerFeet;
            Vector3 pos = transform.position;
            Vector3 to = Flat(feet - pos);
            float dist = to.magnitude;
            Vector3 dir = dist > 1e-3f ? to / dist : transform.forward;
            Face(dir, dt);

            if (_winding)
            {
                _windup += dt;
                if (_windup >= Definition.AttackWindup)
                {
                    _winding = false;
                    _rig.Attack();
                    Play("ram");
                    _cooldown = Definition.AttackCooldown;
                    if (dist <= Definition.AttackRange + 0.35f && Vector3.Dot(transform.forward, dir) > 0.5f)
                        _ctx.DamagePlayer(_damage, pos);
                }
                return; // planted while swinging
            }

            float align = Vector3.Dot(transform.forward, dir);
            if (dist > Definition.AttackRange && align > 0.7f)
                pos += transform.forward * (_stats.MoveSpeed * Mathf.Clamp01((align - 0.7f) / 0.3f)) * dt;
            pos += _ctx.Separation(this) * dt;
            pos.y = _ctx.FloorY + Definition.BodyHeight;
            transform.position = pos;

            if (dist <= Definition.AttackRange && _cooldown <= 0f && align > 0.8f)
            {
                _winding = true;
                _windup = 0f;
                Play("windup");
            }
        }

        private void Face(Vector3 flatDir, float dt)
        {
            if (flatDir.sqrMagnitude < 1e-4f) return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(flatDir, Vector3.up), Definition.TurnSpeedDeg * dt);
        }

        private void Play(string sound)
        {
            var clip = GameSounds.Get(sound);
            if (clip == null) return;
            _audio.pitch = Random.Range(0.95f, 1.05f);
            _audio.PlayOneShot(clip);
        }

        /// <summary>Its motors, louder and higher the faster it goes: where it is can be heard behind the player's back.</summary>
        private void Hum(float dt)
        {
            if (dt <= 0f)
            {
                _motor.volume = 0f; // paused
                return;
            }
            if (!_motor.isPlaying) _motor.Play(); // earbuds were connected, and the engine stopped all sound for it
            Vector3 at = transform.position;
            float go = Mathf.Clamp01((at - _soundAt).magnitude / dt / Mathf.Max(0.1f, _stats.MoveSpeed));
            _soundAt = at;
            float ease = 1f - Mathf.Exp(-dt * 6f);
            _motor.volume = Mathf.Lerp(_motor.volume, Kind == EnemyKind.Warden ? 0.8f + 0.2f * go : 0.3f + 0.7f * go, ease);
            _motor.pitch = Mathf.Lerp(_motor.pitch, 0.88f + 0.2f * go, ease);
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }
}

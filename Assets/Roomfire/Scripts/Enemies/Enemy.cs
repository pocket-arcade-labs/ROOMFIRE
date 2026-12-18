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

        private const float EmergeSeconds = 0.6f;
        private const float DeathSeconds = 0.3f;

        private PveContext _ctx;
        private EnemyStats _stats;
        private Transform _model, _telegraph;
        private Vector3 _telegraphScale;
        private AudioSource _audio;
        private Collider _collider;

        private State _state;
        private float _stateTime, _cooldown, _windup, _hitPunch, _orbitAngle, _orbitDir = 1f, _orbitFlipIn;
        private Vector3 _emergeFrom, _emergeTo, _knock;
        private Vector3 _portalCenter, _portalForward;
        private bool _winding;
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
            if (def.Prefab != null)
            {
                _model = Instantiate(def.Prefab, transform, false).transform;
                _telegraph = _model.Find("Telegraph");
            }
            else
            {
                _telegraph = PlaceholderEnemyModels.Build(def.Kind, transform);
                _model = transform.GetChild(0);
            }
            if (_telegraph != null) _telegraphScale = _telegraph.localScale;
            RuntimeMaterials.SetLayerRecursive(gameObject, Layers.Enemy);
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

            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.spatialBlend = 1f;
            _audio.rolloffMode = AudioRolloffMode.Linear;
            _audio.minDistance = 0.5f;
            _audio.maxDistance = 12f;
            _audio.dopplerLevel = 0f;
        }

        /// <summary>Starts emerging from a portal. <paramref name="portalRot"/> faces into the room.</summary>
        public void Spawn(Vector3 portalCenter, Quaternion portalRot, float healthScale)
        {
            MaxHealth = _stats.MaxHealth * healthScale;
            Health = MaxHealth;
            _emergeFrom = portalCenter - portalRot * Vector3.forward * 0.3f;
            Vector3 fwd = portalRot * Vector3.forward;
            _portalCenter = portalCenter;
            _portalForward = fwd;
            _emergeTo = portalCenter + fwd * (Definition.Radius + 0.35f);
            if (Kind != EnemyKind.Warden) _emergeTo.y = _ctx.FloorY + Definition.BodyHeight;
            transform.SetPositionAndRotation(_emergeFrom, Quaternion.LookRotation(Flat(fwd), Vector3.up));
            _model.localScale = Vector3.one;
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
            Play(Definition.Spawn != null ? Definition.Spawn : EnemySounds.Spawn);
        }

        public void OnHit(in HitInfo hit)
        {
            if (!IsAlive) return;
            float facing = Vector3.Dot(transform.forward, -hit.Direction);
            float dmg = EnemyDamage.Apply(in _stats, hit.Damage, facing);
            Health -= dmg;
            _hitPunch = 1f;
            _ctx.Fx.Sparks(hit.Point, hit.Normal, facing <= -EnemyDamage.ConeCos && _stats.FrontArmor > 0f);
            _ctx.Hit(this, dmg, Health <= 0f);
            if (Health <= 0f) Die();
        }

        /// <summary>Removes without scoring (run reset).</summary>
        public void Despawn()
        {
            var decals = Roomfire.Weapons.ImpactDecals.Instance;
            if (decals != null) decals.ReleaseUnder(transform);
            _state = State.Inactive;
            gameObject.SetActive(false);
        }

        private void Die()
        {
            Health = 0f;
            _state = State.Dying;
            _stateTime = 0f;
            _collider.enabled = false;
            _ctx.Fx.Burst(transform.position, Kind == EnemyKind.Breacher ? 1.6f : Kind == EnemyKind.Warden ? 1f : 0.6f);
            Play(Definition.Death != null ? Definition.Death : EnemySounds.Death);
            _ctx.Killed(this);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            _stateTime += dt;
            switch (_state)
            {
                case State.Emerging:
                    float k = Mathf.Clamp01(_stateTime / EmergeSeconds);
                    float e = 1f - (1f - k) * (1f - k);
                    transform.position = Vector3.LerpUnclamped(_emergeFrom, _emergeTo, e);
                    if (k >= 1f) { _state = State.Active; _stateTime = 0f; }
                    break;
                case State.Active:
                    _cooldown -= dt;
                    if (Kind == EnemyKind.Skitter) TickSkitter(dt);
                    else if (Kind == EnemyKind.Warden) TickWarden(dt);
                    else TickBreacher(dt);
                    break;
                case State.Dying:
                    float d = Mathf.Clamp01(_stateTime / DeathSeconds);
                    _model.localScale = Vector3.one * (1f - d * d);
                    if (d >= 1f && !_audio.isPlaying) Despawn();
                    else if (d >= 1f) _model.localScale = Vector3.zero;
                    return;
                default:
                    return;
            }

            if (_hitPunch > 0f)
            {
                _hitPunch = Mathf.Max(0f, _hitPunch - dt * 12f);
                _model.localScale = Vector3.one * (1f + 0.07f * _hitPunch);
            }
            if (_telegraph != null)
                _telegraph.localScale = _telegraphScale * (_winding ? 1f + 0.8f * Mathf.Clamp01(_windup / Mathf.Max(0.01f, Definition.AttackWindup)) : 1f);
        }

        /// <summary>
        /// The contact shadow follows the body after it moved this frame: gone while the body is still
        /// behind the wall, fading in as it comes through, faded with the lift above its walking height
        /// and with the death shrink.
        /// </summary>
        private void LateUpdate()
        {
            if (_shadow == null || _state == State.Inactive) return;
            float fade = 1f;
            if (_state == State.Emerging)
                fade = Vector3.Dot(transform.position - _portalCenter, _portalForward) / (Definition.Radius + 0.35f);
            float lift = transform.position.y - (_ctx.FloorY + Definition.BodyHeight);
            _shadow.Place(transform, _ctx.FloorY, lift, _model.localScale.x, fade);
        }

        private void TickSkitter(float dt)
        {
            Vector3 feet = _ctx.PlayerFeet;
            Vector3 pos = transform.position;
            Vector3 to = Flat(feet - pos);
            float dist = to.magnitude;
            Vector3 dir = dist > 1e-3f ? to / dist : transform.forward;

            Vector3 vel = _knock.sqrMagnitude > 0.01f ? _knock : dir * _stats.MoveSpeed;
            _knock = Vector3.MoveTowards(_knock, Vector3.zero, 6f * dt);
            pos += (vel + _ctx.Separation(this)) * dt;
            pos.y = _ctx.FloorY + Definition.BodyHeight + Mathf.Abs(Mathf.Sin(_stateTime * 17f)) * 0.012f;
            transform.position = pos;
            Face(dir, dt);

            if (dist <= Definition.AttackRange && _cooldown <= 0f)
            {
                _ctx.DamagePlayer(_stats.ContactDamage, transform.position);
                _knock = -dir * 2.4f; // bump off and come again
                _cooldown = Definition.AttackCooldown;
                Play(Definition.Attack != null ? Definition.Attack : EnemySounds.Bump);
            }
        }

        private void TickWarden(float dt)
        {
            Vector3 feet = _ctx.PlayerFeet;
            _orbitFlipIn -= dt;
            if (_orbitFlipIn <= 0f) { _orbitDir = -_orbitDir; _orbitFlipIn = Random.Range(2f, 4.5f); }
            if (!_winding) _orbitAngle += _orbitDir * (_stats.MoveSpeed / Definition.OrbitRadius) * dt;

            Vector3 goal = feet + new Vector3(Mathf.Sin(_orbitAngle), 0f, Mathf.Cos(_orbitAngle)) * Definition.OrbitRadius;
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
                    Vector3 muzzle = pos + transform.forward * (Definition.Radius + 0.05f);
                    _ctx.Projectiles.Fire(muzzle, (_ctx.PlayerHead - muzzle).normalized * Definition.ProjectileSpeed, _stats.ContactDamage);
                    _cooldown = Definition.AttackCooldown * Random.Range(0.85f, 1.2f);
                    Play(Definition.Attack != null ? Definition.Attack : EnemySounds.Shot);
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
                    if (dist <= Definition.AttackRange + 0.35f && Vector3.Dot(transform.forward, dir) > 0.5f)
                        _ctx.DamagePlayer(_stats.ContactDamage, pos);
                    _cooldown = Definition.AttackCooldown;
                }
                return; // planted while swinging
            }

            float align = Vector3.Dot(transform.forward, dir);
            if (dist > Definition.AttackRange && align > 0.7f)
                pos += transform.forward * (_stats.MoveSpeed * Mathf.Clamp01((align - 0.7f) / 0.3f)) * dt;
            pos += _ctx.Separation(this) * dt;
            pos.y = _ctx.FloorY + Definition.BodyHeight + Mathf.Abs(Mathf.Sin(_stateTime * 4f)) * 0.02f;
            transform.position = pos;

            if (dist <= Definition.AttackRange && _cooldown <= 0f && align > 0.8f)
            {
                _winding = true;
                _windup = 0f;
                Play(Definition.Attack != null ? Definition.Attack : EnemySounds.Windup);
            }
        }

        private void Face(Vector3 flatDir, float dt)
        {
            if (flatDir.sqrMagnitude < 1e-4f) return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(flatDir, Vector3.up), Definition.TurnSpeedDeg * dt);
        }

        private void Play(AudioClip clip)
        {
            if (clip == null) return;
            _audio.pitch = Random.Range(0.94f, 1.06f);
            _audio.PlayOneShot(clip);
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }
}

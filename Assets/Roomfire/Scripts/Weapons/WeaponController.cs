using System;
using Roomfire.Core;
using Roomfire.Enemies;
using UnityEngine;

namespace Roomfire.Weapons
{
    public struct ShotEvent
    {
        public int WeaponId;
        public Vector3 Origin;
        public Vector3 Direction;
        public bool Hit;
        public Vector3 HitPoint;
        public Vector3 HitNormal;
        public float HitDistance;
        public Collider HitCollider;
        public int AmmoLeft;
    }

    /// <summary>
    /// Local weapon logic: fire modes, fire rate, ammo, reload, aim, spread and hitscan.
    /// In multiplayer the same shots are also sent as claims; the host re-validates them with
    /// <see cref="Match.ProcessShot"/>, so this class is presentation + prediction only.
    /// </summary>
    public sealed class WeaponController : MonoBehaviour
    {
        public WeaponDefinition Definition { get; private set; }
        public int AmmoInMag { get; private set; }
        public int AmmoReserve { get; private set; }
        public bool IsReloading { get; private set; }
        public bool IsAiming { get; private set; }
        /// <summary>Extra spread from sustained fire, degrees. Decays when not firing.</summary>
        public float Bloom { get; private set; }
        /// <summary>0..1 reload progress for the HUD.</summary>
        public float ReloadProgress => IsReloading ? Mathf.Clamp01(1f - (_reloadEnd - Time.time) / Mathf.Max(0.01f, Stats.ReloadSeconds)) : 0f;
        /// <summary>Current total spread half-angle in degrees.</summary>
        public float CurrentSpread => (IsAiming ? Stats.AimSpread : Stats.HipSpread) + Bloom;
        /// <summary>
        /// True outside multiplayer. A multiplayer match turns it off so the reserve counts down
        /// exactly as the host's copy does (<see cref="Match"/> refuses reloads from an empty reserve).
        /// </summary>
        public bool InfiniteReserve = true;
        /// <summary>
        /// False outside multiplayer. A multiplayer match turns it on: the host validates shots,
        /// reloads and ammo against <see cref="WeaponCatalog"/>, so this phone must count with the
        /// same numbers even when the equipped asset has been tuned.
        /// </summary>
        public bool CatalogStats;
        /// <summary>The numbers this weapon fires, reloads and counts ammo with (see <see cref="CatalogStats"/>).</summary>
        public WeaponStats Stats => CatalogStats && WeaponCatalog.IsValid(Definition.Id) ? WeaponCatalog.Get(Definition.Id) : Definition.Stats;
        public int ShooterId;

        /// <summary>A weapon was equipped (also raised on <see cref="Init"/>).</summary>
        public event Action<WeaponDefinition> Equipped;
        public event Action<ShotEvent> Fired;
        /// <summary>Every pellet that hits something, and the way it flew (ImpactFx); raised before Fired.</summary>
        public event Action<RaycastHit, Vector3> Impact;
        /// <summary>Every pellet that met no collider, and the way it flew: the real thing there may still be found.</summary>
        public event Action<Vector3> Missed;
        public event Action ReloadStarted;
        public event Action ReloadFinished;
        public event Action DryFired;
        public event Action<bool> AimChanged;

        private Camera _camera;
        private PlayerInputState _input;
        private FireCadence _cadence;
        private float _reloadEnd;
        private bool _triggerReleased = true;
        private int _rayMask = Layers.HitscanMask;
        private System.Random _rng = new System.Random(7);

        public void Init(Camera camera, PlayerInputState input, WeaponDefinition def)
        {
            _camera = camera;
            _input = input;
            Equip(def);
        }

        public void Equip(WeaponDefinition def)
        {
            Definition = def;
            Refill();
            Equipped?.Invoke(def);
        }

        /// <summary>Full magazine and reserve, reload cancelled: what the host gives a player on every spawn.</summary>
        public void Refill()
        {
            AmmoInMag = Stats.MagazineSize;
            AmmoReserve = Stats.ReserveAmmo;
            IsReloading = false;
            Bloom = 0f;
            _cadence.Reset();
        }

        public void SetRayMask(int mask) => _rayMask = mask;

        private void Update()
        {
            if (Definition == null || _input == null) return;
            float now = Time.time;
            double shotClock = Time.timeAsDouble;
            var s = Stats;

            // A reload holds the weapon down in its reload pose: an AIM tap during it is dropped, not kept,
            // so the sights never come up through the reload animation.
            if (IsReloading && _input.Aiming) _input.Aiming = false;
            if (IsAiming != _input.Aiming)
            {
                IsAiming = _input.Aiming;
                AimChanged?.Invoke(IsAiming);
            }

            if (IsReloading)
            {
                if (now >= _reloadEnd) FinishReload();
            }
            else if (_input.ConsumeReload())
            {
                StartReload();
            }

            bool fire = _input.FireHeld;
            if (!fire) _triggerReleased = true;

            if (fire && !IsReloading && _cadence.Ready(shotClock))
            {
                bool needsRelease = s.FireMode != FireMode.Auto;
                if (!needsRelease || _triggerReleased)
                {
                    _triggerReleased = false;
                    if (AmmoInMag > 0)
                    {
                        _cadence.Fire(shotClock, s.SecondsBetweenShots);
                        Shoot();
                    }
                    else
                    {
                        DryFired?.Invoke();
                        _cadence.Hold(shotClock, 0.25);
                        if (AmmoReserve > 0) StartReload();
                    }
                }
            }

            float decay = fire ? 1.5f : 7f;
            Bloom = Mathf.Max(0f, Bloom - Bloom * decay * Time.deltaTime - 0.2f * Time.deltaTime);
        }

        private void Shoot()
        {
            var s = Stats;
            AmmoInMag--;

            Transform cam = _camera.transform;
            Vector3 origin = cam.position;
            int pellets = Mathf.Max(1, s.Pellets);
            float spread = CurrentSpread;
            // Through the screen centre, where the crosshair is: the AR camera's projection carries the
            // lens's principal-point offset, so cam.forward is a little off the centre, and the error
            // flips sign between the two landscape sides.
            Vector3 aim = _camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)).direction;

            var ev = new ShotEvent { WeaponId = s.Id, Origin = origin, AmmoLeft = AmmoInMag };
            for (int p = 0; p < pellets; p++)
            {
                Vector3 dir = SpreadDirection(cam, aim, spread);
                if (p == 0) ev.Direction = dir;
                float range = s.MaxRange > 0 ? s.MaxRange : 50f;
                if (!Physics.Raycast(origin, dir, out RaycastHit hit, range, _rayMask, QueryTriggerInteraction.Ignore)) Missed?.Invoke(dir);
                else
                {
                    ThroughTheWall(dir, ref hit);
                    // Scanned planes are a guess at the room and take marks only: none ever stands between a shot and a player.
                    if (hit.collider.gameObject.layer == Layers.Room && (_rayMask & Layers.PlayerMask) != 0 &&
                        Physics.Raycast(origin, dir, out RaycastHit player, range, Layers.PlayerMask, QueryTriggerInteraction.Ignore)) hit = player;
                    float dmg = DamageModel.PelletDamage(in s, hit.distance);
                    if (hit.collider.TryGetComponent(out IHittable target) || TryParentHittable(hit.collider, out target))
                    {
                        target.OnHit(new HitInfo
                        {
                            WeaponId = s.Id, ShooterId = ShooterId, Point = hit.point, Normal = hit.normal,
                            Direction = dir, Distance = hit.distance, Damage = dmg, Pellets = 1,
                        });
                    }
                    Impact?.Invoke(hit, dir);
                    if (!ev.Hit)
                    {
                        ev.Hit = true;
                        ev.HitPoint = hit.point;
                        ev.HitNormal = hit.normal;
                        ev.HitDistance = hit.distance;
                        ev.HitCollider = hit.collider;
                    }
                }
            }

            Bloom = Mathf.Min(Bloom + Definition.Recoil.Bloom * (IsAiming ? 0.5f : 1f), 6f);
            Fired?.Invoke(ev);
        }

        /// <summary>Where a drone broke through there is no wall any more: the shot goes on, to a drone that is still in the hole.</summary>
        private void ThroughTheWall(Vector3 dir, ref RaycastHit hit)
        {
            const float past = 0.01f, depth = 1.2f;
            if (hit.collider.gameObject.layer != Layers.Room || (_rayMask & (1 << Layers.Enemy)) == 0 || !WallBreach.At(hit.point)) return;
            if (!Physics.Raycast(hit.point + dir * past, dir, out RaycastHit inside, depth, 1 << Layers.Enemy, QueryTriggerInteraction.Ignore)) return;
            inside.distance += hit.distance + past;
            hit = inside;
        }

        private static bool TryParentHittable(Collider c, out IHittable target)
        {
            var rb = c.attachedRigidbody;
            if (rb != null && rb.TryGetComponent(out target)) return true;
            target = null;
            return false;
        }

        private Vector3 SpreadDirection(Transform cam, Vector3 aim, float halfAngleDeg)
        {
            if (halfAngleDeg <= 0f) return aim;
            // Uniform within a disc, mapped to the cone: no allocations, deterministic per seed.
            double r = Math.Sqrt(_rng.NextDouble()) * Math.Tan(halfAngleDeg * Mathf.Deg2Rad);
            double a = _rng.NextDouble() * Math.PI * 2.0;
            Vector3 d = aim + cam.right * (float)(r * Math.Cos(a)) + cam.up * (float)(r * Math.Sin(a));
            return d.normalized;
        }

        public void StartReload()
        {
            if (IsReloading || AmmoInMag >= Stats.MagazineSize) return;
            if (!InfiniteReserve && AmmoReserve <= 0) return;
            IsReloading = true;
            _reloadEnd = Time.time + Stats.ReloadSeconds;
            if (_input.Aiming) _input.Aiming = false;
            ReloadStarted?.Invoke();
        }

        private void FinishReload()
        {
            int need = Stats.MagazineSize - AmmoInMag;
            int take = InfiniteReserve ? need : Mathf.Min(need, AmmoReserve);
            AmmoInMag += take;
            if (!InfiniteReserve) AmmoReserve -= take;
            IsReloading = false;
            ReloadFinished?.Invoke();
        }
    }
}

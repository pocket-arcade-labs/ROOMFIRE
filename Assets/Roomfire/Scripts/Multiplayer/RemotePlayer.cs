using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// Another player in the room: an invisible capsule on the PlayerHitbox layer, placed from
    /// interpolated pose sync (100 ms buffer, spec §5.2). It only reports local hits to
    /// <see cref="NetMatch"/>; damage is decided by the host.
    /// </summary>
    public sealed class RemotePlayer : MonoBehaviour, IHittable
    {
        public const double InterpolationDelay = 0.1;

        public int Id { get; private set; }
        public readonly PoseHistory History = new PoseHistory();
        /// <summary>Where this player walked in the last seconds, for the kill-cam.</summary>
        public readonly PathTrail Trail = new PathTrail();
        public bool Alive = true;
        public Team Team;
        /// <summary>Latest interpolated device pose in this device's world space.</summary>
        public Vector3 DevicePosition { get; private set; }
        public Vector3 DeviceForward { get; private set; } = Vector3.forward;
        /// <summary>
        /// A fresh pose was placed this frame: false with no pose yet or when the latest is older
        /// than <see cref="FoeTags.StaleSeconds"/> (tracking lost on that phone, or the link dropped). Then nobody
        /// knows where they are, and they are not hit where they were.
        /// </summary>
        public bool Tracked { get; private set; }
        /// <summary>Top of the hit capsule (head height) in this device's world space, from the latest render.</summary>
        public Vector3 HeadTop { get; private set; }
        /// <summary>Bottom of the body axis (floor) in this device's world space, from the latest render.</summary>
        public Vector3 BodyBottom { get; private set; }

        private CapsuleCollider _capsule;
        private NetMatch _match;
        private float _floorY;

        public SurfaceKind Surface => SurfaceKind.Room;

        public static RemotePlayer Create(int id, NetMatch match, Transform parent)
        {
            var go = new GameObject("RemotePlayer_" + id) { layer = Layers.PlayerHitbox };
            go.transform.SetParent(parent, false);
            var rp = go.AddComponent<RemotePlayer>();
            rp.Id = id;
            rp._match = match;
            rp._capsule = go.AddComponent<CapsuleCollider>();
            rp._capsule.direction = 1;
            rp._capsule.radius = PlayerCapsule.Radius;
            rp._capsule.height = 1.8f;
            return rp;
        }

        public void SetFloor(float sharedFloorY) => _floorY = sharedFloorY;

        public void OnHit(in HitInfo hit) => _match.OnLocalHit(Id, in hit);

        /// <summary>Places the capsule at the pose the local player is seeing (host time minus the buffer).</summary>
        public void Render(double hostNow)
        {
            if (!History.Sample(hostNow - InterpolationDelay, hostNow, out var s))
            {
                Tracked = false;
                _capsule.enabled = false;
                return;
            }
            Tracked = !FoeTags.IsStale(History.Latest.Time, hostNow);
            if (Tracked) Trail.Add(s.Time, s.Position);
            var dev = SharedOrigin.ToVector3(s.Position);
            var fwd = SharedOrigin.ToVector3(s.Forward);
            DevicePosition = SharedOrigin.ToWorld(dev);
            DeviceForward = SharedOrigin.ToWorld(Quaternion.LookRotation(fwd.sqrMagnitude > 1e-6f ? fwd : Vector3.forward)) * Vector3.forward;

            PlayerCapsule.Axis(in s, _floorY, out var bottom, out var top);
            var b = SharedOrigin.ToWorld(SharedOrigin.ToVector3(bottom));
            var t = SharedOrigin.ToWorld(SharedOrigin.ToVector3(top));
            BodyBottom = b;
            HeadTop = t + Vector3.up * PlayerCapsule.Radius;
            transform.position = (b + t) * 0.5f;
            transform.rotation = Quaternion.identity;
            _capsule.height = Mathf.Max(0.6f, (t - b).magnitude + 2f * PlayerCapsule.Radius);
            // Local hits use the generous radius; the host re-checks with the real one.
            _capsule.radius = PlayerCapsule.Radius + PlayerCapsule.Tolerance * 0.5f;
            _capsule.enabled = Alive && Tracked;
        }
    }
}

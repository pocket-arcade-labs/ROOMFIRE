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
        public bool Alive = true;
        public Team Team;
        /// <summary>Latest interpolated device pose in this device's world space.</summary>
        public Vector3 DevicePosition { get; private set; }
        public Vector3 DeviceForward { get; private set; } = Vector3.forward;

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
                _capsule.enabled = false;
                return;
            }
            var dev = SharedOrigin.ToVector3(s.Position);
            var fwd = SharedOrigin.ToVector3(s.Forward);
            DevicePosition = SharedOrigin.ToWorld(dev);
            DeviceForward = SharedOrigin.ToWorld(Quaternion.LookRotation(fwd.sqrMagnitude > 1e-6f ? fwd : Vector3.forward)) * Vector3.forward;

            PlayerCapsule.Axis(in s, _floorY, out var bottom, out var top);
            var b = SharedOrigin.ToWorld(SharedOrigin.ToVector3(bottom));
            var t = SharedOrigin.ToWorld(SharedOrigin.ToVector3(top));
            transform.position = (b + t) * 0.5f;
            transform.rotation = Quaternion.identity;
            _capsule.height = Mathf.Max(0.6f, (t - b).magnitude + 2f * PlayerCapsule.Radius);
            // Local hits use the generous radius; the host re-checks with the real one.
            _capsule.radius = PlayerCapsule.Radius + PlayerCapsule.Tolerance * 0.5f;
            _capsule.enabled = Alive;
        }
    }
}

using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// The common coordinate frame every device agrees on (spec §5.1.3). Everything sent over the
    /// network is in shared space; each device maps it to its own AR session space through this
    /// pose. Identity until anchored by the origin marker (image tracking); re-anchoring just
    /// replaces the pose, and <see cref="OriginHold"/> keeps it on its spot in the room meanwhile.
    /// </summary>
    public static class SharedOrigin
    {
        private static Vector3 _pos;
        private static Quaternion _rot = Quaternion.identity;
        private static Quaternion _inv = Quaternion.identity;

        public static bool Anchored { get; private set; }
        /// <summary>It was put somewhere else, or taken away; not raised by <see cref="Follow"/>.</summary>
        public static event System.Action Changed;
        public static Pose Here => new Pose(_pos, _rot);

        /// <summary>Sets the origin to the marker's pose in this device's session space, yaw only (gravity is shared).</summary>
        public static void Anchor(Vector3 position, Quaternion rotation)
        {
            Follow(position, rotation);
            Anchored = true;
            Changed?.Invoke();
        }

        /// <summary>The same spot in the room, in the coordinates it has on this phone by now.</summary>
        public static void Follow(Vector3 position, Quaternion rotation)
        {
            var f = rotation * Vector3.forward;
            f.y = 0f;
            _pos = position;
            _rot = f.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(f.normalized, Vector3.up) : Quaternion.identity;
            _inv = Quaternion.Inverse(_rot);
        }

        /// <summary>
        /// Sets the origin from a marker seen at <paramref name="markerWorldPos"/> / <paramref name="markerWorldRot"/>
        /// whose pose in shared space is known (the host may show the marker again away from the first spot).
        /// </summary>
        public static void AnchorFromMarker(Vector3 markerWorldPos, Quaternion markerWorldRot, Vector3 markerSharedPos, float markerSharedYaw)
        {
            var f = markerWorldRot * Vector3.forward;
            f.y = 0f;
            var yawWorld = f.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(f.normalized, Vector3.up) : Quaternion.identity;
            var rot = yawWorld * Quaternion.Inverse(Quaternion.Euler(0f, markerSharedYaw, 0f));
            Anchor(markerWorldPos - rot * markerSharedPos, rot);
        }

        /// <summary>Yaw in degrees of a world rotation, measured in shared space.</summary>
        public static float SharedYaw(Quaternion world)
        {
            var f = _inv * (world * Vector3.forward);
            return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        public static void Reset()
        {
            _pos = Vector3.zero; _rot = Quaternion.identity; _inv = Quaternion.identity;
            Anchored = false;
            Changed?.Invoke();
        }

        public static Vector3 ToShared(Vector3 world) => _inv * (world - _pos);
        public static Quaternion ToShared(Quaternion world) => _inv * world;
        public static Vector3 DirToShared(Vector3 world) => _inv * world;
        public static Vector3 ToWorld(Vector3 shared) => _pos + _rot * shared;
        public static Quaternion ToWorld(Quaternion shared) => _rot * shared;

        public static V3 ToV3(Vector3 v) => new V3(v.x, v.y, v.z);
        public static Vector3 ToVector3(V3 v) => new Vector3(v.X, v.Y, v.Z);
    }
}

using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// The common coordinate frame every device agrees on (spec §5.1.3). Everything sent over the
    /// network is in shared space; each device maps it to its own AR session space through this
    /// pose. Identity until anchored by the origin marker (image tracking); re-anchoring just
    /// replaces the pose.
    /// </summary>
    public static class SharedOrigin
    {
        private static Vector3 _pos;
        private static Quaternion _rot = Quaternion.identity;
        private static Quaternion _inv = Quaternion.identity;

        public static bool Anchored { get; private set; }
        public static event System.Action Changed;

        /// <summary>Sets the origin to the marker's pose in this device's session space, yaw only (gravity is shared).</summary>
        public static void Anchor(Vector3 position, Quaternion rotation)
        {
            var f = rotation * Vector3.forward;
            f.y = 0f;
            _pos = position;
            _rot = f.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(f.normalized, Vector3.up) : Quaternion.identity;
            _inv = Quaternion.Inverse(_rot);
            Anchored = true;
            Changed?.Invoke();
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

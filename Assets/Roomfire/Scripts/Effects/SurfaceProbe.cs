using System.Collections.Generic;
using Roomfire.CameraRig;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Roomfire.Effects
{
    /// <summary>
    /// Finds the real thing a shot meets where no scanned plane has a collider: a cupboard, a sofa, a box.
    /// ARKit answers with a plane fitted to what it sees round the ray, ARCore with its depth map (while
    /// <see cref="ArRig.SetSurfaces"/> has it running). One ray per shot, through a point of
    /// the screen.
    /// </summary>
    public sealed class SurfaceProbe
    {
        public const float Farthest = 9f;

#if UNITY_IOS
        private const TrackableType Kinds = TrackableType.PlaneWithinPolygon | TrackableType.PlaneEstimated;
#else
        private const TrackableType Kinds = TrackableType.PlaneWithinPolygon | TrackableType.Depth;
#endif
        private readonly ArRig _rig;
        private readonly List<ARRaycastHit> _hits = new List<ARRaycastHit>(8);

        public SurfaceProbe(ArRig rig) { _rig = rig; }

        /// <summary>The nearest real surface behind a viewport point, its normal towards the eye.</summary>
        public bool Cast(Vector2 viewport, out Vector3 point, out Vector3 normal)
        {
            point = normal = Vector3.zero;
            if (_rig == null || _rig.Raycasts == null || !_rig.Raycasts.enabled || _rig.Raycasts.subsystem == null || !_rig.Raycasts.subsystem.running) return false;
            var screen = new Vector2(viewport.x * Screen.width, viewport.y * Screen.height);
            if (!_rig.Raycasts.Raycast(screen, _hits, Kinds) || _hits.Count == 0) return false;
            var hit = _hits[0];
            Vector3 eye = _rig.WorldCamera.transform.position;
            point = hit.pose.position;
            if ((point - eye).sqrMagnitude > Farthest * Farthest) return false;
            normal = hit.pose.up;
            if (Vector3.Dot(normal, eye - point) < 0f) normal = -normal;
            normal = Square(normal);
            return true;
        }

        /// <summary>Rooms are built square: a normal that is nearly upright or nearly level is made so.</summary>
        public static Vector3 Square(Vector3 n)
        {
            if (Mathf.Abs(n.y) > 0.92f) return n.y > 0f ? Vector3.up : Vector3.down;
            if (Mathf.Abs(n.y) < 0.26f) return new Vector3(n.x, 0f, n.z).normalized;
            return n.normalized;
        }
    }
}

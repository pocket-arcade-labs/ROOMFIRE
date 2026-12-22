using System.Collections.Generic;
using UnityEngine;

namespace Roomfire.Enemies
{
    /// <summary>
    /// Exact ray hits on a part's own mesh, so a bullet mark sits on the armour the player sees and not on
    /// the loose collider round it. One per mesh, shared by every drone of its kind; needs the mesh readable
    /// (ArtImportRules keeps Art/Enemies so).
    /// </summary>
    public sealed class MeshTrace
    {
        private static readonly Dictionary<Mesh, MeshTrace> Cache = new Dictionary<Mesh, MeshTrace>();

        private readonly Vector3[] _v;
        private readonly int[] _t;
        private readonly Bounds _bounds;

        public MeshTrace(Vector3[] vertices, int[] triangles, Bounds bounds)
        {
            _v = vertices;
            _t = triangles;
            _bounds = bounds;
        }

        /// <summary>The trace of <paramref name="mesh"/>, or null when it can't be read.</summary>
        public static MeshTrace For(Mesh mesh)
        {
            if (mesh == null) return null;
            if (!Cache.TryGetValue(mesh, out var trace))
            {
                trace = mesh.isReadable ? new MeshTrace(mesh.vertices, mesh.triangles, mesh.bounds) : null;
                Cache[mesh] = trace;
            }
            return trace;
        }

        /// <summary>Nearest front face within <paramref name="max"/> along the ray, in the mesh's space (direction of length 1).</summary>
        public bool Raycast(Vector3 origin, Vector3 dir, float max, out float distance, out Vector3 normal)
        {
            distance = max;
            normal = default;
            if (!_bounds.IntersectRay(new Ray(origin, dir), out float enter) || enter > max) return false;
            bool hit = false;
            for (int i = 0; i < _t.Length; i += 3)
            {
                Vector3 a = _v[_t[i]];
                Vector3 e1 = _v[_t[i + 1]] - a, e2 = _v[_t[i + 2]] - a;
                Vector3 n = Vector3.Cross(e1, e2);                  // out of the front face (Unity winds clockwise)
                float along = Vector3.Dot(dir, n);
                if (along >= -1e-12f) continue;                    // from behind, or edge on
                Vector3 s = origin - a;
                float t = -Vector3.Dot(s, n) / along;
                if (t < 0f || t >= distance) continue;
                Vector3 q = Vector3.Cross(s, dir);
                float u = -Vector3.Dot(e2, q) / along, w = Vector3.Dot(e1, q) / along;
                if (u < 0f || w < 0f || u + w > 1f) continue;
                distance = t;
                normal = n;
                hit = true;
            }
            if (hit) normal.Normalize();
            return hit;
        }
    }
}

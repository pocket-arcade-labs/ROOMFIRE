using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Enemies
{
    /// <summary>
    /// Block-out models for the three drones, built from primitives so PvE is playable before the
    /// Blender assets exist. Named PLACEHOLDER_ART so the release check refuses to ship them.
    /// Proportions follow the design brief: Skitter knee-high, Warden head-height, Breacher 1.6 m.
    /// </summary>
    public static class PlaceholderEnemyModels
    {
        public const string Tag = "PLACEHOLDER_ART_Enemy";

        private static Material _hull, _hullDark, _joint, _accent, _weakPoint;

        /// <summary>Builds the model under <paramref name="root"/>; returns the telegraph light element.</summary>
        public static Transform Build(EnemyKind kind, Transform root)
        {
            EnsureMaterials();
            var model = new GameObject(Tag + "_" + kind).transform;
            model.SetParent(root, false);
            switch (kind)
            {
                case EnemyKind.Skitter: return Skitter(model);
                case EnemyKind.Warden: return Warden(model);
                default: return Breacher(model);
            }
        }

        private static Transform Skitter(Transform m)
        {
            Part(m, PrimitiveType.Cube, _hull, new Vector3(0f, 0.02f, 0f), new Vector3(0.24f, 0.07f, 0.3f));
            Part(m, PrimitiveType.Cube, _hullDark, new Vector3(0f, 0.065f, -0.03f), new Vector3(0.16f, 0.03f, 0.18f));
            for (int i = 0; i < 4; i++)
            {
                float sx = (i & 1) == 0 ? -1f : 1f, sz = i < 2 ? 1f : -1f;
                var leg = Part(m, PrimitiveType.Cube, _joint, new Vector3(0.15f * sx, -0.02f, 0.1f * sz), new Vector3(0.12f, 0.025f, 0.03f));
                leg.localRotation = Quaternion.Euler(0f, 20f * sx * sz, -35f * sx);
            }
            return Part(m, PrimitiveType.Cube, _accent, new Vector3(0f, 0.03f, 0.152f), new Vector3(0.14f, 0.018f, 0.01f));
        }

        private static Transform Warden(Transform m)
        {
            Part(m, PrimitiveType.Sphere, _hull, Vector3.zero, new Vector3(0.36f, 0.3f, 0.36f));
            var ring = Part(m, PrimitiveType.Cylinder, _hullDark, Vector3.zero, new Vector3(0.46f, 0.012f, 0.46f));
            ring.localRotation = Quaternion.identity;
            Part(m, PrimitiveType.Cube, _joint, new Vector3(0.25f, 0f, -0.02f), new Vector3(0.08f, 0.02f, 0.2f));
            Part(m, PrimitiveType.Cube, _joint, new Vector3(-0.25f, 0f, -0.02f), new Vector3(0.08f, 0.02f, 0.2f));
            Part(m, PrimitiveType.Cylinder, _hullDark, new Vector3(0f, 0f, 0.16f), new Vector3(0.12f, 0.03f, 0.12f)).localRotation = Quaternion.Euler(90f, 0f, 0f);
            var lens = Part(m, PrimitiveType.Sphere, _accent, new Vector3(0f, 0f, 0.185f), new Vector3(0.07f, 0.07f, 0.02f));
            return lens;
        }

        private static Transform Breacher(Transform m)
        {
            // Root sits at body centre (0.75 m); legs reach the floor.
            Part(m, PrimitiveType.Cube, _hull, new Vector3(0f, 0.25f, 0f), new Vector3(0.62f, 0.62f, 0.44f));
            Part(m, PrimitiveType.Cube, _hullDark, new Vector3(0f, 0.27f, 0.25f), new Vector3(0.72f, 0.7f, 0.07f)); // front armour
            Part(m, PrimitiveType.Cube, _hullDark, new Vector3(0f, 0.65f, 0.05f), new Vector3(0.3f, 0.16f, 0.28f)); // sensor head
            Part(m, PrimitiveType.Cube, _accent, new Vector3(0f, 0.65f, 0.195f), new Vector3(0.2f, 0.03f, 0.01f));
            Part(m, PrimitiveType.Cube, _joint, new Vector3(0.2f, -0.4f, 0f), new Vector3(0.16f, 0.7f, 0.2f));
            Part(m, PrimitiveType.Cube, _joint, new Vector3(-0.2f, -0.4f, 0f), new Vector3(0.16f, 0.7f, 0.2f));
            Part(m, PrimitiveType.Cube, _hullDark, new Vector3(0.42f, 0.2f, 0.05f), new Vector3(0.18f, 0.5f, 0.22f));
            Part(m, PrimitiveType.Cube, _hullDark, new Vector3(-0.42f, 0.2f, 0.05f), new Vector3(0.18f, 0.5f, 0.22f));
            // Weak point: exposed core on the back.
            Part(m, PrimitiveType.Cube, _weakPoint, new Vector3(0f, 0.3f, -0.225f), new Vector3(0.26f, 0.26f, 0.02f));
            return Part(m, PrimitiveType.Cube, _accent, new Vector3(0f, 0.4f, 0.29f), new Vector3(0.36f, 0.04f, 0.01f));
        }

        private static Transform Part(Transform parent, PrimitiveType type, Material mat, Vector3 pos, Vector3 scale)
        {
            var go = GameObject.CreatePrimitive(type);
            Object.Destroy(go.GetComponent<Collider>());
            go.name = "Part";
            var t = go.transform;
            t.SetParent(parent, false);
            t.localPosition = pos;
            t.localScale = scale;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            return t;
        }

        private static void EnsureMaterials()
        {
            if (_hull != null) return;
            _hull = RuntimeMaterials.Lit(Tag + "_Hull", new Color(0.23f, 0.24f, 0.24f), 0.6f, 0.45f);
            _hullDark = RuntimeMaterials.Lit(Tag + "_HullDark", new Color(0.12f, 0.125f, 0.13f), 0.7f, 0.35f);
            _joint = RuntimeMaterials.Lit(Tag + "_Joint", new Color(0.35f, 0.33f, 0.29f), 0.2f, 0.3f);
            _accent = RuntimeMaterials.Emissive(Tag + "_Accent", new Color(0.1f, 0.05f, 0.03f), new Color(2.2f, 0.75f, 0.3f));
            _weakPoint = RuntimeMaterials.Emissive(Tag + "_WeakPoint", new Color(0.12f, 0.06f, 0.03f), new Color(3f, 1.2f, 0.35f));
        }
    }
}

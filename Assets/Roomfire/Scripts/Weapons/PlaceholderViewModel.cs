using System.Collections.Generic;
using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// Procedural stand-in for the first-person weapon and hands, built from boxes with real-world
    /// proportions so recoil, sway and effects can be tuned before the Blender assets land.
    /// Every object is named PLACEHOLDER_ART; release CI fails while any is referenced
    /// (DECISIONS.md #8). This is never final art.
    /// </summary>
    public static class PlaceholderViewModel
    {
        public const string Tag = "PLACEHOLDER_ART";

        private static Material _metal, _polymer, _glove;

        public static GameObject Build(WeaponDefinition def, Transform parent)
        {
            EnsureMaterials();
            var root = new GameObject(Tag + "_" + def.DisplayName);
            root.transform.SetParent(parent, false);

            var parts = new List<(Vector3 pos, Vector3 size, Material mat)>();
            float len = Length(def.Stats.Class);
            // Receiver, barrel, handguard, stock, grip, magazine, optic rail.
            parts.Add((new Vector3(0f, 0f, 0.06f), new Vector3(0.034f, 0.05f, len * 0.42f), _metal));
            parts.Add((new Vector3(0f, 0.012f, len * 0.42f), new Vector3(0.012f, 0.012f, len * 0.5f), _metal));
            if (def.Stats.Class != WeaponClass.Sidearm)
            {
                parts.Add((new Vector3(0f, 0.004f, len * 0.3f), new Vector3(0.04f, 0.042f, len * 0.3f), _polymer));
                parts.Add((new Vector3(0f, -0.01f, -len * 0.22f), new Vector3(0.03f, 0.055f, len * 0.26f), _polymer));
                parts.Add((new Vector3(0f, 0.033f, 0.07f), new Vector3(0.022f, 0.012f, len * 0.3f), _metal));
            }
            parts.Add((new Vector3(0f, -0.05f, -0.015f), new Vector3(0.028f, 0.07f, 0.03f), _polymer));
            if (def.Stats.Class != WeaponClass.Shotgun)
                parts.Add((new Vector3(0f, -0.06f, 0.07f), new Vector3(0.022f, MagHeight(def.Stats.MagazineSize), 0.032f), _metal));

            // Hands: right on the grip, left under the handguard.
            parts.Add((new Vector3(0.006f, -0.07f, -0.03f), new Vector3(0.05f, 0.05f, 0.09f), _glove));
            parts.Add((new Vector3(-0.012f, -0.03f, len * 0.3f), new Vector3(0.05f, 0.045f, 0.09f), _glove));

            foreach (var (pos, size, mat) in parts)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = Tag + "_part";
                Object.Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = pos;
                go.transform.localScale = size;
                var mr = go.GetComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            SetLayerRecursive(root, Layers.ViewModel);
            return root;
        }

        /// <summary>
        /// Placeholder gloves on a real weapon model, until rigged hands ship. Tagged like every
        /// placeholder so release CI keeps failing while they are referenced.
        /// </summary>
        public static GameObject BuildHands(WeaponDefinition def, Transform parent)
        {
            EnsureMaterials();
            var root = new GameObject(Tag + "_Hands");
            root.transform.SetParent(parent, false);
            foreach (var pos in new[] { def.GripHandPosition, def.SupportHandPosition })
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = Tag + "_glove";
                Object.Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = pos;
                go.transform.localScale = new Vector3(0.05f, 0.05f, 0.09f);
                var mr = go.GetComponent<MeshRenderer>();
                mr.sharedMaterial = _glove;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            SetLayerRecursive(root, Layers.ViewModel);
            return root;
        }

        private static float Length(WeaponClass c)
        {
            switch (c)
            {
                case WeaponClass.Sidearm: return 0.19f;
                case WeaponClass.Smg: return 0.52f;
                case WeaponClass.Shotgun: return 0.95f;
                case WeaponClass.Marksman: return 1.0f;
                case WeaponClass.Lmg: return 1.02f;
                default: return 0.84f;
            }
        }

        private static float MagHeight(int rounds) => Mathf.Clamp(0.05f + rounds * 0.0018f, 0.06f, 0.16f);

        private static void EnsureMaterials()
        {
            if (_metal != null) return;
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            _metal = Make(lit, new Color(0.19f, 0.2f, 0.21f), 0.85f, 0.55f);
            _polymer = Make(lit, new Color(0.25f, 0.24f, 0.21f), 0f, 0.3f);
            _glove = Make(lit, new Color(0.16f, 0.15f, 0.13f), 0f, 0.2f);
        }

        private static Material Make(Shader s, Color c, float metallic, float smooth)
        {
            var m = new Material(s) { name = Tag + "_mat" };
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smooth);
            return m;
        }

        public static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform t in go.transform) SetLayerRecursive(t.gameObject, layer);
        }
    }
}

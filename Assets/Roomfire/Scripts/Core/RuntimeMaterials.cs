using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Roomfire
{
    /// <summary>Weapon shading quality. Auto chooses from the device's memory.</summary>
    public enum ShadingTier { Auto, Low, High }

    /// <summary>
    /// Materials built in code for placeholder art and effects. The shaders used here are in the
    /// Always Included list (ROOMFIRE ▸ Setup Project) so Shader.Find works in player builds.
    /// Also owns the weapon shader switch: Roomfire/Weapon, or stock URP Lit as the fallback.
    /// </summary>
    public static class RuntimeMaterials
    {
        public const string LitShader = "Universal Render Pipeline/Lit";
        public const string UnlitShader = "Universal Render Pipeline/Unlit";
        public const string ParticlesUnlitShader = "Universal Render Pipeline/Particles/Unlit";

        /// <summary>Assets/Roomfire/Shaders/RoomfireWeapon.shader. Takes the URP Lit inputs, so either shader reads the same material.</summary>
        public const string WeaponShader = "Roomfire/Weapon";
        /// <summary>
        /// Global keyword of the high shading tier. Roomfire/Weapon no longer reads it: the detail normal
        /// it gated runs on every tier since DECISIONS 118 (one Texture2DArray sample). Kept as the
        /// switch for a later tier-only feature, and the tier stays in the telemetry export.
        /// </summary>
        public const string HighTierKeyword = "ROOMFIRE_TIER_HIGH";
        /// <summary>
        /// Smoothness scale of a weapon material's URP Lit copy (map alpha x this, at most the material's
        /// _SmoothnessMax). Lit has neither the cap nor the weapon shader's geometric specular AA, so its
        /// copy stays as satin as the 0.7 cap kept every weapon before DECISIONS 118. fp_preview's
        /// LIT_SMOOTHNESS_MAX is checked against it (tools/ci/repo_checks.py).
        /// </summary>
        public const float LitSmoothnessMax = 0.7f;
        /// <summary>Generated interior (tools/lighting), the reflection metal falls back to; tinted by the light estimate.</summary>
        public const string InteriorCubemapResource = "Lighting/RoomfireInterior";
        /// <summary>Global 0..1: 0 in a well-lit room, 1 in a dark one. Drives the weapon grain.</summary>
        public static readonly int DarknessId = Shader.PropertyToID("_RoomfireDarkness");
        /// <summary>Global (r, g, b, 1): colour of the interior reflection, from the light estimate. Unset reads as white.</summary>
        public static readonly int ReflectionTintId = Shader.PropertyToID("_RoomfireReflectionTint");

        /// <summary>Memory from which Auto picks the high tier (MB; a "6 GB" phone reports a little under 6144).</summary>
        public const int HighTierMinMemoryMb = Roomfire.Core.LightMath.HighTierMinMemoryMb;

        /// <summary>The fallback switch. False: every weapon material is drawn with URP Lit.</summary>
        public static bool CustomWeaponShader { get; private set; } = true;
        public static bool HighTier { get; private set; }
        /// <summary>The tier setting the game asked for, and, for Auto, what the rule went by (DECISIONS 100; in the telemetry export).</summary>
        public static ShadingTier RequestedTier { get; private set; }
        public static Roomfire.Core.TierBasis HighTierBasis { get; private set; }

        private static readonly Dictionary<Material, Material> LitFallbacks = new Dictionary<Material, Material>();
        private static readonly List<Material> MaterialScratch = new List<Material>(4);
        private static Shader _lit;

        public static Material Lit(string name, Color color, float metallic, float smoothness)
        {
            var m = new Material(Shader.Find(LitShader)) { name = name };
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smoothness);
            return m;
        }

        /// <summary>Lit with an emissive colour (indicator strips, eyes, weak points).</summary>
        public static Material Emissive(string name, Color baseColor, Color emission)
        {
            var m = Lit(name, baseColor, 0f, 0.5f);
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", emission);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            return m;
        }

        /// <summary>Alpha-blended (or additive) unlit, for decals, portals, projectiles, scan surfaces.</summary>
        public static Material Transparent(string name, Texture texture, Color color, bool additive, int queueOffset = 0)
        {
            var m = new Material(Shader.Find(ParticlesUnlitShader)) { name = name };
            if (texture != null) m.SetTexture("_BaseMap", texture);
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", additive ? 2f : 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent + queueOffset;
            return m;
        }

        public static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform t in go.transform) SetLayerRecursive(t.gameObject, layer);
        }

        /// <summary>
        /// Applies the config's weapon shading choices: the custom-shader switch and the quality tier
        /// (a global keyword, so it costs nothing per material). Auto goes by the GPU family, then the
        /// model, then memory (<see cref="Roomfire.Core.ShadingTierRules"/>, DECISIONS 100). Call once at
        /// start, before weapons spawn.
        /// </summary>
        public static void ConfigureWeaponShading(bool customShader, ShadingTier tier)
        {
            CustomWeaponShader = customShader;
            RequestedTier = tier;
            bool autoHigh = Roomfire.Core.ShadingTierRules.PicksHigh(SystemInfo.graphicsDeviceName, SystemInfo.deviceModel,
                                                                     SystemInfo.systemMemorySize, out var basis);
            HighTierBasis = basis;
            HighTier = tier == ShadingTier.High || (tier == ShadingTier.Auto && autoHigh);
            if (HighTier) Shader.EnableKeyword(HighTierKeyword);
            else Shader.DisableKeyword(HighTierKeyword);
        }

        /// <summary>
        /// True when a material that should use the weapon shader has to be drawn with Lit instead:
        /// the switch is off, the device cannot run the shader (no SubShader runs; Unity would draw
        /// its FallBack, Lit with the uncapped smoothness), or the material shows the error shader.
        /// A shader with compile errors still reports its own name and, when only some variants
        /// failed, still reports isSupported, so that case cannot be seen from here: the editor
        /// catches it instead (WeaponShaderBuildCheck refuses the build while the switch is on and
        /// ProjectSetup builds the materials on Lit). See DECISIONS 65.
        /// </summary>
        public static bool NeedsLitFallback(Material m)
        {
            if (m == null) return false;
            var shader = m.shader;
            if (shader == null) return true;
            string name = shader.name;
            if (name == WeaponShader) return !CustomWeaponShader || !shader.isSupported;
            return name == "Hidden/InternalErrorShader";
        }

        /// <summary>
        /// Swaps weapon materials on <paramref name="renderer"/> for their Lit fallback where
        /// <see cref="NeedsLitFallback"/> says so. Fallback copies are made once per source material
        /// and reused, so equipping again allocates nothing new for materials already seen.
        /// </summary>
        public static void PrepareWeaponRenderer(Renderer renderer)
        {
            renderer.GetSharedMaterials(MaterialScratch);
            bool changed = false;
            for (int i = 0; i < MaterialScratch.Count; i++)
            {
                var m = MaterialScratch[i];
                if (!NeedsLitFallback(m)) continue;
                MaterialScratch[i] = LitFallback(m);
                changed = true;
            }
            if (changed) renderer.SetSharedMaterials(MaterialScratch);
            MaterialScratch.Clear();
        }

        /// <summary>
        /// A URP Lit copy of a weapon material. Lit reads the same textures and values; it has no
        /// smoothness cap and no specular AA, so its smoothness scale takes the place of both (map alpha
        /// x min(cap, <see cref="LitSmoothnessMax"/>)).
        /// </summary>
        public static Material LitFallback(Material source)
        {
            if (LitFallbacks.TryGetValue(source, out var lit) && lit != null) return lit;
            if (_lit == null) _lit = Shader.Find(LitShader);
            lit = new Material(source) { name = source.name + " (Lit)" };
            lit.shader = _lit;
            float cap = source.HasProperty("_SmoothnessMax") ? source.GetFloat("_SmoothnessMax") : 1f;
            if (source.HasProperty("_Smoothness")) lit.SetFloat("_Smoothness", source.GetFloat("_Smoothness") * Mathf.Min(cap, LitSmoothnessMax));
            SetKeyword(lit, "_NORMALMAP", lit.GetTexture("_BumpMap") != null);
            SetKeyword(lit, "_METALLICSPECGLOSSMAP", lit.GetTexture("_MetallicGlossMap") != null);
            SetKeyword(lit, "_OCCLUSIONMAP", lit.GetTexture("_OcclusionMap") != null);
            LitFallbacks[source] = lit;
            return lit;
        }

        /// <summary>
        /// Destroys the Lit copies made of <paramref name="prefab"/>'s materials, so the copies (and the
        /// maps they share) do not keep released view-model art loaded (ViewModelArt, DECISIONS 118).
        /// </summary>
        public static void ForgetLitFallbacks(GameObject prefab)
        {
            if (prefab == null || LitFallbacks.Count == 0) return;
            foreach (var r in prefab.GetComponentsInChildren<Renderer>(true))
            {
                r.GetSharedMaterials(MaterialScratch);
                foreach (var m in MaterialScratch)
                {
                    if (m == null || !LitFallbacks.TryGetValue(m, out var lit)) continue;
                    LitFallbacks.Remove(m);
                    if (lit != null) Object.Destroy(lit);
                }
                MaterialScratch.Clear();
            }
        }

        private static void SetKeyword(Material m, string keyword, bool on)
        {
            if (on) m.EnableKeyword(keyword);
            else m.DisableKeyword(keyword);
        }
    }
}

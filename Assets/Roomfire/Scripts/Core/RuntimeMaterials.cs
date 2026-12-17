using UnityEngine;
using UnityEngine.Rendering;

namespace Roomfire
{
    /// <summary>
    /// Materials built in code for placeholder art and effects. The shaders used here are in the
    /// Always Included list (ROOMFIRE ▸ Setup Project) so Shader.Find works in player builds.
    /// </summary>
    public static class RuntimeMaterials
    {
        public const string LitShader = "Universal Render Pipeline/Lit";
        public const string UnlitShader = "Universal Render Pipeline/Unlit";
        public const string ParticlesUnlitShader = "Universal Render Pipeline/Particles/Unlit";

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
    }
}

using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.ARFoundation;

namespace Roomfire.EditorTools
{
    /// <summary>
    /// AR renderer features beyond the AR background (DECISIONS 81). Android lists Vulkan first, and
    /// with URP ARCore turns its Vulkan support on only through ARCommandBufferSupportRendererFeature
    /// (its own Vulkan fallback is compiled for the built-in pipeline only): without it the session
    /// tracks while the camera background stays black. On iOS and on GLES the feature adds no pass.
    /// </summary>
    public static class ArRenderFeatures
    {
        public const string CommandBufferFeatureName = "AR Command Buffer Support";

        /// <summary>Adds the command-buffer support feature to the renderer if it is missing (idempotent).</summary>
        public static void Ensure(UniversalRendererData renderer)
        {
            if (renderer == null) return;
            var existing = renderer.rendererFeatures.Find(f => f is ARCommandBufferSupportRendererFeature);
            if (existing != null)
            {
                if (!existing.isActive) existing.SetActive(true);
                return;
            }
            var feature = ScriptableObject.CreateInstance<ARCommandBufferSupportRendererFeature>();
            feature.name = CommandBufferFeatureName;
            AssetDatabase.AddObjectToAsset(feature, renderer);
            renderer.rendererFeatures.Add(feature);
            EditorUtility.SetDirty(renderer);
        }
    }
}

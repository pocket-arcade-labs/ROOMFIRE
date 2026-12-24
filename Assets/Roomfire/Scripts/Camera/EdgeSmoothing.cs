using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Roomfire.CameraRig
{
    /// <summary>
    /// Smooth edges in a form every GPU can draw (DECISIONS 161). The project asks for 2 samples a pixel. Vulkan
    /// promises 1 and 4 only, and many phones have no 2. URP asks for that count on the screen's own buffer too;
    /// such a phone makes the buffer with 1, URP goes on asking for 2, and every pass that draws on the screen
    /// fails: a black picture, menus included.
    ///
    /// The room, the weapon and the drones are drawn into a texture first, and only that needs the samples. So on
    /// a phone the screen's buffer gets 1, as URP does by itself where a single camera draws, and the
    /// texture gets 4 where there is no 2. Every iPhone has both. There a change of the screen's buffer shows a frame
    /// late, and URP counts on that; ProjectSetup lets an iPhone's buffer start with what URP asks for.
    /// </summary>
    public static class EdgeSmoothing
    {
        private static bool _chosen;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Init()
        {
            _chosen = false;
            RenderPipelineManager.beginContextRendering -= BeforeFrame;
            if (Application.platform == RuntimePlatform.Android || Application.platform == RuntimePlatform.IPhonePlayer
                || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Vulkan) // the last in tests
                RenderPipelineManager.beginContextRendering += BeforeFrame;
        }

        private static void BeforeFrame(ScriptableRenderContext context, List<Camera> cameras)
        {
            // Every frame, as URP does it: a new surface (back from another app, a turned phone) may ask for more again.
            if (Screen.msaaSamples > 1 && SystemInfo.supportsMultisampledBackBuffer) Screen.SetMSAASamples(1);
            if (_chosen) return;
            _chosen = true;
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp && !Has(urp.msaaSampleCount))
                urp.msaaSampleCount = Has(4) ? 4 : 1;
        }

        /// <summary>For the start-up report: what draws the picture, and in how many samples.</summary>
        public static string Summary()
        {
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            return SystemInfo.graphicsDeviceType + ", " + SystemInfo.graphicsDeviceName + ", " +
                   (urp != null ? urp.msaaSampleCount.ToString() : "no") + " samples a pixel, the screen's buffer " + Screen.msaaSamples;
        }

        /// <summary>Whether this GPU draws a picture with so many samples, asked the way URP asks for its own texture.</summary>
        private static bool Has(int samples)
        {
            var picture = new RenderTextureDescriptor(Screen.width, Screen.height)
            {
                graphicsFormat = SystemInfo.GetGraphicsFormat(DefaultFormat.LDR),
                depthStencilFormat = SystemInfo.GetGraphicsFormat(DefaultFormat.DepthStencil),
                msaaSamples = samples,
            };
            return SystemInfo.GetRenderTextureSupportedMSAASampleCount(picture) == samples;
        }
    }
}

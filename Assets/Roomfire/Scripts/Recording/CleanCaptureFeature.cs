using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Roomfire.Recording
{
    /// <summary>
    /// The game without its HUD, for videos (spec §3, §11.2; <see cref="CleanView"/>): copies the camera stack's
    /// colour (camera feed, world, weapon, hit effects; no UI) into a render texture the recorder owns. Added to the
    /// renderer by ROOMFIRE ▸ Setup Project; costs nothing while no recorder asks for frames.
    /// </summary>
    public sealed class CleanCaptureFeature : ScriptableRendererFeature
    {
        /// <summary>The camera whose output is copied (the last camera in the stack); null = off.</summary>
        public static Camera Source;
        /// <summary>Destination owned by the recorder.</summary>
        public static RTHandle Target;
        /// <summary>When its next picture is due (Time.realtimeSinceStartupAsDouble): what is drawn before is not copied.</summary>
        public static double Due;
        /// <summary>Frame count of the last copy, so the recorder knows a fresh frame is ready.</summary>
        public static int LastCopiedFrame = -1;

        private CopyPass _pass;

        public override void Create()
        {
            _pass = new CopyPass { renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (Source == null || Target == null || renderingData.cameraData.camera != Source) return;
            if (Time.realtimeSinceStartupAsDouble + 0.002 < Due) return;
            _pass.requiresIntermediateTexture = true;
            renderer.EnqueuePass(_pass);
        }

        private sealed class CopyPass : ScriptableRenderPass
        {
            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer || Target == null) return;
                TextureHandle src = resources.activeColorTexture;
                TextureHandle dst = renderGraph.ImportTexture(Target);
                renderGraph.AddBlitPass(src, dst, Vector2.one, Vector2.zero, passName: "ROOMFIRE Clean Capture");
                LastCopiedFrame = Time.frameCount;
            }
        }
    }
}

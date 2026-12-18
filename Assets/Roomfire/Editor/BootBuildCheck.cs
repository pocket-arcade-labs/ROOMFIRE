using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;
using UnityEngine.XR.ARFoundation;

namespace Roomfire.EditorTools
{
    /// <summary>
    /// Refuses a phone build that would start to a black screen for a reason the editor can see
    /// (DECISIONS 80): no AR loader for the target or XR not initialized on startup, no URP asset
    /// (or one whose renderer lacks the AR background feature, so the camera image never draws),
    /// a PanelSettings without a theme (UI Toolkit draws nothing), or a scene list whose first
    /// scene is not Boot (GameRoot only starts from it). XR "Initialize on Startup" is switched on
    /// here if something turned it off. Runs before the XR and URP build steps.
    /// </summary>
    public sealed class BootBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => -50;

        public void OnPreprocessBuild(BuildReport report)
        {
            var target = report.summary.platform;
            if (target != BuildTarget.iOS && target != BuildTarget.Android) return;
            var group = BuildPipeline.GetBuildTargetGroup(target);
            var problems = new StringBuilder();

            string loaderName = target == BuildTarget.iOS ? "ARKitLoader" : "ARCoreLoader";
            var xr = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(group);
            if (xr == null || xr.Manager == null)
            {
                problems.AppendLine("No XR Plug-in Management settings for " + group + ": run ROOMFIRE > Setup Project.");
            }
            else
            {
                bool found = false;
                foreach (var loader in xr.Manager.activeLoaders)
                    if (loader != null && loader.GetType().Name == loaderName) found = true;
                if (!found) problems.AppendLine("XR loader " + loaderName + " is not assigned for " + group + ".");
                if (!xr.InitManagerOnStart)
                {
                    xr.InitManagerOnStart = true;
                    EditorUtility.SetDirty(xr);
                    AssetDatabase.SaveAssets();
                    Debug.LogWarning("[ROOMFIRE] XR Initialize on Startup was off for " + group + "; switched on.");
                }
            }

            var urp = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
            if (urp == null)
            {
                problems.AppendLine("GraphicsSettings has no URP asset.");
            }
            else
            {
                bool background = false;
                foreach (var data in urp.rendererDataList)
                {
                    if (data == null) continue;
                    foreach (var f in data.rendererFeatures)
                        if (f is ARBackgroundRendererFeature && f.isActive) background = true;
                }
                if (!background) problems.AppendLine("The URP renderer has no active AR Background renderer feature: the camera image would not draw.");
            }

            var config = AssetDatabase.LoadAssetAtPath<GameConfig>(ProjectSetup.Root + "/Resources/" + GameConfig.ResourcePath + ".asset");
            PanelSettings panel = config != null ? config.PanelSettings : null;
            if (panel == null) problems.AppendLine("GameConfig has no PanelSettings.");
            else if (panel.themeStyleSheet == null) problems.AppendLine("PanelSettings " + panel.name + " has no theme style sheet: UI Toolkit would draw nothing.");

            var scenes = EditorBuildSettings.scenes;
            if (scenes.Length == 0 || !scenes[0].enabled || scenes[0].path != ProjectSetup.BootScene)
                problems.AppendLine("The first enabled scene in the build must be " + ProjectSetup.BootScene + ".");

            if (problems.Length > 0)
                throw new BuildFailedException("[ROOMFIRE] This build would start to a black screen:\n" + problems);
        }
    }
}

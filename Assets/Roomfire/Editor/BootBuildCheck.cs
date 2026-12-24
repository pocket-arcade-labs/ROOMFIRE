using System.IO;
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
    /// on Android with Vulkan, no AR command-buffer support feature (DECISIONS 81: ARCore's camera
    /// image stays black), a PanelSettings without a theme (UI Toolkit draws nothing), or a scene list whose first
    /// scene is not Boot (GameRoot only starts from it). XR "Initialize on Startup" is switched on
    /// here if something turned it off. Runs before the XR and URP build steps.
    /// On iOS it also refuses a build whose player would not register the ARKit session
    /// (DECISIONS 82): the ARKit loader define missing from the iOS settings or from this editor
    /// session's compile, the device ARKit plug-in missing or not enabled for iOS, or the
    /// simulator SDK selected (or a non-ARM64 iOS architecture, DECISIONS 84). It also refuses a
    /// player that could turn to portrait or not to both landscape sides (DECISIONS 85). After the build,
    /// BootOutputCheck (below, run last) reads the output (the Xcode project, or the APK /
    /// AAB) and fails the build when the AR runtime plug-in did not make it in; the facts it finds
    /// go into the build log either way.
    /// </summary>
    public sealed class BootBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => -50;

        /// <summary>Set by the post-build check when the output lacks the AR runtime; CiBuild exits 1 on it.</summary>
        public static string OutputProblems;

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
                bool background = false, commandBuffer = false;
                foreach (var data in urp.rendererDataList)
                {
                    if (data == null) continue;
                    foreach (var f in data.rendererFeatures)
                    {
                        if (f is ARBackgroundRendererFeature && f.isActive) background = true;
                        if (f is ARCommandBufferSupportRendererFeature && f.isActive) commandBuffer = true;
                    }
                }
                if (!background) problems.AppendLine("The URP renderer has no active AR Background renderer feature: the camera image would not draw.");
                // ARCore with URP enables Vulkan support only through this feature (DECISIONS 81).
                if (target == BuildTarget.Android && !commandBuffer)
                {
                    var apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
                    bool vulkanFirst = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android) ||
                                       (apis.Length > 0 && apis[0] == GraphicsDeviceType.Vulkan);
                    if (vulkanFirst)
                        problems.AppendLine("Android renders with Vulkan but the URP renderer has no active AR Command Buffer Support feature: ARCore's camera image would stay black. Run ROOMFIRE > Setup Project.");
                }
            }

            var config = AssetDatabase.LoadAssetAtPath<GameConfig>(ProjectSetup.Root + "/Resources/" + GameConfig.ResourcePath + ".asset");
            PanelSettings panel = config != null ? config.PanelSettings : null;
            if (panel == null) problems.AppendLine("GameConfig has no PanelSettings.");
            else if (panel.themeStyleSheet == null) problems.AppendLine("PanelSettings " + panel.name + " has no theme style sheet: UI Toolkit would draw nothing.");

            var scenes = EditorBuildSettings.scenes;
            if (scenes.Length == 0 || !scenes[0].enabled || scenes[0].path != ProjectSetup.BootScene)
                problems.AppendLine("The first enabled scene in the build must be " + ProjectSetup.BootScene + ".");

            if (target == BuildTarget.iOS) CheckArKit(problems);

            if (problems.Length > 0)
                throw new BuildFailedException("[ROOMFIRE] This build would start to a black screen:\n" + problems);

            string orientation = OrientationProblems();
            if (orientation != null)
                throw new BuildFailedException("[ROOMFIRE] The game runs in landscape only (DECISIONS 85): " + orientation + " Run ROOMFIRE > Setup Project.");
        }

        /// <summary>Null when the player settings allow landscape left and right and nothing else.</summary>
        public static string OrientationProblems()
        {
            if (PlayerSettings.allowedAutorotateToPortrait || PlayerSettings.allowedAutorotateToPortraitUpsideDown)
                return "the player settings allow portrait.";
            if (!PlayerSettings.allowedAutorotateToLandscapeLeft || !PlayerSettings.allowedAutorotateToLandscapeRight)
                return "the player settings do not allow both landscape sides.";
            var start = PlayerSettings.defaultInterfaceOrientation;
            if (start == UIOrientation.Portrait || start == UIOrientation.PortraitUpsideDown)
                return "the player starts in " + start + ".";
            return null;
        }

        /// <summary>
        /// ARKit registers "ARKit-Session" only when the player was compiled with
        /// UNITY_XR_ARKIT_LOADER_ENABLED, and its build processor (which puts libUnityARKit.a into
        /// the Xcode project) is itself compiled only under UNITY_IOS and that define. In batch mode
        /// the package never adds the define, so it has to be in the settings before this editor
        /// session compiled (DECISIONS 82).
        /// </summary>
        private static void CheckArKit(StringBuilder problems)
        {
            string defines = PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.iOS);
            bool inSettings = false;
            foreach (var d in defines.Split(';'))
                if (d.Trim() == ProjectSetup.ArKitLoaderDefine) inSettings = true;
            if (!inSettings)
                problems.AppendLine("The iOS scripting defines lack " + ProjectSetup.ArKitLoaderDefine +
                                    ": the player would compile ARKit's stubs and never register ARKit-Session (\"Failed to load session subsystem.\"). Run ROOMFIRE > Setup Project, then build in a new editor session.");
#if !(UNITY_IOS && UNITY_XR_ARKIT_LOADER_ENABLED)
            problems.AppendLine("This editor session was compiled without UNITY_IOS and " + ProjectSetup.ArKitLoaderDefine +
                                ": ARKit's build processor is compiled out, so libUnityARKit.a would be left out of the Xcode project. Build in a new editor session after the setup pass (CI does this).");
#endif
            string plugIn = CiBuild.ForSimulator ? "/Simulator/arm64/libUnityARKit.a" : "/Device/arm64/libUnityARKit.a";
            bool found = false;
            foreach (var plugin in PluginImporter.GetAllImporters())
            {
                string path = plugin.assetPath.Replace('\\', '/');
                if (plugin.isNativePlugin && path.EndsWith(plugIn) && plugin.GetCompatibleWithPlatform(BuildTarget.iOS))
                    found = true;
            }
            if (!found)
                problems.AppendLine("No " + plugIn + " enabled for iOS in the ARKit package.");
            if (PlayerSettings.iOS.sdkVersion != iOSSdkVersion.DeviceSDK && !CiBuild.ForSimulator)
                problems.AppendLine("The iOS target SDK is not the device SDK: the phone build would take the simulator ARKit plug-in.");
            // ARKit's own preprocessor throws on anything but ARM64 while ARKit is Required; say it here first.
            if (PlayerSettings.GetArchitecture(NamedBuildTarget.iOS) != ProjectSetup.IosArm64)
                problems.AppendLine("The iOS architecture is not ARM64: ARKit's build processor would refuse the build. Run ROOMFIRE > Setup Project.");
        }
    }

    /// <summary>
    /// The after-build half of <see cref="BootBuildCheck"/>. It runs after every other post-build
    /// step (ARKit's own adds "arkit" to UIRequiredDeviceCapabilities at order 1), so the facts it
    /// logs describe the finished output and a failure here does not skip those steps.
    /// </summary>
    public sealed class BootOutputCheck : IPostprocessBuildWithReport
    {
        public int callbackOrder => 1000;

        public void OnPostprocessBuild(BuildReport report)
        {
            BootBuildCheck.OutputProblems = null;
            var target = report.summary.platform;
            if (target != BuildTarget.iOS && target != BuildTarget.Android) return;
            var facts = new StringBuilder();
            var problems = new StringBuilder();
            if (target == BuildTarget.iOS) VerifyXcodeProject(report.summary.outputPath, facts, problems);
            else VerifyAndroidPackage(report.summary.outputPath, facts, problems);
            Debug.Log("[ROOMFIRE] Player output check (" + target + "):\n" + facts);
            if (problems.Length == 0) return;
            BootBuildCheck.OutputProblems = problems.ToString();
            throw new BuildFailedException("[ROOMFIRE] The built player lacks the AR runtime (the camera would never start):\n" + problems);
        }

        private static void VerifyXcodeProject(string root, StringBuilder facts, StringBuilder problems)
        {
            string libs = Path.Combine(root, "Libraries");
            string[] lib = Directory.Exists(libs) ? Directory.GetFiles(libs, "libUnityARKit.a", SearchOption.AllDirectories) : new string[0];
            string[] glue = Directory.Exists(libs) ? Directory.GetFiles(libs, "UnityARKit.m", SearchOption.AllDirectories) : new string[0];
            string pbxPath = Path.Combine(root, "Unity-iPhone.xcodeproj", "project.pbxproj");
            string pbx = File.Exists(pbxPath) ? File.ReadAllText(pbxPath) : "";
            string plistPath = Path.Combine(root, "Info.plist");
            string plist = File.Exists(plistPath) ? File.ReadAllText(plistPath) : "";
            // Report-only, and listed rather than looked up by a guessed folder name.
            string subsystems = Path.Combine(root, "Data", "UnitySubsystems");
            var manifests = new StringBuilder();
            if (Directory.Exists(subsystems))
                foreach (var f in Directory.GetFiles(subsystems, "*", SearchOption.AllDirectories))
                    manifests.Append(manifests.Length > 0 ? ", " : "").Append(f.Substring(subsystems.Length).TrimStart('/', '\\'));

            facts.AppendLine("  libUnityARKit.a in Libraries: " + (lib.Length > 0 ? lib[0].Substring(root.Length).TrimStart('/', '\\') : "MISSING"));
            facts.AppendLine("  UnityARKit.m in Libraries: " + (glue.Length > 0 ? "yes" : "MISSING"));
            facts.AppendLine("  project.pbxproj references libUnityARKit.a: " + Yes(pbx.Contains("libUnityARKit.a")));
            facts.AppendLine("  project.pbxproj references ARKit.framework: " + Yes(pbx.Contains("ARKit.framework")));
            facts.AppendLine("  Info.plist NSCameraUsageDescription: " + Yes(plist.Contains("NSCameraUsageDescription")));
            facts.AppendLine("  Info.plist requires arkit: " + Yes(plist.Contains("<string>arkit</string>")));
            facts.AppendLine("  Data/UnitySubsystems: " + (manifests.Length > 0 ? manifests.ToString() : "none"));

            if (lib.Length == 0) problems.AppendLine("libUnityARKit.a is not in the Xcode project's Libraries.");
            if (glue.Length == 0) problems.AppendLine("UnityARKit.m is not in the Xcode project's Libraries.");
            if (!pbx.Contains("libUnityARKit.a")) problems.AppendLine("project.pbxproj does not link libUnityARKit.a.");
            if (!pbx.Contains("ARKit.framework")) problems.AppendLine("project.pbxproj does not link ARKit.framework.");
            if (!plist.Contains("NSCameraUsageDescription")) problems.AppendLine("Info.plist has no NSCameraUsageDescription.");
        }

        private static void VerifyAndroidPackage(string path, StringBuilder facts, StringBuilder problems)
        {
            if (!File.Exists(path))
            {
                facts.AppendLine("  output is not a package file (exported project?): " + path + "; not checked");
                return;
            }
            // Entry names sit uncompressed in the zip central directory at the end of the file.
            string names;
            using (var f = File.OpenRead(path))
            {
                long take = System.Math.Min(f.Length, 16L * 1024 * 1024);
                f.Seek(f.Length - take, SeekOrigin.Begin);
                var buf = new byte[take];
                int read = 0;
                while (read < take)
                {
                    int n = f.Read(buf, read, (int)(take - read));
                    if (n <= 0) break;
                    read += n;
                }
                names = Encoding.ASCII.GetString(buf, 0, read);
            }
            foreach (var lib in new[] { "libUnityARCore.so", "libarcore_sdk_c.so", "libarpresto_api.so" })
            {
                bool has = names.Contains("arm64-v8a/" + lib);
                facts.AppendLine("  arm64-v8a/" + lib + ": " + Yes(has));
                // ARCore's own bridge is the one the session needs; the others are reported only.
                if (!has && lib == "libUnityARCore.so")
                    problems.AppendLine(lib + " (arm64-v8a) is not in " + Path.GetFileName(path) + ".");
            }
        }

        private static string Yes(bool b) => b ? "yes" : "NO";
    }
}

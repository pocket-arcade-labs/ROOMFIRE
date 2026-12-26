using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Roomfire.EditorTools
{
    /// <summary>
    /// Build entry points for CI (GameCI unity-builder with buildMethod). Reads the arguments
    /// unity-builder passes to custom build methods (-buildVersion, -androidVersionCode,
    /// -androidKeystoreName, -androidKeystorePass, -androidKeyaliasName, -androidKeyaliasPass,
    /// -customBuildPath); the keystore itself is decoded by unity-builder from a GitHub Secret.
    /// The Apple team id comes in as -iosTeamId; -bootDiagnostics (test runs) turns on the full boot
    /// diagnostics panel; -iosSimulator makes the Xcode project for Apple's virtual iPhone, which runs no app
    /// built for a real one (iphone.yml, DECISIONS 184). Nothing secret is stored in the repo.
    /// </summary>
    public static class CiBuild
    {
        /// <summary>
        /// First CI pass: writes the project settings (input handling, graphics, identifiers) and quits.
        /// The editor only applies activeInputHandler after a restart, so the build runs in a second
        /// Unity session; building in the same session fails with "script class layout is incompatible"
        /// (DECISIONS 77).
        /// </summary>
        public static void Setup()
        {
            ProjectSetup.Run();
            if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.WebGL) ForBrowsers();
            AssetDatabase.SaveAssets();
            Debug.Log("[ROOMFIRE] Setup pass done; settings written for the build pass.");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        internal static bool ForSimulator => Arg("iosSimulator", "").Length > 0;

        public static void Android() => Build(BuildTarget.Android, "build/Android/ROOMFIRE.aab");

        public static void IOS() => Build(BuildTarget.iOS, "build/iOS/ROOMFIRE");

        /// <summary>The game for a page (DECISIONS 168): tools/web makes the page out of what this leaves in Build.</summary>
        public static void Web() => Build(BuildTarget.WebGL, "build/WebGL/ROOMFIRE");

        private static void Build(BuildTarget target, string output)
        {
            ProjectSetup.Run();
            WriteShareIds();

            output = Arg("customBuildPath", output);
            string version = Arg("buildVersion", "0.1.0");
            // unity-builder makes an androidVersionCode of its own out of the version, and passes it to iPhone builds too:
            // all of them were called build 1000, and TestFlight takes each number once (DECISIONS 217).
            int buildNumber = int.TryParse(Arg(target == BuildTarget.Android ? "androidVersionCode" : "buildNumber", "1"), out var n) ? n : 1;
            PlayerSettings.bundleVersion = version;

            if (target == BuildTarget.Android)
            {
                PlayerSettings.Android.bundleVersionCode = buildNumber;
                // unity-builder names the output from androidExportType: .aab for store uploads,
                // .apk for test builds installed straight on a phone (DECISIONS 74).
                EditorUserBuildSettings.buildAppBundle = output.EndsWith(".aab", StringComparison.OrdinalIgnoreCase);
                string keystore = Arg("androidKeystoreName", "");
                if (keystore.Length > 0 && File.Exists(keystore))
                {
                    PlayerSettings.Android.useCustomKeystore = true;
                    PlayerSettings.Android.keystoreName = keystore;
                    PlayerSettings.Android.keystorePass = Arg("androidKeystorePass", "");
                    PlayerSettings.Android.keyaliasName = Arg("androidKeyaliasName", "");
                    PlayerSettings.Android.keyaliasPass = Arg("androidKeyaliasPass", "");
                }
                else
                {
                    Debug.LogWarning("[ROOMFIRE] No upload keystore: building a debug-signed package.");
                    PlayerSettings.Android.useCustomKeystore = false;
                }
            }
            else if (target == BuildTarget.WebGL) ForBrowsers();
            else
            {
                PlayerSettings.iOS.buildNumber = buildNumber.ToString();
                string team = Arg("iosTeamId", "");
                if (team.Length > 0) PlayerSettings.iOS.appleDeveloperTeamID = team;
                if (ForSimulator)
                {
                    PlayerSettings.iOS.sdkVersion = iOSSdkVersion.SimulatorSDK;
                    PlayerSettings.iOS.simulatorSdkArchitecture = AppleMobileArchitectureSimulator.ARM64; // ARKit's plug-in has no other
                }
            }

            Room();
            var dir = Path.GetDirectoryName(output);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ProjectSetup.BootScene },
                locationPathName = output,
                target = target,
                targetGroup = BuildPipeline.GetBuildTargetGroup(target),
                options = BuildOptions.None,
                // Test runs pass -bootDiagnostics: the boot overlay then shows its full panel for
                // any boot error, as in a development build (DECISIONS 81). Store runs leave it out.
                extraScriptingDefines = Arg("bootDiagnostics", "").Length > 0 ? new[] { "ROOMFIRE_BOOT_DIAGNOSTICS" } : null,
            });
            Debug.Log($"[ROOMFIRE] Build {report.summary.result}: {output}, {report.summary.totalSize} bytes, {report.summary.totalErrors} errors");
            // The post-build output check (BootBuildCheck, DECISIONS 82) fails the run even if Unity
            // reports success for an exception thrown after the player was written.
            bool ok = report.summary.result == BuildResult.Succeeded && BootBuildCheck.OutputProblems == null;
            if (BootBuildCheck.OutputProblems != null)
                Debug.LogError("[ROOMFIRE] Player output check failed:\n" + BootBuildCheck.OutputProblems);
            if (Application.isBatchMode)
                EditorApplication.Exit(ok ? 0 : 1);
        }

        /// <summary>
        /// The photographed room (PhotoRoom.cs): a browser's only one, and the app's virtual room. It is in the builds and
        /// not in the project, where the engine tests play in the scanner's plain one.
        /// </summary>
        private static void Room()
        {
            const string room = "Assets/Roomfire/Resources/Generated/PhotoRoom.jpg";
            Directory.CreateDirectory(Path.GetDirectoryName(room));
            File.Copy("tools/web/room.jpg", room, true);
            AssetDatabase.ImportAsset(room);
            var picture = (TextureImporter)AssetImporter.GetAtPath(room);
            picture.mipmapEnabled = false; // smaller copies would draw a line where the panorama's two ends meet
            picture.wrapModeU = TextureWrapMode.Repeat;
            picture.wrapModeV = TextureWrapMode.Clamp;
            picture.maxTextureSize = 8192;
            foreach (string platform in new[] { "WebGL", "Android", "iPhone" })
            {
                var on = picture.GetPlatformTextureSettings(platform);
                on.overridden = true;
                on.maxTextureSize = 8192;
                on.format = TextureImporterFormat.ASTC_8x8; // 8 MB
                picture.SetPlatformTextureSettings(on);
            }
            picture.SaveAndReimport();
        }

        /// <summary>
        /// The browser version's settings. Nothing is packed here: tools/web/pack.py does that for the kinds of files a page
        /// may hold.
        /// </summary>
        private static void ForBrowsers()
        {
            EditorUserBuildSettings.webGLBuildSubtarget = WebGLTextureSubtarget.ASTC;
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.WebGL, ManagedStrippingLevel.Low);
            PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.WebGL, Il2CppCodeGeneration.OptimizeSize);
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.FullWithoutStacktrace; // the boot reports count on them
            PlayerSettings.WebGL.wasm2023 = true;
            PlayerSettings.WebGL.threadsSupport = false; // they need a page of a kind that few hosts serve
            PlayerSettings.WebGL.nameFilesAsHashes = false;
            PlayerSettings.WebGL.dataCaching = false;
            PlayerSettings.WebGL.showDiagnostics = false;
            PlayerSettings.WebGL.initialMemorySize = 128;
            PlayerSettings.WebGL.powerPreference = WebGLPowerPreference.HighPerformance;

            // Its class is there only in an editor with the module for browsers.
            var optimize = Type.GetType("UnityEditor.WebGL.UserBuildSettings, UnityEditor.WebGL.Extensions")?.GetProperty("codeOptimization");
            if (optimize != null) optimize.SetValue(null, Enum.Parse(optimize.PropertyType, "DiskSize"));
            Debug.Log("[ROOMFIRE] Code for browsers optimized for: " + (optimize != null ? optimize.GetValue(null) : "whatever Unity does by itself"));
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// Writes the share-target app ids (from -metaAppId / -tiktokClientKey, filled from GitHub Secrets)
        /// into a git-ignored Resources file. Local builds get none and the direct buttons fall back.
        /// </summary>
        private static void WriteShareIds()
        {
            const string dir = "Assets/Roomfire/Resources/Generated";
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "ShareIds.txt"),
                "meta_app_id=" + Arg("metaAppId", "") + "\n" +
                "tiktok_client_key=" + Arg("tiktokClientKey", "") + "\n");
            AssetDatabase.ImportAsset(dir + "/ShareIds.txt");
        }

        private static string Arg(string name, string fallback)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-" + name && !args[i + 1].StartsWith("-")) return args[i + 1];
            return fallback;
        }
    }
}

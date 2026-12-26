#if UNITY_IOS
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;

namespace Roomfire.EditorTools
{
    /// <summary>
    /// Adds what the native plugins need to the generated Xcode project: frameworks for haptics,
    /// video encoding, face detection and Photos, the Photos add-only usage text, and local-network usage text for
    /// same-room multiplayer; sets automatic signing (and the team when known) on the app targets.
    /// </summary>
    public static class IosPostBuild
    {
        public const string PhotosUsage = "ROOMFIRE saves your clips to Photos when you tap Save.";
        public const string MicrophoneUsage = ProjectSetup.MicrophoneUsage;
        public const string LocalNetworkUsage = "ROOMFIRE connects to friends' phones on the same Wi-Fi to play together in your room.";

        [PostProcessBuild(100)]
        public static void OnPostProcessBuild(BuildTarget target, string path)
        {
            if (target != BuildTarget.iOS) return;

            string projPath = PBXProject.GetPBXProjectPath(path);
            var proj = new PBXProject();
            proj.ReadFromFile(projPath);
            string framework = proj.GetUnityFrameworkTargetGuid();
            proj.AddFrameworkToProject(framework, "CoreHaptics.framework", true);
            proj.AddFrameworkToProject(framework, "VideoToolbox.framework", false);
            proj.AddFrameworkToProject(framework, "Photos.framework", false);
            proj.AddFrameworkToProject(framework, "CoreMedia.framework", false);
            proj.AddFrameworkToProject(framework, "CoreVideo.framework", false);
            proj.AddFrameworkToProject(framework, "Vision.framework", false);
            // Unity switches Objective-C exceptions off; the recorder catches those of the video writer.
            proj.SetBuildProperty(framework, "GCC_ENABLE_OBJC_EXCEPTIONS", "YES");
            Signing(proj, framework);
            proj.WriteToFile(projPath);
            // PlayerSettings says iPhone only; one of the project's targets still lists the iPad.
            File.WriteAllText(projPath, File.ReadAllText(projPath).Replace("TARGETED_DEVICE_FAMILY = \"1,2\"", "TARGETED_DEVICE_FAMILY = 1"));
            CountNoSteps(path);

            string plistPath = Path.Combine(path, "Info.plist");
            var plist = new PlistDocument();
            plist.ReadFromFile(plistPath);
            var root = plist.root;
            root.SetString("NSPhotoLibraryAddUsageDescription", PhotosUsage);
            root.SetString("NSLocalNetworkUsageDescription", LocalNetworkUsage);
            root.SetString("NSMicrophoneUsageDescription", MicrophoneUsage);
            var schemes = root["LSApplicationQueriesSchemes"] as PlistElementArray ?? root.CreateArray("LSApplicationQueriesSchemes");
            foreach (var scheme in new[] { "instagram", "instagram-stories", "tiktok", "snssdk1233", "whatsapp" })
                if (!schemes.values.Exists(v => v.AsString() == scheme)) schemes.AddString(scheme);
            root.SetBoolean("ITSAppUsesNonExemptEncryption", false);
            var services = root["NSBonjourServices"] as PlistElementArray ?? root.CreateArray("NSBonjourServices");
            if (services.values.Count == 0) services.AddString("_roomfire._udp");
            plist.WriteToFile(plistPath);
        }

        /// <summary>
        /// Automatic signing on the app and framework targets, so the exported project opens in Xcode
        /// ready to sign with the owner's account (Unity leaves CODE_SIGN_STYLE unset with manual
        /// signing off). The team comes from PlayerSettings (CiBuild sets it from -iosTeamId, filled
        /// from a GitHub Secret); without one Xcode asks for the team once. In the cloud appstore.yml says
        /// on the command line how to sign.
        /// </summary>
        private static void Signing(PBXProject proj, string framework)
        {
            string team = PlayerSettings.iOS.appleDeveloperTeamID;
            foreach (var target in new[] { proj.GetUnityMainTargetGuid(), framework })
            {
                proj.SetBuildProperty(target, "CODE_SIGN_STYLE", "Automatic");
                if (!string.IsNullOrEmpty(team)) proj.SetBuildProperty(target, "DEVELOPMENT_TEAM", team);
            }
        }

        /// <summary>
        /// The input package brings code that asks an iPhone for the player's steps. The game never uses it, but the App
        /// Store wants a text for the player wherever such code is, so it stays out (DECISIONS 217).
        /// </summary>
        private static void CountNoSteps(string path)
        {
            foreach (string file in Directory.GetFiles(Path.Combine(path, "Libraries"), "iOSStepCounter.mm", SearchOption.AllDirectories))
                File.WriteAllText(file,
                    "// The game counts no steps (IosPostBuild.cs).\n" +
                    "extern \"C\" int _iOSStepCounterIsAvailable() { return 0; }\n" +
                    "extern \"C\" int _iOSStepCounterGetAuthorizationStatus() { return 0; }\n" +
                    "extern \"C\" int _iOSStepCounterEnable(int, void*, int) { return -1; }\n" +
                    "extern \"C\" int _iOSStepCounterDisable(int) { return -1; }\n" +
                    "extern \"C\" int _iOSStepCounterIsEnabled(int) { return 0; }\n");
        }
    }
}
#endif

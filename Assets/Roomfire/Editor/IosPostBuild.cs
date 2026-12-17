#if UNITY_IOS
using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;

namespace Roomfire.EditorTools
{
    /// <summary>
    /// Adds what the native plugins need to the generated Xcode project: frameworks for haptics,
    /// video encoding and Photos, the Photos add-only usage text, and local-network usage text for
    /// same-room multiplayer.
    /// </summary>
    public static class IosPostBuild
    {
        public const string PhotosUsage = "ROOMFIRE saves your clips to Photos when you tap Save.";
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
            proj.WriteToFile(projPath);

            string plistPath = Path.Combine(path, "Info.plist");
            var plist = new PlistDocument();
            plist.ReadFromFile(plistPath);
            var root = plist.root;
            root.SetString("NSPhotoLibraryAddUsageDescription", PhotosUsage);
            root.SetString("NSLocalNetworkUsageDescription", LocalNetworkUsage);
            root.SetBoolean("ITSAppUsesNonExemptEncryption", false);
            var services = root["NSBonjourServices"] as PlistElementArray ?? root.CreateArray("NSBonjourServices");
            if (services.values.Count == 0) services.AddString("_roomfire._udp");
            plist.WriteToFile(plistPath);
        }
    }
}
#endif

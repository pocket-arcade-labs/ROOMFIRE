using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Roomfire.EditorTools
{
    /// <summary>
    /// Assigns the ROOMFIRE app icons (Art/AppIcon, made by tools/art/icon/make_app_icon.py from the
    /// logo master) to the default icon and to every iOS and Android icon slot. Called from
    /// ProjectSetup.Run(), so the CI setup pass writes them into the generated ProjectSettings.
    /// iOS: every kind and size (application, spotlight, settings, notification, marketing) gets the
    /// opaque 1024 master; Unity scales it and iOS applies its own corner mask. Android: adaptive
    /// slots get the flat background (layer 0) and the emblem foreground (layer 1), round slots the
    /// circle, legacy slots the opaque square. Icon kinds are looked up through
    /// PlayerSettings.GetSupportedIconKinds, so no platform extension assembly is needed and the
    /// file compiles whatever the active build target is.
    /// </summary>
    public static class AppIcons
    {
        public const string Folder = ProjectSetup.Root + "/Art/AppIcon/";
        public const string Ios = Folder + "AppIcon_iOS.png";
        public const string AndroidBackground = Folder + "AppIcon_Android_Background.png";
        public const string AndroidForeground = Folder + "AppIcon_Android_Foreground.png";
        public const string AndroidLegacy = Folder + "AppIcon_Android_Legacy.png";
        public const string AndroidRound = Folder + "AppIcon_Android_Round.png";

        public static void Apply()
        {
            foreach (var path in new[] { Ios, AndroidBackground, AndroidForeground, AndroidLegacy, AndroidRound })
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

            var ios = Load(Ios);
            var background = Load(AndroidBackground);
            var foreground = Load(AndroidForeground);
            var legacy = Load(AndroidLegacy);
            var round = Load(AndroidRound);
            if (ios == null || background == null || foreground == null || legacy == null || round == null)
            {
                Debug.LogError("[ROOMFIRE] App icons missing under " + Folder + ": run tools/art/icon/make_app_icon.py.");
                return;
            }

            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { ios }, IconKind.Any);

            int iosSlots = 0;
            foreach (var kind in PlayerSettings.GetSupportedIconKinds(NamedBuildTarget.iOS))
            {
                var icons = PlayerSettings.GetPlatformIcons(NamedBuildTarget.iOS, kind);
                foreach (var icon in icons)
                    for (int layer = 0; layer < icon.maxLayerCount; layer++) icon.SetTexture(ios, layer);
                PlayerSettings.SetPlatformIcons(NamedBuildTarget.iOS, kind, icons);
                iosSlots += icons.Length;
            }

            int androidSlots = 0;
            string adaptiveLayers = null;
            foreach (var kind in PlayerSettings.GetSupportedIconKinds(NamedBuildTarget.Android))
            {
                var icons = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, kind);
                bool isRound = kind.ToString().IndexOf("Round", System.StringComparison.OrdinalIgnoreCase) >= 0;
                foreach (var icon in icons)
                {
                    if (icon.maxLayerCount >= 2)
                    {
                        // Adaptive: layer 0 is the background, layer 1 the foreground (Player Settings order).
                        icon.SetTexture(background, 0);
                        icon.SetTexture(foreground, 1);
                        if (adaptiveLayers == null)
                            adaptiveLayers = $"adaptive layer 0 = {Name(icon.GetTexture(0))}, layer 1 = {Name(icon.GetTexture(1))}";
                    }
                    else
                    {
                        icon.SetTexture(isRound ? round : legacy, 0);
                    }
                }
                PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, kind, icons);
                androidSlots += icons.Length;
            }

            if (iosSlots == 0 || androidSlots == 0)
                Debug.LogWarning($"[ROOMFIRE] App icons: {iosSlots} iOS and {androidSlots} Android slots found; a platform module may be missing.");
            else
                Debug.Log($"[ROOMFIRE] App icons set: {iosSlots} iOS slots, {androidSlots} Android slots ({adaptiveLayers ?? "no adaptive slots"}).");
        }

        private static Texture2D Load(string path) => AssetDatabase.LoadAssetAtPath<Texture2D>(path);

        private static string Name(Texture2D t) => t != null ? t.name : "none";
    }

    /// <summary>
    /// Import settings for the icon PNGs. Runs after ArtImportRules (which treats everything under
    /// Art/ as a mipmapped ASTC game texture with no alpha) and restores what an icon source needs:
    /// full resolution, no mipmaps, no compression, and alpha kept where the layer is transparent.
    /// </summary>
    public sealed class AppIconImportRules : AssetPostprocessor
    {
        public override int GetPostprocessOrder() => 100;

        /// <summary>Bump when the rule changes: CI caches Library, and only a new version reimports the icons.</summary>
        public override uint GetVersion() => 1;

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(AppIcons.Folder)) return;
            var ti = (TextureImporter)assetImporter;
            bool alpha = assetPath == AppIcons.AndroidForeground || assetPath == AppIcons.AndroidRound;
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = true;
            ti.alphaSource = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            ti.alphaIsTransparency = alpha;
            ti.mipmapEnabled = false;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.filterMode = FilterMode.Bilinear;
            ti.maxTextureSize = 2048;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            foreach (var platform in new[] { "Android", "iPhone" })
            {
                var s = ti.GetPlatformTextureSettings(platform);
                s.overridden = false;
                ti.SetPlatformTextureSettings(s);
            }
        }
    }
}

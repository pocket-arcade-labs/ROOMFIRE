using UnityEditor;
using UnityEngine;

namespace Roomfire.EditorTools
{
    /// <summary>
    /// Import settings for everything under Assets/Roomfire/Art, so a fresh clone imports the
    /// Blender exports identically on every machine and in CI:
    /// textures named *_Normal are normal maps, *_MetallicSmoothness and *_Occlusion are linear,
    /// all keep their full 4K source and compress to ASTC 6x6 on phones; models import at
    /// 1 unit = 1 m with the axis conversion baked in, no animation, no colliders.
    /// </summary>
    public sealed class ArtImportRules : AssetPostprocessor
    {
        public const string ArtRoot = "Assets/Roomfire/Art/";

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(ArtRoot)) return;
            var ti = (TextureImporter)assetImporter;
            string file = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            ti.textureType = file.EndsWith("_Normal") ? TextureImporterType.NormalMap : TextureImporterType.Default;
            ti.sRGBTexture = !(file.EndsWith("_MetallicSmoothness") || file.EndsWith("_Occlusion") || file.EndsWith("_Normal"));
            ti.alphaSource = file.EndsWith("_MetallicSmoothness") ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            ti.mipmapEnabled = true;
            ti.anisoLevel = 4;
            ti.maxTextureSize = 4096;
            foreach (var platform in new[] { "Android", "iPhone" })
            {
                var s = ti.GetPlatformTextureSettings(platform);
                s.overridden = true;
                s.maxTextureSize = 4096;
                s.format = TextureImporterFormat.ASTC_6x6;
                ti.SetPlatformTextureSettings(s);
            }
        }

        private void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(ArtRoot)) return;
            var mi = (ModelImporter)assetImporter;
            mi.globalScale = 1f;
            mi.useFileScale = true;
            mi.bakeAxisConversion = true;
            mi.importAnimation = false;
            mi.importCameras = false;
            mi.importLights = false;
            mi.addCollider = false;
            mi.isReadable = false;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importTangents = ModelImporterTangents.Import;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        }
    }
}

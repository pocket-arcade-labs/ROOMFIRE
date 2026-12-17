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
    /// The generated interior (Resources/Lighting, tools/lighting) imports as a cubemap with
    /// specular convolution, so rougher metal samples blurrier mips of it.
    /// </summary>
    public sealed class ArtImportRules : AssetPostprocessor
    {
        public const string ArtRoot = "Assets/Roomfire/Art/";
        public const string LightingRoot = "Assets/Roomfire/Resources/Lighting/";

        private void OnPreprocessTexture()
        {
            if (assetPath.StartsWith(LightingRoot))
            {
                ImportReflectionCubemap((TextureImporter)assetImporter);
                return;
            }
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

        /// <summary>
        /// Lat-long HDR to a 256 px cubemap with GGX-convolved mips; RGB9E5 (shared exponent, core on
        /// GLES3, Vulkan and Metal) keeps the ceiling light above 1.0 at 4 bytes a texel.
        /// </summary>
        private static void ImportReflectionCubemap(TextureImporter ti)
        {
            ti.textureType = TextureImporterType.Default;
            ti.textureShape = TextureImporterShape.TextureCube;
            ti.generateCubemap = TextureImporterGenerateCubemap.AutoCubemap;
            ti.sRGBTexture = false;
            ti.mipmapEnabled = true;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.filterMode = FilterMode.Trilinear;
            ti.maxTextureSize = 256;
            var settings = new TextureImporterSettings();
            ti.ReadTextureSettings(settings);
            settings.cubemapConvolution = TextureImporterCubemapConvolution.Specular;
            ti.SetTextureSettings(settings);
            foreach (var platform in new[] { "Android", "iPhone" })
            {
                var s = ti.GetPlatformTextureSettings(platform);
                s.overridden = true;
                s.maxTextureSize = 256;
                s.format = TextureImporterFormat.RGB9E5;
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

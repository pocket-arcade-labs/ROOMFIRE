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
        public const string HandsRoot = ArtRoot + "Hands/";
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
            if (assetPath.StartsWith(HandsRoot))
            {
                // FPHands: a generic rig whose bone transforms stay in the hierarchy, so the grip
                // poses in HandPoses.json can be written to them (DECISIONS 86, 87).
                mi.animationType = ModelImporterAnimationType.Generic;
                mi.optimizeGameObjects = false;
            }
        }

        /// <summary>
        /// A weapon built in parts (CorvinAR7) has its moving parts as children of the _LOD0 node.
        /// Make the imported LODGroup's levels hold every renderer under each _LODn node, children
        /// included, so the parts are culled with LOD0 instead of drawing on top of LOD1 and LOD2.
        /// Additive: a level that already lists them is left as it is.
        /// </summary>
        private void OnPostprocessModel(GameObject root)
        {
            if (!assetPath.StartsWith(ArtRoot)) return;
            var group = root.GetComponentInChildren<LODGroup>();
            if (group == null) return;
            var lods = group.GetLODs();
            var changed = false;
            for (var i = 0; i < lods.Length; i++)
            {
                var node = FindLodNode(root.transform, "_LOD" + i);
                if (node == null) continue;
                var all = node.GetComponentsInChildren<Renderer>(true);
                if (lods[i].renderers != null && lods[i].renderers.Length >= all.Length) continue;
                lods[i].renderers = all;
                changed = true;
            }
            if (!changed) return;
            group.SetLODs(lods);
            group.RecalculateBounds();
        }

        private static Transform FindLodNode(Transform t, string suffix)
        {
            if (t.name.EndsWith(suffix)) return t;
            foreach (Transform c in t)
            {
                var hit = FindLodNode(c, suffix);
                if (hit != null) return hit;
            }
            return null;
        }
    }
}

using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Roomfire.Tests
{
    /// <summary>
    /// The phone texture formats ArtImportRules gives the weapon and hand art, read back from the importers
    /// of a real import (CI imports every asset of a fresh checkout): normal maps at ASTC 4x4, every other
    /// map at ASTC 6x6, on Android and iOS alike, and the weapon shader's detail normals as a three-slice
    /// 256 px Texture2DArray at ASTC 4x4 (DECISIONS 119). tools/art/blender/v2/astc.py reads the same rule
    /// from the source for gate v2 and the composer, so a format that drifts here makes the gate measure
    /// maps that do not ship. The bullet marks' mask is the one exception: its depth is walked through, so
    /// it is ASTC 4x4 too (DECISIONS 132). Every failure lists each texture with the format it got.
    /// </summary>
    public sealed class ArtImportRulesTests
    {
        private const string Art = "Assets/Roomfire/Art";
        // ArtImportRules.DetailNormalsArray (the editor assembly is not referenced by the tests)
        private const string DetailArray = "Assets/Roomfire/Art/Shared/RoomfireDetail_Normals.png";
        private const int DetailSlices = 3;
        private const string MarksMask = "Assets/Roomfire/Art/Fx/Impact_Mask.png";
        private static readonly string[] Platforms = { "Android", "iPhone" };

        private static IEnumerable<string> ArtTextures()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Texture", new[] { Art }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                // ArtImportRules.AppIconRoot: launcher icons keep Player Settings' own handling
                if (path.StartsWith(Art + "/AppIcon/")) continue;
                if (AssetImporter.GetAtPath(path) is TextureImporter) yield return path;
            }
        }

        [Test]
        public void NormalMapsAreAstc4x4AndTheRestAstc6x6OnPhones()
        {
            var wrong = new List<string>();
            var seen = new List<string>();
            int normals = 0;
            foreach (var path in ArtTextures())
            {
                if (path == DetailArray) continue;
                var ti = (TextureImporter)AssetImporter.GetAtPath(path);
                bool normal = Path.GetFileNameWithoutExtension(path).EndsWith("_Normal");
                bool surface = Path.GetFileNameWithoutExtension(path).EndsWith("_Surface"); // a normal and an occlusion in one (the breach)
                if (normal) normals++;
                var want = normal || path == MarksMask ? TextureImporterFormat.ASTC_4x4 : surface ? TextureImporterFormat.ASTC_5x5 : TextureImporterFormat.ASTC_6x6;
                foreach (var platform in Platforms)
                {
                    var s = ti.GetPlatformTextureSettings(platform);
                    string line = $"{path} {platform}: {(s.overridden ? s.format.ToString() : "not overridden")} (want {want})";
                    seen.Add(line);
                    if (!s.overridden || s.format != want) wrong.Add(line);
                }
                if (normal && ti.textureType != TextureImporterType.NormalMap)
                    wrong.Add($"{path}: type {ti.textureType}, want NormalMap");
            }
            Assert.That(normals, Is.GreaterThan(0), "no *_Normal texture under " + Art + ":\n" + string.Join("\n", seen));
            Assert.That(wrong, Is.Empty, "phone formats off the rule:\n" + string.Join("\n", wrong) +
                                         "\n\nall:\n" + string.Join("\n", seen));
        }

        [Test]
        public void DetailNormalsImportAsAThreeSliceArray()
        {
            var ti = AssetImporter.GetAtPath(DetailArray) as TextureImporter;
            Assert.That(ti, Is.Not.Null, DetailArray + " has no texture importer");
            Assert.That(ti.textureShape, Is.EqualTo(TextureImporterShape.Texture2DArray), "shape");
            Assert.That(ti.textureType, Is.EqualTo(TextureImporterType.Default), "type (Default, so no platform swizzles it)");
            Assert.That(ti.sRGBTexture, Is.False, "the tiles are normals: linear");
            Assert.That(ti.mipmapEnabled, Is.True, "mips");
            foreach (var platform in Platforms)
            {
                var s = ti.GetPlatformTextureSettings(platform);
                Assert.That(s.overridden && s.format == TextureImporterFormat.ASTC_4x4, Is.True,
                    $"{platform}: {(s.overridden ? s.format.ToString() : "not overridden")}, want ASTC_4x4");
            }
            var arr = AssetDatabase.LoadAssetAtPath<Texture2DArray>(DetailArray);
            Assert.That(arr, Is.Not.Null, "no Texture2DArray at " + DetailArray);
            Assert.That(arr.depth, Is.EqualTo(DetailSlices), "slices");
            Assert.That(arr.width, Is.EqualTo(256), "slice width");
            Assert.That(arr.height, Is.EqualTo(256), "slice height");
            Assert.That(arr.wrapMode, Is.EqualTo(TextureWrapMode.Repeat), "the tiles repeat");
        }
    }
}

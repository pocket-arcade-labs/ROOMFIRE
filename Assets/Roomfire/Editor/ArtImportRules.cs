using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Roomfire.EditorTools
{
    /// <summary>
    /// Import settings for everything under Assets/Roomfire/Art, so a fresh clone imports the
    /// Blender exports identically on every machine and in CI:
    /// textures named *_Normal are normal maps, *_MetallicSmoothness and *_Occlusion are linear,
    /// all keep their full 4K source and compress on phones to ASTC 4x4 (normal maps: 6x6 smeared the
    /// micro-normal and edge breaks of the v2 maps, critique G21) or ASTC 6x6 (the rest); the weapon
    /// shader's tiling detail normals (<see cref="DetailNormalsArray"/>) import as a three-slice
    /// Texture2DArray, linear, ASTC 4x4 (DECISIONS 119); models import at
    /// 1 unit = 1 m with the axis conversion baked in, no animation, no colliders, and then turned
    /// half a turn about y (<see cref="TurnHalfAboutY"/>, DECISIONS 113).
    /// The generated interior (Resources/Lighting, tools/lighting) imports as a cubemap with
    /// specular convolution, so rougher metal samples blurrier mips of it.
    ///
    /// The half turn. Every model under Art/ is a Blender export (tools/art/blender: the weapons, built
    /// in parts or not, and FPHands) written with axis_forward -Z, axis_up Y; the file declares the
    /// standard Y-up right-handed axes. Every tool in the repository (the builders' turn for Unity, the
    /// rig and hand-pose files, fp_preview, the muzzle and quality gates, the numpy FBX readers) takes
    /// Unity's import of such a file to be (-x, y, z) of the file's coordinates. With the axis conversion
    /// baked in, Unity 6 gives (x, y, -z) instead: the same picture turned half a turn about y, so every
    /// weapon's muzzle pointed back at the eye and the rig's muzzle socket floated 2-44 cm past the butt
    /// (the build #10 "fires from its back part and you can't see its barrel"). CI's own import had
    /// measured it on every Unity test run since WeaponSocketTests was added after build #10 (first run
    /// 6c7ed4c, 2026-12-18), and the failures went unread until build #11's run; DECISIONS 113 has the
    /// proof. Rather than re-export every model and change every tool, the import is turned back here,
    /// so Unity's model space is the one the files, rig.json, HandPoses.json and the tools all share.
    /// The import itself is not measured: the turn is fixed. WeaponSocketTests and FPHandsImportTests
    /// fail, naming the transforms that fit, if it is ever wrong again (a Unity upgrade, an importer
    /// setting).
    ///
    /// So the exporters' axes are frozen: a change to axis_forward, axis_up or bake_space_transform in
    /// weapon_from_mesh, build_corvin_ar7 or build_hands must remove this turn in the same change, or
    /// the models are turned twice. A rebuilt file keeps several top-level nodes (the _LOD0/1/2 layout,
    /// FPHands' rig and meshes), so Unity gives it an identity root: the turn is about the root and
    /// leaves the root's own transform alone, and warns if that transform is not identity. Unity builds
    /// FPHands' Generic Avatar before this runs, so the Avatar may describe the skeleton before the turn;
    /// nothing reads it (ViewModelHands disables the Animator, which has no controller).
    /// </summary>
    public sealed class ArtImportRules : AssetPostprocessor
    {
        public const string ArtRoot = "Assets/Roomfire/Art/";
        public const string HandsRoot = ArtRoot + "Hands/";
        /// <summary>The PvE drones: their meshes stay readable, for bullet marks on the real surface (MeshTrace).</summary>
        public const string EnemiesRoot = ArtRoot + "Enemies/";
        /// <summary>The turret and the modes' objects: readable for the same reason, and because the turret's parts are thrown when it breaks.</summary>
        public const string GearRoot = ArtRoot + "Gear/";
        /// <summary>Atlases of the impact effects (tools/art/fx) lie right in here: data, not pictures, in cells that must not wrap (DECISIONS 132).</summary>
        public const string EffectsRoot = ArtRoot + "Fx/";
        // App icons go to the OS launcher through Player Settings, not to the GPU: no art texture rule
        public const string AppIconRoot = ArtRoot + "AppIcon/";
        public const string LightingRoot = "Assets/Roomfire/Resources/Lighting/";
        public const string SoundsRoot = "Assets/Roomfire/Resources/Audio/";
        public const string MusicRoot = "Assets/Roomfire/Resources/Music/";

        /// <summary>
        /// tools/art/texture/detail_normals.py's strip: <see cref="DetailSlices"/> square tiles side by side
        /// (grain, stipple, grit: compose.py's detail classes 1 to 3), one Texture2DArray slice each.
        /// Default type, not NormalMap, so no platform swizzles it: RoomfireWeapon unpacks rgb * 2 - 1.
        /// </summary>
        public const string DetailNormalsArray = ArtRoot + "Shared/RoomfireDetail_Normals.png";
        public const int DetailSlices = 3;

        /// <summary>
        /// Bump whenever what these rules produce changes, so a local Library imports the art again:
        /// textures too, since this class also has OnPreprocessTexture. CI imports nearly every asset on
        /// every run anyway (no .meta files in git, so each checkout's GUIDs are new).
        /// 1: models turned half a turn about y (DECISIONS 113).
        /// 2: normal maps ASTC 4x4 on phones, the detail normals a Texture2DArray (DECISIONS 119).
        /// 3: the drones' meshes readable (DECISIONS 130).
        /// 4: the impact effects' atlases linear, clamped, with their alpha (DECISIONS 132).
        /// 5: the sounds and the music (DECISIONS 133).
        /// 6: *_Surface maps are data, *_Color maps keep their alpha (the breach, DECISIONS 140).
        /// 7: the turret's and the modes' objects' meshes readable (DECISIONS 142).
        /// 8: smaller pictures for browsers (DECISIONS 168).
        /// </summary>
        public override uint GetVersion() => 8;

        /// <summary>
        /// The sounds (tools/audio/make.py) are unpacked when they load, in the background, so a shot starts on
        /// its own frame; the music only when a recap is made. Loops stay uncompressed: their ends must meet.
        /// </summary>
        private void OnPreprocessAudio()
        {
            bool music = assetPath.StartsWith(MusicRoot);
            if (!music && !assetPath.StartsWith(SoundsRoot)) return;
            var ai = (AudioImporter)assetImporter;
            ai.forceToMono = false;
            ai.loadInBackground = true;
            var s = ai.defaultSampleSettings;
            s.loadType = AudioClipLoadType.DecompressOnLoad;
            s.compressionFormat = System.IO.Path.GetFileName(assetPath).StartsWith("loop_") ? AudioCompressionFormat.PCM : AudioCompressionFormat.Vorbis;
            s.quality = music ? 0.7f : 0.85f;
            s.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            s.preloadAudioData = !music;
            ai.defaultSampleSettings = s;
        }

        private void OnPreprocessTexture()
        {
            if (assetPath.StartsWith(LightingRoot))
            {
                ImportReflectionCubemap((TextureImporter)assetImporter);
                return;
            }
            if (!assetPath.StartsWith(ArtRoot) || assetPath.StartsWith(AppIconRoot)) return;
            var ti = (TextureImporter)assetImporter;
            if (assetPath == DetailNormalsArray)
            {
                ImportDetailArray(ti);
                return;
            }
            string file = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            ti.textureType = file.EndsWith("_Normal") ? TextureImporterType.NormalMap : TextureImporterType.Default;
            bool effect = assetPath.StartsWith(EffectsRoot) && assetPath.IndexOf('/', EffectsRoot.Length) < 0;
            ti.sRGBTexture = !(effect || file.EndsWith("_MetallicSmoothness") || file.EndsWith("_Occlusion") || file.EndsWith("_Normal") || file.EndsWith("_Surface"));
            ti.alphaSource = file.EndsWith("_MetallicSmoothness") || file.EndsWith("_Color") || (effect && !file.EndsWith("_Normal")) ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            if (effect) ti.wrapMode = TextureWrapMode.Clamp;
            ti.mipmapEnabled = true;
            ti.anisoLevel = 4;
            ti.maxTextureSize = 4096;
            foreach (var platform in new[] { "Android", "iPhone" })
            {
                var s = ti.GetPlatformTextureSettings(platform);
                s.overridden = true;
                s.maxTextureSize = 4096;
                // tools/art/blender/v2/astc.py (shipped_blocks) reads this line for gate v2 and the composer
                s.format = file.EndsWith("_Normal") ? TextureImporterFormat.ASTC_4x4 : TextureImporterFormat.ASTC_6x6;
                if (effect && file.EndsWith("_Mask")) s.format = TextureImporterFormat.ASTC_4x4; // its depth is walked through
                if (file.EndsWith("_Surface")) s.format = TextureImporterFormat.ASTC_5x5; // a normal and an occlusion in one
                ti.SetPlatformTextureSettings(s);
            }
            // A browser fetches all of it before the game starts (DECISIONS 168): a third of a phone's bytes, the weapons at 2K.
            var web = ti.GetPlatformTextureSettings("WebGL");
            web.overridden = true;
            web.maxTextureSize = assetPath.StartsWith(ArtRoot + "Weapons/") ? 2048 : 1024;
            web.format = file.EndsWith("_Normal") || file.EndsWith("_Surface") || effect ? TextureImporterFormat.ASTC_6x6 : TextureImporterFormat.ASTC_8x8;
            ti.SetPlatformTextureSettings(web);
        }

        /// <summary>
        /// The detail strip as a Texture2DArray: one row of <see cref="DetailSlices"/> columns, linear,
        /// repeating, trilinear with mips (the tiles are periodic, so their mips are too), ASTC 4x4 on
        /// phones (256 px slices: 3 x 87 KB with mips).
        /// </summary>
        private static void ImportDetailArray(TextureImporter ti)
        {
            ti.textureType = TextureImporterType.Default;
            ti.textureShape = TextureImporterShape.Texture2DArray;
            ti.sRGBTexture = false;
            ti.alphaSource = TextureImporterAlphaSource.None;
            ti.mipmapEnabled = true;
            ti.wrapMode = TextureWrapMode.Repeat;
            ti.filterMode = FilterMode.Trilinear;
            ti.anisoLevel = 4;
            ti.maxTextureSize = 1024;
            var settings = new TextureImporterSettings();
            ti.ReadTextureSettings(settings);
            settings.flipbookColumns = DetailSlices;
            settings.flipbookRows = 1;
            ti.SetTextureSettings(settings);
            foreach (var platform in new[] { "Android", "iPhone" })
            {
                var s = ti.GetPlatformTextureSettings(platform);
                s.overridden = true;
                s.maxTextureSize = 1024;
                s.format = TextureImporterFormat.ASTC_4x4;
                ti.SetPlatformTextureSettings(s);
            }
            // Plain in a browser: a desktop's GPU has no ASTC, and Unity unpacks only single pictures for it.
            var web = ti.GetPlatformTextureSettings("WebGL");
            web.overridden = true;
            web.maxTextureSize = 1024;
            web.format = TextureImporterFormat.RGBA32;
            ti.SetPlatformTextureSettings(web);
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
            foreach (var platform in new[] { "Android", "iPhone", "WebGL" })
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
            mi.isReadable = assetPath.StartsWith(EnemiesRoot) || assetPath.StartsWith(GearRoot);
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

        private void OnPostprocessModel(GameObject root)
        {
            if (!assetPath.StartsWith(ArtRoot)) return;
            TurnHalfAboutY(root.transform);
            LodLevelsHoldTheirParts(root);
        }

        /// <summary>
        /// Turns everything under <paramref name="root"/> half a turn about the root's y axis through its
        /// origin: R = diag(-1, 1, -1), a rotation (no mirror, so no winding change), its own inverse.
        /// Every frame below the root is conjugated by R (position (x, y, z) to (-x, y, -z), rotation
        /// (x, y, z, w) to (-x, y, -z, w), scale unchanged) and every mesh's data is turned by R once:
        /// vertices, normals, tangents (w kept), blend-shape deltas, and bind poses B to R B R. Every
        /// vertex, skinned or not, and every bone then ends at R times where it was, and the skin still
        /// matches its bones. The root keeps its own transform (identity, WeaponSocketTests).
        /// Renderer, skin and LOD bounds follow: R keeps an axis-aligned box axis-aligned and its size.
        /// </summary>
        private static void TurnHalfAboutY(Transform root)
        {
            if (root.localPosition.sqrMagnitude > 1e-8f || Quaternion.Angle(root.localRotation, Quaternion.identity) > 0.01f ||
                (root.localScale - Vector3.one).sqrMagnitude > 1e-8f)
                Debug.LogWarning($"ArtImportRules: {root.name}'s import root is not identity (position {root.localPosition}, " +
                                 $"rotation {root.localEulerAngles}, scale {root.localScale}); the half turn about y assumes it is " +
                                 "(a file with one top-level node? DECISIONS 113)");
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == root) continue;
                t.localPosition = Turn(t.localPosition);
                t.localRotation = Turn(t.localRotation);
            }
            var turned = new HashSet<Mesh>();
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null && turned.Add(mf.sharedMesh)) TurnMesh(mf.sharedMesh);
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh != null && turned.Add(smr.sharedMesh)) TurnMesh(smr.sharedMesh);
                var b = smr.localBounds;
                smr.localBounds = new Bounds(Turn(b.center), b.size);
            }
            foreach (var g in root.GetComponentsInChildren<LODGroup>(true))
                g.localReferencePoint = Turn(g.localReferencePoint);
        }

        private static Vector3 Turn(Vector3 v) => new Vector3(-v.x, v.y, -v.z);
        private static Quaternion Turn(Quaternion q) => new Quaternion(-q.x, q.y, -q.z, q.w);

        private static void TurnMesh(Mesh mesh)
        {
            var v = mesh.vertices;
            for (int i = 0; i < v.Length; i++) v[i] = Turn(v[i]);
            mesh.vertices = v;
            var n = mesh.normals;
            if (n.Length > 0)
            {
                for (int i = 0; i < n.Length; i++) n[i] = Turn(n[i]);
                mesh.normals = n;
            }
            var tg = mesh.tangents;
            if (tg.Length > 0)
            {
                for (int i = 0; i < tg.Length; i++) tg[i] = new Vector4(-tg[i].x, tg[i].y, -tg[i].z, tg[i].w);
                mesh.tangents = tg;
            }
            var bp = mesh.bindposes;
            if (bp.Length > 0)
            {
                var r = Matrix4x4.Scale(new Vector3(-1f, 1f, -1f));
                for (int i = 0; i < bp.Length; i++) bp[i] = r * bp[i] * r;
                mesh.bindposes = bp;
            }
            TurnBlendShapes(mesh);
            mesh.RecalculateBounds();
        }

        private static void TurnBlendShapes(Mesh mesh)
        {
            int shapes = mesh.blendShapeCount;
            if (shapes == 0) return;
            int count = mesh.vertexCount;
            var frames = new List<(string name, float weight, Vector3[] dv, Vector3[] dn, Vector3[] dt)>();
            for (int s = 0; s < shapes; s++)
            {
                for (int f = 0; f < mesh.GetBlendShapeFrameCount(s); f++)
                {
                    var dv = new Vector3[count];
                    var dn = new Vector3[count];
                    var dt = new Vector3[count];
                    mesh.GetBlendShapeFrameVertices(s, f, dv, dn, dt);
                    for (int i = 0; i < count; i++)
                    {
                        dv[i] = Turn(dv[i]);
                        dn[i] = Turn(dn[i]);
                        dt[i] = Turn(dt[i]);
                    }
                    frames.Add((mesh.GetBlendShapeName(s), mesh.GetBlendShapeFrameWeight(s, f), dv, dn, dt));
                }
            }
            mesh.ClearBlendShapes();
            foreach (var fr in frames) mesh.AddBlendShapeFrame(fr.name, fr.weight, fr.dv, fr.dn, fr.dt);
        }

        /// <summary>
        /// A weapon built in parts (CorvinAR7) has its moving parts as children of the _LOD0 node.
        /// Make the imported LODGroup's levels hold every renderer under each _LODn node, children
        /// included, so the parts are culled with LOD0 instead of drawing on top of LOD1 and LOD2.
        /// Additive: a level that already lists them is left as it is.
        /// </summary>
        private static void LodLevelsHoldTheirParts(GameObject root)
        {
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

using System.IO;
using Roomfire.Core;
using Roomfire.Enemies;
using Roomfire.Weapons;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Management;

namespace Roomfire.EditorTools
{
    /// <summary>
    /// ROOMFIRE ▸ Setup Project: makes a fresh clone buildable in one click. Idempotent; run it again
    /// after pulling changes to this file. Everything it creates is deterministic, so the generated
    /// assets can be committed, and CI runs the same step in batch mode (-executeMethod
    /// Roomfire.EditorTools.ProjectSetup.RunBatch) before building.
    /// </summary>
    public static class ProjectSetup
    {
        public const string Root = "Assets/Roomfire";
        public const string BootScene = Root + "/Scenes/Boot.unity";
        public const string BundleId = "com.pocketarcade.roomfire";
        public const string CameraUsage =
            "ROOMFIRE uses the camera to show your room and the players in it. Everything is processed on your phone and never uploaded.";

        [MenuItem("ROOMFIRE/Setup Project", priority = 0)]
        public static void Run()
        {
            Folders();
            Layers();
            Player();
            var rp = RenderPipeline();
            Xr();
            ConfigAssets();
            WeaponArt();
            AlwaysIncludedShaders();
            Scenes();
            AssetDatabase.SaveAssets();
            Debug.Log("[ROOMFIRE] Project setup complete. Render pipeline: " + rp.name);
        }

        /// <summary>Batch-mode entry for CI.</summary>
        public static void RunBatch()
        {
            Run();
            AssetDatabase.Refresh();
        }

        private static void Folders()
        {
            foreach (var f in new[] { "Scenes", "Data", "Data/Weapons", "Data/Enemies", "Settings", "Resources", "Resources/UI" })
                Directory.CreateDirectory(Path.Combine(Root, f));
            AssetDatabase.Refresh();
        }

        private static void Layers()
        {
            var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tagManager.FindProperty("layers");
            void Set(int index, string name) => layers.GetArrayElementAtIndex(index).stringValue = name;
            Set(Roomfire.Layers.ViewModel, "ViewModel");
            Set(Roomfire.Layers.PlayerHitbox, "PlayerHitbox");
            Set(Roomfire.Layers.Enemy, "Enemy");
            Set(Roomfire.Layers.Room, "Room");
            tagManager.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void Player()
        {
            PlayerSettings.companyName = "Pocket Arcade Labs";
            PlayerSettings.productName = "ROOMFIRE";
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.allowedAutorotateToPortrait = true;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = false;
            PlayerSettings.allowedAutorotateToLandscapeRight = false;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.runInBackground = false;

            foreach (var target in new[] { NamedBuildTarget.iOS, NamedBuildTarget.Android })
            {
                PlayerSettings.SetApplicationIdentifier(target, BundleId);
                PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.IL2CPP);
                PlayerSettings.SetManagedStrippingLevel(target, ManagedStrippingLevel.Low);
            }

            // iOS: ARKit needs A12+ for people occlusion/body tracking; iPhone 12 is the spec floor.
            PlayerSettings.iOS.cameraUsageDescription = CameraUsage;
            PlayerSettings.iOS.targetOSVersionString = "15.0";
            PlayerSettings.iOS.requiresPersistentWiFi = true;
            PlayerSettings.iOS.appleEnableAutomaticSigning = false;

            // Android: ARCore needs API 24+; we use 29 for MediaStore without storage permission.
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel35;
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLES3 });

            // Input System only.
            var player = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            var handler = player.FindProperty("activeInputHandler");
            if (handler != null)
            {
                handler.intValue = 1;
                player.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static UniversalRenderPipelineAsset RenderPipeline()
        {
            const string rendererPath = Root + "/Settings/RoomfireRenderer.asset";
            const string assetPath = Root + "/Settings/RoomfireURP.asset";

            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
            if (renderer == null)
            {
                renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, rendererPath);
            }
            renderer.renderingMode = RenderingMode.Forward;
            // Post-processing is off on every camera except while a player is dead (greyscale, spec §5.3).
            if (renderer.postProcessData == null)
                renderer.postProcessData = AssetDatabase.LoadAssetAtPath<PostProcessData>(
                    "Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
            renderer.opaqueLayerMask = ~0;
            if (!renderer.rendererFeatures.Exists(f => f is ARBackgroundRendererFeature))
            {
                var feature = ScriptableObject.CreateInstance<ARBackgroundRendererFeature>();
                feature.name = "AR Background";
                AssetDatabase.AddObjectToAsset(feature, renderer);
                renderer.rendererFeatures.Add(feature);
            }
            if (!renderer.rendererFeatures.Exists(f => f is Roomfire.Recording.CleanCaptureFeature))
            {
                var clean = ScriptableObject.CreateInstance<Roomfire.Recording.CleanCaptureFeature>();
                clean.name = "ROOMFIRE Clean Capture";
                AssetDatabase.AddObjectToAsset(clean, renderer);
                renderer.rendererFeatures.Add(clean);
            }
            EditorUtility.SetDirty(renderer);

            var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);
            if (asset == null)
            {
                asset = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(asset, assetPath);
            }
            // Mobile budget: no HDR, 2x MSAA, soft main-light shadows over a room-sized distance
            // (contact shadows on the AR shadow catcher), no opaque/depth copies.
            asset.supportsHDR = false;
            asset.msaaSampleCount = 2;
            asset.renderScale = 1f;
            asset.shadowDistance = 8f;
            asset.supportsCameraOpaqueTexture = false;
            asset.supportsCameraDepthTexture = false;
            EditorUtility.SetDirty(asset);

            GraphicsSettings.defaultRenderPipeline = asset;
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = asset;
            }
            return asset;
        }

        private static void Xr()
        {
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out XRGeneralSettingsPerBuildTarget perTarget))
            {
                Directory.CreateDirectory("Assets/XR");
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(perTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, perTarget, true);
            }
            Assign(perTarget, BuildTargetGroup.iOS, "UnityEngine.XR.ARKit.ARKitLoader");
            Assign(perTarget, BuildTargetGroup.Android, "UnityEngine.XR.ARCore.ARCoreLoader");
        }

        private static void Assign(XRGeneralSettingsPerBuildTarget perTarget, BuildTargetGroup group, string loader)
        {
            if (!perTarget.HasSettingsForBuildTarget(group)) perTarget.CreateDefaultSettingsForBuildTarget(group);
            if (!perTarget.HasManagerSettingsForBuildTarget(group)) perTarget.CreateDefaultManagerSettingsForBuildTarget(group);
            var settings = perTarget.SettingsForBuildTarget(group);
            XRPackageMetadataStore.AssignLoader(settings.Manager, loader, group);
            EditorUtility.SetDirty(settings);
        }

        private static void ConfigAssets()
        {
            var weapons = new WeaponDefinition[WeaponCatalog.MorrowLmg];
            for (int id = WeaponCatalog.WaspSidearm; id <= WeaponCatalog.MorrowLmg; id++)
            {
                string path = $"{Root}/Data/Weapons/{WeaponCatalog.DisplayNames[id].Replace(' ', '_')}.asset";
                var def = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(path);
                if (def == null)
                {
                    def = WeaponDefinition.CreateRuntimeDefault(id);
                    AssetDatabase.CreateAsset(def, path);
                }
                weapons[id - 1] = def;
            }

            const string panelPath = Root + "/Resources/UI/RoomfirePanelSettings.asset";
            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(panelPath);
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panel, panelPath);
            }
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1080, 1920);
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = 0.5f;
            panel.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Root + "/Resources/UI/RoomfireTheme.tss");
            EditorUtility.SetDirty(panel);

            string configPath = $"{Root}/Resources/{GameConfig.ResourcePath}.asset";
            var config = AssetDatabase.LoadAssetAtPath<GameConfig>(configPath);
            if (config == null)
            {
                config = ScriptableObject.CreateInstance<GameConfig>();
                AssetDatabase.CreateAsset(config, configPath);
            }
            var enemies = new EnemyDefinition[3];
            for (int k = 0; k < 3; k++)
            {
                var kind = (EnemyKind)k;
                string path = $"{Root}/Data/Enemies/{kind}.asset";
                var def = AssetDatabase.LoadAssetAtPath<EnemyDefinition>(path);
                if (def == null)
                {
                    def = EnemyDefinition.CreateDefault(kind);
                    AssetDatabase.CreateAsset(def, path);
                }
                enemies[k] = def;
            }

            config.Weapons = weapons;
            config.Enemies = enemies;
            config.PanelSettings = panel;
            config.HudLayout = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "/Resources/UI/Hud.uxml");
            config.Styles = new[]
            {
                AssetDatabase.LoadAssetAtPath<StyleSheet>(Root + "/Resources/UI/Tokens.uss"),
                AssetDatabase.LoadAssetAtPath<StyleSheet>(Root + "/Resources/UI/Hud.uss"),
            };
            EditorUtility.SetDirty(config);
        }

        /// <summary>
        /// Hooks the Blender exports (tools/art/blender) into the weapon definitions: a URP Lit
        /// material from the baked maps, remapped onto the model, and the model's measured
        /// muzzle, ejection port, sight and hand positions. Skips weapons whose art is not built yet.
        /// </summary>
        private static void WeaponArt()
        {
            const string dir = Root + "/Art/Weapons/CorvinAR7/";
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "CorvinAR7.fbx");
            if (model == null) return;

            string matPath = dir + "CorvinAR7.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find(RuntimeMaterials.LitShader)) { name = "CorvinAR7" };
                AssetDatabase.CreateAsset(mat, matPath);
            }
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "CorvinAR7_BaseColor.png"));
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "CorvinAR7_Normal.png"));
            mat.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "CorvinAR7_MetallicSmoothness.png"));
            mat.SetTexture("_OcclusionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "CorvinAR7_Occlusion.png"));
            mat.SetFloat("_Smoothness", 1f);            // smoothness = map alpha x this
            mat.SetFloat("_SmoothnessTextureChannel", 0f);
            mat.SetFloat("_OcclusionStrength", 1f);
            mat.EnableKeyword("_NORMALMAP");
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            mat.EnableKeyword("_OCCLUSIONMAP");
            EditorUtility.SetDirty(mat);

            var importer = (ModelImporter)AssetImporter.GetAtPath(dir + "CorvinAR7.fbx");
            var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), "CorvinAR7");
            if (!importer.GetExternalObjectMap().TryGetValue(id, out var current) || current != mat)
            {
                importer.AddRemap(id, mat);
                importer.SaveAndReimport();
            }

            // Positions measured on the model (tools/art/blender/build_corvin_ar7.py, model space,
            // Unity axes: +z forward, +y up, +x right; bore 35 mm over the origin at the trigger).
            string defPath = $"{Root}/Data/Weapons/{WeaponCatalog.DisplayNames[WeaponCatalog.CorvinRifle].Replace(' ', '_')}.asset";
            var def = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(defPath);
            if (def == null) return;
            def.ViewModelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "CorvinAR7.fbx");
            def.MuzzleOffset = new Vector3(0f, 0.035f, 0.5024f);          // A2 flash hider face
            def.EjectionPortOffset = new Vector3(0.013f, 0.04f, 0.062f);    // port centre, right side
            def.HipPosition = new Vector3(0.11f, -0.135f, 0.25f);
            def.AimPosition = new Vector3(0f, -0.0979f, 0.128f);           // rear aperture 75 mm ahead of the eye, on the sight line (AP_Z 62.9, AP_Y -53.4 mm)
            def.GripHandPosition = new Vector3(0f, -0.065f, -0.06f);
            def.SupportHandPosition = new Vector3(0f, -0.012f, 0.22f);
            EditorUtility.SetDirty(def);
        }

        /// <summary>
        /// Shaders that code finds by name (RuntimeMaterials, effects) must be in Always Included or
        /// player builds strip them and Shader.Find returns null.
        /// </summary>
        private static void AlwaysIncludedShaders()
        {
            string[] names =
            {
                RuntimeMaterials.LitShader, RuntimeMaterials.UnlitShader, RuntimeMaterials.ParticlesUnlitShader,
            };
            var gs = AssetDatabase.LoadAssetAtPath<GraphicsSettings>("ProjectSettings/GraphicsSettings.asset");
            var so = new SerializedObject(gs);
            var list = so.FindProperty("m_AlwaysIncludedShaders");
            foreach (var n in names)
            {
                var shader = Shader.Find(n);
                if (shader == null) { Debug.LogWarning("[ROOMFIRE] Shader not found: " + n); continue; }
                bool present = false;
                for (int i = 0; i < list.arraySize; i++)
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue == shader) { present = true; break; }
                if (present) continue;
                list.InsertArrayElementAtIndex(list.arraySize);
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
            }
            so.ApplyModifiedProperties();
        }

        private static void Scenes()
        {
            if (!File.Exists(BootScene))
            {
                // Empty on purpose: GameRoot builds the app from code when a scene named Boot loads.
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, BootScene);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(BootScene, true) };
        }
    }
}

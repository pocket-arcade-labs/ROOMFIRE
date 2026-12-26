using System.IO;
using Roomfire.Core;
using Roomfire.Effects;
using Roomfire.Enemies;
using Roomfire.Multiplayer;
using Roomfire.Weapons;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditor.XR.ARCore;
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
        // Unity refuses an iOS build that uses Microphone with an empty usage text, so it is set here
        // (before the build), not only in the Xcode post-build step.
        public const string MicrophoneUsage =
            "ROOMFIRE records your voice only if you choose it in Settings as the sound of a full-match video.";

        [MenuItem("ROOMFIRE/Setup Project", priority = 0)]
        public static void Run()
        {
            Folders();
            Layers();
            Player();
            AppIcons.Apply();
            var rp = RenderPipeline();
            Xr();
            UiV2Assets(); // before the config, which takes its font sheet and text settings
            ConfigAssets();
            WeaponArt();
            EnemyArt();
            EffectArt();
            MatchGear();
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

        /// <summary>
        /// What Tests/PlayMode/Art draws with: the phones' linear light, the render pipeline, the definitions and
        /// the drones' materials. The pipeline is left unset, so the other tests in the same run keep the project
        /// they had; linear light stays on, and the screens' pictures blend as on a phone too.
        /// </summary>
        public static void ArtForTests() => TestArt(false);

        /// <summary>The same with the weapons and the hands (WeaponSnapshotTests).</summary>
        public static void WeaponsForTests() => TestArt(true);

        private static void TestArt(bool weapons)
        {
            var was = GraphicsSettings.defaultRenderPipeline;
            int level = QualitySettings.GetQualityLevel();
            PlayerSettings.colorSpace = ColorSpace.Linear; // as Player(): a bare project is Gamma, and all it draws comes out pale
            Folders();
            Layers();
            RenderPipeline();
            UiV2Assets();
            ConfigAssets();
            if (weapons) WeaponArt();
            EnemyArt();
            EffectArt();
            MatchGear();
            GraphicsSettings.defaultRenderPipeline = was;
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = null;
            }
            QualitySettings.SetQualityLevel(level, false);
            AssetDatabase.SaveAssets();
        }

        /// <summary>The UI's font assets and generated sheets (only what is missing). Without them every
        /// screen still draws from the TTFs, minus the Hebrew fallback, so a failure here warns instead of
        /// stopping the build.</summary>
        private static void UiV2Assets()
        {
            try { UiV2FontSetup.Build(false); }
            catch (System.Exception e) { Debug.LogWarning("[ROOMFIRE] UI v2 font assets not built: " + e.Message); }
        }

        private static void Folders()
        {
            foreach (var f in new[] { "Scenes", "Data", "Data/Weapons", "Data/Enemies", "Settings", "Resources", "Resources/UI", "Resources/Generated", "Resources/" + ViewArtFolder })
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
            Set(Roomfire.Layers.Debris, "Debris");
            Set(Roomfire.Layers.DebrisFloor, "DebrisFloor");
            tagManager.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void Player()
        {
            PlayerSettings.companyName = "Pocket Arcade Labs";
            PlayerSettings.productName = "ROOMFIRE";
            // Landscape only, either way up (DECISIONS 85): the player turns the phone to whichever
            // side is comfortable and the game follows; portrait is never offered.
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.useAnimatedAutorotation = true;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.runInBackground = false;
            // CPU and GPU frame times for the telemetry overlay in release and TestFlight builds too
            // (FrameTimingManager; development builds have them anyway; DECISIONS 99).
            PlayerSettings.enableFrameTimingStats = true;

            foreach (var target in new[] { NamedBuildTarget.iOS, NamedBuildTarget.Android })
            {
                PlayerSettings.SetApplicationIdentifier(target, BundleId);
                PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.IL2CPP);
                PlayerSettings.SetManagedStrippingLevel(target, ManagedStrippingLevel.Low);
            }

            // iOS: ARKit needs A12+ for people occlusion/body tracking; iPhone 12 is the spec floor.
            PlayerSettings.iOS.cameraUsageDescription = CameraUsage;
            PlayerSettings.iOS.microphoneUsageDescription = MicrophoneUsage;
            PlayerSettings.iOS.targetOSVersionString = "15.0";
            PlayerSettings.iOS.requiresPersistentWiFi = true;
            PlayerSettings.iOS.appleEnableAutomaticSigning = true; // matches IosPostBuild (DECISIONS 81)
            // ARKit's build processor (live once its loader define is set, DECISIONS 82) refuses any
            // iOS architecture but ARM64 (1) while ARKit is Required.
            PlayerSettings.SetArchitecture(NamedBuildTarget.iOS, IosArm64);
            // FIRE and RELOAD sit near the bottom corners in landscape: the first swipe from the
            // bottom edge goes to the game, and the home indicator fades while it is not touched.
            PlayerSettings.iOS.deferSystemGesturesMode = UnityEngine.iOS.SystemGestureDeferMode.BottomEdge;
            PlayerSettings.iOS.hideHomeButton = true;
            // iPhone only (DECISIONS 93). An iPad can still open it as an iPhone's app: landscape-only, so full screen.
            PlayerSettings.iOS.targetDevice = iOSTargetDevice.iPhoneOnly;
            PlayerSettings.iOS.requiresFullScreen = true;

            // Android: ARCore needs API 24+; we use 29 for MediaStore without storage permission.
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
            // Google Play takes new apps only when they target Android 16 (since 31 August 2026; DECISIONS 143).
            PlayerSettings.Android.targetSdkVersion = (AndroidSdkVersions)36;
            // With that target Android 16 sends the back button only through OnBackInvokedCallback; Unity
            // passes it on as Escape (RfShell.PollBack).
            PlayerSettings.Android.predictiveBackSupport = true;
            // Only a game keeps its landscape lock on tablets and foldables under that target.
            PlayerSettings.Android.appCategory = "game";
            // An unfolded phone or a tablet shows it as large as its screen, not in a phone's frame (DECISIONS 219).
            PlayerSettings.Android.resizeableActivity = true;
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            // Draw under a side camera cutout too; SafeArea.cs keeps every control out of it.
            PlayerSettings.Android.renderOutsideSafeArea = true;
            // Frame pacing (Swappy), set here rather than left to the generated settings: frames are paced
            // to whole display slots instead of alternating one and two (judder a mean frame rate hides;
            // telemetry's lateFrames and frameMsSd show it, and refreshHz should read 60 or 120 in play,
            // DECISIONS 108).
            PlayerSettings.Android.optimizedFramePacing = true;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLES3 });
            // Vulkan pre-transform renders into a swapchain kept in the panel's natural (portrait)
            // orientation and rotates while drawing. Landscape-only always takes that path, and screen
            // captures (the Full-HUD clip) and the AR camera background have come out turned with it.
            // Off: the compositor rotates instead, at a small GPU cost on some phones (decision 89).
            PlayerSettings.vulkanEnablePreTransform = false;

            // Input System only.
            var player = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            var handler = player.FindProperty("activeInputHandler");
            if (handler != null)
            {
                handler.intValue = 1;
                player.ApplyModifiedPropertiesWithoutUndo();
            }
            // While the microphone records, an iPhone plays the game through the ear speaker unless told otherwise.
            Switch(player, "Force IOS Speakers When Recording", true);
            SendsNothingToUnity(player);
            Sound();
        }

        /// <summary>
        /// What the privacy policy says, "nothing is sent to us", holds for the engine too (DECISIONS 143): its
        /// diagnostics, on by default in new projects since Unity 6.2, and its hardware statistics are off. A field
        /// a later Unity renames shows as a warning in the build's log.
        /// </summary>
        private static void SendsNothingToUnity(SerializedObject player)
        {
            Off(player, "submitAnalytics");
            var found = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/UnityConnectSettings.asset");
            if (found.Length == 0) { Debug.LogWarning("[ROOMFIRE] No UnityConnectSettings: check that engine diagnostics are off."); return; }
            var connect = new SerializedObject(found[0]);
            Off(connect, "InsightsSettings.m_EngineDiagnosticsEnabled");
            Off(connect, "CrashReportingSettings.m_Enabled");
            Off(connect, "UnityAnalyticsSettings.m_Enabled");
        }

        /// <summary>
        /// The sound files are 48 kHz, and so is what phones play. Left at 0 the engine mixes at 24 on Android, which
        /// leaves nothing above 12 kHz of a shot, in play and in the videos (DECISIONS 171).
        /// </summary>
        private static void Sound()
        {
            var found = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/AudioManager.asset");
            var audio = found.Length > 0 ? new SerializedObject(found[0]) : null;
            var rate = audio?.FindProperty("m_SampleRate");
            if (rate == null) { Debug.LogWarning("[ROOMFIRE] No setting for the sound's rate: Android plays at 24 kHz."); return; }
            rate.intValue = 48000;
            // "Good latency": a shot waits behind the blocks that are already mixed, and those are half as long (DECISIONS 199).
            foreach (string block in new[] { "m_RequestedDSPBufferSize", "m_DSPBufferSize" })
            {
                var size = audio.FindProperty(block);
                if (size == null) Debug.LogWarning("[ROOMFIRE] No setting " + block + ": shots are heard later than they could be.");
                else size.intValue = 512;
            }
            audio.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void Off(SerializedObject settings, string path) => Switch(settings, path, false);

        private static void Switch(SerializedObject settings, string path, bool on)
        {
            var field = settings.FindProperty(path);
            if (field == null) { Debug.LogWarning("[ROOMFIRE] No setting " + path + " to switch " + (on ? "on." : "off.")); return; }
            if (field.propertyType == SerializedPropertyType.Boolean) field.boolValue = on;
            else field.intValue = on ? 1 : 0;
            settings.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log((on ? "[ROOMFIRE] On: " : "[ROOMFIRE] Off: ") + path);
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
            ArRenderFeatures.Ensure(renderer); // ARCore on Vulkan draws the camera only with this (DECISIONS 81)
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
            // (for the AR shadow catcher of C1; until then the world camera renders no shadows,
            // DECISIONS 105), no opaque/depth copies.
            asset.supportsHDR = false;
            asset.msaaSampleCount = CiBuild.ForSimulator ? 4 : 2; // Apple's simulator has 1 and 4 only
            asset.renderScale = 1f;
            asset.shadowDistance = 8f;
            asset.supportsCameraOpaqueTexture = false;
            asset.supportsCameraDepthTexture = false;
            // Probe blending: AR environment probes of the real room fade into the generated interior
            // cubemap (RenderSettings custom reflection, set by ArRig) instead of popping to the sky.
            // The setter is internal, so it goes through the serialized field.
            var assetSo = new SerializedObject(asset);
            var blending = assetSo.FindProperty("m_ReflectionProbeBlending");
            if (blending != null) blending.boolValue = true;
            else Debug.LogWarning("[ROOMFIRE] URP asset has no m_ReflectionProbeBlending field; enable probe blending by hand.");
            assetSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);

            GraphicsSettings.defaultRenderPipeline = asset;
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = asset;
                // The first picture on an iPhone is drawn before a change of this shows (EdgeSmoothing).
                if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.iOS) QualitySettings.antiAliasing = asset.msaaSampleCount;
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
            DepthIsOptional();
            AddDefine(NamedBuildTarget.iOS, ArKitLoaderDefine);
        }

        /// <summary>
        /// Depth only helps a shot find the furniture (SurfaceProbe); without it the planes answer. The plug-in's
        /// default is Required, which hides the game in the Play Store from every phone that has none (DECISIONS 154).
        /// </summary>
        private static void DepthIsOptional()
        {
            var settings = ARCoreSettings.currentSettings;
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<ARCoreSettings>();
                AssetDatabase.CreateAsset(settings, "Assets/XR/ARCoreSettings.asset");
                ARCoreSettings.currentSettings = settings;
            }
            settings.depth = ARCoreSettings.Requirement.Optional;
            EditorUtility.SetDirty(settings);
        }

        /// <summary>
        /// The ARKit package compiles its native bindings, its iOS version checks and its build
        /// processor only under this define, and its runtime plug-in (libUnityARKit.a, UnityARKit.m)
        /// goes into the Xcode project only when that build processor ran. The package adds the
        /// define itself in an interactive editor, but in batch mode it never does: its editor hook
        /// returns early, and the code that would add it during the build is itself compiled out
        /// without the define. Without it the player compiles stubs whose iOS check returns false,
        /// ARKit-Session is never registered and the loader logs "Failed to load session
        /// subsystem." (DECISIONS 82). Written in the CI setup pass so the build session compiles
        /// with it from the start.
        /// </summary>
        public const string ArKitLoaderDefine = "UNITY_XR_ARKIT_LOADER_ENABLED";

        /// <summary>PlayerSettings iOS architecture value for ARM64, the only one ARKit accepts.</summary>
        public const int IosArm64 = 1;

        private static void AddDefine(NamedBuildTarget target, string define)
        {
            string current = PlayerSettings.GetScriptingDefineSymbols(target);
            foreach (var d in current.Split(';'))
                if (d.Trim() == define) return;
            PlayerSettings.SetScriptingDefineSymbols(target, current.Length == 0 ? define : current + ";" + define);
            Debug.Log("[ROOMFIRE] Added scripting define " + define + " for " + target.TargetName + ".");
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
            // Landscape design size. With match 0.5 the scale is the geometric mean of the two ratios,
            // so it is the same as the portrait 1080x1920 it replaced: type and touch sizes keep their size.
            panel.referenceResolution = new Vector2Int(1920, 1080);
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = 0.5f;
            panel.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Root + "/Resources/UI/RoomfireTheme.tss");
            var uiText = AssetDatabase.LoadAssetAtPath<PanelTextSettings>(UiV2FontSetup.TextSettingsPath);
            if (uiText != null) panel.textSettings = uiText; // Hebrew player names, wherever a name is drawn
            UiV2FontSetup.AdvancedText(panel); // the game's own panel needs the bidi data too, not only the gallery's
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
                AssetDatabase.LoadAssetAtPath<StyleSheet>(UiV2FontSetup.HudFontsUss), // null when not generated: the views skip it
            };
            EditorUtility.SetDirty(config);
        }

        /// <summary>Art folder under Assets/Roomfire/Art/Weapons for each weapon id, as tools/art/weapons names them.</summary>
        private static readonly (int Id, string Art)[] WeaponArtFolders =
        {
            (WeaponCatalog.WaspSidearm, "WaspVK9"),
            (WeaponCatalog.HaldenSmg, "HaldenPDW4"),
            (WeaponCatalog.CorvinRifle, "CorvinAR7"),
            (WeaponCatalog.BastionShotgun, "Bastion12"),
            (WeaponCatalog.TallowMarksman, "TallowDMR"),
            (WeaponCatalog.MorrowLmg, "MorrowM60R"),
        };

        /// <summary>
        /// What tools/art/blender/weapon_from_mesh.py measures on a model and writes next to it as
        /// Name.rig.json. Muzzle, eject and the hands are in model space (metres, Unity axes: +x right,
        /// +y up, +z forward, bore 35 mm over the origin at the trigger); hip and aim are where the
        /// model's origin sits in camera space, hipRot and aimRot are euler degrees (aimRot pitches the
        /// weapon so the line from the rear sight to the front sight runs through the eye). An entry the build could not
        /// measure is absent.
        /// </summary>
        [System.Serializable]
        private sealed class WeaponRigFile
        {
            public float[] muzzle;
            public float[] eject;
            public float[] hip;
            public float[] hipRot;
            public float[] aim;
            public float[] aimRot;
            public float[] gripHand;
            public float[] supportHand;
            public RigPart[] parts;
        }

        /// <summary>
        /// One entry of a rig file's "parts" (weapons built in parts, build_corvin_ar7.py): the FBX node,
        /// and for a moving part its pivot and axis (model space) and travel (metres or degrees).
        /// </summary>
        [System.Serializable]
        private sealed class RigPart
        {
            public string name;
            public string node;
            public string move;
            public float[] pivot;
            public float[] axis;
            public float travel;
        }

        public const string HandsArt = Root + "/Art/Hands/";
        public const string HandRigPath = Root + "/Data/HandRig.asset";

        /// <summary>
        /// The weapon shader's tiling detail normals (tools/art/texture/detail_normals.py): grain, stipple
        /// and grit, a three-slice Texture2DArray (ArtImportRules), picked per texel by the v2 maps'
        /// MetallicSmoothness.B or per material on the v1 maps (DECISIONS 119).
        /// </summary>
        public const string WeaponDetailNormals = Root + "/Art/Shared/RoomfireDetail_Normals.png";
        /// <summary>Surface one detail tile covers (detail_normals.json tile_mm; repo_checks compares them).</summary>
        public const float DetailTileMm = 8f;
        /// <summary>Per detail class (x grain, y stipple, z grit): the slope scale of each slice, as the
        /// shader's _DetailStrengths default and detail_normals.json's shader_strength.</summary>
        public static readonly Vector4 DetailStrengths = new Vector4(0.07f, 0.12f, 0.15f, 0f);
        /// <summary>
        /// The v1 maps' cap (_SmoothnessMax): no covered texel of a v1 map reaches it (p99 0.58), but their
        /// uncovered gutters hold smoothness 1.0, which mips bleed into island edges. v2 maps (rig.json
        /// "detailMask") are composed with filled gutters and run uncapped under the specular AA.
        /// </summary>
        public const float V1SmoothnessMax = 0.7f;

        /// <summary>
        /// Roomfire/Weapon look values, the same as the shader's own defaults (DECISIONS 63, 119), written
        /// on every run so the materials are deterministic. Tune here, then re-run Setup Project.
        /// </summary>
        private static readonly (string Name, float Value)[] WeaponLook =
        {
            ("_SmoothnessMax", 1f), ("_SpecularAAVariance", 0.15f), ("_SpecularAAThreshold", 0.2f),
            ("_HighlightKnee", 0.55f), ("_RimStrength", 0.25f), ("_RimPower", 8f),
            ("_GrainBright", 0.008f), ("_GrainDark", 0.035f), ("_DetailNormalMapScale", 1f),
            ("_SkyOcclusion", 0.8f), ("_OverheadOcclusion", 0.8f),
        };

        /// <summary>
        /// What a model's rig file says about its maps. "detailMask": true marks v2 maps (art pipeline v2,
        /// compose.py): MetallicSmoothness.B is the detail class and the gutters are filled. Any other
        /// rig file is v1: B holds something else, so the material picks one class for the whole model.
        /// </summary>
        [System.Serializable]
        private sealed class ArtShadingFile
        {
            public bool detailMask;
        }

        /// <summary>
        /// Hooks the Blender exports (tools/art/blender) into the weapon definitions: a material on the
        /// Roomfire/Weapon shader (URP Lit inputs; stock Lit if the shader is missing or does not
        /// compile here) from the baked maps, remapped onto the model, and the model's measured
        /// muzzle, ejection port, sight and hand positions. Skips weapons whose art is not built yet.
        /// </summary>
        private static void WeaponArt()
        {
            var weaponShader = Shader.Find(RuntimeMaterials.WeaponShader);
            string problem = WeaponShaderBuildCheck.Problem(weaponShader);
            bool onLit = problem != null;
            if (onLit)
            {
                Debug.LogWarning("[ROOMFIRE] " + RuntimeMaterials.WeaponShader + " " + problem + "; weapon materials use URP Lit.");
                weaponShader = Shader.Find(RuntimeMaterials.LitShader);
            }
            var detail = AssetDatabase.LoadAssetAtPath<Texture2DArray>(WeaponDetailNormals);
            if (detail == null) Debug.LogWarning("[ROOMFIRE] " + WeaponDetailNormals + " is not a Texture2DArray (ArtImportRules); weapons have no detail normal.");
            var hands = HandRigAsset(weaponShader, onLit, detail);

            foreach (var (id, art) in WeaponArtFolders)
            {
                string dir = $"{Root}/Art/Weapons/{art}/";
                string fbx = dir + art + ".fbx";
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
                if (model == null) continue;

                ArtMaterial(dir, art, fbx, weaponShader, onLit, detail, 1f);
                model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);   // reimported if the remap changed

                string defPath = $"{Root}/Data/Weapons/{WeaponCatalog.DisplayNames[id].Replace(' ', '_')}.asset";
                var def = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(defPath);
                if (def == null) continue;
                // The model is named, not held (DECISIONS 119): the config loads with every definition,
                // and a held prefab would load all six weapons' maps with it.
                def.ViewModelPrefab = null;
                def.ViewArtResource = ViewArtAsset(art, model);
                def.Hands = hands;
                // Animation sizes and recoil are code (WeaponAnimProfile.For, RecoilProfile.For), written
                // on every run like WeaponLook, so an asset made before a change picks it up.
                def.Anim = WeaponAnimProfile.For(def.Stats.Class);
                def.Recoil = RecoilProfile.For(def.Stats.Class);
                def.Parts = new WeaponPart[0];

                string rigPath = dir + art + ".rig.json";
                if (File.Exists(rigPath))
                {
                    var rig = JsonUtility.FromJson<WeaponRigFile>(File.ReadAllText(rigPath));
                    if (Point(rig.muzzle, out var p)) def.MuzzleOffset = p;
                    if (Point(rig.eject, out p)) def.EjectionPortOffset = p;
                    if (Point(rig.hip, out p)) def.HipPosition = p;
                    if (Point(rig.hipRot, out p)) def.HipRotation = p;
                    if (Point(rig.aim, out p)) def.AimPosition = p;
                    def.AimRotation = Point(rig.aimRot, out p) ? p : Vector3.zero;
                    if (Point(rig.gripHand, out p)) def.GripHandPosition = p;
                    if (Point(rig.supportHand, out p)) def.SupportHandPosition = p;
                    def.Parts = MovingParts(rig.parts, model, art);
                }
                EditorUtility.SetDirty(def);
            }
        }

        /// <summary>
        /// The material of one exported model (a weapon or the hands): Roomfire/Weapon (URP Lit inputs;
        /// stock Lit when <paramref name="onLit"/>) from the baked maps beside it, remapped onto the FBX
        /// slot named <paramref name="art"/>. The detail normals: the class from MetallicSmoothness.B on
        /// v2 maps, else <paramref name="v1DetailClass"/> for the whole model; tiled so one tile covers
        /// <see cref="DetailTileMm"/> of the model's surface (<see cref="DetailTiling"/>).
        /// </summary>
        private static void ArtMaterial(string dir, string art, string fbx, Shader weaponShader, bool onLit, Texture2DArray detail, float v1DetailClass)
        {
            string rigPath = dir + art + ".rig.json";
            bool v2 = File.Exists(rigPath) && JsonUtility.FromJson<ArtShadingFile>(File.ReadAllText(rigPath)).detailMask;
            float cap = v2 ? 1f : V1SmoothnessMax;
            string matPath = dir + art + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(weaponShader) { name = art };
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else if (mat.shader != weaponShader)
            {
                mat.shader = weaponShader;
            }
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(dir + art + "_BaseColor.png"));
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(dir + art + "_Normal.png"));
            var metallicSmoothness = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + art + "_MetallicSmoothness.png");
            mat.SetTexture("_MetallicGlossMap", metallicSmoothness);
            // Occlusion is read from green (Roomfire/Weapon and URP Lit alike), so a weapon that packs
            // it into the metallic-smoothness green (CorvinAR7, DECISIONS 75) points the occlusion
            // slot at that texture and ships no _Occlusion.png.
            var occlusion = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + art + "_Occlusion.png");
            mat.SetTexture("_OcclusionMap", occlusion != null ? occlusion : metallicSmoothness);
            // Roomfire/Weapon: smoothness = min(map alpha, _SmoothnessMax), then the specular AA. Lit has
            // neither, so on Lit the scale carries both, as in RuntimeMaterials.LitFallback.
            mat.SetFloat("_Smoothness", onLit ? Mathf.Min(cap, RuntimeMaterials.LitSmoothnessMax) : 1f);
            mat.SetFloat("_SmoothnessTextureChannel", 0f);
            mat.SetFloat("_OcclusionStrength", 1f);
            mat.EnableKeyword("_NORMALMAP");
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            mat.EnableKeyword("_OCCLUSIONMAP");
            foreach (var (name, value) in WeaponLook) mat.SetFloat(name, value);
            mat.SetFloat("_SmoothnessMax", cap);
            mat.SetColor("_RimColor", Color.white);
            mat.SetTexture("_DetailNormalArray", detail);
            mat.SetVector("_DetailStrengths", DetailStrengths);
            mat.SetFloat("_DetailMaskFromMap", v2 ? 1f : 0f);
            mat.SetFloat("_DetailClass", v1DetailClass);
            mat.SetFloat("_DetailTiling", DetailTiling(AssetDatabase.LoadAssetAtPath<GameObject>(fbx), art));
            if (detail != null) mat.EnableKeyword("_ROOMFIRE_DETAIL");
            else mat.DisableKeyword("_ROOMFIRE_DETAIL");
            EditorUtility.SetDirty(mat);

            var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
            var slot = new AssetImporter.SourceAssetIdentifier(typeof(Material), art);
            if (!importer.GetExternalObjectMap().TryGetValue(slot, out var current) || current != mat)
            {
                importer.AddRemap(slot, mat);
                importer.SaveAndReimport();
            }
        }

        /// <summary>
        /// The PvE drones (tools/art/blender/drones, DECISIONS 130): stock URP Lit from the baked maps on the
        /// slot named after the model, the two lit materials every drone shares (sensor, power cell), and the
        /// model on its definition.
        /// </summary>
        private static void EnemyArt()
        {
            string dir = Root + "/Art/Enemies/";
            var sensor = DroneLight(dir + "DroneSensor.mat", new Color(1.5f, 0.38f, 0.05f));
            var core = DroneLight(dir + "DroneCore.mat", new Color(1.7f, 0.6f, 0.08f));
            foreach (EnemyKind kind in System.Enum.GetValues(typeof(EnemyKind)))
            {
                string art = kind.ToString(), at = dir + art + "/" + art, fbx = at + ".fbx";
                var def = AssetDatabase.LoadAssetAtPath<EnemyDefinition>($"{Root}/Data/Enemies/{kind}.asset");
                if (def == null || AssetDatabase.LoadAssetAtPath<GameObject>(fbx) == null)
                {
                    Debug.LogError("[ROOMFIRE] " + fbx + " or its definition is missing; Defend the Room cannot start without it.");
                    continue;
                }
                Remap(fbx, (art, BakedLit(at)), ("DroneSensor", sensor), ("DroneCore", core));
                def.Prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
                EditorUtility.SetDirty(def);
            }
        }

        /// <summary>Stock URP Lit from the maps tools/art/blender/drones baked next to <paramref name="at"/> (no extension).</summary>
        private static Material BakedLit(string at)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(at + ".mat");
            if (mat == null)
            {
                mat = new Material(Shader.Find(RuntimeMaterials.LitShader)) { name = Path.GetFileName(at) };
                AssetDatabase.CreateAsset(mat, at + ".mat");
            }
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(at + "_BaseColor.png"));
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(at + "_Normal.png"));
            var surface = AssetDatabase.LoadAssetAtPath<Texture2D>(at + "_MetallicSmoothness.png"); // occlusion in green
            mat.SetTexture("_MetallicGlossMap", surface);
            mat.SetTexture("_OcclusionMap", surface);
            mat.SetFloat("_Smoothness", DroneSmoothness);
            mat.SetFloat("_SmoothnessTextureChannel", 0f);
            mat.SetFloat("_OcclusionStrength", 1f);
            mat.EnableKeyword("_NORMALMAP");
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            mat.EnableKeyword("_OCCLUSIONMAP");
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>
        /// The impact effects (tools/art/fx, DECISIONS 132): their materials, the armour plate a player loses
        /// and the holder ImpactFx finds them in. Material assets, so their shaders are in every build.
        /// </summary>
        private static void EffectArt()
        {
            const string art = Root + "/Art/Fx/";
            string at = Root + "/Resources/" + ImpactArt.ResourcePath + ".asset";
            var holder = AssetDatabase.LoadAssetAtPath<ImpactArt>(at);
            if (holder == null)
            {
                holder = ScriptableObject.CreateInstance<ImpactArt>();
                AssetDatabase.CreateAsset(holder, at);
            }
            holder.Marks = EffectMaterial("ImpactMarks", "Roomfire/ImpactDecal", ("_MaskMap", art + "Impact_Mask.png"), ("_BumpMap", art + "Impact_Normal.png"));
            holder.Puff = EffectMaterial("Puff", "Roomfire/FxParticle", ("_BaseMap", art + "Puff.png"));
            holder.Spark = EffectMaterial("Spark", "Roomfire/FxParticle");
            holder.Spark.SetFloat("_Glow", 1f);
            holder.Bolt = EffectMaterial("Bolt", "Roomfire/FxParticle");
            holder.Bolt.SetFloat("_Glow", 0.55f);
            holder.Chip = EffectMaterial("Chip", "Roomfire/FxChip");
            holder.Shard = EffectMaterial("Shard", "Roomfire/FxChip");
            holder.Shard.SetFloat("_Gloss", 0.45f);
            string plates = art + "Plates/Plates";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(plates + ".fbx") == null) Debug.LogError("[ROOMFIRE] " + plates + ".fbx is missing: players lose no armour.");
            else Remap(plates + ".fbx", ("Plates", BakedLit(plates)));
            holder.Plates = AssetDatabase.LoadAssetAtPath<GameObject>(plates + ".fbx");
            BreachArt(holder, art + "Breach/Breach");
            EditorUtility.SetDirty(holder);
        }

        /// <summary>
        /// The breach a drone comes through (tools/art/fx/breach.py, DECISIONS 140): its model and maps, and the
        /// two sheets that cut it out of the camera's picture. The openings are drawn before the walls round
        /// them, and both before anything else (BreachMask.shader).
        /// </summary>
        private static void BreachArt(ImpactArt holder, string at)
        {
            var maps = new[] { ("_BaseMap", at + "_Color.png"), ("_SurfaceMap", at + "_Surface.png") };
            holder.Breach = EffectMaterial("Breach", "Roomfire/Breach", maps);
            holder.Breach.SetFloat("_Inside", (float)CompareFunction.Equal);
            holder.BreachPiece = EffectMaterial("BreachPiece", "Roomfire/Breach", maps);
            holder.BreachPiece.SetFloat("_Inside", (float)CompareFunction.Always);
            holder.BreachOpening = EffectMaterial("BreachOpening", "Roomfire/BreachMask");
            holder.BreachOpening.renderQueue = (int)RenderQueue.Background + 10;
            holder.BreachOpening.SetFloat("_Dark", (float)ColorWriteMask.All);
            holder.BreachWall = EffectMaterial("BreachWall", "Roomfire/BreachMask");
            holder.BreachWall.renderQueue = (int)RenderQueue.Background + 11;
            holder.BreachWall.SetFloat("_Where", (float)CompareFunction.NotEqual);
            holder.BreachWall.SetFloat("_Mark", (float)StencilOp.Keep);
            holder.BreachWall.SetFloat("_Test", (float)CompareFunction.LessEqual);
            holder.BreachWall.SetFloat("_Depth", 1f);
            holder.BreachCracks = EffectMaterial("BreachCracks", "Roomfire/BreachCracks");
            holder.BreachModel = AssetDatabase.LoadAssetAtPath<GameObject>(at + ".fbx");
            if (holder.BreachModel == null) Debug.LogError("[ROOMFIRE] " + at + ".fbx is missing: drones come out of thin air.");
            else Remap(at + ".fbx", ("Breach", holder.Breach), ("BreachCracks", holder.BreachCracks));
        }

        /// <summary>
        /// What stands in the room in a match (tools/art/blender/drones/gear.py, tools/art/fx/cloth.py, DECISIONS
        /// 142): the turret, the flags' stands, the tags, the charge and the flags' cloth, in the holder a match loads.
        /// </summary>
        private static void MatchGear()
        {
            const string art = Root + "/Art/Gear/";
            string at = Root + "/Resources/" + GearArt.ResourcePath + ".asset";
            var holder = AssetDatabase.LoadAssetAtPath<GearArt>(at);
            if (holder == null)
            {
                holder = ScriptableObject.CreateInstance<GearArt>();
                AssetDatabase.CreateAsset(holder, at);
            }
            var light = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Art/Enemies/DroneSensor.mat");
            holder.Sentry = GearModel(art + "Sentry/Sentry", light);
            holder.Objectives = GearModel(art + "Objectives/Objectives", light);
            holder.Cloth = EffectMaterial("Cloth", RuntimeMaterials.LitShader, ("_BaseMap", art + "Cloth/Cloth_BaseColor.png"), ("_BumpMap", art + "Cloth/Cloth_Normal.png"));
            holder.Cloth.SetFloat("_Smoothness", 0.16f);
            holder.Cloth.EnableKeyword("_NORMALMAP");
            holder.Cloth.EnableKeyword("_EMISSION"); // each flag sets its own (ObjectiveProps.ShowFlag)
            holder.Cloth.SetColor("_EmissionColor", new Color(0.1f, 0.1f, 0.1f));
            holder.Cloth.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive; // as the drones' lights below
            EditorUtility.SetDirty(holder);
        }

        private static GameObject GearModel(string at, Material light)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(at + ".fbx");
            if (model == null) Debug.LogError("[ROOMFIRE] " + at + ".fbx is missing: a match cannot show it.");
            else Remap(at + ".fbx", (Path.GetFileName(at), BakedLit(at)), ("DroneSensor", light));
            return AssetDatabase.LoadAssetAtPath<GameObject>(at + ".fbx");
        }

        private static Material EffectMaterial(string name, string shader, params (string Property, string Texture)[] maps)
        {
            string path = Root + "/Resources/Generated/" + name + ".mat";
            var found = Shader.Find(shader);
            if (found == null) throw new System.InvalidOperationException(shader + " is missing or does not compile");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(found) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = found;
            foreach (var (property, texture) in maps)
            {
                var map = AssetDatabase.LoadAssetAtPath<Texture2D>(texture);
                if (map == null) Debug.LogError("[ROOMFIRE] " + texture + " is missing (tools/art/fx)");
                mat.SetTexture(property, map);
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>Lit has no specular anti-aliasing: at full smoothness the machined edges sparkle a room away.</summary>
        private const float DroneSmoothness = 0.82f;

        private static Material DroneLight(string path, Color emission)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find(RuntimeMaterials.LitShader)) { name = Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", new Color(0.05f, 0.02f, 0.012f));
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_Smoothness", 0.8f);
            mat.SetColor("_EmissionColor", emission);
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive; // marked black, URP would switch the emission off
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>Points the model's material slots at project materials; reimports only when one changed.</summary>
        private static void Remap(string fbx, params (string Slot, Material Material)[] slots)
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
            var map = importer.GetExternalObjectMap();
            bool changed = false;
            foreach (var (slot, material) in slots)
            {
                var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), slot);
                if (map.TryGetValue(id, out var current) && current == material) continue;
                importer.AddRemap(id, material);
                changed = true;
            }
            if (changed) importer.SaveAndReimport();
        }

        /// <summary>Folder under Resources of the weapons' <see cref="WeaponViewArt"/> holders.</summary>
        public const string ViewArtFolder = "ViewModels";

        /// <summary>
        /// Resources/ViewModels/&lt;art&gt;.asset, the holder of one weapon's model that ViewModelArt loads
        /// on equip (DECISIONS 119); returns its Resources path for WeaponDefinition.ViewArtResource.
        /// </summary>
        private static string ViewArtAsset(string art, GameObject model)
        {
            string path = $"{Root}/Resources/{ViewArtFolder}/{art}.asset";
            var holder = AssetDatabase.LoadAssetAtPath<WeaponViewArt>(path);
            if (holder == null)
            {
                holder = ScriptableObject.CreateInstance<WeaponViewArt>();
                AssetDatabase.CreateAsset(holder, path);
            }
            holder.Prefab = model;
            EditorUtility.SetDirty(holder);
            return ViewArtFolder + "/" + art;
        }

        /// <summary>
        /// Detail repeats per UV unit so one tile covers <see cref="DetailTileMm"/> of the model: the
        /// area-weighted median, over every triangle of every mesh in the imported model, of the surface
        /// length a UV unit spans (sqrt(3D area / UV area), metres to millimetres), over the tile. The
        /// v1 weapons measure 446 to 1005 mm per UV unit (tiling 56 to 126). Falls back to the shader's
        /// default 90 when the model has no measurable triangles.
        /// </summary>
        internal static float DetailTiling(GameObject model, string art)
        {
            const float fallback = 90f;
            if (model == null) return fallback;
            var samples = new System.Collections.Generic.List<(float MmPerUv, float Area)>();
            var root = model.transform.worldToLocalMatrix;
            foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
                MeasureUvDensity(mf.sharedMesh, root * mf.transform.localToWorldMatrix, samples);
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                MeasureUvDensity(smr.sharedMesh, root * smr.transform.localToWorldMatrix, samples);
            if (samples.Count == 0)
            {
                Debug.LogWarning($"[ROOMFIRE] {art}: no triangles with UVs to measure; detail tiling {fallback}.");
                return fallback;
            }
            samples.Sort((a, b) => a.MmPerUv.CompareTo(b.MmPerUv));
            float total = 0f;
            foreach (var x in samples) total += x.Area;
            float half = total * 0.5f, run = 0f;
            foreach (var x in samples)
            {
                run += x.Area;
                if (run >= half) return Mathf.Round(x.MmPerUv / DetailTileMm * 10f) / 10f;
            }
            return fallback;
        }

        private static void MeasureUvDensity(Mesh mesh, Matrix4x4 toModel, System.Collections.Generic.List<(float, float)> samples)
        {
            if (mesh == null) return;
            var v = mesh.vertices;
            var uv = mesh.uv;
            if (uv == null || uv.Length != v.Length) return;
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                var t = mesh.GetTriangles(sub);
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    Vector3 a = toModel.MultiplyPoint3x4(v[t[i]]), b = toModel.MultiplyPoint3x4(v[t[i + 1]]), c = toModel.MultiplyPoint3x4(v[t[i + 2]]);
                    float area3 = 0.5f * Vector3.Cross(b - a, c - a).magnitude;
                    Vector2 p = uv[t[i]], q = uv[t[i + 1]], r = uv[t[i + 2]];
                    float areaUv = 0.5f * Mathf.Abs((q.x - p.x) * (r.y - p.y) - (r.x - p.x) * (q.y - p.y));
                    if (area3 < 1e-12f || areaUv < 1e-12f) continue;
                    samples.Add((Mathf.Sqrt(area3 / areaUv) * 1000f, area3));
                }
            }
        }

        /// <summary>
        /// The rig file's moving parts (those with a move, pivot and axis) with the path of each part's
        /// node under the model's root, for WeaponAnimator to find at spawn. A part whose node is not
        /// in the model is left out with a warning.
        /// </summary>
        private static WeaponPart[] MovingParts(RigPart[] parts, GameObject model, string art)
        {
            var list = new System.Collections.Generic.List<WeaponPart>();
            if (parts == null || model == null) return list.ToArray();
            foreach (var rp in parts)
            {
                if (string.IsNullOrEmpty(rp.move) || !Point(rp.pivot, out var pivot) || !Point(rp.axis, out var axis)) continue;
                var node = FindNode(model.transform, rp.node);
                if (node == null)
                {
                    Debug.LogWarning($"[ROOMFIRE] {art}: rig part {rp.name} has no node {rp.node} in the model; it will not move.");
                    continue;
                }
                list.Add(new WeaponPart
                {
                    Name = rp.name,
                    Path = AnimationUtility.CalculateTransformPath(node, model.transform),
                    Motion = rp.move == "rotate" ? PartMotion.Rotate : PartMotion.Slide,
                    Pivot = pivot,
                    Axis = axis,
                    Travel = rp.travel,
                });
            }
            return list.ToArray();
        }

        private static Transform FindNode(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t)
            {
                var hit = FindNode(c, name);
                if (hit != null) return hit;
            }
            return null;
        }

        /// <summary>
        /// Data/HandRig.asset from Art/Hands (DECISIONS 87, 88): the FPHands prefab with its material, the
        /// bone list with parents, and every weapon's solved poses from HandPoses.json, so the game never
        /// parses JSON. Null when the hands are not built.
        /// </summary>
        private static HandRig HandRigAsset(Shader weaponShader, bool onLit, Texture2DArray detail)
        {
            string fbx = HandsArt + "FPHands.fbx";
            string posesPath = HandsArt + "HandPoses.json";
            string rigPath = HandsArt + "FPHands.rig.json";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            if (prefab == null || !File.Exists(posesPath) || !File.Exists(rigPath)) return null;
            // v1 hands: one class, the stipple slice (leather and textile, compose.py's class 2)
            ArtMaterial(HandsArt, "FPHands", fbx, weaponShader, onLit, detail, 2f);
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);

            var hand = AssetDatabase.LoadAssetAtPath<HandRig>(HandRigPath);
            if (hand == null)
            {
                hand = ScriptableObject.CreateInstance<HandRig>();
                AssetDatabase.CreateAsset(hand, HandRigPath);
            }
            hand.Prefab = prefab;

            var poses = JsonLite.Parse(File.ReadAllText(posesPath));
            var rigBones = JsonLite.Get(JsonLite.Parse(File.ReadAllText(rigPath)), "bones");
            var names = JsonLite.AsArray(JsonLite.Get(poses, "bones"));
            int n = names.Count;
            hand.Bones = new string[n];
            hand.Parents = new int[n];
            hand.LeftSide = new bool[n];
            for (int i = 0; i < n; i++) hand.Bones[i] = (string)names[i];
            for (int i = 0; i < n; i++)
            {
                var parent = JsonLite.Get(JsonLite.Get(rigBones, hand.Bones[i]), "parent") as string;
                hand.Parents[i] = parent == null ? -1 : System.Array.IndexOf(hand.Bones, parent);
                if (hand.Parents[i] >= i) Debug.LogError("[ROOMFIRE] HandPoses.json bones are not parents first: " + hand.Bones[i]);
                hand.LeftSide[i] = hand.Bones[i].EndsWith("_L");
            }

            var list = new System.Collections.Generic.List<HandPose>();
            var weapons = JsonLite.Get(poses, "weapons");
            foreach (var (id, art) in WeaponArtFolders)
            {
                var set = JsonLite.Get(JsonLite.Get(weapons, art), "poses");
                foreach (var key in JsonLite.Keys(set))
                {
                    var pz = JsonLite.Get(set, key);
                    var bones = JsonLite.Get(pz, "bones");
                    bool left = (JsonLite.Get(pz, "hand") as string) == "L";
                    var pose = new HandPose
                    {
                        WeaponId = id,
                        Key = key,
                        Left = left,
                        Follows = JsonLite.Get(pz, "follows") as string ?? "",
                        Delta = new Quaternion[n],
                    };
                    Point(JsonLite.Floats(JsonLite.Get(JsonLite.Get(bones, left ? "forearm_L" : "forearm_R"), "position")), out pose.Forearm);
                    for (int i = 0; i < n; i++)
                    {
                        var q = JsonLite.Floats(JsonLite.Get(JsonLite.Get(bones, hand.Bones[i]), "delta"));
                        pose.Delta[i] = q != null && q.Length == 4 ? new Quaternion(q[0], q[1], q[2], q[3]).normalized : Quaternion.identity;
                    }
                    list.Add(pose);
                }
            }
            hand.Poses = list.ToArray();
            EditorUtility.SetDirty(hand);
            return hand;
        }

        private static bool Point(float[] xyz, out Vector3 p)
        {
            bool ok = xyz != null && xyz.Length == 3;
            p = ok ? new Vector3(xyz[0], xyz[1], xyz[2]) : default;
            return ok;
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

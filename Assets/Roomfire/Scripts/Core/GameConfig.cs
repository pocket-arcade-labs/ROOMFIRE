using Roomfire.Core;
using Roomfire.Enemies;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire
{
    /// <summary>
    /// Root config asset, loaded from Resources/RoomfireGameConfig. Created by
    /// ROOMFIRE ▸ Setup Project. If it is missing, every field falls back to a code default.
    /// </summary>
    [CreateAssetMenu(menuName = "ROOMFIRE/Game Config", fileName = "RoomfireGameConfig")]
    public sealed class GameConfig : ScriptableObject
    {
        public const string ResourcePath = "RoomfireGameConfig";

        public WeaponDefinition[] Weapons;
        public int DefaultWeaponId = WeaponCatalog.CorvinRifle;
        [Tooltip("PvE enemy types (Skitter, Warden, Breacher).")]
        public EnemyDefinition[] Enemies;

        [Header("UI")]
        public PanelSettings PanelSettings;
        public VisualTreeAsset HudLayout;
        public StyleSheet[] Styles;

        [Header("Weapon shading")]
        [Tooltip("Off: weapon materials render with stock URP Lit instead of Roomfire/Weapon. Also falls back by itself when the device cannot run the custom shader.")]
        public bool CustomWeaponShader = true;
        [Tooltip("Auto picks High by GPU family (Apple A14 and later, Mali-G77/G78 and G710 on, Adreno 640 on, Xclipse; DECISIONS 100), else by memory (6 GB). The weapon shader looks the same on both since DECISIONS 119 (its detail normals run on every tier); the tier stays for later tier-only features.")]
        public ShadingTier WeaponShadingTier = ShadingTier.Auto;

        [Header("Performance")]
        public int TargetFrameRate = 60;
        [Tooltip("Pool sizes. Never grow at runtime in gameplay.")]
        public int ShellPoolSize = 24;
        public int AudioVoices = 10;

        private static GameConfig _instance;

        public static GameConfig Instance
        {
            get
            {
                if (_instance != null) return _instance;
                _instance = Resources.Load<GameConfig>(ResourcePath);
                if (_instance == null)
                {
                    _instance = CreateInstance<GameConfig>();
                    _instance.name = "RuntimeDefaultConfig";
                }
                _instance.FillDefaults();
                return _instance;
            }
        }

        public WeaponDefinition GetWeapon(int id)
        {
            for (int i = 0; i < Weapons.Length; i++)
                if (Weapons[i] != null && Weapons[i].Id == id) return Weapons[i];
            return Weapons.Length > 0 ? Weapons[0] : null;
        }

        private void FillDefaults()
        {
            if (Weapons == null || Weapons.Length == 0)
            {
                Weapons = new WeaponDefinition[WeaponCatalog.MorrowLmg];
                for (int id = WeaponCatalog.WaspSidearm; id <= WeaponCatalog.MorrowLmg; id++)
                    Weapons[id - 1] = WeaponDefinition.CreateRuntimeDefault(id);
            }
            if (Enemies == null || Enemies.Length == 0)
                Enemies = new[]
                {
                    EnemyDefinition.CreateDefault(EnemyKind.Skitter),
                    EnemyDefinition.CreateDefault(EnemyKind.Warden),
                    EnemyDefinition.CreateDefault(EnemyKind.Breacher),
                };
            if (HudLayout == null) HudLayout = Resources.Load<VisualTreeAsset>("UI/Hud");
            if (Styles == null || Styles.Length == 0)
                Styles = new[] { Roomfire.UI.V2.RfTheme.Sheet("UI/Tokens"), Roomfire.UI.V2.RfTheme.Sheet("UI/Hud") };
            if (PanelSettings == null) PanelSettings = Resources.Load<PanelSettings>("UI/RoomfirePanelSettings");
            if (PanelSettings == null)
            {
                PanelSettings = CreateInstance<PanelSettings>();
                PanelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                PanelSettings.referenceResolution = new Vector2Int(1920, 1080); // as ProjectSetup
                PanelSettings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                PanelSettings.match = 0.5f;
                PanelSettings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/RoomfireTheme");
            }
        }
    }
}

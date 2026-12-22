using System.Collections.Generic;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI
{
    /// <summary>Colour vision the interface is tuned for; each is a swap of the colour tokens.</summary>
    public enum ColorPreset : byte
    {
        Standard = 0,
        /// <summary>Weak or missing red cones.</summary>
        Protan = 1,
        /// <summary>Weak or missing green cones.</summary>
        Deutan = 2,
        /// <summary>Weak or missing blue cones.</summary>
        Tritan = 3,
    }

    /// <summary>
    /// The player's colour preset and viewer-relative team colour. The UI documents take the preset
    /// as a class on their root (<see cref="Attach"/>), which swaps the colour tokens defined in
    /// Tokens.uss; lines drawn in the room take <see cref="TeamColor"/>, whose ally and enemy values
    /// repeat the tokens (repo_checks.py keeps them in step). The preset is kept in PlayerPrefs and
    /// chosen with <see cref="SetPreset"/>, which the pause sheet offers until a settings screen does.
    /// </summary>
    public static class ColorScheme
    {
        private const string PresetPref = "rf.ui.palette";
        private const float WorldAlpha = 0.9f;

        /// <summary>Root class per preset; Standard has none.</summary>
        private static readonly string[] Classes = { null, "rf-palette--protan", "rf-palette--deutan", "rf-palette--tritan" };
        /// <summary>Name shown for each preset where the player chooses it.</summary>
        private static readonly string[] Names = { "STANDARD", "RED-WEAK", "GREEN-WEAK", "BLUE-WEAK" };

        // Ally and enemy per preset, the same values as --rf-ally and --rf-enemy in Tokens.uss.
        private static readonly Color32[] Ally =
        {
            new Color32(76, 145, 224, 255),
            new Color32(86, 180, 233, 255),
            new Color32(86, 180, 233, 255),
            new Color32(64, 196, 200, 255),
        };
        private static readonly Color32[] Enemy =
        {
            new Color32(233, 212, 74, 255),
            new Color32(240, 228, 66, 255),
            new Color32(240, 228, 66, 255),
            new Color32(250, 130, 170, 255),
        };
        private static readonly Color Neutral = new Color(0.92f, 0.92f, 0.9f, 0.85f);

        private static readonly List<VisualElement> Roots = new List<VisualElement>();
        private static bool _loaded;
        private static ColorPreset _preset;

        /// <summary>Clears the statics at play start, so nothing carries over when domain reload is off.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Roots.Clear();
            _loaded = false;
            _preset = ColorPreset.Standard;
            Viewer = Team.None;
        }

        /// <summary>The preset in use (read from PlayerPrefs on first use).</summary>
        public static ColorPreset Preset
        {
            get
            {
                if (!_loaded)
                {
                    _loaded = true;
                    int saved = PlayerPrefs.GetInt(PresetPref, 0);
                    _preset = saved >= 0 && saved < Classes.Length ? (ColorPreset)saved : ColorPreset.Standard;
                }
                return _preset;
            }
        }

        /// <summary>
        /// The local player's team, from which <see cref="TeamColor"/> resolves ally and enemy.
        /// <see cref="Team.None"/> outside a team match.
        /// </summary>
        public static Team Viewer { get; set; }

        /// <summary>Keeps <paramref name="root"/>'s palette class on the current preset from now on.</summary>
        public static void Attach(VisualElement root)
        {
            Roots.Add(root);
            Apply(root, Preset);
        }

        /// <summary>
        /// Switches every attached document to <paramref name="preset"/> and saves it. Lines in the
        /// room take the new colours the next time they are drawn or a match starts.
        /// </summary>
        public static void SetPreset(ColorPreset preset)
        {
            if ((int)preset >= Classes.Length) preset = ColorPreset.Standard;
            if (preset == Preset) return;
            _preset = preset;
            PlayerPrefs.SetInt(PresetPref, (int)preset);
            PlayerPrefs.Save();
            for (int i = 0; i < Roots.Count; i++) Apply(Roots[i], preset);
        }

        /// <summary>Moves to the next preset, back to Standard after the last.</summary>
        public static void CyclePreset() => SetPreset((ColorPreset)(((int)Preset + 1) % Classes.Length));

        /// <summary>Name the player sees for <paramref name="preset"/>.</summary>
        public static string NameOf(ColorPreset preset) => Names[(int)preset < Names.Length ? (int)preset : 0];

        /// <summary>World-line colour of an enemy, for marks that show only enemies (in every mode).</summary>
        public static Color EnemyColor => World(Enemy[(int)Preset]);

        /// <summary>World-line colour of the local player's side, for marks that show whose something is in every mode.</summary>
        public static Color AllyColor => World(Ally[(int)Preset]);

        /// <summary>Whether <paramref name="team"/> is the local player's side, the other side or neither.</summary>
        public static Allegiance AllegianceOf(Team team) => TeamView.Of(team, Viewer);

        /// <summary>World-line colour of <paramref name="team"/> as the local player sees it.</summary>
        public static Color TeamColor(Team team)
        {
            switch (AllegianceOf(team))
            {
                case Allegiance.Ally: return World(Ally[(int)Preset]);
                case Allegiance.Enemy: return EnemyColor;
                default: return Neutral;
            }
        }

        /// <summary>USS modifier for <paramref name="team"/> as the local player sees it: "ally", "enemy" or null.</summary>
        public static string Modifier(Team team, Team viewer)
        {
            switch (TeamView.Of(team, viewer))
            {
                case Allegiance.Ally: return "ally";
                case Allegiance.Enemy: return "enemy";
                default: return null;
            }
        }

        private static Color World(Color32 c)
        {
            Color col = c;
            col.a = WorldAlpha;
            return col;
        }

        private static void Apply(VisualElement root, ColorPreset preset)
        {
            for (int i = 1; i < Classes.Length; i++) root.EnableInClassList(Classes[i], i == (int)preset);
        }
    }
}

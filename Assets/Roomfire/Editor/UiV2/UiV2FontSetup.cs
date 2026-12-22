using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;

namespace Roomfire.EditorTools
{
    /// <summary>
    /// ROOMFIRE ▸ UI v2 ▸ Build Font Assets. Turns the static Saira instances and Rubik Hebrew in
    /// Assets/Roomfire/Fonts into UI Toolkit font assets:
    ///  - one SDF font asset per Saira instance, its atlas prewarmed per role (the Latin set, caps, or digits and caps) and left
    ///    dynamic so a player-typed name with any other letter still draws;
    ///  - one dynamic SDF asset per Rubik weight, set as the fallback of its Saira partner
    ///    (700 → Bold, 800 → ExtraBold, 500 → Medium), so a Hebrew name draws at the right weight;
    ///  - Resources/UI/v2/Generated/RfFonts.uss, which repeats every v2 selector that sets
    ///    -unity-font with -unity-font-definition pointing at the matching asset (definitions take
    ///    precedence, and the repeat keeps each rule's specificity and order);
    ///  - Resources/UI/v2/Generated/RfPanelText.asset (PanelTextSettings: Saira 700 default, Rubik
    ///    fallbacks for any text that names a TTF directly) and RfPanelSettings.asset, the v2 panel
    ///    (1920x1080 reference, match 0.5, the runtime theme).
    /// Without these files the v2 sheets still render, from the TTFs, minus the Hebrew fallback.
    /// Build(false) only creates what is missing (ProjectSetup and the UI snapshot test call it);
    /// the menu rebuilds everything.
    /// </summary>
    public static class UiV2FontSetup
    {
        public const string FontRoot = "Assets/Roomfire/Fonts";
        public const string OutDir = FontRoot + "/Generated";
        public const string V2Dir = "Assets/Roomfire/Resources/UI/v2";
        public const string GeneratedDir = V2Dir + "/Generated";
        public const string FontsUss = GeneratedDir + "/RfFonts.uss";
        public const string TextSettingsPath = GeneratedDir + "/RfPanelText.asset";
        public const string PanelSettingsPath = GeneratedDir + "/RfPanelSettings.asset";
        public const string ThemePath = "Assets/Roomfire/Resources/UI/RoomfireTheme.tss";

        /// <summary>v2 sheets in load order (RfTheme.Sheets); their -unity-font rules are mirrored.</summary>
        public static readonly string[] SourceSheets = { "Tokens", "Type", "Components", "Motion" };
        /// <summary>The in-match sheets (Resources/UI), in the order the views add them; HudFonts.uss serves them all.</summary>
        public static readonly string[] HudSheets = { "Tokens", "Hud", "MpHud", "PveHud", "PauseSheet", "ShareScreen", "RecapCards" };
        public const string HudDir = "Assets/Roomfire/Resources/UI";
        public const string HudFontsUss = GeneratedDir + "/HudFonts.uss";

        // SDF sampling: 56 pt with a 6 px spread still draws 128 hero text clean (an SDF scales up well)
        // and fits each face's prewarm set in one 1024 Alpha8 page (1 MB), about 4 MB for the four Saira
        // faces; Rubik pages are made only when a Hebrew name first draws. Measure on the first device
        // build (DECISIONS 106).
        private const int SamplingPointSize = 56;
        private const int Padding = 6;
        private const int AtlasSize = 1024;

        private enum Prewarm { Latin, Caps, Display, None }

        private sealed class Face
        {
            public readonly string Ttf, Fallback;
            public readonly Prewarm Set;
            public Face(string ttf, string fallback, Prewarm set) { Ttf = ttf; Fallback = fallback; Set = set; }
        }

        // Per role: SemiCondensed 700 (names, labels, data) and Medium (body) take the whole Latin set;
        // SemiCondensed 800 draws titles, which are always caps; SemiExpanded draws hero, display and
        // headline: digits, caps and units. Anything else still draws, rasterised on first use.
        private static readonly Face[] Faces =
        {
            new Face("Saira/SairaSemiCondensed-Bold", "Rubik/RubikHebrew-Bold", Prewarm.Latin),
            new Face("Saira/SairaSemiCondensed-ExtraBold", "Rubik/RubikHebrew-ExtraBold", Prewarm.Caps),
            new Face("Saira/SairaSemiExpanded-ExtraBold", "Rubik/RubikHebrew-ExtraBold", Prewarm.Display),
            new Face("Saira/Saira-Medium", "Rubik/RubikHebrew-Medium", Prewarm.Latin),
        };

        /// <summary>The title set: printable ASCII without lower case, the upper-case Latin-1 and Extended-A letters, the copy's punctuation.</summary>
        public static string CapsSet()
        {
            var sb = new StringBuilder();
            foreach (char c in LatinSet())
                if (char.ToUpperInvariant(c) == c || !char.IsLetter(c)) sb.Append(c);
            return sb.ToString();
        }

        /// <summary>The display set (hero, display, headline): digits, caps, units and their punctuation.</summary>
        public static string DisplaySet()
        {
            var sb = new StringBuilder();
            for (char c = ' '; c <= '~'; c++) if (!char.IsLower(c) || "smxhkdBHzfpt".IndexOf(c) >= 0) sb.Append(c);
            sb.Append("\u00A0\u00B7\u00D7\u00B0\u2212\u2013");
            return sb.ToString();
        }

        /// <summary>
        /// The Latin UI set prewarmed into the Saira atlases: printable ASCII, the Latin-1 and Latin
        /// Extended-A letters (player names: Ł, Ş, Ő...) and the punctuation the copy uses (curly quotes,
        /// dashes, ellipsis, middle dot, minus, times).
        /// </summary>
        public static string LatinSet()
        {
            var sb = new StringBuilder();
            for (char c = ' '; c <= '~'; c++) sb.Append(c);
            for (char c = '\u00C0'; c <= '\u00FF'; c++) if (c != '\u00D7' && c != '\u00F7') sb.Append(c);
            for (char c = '\u0100'; c <= '\u017F'; c++) sb.Append(c);
            sb.Append("\u00A0\u00B7\u00D7\u00B0\u2018\u2019\u201C\u201D\u2013\u2014\u2026\u2022\u2212\u2032\u2033\u20AC\u00A3");
            return sb.ToString();
        }

        [MenuItem("ROOMFIRE/UI v2/Build Font Assets", priority = 20)]
        public static void BuildFromMenu() => Build(true);

        /// <summary>The stamp of the last build: what it was built from (the TTF bytes, sampling, padding, atlas, prewarm sets).</summary>
        public const string StampPath = OutDir + "/build.stamp";

        /// <summary>
        /// What the generated assets depend on, as one hash: every TTF's bytes, the sampling size, padding,
        /// atlas size, the prewarm sets and this builder's version. A workspace whose assets were built from
        /// other inputs (the fonts' line boxes changed, or the sampling) rebuilds instead of keeping stale
        /// line metrics and atlases that CI, which always starts fresh, would not have.
        /// </summary>
        public static string InputsHash()
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var sb = new StringBuilder("v3|" + SamplingPointSize + "|" + Padding + "|" + AtlasSize + "|");
                sb.Append(LatinSet()).Append('|').Append(CapsSet()).Append('|').Append(DisplaySet()).Append('|');
                foreach (var face in Faces)
                    foreach (var stem in new[] { face.Ttf, face.Fallback })
                    {
                        string ttf = FontRoot + "/" + stem + ".ttf";
                        byte[] bytes = File.Exists(ttf) ? File.ReadAllBytes(ttf) : new byte[0];
                        sb.Append(stem).Append(':').Append(Convert.ToBase64String(sha.ComputeHash(bytes))).Append('|');
                    }
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())));
            }
        }

        /// <summary>Creates the font assets, RfFonts.uss and the v2 panel settings; <paramref name="force"/> rebuilds existing ones.</summary>
        public static void Build(bool force)
        {
            Directory.CreateDirectory(OutDir);
            Directory.CreateDirectory(GeneratedDir);
            AssetDatabase.Refresh();
            string stamp = InputsHash();
            string built = File.Exists(StampPath) ? File.ReadAllText(StampPath).Trim() : null;
            if (!force && built != stamp)
            {
                // Built from other fonts or settings (or never stamped): everything is rebuilt, the panel too.
                if (built != null || File.Exists(AssetPathFor(Faces[0].Ttf)))
                    Debug.Log("[ROOMFIRE] UI v2 font assets were built from other inputs: rebuilding them.");
                force = true;
            }

            var assets = new Dictionary<string, FontAsset>();
            foreach (var face in Faces)
            {
                var fallback = Asset(face.Fallback, null, force, assets);
                Asset(face.Ttf, fallback, force, assets, face.Set);
            }

            Weights(assets);
            WriteFontsUss(assets);
            var text = TextSettings(assets, force);
            var panel = Panel(text, force);
            AdvancedText(panel);
            AssetDatabase.SaveAssets();
            File.WriteAllText(StampPath, stamp + "\n");
            AssetDatabase.Refresh();
            Debug.Log("[ROOMFIRE] UI v2 font assets: " + assets.Count + " faces, " + FontsUss);
        }

        /// <summary>Path of the generated font asset for a TTF stem such as "Saira/Saira-Medium".</summary>
        public static string AssetPathFor(string ttfStem) => OutDir + "/" + Path.GetFileName(ttfStem) + " SDF.asset";

        private static FontAsset Asset(string stem, FontAsset fallback, bool force, Dictionary<string, FontAsset> made, Prewarm set = Prewarm.None)
        {
            if (made.TryGetValue(stem, out var done)) return done;
            string path = AssetPathFor(stem);
            var existing = AssetDatabase.LoadAssetAtPath<FontAsset>(path);
            if (existing != null && !force)
            {
                made[stem] = existing;
                return existing;
            }
            if (existing != null) AssetDatabase.DeleteAsset(path);

            string ttf = FontRoot + "/" + stem + ".ttf";
            var font = AssetDatabase.LoadAssetAtPath<Font>(ttf);
            if (font == null) throw new InvalidOperationException("UiV2FontSetup: missing " + ttf);

            var fa = FontAsset.CreateFontAsset(font, SamplingPointSize, Padding, GlyphRenderMode.SDFAA,
                AtlasSize, AtlasSize, AtlasPopulationMode.Dynamic, true);
            if (fa == null) throw new InvalidOperationException("UiV2FontSetup: could not load " + ttf);
            fa.name = Path.GetFileName(stem) + " SDF";
            string prewarm = set == Prewarm.Latin ? LatinSet() : set == Prewarm.Caps ? CapsSet() : set == Prewarm.Display ? DisplaySet() : null;
            if (prewarm != null)
            {
                fa.TryAddCharacters(prewarm, out string missing);
                if (!string.IsNullOrEmpty(missing))
                    Debug.Log("[ROOMFIRE] " + fa.name + " has no glyph for: " + missing);
            }
            if (fallback != null) fa.fallbackFontAssetTable = new List<FontAsset> { fallback };

            AssetDatabase.CreateAsset(fa, path);
            // Keep the prewarmed glyphs in the build: a Dynamic asset clears them on build by default,
            // and the first frame of every screen would then rasterise its text on device.
            var so = new SerializedObject(fa);
            var clear = so.FindProperty("m_ClearDynamicDataOnBuild");
            if (clear != null)
            {
                clear.boolValue = false;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            else Debug.LogWarning("[ROOMFIRE] " + fa.name + ": no m_ClearDynamicDataOnBuild; the prewarmed atlas may be cleared on build.");
            var textures = fa.atlasTextures;
            for (int k = 0; k < textures.Length; k++)
            {
                if (textures[k] == null) continue;
                textures[k].name = fa.name + " Atlas" + (k == 0 ? "" : " " + k);
                AssetDatabase.AddObjectToAsset(textures[k], fa);
            }
            if (fa.material != null)
            {
                fa.material.name = fa.name + " Material";
                AssetDatabase.AddObjectToAsset(fa.material, fa);
            }
            EditorUtility.SetDirty(fa);
            AssetDatabase.SaveAssets();
            made[stem] = fa;
            return fa;
        }

        /// <summary>
        /// Rich-text weights: &lt;b&gt; (and &lt;font-weight=700&gt;) inside Medium body text draws in
        /// SemiCondensed 700, the data face, so a number inside a sentence ("6/8 synced") reads as data;
        /// &lt;font-weight=800&gt; inside the 700 face draws the 800 title face. Set through the
        /// serialized table, because FontAsset.fontWeightTable has no public setter.
        /// </summary>
        private static void Weights(Dictionary<string, FontAsset> assets)
        {
            void Pair(string face, int weight, string typeface)
            {
                if (!assets.TryGetValue(face, out var fa) || !assets.TryGetValue(typeface, out var tf)) return;
                var so = new SerializedObject(fa);
                var table = so.FindProperty("m_FontWeightTable");
                int slot = weight / 100;
                var entry = table != null && table.isArray && table.arraySize > slot
                    ? table.GetArrayElementAtIndex(slot).FindPropertyRelative("regularTypeface") : null;
                if (entry == null)
                {
                    Debug.LogWarning("[ROOMFIRE] " + fa.name + ": no font weight table; <b> falls back to faux bold.");
                    return;
                }
                // Only a real change marks the asset dirty: an unchanged table on every ProjectSetup run
                // would reimport the font assets each time.
                if (entry.objectReferenceValue == tf) return;
                entry.objectReferenceValue = tf;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(fa);
            }
            Pair("Saira/Saira-Medium", 700, "Saira/SairaSemiCondensed-Bold");
            Pair("Saira/SairaSemiCondensed-Bold", 800, "Saira/SairaSemiCondensed-ExtraBold");
        }

        private static readonly Regex Rule = new Regex(@"([^{}]+)\{([^{}]*)\}", RegexOptions.Compiled);
        private static readonly Regex FontUrl = new Regex(@"-unity-font\s*:\s*url\(\s*""?([^"")]+)""?\s*\)", RegexOptions.Compiled);
        private static readonly Regex Comment = new Regex(@"/\*.*?\*/", RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex FontToken = new Regex(@"(--[\w-]+)\s*:\s*url\(\s*""?([^"")]+\.ttf)""?\s*\)", RegexOptions.Compiled);
        private static readonly Regex FontVar = new Regex(@"-unity-font\s*:\s*var\(\s*(--[\w-]+)\s*\)", RegexOptions.Compiled);

        /// <summary>
        /// RfFonts.uss and HudFonts.uss: for every rule in <paramref name="sheets"/> that sets -unity-font
        /// to a Saira or Rubik TTF (by url, or by a token that holds the url), the same selector with
        /// -unity-font-definition set to the generated asset, in sheet order.
        /// </summary>
        public static string FontsUssText(IReadOnlyList<string> sheets, Func<string, string> readSheet, Func<string, string> assetUrl)
        {
            var tokens = new Dictionary<string, string>();
            var sb = new StringBuilder();
            sb.Append("/* Generated by UiV2FontSetup (ROOMFIRE > UI v2 > Build Font Assets). Do not edit.\n");
            sb.Append("   Each rule repeats a selector that sets -unity-font and points it at the font asset\n");
            sb.Append("   built from the same TTF (prewarmed SDF atlas, Rubik Hebrew fallback). */\n");
            foreach (var sheet in sheets)
            {
                string text = readSheet(sheet);
                if (text == null) continue;
                text = Comment.Replace(text, "");
                foreach (Match t in FontToken.Matches(text)) tokens[t.Groups[1].Value] = t.Groups[2].Value;
                foreach (Match m in Rule.Matches(text))
                {
                    var f = FontUrl.Match(m.Groups[2].Value);
                    string url = f.Success ? f.Groups[1].Value : null;
                    if (url == null)
                    {
                        var v = FontVar.Match(m.Groups[2].Value);
                        if (!v.Success || !tokens.TryGetValue(v.Groups[1].Value, out url)) continue;
                    }
                    string stem = StemOf(url);
                    if (stem == null) continue;
                    string selector = Regex.Replace(m.Groups[1].Value.Trim(), @"\s+", " ");
                    sb.Append(selector).Append(" { -unity-font-definition: url(\"").Append(assetUrl(stem)).Append("\"); }\n");
                }
            }
            return sb.ToString();
        }

        /// <summary>"../../../Fonts/Saira/Saira-Medium.ttf" → "Saira/Saira-Medium"; null for any other file.</summary>
        public static string StemOf(string url)
        {
            var m = Regex.Match(url, @"Fonts/((?:Saira|Rubik)/[^/]+)\.ttf$");
            return m.Success ? m.Groups[1].Value : null;
        }

        private static void WriteFontsUss(Dictionary<string, FontAsset> assets)
        {
            WriteFontsUss(FontsUss, V2Dir, SourceSheets);
            WriteFontsUss(HudFontsUss, HudDir, HudSheets);
        }

        private static void WriteFontsUss(string target, string dir, IReadOnlyList<string> sheets)
        {
            string uss = FontsUssText(sheets,
                sheet => { string p = dir + "/" + sheet + ".uss"; return File.Exists(p) ? File.ReadAllText(p) : null; },
                stem => "../../../../Fonts/Generated/" + Path.GetFileName(stem) + " SDF.asset");
            if (File.Exists(target) && File.ReadAllText(target) == uss) return;
            File.WriteAllText(target, uss);
            AssetDatabase.ImportAsset(target);
        }

        private static PanelTextSettings TextSettings(Dictionary<string, FontAsset> assets, bool force)
        {
            var ts = AssetDatabase.LoadAssetAtPath<PanelTextSettings>(TextSettingsPath);
            if (ts == null)
            {
                ts = ScriptableObject.CreateInstance<PanelTextSettings>();
                AssetDatabase.CreateAsset(ts, TextSettingsPath);
            }
            else if (!force && ts.defaultFontAsset != null) return ts;
            ts.defaultFontAsset = assets["Saira/SairaSemiCondensed-Bold"];
            ts.fallbackFontAssets = new List<FontAsset>
            {
                assets["Rubik/RubikHebrew-Bold"], assets["Rubik/RubikHebrew-Medium"], assets["Rubik/RubikHebrew-ExtraBold"],
            };
            EditorUtility.SetDirty(ts);
            return ts;
        }

        private static PanelSettings Panel(PanelTextSettings text, bool force)
        {
            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panel, PanelSettingsPath);
            }
            else if (!force && panel.textSettings != null) return panel;
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1920, 1080);
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = 0.5f;
            panel.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            panel.textSettings = text;
            EditorUtility.SetDirty(panel);
            return panel;
        }

        private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>
        /// The v2 type roles ask for the advanced text generator (-unity-text-generator: advanced: HarfBuzz
        /// shaping, ICU bidi for a Hebrew name in a Latin line). In 6000.3 it is off by default (Project
        /// Settings > UI Toolkit > Enable Advanced Text); while it is off every advanced element logs
        /// "Advanced Text Generator is disabled..." and draws with the standard generator, unshaped.
        /// The switch is internal (UIToolkitProjectSettings.enableAdvancedText, saved to
        /// ProjectSettings/UIToolkitProjectSettings.asset), so it is set by reflection; when that API
        /// moves, this fails loudly instead of shipping unshaped text. The ICU data the generator needs
        /// in a player is referenced by the panel settings (m_ICUDataAsset), assigned by the editor once
        /// the switch is on; a panel without it fails the build of the v2 assets.
        /// </summary>
        public static void AdvancedText(PanelSettings panel)
        {
            var settings = Type.GetType("UnityEditor.UIElements.UIToolkitProjectSettings, UnityEditor.UIElementsModule");
            var flag = settings?.GetProperty("enableAdvancedText", Any);
            if (flag == null || flag.PropertyType != typeof(bool))
                throw new InvalidOperationException("UiV2FontSetup: UIToolkitProjectSettings.enableAdvancedText not found in this Unity; " +
                    "turn on Project Settings > UI Toolkit > Enable Advanced Text by hand and update UiV2FontSetup.AdvancedText.");
            if (!(bool)flag.GetValue(null))
            {
                flag.SetValue(null, true);
                Debug.Log("[ROOMFIRE] UI v2: turned on the Advanced Text Generator (ProjectSettings/UIToolkitProjectSettings.asset).");
            }

            string path = AssetDatabase.GetAssetPath(panel);
            var icu = typeof(PanelSettings).GetField("m_ICUDataAsset", Any);
            if (icu == null)
                throw new InvalidOperationException("UiV2FontSetup: PanelSettings.m_ICUDataAsset not found; check how this Unity ships ICU data.");
            if (icu.GetValue(panel) as UnityEngine.Object == null)
            {
                // The same call the editor makes for every panel when the switch changes.
                var reg = Type.GetType("UnityEditor.UIElements.EditorDelegateRegistration, UnityEditor.UIElementsModule");
                reg?.GetMethod("SetICUDataAsset", Any, null, new[] { typeof(PanelSettings) }, null)?.Invoke(null, new object[] { panel });
                EditorUtility.SetDirty(panel);
            }
            var data = icu.GetValue(panel) as UnityEngine.Object;
            if (data == null)
                throw new InvalidOperationException("UiV2FontSetup: " + path + " has no ICU data (m_ICUDataAsset); " +
                    "right-to-left names and shaping would fail in the player.");
            long bytes = data is UnityEngine.TextAsset ta ? ta.dataSize : -1;
            Debug.Log("[ROOMFIRE] UI v2: ICU data " + data.name + (bytes >= 0 ? " (" + (bytes / 1024) + " KB)" : "") + " on " + path);
        }
    }
}

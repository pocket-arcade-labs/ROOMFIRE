using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// Loads the v2 style sheets onto a root and owns the root classes the tokens key off:
    /// TEXT SIZE (.rf-text--l / --xl), bright plates (.rf-bright), REDUCE MOTION
    /// (.rf-reduce-motion), TEAM MARKERS BOLD (.rf-markers--bold), right-to-left (.rtl) and
    /// the hairline bucket (.rf-dpr--s / --sm / --m / --l: about 1 device pixel at the panel scale).
    /// </summary>
    public static class RfTheme
    {
        public const string Root = "rf-v2";
        public const string ResourcesDir = "UI/v2/";
        public static readonly string[] Sheets = { "Tokens", "Type", "Components", "Motion" };
        /// <summary>Written by UiV2FontSetup: points the type roles at the prewarmed font assets.</summary>
        public const string GeneratedFonts = "UI/v2/Generated/RfFonts";

        public static void Apply(VisualElement root)
        {
            root.AddToClassList(Root);
            foreach (var name in Sheets)
            {
                var sheet = Resources.Load<StyleSheet>(ResourcesDir + name);
                if (sheet != null && !root.styleSheets.Contains(sheet)) root.styleSheets.Add(sheet);
                else if (sheet == null) Debug.LogWarning("RfTheme: missing style sheet " + ResourcesDir + name);
            }
            var fonts = Resources.Load<StyleSheet>(GeneratedFonts);
            if (fonts != null && !root.styleSheets.Contains(fonts)) root.styleSheets.Add(fonts);
            // Once per root: Apply can run again (a shell rebinding a frame) without stacking handlers.
            if (!root.ClassListContains("rf-v2--themed"))
            {
                root.AddToClassList("rf-v2--themed");
                root.RegisterCallback<GeometryChangedEvent>(_ => UpdateHairline(root));
            }
        }

        public static void SetTextSize(VisualElement root, UiTextSize size)
        {
            RfDom.SetClass(root, "rf-text--l", size == UiTextSize.Large);
            RfDom.SetClass(root, "rf-text--xl", size == UiTextSize.Largest);
        }

        public static void SetBright(VisualElement root, bool bright) => RfDom.SetClass(root, "rf-bright", bright);
        public static void SetReduceMotion(VisualElement root, bool on) => RfDom.SetClass(root, "rf-reduce-motion", on);
        public static void SetBoldMarkers(VisualElement root, bool on) => RfDom.SetClass(root, "rf-markers--bold", on);
        /// <summary>Right-to-left layout (Hebrew UI, v1.1): Components.uss mirrors rows, rails, knobs and fills under .rtl.</summary>
        public static void SetRtl(VisualElement root, bool on) => RfDom.SetClass(root, "rtl", on);

        public static bool Rtl(VisualElement e)
        {
            for (var p = e; p != null; p = p.parent)
                if (p.ClassListContains("rtl")) return true;
            return false;
        }

        public static bool ReduceMotion(VisualElement e)
        {
            for (var p = e; p != null; p = p.parent)
                if (p.ClassListContains("rf-reduce-motion")) return true;
            return false;
        }

        /// <summary>Device pixels per panel unit (an SE is about 0.69, a 2340 phone about 1.1); 1 without a panel.</summary>
        public static float PanelScale(VisualElement e)
        {
            var root = e.panel?.visualTree;
            if (root == null || root.layout.height <= 0f || Screen.height <= 0) return 1f;
            return Screen.height / root.layout.height;
        }

        public static readonly string[] HairlineClasses = { "rf-dpr--s", "rf-dpr--sm", "rf-dpr--m", "rf-dpr--l" };

        public static string HairlineClass(float scale)
        {
            // 1.4 units below .8 (SE .69: .97 px), 1.15 to .95 (XR and 11 at .85: .97 px), .9 to 1.25, then .75.
            if (scale < 0.8f) return "rf-dpr--s";
            if (scale < 0.95f) return "rf-dpr--sm";
            if (scale < 1.25f) return "rf-dpr--m";
            return "rf-dpr--l";
        }

        private static void UpdateHairline(VisualElement root)
        {
            string want = HairlineClass(PanelScale(root));
            foreach (var c in HairlineClasses) RfDom.SetClass(root, c, c == want);
        }
    }
}

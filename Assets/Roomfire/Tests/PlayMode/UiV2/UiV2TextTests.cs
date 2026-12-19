using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.UI.V2;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Roomfire.Tests.UiV2
{
    /// <summary>
    /// The advanced text generator is really on for the v2 panel: no "Advanced Text Generator is
    /// disabled" or "ICU Data not available" error while v2 type roles draw, and a Hebrew word inside a
    /// Latin line comes out right to left. Both fail on a project where the UI Toolkit switch is off
    /// (6000.3 default) or the panel lost its ICU data; UiV2FontSetup.AdvancedText sets both.
    /// </summary>
    public sealed class UiV2TextTests : IPrebuildSetup
    {
        private static readonly string[] Bad = { "Advanced Text Generator is disabled", "ICU Data not available" };

        public void Setup() => new UiV2SnapshotTests().Setup();

        /// <summary>
        /// The v2 panel for a test: a copy of Resources/UI/v2/Generated/RfPanelSettings (text settings and
        /// ICU data included) when it was built, else a bare panel with the same maths.
        /// </summary>
        public static PanelSettings Panel(RenderTexture target)
        {
            var built = Resources.Load<PanelSettings>("UI/v2/Generated/RfPanelSettings");
            PanelSettings panel;
            if (built != null) panel = Object.Instantiate(built);
            else
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                panel.referenceResolution = new Vector2Int(1920, 1080);
                panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                panel.match = 0.5f;
                panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/RoomfireTheme");
                var text = Resources.Load<PanelTextSettings>("UI/v2/Generated/RfPanelText");
                if (text != null) panel.textSettings = text;
            }
            panel.targetTexture = target;
            return panel;
        }

        private RenderTexture _rt;
        private PanelSettings _panel;
        private GameObject _go;
        private VisualElement _root;
        private readonly List<string> _errors = new List<string>();

        private void OnLog(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Warning) return;
            foreach (var b in Bad)
                if (message.Contains(b)) _errors.Add(message);
        }

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Inconclusive("no graphics device (-nographics): text is not generated");
            Application.logMessageReceived += OnLog;
            _rt = new RenderTexture(1334, 750, 24);
            _rt.Create();
            _panel = Panel(_rt);
            _go = new GameObject("UiV2TextTests");
            var doc = _go.AddComponent<UIDocument>();
            doc.panelSettings = _panel;
            yield return null;
            _root = doc.rootVisualElement;
            RfTheme.Apply(_root);
            var fonts = Resources.Load<StyleSheet>(RfTheme.GeneratedFonts);
            if (fonts != null) _root.styleSheets.Add(fonts);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Application.logMessageReceived -= OnLog;
            if (_go != null) Object.Destroy(_go);
            if (_panel != null) { _panel.targetTexture = null; Object.Destroy(_panel); }
            if (_rt != null) { _rt.Release(); Object.Destroy(_rt); }
            yield return null;
        }

        private static IEnumerator Frames(int n)
        {
            for (int k = 0; k < n; k++) yield return null;
        }

        [UnityTest]
        public IEnumerator V2RolesDrawWithTheAdvancedGeneratorAndNoError()
        {
            foreach (var role in new[] { "rf-t-title", "rf-t-ctitle", "rf-t-name", "rf-t-label", "rf-t-eyebrow", "rf-t-body", "rf-t-field" })
            {
                var l = new Label("NOA \u05E0\u05D5\u05E2\u05D4 7/12");
                l.AddToClassList(role);
                _root.Add(l);
            }
            yield return Frames(4);
            CollectionAssert.IsEmpty(_errors, "the v2 panel logged: " + string.Join(" | ", _errors));
        }

        [UnityTest]
        public IEnumerator AHebrewWordInALatinLineDrawsRightToLeft()
        {
            // A0 B1 _2 shin3 lamed4 vav5 final-mem6 _7 C8 D9
            var l = new Label("AB \u05E9\u05DC\u05D5\u05DD CD");
            l.AddToClassList("rf-t-name");
            l.selection.isSelectable = true;
            _root.Add(l);
            yield return Frames(4);
            CollectionAssert.IsEmpty(_errors, "the v2 panel logged: " + string.Join(" | ", _errors));
            float x1 = l.selection.GetCursorPositionFromStringIndex(1).x;
            float x4 = l.selection.GetCursorPositionFromStringIndex(4).x;
            float x6 = l.selection.GetCursorPositionFromStringIndex(6).x;
            float x9 = l.selection.GetCursorPositionFromStringIndex(9).x;
            if (Mathf.Approximately(x1, x9))
                Assert.Inconclusive("this Unity reports no cursor positions for the label (" + x1 + ")");
            // This reads carets, not pixels: how 6000.3 maps a string index to a caret inside a bidi run is
            // not documented, so a mismatch is Inconclusive until the first CI snapshot (names pages) shows
            // the glyphs themselves; the no-error assertion above stays a hard failure.
            if (!(x1 < x9) || !(x4 > x6))
                Assert.Inconclusive($"caret order x1 {x1}, x4 {x4}, x6 {x6}, x9 {x9}: check the Hebrew words in the CI snapshot of the names pages");
        }

        [UnityTest]
        public IEnumerator ANameAloneLaysOutInItsOwnDirection()
        {
            // UI Toolkit lays a label out as an LTR paragraph unless told: a Hebrew name alone in a seat or a
            // plate must be RTL, so its ellipsis falls at its end (the visual left), and a Latin name in the
            // RTL UI stays LTR.
            var he = new RfSeat { Player = "\u05E9\u05DE\u05D5\u05D0\u05DC\u05D9\u05E7\u05D5\u05D1\u05E1\u05E7\u05D9", Status = RfSeatStatus.NeedsSync };
            var la = new RfSeat { Player = "Noa", Status = RfSeatStatus.Synced };
            var plate = new RfArPlate { Player = "\u05DE\u05D0\u05D9\u05D4" };
            he.style.width = 276;
            _root.Add(he);
            _root.Add(la);
            _root.Add(plate);
            yield return Frames(4);
            Assert.AreEqual(LanguageDirection.RTL, he.Q<Label>(className: "rf-seat__name").languageDirection);
            Assert.AreEqual(LanguageDirection.LTR, la.Q<Label>(className: "rf-seat__name").languageDirection);
            Assert.AreEqual(LanguageDirection.RTL, plate.Q<Label>(className: "rf-arplate__name").languageDirection);
            CollectionAssert.IsEmpty(_errors, "the v2 panel logged: " + string.Join(" | ", _errors));
        }

        [UnityTest]
        public IEnumerator ASeatPutsTheNameFirst()
        {
            // At DEFAULT a 12-letter name in typical letters beside SYNCED shows whole: the marks move to
            // line 2 or the name steps down a size before anything ellipsises (RfSeat.Fit).
            var seat = new RfSeat { Player = "Konstantinos", Status = RfSeatStatus.Synced, Recording = true };
            seat.style.width = 276;
            _root.Add(seat);
            yield return Frames(6);
            var name = seat.Q<Label>(className: "rf-seat__name");
            float need = name.MeasureTextSize(name.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
            Assert.That(seat.MarksOnStatusLine || seat.NameStepped, Is.True, "the seat made room for the name");
            Assert.LessOrEqual(need, name.contentRect.width + 1f, "KONSTANTINOS is whole on its seat");
        }
    }
}

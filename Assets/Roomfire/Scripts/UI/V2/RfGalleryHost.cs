using System.Collections;
using System.Collections.Generic;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// Shows Resources/UI/v2/Gallery.uxml full screen for review on a phone or in the editor: every v2
    /// component on one page per group, live (presses, toggles and sliders work).
    /// <list type="bullet">
    /// <item>Tap a page's title for the next page, its back arrow for the previous one.</item>
    /// <item>Tap the eyebrow ("COMPONENT GALLERY · 3 OF 12") to cycle the review variants: LARGE, LARGEST,
    /// BRIGHT ROOM, RIGHT TO LEFT, REDUCE MOTION and BOLD MARKERS, then back to the default. The eyebrow
    /// names the variant in force.</item>
    /// <item>The motion page runs a live <see cref="RfShell"/> in its stage: push, pop, dialog, sheet and
    /// toast go through the shell, SNAP snaps the seat's brackets and JOIN plays the seat's join.
    /// Combine it with REDUCE MOTION to see the 120 ms fades.</item>
    /// </list>
    /// ROOMFIRE ▸ UI v2 ▸ Open Component Gallery makes a scene with one of these.
    /// </summary>
    public sealed class RfGalleryHost : MonoBehaviour
    {
        [Tooltip("Optional. Defaults to the generated v2 panel (Resources/UI/v2/Generated/RfPanelSettings), " +
                 "else a 1920x1080, match 0.5 panel made at runtime.")]
        [SerializeField] private PanelSettings panelSettings;
        [SerializeField] private int startPage;

        /// <summary>The review variants, in tap order; 0 is the default look.</summary>
        public static readonly string[] Variants =
            { "", "Large text", "Largest text", "Bright room", "Right to left", "Reduce motion", "Bold markers" };

        private UIDocument _doc;
        private VisualElement _gallery;
        private readonly List<VisualElement> _pages = new List<VisualElement>();
        private readonly List<RfTopBand> _bands = new List<RfTopBand>();
        private int _page, _variant;
        private RfShell _demo;

        public int PageCount => _pages.Count;
        public int Page => _page;
        public int Variant => _variant;

        private void OnEnable()
        {
            var panel = panelSettings != null ? panelSettings : Resources.Load<PanelSettings>("UI/v2/Generated/RfPanelSettings");
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                panel.referenceResolution = new Vector2Int(1920, 1080);
                panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                panel.match = 0.5f;
                panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/RoomfireTheme");
            }
            _doc = GetComponent<UIDocument>();
            if (_doc == null) _doc = gameObject.AddComponent<UIDocument>();
            _doc.panelSettings = panel;
            _doc.visualTreeAsset = Resources.Load<VisualTreeAsset>("UI/v2/Gallery");
            StartCoroutine(Bind());
        }

        private IEnumerator Bind()
        {
            // The document builds its tree when it has both a panel and a tree; give it a frame if not yet.
            var gallery = _doc.rootVisualElement?.Q("rf-gallery");
            if (gallery == null)
            {
                yield return null;
                gallery = _doc.rootVisualElement?.Q("rf-gallery");
            }
            if (gallery == null)
            {
                Debug.LogError("RfGalleryHost: Resources/UI/v2/Gallery.uxml is missing or has no rf-gallery root");
                yield break;
            }
            _gallery = gallery;
            RfTheme.Apply(gallery);
            _pages.Clear();
            _bands.Clear();
            gallery.Query(className: "rf-gal-page").ForEach(_pages.Add);
            foreach (var page in _pages)
            {
                var band = page.Q<RfTopBand>();
                if (band == null) continue;
                _bands.Add(band);
                band.navClicked += () => Show(_page - 1);
                band.Q(className: "rf-topband__titles")?.RegisterCallback<ClickEvent>(_ => Show(_page + 1));
                // The eyebrow sits inside the titles: it cycles the variant and stops the page change.
                band.Q(className: "rf-topband__eyebrow")?.RegisterCallback<ClickEvent>(e =>
                {
                    e.StopPropagation();
                    SetVariant(_variant + 1);
                });
            }
            BindMotionPage(gallery);
            Show(startPage);
        }

        /// <summary>Shows page <paramref name="index"/> (wraps around).</summary>
        public void Show(int index)
        {
            if (_pages.Count == 0) return;
            _page = ((index % _pages.Count) + _pages.Count) % _pages.Count;
            for (int k = 0; k < _pages.Count; k++) _pages[k].EnableInClassList("rf-gal-page--hidden", k != _page);
        }

        /// <summary>Applies review variant <paramref name="index"/> of <see cref="Variants"/> (wraps around) to the whole gallery.</summary>
        public void SetVariant(int index)
        {
            if (_gallery == null) return;
            _variant = ((index % Variants.Length) + Variants.Length) % Variants.Length;
            RfTheme.SetTextSize(_gallery, _variant == 1 ? UiTextSize.Large : _variant == 2 ? UiTextSize.Largest : UiTextSize.Default);
            RfTheme.SetBright(_gallery, _variant == 3);
            RfTheme.SetRtl(_gallery, _variant == 4);
            RfTheme.SetReduceMotion(_gallery, _variant == 5);
            RfTheme.SetBoldMarkers(_gallery, _variant == 6);
            for (int k = 0; k < _bands.Count; k++)
            {
                // A page that shows a screen's real eyebrow (the lobby's room code) keeps it.
                if (_bands[k].ClassListContains("rf-gal-band--own")) continue;
                string eyebrow = "Component gallery · " + (k + 1) + " of " + _bands.Count;
                _bands[k].Eyebrow = _variant == 0 ? eyebrow : eyebrow + " · " + Variants[_variant];
            }
        }

        // ---- motion page: a live shell in the stage ----

        private void BindMotionPage(VisualElement gallery)
        {
            var stage = gallery.Q("motion-stage");
            if (stage == null) return;
            var seat = stage.Q<RfSeat>("motion-seat");
            var shellHost = new VisualElement { name = "motion-shell" };
            shellHost.AddToClassList("rf-gal-stage__shell");
            shellHost.pickingMode = PickingMode.Ignore;
            stage.Add(shellHost);
            _demo = RfShell.Create(shellHost);
            _demo.RouteSystemBack = false;  // the gallery is not the app: Android back stays with the OS
            _demo.Register("demo-a", () => new DemoScreen("demo-a", "Lobby", "Push travels +32 in, -16 out over 240 ms."));
            _demo.Register("demo-b", () => new DemoScreen("demo-b", "Mode", "Pop reverses over 140 ms."));
            _demo.Register("demo-c", () => new DemoScreen("demo-c", "Armoury", "Back closes the top overlay first."));
            _demo.ResetTo("demo-a");

            var joined = new UiToastKind("toast.joined", RfStrings.Get("toast.joined"), RfStrings.Get("toast.joined.pair"));
            string[] names = { "Dana", "Gal", "Yoav", "Itai" };
            int toastCount = 0;
            On(gallery, "motion-push", () =>
            {
                string top = _demo.Current?.Id;
                _demo.Push(top == "demo-a" ? "demo-b" : "demo-c");
            });
            On(gallery, "motion-pop", () => _demo.Pop());
            On(gallery, "motion-dialog", () =>
            {
                var dialog = new RfDialog { Title = "Delete this clip?", Body = "It is only on this phone. You can't get it back.", Action = "Delete clip" };
                dialog.cancelled += () => _demo.CloseOverlay("demo-dialog");
                dialog.confirmed += () => _demo.CloseOverlay("demo-dialog");
                _demo.ShowDialog("demo-dialog", dialog);
            });
            On(gallery, "motion-sheet", () =>
            {
                var sheet = new VisualElement();
                sheet.AddToClassList("rf-plate");
                sheet.AddToClassList("rf-gal-sheet");
                RfDom.Text(sheet, UiText.Caps("The match keeps\u00A0running"), "rf-t-ctitle"); // breaks in the middle: THE MATCH / KEEPS RUNNING
                var close = new RfButton("Resume", RfButtonVariant.Secondary);
                close.clicked += () => _demo.CloseOverlay("demo-sheet");
                sheet.Add(close);
                _demo.ShowSheet("demo-sheet", sheet);
            });
            On(gallery, "motion-toast", () => _demo.Toasts?.Post(joined, names[toastCount++ % names.Length]));
            On(gallery, "motion-snap", () => seat?.Q<RfBrackets>()?.Snap());
            On(gallery, "motion-join", () => seat?.Join());
        }

        private static void On(VisualElement root, string name, System.Action act)
        {
            var b = root.Q<RfButton>(name);
            if (b != null) b.clicked += act;
        }

        private sealed class DemoScreen : RfScreen
        {
            private readonly string _id, _title;

            public DemoScreen(string id, string title, string note)
            {
                _id = id;
                _title = title;
                AddToClassList("rf-gal-demo");
                var plate = RfDom.El(this, "rf-plate rf-gal-demo__plate");
                RfDom.Text(plate, UiText.Caps(title), "rf-t-ctitle");
                RfDom.Text(plate, note, "rf-t-body");
            }

            public override string Id => _id;
            public override string Title => _title;
            public override string Eyebrow => "Motion demo";
        }
    }
}

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// Shows Resources/UI/v2/Gallery.uxml full screen for review on a phone or in the editor: every v2
    /// component on eight pages, live (presses, toggles and sliders work). Tap a page's title to go to
    /// the next page and its back arrow for the previous one. ROOMFIRE ▸ UI v2 ▸ Open Component Gallery
    /// makes a scene with one of these.
    /// </summary>
    public sealed class RfGalleryHost : MonoBehaviour
    {
        [Tooltip("Optional. Defaults to the generated v2 panel (Resources/UI/v2/Generated/RfPanelSettings), " +
                 "else a 1920x1080, match 0.5 panel made at runtime.")]
        [SerializeField] private PanelSettings panelSettings;
        [SerializeField] private int startPage;

        private UIDocument _doc;
        private readonly List<VisualElement> _pages = new List<VisualElement>();
        private int _page;

        public int PageCount => _pages.Count;
        public int Page => _page;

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
            RfTheme.Apply(gallery);
            _pages.Clear();
            gallery.Query(className: "rf-gal-page").ForEach(_pages.Add);
            foreach (var band in gallery.Query<RfTopBand>().ToList())
            {
                band.navClicked += () => Show(_page - 1);
                band.Q(className: "rf-topband__titles")?.RegisterCallback<ClickEvent>(_ => Show(_page + 1));
            }
            Show(startPage);
        }

        /// <summary>Shows page <paramref name="index"/> (wraps around).</summary>
        public void Show(int index)
        {
            if (_pages.Count == 0) return;
            _page = ((index % _pages.Count) + _pages.Count) % _pages.Count;
            for (int k = 0; k < _pages.Count; k++) _pages[k].EnableInClassList("rf-gal-page--hidden", k != _page);
        }
    }
}

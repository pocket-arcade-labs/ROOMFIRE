using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI
{
    /// <summary>
    /// Keeps one UI document inside the device safe area (spec §9): <see cref="Screen.safeArea"/>
    /// becomes padding on the document's root, converted to panel units, and is re-applied when
    /// the safe area or the panel size changes. Each document's single top element is laid out in
    /// flow, so everything in it stays clear of the notch, rounded corners and home indicator.
    /// Screen-wide backdrops are painted on the root itself (<see cref="SetBackdrop"/>) so a veil
    /// still reaches the screen edges behind the padding.
    /// </summary>
    public sealed class SafeArea : MonoBehaviour
    {
        /// <summary>Solid dark ground behind menus and result screens.</summary>
        public const string Backdrop = "rf-backdrop";
        /// <summary>Lighter veil that keeps the camera readable (room scan, pause sheet).</summary>
        public const string BackdropDim = "rf-backdrop--dim";
        /// <summary>Plain white page (the origin marker needs maximum contrast).</summary>
        public const string BackdropLight = "rf-backdrop--light";

        private VisualElement _root;
        private Rect _shownArea;
        private Vector2Int _shownScreen;
        private float _shownWidth;
        private string _backdrop;

        /// <summary>Insets in panel units, measured from each screen edge.</summary>
        public float Left { get; private set; }
        public float Top { get; private set; }
        public float Right { get; private set; }
        public float Bottom { get; private set; }

        /// <summary>
        /// Offset that moves an element centred in the safe area back onto the screen centre,
        /// where the camera ray goes (crosshair, hit marker).
        /// </summary>
        public Vector2 CentreOffset => new Vector2((Right - Left) * 0.5f, (Bottom - Top) * 0.5f);

        /// <summary>The insets changed.</summary>
        public event Action Changed;

        /// <summary>Adds safe-area padding to <paramref name="doc"/>'s root and keeps it current.</summary>
        public static SafeArea Attach(UIDocument doc)
        {
            var area = doc.gameObject.AddComponent<SafeArea>();
            area._root = doc.rootVisualElement;
            area._root.pickingMode = PickingMode.Ignore;
            area._root.RegisterCallback<GeometryChangedEvent>(_ => area.Apply());
            area.Apply();
            return area;
        }

        /// <summary>
        /// Paints a screen-wide backdrop on the root (one of the constants above), or none with null.
        /// A root with a backdrop takes touches, so nothing underneath reacts through the veil, unless
        /// <paramref name="through"/> says that what lies there can still be pressed.
        /// </summary>
        public void SetBackdrop(string backdrop, bool through = false)
        {
            _root.pickingMode = backdrop != null && !through ? PickingMode.Position : PickingMode.Ignore;
            if (backdrop == _backdrop) return;
            if (_backdrop != null) _root.RemoveFromClassList(_backdrop);
            _backdrop = backdrop;
            if (_backdrop != null) _root.AddToClassList(_backdrop);
        }

        // An exception here would repeat every frame: it switches this off once and is listed on the boot overlay.
        private void Update()
        {
            try { UpdateFrame(); }
            catch (System.Exception e) { BootDiagnostics.FrameFault(this, "SafeArea.Update", e); }
        }

        private void UpdateFrame()
        {
            if (Screen.safeArea != _shownArea || Screen.width != _shownScreen.x || Screen.height != _shownScreen.y) Apply();
        }

        private void Apply()
        {
            float width = _root.layout.width;
            if (float.IsNaN(width) || width < 1f || Screen.width < 1 || Screen.height < 1) return;
            var area = Screen.safeArea;
            if (area == _shownArea && width == _shownWidth && Screen.width == _shownScreen.x && Screen.height == _shownScreen.y) return;
            _shownArea = area;
            _shownWidth = width;
            _shownScreen = new Vector2Int(Screen.width, Screen.height);

            // Screen.safeArea is in pixels from the bottom-left corner; the panel scales pixels uniformly.
            float scale = width / Screen.width;
            Left = Mathf.Max(0f, area.xMin) * scale;
            Right = Mathf.Max(0f, Screen.width - area.xMax) * scale;
            Bottom = Mathf.Max(0f, area.yMin) * scale;
            Top = Mathf.Max(0f, Screen.height - area.yMax) * scale;
            _root.style.paddingLeft = Left;
            _root.style.paddingRight = Right;
            _root.style.paddingTop = Top;
            _root.style.paddingBottom = Bottom;
            Changed?.Invoke();
        }
    }
}

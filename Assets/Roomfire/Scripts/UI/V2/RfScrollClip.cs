using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// Where a scroll view's viewport cuts its content, the cut never runs through ink: a line of text,
    /// a glyph, a picture or a control's frame is shown whole or not at all, never as the top half of
    /// its letters (a sliced "+ OPEN", "GUN GAME" at half height). The viewport's bottom edge moves up
    /// to the top of the first ink it would cut (a bottom margin on the viewport); what stays in view
    /// under it is the next item's own plate, its edge and padding with no glyph on it, and that is the
    /// "more below" cue where there is no fade (a stack of plates, the camera: DECISIONS 107). On one
    /// plate with <see cref="RfScrollFade"/> the fade is the cue and covers the cut instead.
    /// <list type="bullet">
    /// <item>Ink is a label with text, an RfIcon, an element with a background image, and the frame of a
    /// control (toggle, segmented control, icon button, field, tag, meter, slider, a button that is not
    /// tertiary).</item>
    /// <item>It is worked out on layout (GeometryChangedEvent), not on scroll: while the content moves
    /// the clip line stays where it is, and the cut is right where the content rests.</item>
    /// <item>It never moves the cut up by more than half the viewport (one huge item): then it cuts as
    /// the viewport does.</item>
    /// </list>
    /// Put it right after the ScrollView, in the same parent (it takes no space and no picks).
    /// </summary>
    [UxmlElement]
    public partial class RfScrollClip : VisualElement
    {
        public const string UssClass = "rf-scrollclip";
        private static readonly string[] Frames =
        {
            "rf-toggle", "rf-seg", "rf-ibtn", "rf-field", "rf-tag", "rf-meter", "rf-slider",
            "rf-btn--primary", "rf-btn--secondary", "rf-btn--paper",
        };
        private readonly List<Vector2> _ink = new List<Vector2>();
        private ScrollView _scroll;
        private float _applied;

        public RfScrollClip()
        {
            AddToClassList(UssClass);
            pickingMode = PickingMode.Ignore;
            RegisterCallback<AttachToPanelEvent>(_ => Bind());
            RegisterCallback<DetachFromPanelEvent>(_ => Unbind());
        }

        /// <summary>How far the clip line sits above the viewport's natural bottom now, in panel units.</summary>
        public float Raised => _applied;

        private void Bind()
        {
            Unbind();
            if (parent == null) return;
            int at = parent.IndexOf(this);
            for (int k = at - 1; k >= 0 && _scroll == null; k--) _scroll = parent[k] as ScrollView;
            if (_scroll == null) return;
            _scroll.RegisterCallback<GeometryChangedEvent>(OnGeometry);
            _scroll.contentContainer.RegisterCallback<GeometryChangedEvent>(OnGeometry);
        }

        private void Unbind()
        {
            if (_scroll == null) return;
            _scroll.UnregisterCallback<GeometryChangedEvent>(OnGeometry);
            _scroll.contentContainer.UnregisterCallback<GeometryChangedEvent>(OnGeometry);
            _scroll.contentViewport.style.marginBottom = StyleKeyword.Null;
            _scroll = null;
            _applied = 0f;
        }

        private void OnGeometry(GeometryChangedEvent _) => Refresh();

        /// <summary>Moves the viewport's bottom edge off any ink it cuts (or back to its natural place).</summary>
        public void Refresh()
        {
            if (_scroll == null) return;
            var vp = _scroll.contentViewport;
            float natural = vp.layout.height + _applied;
            if (float.IsNaN(natural) || natural <= 0f) return;
            float top = vp.worldBound.yMin;
            _ink.Clear();
            Collect(_scroll.contentContainer, top);
            float cut = Snap(_ink, natural);
            float margin = Mathf.Max(0f, natural - cut);
            if (Mathf.Abs(margin - _applied) < 0.5f) return;
            _applied = margin;
            vp.style.marginBottom = margin;
        }

        /// <summary>
        /// The clip line for spans of ink (top, bottom) under a viewport <paramref name="natural"/> tall:
        /// the natural bottom, moved up to the top of any span it would cut, until it cuts none; never
        /// above half the viewport.
        /// </summary>
        public static float Snap(IReadOnlyList<Vector2> ink, float natural)
        {
            float y = natural;
            bool moved = true;
            while (moved)
            {
                moved = false;
                foreach (var s in ink)
                {
                    if (s.x < y - 0.5f && s.y > y + 0.5f) { y = s.x; moved = true; }
                }
            }
            return y < natural * 0.5f ? natural : y;
        }

        private void Collect(VisualElement e, float top)
        {
            foreach (var c in e.Children())
            {
                var st = c.resolvedStyle;
                if (st.display == DisplayStyle.None || st.visibility == Visibility.Hidden || st.opacity <= 0f) continue;
                if (IsInk(c, st))
                {
                    var r = c.worldBound;
                    float y0 = r.yMin, y1 = r.yMax;
                    if (c is TextElement)
                    {
                        y0 += st.paddingTop + st.borderTopWidth;
                        y1 -= st.paddingBottom + st.borderBottomWidth;
                    }
                    if (y1 > y0) _ink.Add(new Vector2(y0 - top, y1 - top));
                }
                Collect(c, top);
            }
        }

        private static bool IsInk(VisualElement c, IResolvedStyle st)
        {
            if (c is TextElement te) return !string.IsNullOrEmpty(te.text);
            if (c is RfIcon) return true;
            var bg = st.backgroundImage;
            if (bg.texture != null || bg.sprite != null || bg.vectorImage != null || bg.renderTexture != null) return true;
            foreach (var f in Frames) if (c.ClassListContains(f)) return true;
            return false;
        }
    }
}

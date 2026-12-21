using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// Where a scroll view's viewport cuts its content, the cut never runs through ink, and what it hides
    /// is never hidden without a word: a line of text, a glyph, a picture or a control's frame is shown
    /// whole or not at all (never as the top half of its letters, a sliced "+ OPEN"), and when content
    /// waits below, a MORE cue (a down chevron on a small plate) sits under the last item in view.
    /// <list type="bullet">
    /// <item>Ink is a label with text, an RfIcon, an element with a background image, and the frame of a
    /// control (toggle, segmented control, icon button, field, tag, meter, slider, a button that is not
    /// tertiary). The walk follows the hierarchy, not the content containers: a list row's name and
    /// description sit beside its control's container and are ink too.</item>
    /// <item>While nothing waits below (less than <see cref="MinHidden"/> units hidden), the viewport's
    /// bottom edge moves up to the top of the first ink it would cut, and an item (a card, seat, list row,
    /// stepper, toast, error card, AR plate) counts from its first ink to its last.</item>
    /// <item>While content waits below, an item is whole or out of view, plate and padding included (a
    /// seat cut 15 units short read as a sliced seat), and the clip line stays at least
    /// <see cref="CueBand"/> above the viewport's natural bottom: the MORE cue takes that band, so a list
    /// over the camera never just stops with blank space under its last row (settings and choices at
    /// LARGEST hid whole rows that way, DECISIONS 107). The cue hides once the view is scrolled to its
    /// end.</item>
    /// <item>Scrolled to its end, the top edge lands between items too: the content takes just enough
    /// padding at its end that its last scroll position starts on an item's edge (settings at LARGEST
    /// showed a segmented control under the band with its label cut away).</item>
    /// <item>It is worked out on layout (GeometryChangedEvent), not on scroll: while the content moves
    /// the clip line stays where it is. It never moves the cut up by more than half the viewport: whole
    /// items give way to ink first, and then it cuts as the viewport does.</item>
    /// </list>
    /// Put it right after the ScrollView, in the same parent (it places itself over the band it frees and
    /// takes no picks). It works on one plate too (a mode's detail panel): the viewport's margin leaves the
    /// plate whole and the cue sits on it. Over running text on one plate (the licences),
    /// <see cref="RfScrollFade"/> is the cue instead.
    /// </summary>
    [UxmlElement]
    public partial class RfScrollClip : VisualElement
    {
        public const string UssClass = "rf-scrollclip";
        /// <summary>Less than this many units hidden below is not "more": padding, a margin, a rounding.</summary>
        public const float MinHidden = 16f;
        /// <summary>The band the MORE cue takes under the clip line: 8, its 40 plate, 8.</summary>
        public const float CueBand = 56f;
        private static readonly string[] Frames =
        {
            "rf-toggle", "rf-seg", "rf-ibtn", "rf-field", "rf-tag", "rf-meter", "rf-slider",
            "rf-btn--primary", "rf-btn--secondary", "rf-btn--paper",
        };
        private static readonly string[] Items =
        {
            "rf-mode", "rf-weapon", "rf-seat", "rf-lrow", "rf-stepper", "rf-toast", "rf-ecard", "rf-arplate",
        };
        private readonly List<Vector2> _ink = new List<Vector2>();
        private readonly List<Vector2> _inkItems = new List<Vector2>();
        private readonly List<Vector2> _boxes = new List<Vector2>();
        private readonly List<Vector2> _all = new List<Vector2>();
        private readonly VisualElement _cue;
        private ScrollView _scroll;
        private float _applied, _pad, _basePad = float.NaN, _contentBottom, _contentEnd, _clip;

        public RfScrollClip()
        {
            AddToClassList(UssClass);
            pickingMode = PickingMode.Ignore;
            style.marginLeft = 0f;
            style.marginRight = 0f;
            style.marginTop = 0f;
            style.marginBottom = 0f;
            _cue = RfDom.El(this, "rf-scrollclip__cue");
            _cue.pickingMode = PickingMode.Ignore;
            RfDom.Icon(_cue, "down", 0, "rf-ic-32 rf-scrollclip__icon").pickingMode = PickingMode.Ignore;
            RfDom.Visible(this, false);
            RegisterCallback<AttachToPanelEvent>(_ => Bind());
            RegisterCallback<DetachFromPanelEvent>(_ => Unbind());
        }

        /// <summary>How far the clip line sits above the viewport's natural bottom now, in panel units.</summary>
        public float Raised => _applied;

        /// <summary>True while at least <see cref="MinHidden"/> units of content wait below the clip line.</summary>
        public bool MoreBelow { get; private set; }

        /// <summary>True while the MORE cue is drawn.</summary>
        public bool CueShown { get; private set; }

        /// <summary>The padding added at the content's end so its last scroll position starts on an item's edge.</summary>
        public float EndPad => _pad;

        private void Bind()
        {
            Unbind();
            if (parent == null) return;
            int at = parent.IndexOf(this);
            for (int k = at - 1; k >= 0 && _scroll == null; k--) _scroll = parent[k] as ScrollView;
            if (_scroll == null) return;
            _scroll.RegisterCallback<GeometryChangedEvent>(OnGeometry);
            _scroll.contentContainer.RegisterCallback<GeometryChangedEvent>(OnGeometry);
            _scroll.verticalScroller.valueChanged += OnScrolled;
        }

        private void Unbind()
        {
            if (_scroll == null) return;
            _scroll.UnregisterCallback<GeometryChangedEvent>(OnGeometry);
            _scroll.contentContainer.UnregisterCallback<GeometryChangedEvent>(OnGeometry);
            _scroll.verticalScroller.valueChanged -= OnScrolled;
            _scroll.contentViewport.style.marginBottom = StyleKeyword.Null;
            _scroll.contentContainer.style.paddingBottom = StyleKeyword.Null;
            _scroll = null;
            _applied = 0f;
            _pad = 0f;
            _basePad = float.NaN;
            MoreBelow = CueShown = false;
            RfDom.Visible(this, false);
        }

        private void OnGeometry(GeometryChangedEvent _) => Refresh();
        private void OnScrolled(float _) => ShowCue();

        /// <summary>Moves the viewport's bottom edge off any ink it cuts (or back to its natural place),
        /// pads the content's end, and places the MORE cue.</summary>
        public void Refresh()
        {
            if (_scroll == null) return;
            var vp = _scroll.contentViewport;
            var cc = _scroll.contentContainer;
            // The viewport's natural height is its box's, never its own height plus the margin last set:
            // the scroll view and its content container both report a geometry change in one layout
            // pass, and the second call would read the old height with the new margin (settings at
            // LARGEST lost its clip that way). The box (the scroll view's content-and-scroller row) does
            // not move with the viewport's margin.
            var box = vp.hierarchy.parent ?? _scroll;
            float natural = box.contentRect.yMax - vp.layout.yMin;
            if (float.IsNaN(natural) || natural <= 0f) return;
            float top = vp.worldBound.yMin;
            float offset = _scroll.scrollOffset.y;
            _ink.Clear();
            _inkItems.Clear();
            _boxes.Clear();
            Collect(cc, top);
            // Content below: the last item's border box, in the content's own space (its trailing margin
            // and the container's padding are not content). The end, margin in, is what the content's
            // height is without the end padding this sets.
            float bottom = 0f, end = 0f;
            for (int k = 0; k < cc.childCount; k++)
            {
                var c = cc[k];
                if (c.resolvedStyle.display == DisplayStyle.None) continue;
                bottom = Mathf.Max(bottom, c.layout.yMax);
                end = Mathf.Max(end, c.layout.yMax + c.resolvedStyle.marginBottom);
            }
            _contentBottom = bottom;
            _contentEnd = end;
            // First as if nothing waited below: off the ink, an item from its first ink to its last.
            _all.Clear();
            _all.AddRange(_ink);
            _all.AddRange(_inkItems);
            float cut = Snap(_all, natural);
            float limit = natural - CueBand;
            if (bottom - offset - cut >= MinHidden && limit >= natural * 0.5f)
            {
                // Content waits below: whole items only, and the cue's band under them.
                _all.Clear();
                _all.AddRange(_ink);
                _all.AddRange(_boxes);
                float whole = Snap(_all, limit, natural);
                if (whole >= natural)
                {
                    // One item taller than half the view: it gives way, and the cut keeps off its ink.
                    _all.Clear();
                    _all.AddRange(_ink);
                    _all.AddRange(_inkItems);
                    whole = Snap(_all, limit, natural);
                }
                if (whole < natural) cut = whole;
            }
            _clip = cut;
            float margin = Mathf.Max(0f, natural - cut);
            if (Mathf.Abs(margin - _applied) >= 0.5f)
            {
                _applied = margin;
                vp.style.marginBottom = margin;
            }
            Pad(cc, cut, offset);
            Place(vp, natural, cut);
            ShowCue();
        }

        // Scrolled to its end, the view shows [max, max + cut] of the content; the end gets padding so max
        // lands on an item's edge (or between two lines of ink), never inside one. The height without the
        // pad comes from the children, not from the container's height less the pad last set: the scroll
        // view and its container report a geometry change in one pass, and the second call would read the
        // old height with the new pad (the same trap as the viewport's natural height) and undo it.
        private void Pad(VisualElement cc, float view, float offset)
        {
            if (float.IsNaN(_basePad)) _basePad = cc.resolvedStyle.paddingBottom;
            float height = _contentEnd + _basePad + cc.resolvedStyle.borderBottomWidth;
            float max = height - view;
            float pad = 0f;
            if (max > 0.5f && view > 0f)
            {
                float t = max;
                bool moved = true;
                while (moved)
                {
                    moved = false;
                    foreach (var s in _boxes) moved |= Past(s, offset, ref t);
                    foreach (var s in _ink) moved |= Past(s, offset, ref t);
                }
                pad = t - max;
                if (pad > view * 0.5f) pad = 0f;
            }
            if (Mathf.Abs(pad - _pad) < 0.5f) return;
            _pad = pad;
            cc.style.paddingBottom = _basePad + pad;
        }

        private static bool Past(Vector2 span, float offset, ref float t)
        {
            float a = span.x + offset, b = span.y + offset;
            if (a < t - 0.5f && b > t + 0.5f) { t = b; return true; }
            return false;
        }

        // Over the band the clip frees, in the parent's space (as RfScrollFade places itself).
        private void Place(VisualElement vp, float natural, float cut)
        {
            if (parent == null) return;
            var v = vp.worldBound;
            var pr = parent.worldBound;
            var ps = parent.resolvedStyle;
            style.left = v.xMin - pr.xMin - ps.borderLeftWidth;
            style.width = v.width;
            style.top = v.yMin + cut - pr.yMin - ps.borderTopWidth;
            style.height = Mathf.Max(0f, natural - cut);
        }

        private void ShowCue()
        {
            if (_scroll == null) return;
            MoreBelow = _contentBottom - _scroll.scrollOffset.y - _clip >= MinHidden;
            bool cue = MoreBelow && _applied >= CueBand - 0.5f;
            if (cue == CueShown) return;
            CueShown = cue;
            RfDom.Visible(this, cue);
        }

        /// <summary>
        /// The clip line for spans of ink (top, bottom) under a viewport <paramref name="natural"/> tall:
        /// the natural bottom, moved up to the top of any span it would cut, until it cuts none; never
        /// above half the viewport.
        /// </summary>
        public static float Snap(IReadOnlyList<Vector2> ink, float natural) => Snap(ink, natural, natural);

        /// <summary>As <see cref="Snap(IReadOnlyList{Vector2}, float)"/>, from <paramref name="from"/> (at or
        /// above the natural bottom); <paramref name="natural"/> when it would go above half the viewport.</summary>
        public static float Snap(IReadOnlyList<Vector2> ink, float from, float natural)
        {
            float y = from;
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

        /// <summary>Adds the ink under <paramref name="e"/> (relative to <paramref name="top"/>) and returns
        /// its extent (top, bottom); empty (x &gt;= y) when there is none.</summary>
        private Vector2 Collect(VisualElement e, float top)
        {
            var all = new Vector2(float.PositiveInfinity, float.NegativeInfinity);
            foreach (var c in e.hierarchy.Children())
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
                    if (y1 > y0)
                    {
                        var span = new Vector2(y0 - top, y1 - top);
                        _ink.Add(span);
                        all = Union(all, span);
                    }
                }
                var inner = Collect(c, top);
                if (inner.x >= inner.y) continue;
                all = Union(all, inner);
                if (!IsItem(c)) continue;
                _inkItems.Add(inner);
                var b = c.worldBound;
                _boxes.Add(new Vector2(b.yMin - top, b.yMax - top));
            }
            return all;
        }

        private static Vector2 Union(Vector2 a, Vector2 b) => new Vector2(Mathf.Min(a.x, b.x), Mathf.Max(a.y, b.y));

        private static bool IsItem(VisualElement c)
        {
            foreach (var i in Items) if (c.ClassListContains(i)) return true;
            return false;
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

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// Where a scroll view's viewport cuts its content, the cut never runs through ink, and what it hides
    /// is never hidden without a word: a line of text, a glyph, a picture or a control's frame is shown
    /// whole or not at all (never as the top half of its letters, a sliced "+ OPEN"), when content waits
    /// below a MORE cue (a down chevron on a small unframed plate: a hint, not a button) sits at the foot
    /// of the view, and once the view is scrolled a top band (an up chevron on a solid plate across the
    /// view) says content waits above.
    /// <list type="bullet">
    /// <item>Ink is a label with text, an RfIcon, an element with a background image, and the frame of a
    /// control (toggle, segmented control, icon button, field, tag, meter, slider, a button that is not
    /// tertiary). The walk follows the hierarchy, not the content containers: a list row's name and
    /// description sit beside its control's container and are ink too.</item>
    /// <item>While nothing waits below (less than <see cref="MinHidden"/> units hidden), the viewport's
    /// bottom edge moves up to the top of the first ink it would cut, and an item (a card, seat, list row,
    /// stepper, toast, error card, AR plate, or any plate: the lobby's strips) counts from its first ink to
    /// its last.</item>
    /// <item>While content waits below, an item is whole or out of view, plate and padding included (a
    /// seat cut 15 units short read as a sliced seat), and the clip line stays at least
    /// <see cref="CueBand"/> above the viewport's natural bottom: the MORE cue takes the foot of that band
    /// (8 above the natural bottom), centred on the content's ink, not on the viewport (a column wider
    /// than its cards put it 85 units off the card it signalled). The cue hides once the view is
    /// scrolled to its end.</item>
    /// <item>Scrolled at least <see cref="MinHidden"/>, the top band covers the view's top
    /// <see cref="TopBand"/> units (solid, so what scrolls under it is hidden, never shown cut).</item>
    /// <item>The end, of a list whose rest view hides content: the view runs from the band to its natural
    /// bottom (the clip line and the cue's band are let go once the scroll reaches the position that shows
    /// the content's end at that bottom), so it shows the most whole items that fit; the content's end takes
    /// just enough padding that its last scroll position puts an item's edge at most <see cref="CueBand"/>
    /// under the view's top: the band, up to 8 of air, then a whole item. The edge is an item's edge
    /// (names-2 at LARGEST cut an error card in half where the pad had snapped to a line of its text); only
    /// when the last item is taller than the view under the band is it cut, on a line of its ink. An end
    /// less than <see cref="MinHidden"/> away takes no band and no padding. A list whose rest view hides
    /// nothing (all of it in view, a few units of margin past it) takes no padding and scrolls no further
    /// than its last plate's foot: padded to an item's edge, its end had scrolled its whole first row, the
    /// selected mode, into blank space.</item>
    /// <item>It is worked out on layout (GeometryChangedEvent) for the view at rest, not on scroll: while
    /// the content moves the clip line stays where it is; only the cues, and the end's letting go of the
    /// clip, follow the scroll. It never moves the cut up by more than half the viewport: whole items give
    /// way to ink first, and then it cuts as the viewport does.</item>
    /// </list>
    /// Put it right after the ScrollView, in the same parent (it lays itself over the viewport's natural
    /// box and takes no picks). It works on one plate too (a mode's detail panel): the viewport's margin
    /// leaves the plate whole and the cues sit on it. Over running text on one plate (the licences),
    /// <see cref="RfScrollFade"/> is the cue instead.
    /// </summary>
    [UxmlElement]
    public partial class RfScrollClip : VisualElement
    {
        public const string UssClass = "rf-scrollclip";
        /// <summary>Less than this many units hidden below is not "more": padding, a margin, a rounding.</summary>
        public const float MinHidden = 16f;
        /// <summary>The band the MORE cue takes under the clip line: 8, its 40 plate, 8. Scrolled to the end,
        /// the first whole item starts this far under the view's top (the top band and 8).</summary>
        public const float CueBand = 56f;
        /// <summary>The solid top band shown while the view is scrolled: what passes under it is hidden.</summary>
        public const float TopBand = 48f;
        /// <summary>The MORE cue's plate.</summary>
        public const float CueWidth = 96f, CueHeight = 40f, CueAir = 8f;
        private static readonly string[] Frames =
        {
            "rf-toggle", "rf-seg", "rf-ibtn", "rf-field", "rf-tag", "rf-meter", "rf-slider",
            "rf-btn--primary", "rf-btn--secondary", "rf-btn--paper",
        };
        /// <summary>The classes that make an element an item: whole or out of view.</summary>
        public static readonly string[] Items =
        {
            "rf-mode", "rf-weapon", "rf-seat", "rf-lrow", "rf-stepper", "rf-toast", "rf-ecard", "rf-arplate", "rf-plate",
        };
        private readonly List<Vector2> _ink = new List<Vector2>();
        private readonly List<Vector2> _inkItems = new List<Vector2>();
        private readonly List<Vector2> _boxes = new List<Vector2>();
        private readonly List<Vector2> _all = new List<Vector2>();
        private readonly VisualElement _cue, _top;
        private ScrollView _scroll;
        private float _applied, _restMargin, _pad, _basePad = float.NaN, _contentBottom, _contentEnd, _natural, _maxEnd;
        private float _inkLeft, _inkRight;
        private bool _hides, _released;

        public RfScrollClip()
        {
            AddToClassList(UssClass);
            pickingMode = PickingMode.Ignore;
            // Laid over the viewport, never in the flow: without the v2 sheet (a panel themed elsewhere) a clip in
            // flow took the height it set from the view's natural height out of the view, and the two chased
            // each other (UI Toolkit's "layout update is struggling").
            style.position = Position.Absolute;
            style.marginLeft = 0f;
            style.marginRight = 0f;
            style.marginTop = 0f;
            style.marginBottom = 0f;
            _top = RfDom.El(this, "rf-scrollclip__top");
            _top.pickingMode = PickingMode.Ignore;
            RfDom.Icon(_top, "up", 0, "rf-ic-32 rf-scrollclip__icon").pickingMode = PickingMode.Ignore;
            _cue = RfDom.El(this, "rf-scrollclip__cue");
            _cue.pickingMode = PickingMode.Ignore;
            RfDom.Icon(_cue, "down", 0, "rf-ic-32 rf-scrollclip__icon").pickingMode = PickingMode.Ignore;
            RfDom.Show(_top, false);
            RfDom.Show(_cue, false);
            RegisterCallback<AttachToPanelEvent>(_ => Bind());
            RegisterCallback<DetachFromPanelEvent>(_ => Unbind());
        }

        /// <summary>How far the clip line sits above the viewport's natural bottom now, in panel units
        /// (0 once the end has let the clip go).</summary>
        public float Raised => _applied;

        /// <summary>True while at least <see cref="MinHidden"/> units of content wait below the clip line.</summary>
        public bool MoreBelow { get; private set; }

        /// <summary>True while the MORE cue is drawn.</summary>
        public bool CueShown { get; private set; }

        /// <summary>True while the top band is drawn (the view is scrolled at least <see cref="MinHidden"/>).</summary>
        public bool TopShown { get; private set; }

        /// <summary>True when the view at rest (scrolled 0) hides <see cref="MinHidden"/> or more of its content
        /// below the clip line: only then does the end take padding and let the clip go.</summary>
        public bool HidesAtRest => _hides;

        /// <summary>True while the scroll is at the end and the view runs to its natural bottom.</summary>
        public bool AtEnd => _released;

        /// <summary>The viewport's natural height (its box's), whatever the clip.</summary>
        public float Natural => _natural;

        /// <summary>The padding added at the content's end so its last scroll position starts on an item's edge.</summary>
        public float EndPad => _pad;

        /// <summary>The scroll view this clips (the nearest one before it in its parent).</summary>
        public ScrollView Scroll => _scroll;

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
            _restMargin = 0f;
            _pad = 0f;
            _basePad = float.NaN;
            _hides = _released = false;
            MoreBelow = CueShown = TopShown = false;
            RfDom.Show(_cue, false);
            RfDom.Show(_top, false);
        }

        private void OnGeometry(GeometryChangedEvent _) => Refresh();
        private void OnScrolled(float _) => ShowCue();

        /// <summary>Works out the clip line for the view at rest (off any ink it would cut, items whole and
        /// the cue's band kept while content waits below), pads the content's end, lets the clip go at the
        /// end, and places the cues.</summary>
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
            _natural = natural;
            var vb = vp.worldBound;
            // Spans in the content's own space: where they sit in the view at rest, whatever the scroll now
            // (the content container's own top, less its place in the viewport, is the view's top at rest).
            var cw = cc.worldBound;
            float top = float.IsNaN(cw.yMin) ? vb.yMin - _scroll.scrollOffset.y : cw.yMin - cc.layout.yMin;
            _ink.Clear();
            _inkItems.Clear();
            _boxes.Clear();
            _inkLeft = float.PositiveInfinity;
            _inkRight = float.NegativeInfinity;
            Collect(cc, top);
            // Content below: the lowest item's border box or ink, in the content's own space. A trailing margin
            // and the container's padding are not content, and neither is the foot of a wrap's own box, which
            // runs past its last row by that row's margins (modes at 1334 x 750 LARGE showed every card at rest
            // yet moved 13 at its end, the first row's top border under the view's top). The end, margin in, is
            // what the content's height is without the end padding this sets.
            float bottom = 0f, end = 0f, ink = float.NegativeInfinity;
            for (int k = 0; k < cc.childCount; k++)
            {
                var c = cc[k];
                if (c.resolvedStyle.display == DisplayStyle.None) continue;
                bottom = Mathf.Max(bottom, c.layout.yMax);
                end = Mathf.Max(end, c.layout.yMax + c.resolvedStyle.marginBottom);
            }
            foreach (var s in _ink) ink = Mathf.Max(ink, s.y);
            foreach (var s in _boxes) ink = Mathf.Max(ink, s.y);
            if (!float.IsNegativeInfinity(ink)) bottom = ink;
            _contentBottom = bottom;
            _contentEnd = end;
            // At rest, first as if nothing waited below: off the ink, an item from its first ink to its last.
            _all.Clear();
            _all.AddRange(_ink);
            _all.AddRange(_inkItems);
            float cut = Snap(_all, natural);
            float limit = natural - CueBand;
            if (bottom - cut >= MinHidden && limit >= natural * 0.5f)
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
            _hides = bottom - cut >= MinHidden;
            _restMargin = Mathf.Max(0f, natural - cut);
            Pad(cc, natural);
            Place(vb, natural);
            ShowCue();
        }

        // The end is seen in the whole view, the band to the natural bottom: [max, max + natural] of the
        // content. Only a list whose rest view hides content, at least MinHidden from its end, is padded: the
        // end gets padding so that an item's edge lands under the top band, at most 8 below it (none when the
        // first edge under the band is already that close). The height without the pad comes from the
        // children, not from the container's height less the pad last set: the scroll view and its container
        // report a geometry change in one pass, and the second call would read the old height with the new
        // pad (the same trap as the viewport's natural height) and undo it.
        private void Pad(VisualElement cc, float view)
        {
            if (float.IsNaN(_basePad)) _basePad = cc.resolvedStyle.paddingBottom;
            float height = _contentEnd + _basePad + cc.resolvedStyle.borderBottomWidth;
            float max = height - view;
            float pad = 0f;
            if (_hides && max >= MinHidden && view > CueBand)
            {
                // Every item whole or out of view: the edge, then on to where the next item or line starts
                // (the 8 of air under the band shows the gap between items, not the last units of the one
                // before, a card's bottom border). An item taller than the view below the band can only be
                // seen in part: it goes by whole when something follows it (names-2's sheet card at
                // LARGEST), and only as the last item is it cut, on a line of its ink.
                _all.Clear();
                _all.AddRange(_boxes);
                _all.AddRange(_ink);
                float t = Next(_all, Edge(_all, max + TopBand));
                if (!(t < _contentEnd - 0.5f))
                {
                    _all.Clear();
                    foreach (var s in _boxes) if (s.y - s.x <= view - CueBand + 0.5f) _all.Add(s);
                    _all.AddRange(_ink);
                    t = Next(_all, Edge(_all, max + TopBand));
                }
                if (t < _contentEnd - 0.5f) pad = Mathf.Max(0f, t - CueBand - max);
            }
            _maxEnd = max + pad;
            if (Mathf.Abs(pad - _pad) < 0.5f) return;
            _pad = pad;
            cc.style.paddingBottom = _basePad + pad;
        }

        // At rest and on the way down the clip line holds; once the scroll reaches the position that shows the
        // content's end at the view's natural bottom, the clip and the cue's band are let go (the scroll view
        // then clamps its offset to that position), so the end shows the most whole items that fit. Scrolled
        // back up, the clip returns. Only a list whose rest view hides content lets go: one that shows it all
        // keeps its rest view.
        private void Apply(float offset)
        {
            // A list that shows all of it at rest scrolls no further than its last plate's foot (under 16 units):
            // the rest is a trailing margin or padding, and a drag into it only took the first row out from under
            // the view's top.
            float cap = Mathf.Max(0f, _contentBottom - _natural);
            if (!_hides && offset > cap + 0.5f)
            {
                _scroll.scrollOffset = new Vector2(_scroll.scrollOffset.x, cap);
                return;
            }
            // The end as laid out too: the content's height snaps to the panel's pixels (1.44 units at 1334 x
            // 750), and the scroll clamps there, up to a pixel short of the end worked out from the children.
            _released = _hides && (offset >= _maxEnd - 0.5f
                                   || offset >= _scroll.contentContainer.layout.height - _natural - 0.5f);
            float margin = _released ? 0f : _restMargin;
            if (Mathf.Abs(margin - _applied) < 0.5f) return;
            _applied = margin;
            _scroll.contentViewport.style.marginBottom = margin;
        }

        /// <summary>The first content position at or after <paramref name="from"/> that no span crosses
        /// (spans in the content's own space).</summary>
        private static float Edge(List<Vector2> spans, float from)
        {
            float t = from;
            bool moved = true;
            while (moved)
            {
                moved = false;
                foreach (var s in spans)
                {
                    if (s.x < t - 0.5f && s.y > t + 0.5f) { t = s.y; moved = true; }
                }
            }
            return t;
        }

        /// <summary>Where the next span starts at or after <paramref name="t"/>; infinity if none does.</summary>
        private static float Next(List<Vector2> spans, float t)
        {
            float next = float.PositiveInfinity;
            foreach (var s in spans)
                if (s.x >= t - 0.5f && s.x < next) next = s.x;
            return next;
        }

        // Over the viewport's natural box, in the parent's space (as RfScrollFade places itself): the top
        // band across its top, the MORE cue at its foot, centred on the content's ink.
        private void Place(Rect v, float natural)
        {
            if (parent == null) return;
            var pr = parent.worldBound;
            var ps = parent.resolvedStyle;
            style.left = v.xMin - pr.xMin - ps.borderLeftWidth;
            style.width = v.width;
            style.top = v.yMin - pr.yMin - ps.borderTopWidth;
            style.height = natural;
            float centre = _inkRight > _inkLeft ? (_inkLeft + _inkRight) * 0.5f - v.xMin : v.width * 0.5f;
            float left = Mathf.Clamp(centre - CueWidth * 0.5f, 0f, Mathf.Max(0f, v.width - CueWidth));
            _cue.style.left = left;
            _cue.style.top = natural - CueAir - CueHeight;
        }

        private void ShowCue()
        {
            if (_scroll == null) return;
            Apply(_scroll.scrollOffset.y);
            float offset = _scroll.scrollOffset.y;
            MoreBelow = _contentBottom - offset - (_natural - _applied) >= MinHidden;
            bool cue = MoreBelow && _applied >= CueBand - 0.5f;
            bool top = offset >= MinHidden;
            if (cue != CueShown)
            {
                CueShown = cue;
                RfDom.Show(_cue, cue);
            }
            if (top != TopShown)
            {
                TopShown = top;
                RfDom.Show(_top, top);
            }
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
                        _inkLeft = Mathf.Min(_inkLeft, r.xMin);
                        _inkRight = Mathf.Max(_inkRight, r.xMax);
                    }
                }
                var inner = Collect(c, top);
                if (inner.x >= inner.y) continue;
                all = Union(all, inner);
                if (!IsItem(c)) continue;
                _inkItems.Add(inner);
                var b = c.worldBound;
                _boxes.Add(new Vector2(b.yMin - top, b.yMax - top));
                _inkLeft = Mathf.Min(_inkLeft, b.xMin);
                _inkRight = Mathf.Max(_inkRight, b.xMax);
            }
            return all;
        }

        private static Vector2 Union(Vector2 a, Vector2 b) => new Vector2(Mathf.Min(a.x, b.x), Mathf.Max(a.y, b.y));

        /// <summary>True for an element that is an item (<see cref="Items"/>): whole or out of view.</summary>
        public static bool IsItem(VisualElement c)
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

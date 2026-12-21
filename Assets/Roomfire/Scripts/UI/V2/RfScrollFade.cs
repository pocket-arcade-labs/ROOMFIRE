using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// The "there is more below" cue for a scroll view of running text on ONE plate (the licences): a
    /// 64-unit fade from clear to that plate's own colour, laid over the bottom of the scroll view's
    /// viewport. Its last <see cref="SolidShare"/> is the plate's colour outright, so the clip line itself
    /// never shows: a line of text it cuts dissolves into the plate instead of ending on a hard edge at
    /// half height. A plate that holds items (a mode's detail panel: steppers, list rows) takes
    /// <see cref="RfScrollClip"/> instead, so no item is left as a label without its control. It is drawn only
    /// while at least <see cref="MinHidden"/> units of content are hidden below (measured on the last
    /// item's border box, trailing margins and padding ignored), so a list that fits never shows it.
    /// <list type="bullet">
    /// <item>The colour is the custom property --rf-fade-color: the plate's colour, opaque (USS default
    /// the s1 plate's). A quad cannot mask, so it is never used over the camera or over a stack of
    /// separate plates (team columns, settings rows, mode cards): there the clipped item's own edge is
    /// the cue (DECISIONS 107), because a colour band over the room reads as a stray plate and turns
    /// the plates under it into gradients.</item>
    /// <item>It never covers the accent primary or any control: it takes no picks, and the gallery gate
    /// fails a fade drawn over accent.</item>
    /// <item>Scrolled to its end, the view's top edge lands between two lines of text, never through one:
    /// the content takes just enough padding at its end (<see cref="EndPad"/>, at most half the view)
    /// that its last scroll position starts on a line's edge (the licences at LARGEST showed the top
    /// half-line of a paragraph cut away). A label's lines are its height split into lines of the height
    /// it measures for one.</item>
    /// </list>
    /// Put it right after the ScrollView, in a parent that positions both (it places itself absolutely).
    /// </summary>
    [UxmlElement]
    public partial class RfScrollFade : VisualElement
    {
        public const string UssClass = "rf-scrollfade";
        /// <summary>Less than this many units hidden below is not "more": padding, a margin, a rounding.</summary>
        public const float MinHidden = 16f;
        /// <summary>The share of the fade, from its bottom, drawn in the plate's colour outright (16 of 64 units).</summary>
        public const float SolidShare = 0.25f;
        private static readonly CustomStyleProperty<Color> FadeColor = new CustomStyleProperty<Color>("--rf-fade-color");
        private static readonly ushort[] Indices = { 0, 1, 2, 2, 3, 0, 3, 2, 4, 4, 5, 3 };
        private readonly Vertex[] _quad = new Vertex[6];
        private Color _color = new Color(17f / 255f, 18f / 255f, 20f / 255f, 1f);
        private readonly List<Vector2> _lines = new List<Vector2>();
        private ScrollView _scroll;
        private float _pad, _basePad = float.NaN;

        public RfScrollFade()
        {
            AddToClassList(UssClass);
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            RegisterCallback<CustomStyleResolvedEvent>(e =>
            {
                if (e.customStyle.TryGetValue(FadeColor, out var c) && c != _color) { _color = c; MarkDirtyRepaint(); }
            });
            RegisterCallback<AttachToPanelEvent>(_ => Bind());
            RegisterCallback<DetachFromPanelEvent>(_ => Unbind());
        }

        /// <summary>True while the scroll view hides at least <see cref="MinHidden"/> units of content below its viewport.</summary>
        public bool MoreBelow { get; private set; }

        /// <summary>How much content the scroll view hides below its viewport now, in panel units.</summary>
        public float HiddenBelow { get; private set; }

        /// <summary>The padding added at the content's end so its last scroll position starts between two lines.</summary>
        public float EndPad => _pad;

        private void Bind()
        {
            Unbind();
            if (parent == null) return;
            int at = parent.IndexOf(this);
            for (int k = at - 1; k >= 0 && _scroll == null; k--) _scroll = parent[k] as ScrollView;
            if (_scroll == null) _scroll = parent.Q<ScrollView>();
            if (_scroll == null) { RfDom.Visible(this, false); return; }
            _scroll.verticalScroller.valueChanged += OnScrolled;
            _scroll.RegisterCallback<GeometryChangedEvent>(OnGeometry);
            _scroll.contentContainer.RegisterCallback<GeometryChangedEvent>(OnGeometry);
            Refresh();
        }

        private void Unbind()
        {
            if (_scroll == null) return;
            _scroll.verticalScroller.valueChanged -= OnScrolled;
            _scroll.UnregisterCallback<GeometryChangedEvent>(OnGeometry);
            _scroll.contentContainer.UnregisterCallback<GeometryChangedEvent>(OnGeometry);
            _scroll.contentContainer.style.paddingBottom = StyleKeyword.Null;
            _scroll = null;
            _pad = 0f;
            _basePad = float.NaN;
        }

        private void OnScrolled(float _) => Refresh();

        private void OnGeometry(GeometryChangedEvent _)
        {
            Pad();
            Refresh();
        }

        // Scrolled to its end, the view shows [max, max + view] of the content; the end gets padding so max
        // lands between two lines. The height without the pad comes from the children, not from the
        // container less the pad last set: the scroll view and its container report a geometry change in
        // one pass, and the second call would read the old height with the new pad (as in RfScrollClip).
        private void Pad()
        {
            if (_scroll == null) return;
            var cc = _scroll.contentContainer;
            float view = _scroll.contentViewport.layout.height;
            if (float.IsNaN(view) || view <= 0f) return;
            if (float.IsNaN(_basePad)) _basePad = cc.resolvedStyle.paddingBottom;
            float end = 0f;
            for (int k = 0; k < cc.childCount; k++)
            {
                var c = cc[k];
                if (c.resolvedStyle.display == DisplayStyle.None) continue;
                end = Mathf.Max(end, c.layout.yMax + c.resolvedStyle.marginBottom);
            }
            float max = end + _basePad + cc.resolvedStyle.borderBottomWidth - view;
            float pad = 0f;
            if (max > 0.5f)
            {
                _lines.Clear();
                Lines(cc, cc.worldBound.yMin);
                float t = max;
                bool moved = true;
                while (moved)
                {
                    moved = false;
                    foreach (var s in _lines)
                    {
                        if (s.x < t - 0.5f && s.y > t + 0.5f) { t = s.y; moved = true; }
                    }
                }
                pad = t - max;
                if (pad > view * 0.5f) pad = 0f;
            }
            if (Mathf.Abs(pad - _pad) < 0.5f) return;
            _pad = pad;
            cc.style.paddingBottom = _basePad + pad;
        }

        /// <summary>The lines of text under <paramref name="e"/>, in the content's space (from
        /// <paramref name="top"/>): each label's text box split into lines of the height it measures for one.</summary>
        private void Lines(VisualElement e, float top)
        {
            foreach (var c in e.hierarchy.Children())
            {
                var st = c.resolvedStyle;
                if (st.display == DisplayStyle.None || st.visibility == Visibility.Hidden) continue;
                if (c is TextElement te)
                {
                    if (string.IsNullOrEmpty(te.text)) continue;
                    var r = te.worldBound;
                    float y0 = r.yMin + st.paddingTop + st.borderTopWidth - top;
                    float y1 = r.yMax - st.paddingBottom - st.borderBottomWidth - top;
                    if (y1 <= y0) continue;
                    float one = te.MeasureTextSize("Hg", 0f, MeasureMode.Undefined, 0f, MeasureMode.Undefined).y;
                    int n = one > 1f && !float.IsNaN(one) ? Mathf.Max(1, Mathf.RoundToInt((y1 - y0) / one)) : 1;
                    float h = (y1 - y0) / n;
                    for (int k = 0; k < n; k++) _lines.Add(new Vector2(y0 + k * h, y0 + (k + 1) * h));
                    continue;
                }
                Lines(c, top);
            }
        }

        /// <summary>Content below the viewport: the last item's border box (its margin and the container's padding are not content).</summary>
        public static float Hidden(ScrollView scroll)
        {
            var cc = scroll.contentContainer;
            float bottom = 0f;
            for (int k = 0; k < cc.childCount; k++)
            {
                var c = cc[k];
                if (c.resolvedStyle.display == DisplayStyle.None) continue;
                bottom = Mathf.Max(bottom, c.layout.yMax);
            }
            return bottom - scroll.scrollOffset.y - scroll.contentViewport.layout.height;
        }

        private void Refresh()
        {
            if (_scroll == null || parent == null) return;
            HiddenBelow = Hidden(_scroll);
            MoreBelow = HiddenBelow >= MinHidden;
            RfDom.Visible(this, MoreBelow);
            if (!MoreBelow) return;
            // Over the viewport, ending on its bottom edge (the clip line), not on the plate's outer edge.
            var vp = _scroll.contentViewport.worldBound;
            var pr = parent.worldBound;
            var ps = parent.resolvedStyle;
            float h = resolvedStyle.height > 0f ? resolvedStyle.height : 64f;
            style.left = vp.xMin - pr.xMin - ps.borderLeftWidth;
            style.width = vp.width;
            style.top = vp.yMax - h - pr.yMin - ps.borderTopWidth;
            style.bottom = StyleKeyword.Auto;
            style.right = StyleKeyword.Auto;
        }

        private void Draw(MeshGenerationContext mgc)
        {
            var r = contentRect;
            if (r.width <= 0f || r.height <= 0f) return;
            var clear = new Color(_color.r, _color.g, _color.b, 0f);
            // A ramp from clear to the plate's colour, then the plate's colour down to the clip line.
            float solid = r.yMax - r.height * SolidShare;
            _quad[0] = new Vertex { position = new Vector3(r.xMin, r.yMin, Vertex.nearZ), tint = clear };
            _quad[1] = new Vertex { position = new Vector3(r.xMax, r.yMin, Vertex.nearZ), tint = clear };
            _quad[2] = new Vertex { position = new Vector3(r.xMax, solid, Vertex.nearZ), tint = _color };
            _quad[3] = new Vertex { position = new Vector3(r.xMin, solid, Vertex.nearZ), tint = _color };
            _quad[4] = new Vertex { position = new Vector3(r.xMax, r.yMax, Vertex.nearZ), tint = _color };
            _quad[5] = new Vertex { position = new Vector3(r.xMin, r.yMax, Vertex.nearZ), tint = _color };
            var mesh = mgc.Allocate(6, 12);
            mesh.SetAllVertices(_quad);
            mesh.SetAllIndices(Indices);
        }
    }
}

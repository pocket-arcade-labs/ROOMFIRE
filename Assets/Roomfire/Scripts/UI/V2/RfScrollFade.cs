using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// The "there is more below" cue for a scroll view that sits on ONE plate (the mode detail panel,
    /// the licences): a 64-unit fade from clear to that plate's own colour, laid over the bottom of the
    /// scroll view's viewport so it reaches the plate colour exactly at the clip line. It is drawn only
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
    /// </list>
    /// Put it right after the ScrollView, in a parent that positions both (it places itself absolutely).
    /// </summary>
    [UxmlElement]
    public partial class RfScrollFade : VisualElement
    {
        public const string UssClass = "rf-scrollfade";
        /// <summary>Less than this many units hidden below is not "more": padding, a margin, a rounding.</summary>
        public const float MinHidden = 16f;
        private static readonly CustomStyleProperty<Color> FadeColor = new CustomStyleProperty<Color>("--rf-fade-color");
        private static readonly ushort[] Indices = { 0, 1, 2, 2, 3, 0 };
        private readonly Vertex[] _quad = new Vertex[4];
        private Color _color = new Color(17f / 255f, 18f / 255f, 20f / 255f, 1f);
        private ScrollView _scroll;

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
            _scroll = null;
        }

        private void OnScrolled(float _) => Refresh();
        private void OnGeometry(GeometryChangedEvent _) => Refresh();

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
            _quad[0] = new Vertex { position = new Vector3(r.xMin, r.yMin, Vertex.nearZ), tint = clear };
            _quad[1] = new Vertex { position = new Vector3(r.xMax, r.yMin, Vertex.nearZ), tint = clear };
            _quad[2] = new Vertex { position = new Vector3(r.xMax, r.yMax, Vertex.nearZ), tint = _color };
            _quad[3] = new Vertex { position = new Vector3(r.xMin, r.yMax, Vertex.nearZ), tint = _color };
            var mesh = mgc.Allocate(4, 6);
            mesh.SetAllVertices(_quad);
            mesh.SetAllIndices(Indices);
        }
    }
}

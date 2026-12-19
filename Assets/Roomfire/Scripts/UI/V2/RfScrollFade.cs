using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// The "there is more below" cue for a scroll view: a 64-unit fade from clear to the plate colour
    /// over the bottom of the viewport, shown only while the content runs past the bottom edge. Many
    /// lists only scroll at LARGE and LARGEST text (settings, the mode sheet, the lobby's team columns);
    /// without a cue a list cut exactly at a row boundary looks complete. Put it right after the
    /// ScrollView, in a parent that positions both (it is absolute, bottom 0). The colour is the custom
    /// property --rf-fade-color (default the s1 plate); it takes no picks.
    /// </summary>
    [UxmlElement]
    public partial class RfScrollFade : VisualElement
    {
        public const string UssClass = "rf-scrollfade";
        private static readonly CustomStyleProperty<Color> FadeColor = new CustomStyleProperty<Color>("--rf-fade-color");
        private static readonly ushort[] Indices = { 0, 1, 2, 2, 3, 0 };
        private readonly Vertex[] _quad = new Vertex[4];
        private Color _color = new Color(17f / 255f, 18f / 255f, 20f / 255f, 0.86f);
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

        /// <summary>True while the scroll view has content below its bottom edge.</summary>
        public bool MoreBelow { get; private set; }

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

        private void Refresh()
        {
            if (_scroll == null) return;
            float content = _scroll.contentContainer.layout.height;
            float view = _scroll.contentViewport.layout.height;
            float offset = _scroll.scrollOffset.y;
            MoreBelow = content - view - offset > 1f;
            RfDom.Visible(this, MoreBelow);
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

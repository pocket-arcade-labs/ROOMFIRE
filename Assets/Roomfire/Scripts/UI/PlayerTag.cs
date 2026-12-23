using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI
{
    /// <summary>
    /// One friend-or-foe plate (<see cref="FoeTags"/>): an ally is a downward chevron in the ally
    /// colour with the player's name above it, an enemy a diamond in the enemy colour (name only
    /// briefly after a confirmed hit). Both shapes carry a dark outline so they read over live video.
    /// The element is a fixed box whose bottom centre is the anchor: <see cref="PlayerTagLayer"/>
    /// moves it with translate and fades it with opacity, so placing it each frame costs no layout,
    /// and the shape is redrawn only when its side or whole-unit size changes. Colours come from the
    /// USS custom properties <c>--rf-tag-ally</c> and <c>--rf-tag-enemy</c> (the colour tokens).
    /// </summary>
    public sealed class PlayerTag : VisualElement
    {
        /// <summary>Box width and height in panel units; the shape never exceeds <see cref="FoeTags.ShapeMax"/>.</summary>
        public const float Box = 80f;
        /// <summary>Gap between the top of the shape and the bottom of the name.</summary>
        private const float NameGap = 6f;
        /// <summary>Name width in panel units: room for the 16-character name limit at body size.</summary>
        private const float NameWidth = 420f;
        /// <summary>Chevron height and arm thickness, as fractions of the shape size.</summary>
        private const float ChevronHeight = 0.62f, ChevronThickness = 0.3f;
        /// <summary>Diamond width as a fraction of its height.</summary>
        private const float DiamondWidth = 0.78f;
        /// <summary>Outline stroke width; half of it shows outside the fill.</summary>
        private const float OutlineWidth = 6f;
        /// <summary>Position (panel units) and opacity changes smaller than these are not reapplied.</summary>
        private const float MoveEpsilon = 0.1f, OpacityEpsilon = 0.004f;

        private static readonly CustomStyleProperty<Color> AllyProperty = new CustomStyleProperty<Color>("--rf-tag-ally");
        private static readonly CustomStyleProperty<Color> EnemyProperty = new CustomStyleProperty<Color>("--rf-tag-enemy");
        private static readonly Color Outline = new Color(0.055f, 0.059f, 0.063f, 0.95f); // as .8 in sRGB (DECISIONS 153)

        private readonly Label _name;
        private Color _ally = new Color32(76, 145, 224, 255);
        private Color _enemy = new Color32(233, 212, 74, 255);
        private Allegiance _side;
        private float _size;
        private string _shownName;
        private bool _nameShown = true;
        private bool _visible;
        private Vector2 _shownAt;
        private float _shownOpacity = -1f;

        /// <summary>Smoothed world anchor (pose jitter only), and whether it was tracked last frame.</summary>
        internal Vector3 World;
        internal bool Placed;
        /// <summary>Opacity from the crosshair fade, stepped each frame.</summary>
        internal float Alpha;

        public PlayerTag()
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList("rf-tag");
            style.position = Position.Absolute;
            style.left = 0f;
            style.top = 0f;
            style.width = Box;
            style.height = Box;
            style.marginLeft = -Box * 0.5f;
            style.marginTop = -Box;
            style.visibility = Visibility.Hidden;
            generateVisualContent += Draw;
            RegisterCallback<CustomStyleResolvedEvent>(OnStyleResolved);

            _name = new Label();
            _name.pickingMode = PickingMode.Ignore;
            _name.AddToClassList("rf-tag__name");
            _name.AddToClassList("rf-glyph");
            // Centred over the box and standing on its bottom edge; Set lifts it over the shape.
            _name.style.position = Position.Absolute;
            _name.style.width = NameWidth;
            _name.style.left = (Box - NameWidth) * 0.5f;
            _name.style.bottom = 0f;
            Add(_name);
            SetNameShown(false);
        }

        private void OnStyleResolved(CustomStyleResolvedEvent e)
        {
            if (e.customStyle.TryGetValue(AllyProperty, out var ally)) _ally = ally;
            if (e.customStyle.TryGetValue(EnemyProperty, out var enemy)) _enemy = enemy;
            MarkDirtyRepaint();
        }

        /// <summary>Side, shape size (panel units) and name; each is applied only when it changes.</summary>
        internal void Set(Allegiance side, float size, string name, bool showName)
        {
            size = Mathf.Round(size);
            if (side != _side || size != _size)
            {
                _side = side;
                _size = size;
                _name.style.translate = new Translate(0f, -(Height(side, size) + NameGap));
                MarkDirtyRepaint();
            }
            if (showName && !ReferenceEquals(name, _shownName))
            {
                _shownName = name;
                _name.text = name;
            }
            SetNameShown(showName);
        }

        /// <summary>
        /// Shows the plate with its anchor at <paramref name="at"/> (layer space) and
        /// <paramref name="opacity"/>, or hides it. Styles are written only when they change, so a
        /// still plate costs no style update or repaint.
        /// </summary>
        internal void Show(bool on, Vector2 at, float opacity)
        {
            if (on != _visible)
            {
                _visible = on;
                style.visibility = on ? Visibility.Visible : Visibility.Hidden;
            }
            if (!on) return;
            if (Mathf.Abs(at.x - _shownAt.x) > MoveEpsilon || Mathf.Abs(at.y - _shownAt.y) > MoveEpsilon)
            {
                _shownAt = at;
                style.translate = new Translate(at.x, at.y);
            }
            if (Mathf.Abs(opacity - _shownOpacity) > OpacityEpsilon || (opacity >= 1f && _shownOpacity < 1f))
            {
                _shownOpacity = opacity;
                style.opacity = opacity;
            }
        }

        /// <summary>Hides the plate.</summary>
        internal void Hide() => Show(false, default, 0f);

        private void SetNameShown(bool on)
        {
            if (on == _nameShown) return;
            _nameShown = on;
            _name.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private static float Height(Allegiance side, float size) => side == Allegiance.Ally ? size * ChevronHeight : size;

        private void Draw(MeshGenerationContext ctx)
        {
            if (_size <= 0f || _side == Allegiance.Neutral) return;
            var r = contentRect;
            var tip = new Vector2(r.x + r.width * 0.5f, r.yMax);
            var p = ctx.painter2D;
            p.lineJoin = LineJoin.Miter;
            for (int pass = 0; pass < 2; pass++)
            {
                if (_side == Allegiance.Ally) Chevron(p, tip, _size);
                else Diamond(p, tip, _size);
                if (pass == 0)
                {
                    p.lineWidth = OutlineWidth;
                    p.strokeColor = Outline;
                    p.Stroke();
                }
                else
                {
                    p.fillColor = _side == Allegiance.Ally ? _ally : _enemy;
                    p.Fill();
                }
            }
        }

        /// <summary>A downward chevron with its point on <paramref name="tip"/>.</summary>
        private static void Chevron(Painter2D p, Vector2 tip, float s)
        {
            float h = s * ChevronHeight, t = s * ChevronThickness, w = s * 0.5f;
            p.BeginPath();
            p.MoveTo(tip);
            p.LineTo(tip + new Vector2(w, -h + t));
            p.LineTo(tip + new Vector2(w, -h));
            p.LineTo(tip + new Vector2(0f, -t));
            p.LineTo(tip + new Vector2(-w, -h));
            p.LineTo(tip + new Vector2(-w, -h + t));
            p.ClosePath();
        }

        /// <summary>A diamond standing on <paramref name="tip"/>.</summary>
        private static void Diamond(Painter2D p, Vector2 tip, float s)
        {
            float w = s * DiamondWidth * 0.5f;
            p.BeginPath();
            p.MoveTo(tip);
            p.LineTo(tip + new Vector2(w, -s * 0.5f));
            p.LineTo(tip + new Vector2(0f, -s));
            p.LineTo(tip + new Vector2(-w, -s * 0.5f));
            p.ClosePath();
        }
    }

    /// <summary>
    /// Full-screen layer of pooled <see cref="PlayerTag"/> plates, one per player number. Each frame
    /// the owner calls <see cref="Begin"/>, <see cref="Place"/> for every player that should carry a
    /// plate, then <see cref="End"/>, which smooths, projects, sizes and fades them; a plate not
    /// placed this frame, behind the camera or off screen is hidden (damage arcs cover direction).
    /// Smoothing works on the world anchor, against the remote pose's jitter only; projection
    /// uses the current camera every frame, so the plate stays on the person while the viewer
    /// turns. No per-frame allocations.
    /// </summary>
    [UxmlElement]
    public partial class PlayerTagLayer : VisualElement
    {
        /// <summary>Plates in the pool; player numbers run 0 to this minus one.</summary>
        public const int Capacity = 8;
        /// <summary>Nearest camera depth (metres) a plate is drawn at.</summary>
        private const float NearDepth = 0.3f;

        private readonly PlayerTag[] _tags = new PlayerTag[Capacity];
        private readonly bool[] _placed = new bool[Capacity];
        private readonly Vector3[] _head = new Vector3[Capacity];
        private readonly Vector3[] _bottom = new Vector3[Capacity];
        private readonly Allegiance[] _side = new Allegiance[Capacity];
        private readonly string[] _name = new string[Capacity];
        private readonly bool[] _showName = new bool[Capacity];

        public PlayerTagLayer()
        {
            pickingMode = PickingMode.Ignore;
            for (int i = 0; i < Capacity; i++)
            {
                _tags[i] = new PlayerTag();
                Add(_tags[i]);
            }
        }

        /// <summary>Starts a frame: every plate is unplaced until <see cref="Place"/> names it.</summary>
        public void Begin()
        {
            for (int i = 0; i < Capacity; i++) _placed[i] = false;
        }

        /// <summary>
        /// Puts player <paramref name="id"/>'s plate over <paramref name="headTop"/> (world), with the
        /// body axis running down to <paramref name="bodyBottom"/> for the crosshair fade.
        /// </summary>
        public void Place(int id, Vector3 headTop, Vector3 bodyBottom, Allegiance side, string name, bool showName)
        {
            if (id < 0 || id >= Capacity || side == Allegiance.Neutral) return;
            _placed[id] = true;
            _head[id] = headTop;
            _bottom[id] = bodyBottom;
            _side[id] = side;
            _name[id] = name;
            _showName[id] = showName;
        }

        /// <summary>Projects the placed plates through <paramref name="camera"/> and hides the rest.</summary>
        public void End(Camera camera, float dt)
        {
            var root = panel?.visualTree;
            float w = root != null ? root.layout.width : 0f, h = root != null ? root.layout.height : 0f;
            bool ready = camera != null && w > 1f && h > 1f && !float.IsNaN(w) && !float.IsNaN(h);
            var view = ready ? camera.transform : null;
            // AR drives the camera through its projection matrix; the field of view property can be stale.
            float yScale = ready ? camera.projectionMatrix.m11 : 0f;

            for (int i = 0; i < Capacity; i++)
            {
                var tag = _tags[i];
                if (!_placed[i] || !ready)
                {
                    tag.Placed = false;
                    tag.Hide();
                }
                else if (!Project(camera, view, i, w, h, yScale, dt, tag))
                {
                    // Tracked but behind the camera or off screen: it fades back in when it returns.
                    tag.Alpha = 0f;
                    tag.Hide();
                }
            }
        }

        /// <summary>Hides every plate (leaving the match screen).</summary>
        public void HideAll()
        {
            for (int i = 0; i < Capacity; i++)
            {
                _placed[i] = false;
                _tags[i].Placed = false;
                _tags[i].Hide();
            }
        }

        /// <summary>
        /// Smooths plate <paramref name="i"/>'s world anchor, then projects it through the current
        /// camera; false when the anchor is behind the camera or off screen.
        /// </summary>
        private bool Project(Camera camera, Transform view, int i, float w, float h, float yScale, float dt, PlayerTag tag)
        {
            var target = _head[i] + Vector3.up * FoeTags.HeadOffset;
            if (!tag.Placed)
            {
                // First frame tracked: start where the player is and fade in from nothing.
                tag.World = target;
                tag.Alpha = 0f;
            }
            else if (FoeTags.Snaps(target.x - tag.World.x, target.y - tag.World.y, target.z - tag.World.z))
            {
                tag.World = target;
            }
            else
            {
                tag.World.x = FoeTags.SmoothToward(tag.World.x, target.x, dt);
                tag.World.y = FoeTags.SmoothToward(tag.World.y, target.y, dt);
                tag.World.z = FoeTags.SmoothToward(tag.World.z, target.z, dt);
            }
            tag.Placed = true;

            var vp = camera.WorldToViewportPoint(tag.World);
            if (vp.z < NearDepth || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) return false;
            // Viewport (origin bottom-left) to panel space (origin top-left), then into this layer.
            var at = this.WorldToLocal(new Vector2(vp.x * w, (1f - vp.y) * h));

            // Crosshair fade: the ray is the camera's +z; the body axis in camera space.
            var a = view.InverseTransformPoint(_bottom[i]);
            var b = view.InverseTransformPoint(_head[i]);
            float aim = FoeTags.AimDistance(a.x, a.y, b.x, b.y);
            if (a.z <= 0f && b.z <= 0f) aim = float.PositiveInfinity;
            tag.Alpha = FoeTags.StepAlpha(tag.Alpha, FoeTags.AimAlpha(aim), dt);

            tag.Set(_side[i], FoeTags.ShapeSize(FoeTags.UnitsPerMeter(h, yScale, vp.z)), _name[i], _showName[i]);
            tag.Show(tag.Alpha > 0.01f, at, tag.Alpha);
            return true;
        }
    }
}

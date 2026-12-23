using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI
{
    /// <summary>
    /// Which way to turn for what the camera does not show (<see cref="WayMark"/>): a chevron with a dark
    /// under-stroke for each, bigger and stronger the nearer it is, in the danger colour once it is about to strike.
    /// Every frame: <see cref="Begin"/>, <see cref="Point"/> for each thing, <see cref="End"/>. A thing in the
    /// picture has no mark, and one that is not pointed at again loses it. A fixed pool of slots; repaints only
    /// while something shows. Lay it over the whole safe area and give it the insets, as <see cref="DamageArcs"/>.
    /// Colours come from <c>--rf-way</c> and <c>--rf-way-strikes</c>.
    /// </summary>
    [UxmlElement]
    public partial class WayMarks : VisualElement
    {
        /// <summary>Marks at once: more drones than this are never alive (PveRun.MaxAlive), and a few holes may be opening.</summary>
        public const int Capacity = 16;
        /// <summary>In panel units: from the tip back to the ends of the chevron's arms, half its width, its stroke, the dark round it.</summary>
        private const float Depth = 20f, HalfWidth = 28f, Stroke = 10f, UnderStroke = 6f;
        private const float Biggest = 1.4f, Faintest = 0.6f;

        private static readonly CustomStyleProperty<Color> WayProperty = new CustomStyleProperty<Color>("--rf-way");
        private static readonly CustomStyleProperty<Color> StrikesProperty = new CustomStyleProperty<Color>("--rf-way-strikes");
        private static readonly Color Shadow = new Color(0.055f, 0.059f, 0.063f, 0.87f); // as DamageArcs

        private readonly int[] _key = new int[Capacity];
        private readonly bool[] _away = new bool[Capacity];
        private readonly float[] _turn = new float[Capacity];
        private readonly float[] _angle = new float[Capacity];
        private readonly float[] _near = new float[Capacity];
        private readonly float[] _shown = new float[Capacity];
        private Color _color = new Color32(242, 242, 240, 255), _strikes = new Color32(214, 64, 52, 255);
        private float _left, _top, _right, _bottom;
        private Vector3 _eye;
        private float _headingX, _headingZ, _looksUp, _lean;
        private Camera _camera;
        private bool _drawn;

        /// <summary>At least one mark is on the screen.</summary>
        public bool Shows => _drawn;

        public WayMarks()
        {
            pickingMode = PickingMode.Ignore;
            for (int i = 0; i < Capacity; i++) _key[i] = -1;
            generateVisualContent += Draw;
            RegisterCallback<CustomStyleResolvedEvent>(OnStyleResolved);
        }

        private void OnStyleResolved(CustomStyleResolvedEvent e)
        {
            if (e.customStyle.TryGetValue(WayProperty, out var c)) _color = c;
            if (e.customStyle.TryGetValue(StrikesProperty, out c)) _strikes = c;
            MarkDirtyRepaint();
        }

        /// <summary>Safe-area insets in panel units, measured from each screen edge.</summary>
        public void SetInsets(float left, float top, float right, float bottom)
        {
            _left = left; _top = top; _right = right; _bottom = bottom;
            MarkDirtyRepaint();
        }

        /// <summary>A new frame, seen by <paramref name="camera"/>.</summary>
        public void Begin(Camera camera)
        {
            for (int i = 0; i < Capacity; i++) _away[i] = false;
            _camera = camera;
            if (camera == null) return;
            var t = camera.transform;
            _eye = t.position;
            Vector3 ahead = t.forward, top = t.up;
            // The way the player faces, also with the phone pointed at the floor: there its top edge says it.
            float flat = Mathf.Sqrt(ahead.x * ahead.x + ahead.z * ahead.z);
            _headingX = ahead.x * flat - top.x * ahead.y;
            _headingZ = ahead.z * flat - top.z * ahead.y;
            _looksUp = WayMark.Height(flat, ahead.y);
            _lean = Mathf.Atan2(-t.right.y, top.y) * Mathf.Rad2Deg;
        }

        /// <summary>
        /// Something at <paramref name="at"/> (world), <paramref name="nearness"/> 0 to 1; <paramref name="key"/>
        /// (0 or more) stays the same for the same thing.
        /// </summary>
        public void Point(int key, Vector3 at, float nearness)
        {
            if (_camera == null) return;
            int slot = -1;
            for (int i = 0; i < Capacity; i++)
            {
                if (_key[i] == key) { slot = i; break; }
                if (_key[i] < 0 && slot < 0) slot = i;
            }
            if (slot < 0) return;
            Vector3 seen = _camera.WorldToViewportPoint(at);
            bool away = seen.z <= 0f || seen.x <= 0f || seen.x >= 1f || seen.y <= 0f || seen.y >= 1f;
            if (_key[slot] != key)
            {
                if (!away) return;
                _key[slot] = key;
                _turn[slot] = _shown[slot] = 0f;
            }
            _away[slot] = away;
            if (!away) return; // it goes from where it stood
            _near[slot] = nearness;
            Vector3 to = at - _eye;
            _turn[slot] = WayMark.Turn(_headingX, _headingZ, to.x, to.z, _turn[slot]);
            _angle[slot] = WayMark.Angle(_turn[slot], WayMark.Height(Mathf.Sqrt(to.x * to.x + to.z * to.z), to.y) - _looksUp, _lean);
        }

        /// <summary>All things have been pointed at: the marks come and go over <paramref name="dt"/> seconds.</summary>
        public void End(float dt)
        {
            bool any = false;
            for (int i = 0; i < Capacity; i++)
            {
                if (_key[i] < 0) continue;
                _shown[i] = _away[i] ? Mathf.Min(1f, _shown[i] + dt / WayMark.InSeconds) : Mathf.Max(0f, _shown[i] - dt / WayMark.OutSeconds);
                if (_shown[i] > 0f) any = true;
                else if (!_away[i]) _key[i] = -1;
            }
            if (!any && !_drawn) return;
            _drawn = any;
            MarkDirtyRepaint();
        }

        /// <summary>No mark at all, at once (screen change).</summary>
        public void Clear()
        {
            for (int i = 0; i < Capacity; i++) { _key[i] = -1; _shown[i] = 0f; }
            if (!_drawn) return;
            _drawn = false;
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext ctx)
        {
            if (!_drawn) return;
            var p = ctx.painter2D;
            var r = contentRect;
            // The oval is of the whole screen, whose middle the crosshair is in.
            float width = r.width + _left + _right, height = r.height + _top + _bottom;
            var centre = r.center + new Vector2((_right - _left) * 0.5f, (_bottom - _top) * 0.5f);
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < Capacity; i++)
                {
                    if (_key[i] < 0 || _shown[i] <= 0f) continue;
                    float a = _angle[i] * Mathf.Deg2Rad, near = _near[i];
                    var way = new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
                    var side = new Vector2(-way.y, way.x);
                    float size = Mathf.Lerp(1f, Biggest, near), alpha = _shown[i] * Mathf.Lerp(Faintest, 1f, near);
                    Vector2 tip = centre + new Vector2(way.x * width * WayMark.OvalX, way.y * height * WayMark.OvalY);
                    Vector2 back = tip - way * (Depth * size);
                    var c = pass == 0 ? Shadow : near >= WayMark.Strikes ? _strikes : _color;
                    p.strokeColor = new Color(c.r, c.g, c.b, c.a * alpha);
                    p.lineWidth = (pass == 0 ? Stroke + UnderStroke : Stroke) * size;
                    p.BeginPath();
                    p.MoveTo(back + side * (HalfWidth * size));
                    p.LineTo(tip);
                    p.LineTo(back - side * (HalfWidth * size));
                    p.Stroke();
                }
            }
        }
    }
}

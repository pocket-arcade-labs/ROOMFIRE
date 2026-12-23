using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI
{
    /// <summary>
    /// Damage direction (<see cref="DamageFeedback"/>): an arc <see cref="DamageFeedback.ArcRadius"/>
    /// units from the crosshair pointing at the source, thicker for bigger hits, held then faded by
    /// one second, each with a dark under-stroke; and a brief flash round the screen edge. Arcs follow
    /// the source as the player turns (the owner can keep moving it with <see cref="SetSource"/>).
    /// A fixed pool of slots, reused oldest-first; repaints only while something shows. Lay it over
    /// the whole safe area and give it the insets (<see cref="SetInsets"/>) so the arcs centre on the
    /// screen centre and the flash reaches the screen edges. Colour comes from the USS custom
    /// property <c>--rf-damage</c> (the danger token).
    /// </summary>
    [UxmlElement]
    public partial class DamageArcs : VisualElement
    {
        /// <summary>Arcs on screen at once.</summary>
        public const int Capacity = 6;
        /// <summary>Key for a source with no identity (Defend the Room): merges with a live arc from about the same place.</summary>
        public const int AnySource = -1;
        /// <summary>Edge flash band width in panel units.</summary>
        private const float FlashBand = 14f;
        /// <summary>Extra width of the dark under-stroke round each arc.</summary>
        private const float UnderStroke = 4f;

        private static readonly CustomStyleProperty<Color> DamageProperty = new CustomStyleProperty<Color>("--rf-damage");
        private static readonly Color Shadow = new Color(0.055f, 0.059f, 0.063f, 0.87f); // as .6 in sRGB (DECISIONS 153)

        private readonly int[] _key = new int[Capacity];
        private readonly Vector3[] _source = new Vector3[Capacity];
        private readonly float[] _at = new float[Capacity];
        private readonly float[] _damage = new float[Capacity];
        private readonly float[] _angle = new float[Capacity];
        private readonly float[] _alpha = new float[Capacity];
        private Color _color = new Color32(214, 64, 52, 255);
        private float _flashAt = float.NegativeInfinity, _flashDamage, _flashAlpha;
        private float _left, _top, _right, _bottom;
        private bool _drawn;

        public DamageArcs()
        {
            pickingMode = PickingMode.Ignore;
            for (int i = 0; i < Capacity; i++) { _at[i] = float.NegativeInfinity; _key[i] = AnySource; }
            generateVisualContent += Draw;
            RegisterCallback<CustomStyleResolvedEvent>(OnStyleResolved);
        }

        private void OnStyleResolved(CustomStyleResolvedEvent e)
        {
            if (e.customStyle.TryGetValue(DamageProperty, out var c)) _color = c;
            MarkDirtyRepaint();
        }

        /// <summary>Safe-area insets in panel units, measured from each screen edge.</summary>
        public void SetInsets(float left, float top, float right, float bottom)
        {
            _left = left; _top = top; _right = right; _bottom = bottom;
            MarkDirtyRepaint();
        }

        /// <summary>
        /// A hit of <paramref name="damage"/> from <paramref name="source"/> (world) at
        /// <paramref name="now"/>. A live arc with the same <paramref name="key"/> (or, for
        /// <see cref="AnySource"/>, from within <see cref="DamageFeedback.MergeDistance"/>) restarts;
        /// otherwise the oldest slot is reused. Also flashes the screen edge.
        /// </summary>
        public void Show(int key, Vector3 source, float damage, float now)
        {
            int slot = -1, oldest = 0;
            for (int i = 0; i < Capacity; i++)
            {
                bool live = now - _at[i] < DamageFeedback.ArcSeconds;
                if (live && (key >= 0 ? _key[i] == key
                             : _key[i] < 0 && (_source[i] - source).sqrMagnitude < DamageFeedback.MergeDistance * DamageFeedback.MergeDistance))
                {
                    slot = i;
                    break;
                }
                if (_at[i] < _at[oldest]) oldest = i;
            }
            if (slot < 0)
            {
                slot = oldest;
                _damage[slot] = 0f;
            }
            _key[slot] = key;
            _source[slot] = source;
            _at[slot] = now;
            // A restarted arc keeps the heavier of the two hits, so a burst does not thin it.
            _damage[slot] = Mathf.Max(_damage[slot], damage);
            Flash(damage, now);
        }

        /// <summary>Edge flash alone, for damage with no direction (the player's own, or an unknown source).</summary>
        public void Flash(float damage, float now)
        {
            if (!DamageFeedback.CanRestartFlash(now - _flashAt, AccessibilitySettings.ReduceFlashing)) return;
            if (DamageFeedback.FlashAlpha(now - _flashAt, _flashDamage) > DamageFeedback.FlashAlpha(0f, damage)) return;
            _flashAt = now;
            _flashDamage = damage;
        }

        /// <summary>Moves the live arc with <paramref name="key"/> to point at <paramref name="source"/> (world); no-op without one.</summary>
        public void SetSource(int key, Vector3 source)
        {
            if (key < 0) return;
            for (int i = 0; i < Capacity; i++) if (_key[i] == key) _source[i] = source;
        }

        /// <summary>Re-aims the arcs from <paramref name="view"/> (the camera) and advances the fades; call every frame.</summary>
        public void Tick(Transform view, float now)
        {
            bool any = false;
            for (int i = 0; i < Capacity; i++)
            {
                float a = DamageFeedback.ArcAlpha(now - _at[i]);
                _alpha[i] = a;
                if (a <= 0f || view == null) continue;
                var local = view.InverseTransformPoint(_source[i]);
                _angle[i] = DamageFeedback.ScreenAngle(local.x, local.z);
                any = true;
            }
            _flashAlpha = DamageFeedback.FlashAlpha(now - _flashAt, _flashDamage);
            any |= _flashAlpha > 0f;
            if (!any && !_drawn) return;
            _drawn = any;
            MarkDirtyRepaint();
        }

        /// <summary>Clears every arc and the flash at once (screen change).</summary>
        public void Clear()
        {
            for (int i = 0; i < Capacity; i++) { _at[i] = float.NegativeInfinity; _alpha[i] = 0f; _key[i] = AnySource; }
            _flashAt = float.NegativeInfinity;
            _flashAlpha = 0f;
            if (!_drawn) return;
            _drawn = false;
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext ctx)
        {
            var r = contentRect;
            var p = ctx.painter2D;
            if (_flashAlpha > 0f)
            {
                // The screen rectangle in local space: the safe area pushed out by its insets.
                float x0 = r.xMin - _left, y0 = r.yMin - _top, x1 = r.xMax + _right, y1 = r.yMax + _bottom;
                p.fillColor = new Color(_color.r, _color.g, _color.b, _flashAlpha);
                Band(p, x0, y0, x1, y0 + FlashBand);
                Band(p, x0, y1 - FlashBand, x1, y1);
                Band(p, x0, y0 + FlashBand, x0 + FlashBand, y1 - FlashBand);
                Band(p, x1 - FlashBand, y0 + FlashBand, x1, y1 - FlashBand);
            }

            var centre = r.center + new Vector2((_right - _left) * 0.5f, (_bottom - _top) * 0.5f);
            p.lineCap = LineCap.Butt;
            for (int i = 0; i < Capacity; i++)
            {
                float a = _alpha[i];
                if (a <= 0f) continue;
                float width = DamageFeedback.ArcThickness(_damage[i]);
                // Screen angle is clockwise from up; Painter2D measures clockwise from +x.
                float mid = _angle[i] - 90f, half = DamageFeedback.ArcSweep * 0.5f;
                for (int pass = 0; pass < 2; pass++)
                {
                    p.lineWidth = pass == 0 ? width + UnderStroke : width;
                    p.strokeColor = pass == 0 ? new Color(Shadow.r, Shadow.g, Shadow.b, Shadow.a * a) : new Color(_color.r, _color.g, _color.b, a);
                    p.BeginPath();
                    p.Arc(centre, DamageFeedback.ArcRadius, mid - half, mid + half);
                    p.Stroke();
                }
            }
        }

        private static void Band(Painter2D p, float x0, float y0, float x1, float y1)
        {
            p.BeginPath();
            p.MoveTo(new Vector2(x0, y0));
            p.LineTo(new Vector2(x1, y0));
            p.LineTo(new Vector2(x1, y1));
            p.LineTo(new Vector2(x0, y1));
            p.ClosePath();
            p.Fill();
        }
    }
}

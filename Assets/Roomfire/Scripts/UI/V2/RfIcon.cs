using System.Collections.Generic;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// An RF Line v2 glyph (spec 2.4), drawn with Painter2D from RfIconData: a constant 3-unit
    /// stroke at any size, miter joins (limit 10) and square caps. Painter2D has butt and round
    /// caps only, so open ends are extended by half the stroke along their tangents, which is
    /// exactly a square cap. Filled glyphs ("F:") are filled. The colour is the inherited text
    /// colour, so tokens tint icons the way they tint labels. An optional keyline draws the glyph
    /// first in a dark outline (the AR MVP crown).
    /// </summary>
    [UxmlElement]
    public partial class RfIcon : VisualElement
    {
        public const string UssClass = "rf-icon";
        public const float Stroke = 3f;
        public const float MiterLimit = 10f;
        private static readonly Dictionary<string, SvgPath> Cache = new Dictionary<string, SvgPath>();
        private static readonly Color KeylineColor = new Color(14f / 255f, 15f / 255f, 16f / 255f, 1f);

        private string _icon;
        private int _size = 40;
        private float _keyline;
        private float _stroke = Stroke;
        private Color _lastColor;

        [UxmlAttribute("icon")]
        public string Icon
        {
            get => _icon;
            set { _icon = value; MarkDirtyRepaint(); }
        }

        /// <summary>Square size in units (32, 40, 48, 64 or 96). 0 leaves the size to USS (team marks).</summary>
        [UxmlAttribute("size")]
        public int Size
        {
            get => _size;
            set
            {
                _size = value;
                if (value > 0) { style.width = value; style.height = value; }
                else { style.width = StyleKeyword.Null; style.height = StyleKeyword.Null; }
            }
        }

        /// <summary>Dark keyline under the glyph, in units on each side of the stroke (MVP crown: 2.4 on the 24 grid in all, 3.6 a side at 132).</summary>
        [UxmlAttribute("keyline")]
        public float Keyline
        {
            get => _keyline;
            set { _keyline = value; MarkDirtyRepaint(); }
        }

        /// <summary>
        /// The glyph's stroke in units (3, the RF Line weight). Only a hero glyph changes it: the AR MVP
        /// crown is 1.1 on the 24 grid at 132 (6 units), as mvp_v2 draws it.
        /// </summary>
        [UxmlAttribute("stroke")]
        public float StrokeWidth
        {
            get => _stroke;
            set { _stroke = value > 0f ? value : Stroke; MarkDirtyRepaint(); }
        }

        public RfIcon() : this(null, 40) { }

        public RfIcon(string icon, int size = 40)
        {
            AddToClassList(UssClass);
            pickingMode = PickingMode.Ignore;
            _icon = icon;
            Size = size;
            generateVisualContent += Draw;
            RegisterCallback<CustomStyleResolvedEvent>(_ =>
            {
                if (resolvedStyle.color != _lastColor) MarkDirtyRepaint();
            });
        }

        public static bool Has(string icon) => icon != null && RfIconData.Paths.ContainsKey(Canonical(icon));

        /// <summary>
        /// Near-duplicates in RF Line v2 resolve to one glyph, so two screens can't show the same meaning two
        /// ways: eye draws face (the face glyph), rec2 draws rec (the REC dot).
        /// </summary>
        public static string Canonical(string icon) => icon == "eye" ? "face" : icon == "rec2" ? "rec" : icon;

        /// <summary>Glyphs that point along the reading direction; .rtl mirrors them (.rf-ic--dir).</summary>
        public static bool IsDirectional(string icon) =>
            icon == "back" || icon == "next" || icon == "arrowr" || icon == "exit" || icon == "external" || icon == "undo";

        public static SvgPath Get(string icon)
        {
            if (icon == null) return null;
            icon = Canonical(icon);
            if (Cache.TryGetValue(icon, out var p)) return p;
            p = RfIconData.Paths.TryGetValue(icon, out var d) ? SvgPath.Parse(d) : null;
            Cache[icon] = p;
            return p;
        }

        private void Draw(MeshGenerationContext ctx)
        {
            var path = Get(_icon);
            var r = contentRect;
            if (path == null || r.width <= 0f || r.height <= 0f) return;
            float s = Mathf.Min(r.width, r.height) / 24f;
            var o = new Vector2(r.x + (r.width - 24f * s) * 0.5f, r.y + (r.height - 24f * s) * 0.5f);
            _lastColor = resolvedStyle.color;
            var p = ctx.painter2D;
            if (_keyline > 0f)
            {
                if (path.Filled) Fill(p, path, s, o, KeylineColor, 2f * _keyline);
                else StrokePath(p, path, s, o, _stroke + 2f * _keyline, KeylineColor);
            }
            if (path.Filled) Fill(p, path, s, o, _lastColor, 0f);
            else StrokePath(p, path, s, o, _stroke, _lastColor);
        }

        private static Vector2 P(SvgPoint q, float s, Vector2 o) => o + new Vector2(q.X, q.Y) * s;

        private static void Trace(Painter2D p, SvgSubpath sp, float s, Vector2 o)
        {
            foreach (var seg in sp.Segments)
            {
                if (seg.IsCubic) p.BezierCurveTo(P(seg.C1, s, o), P(seg.C2, s, o), P(seg.To, s, o));
                else p.LineTo(P(seg.To, s, o));
            }
        }

        private static void Fill(Painter2D p, SvgPath path, float s, Vector2 o, Color c, float outline)
        {
            p.fillColor = c;
            p.BeginPath();
            foreach (var sp in path.Subpaths)
            {
                p.MoveTo(P(sp.Start, s, o));
                Trace(p, sp, s, o);
                p.ClosePath();
            }
            p.Fill(FillRule.NonZero);
            if (outline > 0f)
            {
                p.strokeColor = c;
                p.lineWidth = outline;
                p.lineJoin = LineJoin.Miter;
                p.Stroke();
            }
        }

        internal static void StrokePath(Painter2D p, SvgPath path, float s, Vector2 o, float width, Color c)
        {
            p.strokeColor = c;
            p.lineWidth = width;
            p.lineCap = LineCap.Butt;
            p.lineJoin = LineJoin.Miter;
            p.miterLimit = MiterLimit;
            float half = width * 0.5f;
            p.BeginPath();
            foreach (var sp in path.Subpaths)
            {
                var start = P(sp.Start, s, o);
                if (sp.Closed)
                {
                    p.MoveTo(start);
                    Trace(p, sp, s, o);
                    p.ClosePath();
                    continue;
                }
                // Square caps: extend both open ends by half the stroke along the end tangents.
                var t0 = sp.StartTangent;
                var t1 = sp.EndTangent;
                p.MoveTo(start - new Vector2(t0.X, t0.Y) * half);
                p.LineTo(start);
                Trace(p, sp, s, o);
                p.LineTo(P(sp.End, s, o) + new Vector2(t1.X, t1.Y) * half);
            }
            p.Stroke();
        }
    }
}

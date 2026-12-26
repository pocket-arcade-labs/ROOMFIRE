using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI
{
    public enum IconKind
    {
        Fire,
        Aim,
        Reload,
        Record,
        Menu,
        Close,
        Share,
    }

    /// <summary>
    /// Line icons drawn as vectors on a 24-unit grid with a 2-unit stroke and square caps,
    /// so every icon matches exactly at any size (spec §9). Rendered at 48 px by default.
    /// </summary>
    [UxmlElement]
    public partial class LineIcon : VisualElement
    {
        private IconKind _icon;
        private Color _color = new Color(0.949f, 0.945f, 0.925f);

        [UxmlAttribute]
        public IconKind icon
        {
            get => _icon;
            set { _icon = value; MarkDirtyRepaint(); }
        }

        public Color Color
        {
            get => _color;
            set { _color = value; MarkDirtyRepaint(); }
        }

        public LineIcon()
        {
            style.width = 48;
            style.height = 48;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        private void Draw(MeshGenerationContext ctx)
        {
            var r = contentRect;
            float s = Mathf.Min(r.width, r.height) / 24f;
            var p = ctx.painter2D;
            p.lineWidth = 2f * s;
            p.strokeColor = _color;
            p.fillColor = _color;
            p.lineCap = LineCap.Butt;
            p.lineJoin = LineJoin.Miter;
            Vector2 o = new Vector2(r.x + (r.width - 24f * s) * 0.5f, r.y + (r.height - 24f * s) * 0.5f);
            Vector2 P(float x, float y) => o + new Vector2(x, y) * s;

            switch (_icon)
            {
                case IconKind.Fire: // reticle: ring + four ticks
                    p.BeginPath(); p.Arc(P(12, 12), 7f * s, 0f, 360f); p.Stroke();
                    Line(p, P(12, 1), P(12, 6)); Line(p, P(12, 18), P(12, 23));
                    Line(p, P(1, 12), P(6, 12)); Line(p, P(18, 12), P(23, 12));
                    break;
                case IconKind.Aim: // optic: ring with centre dot
                    p.BeginPath(); p.Arc(P(12, 12), 9f * s, 0f, 360f); p.Stroke();
                    p.BeginPath(); p.Arc(P(12, 12), 2f * s, 0f, 360f); p.Fill();
                    break;
                case IconKind.Reload: // 300° arc with square arrowhead
                    p.BeginPath(); p.Arc(P(12, 12), 8f * s, 40f, 340f); p.Stroke();
                    p.BeginPath(); p.MoveTo(P(20, 3)); p.LineTo(P(20, 9)); p.LineTo(P(14, 9)); p.Stroke();
                    break;
                case IconKind.Record:
                    p.BeginPath(); p.Arc(P(12, 12), 9f * s, 0f, 360f); p.Stroke();
                    p.fillColor = new Color(0.839f, 0.251f, 0.204f);
                    p.BeginPath(); p.Arc(P(12, 12), 5f * s, 0f, 360f); p.Fill();
                    break;
                case IconKind.Menu:
                    Line(p, P(4, 7), P(20, 7)); Line(p, P(4, 12), P(20, 12)); Line(p, P(4, 17), P(20, 17));
                    break;
                case IconKind.Close:
                    Line(p, P(5, 5), P(19, 19)); Line(p, P(19, 5), P(5, 19));
                    break;
                case IconKind.Share:
                    Line(p, P(12, 3), P(12, 15));
                    p.BeginPath(); p.MoveTo(P(7, 8)); p.LineTo(P(12, 3)); p.LineTo(P(17, 8)); p.Stroke();
                    p.BeginPath(); p.MoveTo(P(5, 12)); p.LineTo(P(5, 21)); p.LineTo(P(19, 21)); p.LineTo(P(19, 12)); p.Stroke();
                    break;
            }
        }

        private static void Line(Painter2D p, Vector2 a, Vector2 b)
        {
            p.BeginPath();
            p.MoveTo(a);
            p.LineTo(b);
            p.Stroke();
        }
    }

    /// <summary>Four-tick crosshair whose gap follows the weapon's current spread.</summary>
    [UxmlElement]
    public partial class Crosshair : VisualElement
    {
        private float _gapPx = 14f;
        private float _hitFlash;
        private static readonly Color Ink = new Color(0.949f, 0.945f, 0.925f, 0.95f);
        private static readonly Color Shadow = new Color(0f, 0f, 0f, 0.83f); // looks as .55 does in a drawing tool: phones blend in linear light (DECISIONS 153)

        public Crosshair()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        /// <summary>Gap from centre in pixels of the panel.</summary>
        public float Gap => _gapPx;

        /// <summary>What is left of the last hit's flash, 1 to 0.</summary>
        public float HitFlash => _hitFlash;

        /// <summary>Gap from centre in pixels. Repaints only when it visibly changes.</summary>
        public void SetGap(float px)
        {
            if (Mathf.Abs(px - _gapPx) < 0.5f) return;
            _gapPx = px;
            MarkDirtyRepaint();
        }

        public void FlashHit(float strength)
        {
            _hitFlash = strength;
            MarkDirtyRepaint();
        }

        public void TickHitFlash(float dt)
        {
            if (_hitFlash <= 0f) return;
            _hitFlash = Mathf.Max(0f, _hitFlash - dt * 5f);
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext ctx)
        {
            var c = contentRect.center;
            var p = ctx.painter2D;
            p.lineCap = LineCap.Butt;
            const float len = 14f;
            // 1 px dark outline under the ink keeps the crosshair legible on any camera feed.
            for (int pass = 0; pass < 2; pass++)
            {
                p.lineWidth = pass == 0 ? 5f : 2.5f;
                p.strokeColor = pass == 0 ? Shadow : Ink;
                Tick(p, c, Vector2.up, _gapPx, len);
                Tick(p, c, Vector2.down, _gapPx, len);
                Tick(p, c, Vector2.left, _gapPx, len);
                Tick(p, c, Vector2.right, _gapPx, len);
            }
            if (_hitFlash > 0f)
            {
                // Same dark under-stroke as the ticks, so the flash reads on a white wall too.
                const float a = 8f, b = 20f;
                for (int pass = 0; pass < 2; pass++)
                {
                    p.lineWidth = pass == 0 ? 6f : 3f;
                    p.strokeColor = pass == 0 ? new Color(Shadow.r, Shadow.g, Shadow.b, Shadow.a * _hitFlash) : new Color(1f, 1f, 1f, _hitFlash);
                    Diag(p, c, new Vector2(1, 1), a, b); Diag(p, c, new Vector2(-1, 1), a, b);
                    Diag(p, c, new Vector2(1, -1), a, b); Diag(p, c, new Vector2(-1, -1), a, b);
                }
            }
        }

        private static void Tick(Painter2D p, Vector2 c, Vector2 dir, float gap, float len)
        {
            p.BeginPath();
            p.MoveTo(c + dir * gap);
            p.LineTo(c + dir * (gap + len));
            p.Stroke();
        }

        private static void Diag(Painter2D p, Vector2 c, Vector2 dir, float a, float b)
        {
            dir.Normalize();
            p.BeginPath();
            p.MoveTo(c + dir * a);
            p.LineTo(c + dir * b);
            p.Stroke();
        }
    }

    /// <summary>
    /// Hit marker: an X around the crosshair in three states (<see cref="HitConfirmKind"/>), for friends and drones.
    /// A hit is a solid ink X, a shot blocked by spawn protection or front armour a hollow X, an elimination an accent X
    /// that grows with a short bar under it; every state carries a dark under-stroke for live video.
    /// Each confirm restarts the pop; timing comes from <see cref="HitConfirm"/>. Repaints only while shown.
    /// Ink and elimination colours come from the USS custom properties <c>--rf-hitmarker-ink</c> and
    /// <c>--rf-hitmarker-kill</c> (set from the theme tokens), with the token values as fallback.
    /// </summary>
    [UxmlElement]
    public partial class HitMarker : VisualElement
    {
        private const float Inner = 9f, Outer = 22f, BarGap = 10f, BarHalf = 13f;
        private static readonly CustomStyleProperty<Color> InkProperty = new CustomStyleProperty<Color>("--rf-hitmarker-ink");
        private static readonly CustomStyleProperty<Color> KillProperty = new CustomStyleProperty<Color>("--rf-hitmarker-kill");
        private static readonly Color Shadow = new Color(0f, 0f, 0f, 0.87f); // as .6, see the crosshair's

        private Color _ink = new Color(0.949f, 0.945f, 0.925f);
        private Color _kill = new Color(0.941f, 0.353f, 0.157f);
        private HitConfirmKind _kind;
        private float _shownAt = float.NegativeInfinity;
        private float _elapsed = float.PositiveInfinity;

        /// <summary>What it shows now, if anything.</summary>
        public HitConfirmKind? Shown => float.IsPositiveInfinity(_elapsed) ? (HitConfirmKind?)null : _kind;

        public HitMarker()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            RegisterCallback<CustomStyleResolvedEvent>(OnStyleResolved);
        }

        private void OnStyleResolved(CustomStyleResolvedEvent e)
        {
            if (e.customStyle.TryGetValue(InkProperty, out var ink)) _ink = ink;
            if (e.customStyle.TryGetValue(KillProperty, out var kill)) _kill = kill;
            MarkDirtyRepaint();
        }

        /// <summary>Shows <paramref name="kind"/> from <paramref name="now"/>, unless an elimination is still showing.</summary>
        public void Show(HitConfirmKind kind, float now)
        {
            if (!HitConfirm.Replaces(_kind, now - _shownAt, kind)) return;
            _kind = kind;
            _shownAt = now;
            _elapsed = 0f;
            MarkDirtyRepaint();
        }

        /// <summary>Advances the animation; call every frame.</summary>
        public void Tick(float now)
        {
            if (float.IsPositiveInfinity(_elapsed)) return;
            _elapsed = now - _shownAt;
            if (!HitConfirm.Visible(_kind, _elapsed)) _elapsed = float.PositiveInfinity;
            MarkDirtyRepaint();
        }

        /// <summary>Clears the marker at once (screen change).</summary>
        public void Clear()
        {
            _shownAt = float.NegativeInfinity;
            if (float.IsPositiveInfinity(_elapsed)) return;
            _elapsed = float.PositiveInfinity;
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext ctx)
        {
            float alpha = HitConfirm.Alpha(_kind, _elapsed);
            if (alpha <= 0f) return;
            float s = HitConfirm.Scale(_kind, _elapsed);
            var c = contentRect.center;
            var p = ctx.painter2D;
            p.lineCap = LineCap.Butt;
            var shadow = new Color(Shadow.r, Shadow.g, Shadow.b, Shadow.a * alpha);
            var ink = _kind == HitConfirmKind.Elimination ? _kill : _ink;
            ink.a = alpha;

            if (_kind == HitConfirmKind.Blocked)
            {
                // Hollow: an ink outline round a dark core, so it never reads as a landed hit.
                Cross(p, c, s, 11f, shadow);
                Cross(p, c, s, 7f, ink);
                Cross(p, c, s, 3f, new Color(0f, 0f, 0f, 0.98f * alpha));
                return;
            }
            Cross(p, c, s, 7f, shadow);
            Cross(p, c, s, 3.5f, ink);
            if (_kind != HitConfirmKind.Elimination) return;
            float y = c.y + (Outer * 0.7071f + BarGap) * s;
            for (int pass = 0; pass < 2; pass++)
            {
                p.lineWidth = pass == 0 ? 8f : 4.5f;
                p.strokeColor = pass == 0 ? shadow : ink;
                p.BeginPath();
                p.MoveTo(new Vector2(c.x - BarHalf * s, y));
                p.LineTo(new Vector2(c.x + BarHalf * s, y));
                p.Stroke();
            }
        }

        private static void Cross(Painter2D p, Vector2 c, float scale, float width, Color color)
        {
            p.lineWidth = width;
            p.strokeColor = color;
            Arm(p, c, new Vector2(1, 1), scale); Arm(p, c, new Vector2(-1, 1), scale);
            Arm(p, c, new Vector2(1, -1), scale); Arm(p, c, new Vector2(-1, -1), scale);
        }

        private static void Arm(Painter2D p, Vector2 c, Vector2 dir, float scale)
        {
            dir.Normalize();
            p.BeginPath();
            p.MoveTo(c + dir * (Inner * scale));
            p.LineTo(c + dir * (Outer * scale));
            p.Stroke();
        }
    }
}

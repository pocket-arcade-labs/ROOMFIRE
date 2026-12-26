using System.Collections.Generic;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// How a match mode is played, seen from above: a room with its furniture in thin lines, both teams with the marks
    /// they have in a match (ally a solid chevron, enemy a hollow diamond), and what they play for, along the line
    /// between the two bases where the rules put it (<see cref="ObjectiveLayout"/>). Drawn in metres; the room grows as
    /// wide as the panel lets it, and with too little space there is no drawing. Gun Game is about its weapons and
    /// has none. Colours: <c>--rf-plan-*</c>.
    /// </summary>
    [UxmlElement]
    public partial class RfModePlan : VisualElement
    {
        /// <summary>The room in metres: how deep it is, how wide it may be, the thickness of its walls.</summary>
        private const float Deep = 3.6f, Narrowest = 6f, Widest = 9.6f, Wall = 0.1f;
        /// <summary>From a side wall to the base beside it, the line between the bases, a base's ring.</summary>
        private const float BaseIn = 0.85f, Mid = 1.8f, BaseRing = 0.52f;
        /// <summary>A player's mark, and how far from one a line begins.</summary>
        private const float Mark = 0.5f, Clear = 0.42f;
        /// <summary>In panel units: less space than this shows nothing; lines of the room, of the game; a dash and its gap.</summary>
        private const float Least = 190f, Thin = 2f, Line = 3f, Dash = 9f, Gap = 7f;

        private static readonly CustomStyleProperty<Color> AllyProperty = new CustomStyleProperty<Color>("--rf-plan-ally");
        private static readonly CustomStyleProperty<Color> EnemyProperty = new CustomStyleProperty<Color>("--rf-plan-enemy");
        private static readonly CustomStyleProperty<Color> InkProperty = new CustomStyleProperty<Color>("--rf-plan-ink");
        private static readonly CustomStyleProperty<Color> WallProperty = new CustomStyleProperty<Color>("--rf-plan-wall");
        private static readonly CustomStyleProperty<Color> ThingProperty = new CustomStyleProperty<Color>("--rf-plan-thing");
        private static readonly CustomStyleProperty<Color> FloorProperty = new CustomStyleProperty<Color>("--rf-plan-floor");

        /// <summary>The glyph "ally" of RF Line round its middle, its tip along +y, 18 wide.</summary>
        private static readonly Vector2[] Chevron =
        {
            new Vector2(-9f, -7f), new Vector2(0f, 1f), new Vector2(9f, -7f), new Vector2(9f, -1.5f), new Vector2(0f, 7f), new Vector2(-9f, -1.5f),
        };

        private readonly List<Label> _labels = new List<Label>();
        private GameModeKind _mode;
        private Color _ally = new Color32(76, 145, 224, 255), _enemy = new Color32(233, 212, 74, 255), _ink = new Color32(242, 241, 236, 255);
        private Color _wall = new Color32(84, 85, 85, 255), _thing = new Color32(80, 80, 80, 255), _floor = new Color32(30, 31, 33, 255);
        /// <summary>The painter while drawing; null while the words are placed, by the same description of the mode.</summary>
        private Painter2D _p;
        private float _s, _wide;
        private Vector2 _o;
        private int _words;

        public GameModeKind Mode
        {
            get => _mode;
            set { _mode = value; Place(); MarkDirtyRepaint(); }
        }

        /// <summary>There is space for the drawing.</summary>
        public bool Shows => Measure();

        public RfModePlan()
        {
            AddToClassList("rf-plan");
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            RegisterCallback<GeometryChangedEvent>(_ => Place());
            RegisterCallback<CustomStyleResolvedEvent>(e =>
            {
                if (e.customStyle.TryGetValue(AllyProperty, out var c)) _ally = c;
                if (e.customStyle.TryGetValue(EnemyProperty, out c)) _enemy = c;
                if (e.customStyle.TryGetValue(InkProperty, out c)) _ink = c;
                if (e.customStyle.TryGetValue(WallProperty, out c)) _wall = c;
                if (e.customStyle.TryGetValue(ThingProperty, out c)) _thing = c;
                if (e.customStyle.TryGetValue(FloorProperty, out c)) _floor = c;
                MarkDirtyRepaint();
            });
        }

        private bool Measure()
        {
            var r = contentRect;
            if (!(r.height >= Least) || !(r.width >= Least)) return false; // nor before the first layout (not a number)
            _s = Mathf.Min(r.height / (Deep + 2f * Wall), r.width / (Narrowest + 2f * Wall));
            _wide = Mathf.Min(r.width / _s - 2f * Wall, Widest);
            _o = r.position + new Vector2(Wall, Wall) * _s;
            return true;
        }

        private void Draw(MeshGenerationContext ctx)
        {
            if (!Measure()) return;
            _p = ctx.painter2D;
            Room();
            Play();
            _p = null;
        }

        /// <summary>Puts the words where the drawing wants them, outside of it: a layout cannot change while it is drawn.</summary>
        private void Place()
        {
            _words = 0;
            if (Measure()) Play();
            for (int i = _words; i < _labels.Count; i++) RfDom.Show(_labels[i], false);
        }

        // ---- the seven modes ----

        private void Play()
        {
            switch (_mode)
            {
                case GameModeKind.TeamDeathmatch: TeamDeathmatch(); break;
                case GameModeKind.FreeForAll: FreeForAll(); break;
                case GameModeKind.Domination: Domination(); break;
                case GameModeKind.CaptureTheFlag: CaptureTheFlag(); break;
                case GameModeKind.KillConfirmed: KillConfirmed(); break;
                case GameModeKind.SearchAndDestroy: SearchAndDestroy(); break;
            }
        }

        private void TeamDeathmatch()
        {
            Bases();
            Vector2 shooter = At(0.37f, 2.3f), hit = At(0.6f, 2.7f);
            Ally(shooter, hit);
            Ally(At(0.29f, 1.25f), At(0.68f, 1.2f));
            Ally(At(0.24f, 2.9f), At(0.6f, 2.5f));
            Enemy(At(0.68f, 1.2f));
            Enemy(At(0.72f, 2f));
            Down(hit, _enemy);
            Shot(shooter, hit, _ink);
            Say("+1", hit + new Vector2(0f, -0.5f));
        }

        private void FreeForAll()
        {
            Vector2 you = At(0.44f, 2.1f), hit = At(0.69f, 2.7f), a = At(0.15f, 1.35f), b = At(0.27f, 2.75f), c = At(0.62f, 1.05f), d = At(0.88f, 1.7f);
            Ally(you, hit);
            Enemy(a);
            Enemy(b);
            Enemy(c);
            Enemy(d);
            Down(hit, _enemy);
            Shot(a, b, _thing);
            Shot(d, c, _thing);
            Shot(you, hit, _ink);
            Say("+1", hit + new Vector2(0f, -0.5f));
        }

        private void Domination()
        {
            float r = Mathf.Min(0.82f, (Along(0.5f) - Along(1f / 6f)) * 0.44f);
            Vector2 a = new Vector2(Along(1f / 6f), Mid), b = new Vector2(Along(0.5f), Mid), c = new Vector2(Along(5f / 6f), Mid);
            Disc(a, r, Color.Lerp(_floor, _ally, 0.2f));
            Ring(a, r, _ally);
            Disc(c, r, Color.Lerp(_floor, _enemy, 0.14f));
            Ring(c, r, _enemy);
            Ring(b, r, _thing);
            Ring(b, r, _ally, 2f * Line, -90f, 130f);
            Vector2 inside = new Vector2(0f, 0.44f * r), top = new Vector2(0f, -0.36f * r);
            Ally(a + inside, b);
            Ally(b + inside, c);
            Enemy(c + inside);
            Enemy(At(0.63f, 0.7f));
            Say("A", a + top);
            Say("B", b + top);
            Say("C", c + top);
        }

        private void CaptureTheFlag()
        {
            Bases();
            Vector2 home = new Vector2(BaseIn, Mid), away = new Vector2(_wide - BaseIn, Mid), carrier = At(0.47f, 1.24f);
            Sign("ctf", home, 0.62f, _ally);
            Way(away + new Vector2(-0.3f, -0.42f), At(0.78f, 0.75f), At(0.62f, 0.9f), carrier + new Vector2(0.62f, -0.06f), _ally, false);
            Way(carrier + new Vector2(-0.4f, 0.04f), At(0.36f, 1.2f), At(0.28f, 1.35f), home + new Vector2(0.68f, -0.12f), _ally, true);
            Ally(carrier, home);
            Sign("ctf", carrier + new Vector2(0.42f, -0.1f), 0.5f, _enemy);
            Ally(At(0.34f, 2.55f), At(0.8f, 2.4f));
            Enemy(At(0.63f, 2.05f));
            Enemy(At(0.77f, 2.75f));
        }

        private void KillConfirmed()
        {
            Vector2 you = At(0.33f, 1.75f), hit = At(0.6f, 1.2f), tag = At(0.6f, 1.2f) + new Vector2(0.55f, 0.42f);
            Down(hit, _enemy);
            Shot(you, hit, _ink);
            Sign("kc", tag, 0.5f, _enemy);
            Ally(you, hit);
            Way(you + new Vector2(0.42f, 0.2f), At(0.45f, 2.15f), At(0.55f, 2.1f), tag + new Vector2(-0.3f, 0.12f), _ally, true);
            Say("+1", tag + new Vector2(0.55f, 0f));
            Vector2 ours = At(0.47f, 2.85f), friend = At(0.24f, 2.75f), thief = At(0.76f, 2.7f);
            Sign("kc", ours, 0.5f, _ally);
            Ally(friend, ours);
            Enemy(thief);
            Way(friend + new Vector2(0.4f, 0.04f), friend + new Vector2(0.6f, 0.06f), ours - new Vector2(0.6f, 0f), ours - new Vector2(0.3f, 0f), _ally, true);
            Way(thief - new Vector2(0.4f, 0f), thief - new Vector2(0.7f, 0f), ours + new Vector2(0.7f, 0f), ours + new Vector2(0.32f, 0f), _enemy, true);
        }

        private void SearchAndDestroy()
        {
            // The two sites a quarter of the way before the defenders' base; A on the attackers' left.
            Vector2 a = new Vector2(Along(0.75f), Mid - 0.95f), b = new Vector2(Along(0.75f), Mid + 0.95f);
            Ring(a, 0.56f, _thing);
            Ring(a, 0.56f, _ally, 2f * Line, -90f, 150f);
            Ring(b, 0.56f, _thing);
            Sign("snd", a, 0.5f, _ink);
            Say("A", a + new Vector2(-0.82f, 0f));
            Say("B", b);
            Ally(a + new Vector2(-0.5f, 0.78f), a);
            Ally(At(0.36f, 1.25f), a);
            Ally(At(0.28f, 2.2f), b);
            Vector2 defender = At(0.87f, 1.95f);
            Enemy(defender);
            Way(defender + new Vector2(-0.05f, -0.42f), defender + new Vector2(-0.1f, -0.7f), a + new Vector2(1f, 0.2f), a + new Vector2(0.7f, 0.08f), _enemy, true);
            Enemy(b + new Vector2(-1f, -0.1f));
        }

        // ---- the room ----

        private void Room()
        {
            float w = _wide, t = Wall * _s;
            Fill(_floor, new Vector2(0f, 0f), new Vector2(w, 0f), new Vector2(w, Deep), new Vector2(0f, Deep));
            // Walls, with a window in the upper one and a door that stands open in the right one.
            float window = 0.6f * w, pane = 1.5f, door = Deep - 0.15f, leaf = 0.85f, half = 0.5f * Wall;
            Stroke(_wall, t, false, new Vector2(window, -half), new Vector2(-half, -half), new Vector2(-half, Deep + half), new Vector2(w + half, Deep + half), new Vector2(w + half, door));
            Stroke(_wall, t, false, new Vector2(w + half, door - leaf), new Vector2(w + half, -half), new Vector2(window + pane, -half));
            for (int i = 0; i < 3; i++) Stroke(_wall, Thin, false, new Vector2(window, -half * i), new Vector2(window + pane, -half * i));
            Stroke(_thing, Thin, false, new Vector2(w, door), new Vector2(w - leaf, door));
            Ring(new Vector2(w, door), leaf, _thing, Thin, 180f, 270f);
            // A sofa under the upper wall, the screen it faces, an armchair, a plant.
            float x = 0.34f * w - 0.95f, y = 0.08f;
            Box(x, y, 1.9f, 0.78f);
            Stroke(_thing, Thin, false, new Vector2(x + 0.2f, y + 0.78f), new Vector2(x + 0.2f, y + 0.22f), new Vector2(x + 1.7f, y + 0.22f), new Vector2(x + 1.7f, y + 0.78f));
            Stroke(_thing, Thin, false, new Vector2(x + 0.95f, y + 0.22f), new Vector2(x + 0.95f, y + 0.78f));
            Box(x + 0.15f, Deep - 0.36f, 1.6f, 0.28f);
            Stroke(_thing, Line, false, new Vector2(x + 0.45f, Deep - 0.22f), new Vector2(x + 1.45f, Deep - 0.22f));
            var chair = new Vector2(0.62f, Deep - 0.62f);
            Turned(chair, -40f, -0.37f, -0.37f, 0.37f, 0.37f);
            Turned(chair, -40f, -0.19f, -0.37f, 0.19f, 0.17f);
            var plant = new Vector2(w - 0.42f, 0.42f);
            Ring(plant, 0.13f, _thing, Thin);
            for (int i = 0; i < 6; i++)
            {
                float turn = Mathf.PI * (i / 3f + 0.1f);
                var leafway = new Vector2(Mathf.Cos(turn), Mathf.Sin(turn));
                Stroke(_thing, Thin, false, plant + leafway * 0.13f, plant + leafway * 0.3f);
            }
        }

        private void Bases()
        {
            Ring(new Vector2(BaseIn, Mid), BaseRing, _ally);
            Ring(new Vector2(_wide - BaseIn, Mid), BaseRing, _enemy);
        }

        // ---- the marks. Places are in metres from the room's upper left corner. ----

        /// <summary>A place by its share of the room's width, so that a wider room spreads the players and not the marks.</summary>
        private Vector2 At(float across, float y) => new Vector2(across * _wide, y);

        /// <summary>From the left base (0) to the right one (1).</summary>
        private float Along(float part) => Mathf.Lerp(BaseIn, _wide - BaseIn, part);

        private void Ally(Vector2 at, Vector2 faces)
        {
            Vector2 ahead = (faces - at).normalized, side = new Vector2(-ahead.y, ahead.x);
            var points = new Vector2[Chevron.Length];
            for (int i = 0; i < points.Length; i++) points[i] = at + (side * Chevron[i].x + ahead * Chevron[i].y) * (Mark / 18f);
            Fill(_ally, points);
        }

        private void Enemy(Vector2 at) => Diamond(at, _enemy);

        /// <summary>Someone who was hit: the mark dim, struck out.</summary>
        private void Down(Vector2 at, Color team)
        {
            Diamond(at, Color.Lerp(_floor, team, 0.45f));
            const float r = 0.17f;
            Stroke(_ink, Line, false, at + new Vector2(-r, -r), at + new Vector2(r, r));
            Stroke(_ink, Line, false, at + new Vector2(r, -r), at + new Vector2(-r, r));
        }

        private void Diamond(Vector2 at, Color c)
        {
            const float r = Mark * 0.5f;
            Stroke(c, Line, true, at + new Vector2(0f, -r), at + new Vector2(r, 0f), at + new Vector2(0f, r), at + new Vector2(-r, 0f));
        }

        private void Shot(Vector2 from, Vector2 to, Color c)
        {
            var ahead = (to - from).normalized;
            Stroke(c, Thin, false, from + ahead * Clear, to - ahead * Clear);
        }

        /// <summary>A way somebody goes, dashed, with the head of an arrow at its end.</summary>
        private void Way(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color colour, bool arrives)
        {
            const int steps = 48;
            float dash = Dash / _s, period = (Dash + Gap) / _s, gone = 0f;
            Vector2 last = a;
            for (int i = 1; i <= steps; i++)
            {
                float t = i / (float)steps, u = 1f - t;
                Vector2 next = a * (u * u * u) + b * (3f * u * u * t) + c * (3f * u * t * t) + d * (t * t * t);
                float length = (next - last).magnitude, end = gone + length;
                // The dashes are counted. A walk from one to the next can stand still just before the end, for ever: the
                // engine's editor works sums out more exactly than a float can hold them.
                int until = Mathf.FloorToInt(end / period);
                for (int k = Mathf.FloorToInt(gone / period); k <= until; k++)
                {
                    float from = Mathf.Max(gone, k * period), to = Mathf.Min(end, k * period + dash);
                    if (to > from) Stroke(colour, Thin, false, Vector2.Lerp(last, next, (from - gone) / length), Vector2.Lerp(last, next, (to - gone) / length));
                }
                gone = end;
                last = next;
            }
            if (!arrives) return;
            Vector2 back = (c - d).normalized * 0.17f, wide = new Vector2(-back.y, back.x);
            Stroke(colour, Line, false, d + back + wide, d, d + back - wide);
        }

        /// <summary>What a mode is about, from its icon: the frame of four corners goes, the flag, the tag or the charge stays.</summary>
        private void Sign(string icon, Vector2 at, float high, Color c)
        {
            if (_p == null) return;
            var whole = RfIcon.Get(icon);
            var sign = new SvgPath();
            sign.Subpaths.AddRange(whole.Subpaths.GetRange(4, whole.Subpaths.Count - 4));
            float s = high * _s / 12f;
            RfIcon.StrokePath(_p, sign, s, _o + at * _s - new Vector2(12f, 12f) * s, Line, c);
        }

        private void Say(string text, Vector2 at)
        {
            if (_p != null) return;
            if (_words == _labels.Count) _labels.Add(RfDom.Text(this, "", "rf-t-label rf-plan__word"));
            var l = _labels[_words++];
            l.text = text;
            l.style.left = _o.x + at.x * _s;
            l.style.top = _o.y + at.y * _s;
            RfDom.Show(l, true);
        }

        // ---- lines ----

        private void Box(float x, float y, float w, float h) =>
            Stroke(_thing, Thin, true, new Vector2(x, y), new Vector2(x + w, y), new Vector2(x + w, y + h), new Vector2(x, y + h));

        /// <summary>A box round <paramref name="about"/>, turned.</summary>
        private void Turned(Vector2 about, float degrees, float left, float top, float right, float bottom)
        {
            float turn = degrees * Mathf.Deg2Rad;
            Vector2 x = new Vector2(Mathf.Cos(turn), Mathf.Sin(turn)), y = new Vector2(-x.y, x.x);
            Stroke(_thing, Thin, true, about + x * left + y * top, about + x * right + y * top, about + x * right + y * bottom, about + x * left + y * bottom);
        }

        private void Ring(Vector2 at, float radius, Color c, float width = Line, float from = 0f, float to = 360f)
        {
            if (_p == null) return;
            Pen(c, width);
            _p.BeginPath();
            _p.Arc(_o + at * _s, radius * _s, from, to);
            if (to - from >= 360f) _p.ClosePath();
            _p.Stroke();
        }

        private void Disc(Vector2 at, float radius, Color c)
        {
            if (_p == null) return;
            _p.fillColor = c;
            _p.BeginPath();
            _p.Arc(_o + at * _s, radius * _s, 0f, 360f);
            _p.ClosePath();
            _p.Fill();
        }

        private void Stroke(Color c, float width, bool closed, params Vector2[] points)
        {
            if (_p == null) return;
            Pen(c, width);
            Trace(points, closed);
            _p.Stroke();
        }

        private void Fill(Color c, params Vector2[] points)
        {
            if (_p == null) return;
            _p.fillColor = c;
            Trace(points, true);
            _p.Fill();
        }

        private void Pen(Color c, float width)
        {
            _p.strokeColor = c;
            _p.lineWidth = width;
            _p.lineCap = LineCap.Butt;
            _p.lineJoin = LineJoin.Miter;
            _p.miterLimit = RfIcon.MiterLimit;
        }

        private void Trace(Vector2[] points, bool closed)
        {
            _p.BeginPath();
            _p.MoveTo(_o + points[0] * _s);
            for (int i = 1; i < points.Length; i++) _p.LineTo(_o + points[i] * _s);
            if (closed) _p.ClosePath();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Roomfire.Core
{
    /// <summary>A point in an icon's 24-unit design grid (y down, as in SVG and UI Toolkit).</summary>
    public readonly struct SvgPoint
    {
        public readonly float X;
        public readonly float Y;

        public SvgPoint(float x, float y)
        {
            X = x;
            Y = y;
        }

        public static SvgPoint operator +(SvgPoint a, SvgPoint b) => new SvgPoint(a.X + b.X, a.Y + b.Y);
        public static SvgPoint operator -(SvgPoint a, SvgPoint b) => new SvgPoint(a.X - b.X, a.Y - b.Y);
        public static SvgPoint operator *(SvgPoint a, float s) => new SvgPoint(a.X * s, a.Y * s);
        public float Length => (float)Math.Sqrt(X * X + Y * Y);

        public SvgPoint Normalized(SvgPoint fallback)
        {
            float l = Length;
            return l > 1e-6f ? new SvgPoint(X / l, Y / l) : fallback;
        }

        public override string ToString() => $"({X:0.###}, {Y:0.###})";
    }

    /// <summary>One drawing step of a subpath: a line, or a cubic Bezier with two controls.</summary>
    public readonly struct SvgSegment
    {
        public readonly bool IsCubic;
        public readonly SvgPoint C1;
        public readonly SvgPoint C2;
        public readonly SvgPoint To;

        private SvgSegment(bool cubic, SvgPoint c1, SvgPoint c2, SvgPoint to)
        {
            IsCubic = cubic;
            C1 = c1;
            C2 = c2;
            To = to;
        }

        public static SvgSegment Line(SvgPoint to) => new SvgSegment(false, to, to, to);
        public static SvgSegment Cubic(SvgPoint c1, SvgPoint c2, SvgPoint to) => new SvgSegment(true, c1, c2, to);
    }

    /// <summary>A run of segments from a start point, closed (Z) or open.</summary>
    public sealed class SvgSubpath
    {
        public SvgPoint Start;
        public bool Closed;
        public readonly List<SvgSegment> Segments = new List<SvgSegment>();

        public SvgPoint End => Segments.Count == 0 ? Start : Segments[Segments.Count - 1].To;

        /// <summary>Unit direction the stroke leaves the start point in (for the square cap at the start).</summary>
        public SvgPoint StartTangent
        {
            get
            {
                var fallback = new SvgPoint(1f, 0f);
                foreach (var s in Segments)
                {
                    var d = (s.IsCubic ? FirstDistinct(Start, s.C1, s.C2, s.To) : s.To) - Start;
                    if (d.Length > 1e-6f) return d.Normalized(fallback);
                }
                return fallback;
            }
        }

        /// <summary>Unit direction the stroke arrives at the end point in (for the square cap at the end).</summary>
        public SvgPoint EndTangent
        {
            get
            {
                var fallback = new SvgPoint(1f, 0f);
                for (int i = Segments.Count - 1; i >= 0; i--)
                {
                    var s = Segments[i];
                    var from = i == 0 ? Start : Segments[i - 1].To;
                    var d = s.To - (s.IsCubic ? FirstDistinct(s.To, s.C2, s.C1, from) : from);
                    if (d.Length > 1e-6f) return d.Normalized(fallback);
                }
                return fallback;
            }
        }

        private static SvgPoint FirstDistinct(SvgPoint origin, SvgPoint a, SvgPoint b, SvgPoint c)
        {
            if ((a - origin).Length > 1e-6f) return a;
            if ((b - origin).Length > 1e-6f) return b;
            return c;
        }
    }

    /// <summary>
    /// SVG path data for the RF Line icons (icons2.js), parsed without an engine: M, L, H, V, C, S, Q, A
    /// and Z in absolute and relative form. Every curve comes out as a cubic (arcs are split into
    /// quarter-turn cubics, SVG 1.1 appendix F.6), so the drawing side only needs MoveTo, LineTo,
    /// BezierCurveTo and ClosePath. A leading "F:" marks a filled glyph (the REC dot, the ally chevron).
    /// </summary>
    public sealed class SvgPath
    {
        public readonly List<SvgSubpath> Subpaths = new List<SvgSubpath>();
        public bool Filled { get; private set; }

        public static SvgPath Parse(string data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            var path = new SvgPath();
            string d = data;
            if (d.StartsWith("F:", StringComparison.Ordinal))
            {
                path.Filled = true;
                d = d.Substring(2);
            }
            new Parser(d, path).Run();
            return path;
        }

        private sealed class Parser
        {
            private readonly string _s;
            private readonly SvgPath _path;
            private int _i;
            private SvgSubpath _cur;
            private SvgPoint _pen;
            private SvgPoint _lastControl;
            private char _lastCmd;

            public Parser(string s, SvgPath path)
            {
                _s = s;
                _path = path;
            }

            public void Run()
            {
                char cmd = '\0';
                while (true)
                {
                    SkipSeparators();
                    if (_i >= _s.Length) break;
                    char c = _s[_i];
                    if (char.IsLetter(c))
                    {
                        cmd = c;
                        _i++;
                    }
                    else if (cmd == '\0')
                    {
                        throw new FormatException($"Path data must start with a command at {_i}: '{_s}'");
                    }
                    Execute(ref cmd);
                }
            }

            private void Execute(ref char cmd)
            {
                bool rel = char.IsLower(cmd);
                SvgPoint P(float x, float y) => rel ? new SvgPoint(_pen.X + x, _pen.Y + y) : new SvgPoint(x, y);
                switch (char.ToUpperInvariant(cmd))
                {
                    case 'M':
                    {
                        var p = P(Num(), Num());
                        _cur = new SvgSubpath { Start = p };
                        _path.Subpaths.Add(_cur);
                        _pen = p;
                        _lastControl = p;
                        // Coordinates after the first pair are implicit LineTo (SVG rule).
                        cmd = rel ? 'l' : 'L';
                        _lastCmd = 'M';
                        return;
                    }
                    case 'L':
                        LineTo(P(Num(), Num()));
                        break;
                    case 'H':
                    {
                        float x = Num();
                        LineTo(new SvgPoint(rel ? _pen.X + x : x, _pen.Y));
                        break;
                    }
                    case 'V':
                    {
                        float y = Num();
                        LineTo(new SvgPoint(_pen.X, rel ? _pen.Y + y : y));
                        break;
                    }
                    case 'C':
                    {
                        var c1 = P(Num(), Num());
                        var c2 = P(Num(), Num());
                        var to = P(Num(), Num());
                        CubicTo(c1, c2, to);
                        break;
                    }
                    case 'S':
                    {
                        var c1 = "CS".IndexOf(char.ToUpperInvariant(_lastCmd)) >= 0 ? _pen + (_pen - _lastControl) : _pen;
                        var c2 = P(Num(), Num());
                        var to = P(Num(), Num());
                        CubicTo(c1, c2, to);
                        break;
                    }
                    case 'Q':
                    {
                        var q = P(Num(), Num());
                        var to = P(Num(), Num());
                        CubicTo(_pen + (q - _pen) * (2f / 3f), to + (q - to) * (2f / 3f), to);
                        break;
                    }
                    case 'A':
                    {
                        float rx = Num(), ry = Num(), rot = Num();
                        bool large = Flag(), sweep = Flag();
                        var to = P(Num(), Num());
                        ArcTo(rx, ry, rot, large, sweep, to);
                        break;
                    }
                    case 'Z':
                        if (_cur != null)
                        {
                            _cur.Closed = true;
                            _pen = _cur.Start;
                        }
                        _lastCmd = 'Z';
                        return;
                    default:
                        throw new FormatException($"Unsupported path command '{cmd}' in '{_s}'");
                }
                _lastCmd = cmd;
            }

            private void Ensure()
            {
                if (_cur != null && !_cur.Closed) return;
                _cur = new SvgSubpath { Start = _pen };
                _path.Subpaths.Add(_cur);
            }

            private void LineTo(SvgPoint p)
            {
                Ensure();
                _cur.Segments.Add(SvgSegment.Line(p));
                _pen = p;
                _lastControl = p;
            }

            private void CubicTo(SvgPoint c1, SvgPoint c2, SvgPoint to)
            {
                Ensure();
                _cur.Segments.Add(SvgSegment.Cubic(c1, c2, to));
                _pen = to;
                _lastControl = c2;
            }

            private void ArcTo(float rx, float ry, float rotDeg, bool large, bool sweep, SvgPoint to)
            {
                var from = _pen;
                rx = Math.Abs(rx);
                ry = Math.Abs(ry);
                if (rx < 1e-6f || ry < 1e-6f || (to - from).Length < 1e-6f)
                {
                    LineTo(to);
                    return;
                }
                double phi = rotDeg * Math.PI / 180.0, cos = Math.Cos(phi), sin = Math.Sin(phi);
                double dx = (from.X - to.X) / 2.0, dy = (from.Y - to.Y) / 2.0;
                double x1 = cos * dx + sin * dy, y1 = -sin * dx + cos * dy;
                double lambda = x1 * x1 / ((double)rx * rx) + y1 * y1 / ((double)ry * ry);
                double Rx = rx, Ry = ry;
                if (lambda > 1)
                {
                    double s = Math.Sqrt(lambda);
                    Rx *= s;
                    Ry *= s;
                }
                double num = Rx * Rx * Ry * Ry - Rx * Rx * y1 * y1 - Ry * Ry * x1 * x1;
                double den = Rx * Rx * y1 * y1 + Ry * Ry * x1 * x1;
                double coef = Math.Sqrt(Math.Max(0, num / den)) * (large == sweep ? -1 : 1);
                double cx1 = coef * Rx * y1 / Ry, cy1 = -coef * Ry * x1 / Rx;
                double cx = cos * cx1 - sin * cy1 + (from.X + to.X) / 2.0;
                double cy = sin * cx1 + cos * cy1 + (from.Y + to.Y) / 2.0;
                double th1 = Angle(1, 0, (x1 - cx1) / Rx, (y1 - cy1) / Ry);
                double dth = Angle((x1 - cx1) / Rx, (y1 - cy1) / Ry, (-x1 - cx1) / Rx, (-y1 - cy1) / Ry);
                if (!sweep && dth > 0) dth -= 2 * Math.PI;
                else if (sweep && dth < 0) dth += 2 * Math.PI;
                int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(dth) / (Math.PI / 2) - 1e-9));
                double step = dth / n;
                double k = 4.0 / 3.0 * Math.Tan(step / 4);
                double t = th1;
                for (int i = 0; i < n; i++)
                {
                    double t2 = t + step;
                    double c1x = Math.Cos(t) - k * Math.Sin(t), c1y = Math.Sin(t) + k * Math.Cos(t);
                    double c2x = Math.Cos(t2) + k * Math.Sin(t2), c2y = Math.Sin(t2) - k * Math.Cos(t2);
                    SvgPoint Map(double ux, double uy)
                    {
                        double ex = ux * Rx, ey = uy * Ry;
                        return new SvgPoint((float)(cos * ex - sin * ey + cx), (float)(sin * ex + cos * ey + cy));
                    }
                    var end = i == n - 1 ? to : Map(Math.Cos(t2), Math.Sin(t2));
                    CubicTo(Map(c1x, c1y), Map(c2x, c2y), end);
                    t = t2;
                }
            }

            private static double Angle(double ux, double uy, double vx, double vy)
            {
                double a = Math.Atan2(ux * vy - uy * vx, ux * vx + uy * vy);
                return a;
            }

            private void SkipSeparators()
            {
                while (_i < _s.Length && (char.IsWhiteSpace(_s[_i]) || _s[_i] == ',')) _i++;
            }

            private bool Flag()
            {
                SkipSeparators();
                if (_i < _s.Length && (_s[_i] == '0' || _s[_i] == '1')) return _s[_i++] == '1';
                throw new FormatException($"Arc flag expected at {_i} in '{_s}'");
            }

            private float Num()
            {
                SkipSeparators();
                int start = _i;
                if (_i < _s.Length && (_s[_i] == '-' || _s[_i] == '+')) _i++;
                bool dot = false, digits = false;
                while (_i < _s.Length)
                {
                    char c = _s[_i];
                    if (char.IsDigit(c)) digits = true;
                    else if (c == '.' && !dot) dot = true;
                    else break;
                    _i++;
                }
                if (_i < _s.Length && (_s[_i] == 'e' || _s[_i] == 'E'))
                {
                    _i++;
                    if (_i < _s.Length && (_s[_i] == '-' || _s[_i] == '+')) _i++;
                    while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
                }
                if (!digits) throw new FormatException($"Number expected at {start} in '{_s}'");
                return float.Parse(_s.Substring(start, _i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }
    }
}

using System;

namespace Roomfire.Core
{
    /// <summary>
    /// Finds the <see cref="SyncMarker"/> in a camera picture and measures its corners to a fraction of a pixel.
    /// ARKit and ARCore look for it too, but ARCore wants it to fill a quarter of the picture, and a square that fits
    /// on a phone does that only from about 10 cm. This works from arm's length. It keeps its buffers; one thread at a time.
    /// </summary>
    public sealed class MarkerFinder
    {
        private const int Grid = 21;             // samples across the blocks
        private const double Alike = 0.55;       // correlation with the blocks; anything else in a room stays near 0
        private const int SmallestSide = 18;     // pixels

        /// <summary>The corners in the picture, pixels from its top left: the marker's own top left, top right, bottom right, bottom left.</summary>
        public readonly double[] X = new double[4], Y = new double[4];
        /// <summary>How well the blocks matched, 0 to 1.</summary>
        public double Match { get; private set; }

        private readonly double[] _expected = new double[Grid * Grid];
        private int[] _sum = Array.Empty<int>();
        private bool[] _dark = Array.Empty<bool>();
        private int[] _runY = new int[4096], _runA = new int[4096], _runB = new int[4096], _parent = new int[4096], _next = new int[4096], _last = new int[4096];
        private int _runs;
        private double[] _hx = new double[4096], _hy = new double[4096];
        private readonly double[] _qx = new double[4], _qy = new double[4], _h = new double[8];
        private readonly double[] _lineX = new double[4], _lineY = new double[4], _lineU = new double[4], _lineV = new double[4];
        private readonly double[] _px = new double[64], _py = new double[64];

        public MarkerFinder()
        {
            var black = SyncMarker.Draw();
            const int blocks = SyncMarker.Size - 2 * SyncMarker.Inner;
            for (int gy = 0; gy < Grid; gy++)
                for (int gx = 0; gx < Grid; gx++)
                {
                    int x0 = SyncMarker.Inner + gx * blocks / Grid, x1 = SyncMarker.Inner + (gx + 1) * blocks / Grid;
                    int y0 = SyncMarker.Inner + gy * blocks / Grid, y1 = SyncMarker.Inner + (gy + 1) * blocks / Grid;
                    int white = 0;
                    for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++)
                            if (!black[(SyncMarker.Size - 1 - y) * SyncMarker.Size + x]) white++;
                    _expected[gy * Grid + gx] = (double)white / ((x1 - x0) * (y1 - y0));
                }
            Centre(_expected);
        }

        /// <summary>Looks for the marker in a picture of brightness values, the top row first.</summary>
        public bool Find(byte[] luma, int w, int h)
        {
            Match = 0;
            if (w < 32 || h < 32 || luma.Length < w * h) return false;
            Darker(luma, w, h);
            Join(w, h);
            for (int i = 0; i < _runs; i++) // every dark patch, by its first run
            {
                if (_parent[i] != i) continue;
                if (!Quad(i)) continue;
                if (!Measure(luma, w, h) || !Measure(luma, w, h)) continue;
                Compare(luma, w, h);
            }
            return Match >= Alike;
        }

        // ------------------------------------------------------------------ dark patches

        /// <summary>Dark is what is clearly darker than its surroundings, whatever the light.</summary>
        private void Darker(byte[] p, int w, int h)
        {
            int W = w + 1;
            if (_sum.Length < W * (h + 1)) { _sum = new int[W * (h + 1)]; }
            if (_dark.Length < w * h) _dark = new bool[w * h];
            Array.Clear(_sum, 0, W);
            for (int y = 0; y < h; y++)
            {
                int row = 0, at = (y + 1) * W;
                _sum[at] = 0;
                for (int x = 0; x < w; x++)
                {
                    row += p[y * w + x];
                    _sum[at + x + 1] = _sum[at + x + 1 - W] + row;
                }
            }
            int r = w / 14;
            for (int y = 0; y < h; y++)
            {
                int y0 = Math.Max(0, y - r) * W, y1 = Math.Min(h, y + r + 1) * W, rows = (y1 - y0) / W;
                for (int x = 0; x < w; x++)
                {
                    int x0 = Math.Max(0, x - r), x1 = Math.Min(w, x + r + 1);
                    int mean = (_sum[y1 + x1] - _sum[y1 + x0] - _sum[y0 + x1] + _sum[y0 + x0]) / (rows * (x1 - x0));
                    int v = p[y * w + x];
                    _dark[y * w + x] = v < mean - 8 && v * 10 < mean * 9;
                }
            }
        }

        /// <summary>Joins the dark runs of neighbouring rows; every patch is a chain of runs from its first.</summary>
        private void Join(int w, int h)
        {
            _runs = 0;
            int above = 0, aboveEnd = 0;
            for (int y = 0; y < h; y++)
            {
                int start = _runs;
                for (int x = 0; x < w; x++)
                {
                    if (!_dark[y * w + x]) continue;
                    int a = x;
                    while (x < w && _dark[y * w + x]) x++;
                    if (_runs == _runY.Length) Grow();
                    int n = _runs++;
                    _runY[n] = y; _runA[n] = a; _runB[n] = x - 1;
                    _parent[n] = n; _next[n] = -1; _last[n] = n;
                    while (above < aboveEnd && _runB[above] < a - 1) above++;
                    for (int i = above; i < aboveEnd && _runA[i] <= x; i++) Union(i, n);
                }
                above = start;
                aboveEnd = _runs;
            }
        }

        private void Grow()
        {
            int n = _runY.Length * 2;
            Array.Resize(ref _runY, n); Array.Resize(ref _runA, n); Array.Resize(ref _runB, n);
            Array.Resize(ref _parent, n); Array.Resize(ref _next, n); Array.Resize(ref _last, n);
        }

        private int Root(int i)
        {
            while (_parent[i] != i) i = _parent[i] = _parent[_parent[i]];
            return i;
        }

        private void Union(int a, int b)
        {
            a = Root(a); b = Root(b);
            if (a == b) return;
            if (b < a) { int t = a; a = b; b = t; }
            _parent[b] = a;
            _next[_last[a]] = b;
            _last[a] = _last[b];
        }

        // ------------------------------------------------------------------ four corners

        /// <summary>The four corners of a patch, clockwise in the picture, if its outline is a quadrilateral.</summary>
        private bool Quad(int first)
        {
            int minX = int.MaxValue, maxX = 0, minY = int.MaxValue, maxY = 0;
            for (int i = first; i >= 0; i = _next[i])
            {
                minX = Math.Min(minX, _runA[i]); maxX = Math.Max(maxX, _runB[i]);
                minY = Math.Min(minY, _runY[i]); maxY = Math.Max(maxY, _runY[i]);
            }
            int wide = maxX - minX + 1, tall = maxY - minY + 1;
            if (wide < SmallestSide || tall < SmallestSide || wide > tall * 6 || tall > wide * 6) return false;

            // The outline: the convex hull of the ends of its rows, down the right side and up the left.
            if (_hx.Length < 4 * tall + 8) { _hx = new double[4 * tall + 8]; _hy = new double[4 * tall + 8]; }
            var left = _rowMin.Length >= tall ? _rowMin : _rowMin = new int[tall * 2];
            var right = _rowMax.Length >= tall ? _rowMax : _rowMax = new int[tall * 2];
            for (int y = 0; y < tall; y++) { left[y] = int.MaxValue; right[y] = int.MinValue; }
            for (int i = first; i >= 0; i = _next[i])
            {
                int y = _runY[i] - minY;
                left[y] = Math.Min(left[y], _runA[i]); right[y] = Math.Max(right[y], _runB[i]);
            }
            int n = 0;
            for (int y = 0; y < tall; y++) n = Turn(n, 0, right[y], y + minY);
            int bend = n;
            for (int y = tall - 1; y >= 0; y--) n = Turn(n, bend - 1, left[y], y + minY);
            if (n < 4) return false;

            double cx = 0, cy = 0, hull = 0;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                cx += _hx[i]; cy += _hy[i];
                hull += _hx[i] * _hy[j] - _hx[j] * _hy[i];
            }
            cx /= n; cy /= n; hull = Math.Abs(hull) * 0.5;
            // Three corners: the one farthest out, the one farthest from it (seen from the side that is not always the one
            // across), the one farthest from the line between them. The fourth is what sticks out most from that triangle.
            int a = Farthest(n, cx, cy), b = Farthest(n, _hx[a], _hy[a]);
            int c = Outermost(n, a, b, out double one), other = Outermost(n, b, a, out double two);
            if (two > one) c = other;
            if (a == b || Math.Max(one, two) <= 0) return false;
            Order(ref a, ref b); Order(ref b, ref c); Order(ref a, ref b);
            int d = Outermost(n, a, b, out double most), e = Outermost(n, b, c, out double more), f = Outermost(n, c, a, out double last);
            if (more > most) { most = more; d = e; }
            if (last > most) { most = last; d = f; }
            if (most <= 0) return false;
            // The outline runs clockwise in the picture, and so do they in its order.
            Order(ref c, ref d); Order(ref b, ref c); Order(ref a, ref b);
            Set(0, a); Set(1, b); Set(2, c); Set(3, d);
            double area = 0;
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) & 3;
                area += _qx[i] * _qy[j] - _qx[j] * _qy[i];
                double sx = _qx[j] - _qx[i], sy = _qy[j] - _qy[i];
                if (sx * sx + sy * sy < SmallestSide * SmallestSide * 0.5) return false;
            }
            return area * 0.5 > hull * 0.82;
        }

        private int[] _rowMin = new int[256], _rowMax = new int[256];

        private void Set(int i, int hull) { _qx[i] = _hx[hull]; _qy[i] = _hy[hull]; }

        /// <summary>Adds a point to the hull, taking back those that it leaves inside.</summary>
        private int Turn(int n, int keep, double x, double y)
        {
            while (n - keep >= 2)
            {
                double ax = _hx[n - 1] - _hx[n - 2], ay = _hy[n - 1] - _hy[n - 2];
                if (ax * (y - _hy[n - 2]) - ay * (x - _hx[n - 2]) > 0) break;
                n--;
            }
            _hx[n] = x; _hy[n] = y;
            return n + 1;
        }

        private static void Order(ref int a, ref int b)
        {
            if (a > b) { int t = a; a = b; b = t; }
        }

        /// <summary>The point of the hull farthest out to the left of the way from one of its points to another, and twice the area it adds.</summary>
        private int Outermost(int n, int from, int to, out double area)
        {
            double ux = _hx[to] - _hx[from], uy = _hy[to] - _hy[from];
            int best = -1;
            area = 0;
            for (int i = 0; i < n; i++)
            {
                double beyond = uy * (_hx[i] - _hx[from]) - ux * (_hy[i] - _hy[from]);
                if (beyond > area) { area = beyond; best = i; }
            }
            return best;
        }

        private int Farthest(int n, double x, double y)
        {
            int best = 0; double far = -1;
            for (int i = 0; i < n; i++)
            {
                double dx = _hx[i] - x, dy = _hy[i] - y, d = dx * dx + dy * dy;
                if (d > far) { far = d; best = i; }
            }
            return best;
        }

        // ------------------------------------------------------------------ to a fraction of a pixel

        /// <summary>
        /// Puts a straight line through each side, where the picture is half way from the border's black to the paper's
        /// white, and takes the corners from where the lines meet. False when a side has no such edge.
        /// </summary>
        private bool Measure(byte[] p, int w, int h)
        {
            ToPicture(0);
            for (int s = 0; s < 4; s++)
            {
                int e = (s + 1) & 3, before = (s + 3) & 3;
                double dx = _qx[e] - _qx[s], dy = _qy[e] - _qy[s], len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 8) return false;
                double inU = SideU[before] - SideU[s], inV = SideV[before] - SideV[s];
                int count = Math.Max(10, Math.Min(_px.Length, (int)(len / 1.5))), found = 0;
                for (int i = 0; i < count; i++)
                {
                    // From inside the border outwards, as the marker lies in the picture: seen from the side it is
                    // much shallower than it is wide, and so is its border.
                    double along = 0.1 + 0.8 * i / (count - 1);
                    double u = SideU[s] + (SideU[e] - SideU[s]) * along, v = SideV[s] + (SideV[e] - SideV[s]) * along;
                    InPicture(u, v, out double x, out double y);
                    InPicture(u + inU * InBorder, v + inV * InBorder, out double nx, out double ny);
                    nx = x - nx; ny = y - ny;
                    double depth = Math.Sqrt(nx * nx + ny * ny);
                    if (!(depth > 0.2)) continue;
                    nx /= depth; ny /= depth;
                    double inside = Math.Max(1.5, Math.Min(80.0, depth)), outside = Math.Max(2.0, Math.Min(8.0, depth * 1.3));
                    if (Edge(p, w, h, x, y, nx, ny, inside, outside, out double off))
                    {
                        _px[found] = x + nx * off; _py[found] = y + ny * off;
                        found++;
                    }
                }
                if (found < count * 0.7) return false;
                int kept = Line(s, found, double.MaxValue);
                kept = Line(s, kept, Math.Max(0.4, 2.0 * _rms));
                if (kept < found * 0.6) return false;
            }
            for (int s = 0; s < 4; s++)
            {
                int o = (s + 3) & 3; // the side before and this one meet in corner s
                double det = _lineU[o] * _lineV[s] - _lineV[o] * _lineU[s];
                if (Math.Abs(det) < 0.05) return false;
                double t = ((_lineX[s] - _lineX[o]) * _lineV[s] - (_lineY[s] - _lineY[o]) * _lineU[s]) / det;
                double x = _lineX[o] + _lineU[o] * t, y = _lineY[o] + _lineV[o] * t;
                if (x < 1 || y < 1 || x > w - 2 || y > h - 2) return false;
                _qx[s] = x; _qy[s] = y;
            }
            return true;
        }

        private double _rms;
        /// <summary>How deep inside the border a side is measured from: 0.7 of the border's width, in sides of the marker.</summary>
        private const double InBorder = 0.055;
        private static readonly double[] SideU = { 0, 1, 1, 0 }, SideV = { 0, 0, 1, 1 };

        private bool Edge(byte[] p, int w, int h, double x, double y, double nx, double ny, double inside, double outside, out double off)
        {
            const double step = 0.5;
            off = 0;
            int n = (int)((inside + outside) / step) + 1;
            double low = 999, high = -1; int lowAt = 0, highAt = 0;
            for (int i = 0; i < n; i++)
            {
                double at = i * step - inside, v = At(p, w, h, x + nx * at, y + ny * at);
                _profile[i] = v;
                if (v < low) { low = v; lowAt = i; high = -1; } // the paper's white is what comes after the border's black
                if (v > high) { high = v; highAt = i; }
            }
            if (high - low < 20) return false;
            double half = (low + high) * 0.5;
            for (int i = lowAt + 1; i <= highAt; i++)
            {
                if (_profile[i] < half) continue;
                off = (i - 1 + (half - _profile[i - 1]) / (_profile[i] - _profile[i - 1])) * step - inside;
                return true;
            }
            return false;
        }

        private readonly double[] _profile = new double[256];

        /// <summary>The line through the first <paramref name="n"/> points that lie within <paramref name="near"/> of the last one; how many.</summary>
        private int Line(int s, int n, double near)
        {
            int k = 0;
            double mx = 0, my = 0;
            for (int i = 0; i < n; i++)
            {
                if (near < double.MaxValue && Math.Abs((_px[i] - _lineX[s]) * _lineV[s] - (_py[i] - _lineY[s]) * _lineU[s]) > near) continue;
                _px[k] = _px[i]; _py[k] = _py[i];
                mx += _px[k]; my += _py[k];
                k++;
            }
            if (k < 2) return 0;
            mx /= k; my /= k;
            double xx = 0, xy = 0, yy = 0;
            for (int i = 0; i < k; i++)
            {
                double x = _px[i] - mx, y = _py[i] - my;
                xx += x * x; xy += x * y; yy += y * y;
            }
            double angle = 0.5 * Math.Atan2(2 * xy, xx - yy);
            _lineX[s] = mx; _lineY[s] = my; _lineU[s] = Math.Cos(angle); _lineV[s] = Math.Sin(angle);
            double u = _lineU[s], v = _lineV[s];
            _rms = Math.Sqrt(Math.Max(0, (xx * v * v - 2 * xy * u * v + yy * u * u) / k));
            return k;
        }

        private static double At(byte[] p, int w, int h, double x, double y)
        {
            if (!(x >= 0 && y >= 0 && x < w - 1 && y < h - 1)) return 128; // nor what is no number
            int x0 = (int)x, y0 = (int)y;
            double fx = x - x0, fy = y - y0;
            int i = y0 * w + x0;
            return (p[i] * (1 - fx) + p[i + 1] * fx) * (1 - fy) + (p[i + w] * (1 - fx) + p[i + w + 1] * fx) * fy;
        }

        // ------------------------------------------------------------------ is it ours, and which way up

        private readonly double[] _seen = new double[Grid * Grid];

        private void Compare(byte[] p, int w, int h)
        {
            const double from = (double)SyncMarker.Inner / SyncMarker.Size, width = 1 - 2 * from;
            for (int top = 0; top < 4; top++)
            {
                ToPicture(top);
                for (int gy = 0; gy < Grid; gy++)
                    for (int gx = 0; gx < Grid; gx++)
                    {
                        InPicture(from + width * (gx + 0.5) / Grid, from + width * (gy + 0.5) / Grid, out double x, out double y);
                        _seen[gy * Grid + gx] = At(p, w, h, x, y);
                    }
                Centre(_seen);
                double match = 0;
                for (int i = 0; i < _seen.Length; i++) match += _seen[i] * _expected[i];
                if (match <= Match) continue;
                Match = match;
                for (int i = 0; i < 4; i++) { X[i] = _qx[(top + i) & 3]; Y[i] = _qy[(top + i) & 3]; }
            }
        }

        /// <summary>The projection of the unit square (0,0 its top left) onto the four corners, beginning with corner <paramref name="top"/>.</summary>
        private void ToPicture(int top)
        {
            double x0 = _qx[top], y0 = _qy[top], x1 = _qx[(top + 1) & 3], y1 = _qy[(top + 1) & 3];
            double x2 = _qx[(top + 2) & 3], y2 = _qy[(top + 2) & 3], x3 = _qx[(top + 3) & 3], y3 = _qy[(top + 3) & 3];
            double dx1 = x1 - x2, dy1 = y1 - y2, dx2 = x3 - x2, dy2 = y3 - y2, sx = x0 - x1 + x2 - x3, sy = y0 - y1 + y2 - y3;
            double det = dx1 * dy2 - dx2 * dy1;
            double g = (sx * dy2 - dx2 * sy) / det, k = (dx1 * sy - sx * dy1) / det;
            _h[0] = x1 - x0 + g * x1; _h[1] = x3 - x0 + k * x3; _h[2] = x0;
            _h[3] = y1 - y0 + g * y1; _h[4] = y3 - y0 + k * y3; _h[5] = y0;
            _h[6] = g; _h[7] = k;
        }

        /// <summary>Where a point of the unit square is in the picture, by the last <see cref="ToPicture"/>.</summary>
        private void InPicture(double u, double v, out double x, out double y)
        {
            double z = _h[6] * u + _h[7] * v + 1;
            x = (_h[0] * u + _h[1] * v + _h[2]) / z;
            y = (_h[3] * u + _h[4] * v + _h[5]) / z;
        }

        /// <summary>Takes the mean out and makes the length 1, so that a product of two is their correlation.</summary>
        private static void Centre(double[] v)
        {
            double mean = 0, sq = 0;
            for (int i = 0; i < v.Length; i++) mean += v[i];
            mean /= v.Length;
            for (int i = 0; i < v.Length; i++) { v[i] -= mean; sq += v[i] * v[i]; }
            double scale = sq > 1e-9 ? 1 / Math.Sqrt(sq) : 0;
            for (int i = 0; i < v.Length; i++) v[i] *= scale;
        }
    }
}

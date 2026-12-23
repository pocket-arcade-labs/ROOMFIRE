using System;

namespace Roomfire.Core
{
    /// <summary>
    /// Where a square is and how it is turned, from its four corners in a camera picture and the camera's lens data.
    /// Camera space as in the picture: x right, y down, z ahead.
    /// </summary>
    public struct MarkerPose
    {
        /// <summary>Its centre, in the unit of the side's length.</summary>
        public double Tx, Ty, Tz;
        /// <summary>The way to its right-hand edge, and to its bottom; both of length 1.</summary>
        public double Rx, Ry, Rz, Dx, Dy, Dz;
        /// <summary>How far the corners are from where this pose puts them, in pixels.</summary>
        public double Error;
        /// <summary>
        /// A square seen from far away looks almost the same turned the other way. How much worse that second reading
        /// fits (1: just as well), and by how many degrees it is turned from this one.
        /// </summary>
        public double OtherWorse, OtherDegrees;

        /// <summary>Not sure means: the two readings fit alike and are not alike.</summary>
        public bool Sure => OtherDegrees < 4 || OtherWorse > 2.5;

        /// <param name="x">Corners in pixels: top left, top right, bottom right, bottom left.</param>
        /// <param name="fx">Focal length and principal point in pixels of the same picture, from its top left.</param>
        /// <param name="side">The square's side.</param>
        public static bool Solve(double[] x, double[] y, double fx, double fy, double cx, double cy, double side, out MarkerPose pose)
        {
            pose = default;
            if (fx <= 0 || fy <= 0 || side <= 0) return false;
            var u = new double[4]; var v = new double[4];
            for (int i = 0; i < 4; i++) { u[i] = (x[i] - cx) / fx; v[i] = (y[i] - cy) / fy; }
            if (!First(u, v, side, out var a)) return false;
            Refine(ref a, u, v, side);

            // The second reading: tilted as much, but the other way, as seen along the line of sight.
            var b = a;
            double n = Math.Sqrt(a.Tx * a.Tx + a.Ty * a.Ty + a.Tz * a.Tz), sx = a.Tx / n, sy = a.Ty / n, sz = a.Tz / n;
            Mirror(ref b.Rx, ref b.Ry, ref b.Rz, ref b.Dx, ref b.Dy, ref b.Dz, sx, sy, sz);
            Refine(ref b, u, v, side);
            if (b.Error < a.Error) { var t = a; a = b; b = t; }
            double dot = Facing(a, b);
            a.OtherDegrees = Math.Acos(Math.Max(-1, Math.Min(1, dot))) * 180 / Math.PI;
            a.OtherWorse = (b.Error + 1e-7) / (a.Error + 1e-7);
            a.Error *= 0.5 * (fx + fy);
            pose = a;
            return a.Tz > 0 && !double.IsNaN(a.Error) && !double.IsInfinity(a.Error);
        }

        private static double Facing(in MarkerPose a, in MarkerPose b)
        {
            Cross(a.Rx, a.Ry, a.Rz, a.Dx, a.Dy, a.Dz, out double ax, out double ay, out double az);
            Cross(b.Rx, b.Ry, b.Rz, b.Dx, b.Dy, b.Dz, out double bx, out double by, out double bz);
            return ax * bx + ay * by + az * bz;
        }

        private static void Cross(double ax, double ay, double az, double bx, double by, double bz, out double x, out double y, out double z)
        {
            x = ay * bz - az * by; y = az * bx - ax * bz; z = ax * by - ay * bx;
        }

        /// <summary>Turns the square so that its normal lies on the other side of the line of sight.</summary>
        private static void Mirror(ref double rx, ref double ry, ref double rz, ref double dx, ref double dy, ref double dz, double sx, double sy, double sz)
        {
            Cross(rx, ry, rz, dx, dy, dz, out double nx, out double ny, out double nz);
            double cos = nx * sx + ny * sy + nz * sz;
            // The turn that takes n to its mirror image about s: twice the angle between them, about n x s.
            Cross(nx, ny, nz, sx, sy, sz, out double kx, out double ky, out double kz);
            double sin = Math.Sqrt(kx * kx + ky * ky + kz * kz);
            if (sin < 1e-4) return;
            kx /= sin; ky /= sin; kz /= sin;
            double angle = 2 * Math.Atan2(sin, cos);
            Rotate(ref rx, ref ry, ref rz, kx, ky, kz, angle);
            Rotate(ref dx, ref dy, ref dz, kx, ky, kz, angle);
        }

        private static void Rotate(ref double x, ref double y, ref double z, double kx, double ky, double kz, double angle)
        {
            double c = Math.Cos(angle), s = Math.Sin(angle), dot = (kx * x + ky * y + kz * z) * (1 - c);
            Cross(kx, ky, kz, x, y, z, out double px, out double py, out double pz);
            x = x * c + px * s + kx * dot; y = y * c + py * s + ky * dot; z = z * c + pz * s + kz * dot;
        }

        /// <summary>A first pose from the projection that takes the square to its picture.</summary>
        private static bool First(double[] u, double[] v, double side, out MarkerPose p)
        {
            p = default;
            // Eight equations for the eight unknowns of the projection; corners at +-half.
            double half = side * 0.5;
            var m = new double[8, 9];
            for (int i = 0; i < 4; i++)
            {
                double X = i == 1 || i == 2 ? half : -half, Y = i >= 2 ? half : -half;
                int a = 2 * i, b = a + 1;
                m[a, 0] = X; m[a, 1] = Y; m[a, 2] = 1; m[a, 6] = -u[i] * X; m[a, 7] = -u[i] * Y; m[a, 8] = u[i];
                m[b, 3] = X; m[b, 4] = Y; m[b, 5] = 1; m[b, 6] = -v[i] * X; m[b, 7] = -v[i] * Y; m[b, 8] = v[i];
            }
            var h = new double[8];
            if (!Linear(m, 8, h)) return false;
            double n1 = Math.Sqrt(h[0] * h[0] + h[3] * h[3] + h[6] * h[6]), n2 = Math.Sqrt(h[1] * h[1] + h[4] * h[4] + h[7] * h[7]);
            if (n1 < 1e-9 || n2 < 1e-9) return false;
            double s = 2 / (n1 + n2);
            p.Tx = h[2] * s; p.Ty = h[5] * s; p.Tz = s;
            p.Rx = h[0] / n1; p.Ry = h[3] / n1; p.Rz = h[6] / n1;
            p.Dx = h[1] / n2; p.Dy = h[4] / n2; p.Dz = h[7] / n2;
            Square(ref p);
            return true;
        }

        /// <summary>Makes the two directions a right angle again, sharing the correction.</summary>
        private static void Square(ref MarkerPose p)
        {
            double dot = (p.Rx * p.Dx + p.Ry * p.Dy + p.Rz * p.Dz) * 0.5;
            double rx = p.Rx - p.Dx * dot, ry = p.Ry - p.Dy * dot, rz = p.Rz - p.Dz * dot;
            double dx = p.Dx - p.Rx * dot, dy = p.Dy - p.Ry * dot, dz = p.Dz - p.Rz * dot;
            double n = 1 / Math.Sqrt(rx * rx + ry * ry + rz * rz);
            p.Rx = rx * n; p.Ry = ry * n; p.Rz = rz * n;
            dot = p.Rx * dx + p.Ry * dy + p.Rz * dz;
            dx -= p.Rx * dot; dy -= p.Ry * dot; dz -= p.Rz * dot;
            n = 1 / Math.Sqrt(dx * dx + dy * dy + dz * dz);
            p.Dx = dx * n; p.Dy = dy * n; p.Dz = dz * n;
        }

        /// <summary>Moves and turns the pose until the corners fit best (damped least squares).</summary>
        private static void Refine(ref MarkerPose p, double[] u, double[] v, double side)
        {
            double half = side * 0.5, damp = 1e-4, error = Miss(p, u, v, half);
            var m = new double[6, 7]; var step = new double[6]; var j = new double[2, 6];
            for (int round = 0; round < 20; round++)
            {
                Array.Clear(m, 0, m.Length);
                for (int i = 0; i < 4; i++)
                {
                    double X = i == 1 || i == 2 ? half : -half, Y = i >= 2 ? half : -half;
                    double ax = p.Rx * X + p.Dx * Y, ay = p.Ry * X + p.Dy * Y, az = p.Rz * X + p.Dz * Y;
                    double x = ax + p.Tx, y = ay + p.Ty, z = az + p.Tz;
                    if (z < 1e-6) { p.Error = double.MaxValue; return; }
                    double pu = x / z, pv = y / z, k = 1 / z;
                    // A small turn w moves the corner by w x a.
                    j[0, 0] = k * -pu * ay; j[0, 1] = k * (az + pu * ax); j[0, 2] = k * -ay; j[0, 3] = k; j[0, 4] = 0; j[0, 5] = -k * pu;
                    j[1, 0] = k * (-az - pv * ay); j[1, 1] = k * pv * ax; j[1, 2] = k * ax; j[1, 3] = 0; j[1, 4] = k; j[1, 5] = -k * pv;
                    double eu = u[i] - pu, ev = v[i] - pv;
                    for (int r = 0; r < 6; r++)
                    {
                        for (int c = 0; c < 6; c++) m[r, c] += j[0, r] * j[0, c] + j[1, r] * j[1, c];
                        m[r, 6] += j[0, r] * eu + j[1, r] * ev;
                    }
                }
                for (int r = 0; r < 6; r++) m[r, r] *= 1 + damp;
                if (!Linear(m, 6, step)) break;
                var q = p;
                double w = Math.Sqrt(step[0] * step[0] + step[1] * step[1] + step[2] * step[2]);
                if (w > 1e-12)
                {
                    Rotate(ref q.Rx, ref q.Ry, ref q.Rz, step[0] / w, step[1] / w, step[2] / w, w);
                    Rotate(ref q.Dx, ref q.Dy, ref q.Dz, step[0] / w, step[1] / w, step[2] / w, w);
                }
                q.Tx += step[3]; q.Ty += step[4]; q.Tz += step[5];
                double now = q.Tz > 0 ? Miss(q, u, v, half) : double.MaxValue;
                if (now < error)
                {
                    bool done = error - now < 1e-12 * (1 + error);
                    p = q; error = now; damp *= 0.2;
                    if (done) break;
                }
                else
                {
                    damp *= 10;
                    if (damp > 1e6) break;
                }
            }
            Square(ref p);
            p.Error = error;
        }

        private static double Miss(in MarkerPose p, double[] u, double[] v, double half)
        {
            double sum = 0;
            for (int i = 0; i < 4; i++)
            {
                double X = i == 1 || i == 2 ? half : -half, Y = i >= 2 ? half : -half;
                double z = p.Rz * X + p.Dz * Y + p.Tz;
                if (z < 1e-6) return double.MaxValue;
                double du = (p.Rx * X + p.Dx * Y + p.Tx) / z - u[i], dv = (p.Ry * X + p.Dy * Y + p.Ty) / z - v[i];
                sum += du * du + dv * dv;
            }
            return Math.Sqrt(sum / 4);
        }

        /// <summary>Solves n equations given as rows with their right-hand side in column n.</summary>
        private static bool Linear(double[,] m, int n, double[] x)
        {
            for (int c = 0; c < n; c++)
            {
                int best = c;
                for (int r = c + 1; r < n; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[best, c])) best = r;
                if (Math.Abs(m[best, c]) < 1e-14) return false;
                if (best != c)
                    for (int k = c; k <= n; k++) { double t = m[c, k]; m[c, k] = m[best, k]; m[best, k] = t; }
                for (int r = c + 1; r < n; r++)
                {
                    double f = m[r, c] / m[c, c];
                    for (int k = c; k <= n; k++) m[r, k] -= f * m[c, k];
                }
            }
            for (int r = n - 1; r >= 0; r--)
            {
                double s = m[r, n];
                for (int k = r + 1; k < n; k++) s -= m[r, k] * x[k];
                x[r] = s / m[r, r];
            }
            return true;
        }
    }
}

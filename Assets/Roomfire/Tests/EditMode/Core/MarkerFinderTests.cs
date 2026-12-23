using System;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    /// <summary>
    /// Draws what a phone's camera sees of a friend's phone that shows the sync code, blurred and noisy, and checks that
    /// the marker is found where it was put.
    /// </summary>
    public class MarkerFinderTests
    {
        private const double Side = 0.05;
        private static readonly bool[] Black = SyncMarker.Draw();
        private Random _rng;

        private struct Shot
        {
            public byte[] Luma;
            public int W, H;
            public double F, Cx, Cy;
            public double[] T, R, D; // centre, right, down
        }

        private double Next(double from, double to) => from + _rng.NextDouble() * (to - from);

        private double Noise()
        {
            double u = 1 - _rng.NextDouble(), v = _rng.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * v);
        }

        /// <summary>A picture of the phone at a distance, turned (degrees) about its upright and its long axis and in the picture.</summary>
        private Shot Take(int w, int h, double f, double metres, double yaw, double pitch, double roll, bool marker = true)
        {
            double a = yaw * Math.PI / 180, b = pitch * Math.PI / 180, c = roll * Math.PI / 180;
            double[] Turn(double x, double y, double z)
            {
                double x1 = x * Math.Cos(c) - y * Math.Sin(c), y1 = x * Math.Sin(c) + y * Math.Cos(c);          // in the picture
                double y2 = y1 * Math.Cos(b) - z * Math.Sin(b), z2 = y1 * Math.Sin(b) + z * Math.Cos(b);        // leaning
                return new[] { x1 * Math.Cos(a) + z2 * Math.Sin(a), y2, -x1 * Math.Sin(a) + z2 * Math.Cos(a) }; // to the side
            }
            var s = new Shot
            {
                W = w, H = h, F = f, Cx = w * 0.5 + Next(-6, 6), Cy = h * 0.5 + Next(-6, 6),
                R = Turn(1, 0, 0), D = Turn(0, 1, 0), T = new[] { Next(-0.15, 0.15) * metres, Next(-0.12, 0.12) * metres, metres },
            };
            var n = Turn(0, 0, 1);
            double white = Next(170, 245), black = Next(15, 60), wall = Next(60, 150), body = Next(12, 40), off = n[0] * s.T[0] + n[1] * s.T[1] + n[2] * s.T[2];
            var img = new double[w * h];
            const int ss = 3;
            double Look(double x, double y, int px, int py, bool near)
            {
                double u = (x - s.Cx) / f, v = (y - s.Cy) / f, t = off / (n[0] * u + n[1] * v + n[2]);
                double ax = u * t - s.T[0], ay = v * t - s.T[1], az = t - s.T[2];
                double X = ax * s.R[0] + ay * s.R[1] + az * s.R[2], Y = ax * s.D[0] + ay * s.D[1] + az * s.D[2];
                if (t < 0 || Math.Abs(X) > (near ? 0.079 : 0.09) || Math.Abs(Y) > (near ? 0.038 : 0.05))
                    return wall + px * 0.03 + ((px / 37 + py / 23) % 5 == 0 ? 45 : 0);
                if (!near) return -1; // the phone, or close to it: worth a closer look
                if (Math.Abs(X) > 0.074 || Math.Abs(Y) > 0.0335) return body;
                if (!marker || Math.Abs(X) >= Side / 2 || Math.Abs(Y) >= Side / 2) return white;
                return Black[(int)((0.5 - Y / Side) * SyncMarker.Size) * SyncMarker.Size + (int)((0.5 + X / Side) * SyncMarker.Size)] ? black : white;
            }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double sum = Look(x, y, x, y, false);
                    if (sum < 0)
                    {
                        sum = 0;
                        for (int j = 0; j < ss; j++)
                            for (int i = 0; i < ss; i++) sum += Look(x + (i + 0.5) / ss - 0.5, y + (j + 0.5) / ss - 0.5, x, y, true);
                        sum /= ss * ss;
                    }
                    img[y * w + x] = sum;
                }
            s.Luma = Blur(img, w, h, Next(0.6, 1.1));
            return s;
        }

        private byte[] Blur(double[] img, int w, int h, double sigma)
        {
            int r = 3;
            var k = new double[2 * r + 1];
            double sum = 0;
            for (int i = -r; i <= r; i++) sum += k[i + r] = Math.Exp(-i * i / (2 * sigma * sigma));
            var tmp = new double[w * h];
            var o = new byte[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double v = 0;
                    for (int i = -r; i <= r; i++) v += k[i + r] * img[y * w + Math.Max(0, Math.Min(w - 1, x + i))];
                    tmp[y * w + x] = v / sum;
                }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double v = 0;
                    for (int i = -r; i <= r; i++) v += k[i + r] * tmp[Math.Max(0, Math.Min(h - 1, y + i)) * w + x];
                    o[y * w + x] = (byte)Math.Max(0, Math.Min(255, v / sum + 3 * Noise()));
                }
            return o;
        }

        private static double Angle(double[] a, double x, double y, double z) =>
            Math.Acos(Math.Max(-1, Math.Min(1, a[0] * x + a[1] * y + a[2] * z))) * 180 / Math.PI;

        // An Android phone gives the game 640x480; an iPhone 1920x1440, which is halved.
        [TestCase(640, 480, 500, 0.15)]
        [TestCase(640, 480, 500, 0.30)]
        [TestCase(640, 480, 500, 0.45)]
        [TestCase(960, 720, 750, 0.30)]
        [TestCase(960, 720, 750, 0.60)]
        public void TheMarkerIsFoundWhereItIs(int w, int h, double f, double metres)
        {
            _rng = new Random(11);
            var finder = new MarkerFinder();
            const int shots = 5;
            int found = 0, sure = 0;
            double turned = 0;
            for (int i = 0; i < shots; i++)
            {
                var s = Take(w, h, f, metres * Next(0.95, 1.05), Next(-35, 35), Next(-35, 35), Next(-180, 180));
                if (!finder.Find(s.Luma, w, h)) continue;
                found++;
                Assert.IsTrue(MarkerPose.Solve(finder.X, finder.Y, s.F, s.F, s.Cx, s.Cy, Side, out var p));
                if (!p.Sure) continue;
                sure++;
                double dx = p.Tx - s.T[0], dy = p.Ty - s.T[1], dz = p.Tz - s.T[2];
                Assert.Less(Math.Sqrt(dx * dx + dy * dy + dz * dz), 0.02 * metres, "off by more than 2 % of the distance");
                double right = Angle(s.R, p.Rx, p.Ry, p.Rz), down = Angle(s.D, p.Dx, p.Dy, p.Dz);
                Assert.Less(Math.Max(right, down), 8, "turned the wrong way");
                turned += Math.Max(right, down);
            }
            TestContext.WriteLine($"{w}x{h} at {metres:0.00} m: found {found}/{shots}, sure {sure}, turned by {turned / Math.Max(1, sure):0.00} degrees");
            Assert.GreaterOrEqual(found, shots - 1);
            Assert.GreaterOrEqual(sure, shots - 1);
            Assert.Less(turned / sure, 2.5);
        }

        // From there it is much shallower in the picture than it is wide, and so is the border it is measured by.
        [TestCase(0, 58)]
        [TestCase(58, 0)]
        [TestCase(-42, 44)]
        public void TheMarkerIsFoundFromFarAsideToo(double yaw, double pitch)
        {
            _rng = new Random(5);
            var finder = new MarkerFinder();
            for (int i = 0; i < 2; i++)
            {
                var s = Take(960, 720, 750, 0.13, yaw, pitch, i * 97 + 7);
                Assert.IsTrue(finder.Find(s.Luma, s.W, s.H), "not found");
                Assert.IsTrue(MarkerPose.Solve(finder.X, finder.Y, s.F, s.F, s.Cx, s.Cy, Side, out var p));
                double dx = p.Tx - s.T[0], dy = p.Ty - s.T[1], dz = p.Tz - s.T[2];
                Assert.Less(Math.Sqrt(dx * dx + dy * dy + dz * dz), 0.004, "off by more than 4 mm");
                Assert.Less(Math.Max(Angle(s.R, p.Rx, p.Ry, p.Rz), Angle(s.D, p.Dx, p.Dy, p.Dz)), 2, "turned the wrong way");
            }
        }

        [Test]
        public void NothingElseIsTakenForIt()
        {
            _rng = new Random(3);
            var finder = new MarkerFinder();
            for (int i = 0; i < 4; i++)
            {
                var s = Take(640, 480, 500, Next(0.12, 0.6), Next(-30, 30), Next(-30, 30), Next(-180, 180), marker: false);
                Assert.IsFalse(finder.Find(s.Luma, s.W, s.H), "a white screen matched by " + finder.Match);
            }
        }
    }
}

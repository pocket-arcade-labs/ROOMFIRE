using System;

namespace Roomfire.Core
{
    /// <summary>Minimal engine-free vector for host-side geometry.</summary>
    public struct V3
    {
        public float X, Y, Z;
        public V3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator *(V3 a, float s) => new V3(a.X * s, a.Y * s, a.Z * s);
        public static float Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public float Length => (float)Math.Sqrt(X * X + Y * Y + Z * Z);
        public static V3 Lerp(V3 a, V3 b, float t) => new V3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
    }

    /// <summary>One sample of a player's device pose in shared-origin space.</summary>
    public struct PoseSample
    {
        public double Time;
        public V3 Position;   // device (≈ eyes)
        public V3 Forward;    // device forward, flattened by the reader where needed
    }

    /// <summary>
    /// Host-side pose history per player (1 s at 30 Hz) and the capsule hit test used to validate
    /// shot claims at the shooter's render time (spec §5.3: rewind ≤ 150 ms).
    /// </summary>
    public sealed class PoseHistory
    {
        public const int Capacity = 32;
        public const double MaxRewind = 0.15;

        private readonly PoseSample[] _buf = new PoseSample[Capacity];
        private int _head, _count;

        public int Count => _count;
        public PoseSample Latest => _count == 0 ? default : _buf[(_head - 1 + Capacity) % Capacity];

        public void Add(in PoseSample s)
        {
            if (_count > 0 && s.Time <= Latest.Time) return; // out of order (unreliable channel)
            _buf[_head] = s;
            _head = (_head + 1) % Capacity;
            if (_count < Capacity) _count++;
        }

        public void Clear() { _head = 0; _count = 0; }

        /// <summary>Pose at <paramref name="time"/>, clamped to [now - MaxRewind, latest], interpolated.</summary>
        public bool Sample(double time, double now, out PoseSample result)
        {
            result = default;
            if (_count == 0) return false;
            var latest = Latest;
            double t = Math.Max(time, now - MaxRewind);
            if (t >= latest.Time) { result = latest; return true; }
            for (int i = 1; i < _count; i++)
            {
                var newer = _buf[(_head - i + Capacity) % Capacity];
                var older = _buf[(_head - i - 1 + Capacity) % Capacity];
                if (older.Time <= t)
                {
                    float k = (float)((t - older.Time) / Math.Max(1e-6, newer.Time - older.Time));
                    result = new PoseSample { Time = t, Position = V3.Lerp(older.Position, newer.Position, k), Forward = V3.Lerp(older.Forward, newer.Forward, k) };
                    return true;
                }
            }
            result = _buf[(_head - _count + Capacity) % Capacity]; // older than history: oldest
            return true;
        }
    }

    public static class PlayerCapsule
    {
        public const float Radius = 0.25f;
        /// <summary>Tighter capsule when the shooter's device cannot confirm a body (spec §5.3.5).</summary>
        public const float RadiusUnconfirmed = 0.2f;
        public const float HeadClearance = 0.25f;
        /// <summary>The phone is held in front of the body: the body axis sits this far behind it.</summary>
        public const float BodyBehindDevice = 0.2f;
        /// <summary>Extra tolerance for pose sync and tracking error.</summary>
        public const float Tolerance = 0.12f;

        /// <summary>Capsule axis for a player standing on <paramref name="floorY"/>.</summary>
        public static void Axis(in PoseSample pose, float floorY, out V3 bottom, out V3 top)
        {
            var f = new V3(pose.Forward.X, 0f, pose.Forward.Z);
            float len = f.Length;
            var back = len > 1e-4f ? f * (-BodyBehindDevice / len) : new V3(0f, 0f, 0f);
            var c = pose.Position + back;
            bottom = new V3(c.X, floorY, c.Z);
            top = new V3(c.X, pose.Position.Y + HeadClearance, c.Z);
        }

        /// <summary>
        /// Ray vs capsule: true and the distance along the ray when the ray passes within
        /// radius (+ tolerance) of the axis segment, in front of the origin, within maxDistance.
        /// </summary>
        public static bool Raycast(V3 origin, V3 dir, float maxDistance, V3 bottom, V3 top, float radius, out float distance)
        {
            distance = 0f;
            float r = radius + Tolerance;
            // Closest points between ray (origin + s·dir) and segment (bottom + t·axis).
            V3 u = dir, v = top - bottom, w = origin - bottom;
            float a = V3.Dot(u, u), b = V3.Dot(u, v), c = V3.Dot(v, v), d = V3.Dot(u, w), e = V3.Dot(v, w);
            float den = a * c - b * b;
            float s, t;
            if (den < 1e-8f) { s = 0f; t = c > 1e-8f ? e / c : 0f; }
            else { s = (b * e - c * d) / den; t = (a * e - b * d) / den; }
            t = Math.Max(0f, Math.Min(1f, t));
            // Re-project s for the clamped t.
            s = Math.Max(0f, V3.Dot((bottom + v * t) - origin, u) / Math.Max(a, 1e-8f));
            V3 pr = origin + u * s, ps = bottom + v * t;
            float dist = (pr - ps).Length;
            if (dist > r || s > maxDistance) return false;
            distance = s * (float)Math.Sqrt(a);
            return true;
        }
    }
}

namespace Roomfire.Core
{
    /// <summary>
    /// Host-side hit check for a shot claim (spec §5.3.4). The ray is the shooter's own pose at
    /// the shot time from the host's pose history, never a ray the client sent; the target is its
    /// capsule rewound to the time the shooter saw it (≤ 150 ms). The two times differ because the
    /// shooter's aim is live while remote players are drawn from an interpolation buffer.
    /// Returns the distance the host measured.
    /// </summary>
    public static class ShotResolver
    {
        public static bool Resolve(PoseHistory shooter, PoseHistory target, double shotTime, double now, float floorY,
            float maxRange, bool bodyCheckAvailable, out float distance)
            => Resolve(shooter, target, shotTime, shotTime, now, floorY, maxRange, bodyCheckAvailable, out distance);

        public static bool Resolve(PoseHistory shooter, PoseHistory target, double shooterTime, double targetTime, double now,
            float floorY, float maxRange, bool bodyCheckAvailable, out float distance)
        {
            distance = 0f;
            if (shooter == null || target == null || shooter.Count == 0 || target.Count == 0) return false;
            if (!shooter.Sample(shooterTime, now, out var s) || !target.Sample(targetTime, now, out var t)) return false;
            float flen = s.Forward.Length;
            if (flen < 1e-4f) return false;
            var dir = s.Forward * (1f / flen);
            PlayerCapsule.Axis(in t, floorY, out var bottom, out var top);
            float radius = bodyCheckAvailable ? PlayerCapsule.Radius : PlayerCapsule.RadiusUnconfirmed;
            return PlayerCapsule.Raycast(s.Position, dir, maxRange > 0f ? maxRange : 100f, bottom, top, radius, out distance);
        }
    }
}

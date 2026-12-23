using System;

namespace Roomfire.Core
{
    /// <summary>
    /// Several looks at the sync code, until they agree on where the origin is on this phone. The host's phone is in a
    /// hand and moves meanwhile, so each look is kept with where the host said the code was just then.
    /// </summary>
    public sealed class OriginLooks
    {
        /// <summary>How far the looks may be from their mean, metres and degrees.</summary>
        public const float Near = 0.03f, NearDegrees = 3f;

        private readonly V3[] _here, _shared;
        private readonly double[] _yaw;
        private int _next;

        public int Count { get; private set; }

        public OriginLooks(int needed)
        {
            _here = new V3[needed];
            _shared = new V3[needed];
            _yaw = new double[needed];
        }

        public void Clear() { Count = 0; _next = 0; }

        /// <summary>
        /// Adds a look: where the code is and which way it faces (degrees) on this phone, and in the shared space. True
        /// once there are enough and the last ones agree; then <paramref name="origin"/> and <paramref name="yaw"/> say
        /// where the shared space begins on this phone and which way it is turned.
        /// </summary>
        public bool Add(V3 here, float yawHere, V3 shared, float yawShared, out V3 origin, out float yaw)
        {
            origin = default;
            yaw = 0f;
            _here[_next] = here;
            _shared[_next] = shared;
            _yaw[_next] = (yawHere - yawShared) * Math.PI / 180;
            _next = (_next + 1) % _here.Length;
            if (Count < _here.Length) Count++;
            if (Count < _here.Length) return false;

            double sin = 0, cos = 0;
            for (int i = 0; i < Count; i++) { sin += Math.Sin(_yaw[i]); cos += Math.Cos(_yaw[i]); }
            double turn = Math.Atan2(sin, cos), s = Math.Sin(turn), c = Math.Cos(turn);
            double x = 0, y = 0, z = 0;
            for (int i = 0; i < Count; i++)
            {
                var at = Origin(i, s, c);
                x += at.X; y += at.Y; z += at.Z;
            }
            x /= Count; y /= Count; z /= Count;
            for (int i = 0; i < Count; i++)
            {
                var at = Origin(i, s, c);
                double dx = at.X - x, dy = at.Y - y, dz = at.Z - z, off = Math.IEEERemainder(_yaw[i] - turn, 2 * Math.PI) * 180 / Math.PI;
                if (dx * dx + dy * dy + dz * dz > Near * Near || Math.Abs(off) > NearDegrees) return false;
            }
            origin = new V3((float)x, (float)y, (float)z);
            yaw = (float)(turn * 180 / Math.PI);
            return true;
        }

        /// <summary>Where one look puts the origin, with the turn that all of them give together.</summary>
        private V3 Origin(int i, double sin, double cos)
        {
            V3 h = _here[i], s = _shared[i];
            return new V3((float)(h.X - (s.X * cos + s.Z * sin)), h.Y - s.Y, (float)(h.Z - (s.Z * cos - s.X * sin)));
        }
    }
}

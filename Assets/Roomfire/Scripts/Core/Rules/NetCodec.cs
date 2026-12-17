using System;

namespace Roomfire.Core
{
    /// <summary>
    /// Bit packing for the LAN protocol, engine-free so it is unit-tested. Positions are millimetres
    /// in 16 bits per axis (±32.7 m, room scale); rotations use smallest-three in 32 bits
    /// (≈0.1° error). A full pose is 10 bytes.
    /// </summary>
    public static class NetCodec
    {
        public const float PositionRange = 32.767f;
        private const float RotScale = 511f / 0.70710678f; // 10 bits signed over ±1/√2

        public static short PackPosition(float metres)
        {
            float mm = Math.Max(-PositionRange, Math.Min(PositionRange, metres)) * 1000f;
            return (short)Math.Round(mm);
        }

        public static float UnpackPosition(short v) => v / 1000f;

        /// <summary>Smallest-three: drop the largest component (2-bit index), 3 × 10-bit others.</summary>
        public static uint PackRotation(float x, float y, float z, float w)
        {
            float ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z), aw = Math.Abs(w);
            int largest = 0;
            float max = ax;
            if (ay > max) { largest = 1; max = ay; }
            if (az > max) { largest = 2; max = az; }
            if (aw > max) { largest = 3; }
            float sign = (largest == 0 ? x : largest == 1 ? y : largest == 2 ? z : w) < 0f ? -1f : 1f;
            float a, b, c;
            switch (largest)
            {
                case 0: a = y; b = z; c = w; break;
                case 1: a = x; b = z; c = w; break;
                case 2: a = x; b = y; c = w; break;
                default: a = x; b = y; c = z; break;
            }
            return ((uint)largest << 30) | (Q(a * sign) << 20) | (Q(b * sign) << 10) | Q(c * sign);
        }

        public static void UnpackRotation(uint packed, out float x, out float y, out float z, out float w)
        {
            int largest = (int)(packed >> 30);
            float a = D((packed >> 20) & 0x3FF), b = D((packed >> 10) & 0x3FF), c = D(packed & 0x3FF);
            float d = (float)Math.Sqrt(Math.Max(0f, 1f - a * a - b * b - c * c));
            switch (largest)
            {
                case 0: x = d; y = a; z = b; w = c; break;
                case 1: x = a; y = d; z = b; w = c; break;
                case 2: x = a; y = b; z = d; w = c; break;
                default: x = a; y = b; z = c; w = d; break;
            }
        }

        private static uint Q(float v)
        {
            int q = (int)Math.Round(Math.Max(-1f, Math.Min(1f, v / 0.70710678f)) * 511f);
            return (uint)(q + 511) & 0x3FF;
        }

        private static float D(uint q) => ((int)q - 511) / RotScale;

        /// <summary>Health 0..255 in one byte (players have 100 HP; Breacher-style values clamp).</summary>
        public static byte PackHealth(float hp) => (byte)Math.Max(0, Math.Min(255, (int)Math.Ceiling(hp)));
    }
}

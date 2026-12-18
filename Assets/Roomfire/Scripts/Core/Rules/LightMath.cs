using System;

namespace Roomfire.Core
{
    /// <summary>
    /// Engine-free maths behind the AR light estimate and the weapon shading tier (DECISIONS 64, 65),
    /// kept here so it is unit tested. Spherical harmonics use Unity's SphericalHarmonicsL2 layout for
    /// one colour channel, nine coefficients already multiplied by their basis constants, so the
    /// shader evaluates exactly:
    /// f(n) = c0 + c1 y + c2 z + c3 x + c4 xy + c5 yz + c6 (3z^2 - 1) + c7 xz + c8 (x^2 - y^2).
    /// Nothing here allocates.
    /// </summary>
    public static class LightMath
    {
        /// <summary>averageBrightness of a normally lit room (ARKit 1000 lm; ARCore pixel intensity about 0.5). Light level 1.</summary>
        public const float NominalBrightness = 0.5f;
        public const float MinLevel = 0.05f;
        public const float MaxLevel = 2f;

        /// <summary>Ambient irradiance at light level 1, neutral tint: facing the ceiling and facing the floor. Horizon is their mean.</summary>
        public const float AmbientUp = 0.50f;
        public const float AmbientDown = 0.20f;

        /// <summary>
        /// Reflection intensity of the generated interior cubemap = clamp(level, these) (DECISIONS 67).
        /// The cubemap is normalised to the camera frame of a room at level 1, so the level scales it
        /// to the room; the ceiling of 1 keeps a bright room's reflection at the frame's brightness,
        /// the floor keeps a little shape on metal in a very dark room.
        /// </summary>
        public const float MinReflection = 0.1f;
        public const float MaxReflection = 1f;

        /// <summary>Smallest luminance the reflection tint divides by, so a deep-red estimate cannot blow it up (at most 4x).</summary>
        public const float MinTintLuminance = 0.25f;

        /// <summary>
        /// How much of the light's colour the interior reflection keeps (DECISIONS 71): the tint is
        /// lerp(white, T / luminance(T), this). The camera's white balance already pulls a warm room
        /// towards neutral, and at 1 the dark weapon tops read as brown plastic.
        /// </summary>
        public const float ReflectionTintSaturation = 0.3f;

        /// <summary>Memory from which the Auto shading tier picks high (MB; a "6 GB" phone reports a little under 6144).</summary>
        public const int HighTierMinMemoryMb = 5500;

        /// <summary>Light level from AR Foundation's averageBrightness: 1 at <see cref="NominalBrightness"/>.</summary>
        public static float LevelFromBrightness(float brightness)
        {
            float l = brightness / NominalBrightness;
            return l < MinLevel ? MinLevel : l > MaxLevel ? MaxLevel : l;
        }

        /// <summary>
        /// The interior gradient as SH coefficients 0 and 1 (all others zero), per unit tint:
        /// f(n) = <paramref name="c0"/> + <paramref name="c1"/> n.y, which is AmbientUp x level facing up
        /// and AmbientDown x level facing down.
        /// </summary>
        public static void InteriorGradient(float level, out float c0, out float c1)
        {
            c0 = 0.5f * (AmbientUp + AmbientDown) * level;
            c1 = 0.5f * (AmbientUp - AmbientDown) * level;
        }

        /// <summary>Scales a colour so its largest channel is 1 (a pure tint); white if it is black.</summary>
        public static void NormalizeTint(ref float r, ref float g, ref float b)
        {
            float m = Math.Max(r, Math.Max(g, b));
            if (m > 1e-4f) { r /= m; g /= m; b /= m; }
            else { r = g = b = 1f; }
        }

        /// <summary>Reflection intensity of the interior cubemap at a light level: clamp(level, MinReflection, MaxReflection).</summary>
        public static float ReflectionIntensity(float level) =>
            level < MinReflection ? MinReflection : level > MaxReflection ? MaxReflection : level;

        /// <summary>
        /// The light tint at unit luminance (Rec. 709 weights), desaturated towards white by
        /// <see cref="ReflectionTintSaturation"/>, for the interior reflection: it carries part of the
        /// room light's colour and the level its brightness (a 3600 K estimate gives 1.16, 0.97, 0.83;
        /// at full saturation it would be 1.53, 0.90, 0.43). Luminance below
        /// <see cref="MinTintLuminance"/> is taken as that.
        /// </summary>
        public static void ReflectionTint(ref float r, ref float g, ref float b)
        {
            float y = 0.2126f * r + 0.7152f * g + 0.0722f * b;
            if (y < MinTintLuminance) y = MinTintLuminance;
            const float s = ReflectionTintSaturation;
            r = 1f + s * (r / y - 1f); g = 1f + s * (g / y - 1f); b = 1f + s * (b / y - 1f);
        }

        /// <summary>The Auto tier rule: high tier from <see cref="HighTierMinMemoryMb"/> of memory.</summary>
        public static bool AutoPicksHighTier(int systemMemoryMb) => systemMemoryMb >= HighTierMinMemoryMb;

        /// <summary>Evaluates nine coefficients (one channel) in direction (x, y, z), which should be unit length.</summary>
        public static float EvaluateSh(float[] c, int offset, float x, float y, float z) =>
            c[offset] + c[offset + 1] * y + c[offset + 2] * z + c[offset + 3] * x +
            c[offset + 4] * x * y + c[offset + 5] * y * z + c[offset + 6] * (3f * z * z - 1f) +
            c[offset + 7] * x * z + c[offset + 8] * (x * x - y * y);

        /// <summary>
        /// Rotates one channel's nine coefficients in place by the rotation matrix <paramref name="r"/>
        /// (row-major 3x3: r[3 * row + column]), so that the result evaluated at R n equals the input
        /// evaluated at n. Band 0 is unchanged, band 1 is the vector (c3, c1, c2) rotated, and band 2 is
        /// the traceless quadratic form n^T M n turned into R M R^T.
        /// </summary>
        public static void RotateSh(float[] c, int offset, float[] r)
        {
            // Band 1: (x, y, z) = (c3, c1, c2).
            float vx = c[offset + 3], vy = c[offset + 1], vz = c[offset + 2];
            c[offset + 3] = r[0] * vx + r[1] * vy + r[2] * vz;
            c[offset + 1] = r[3] * vx + r[4] * vy + r[5] * vz;
            c[offset + 2] = r[6] * vx + r[7] * vy + r[8] * vz;

            // Band 2 as a symmetric matrix M with f2(n) = n^T M n on the unit sphere.
            float c4 = c[offset + 4], c5 = c[offset + 5], c6 = c[offset + 6], c7 = c[offset + 7], c8 = c[offset + 8];
            float mxx = c8 - c6, myy = -c8 - c6, mzz = 2f * c6;
            float mxy = 0.5f * c4, myz = 0.5f * c5, mxz = 0.5f * c7;

            // A = R M (row-major), then M' = A R^T.
            float a00 = r[0] * mxx + r[1] * mxy + r[2] * mxz;
            float a01 = r[0] * mxy + r[1] * myy + r[2] * myz;
            float a02 = r[0] * mxz + r[1] * myz + r[2] * mzz;
            float a10 = r[3] * mxx + r[4] * mxy + r[5] * mxz;
            float a11 = r[3] * mxy + r[4] * myy + r[5] * myz;
            float a12 = r[3] * mxz + r[4] * myz + r[5] * mzz;
            float a20 = r[6] * mxx + r[7] * mxy + r[8] * mxz;
            float a21 = r[6] * mxy + r[7] * myy + r[8] * myz;
            float a22 = r[6] * mxz + r[7] * myz + r[8] * mzz;

            float nxx = a00 * r[0] + a01 * r[1] + a02 * r[2];
            float nyy = a10 * r[3] + a11 * r[4] + a12 * r[5];
            float nzz = a20 * r[6] + a21 * r[7] + a22 * r[8];
            float nxy = a00 * r[3] + a01 * r[4] + a02 * r[5];
            float nyz = a10 * r[6] + a11 * r[7] + a12 * r[8];
            float nxz = a00 * r[6] + a01 * r[7] + a02 * r[8];

            c[offset + 4] = 2f * nxy;
            c[offset + 5] = 2f * nyz;
            c[offset + 6] = 0.5f * nzz;
            c[offset + 7] = 2f * nxz;
            c[offset + 8] = 0.5f * (nxx - nyy);
        }

        /// <summary>True when <paramref name="a"/> and <paramref name="b"/> differ by more than <paramref name="epsilon"/>.</summary>
        public static bool Changed(float a, float b, float epsilon) => Math.Abs(a - b) > epsilon;
    }
}

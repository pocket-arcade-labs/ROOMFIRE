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
        /// <summary>averageBrightness of a normally lit room (ARCore pixel intensity about 0.5). Light level 1.</summary>
        public const float NominalBrightness = 0.5f;
        /// <summary>ARKit's ambient intensity of a neutrally lit room, in lumens (1000 is neutral). Light level 1.</summary>
        public const float NominalLumens = 1000f;

        /// <summary>
        /// The light level stays within one stop of a normally lit room (DECISIONS 99). The camera's auto
        /// exposure keeps the feed near its normal brightness in a dim or a bright room, so a level far from
        /// 1 leaves the weapon black, or blown out, against the feed. The range holds until device
        /// telemetry shows how the estimate and the exposure move together.
        /// </summary>
        public const float MinLevel = 0.5f;
        public const float MaxLevel = 2f;

        /// <summary>
        /// Time constant of the estimate's smoothing in seconds (DECISIONS 99): a step in the room light
        /// is 63% through in this time and 94% through in a second, and a flickering estimate does not
        /// pulse the shading.
        /// </summary>
        public const float SmoothingSeconds = 0.35f;

        /// <summary>
        /// Main light intensity per unit of the reported main light's level (ARCore Environmental HDR:
        /// averageMainLightBrightness / NominalBrightness). It makes the intensity that brightness itself,
        /// AR Foundation's own scale (its simulated camera reports a Unity light of intensity I as brightness
        /// I), within the level's one-stop range.
        /// </summary>
        public const float ReportedLightPerLevel = NominalBrightness;

        /// <summary>
        /// The room's light where the platform reports only its level, and before any report: a soft light over
        /// the player's shoulder (Euler pitch and yaw, degrees) of this intensity per unit of level, and an
        /// ambient irradiance facing the ceiling and facing the floor (the horizon is their mean), all at a
        /// neutral tint. Together, per unit of level: 0.78 on a surface facing up, 0.24 facing down, 0.65 on
        /// the lit side and 0.30 on the other. In 17 real rooms exposed as a phone would expose them the
        /// medians are 0.56, 0.23, 0.86 and 0.24 (tools/lighting/measure_rooms.py, DECISIONS 152).
        /// </summary>
        public const float RoomLightPerLevel = 0.55f;
        public const float RoomLightPitch = 50f;
        public const float RoomLightYaw = -30f;
        public const float AmbientUp = 0.36f;
        public const float AmbientDown = 0.24f;

        /// <summary>
        /// Reflection intensity of the generated interior cubemap = clamp(level, these) (DECISIONS 67).
        /// The cubemap holds a room at level 1, its lights included, so the level scales it to the room;
        /// the ceiling of 1 keeps a bright room's reflection at the frame's brightness, the floor keeps a
        /// little shape on metal in a very dark room.
        /// </summary>
        public const float MinReflection = 0.1f;
        public const float MaxReflection = 1f;

        /// <summary>Smallest luminance the room tint divides by, so a deep-red estimate cannot blow it up (at most 4x).</summary>
        public const float MinTintLuminance = 0.25f;

        /// <summary>
        /// How much of the reported light's colour the game's light keeps (DECISIONS 71, 152): the tint is
        /// lerp(white, T / luminance(T), this). The camera's white balance pulls a warm room towards
        /// neutral, so the full colour would leave the weapon browner than the picture round it. In the
        /// measured rooms, with no white balance, the light held three quarters of the picture's own cast.
        /// </summary>
        public const float TintSaturation = 0.5f;

        /// <summary>
        /// Memory from which the Auto shading tier picks high when the GPU is not one
        /// <see cref="ShadingTierRules"/> knows (MB; a "6 GB" phone reports a little under 6144).
        /// </summary>
        public const int HighTierMinMemoryMb = 5500;

        /// <summary>Light level from AR Foundation's averageBrightness: 1 at <see cref="NominalBrightness"/>, within <see cref="MinLevel"/>..<see cref="MaxLevel"/>.</summary>
        public static float LevelFromBrightness(float brightness) => ClampLevel(brightness / NominalBrightness);

        /// <summary>Light level from ARKit's ambient intensity in lumens: 1 at <see cref="NominalLumens"/>, within <see cref="MinLevel"/>..<see cref="MaxLevel"/>.</summary>
        public static float LevelFromLumens(float lumens) => ClampLevel(lumens / NominalLumens);

        /// <summary>A level held within <see cref="MinLevel"/>..<see cref="MaxLevel"/>; NaN reads as 1.</summary>
        public static float ClampLevel(float level) =>
            float.IsNaN(level) ? 1f : level < MinLevel ? MinLevel : level > MaxLevel ? MaxLevel : level;

        /// <summary>
        /// Where the light level comes from, per platform: ARKit reports the ambient intensity in lumens
        /// (iPhone), ARCore's ambient-intensity mode a pixel brightness, ARCore's Environmental HDR mode
        /// only the main light. AR Foundation fills averageBrightness and averageIntensityInLumens from
        /// each other (lumens = brightness x 2000), so which one the provider reported itself is told
        /// by its descriptor (<see cref="LightReading.LumensNative"/>).
        /// </summary>
        public static LevelSource PickLevel(in LightReading r, out float level) => PickLevel(r, out level, out _);

        /// <summary>
        /// <see cref="PickLevel(in LightReading, out float)"/>, also giving the level before the one-stop
        /// clamp (<paramref name="rawLevel"/>; 1 when nothing is reported), which sets the grain: the feed's
        /// sensor noise follows the real room, not the clamped shading.
        /// </summary>
        public static LevelSource PickLevel(in LightReading r, out float level, out float rawLevel)
        {
            bool lumens = !float.IsNaN(r.Lumens), brightness = !float.IsNaN(r.Brightness);
            LevelSource source;
            if (lumens && (r.LumensNative || !brightness))
            {
                rawLevel = r.Lumens / NominalLumens;
                source = LevelSource.Lumens;
            }
            else if (brightness)
            {
                rawLevel = r.Brightness / NominalBrightness;
                source = LevelSource.Brightness;
            }
            else if (!float.IsNaN(r.MainLightBrightness))
            {
                rawLevel = r.MainLightBrightness / NominalBrightness;
                source = LevelSource.MainLight;
            }
            else
            {
                rawLevel = 1f;
                source = LevelSource.None;
            }
            if (float.IsNaN(rawLevel) || float.IsInfinity(rawLevel)) rawLevel = 1f;
            level = ClampLevel(rawLevel);
            return source;
        }

        /// <summary>The weapon grain's darkness from the unclamped level: 0 in a normally lit room or brighter, towards 1 in the dark.</summary>
        public static float DarknessFromLevel(float rawLevel) =>
            rawLevel >= 1f ? 0f : rawLevel <= 0f ? 1f : 1f - rawLevel;

        /// <summary>
        /// Main light intensity from the reported main light (ARCore Environmental HDR):
        /// <see cref="ReportedLightPerLevel"/> x its level, which is the reported brightness within one stop of a half.
        /// </summary>
        public static float ReportedLightIntensity(float mainLightBrightness) =>
            ReportedLightPerLevel * LevelFromBrightness(mainLightBrightness);

        /// <summary>Share of the way to the target the smoothed estimate moves in <paramref name="dt"/> seconds.</summary>
        public static float SmoothingFactor(float dt) =>
            dt <= 0f ? 0f : 1f - (float)Math.Exp(-dt / SmoothingSeconds);

        /// <summary>Mean irradiance of the interior gradient at level 1 (its coefficient 0): the neutral ambient.</summary>
        public const float NeutralAmbient = 0.5f * (AmbientUp + AmbientDown);

        /// <summary>
        /// Scale for reported ambient harmonics whose band-0 luminance is <paramref name="dcLuminance"/>,
        /// so that it lands within one stop of <see cref="NeutralAmbient"/> (the same range as the
        /// level); 1 inside that range. Zero when the value is not positive: such harmonics are not
        /// used, the interior gradient stands in.
        /// </summary>
        public static float AmbientStopScale(float dcLuminance)
        {
            if (!(dcLuminance > 1e-5f)) return 0f;
            float lo = NeutralAmbient * MinLevel, hi = NeutralAmbient * MaxLevel;
            return dcLuminance < lo ? lo / dcLuminance : dcLuminance > hi ? hi / dcLuminance : 1f;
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
        /// The room light's tint from a reported colour of any brightness (linear), the same for the main
        /// light, the ambient and the interior reflection: at unit luminance (Rec. 709 weights), so that the
        /// level alone sets the brightness, and part of the way to white by <see cref="TintSaturation"/>.
        /// A 3600 K estimate gives 1.26, 0.95, 0.72. Scaling the largest channel to 1 instead, as before
        /// DECISIONS 152, took a third of the light away under a warm lamp. White if the colour is black.
        /// </summary>
        public static void RoomTint(ref float r, ref float g, ref float b)
        {
            NormalizeTint(ref r, ref g, ref b);
            float y = 0.2126f * r + 0.7152f * g + 0.0722f * b;
            if (y < MinTintLuminance) y = MinTintLuminance;
            const float s = TintSaturation;
            r = 1f + s * (r / y - 1f); g = 1f + s * (g / y - 1f); b = 1f + s * (b / y - 1f);
        }

        /// <summary>The memory fallback of the Auto tier: high from <see cref="HighTierMinMemoryMb"/> of memory.</summary>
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

    /// <summary>Which reported value the light level was taken from (<see cref="LightMath.PickLevel(in LightReading, out float)"/>).</summary>
    public enum LevelSource : byte { None = 0, Lumens = 1, Brightness = 2, MainLight = 3 }

    /// <summary>
    /// The level inputs of one camera frame's light estimate, as AR Foundation hands them over; NaN where
    /// the platform reported nothing.
    /// </summary>
    public struct LightReading
    {
        /// <summary>averageIntensityInLumens.</summary>
        public float Lumens;
        /// <summary>averageBrightness.</summary>
        public float Brightness;
        /// <summary>averageMainLightBrightness (AR Foundation derives it from the main light's lumens / 2000).</summary>
        public float MainLightBrightness;
        /// <summary>The provider reports lumens itself (ARKit); otherwise AR Foundation derived them from the brightness.</summary>
        public bool LumensNative;

        public static LightReading None => new LightReading { Lumens = float.NaN, Brightness = float.NaN, MainLightBrightness = float.NaN };
    }
}

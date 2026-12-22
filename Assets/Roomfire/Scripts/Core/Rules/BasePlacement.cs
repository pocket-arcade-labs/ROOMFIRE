namespace Roomfire.Core
{
    /// <summary>
    /// Where the host may put the two bases (spec §5.5, DECISIONS 144): on the floor the camera points at, within
    /// reach of the eye, and so far apart that one can stand between them. Whoever is down has to walk into their
    /// base, so it must be a spot in the room and not one behind a wall.
    /// </summary>
    public static class BasePlacement
    {
        /// <summary>Between the middles of the two (m): half a metre of floor is left between the circles.</summary>
        public const float MinApart = ObjectiveLayout.BaseRadius * 2f + 0.5f;
        /// <summary>From the eye (m).</summary>
        public const float Reach = 8f;
        /// <summary>What stands this much nearer to the eye than the floor behind it is in the way (m).</summary>
        public const float InTheWay = 0.35f;

        public enum Verdict : byte { Fits, NoFloor, TooFar, TooClose }

        /// <summary>
        /// Where a look meets the floor at height <paramref name="floorY"/>, and whether a base may stand there.
        /// <paramref name="seen"/> is how far away the first real thing on that look is, or 0 when nothing is known.
        /// </summary>
        public static Verdict Aim(V3 eye, V3 look, float floorY, float seen, bool hasFirst, V3 first, out V3 at)
        {
            at = new V3(eye.X, floorY, eye.Z);
            float down = eye.Y - floorY, length = look.Length;
            if (down <= 0.1f || length < 1e-5f || look.Y >= -1e-3f * length) return Verdict.NoFloor;
            float t = down / -look.Y, distance = t * length;
            at = new V3(eye.X + look.X * t, floorY, eye.Z + look.Z * t);
            if (seen > 0f && seen < distance - InTheWay) return Verdict.NoFloor;
            if (distance > Reach) return Verdict.TooFar;
            if (hasFirst)
            {
                float dx = at.X - first.X, dz = at.Z - first.Z;
                if (dx * dx + dz * dz < MinApart * MinApart) return Verdict.TooClose;
            }
            return Verdict.Fits;
        }
    }
}
